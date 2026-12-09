using System.Buffers;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using MouseBridge.Clipboard;

namespace MouseBridge.Transfer;

public sealed class FileTransferSync : IAsyncDisposable
{
    private const int ChunkBytes = 64 * 1024;
    private const int InitialCreditBytes = 512 * 1024;
    private const int CreditBatchBytes = 256 * 1024;
    private const int AcceptTimeoutSeconds = 60;
    private const int ResultTimeoutSeconds = 30;
    private const int StallTimeoutSeconds = 120;
    private const int PollIntervalMilliseconds = 400;
    private const int MaxCreditBytes = 16 * 1024 * 1024;

    private readonly IFileClipboard? _clipboard;
    private readonly ITextClipboard? _textClipboard;
    private readonly string _receiveRoot;
    private readonly Func<WireMessage, bool> _send;
    private readonly CancellationTokenSource _cts;
    private readonly object _stateLock = new();
    private readonly object _clipboardLock = new();
    private readonly Channel<WireMessage> _inbox =
        Channel.CreateBounded<WireMessage>(new BoundedChannelOptions(128)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
            AllowSynchronousContinuations = false
        });

    private Task? _pollTask;
    private Task? _inboxTask;
    private Task? _watchdogTask;
    private Task? _outgoingTask;
    private Incoming? _incoming;
    private Outgoing? _outgoing;
    private uint _lastToken;
    private uint _ignoreToken;
    private uint? _lastTextToken;
    private uint? _ignoreTextToken;
    private string _appliedSignature = "";
    private long _appliedUtcTicks;
    private bool _baselineReady;
    private bool _textBaselineReady;
    private int _started;
    private int _stopped;

    public FileTransferSync(
        IFileClipboard? clipboard,
        string receiveDirectory,
        Func<WireMessage, bool> send,
        CancellationToken sessionToken)
    {
        _clipboard = clipboard;
        _textClipboard = clipboard as ITextClipboard;
        _receiveRoot = Path.GetFullPath(receiveDirectory);
        _send = send;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(sessionToken);
    }

    public string ReceiveDirectory => _receiveRoot;

    public void Start()
    {
        if (Volatile.Read(ref _stopped) != 0)
        {
            return;
        }
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            return;
        }

        if (_clipboard is null)
        {
            Log.Info("文件剪贴板同步已禁用。");
        }
        else
        {
            Log.Info($"文件剪贴板同步已启用，接收目录: {_receiveRoot}");
        }

        if (_textClipboard is null)
        {
            Log.Info("文本剪贴板同步已禁用。");
        }
        else
        {
            Log.Info("文本剪贴板同步已启用。");
        }
        TryReadBaseline();

        _inboxTask = Task.Run(() => ProcessInboxAsync(_cts.Token));
        _watchdogTask = Task.Run(() => WatchdogAsync(_cts.Token));
        if (_clipboard is not null || _textClipboard is not null)
        {
            _pollTask = Task.Run(() => PollClipboardAsync(_cts.Token));
        }
    }

    public bool TryHandle(WireMessage message)
    {
        if (!IsTransferMessage(message))
        {
            return false;
        }

        if (Volatile.Read(ref _started) == 0 || Volatile.Read(ref _stopped) != 0)
        {
            return true;
        }

        if (!_inbox.Writer.TryWrite(message))
        {
            var transferId = GetTransferId(message);
            Log.Warn("剪贴板消息处理队列已满，丢弃消息。");
            if (transferId is not null)
            {
                Send(new FileCancelMessage(transferId, "接收队列已满"));
                CancelIncoming(transferId, "接收队列已满", notifyPeer: false);
                CancelOutgoing(transferId, "接收队列已满", notifyPeer: false);
            }
        }

        return true;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
    }

    public async Task StopAsync()
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
        {
            return;
        }

        Incoming? incoming;
        Outgoing? outgoing;
        lock (_stateLock)
        {
            incoming = _incoming;
            _incoming = null;
            outgoing = _outgoing;
            _outgoing = null;
        }

        if (incoming is not null)
        {
            Send(new FileCancelMessage(incoming.TransferId, "连接结束"));
            incoming.CancelAndCleanup();
        }
        outgoing?.Cancel("连接结束", notifyPeer: true);

        _cts.Cancel();
        _inbox.Writer.TryComplete();

        var tasks = new[] { _inboxTask, _watchdogTask, _pollTask, _outgoingTask }
            .Where(task => task is not null)
            .Cast<Task>()
            .ToArray();
        var allTasksCompleted = true;
        if (tasks.Length > 0)
        {
            try
            {
                await Task.WhenAll(tasks)
                    .WaitAsync(TimeSpan.FromSeconds(3))
                    .ConfigureAwait(false);
            }
            catch
            {
                allTasksCompleted = false;
                // 后台任务已尽量退出。
            }
        }

        incoming?.CancelAndCleanup();
        if (allTasksCompleted)
        {
            outgoing?.Dispose();
            _cts.Dispose();
        }
    }

    private static bool IsTransferMessage(WireMessage message) =>
        message is FileOfferMessage
            or FileAcceptMessage
            or FileChunkMessage
            or FileCreditMessage
            or FileFinishMessage
            or FileResultMessage
            or FileCancelMessage
            or ClipboardTextMessage;

    private static string? GetTransferId(WireMessage message) => message switch
    {
        FileOfferMessage offer => offer.TransferId,
        FileAcceptMessage accept => accept.TransferId,
        FileChunkMessage chunk => chunk.TransferId,
        FileCreditMessage credit => credit.TransferId,
        FileFinishMessage finish => finish.TransferId,
        FileResultMessage result => result.TransferId,
        FileCancelMessage cancel => cancel.TransferId,
        _ => null
    };

    private void TryReadBaseline()
    {
        lock (_clipboardLock)
        {
            if (_clipboard is not null)
            {
                try
                {
                    var snapshot = _clipboard.ReadFiles();
                    if (snapshot.Valid)
                    {
                        _lastToken = snapshot.ChangeToken;
                        _baselineReady = true;
                    }
                }
                catch (Exception ex)
                {
                    Log.Debug($"初始化文件剪贴板状态失败: {ex.Message}");
                }
            }

            if (_textClipboard is not null)
            {
                try
                {
                    var token = _textClipboard.TryGetChangeToken();
                    if (token is not null)
                    {
                        _lastTextToken = token;
                        _textBaselineReady = true;
                    }
                    else
                    {
                        var snapshot = _textClipboard.ReadText();
                        if (snapshot.Valid)
                        {
                            _lastTextToken = snapshot.ChangeToken;
                            _textBaselineReady = true;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.Debug($"初始化文本剪贴板状态失败: {ex.Message}");
                }
            }
        }
    }

    private void CleanupStalePartials()
    {
        try
        {
            if (!Directory.Exists(_receiveRoot))
            {
                return;
            }

            var cutoff = DateTime.UtcNow.AddDays(-7);
            foreach (var directory in Directory.EnumerateDirectories(
                         _receiveRoot,
                         ".incoming-*",
                         SearchOption.TopDirectoryOnly))
            {
                if (Directory.GetLastWriteTimeUtc(directory) < cutoff)
                {
                    DeleteDirectoryIfSafe(_receiveRoot, directory);
                    Log.Info($"已清理过期的未完成接收目录: {directory}");
                }
            }
        }
        catch (Exception ex)
        {
            Log.Debug($"清理过期接收目录失败: {ex.Message}");
        }
    }

    private async Task PollClipboardAsync(CancellationToken cancellationToken)
    {
        CleanupStalePartials();
        if (!_baselineReady || !_textBaselineReady)
        {
            TryReadBaseline();
        }
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(PollIntervalMilliseconds, cancellationToken)
                    .ConfigureAwait(false);
                if (_clipboard is null && _textClipboard is null)
                {
                    return;
                }

                var text = SalvageTextChange();
                if (text is not null)
                {
                    Log.Info(
                        $"检测到剪贴板文本，开始同步（{text.Length} 个字符）。");
                    if (!Send(new ClipboardTextMessage(text)))
                    {
                        Log.Warn("无法发送剪贴板文本。");
                    }
                }

                SalvagePendingActions(out var startPaths, out var clipboardChanged);
                if (clipboardChanged)
                {
                    CancelIncomingCurrent("本机剪贴板已更换", notifyPeer: true);
                    CancelOutgoingCurrent("剪贴板已更换", notifyPeer: true);
                    if (startPaths is not null)
                    {
                        StartOutgoing(startPaths);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Log.Debug($"轮询剪贴板失败: {ex.Message}");
            }
        }
    }

    private string? SalvageTextChange()
    {
        if (_textClipboard is null)
        {
            return null;
        }

        lock (_clipboardLock)
        {
            if (!_textBaselineReady)
            {
                var baselineToken = _textClipboard.TryGetChangeToken();
                if (baselineToken is not null)
                {
                    _lastTextToken = baselineToken;
                    _textBaselineReady = true;
                }
                else
                {
                    var baseline = _textClipboard.ReadText();
                    if (baseline.Valid)
                    {
                        _lastTextToken = baseline.ChangeToken;
                        _textBaselineReady = true;
                    }
                }
                return null;
            }

            var currentToken = _textClipboard.TryGetChangeToken();
            if (currentToken is not null &&
                _lastTextToken == currentToken)
            {
                return null;
            }

            var snapshot = _textClipboard.ReadText();
            if (!snapshot.Valid ||
                _lastTextToken == snapshot.ChangeToken)
            {
                return null;
            }

            _lastTextToken = snapshot.ChangeToken;
            if (_ignoreTextToken == snapshot.ChangeToken)
            {
                _ignoreTextToken = null;
                return null;
            }
            _ignoreTextToken = null;

            var text = snapshot.Text;
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }
            if (Encoding.UTF8.GetByteCount(text) > Wire.MaxClipboardTextBytes)
            {
                Log.Warn(
                    $"剪贴板文本超过 {Wire.MaxClipboardTextBytes} 字节上限，已跳过同步。");
                return null;
            }
            return text;
        }
    }

    private void SalvagePendingActions(
        out string[]? startPaths,
        out bool clipboardChanged)
    {
        startPaths = null;
        clipboardChanged = false;
        lock (_clipboardLock)
        {
            if (_clipboard is null)
            {
                return;
            }

            if (!_baselineReady)
            {
                var baseline = _clipboard.ReadFiles();
                if (baseline.Valid)
                {
                    _baselineReady = true;
                    _lastToken = baseline.ChangeToken;
                }
                return;
            }

            var snapshot = _clipboard.ReadFiles();
            if (!snapshot.Valid || snapshot.ChangeToken == _lastToken)
            {
                return;
            }

            _lastToken = snapshot.ChangeToken;
            if (snapshot.ChangeToken == _ignoreToken)
            {
                if (_ignoreToken == snapshot.ChangeToken)
                {
                    _ignoreToken = 0;
                }
                return;
            }

            if (snapshot.Paths.Length == 0)
            {
                clipboardChanged = true;
                return;
            }

            var signature = ComputeSignature(snapshot.Paths);
            if (signature == _appliedSignature &&
                DateTime.UtcNow.Ticks - _appliedUtcTicks <
                TimeSpan.FromSeconds(10).Ticks)
            {
                return;
            }

            _appliedSignature = "";
            startPaths = snapshot.Paths;
            clipboardChanged = true;
        }
    }

    private async Task ProcessInboxAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var message in _inbox.Reader.ReadAllAsync(cancellationToken)
                               .ConfigureAwait(false))
            {
                try
                {
                    switch (message)
                    {
                        case FileOfferMessage offer:
                            HandleOffer(offer);
                            break;
                        case FileAcceptMessage accept:
                            GetOutgoing(accept.TransferId)?.Accept(accept.InitialCredit);
                            break;
                        case FileCreditMessage credit:
                            if (credit.Bytes > 0 && credit.Bytes <= MaxCreditBytes)
                            {
                                GetOutgoing(credit.TransferId)?.AddCredit(credit.Bytes);
                            }
                            break;
                        case FileChunkMessage chunk:
                            HandleChunk(chunk);
                            break;
                        case FileFinishMessage finish:
                            HandleFinish(finish);
                            break;
                        case FileResultMessage result:
                            GetOutgoing(result.TransferId)?.SetResult(result);
                            break;
                        case FileCancelMessage cancel:
                            HandleCancel(cancel);
                            break;
                        case ClipboardTextMessage text:
                            HandleIncomingText(text);
                            break;
                    }
                }
                catch (Exception ex)
                {
                    var transferId = GetTransferId(message);
                    Log.Warn($"处理剪贴板消息失败: {ex.Message}");
                    if (transferId is not null)
                    {
                        CancelIncoming(transferId, ex.Message, notifyPeer: true);
                        CancelOutgoing(transferId, ex.Message, notifyPeer: true);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            CancelIncomingCurrent("连接结束", notifyPeer: false);
        }
    }

    private void HandleOffer(FileOfferMessage offer)
    {
        if (_clipboard is null)
        {
            Send(new FileResultMessage(
                offer.TransferId,
                Ok: false,
                "对端未启用文件剪贴板同步"));
            return;
        }
        if (GetOutgoing(offer.TransferId) is not null)
        {
            Send(new FileResultMessage(offer.TransferId, Ok: false, "传输标识冲突"));
            return;
        }

        CancelIncomingCurrent("被新的文件剪贴板取代", notifyPeer: true);
        if (!Incoming.TryCreate(this, offer, out var incoming, out var error) ||
            incoming is null)
        {
            Log.Warn($"拒绝接收文件: {error}");
            Send(new FileResultMessage(offer.TransferId, Ok: false, error));
            return;
        }

        lock (_stateLock)
        {
            _incoming = incoming;
        }

        Log.Info(
            $"对端正在发送 {incoming.FileCount} 个文件、{incoming.DirectoryCount} 个目录，" +
            $"共 {FormatBytes(incoming.TotalBytes)}；保存到 {incoming.PartialDirectory}");
        if (!Send(new FileAcceptMessage(incoming.TransferId, InitialCreditBytes)))
        {
            CancelIncoming(incoming.TransferId, "无法发送接收确认", notifyPeer: false);
        }
    }

    private void HandleChunk(FileChunkMessage chunk)
    {
        Incoming? incoming;
        lock (_stateLock)
        {
            incoming = _incoming;
        }
        if (incoming is null || incoming.TransferId != chunk.TransferId)
        {
            return;
        }

        try
        {
            var credit = incoming.WriteChunk(chunk);
            if (credit > 0 &&
                !Send(new FileCreditMessage(chunk.TransferId, credit)))
            {
                throw new IOException("无法发送接收窗口");
            }
        }
        catch (Exception ex)
        {
            CancelIncoming(chunk.TransferId, ex.Message, notifyPeer: true);
        }
    }

    private void HandleFinish(FileFinishMessage finish)
    {
        Incoming? incoming;
        lock (_stateLock)
        {
            incoming = _incoming;
            if (incoming?.TransferId == finish.TransferId)
            {
                _incoming = null;
            }
            else
            {
                incoming = null;
            }
        }
        if (incoming is null)
        {
            return;
        }

        try
        {
            var finalDirectory = incoming.Finish();
            var clipboardOk = WriteIncomingClipboard(incoming.GetTopLevelPaths(finalDirectory));
            var message = clipboardOk
                ? finalDirectory
                : $"{finalDirectory}（文件已保存，但写入本机剪贴板失败）";
            if (!clipboardOk)
            {
                Log.Warn("文件已保存，但无法写入本机文件剪贴板。");
            }

            Send(new FileResultMessage(finish.TransferId, Ok: true, message));
            Log.Info(
                $"文件已接收: {incoming.FileCount} 个文件、{incoming.DirectoryCount} 个目录，" +
                $"共 {FormatBytes(incoming.TotalBytes)}，用时 {FormatDuration(incoming.Elapsed)}");
            Log.Info($"保存目录: {finalDirectory}");
            if (clipboardOk)
            {
                Log.Info("已写入本机文件剪贴板，可直接按 Cmd+V / Ctrl+V 粘贴到目标文件夹。");
            }
        }
        catch (Exception ex)
        {
            incoming.CancelAndCleanup();
            Send(new FileResultMessage(finish.TransferId, Ok: false, ex.Message));
            Log.Warn($"接收文件失败: {ex.Message}");
        }

    }

    private void HandleCancel(FileCancelMessage cancel)
    {
        Incoming? incoming;
        lock (_stateLock)
        {
            incoming = _incoming;
        }
        if (incoming?.TransferId == cancel.TransferId)
        {
            Log.Warn($"对端取消文件传输: {cancel.Reason}");
            CancelIncoming(cancel.TransferId, cancel.Reason, notifyPeer: false);
        }

        var outgoing = GetOutgoing(cancel.TransferId);
        if (outgoing is not null)
        {
            Log.Warn($"对端取消文件传输: {cancel.Reason}");
            outgoing.Cancel(cancel.Reason, notifyPeer: false);
        }
    }

    private void HandleIncomingText(ClipboardTextMessage message)
    {
        if (_textClipboard is null)
        {
            Log.Debug("对端发送了剪贴板文本，但本机文本同步已禁用。");
            return;
        }
        if (string.IsNullOrEmpty(message.Text))
        {
            return;
        }

        var text = NormalizeClipboardText(message.Text);
        CancelIncomingCurrent("本机剪贴板已更换", notifyPeer: true);
        CancelOutgoingCurrent("剪贴板已更换", notifyPeer: true);

        lock (_clipboardLock)
        {
            try
            {
                var current = _textClipboard.ReadText();
                if (current.Valid &&
                    string.Equals(current.Text, text, StringComparison.Ordinal))
                {
                    _lastTextToken = current.ChangeToken;
                    _textBaselineReady = true;
                    return;
                }

                var token = _textClipboard.WriteText(text);
                _ignoreTextToken = token;
                _lastTextToken = token;
                _textBaselineReady = true;
                Log.Info($"已同步剪贴板文本（{text.Length} 个字符）。");
            }
            catch (Exception ex)
            {
                Log.Warn($"写入本机文本剪贴板失败: {ex.Message}");
            }
        }
    }

    private static string NormalizeClipboardText(string text)
    {
        var normalized = text
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');
        return OperatingSystem.IsWindows()
            ? normalized.Replace("\n", "\r\n", StringComparison.Ordinal)
            : normalized;
    }

    private void StartOutgoing(IReadOnlyList<string> paths)
    {
        if (_clipboard is null ||
            Volatile.Read(ref _stopped) != 0 ||
            _cts.IsCancellationRequested)
        {
            return;
        }

        if (!FileTransferPlan.TryCreate(paths, out var plan, out var error) ||
            plan is null)
        {
            Log.Warn($"无法发送剪贴板文件: {error}");
            return;
        }

        var outgoing = new Outgoing(this, plan, _cts.Token);
        Outgoing? previous;
        lock (_stateLock)
        {
            if (Volatile.Read(ref _stopped) != 0 || _cts.IsCancellationRequested)
            {
                outgoing.Dispose();
                return;
            }
            previous = _outgoing;
            _outgoing = outgoing;
            _outgoingTask = Task.Run(outgoing.RunAsync);
        }
        previous?.Cancel("剪贴板已更换", notifyPeer: true);
    }

    private bool WriteIncomingClipboard(IReadOnlyList<string> paths)
    {
        if (_clipboard is null || paths.Count == 0)
        {
            return false;
        }

        try
        {
            lock (_clipboardLock)
            {
                var token = _clipboard.WriteFiles(paths);
                _ignoreToken = token;
                _lastToken = token;
                _appliedSignature = ComputeSignature(paths);
                _appliedUtcTicks = DateTime.UtcNow.Ticks;
                _baselineReady = true;
            }
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"写入本机文件剪贴板失败: {ex.Message}");
            return false;
        }
    }

    private async Task WatchdogAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(15), cancellationToken)
                    .ConfigureAwait(false);
                var now = DateTime.UtcNow.Ticks;

                Incoming? incoming;
                Outgoing? outgoing;
                lock (_stateLock)
                {
                    incoming = _incoming;
                    outgoing = _outgoing;
                }

                var stallTicks = TimeSpan.FromSeconds(StallTimeoutSeconds).Ticks;
                if (incoming is not null && now - incoming.LastActivityUtcTicks > stallTicks)
                {
                    CancelIncoming(incoming.TransferId, "接收超时", notifyPeer: true);
                }
                if (outgoing is not null && now - outgoing.LastActivityUtcTicks > stallTicks)
                {
                    outgoing.Cancel("发送超时", notifyPeer: true);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Log.Debug($"文件传输看门狗异常: {ex.Message}");
            }
        }
    }

    private void CancelIncomingCurrent(string reason, bool notifyPeer)
    {
        Incoming? incoming;
        lock (_stateLock)
        {
            incoming = _incoming;
        }
        if (incoming is not null)
        {
            CancelIncoming(incoming.TransferId, reason, notifyPeer);
        }
    }

    private void CancelIncoming(string transferId, string reason, bool notifyPeer)
    {
        Incoming? incoming;
        lock (_stateLock)
        {
            incoming = _incoming;
            if (incoming?.TransferId != transferId)
            {
                return;
            }
            _incoming = null;
        }

        if (notifyPeer)
        {
            Send(new FileCancelMessage(transferId, reason));
        }
        incoming.CancelAndCleanup();
        Log.Warn($"文件接收已取消: {reason}");
    }

    private void CancelOutgoingCurrent(string reason, bool notifyPeer)
    {
        Outgoing? outgoing;
        lock (_stateLock)
        {
            outgoing = _outgoing;
        }
        outgoing?.Cancel(reason, notifyPeer);
    }

    private void CancelOutgoing(string transferId, string reason, bool notifyPeer)
    {
        GetOutgoing(transferId)?.Cancel(reason, notifyPeer);
    }

    private Outgoing? GetOutgoing(string transferId)
    {
        lock (_stateLock)
        {
            return _outgoing?.TransferId == transferId ? _outgoing : null;
        }
    }

    private void DetachOutgoing(Outgoing outgoing)
    {
        lock (_stateLock)
        {
            if (ReferenceEquals(_outgoing, outgoing))
            {
                _outgoing = null;
            }
        }
    }

    private bool Send(WireMessage message)
    {
        try
        {
            if (_send(message))
            {
                return true;
            }
            Log.Debug($"发送 {message.GetType().Name} 失败：连接写入队列不可用");
        }
        catch (Exception ex)
        {
            Log.Debug($"发送 {message.GetType().Name} 失败: {ex.Message}");
        }
        return false;
    }

    private static string ComputeSignature(IReadOnlyList<string> paths)
    {
        var builder = new StringBuilder();
        foreach (var path in paths)
        {
            builder.Append(path).Append('|');
            try
            {
                if (File.Exists(path))
                {
                    var info = new FileInfo(path);
                    builder.Append(info.Length).Append('|')
                        .Append(info.LastWriteTimeUtc.Ticks);
                }
                else if (Directory.Exists(path))
                {
                    builder.Append("dir|")
                        .Append(Directory.GetLastWriteTimeUtc(path).Ticks);
                }
            }
            catch
            {
                builder.Append("unknown");
            }
            builder.Append('\n');
        }

        return Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    private static bool IsUnderDirectory(string root, string candidate)
    {
        var normalizedRoot = Path.GetFullPath(root)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normalizedCandidate = Path.GetFullPath(candidate);
        var prefix = normalizedRoot + Path.DirectorySeparatorChar;
        return normalizedCandidate.StartsWith(
            prefix,
            OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal);
    }

    private static void DeleteDirectoryIfSafe(string receiveRoot, string directory)
    {
        try
        {
            var normalizedRoot = Path.GetFullPath(receiveRoot);
            var normalizedDirectory = Path.GetFullPath(directory);
            if (!IsUnderDirectory(normalizedRoot, normalizedDirectory) ||
                !Path.GetFileName(normalizedDirectory)
                    .StartsWith(".incoming-", StringComparison.Ordinal))
            {
                Log.Warn($"拒绝清理不安全路径: {normalizedDirectory}");
                return;
            }
            if (Directory.Exists(normalizedDirectory))
            {
                Directory.Delete(normalizedDirectory, recursive: true);
            }
        }
        catch (Exception ex)
        {
            Log.Debug($"清理临时接收目录失败 {directory}: {ex.Message}");
        }
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes} B" : $"{value:0.0} {units[unit]}";
    }

    private static string FormatDuration(TimeSpan duration) =>
        duration.TotalSeconds < 2
            ? $"{duration.TotalMilliseconds:0} ms"
            : duration.TotalMinutes < 1
                ? $"{duration.TotalSeconds:0.0} 秒"
                : $"{duration.TotalMinutes:0.0} 分钟";

    private static string FormatSpeed(long bytes, TimeSpan elapsed) =>
        elapsed.TotalSeconds <= 0
            ? ""
            : $" {FormatBytes((long)(bytes / elapsed.TotalSeconds))}/s";

    private sealed class Outgoing : IDisposable
    {
        private readonly FileTransferSync _owner;
        private readonly CancellationTokenSource _cts;
        private readonly TaskCompletionSource<bool> _accepted =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<FileResultMessage> _result =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly SemaphoreSlim _creditSignal = new(0);
        private readonly object _creditLock = new();
        private readonly object _cancelLock = new();
        private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
        private long _credit;
        private long _lastActivityUtcTicks = DateTime.UtcNow.Ticks;
        private long _lastProgressBytes;
        private long _lastProgressTicks;
        private string? _cancelReason;
        private int _offerSent;
        private int _cancelSent;
        private int _cancelled;
        private int _acceptedFlag;
        private int _disposed;

        public Outgoing(
            FileTransferSync owner,
            FileTransferPlan plan,
            CancellationToken sessionToken)
        {
            _owner = owner;
            Plan = plan;
            _cts = CancellationTokenSource.CreateLinkedTokenSource(sessionToken);
        }

        public FileTransferPlan Plan { get; }

        public string TransferId => Plan.TransferId;

        public long LastActivityUtcTicks => Interlocked.Read(ref _lastActivityUtcTicks);

        public void Accept(int credit)
        {
            if (credit <= 0 || credit > MaxCreditBytes)
            {
                Cancel("对端返回了非法接收窗口", notifyPeer: true);
                return;
            }
            if (Interlocked.Exchange(ref _acceptedFlag, 1) != 0)
            {
                return;
            }

            lock (_creditLock)
            {
                _credit = credit;
            }
            Touch();
            _accepted.TrySetResult(true);
            _creditSignal.Release();
        }

        public void AddCredit(int bytes)
        {
            if (bytes <= 0 || bytes > MaxCreditBytes)
            {
                Cancel("对端返回了非法接收窗口", notifyPeer: true);
                return;
            }

            lock (_creditLock)
            {
                _credit = Math.Min(MaxCreditBytes, _credit + bytes);
            }
            _creditSignal.Release();
        }

        public void SetResult(FileResultMessage result)
        {
            _result.TrySetResult(result);
            if (!result.Ok)
            {
                Cancel(result.Message, notifyPeer: false);
            }
        }

        public void Cancel(string reason, bool notifyPeer)
        {
            lock (_cancelLock)
            {
                if (Volatile.Read(ref _disposed) != 0 ||
                    _cancelled != 0)
                {
                    return;
                }

                _cancelled = 1;
                _cancelReason = reason;
                if (notifyPeer &&
                    Volatile.Read(ref _offerSent) != 0 &&
                    Interlocked.Exchange(ref _cancelSent, 1) == 0)
                {
                    _owner.Send(new FileCancelMessage(TransferId, reason));
                }
                _cts.Cancel();
                _accepted.TrySetCanceled();
                _result.TrySetCanceled();
            }
        }

        public async Task RunAsync()
        {
            var fileCount = Plan.Entries.Count(entry => entry.Entry.Kind == TransferEntryKind.File);
            var directoryCount = Plan.Entries.Count - fileCount;
            Log.Info(
                $"检测到剪贴板文件，开始发送 {fileCount} 个文件、{directoryCount} 个目录，" +
                $"共 {FormatBytes(Plan.TotalBytes)}。");

            try
            {
                _cts.Token.ThrowIfCancellationRequested();
                if (!_owner.Send(new FileOfferMessage(
                        TransferId,
                        Plan.TotalBytes,
                        Plan.ToWireEntries())))
                {
                    throw new IOException("无法发送文件清单");
                }
                Interlocked.Exchange(ref _offerSent, 1);
                if (_cts.IsCancellationRequested)
                {
                    SendCancelOnce("传输已取消");
                    return;
                }

                await _accepted.Task
                    .WaitAsync(TimeSpan.FromSeconds(AcceptTimeoutSeconds), _cts.Token)
                    .ConfigureAwait(false);
                Log.Info("对端已接受文件，开始传输。");
                Touch();

                var buffer = ArrayPool<byte>.Shared.Rent(ChunkBytes);
                try
                {
                    long totalSent = 0;
                    _lastProgressTicks = Stopwatch.GetTimestamp();
                    for (var entryIndex = 0; entryIndex < Plan.Entries.Count; entryIndex++)
                    {
                        var planned = Plan.Entries[entryIndex];
                        _cts.Token.ThrowIfCancellationRequested();
                        if (planned.Entry.Kind != TransferEntryKind.File)
                        {
                            continue;
                        }

                        await using var stream = new FileStream(
                            planned.SourcePath,
                            FileMode.Open,
                            FileAccess.Read,
                            FileShare.ReadWrite | FileShare.Delete,
                            128 * 1024,
                            FileOptions.SequentialScan);
                        if (stream.Length < planned.Entry.Length)
                        {
                            throw new IOException($"源文件已变短: {planned.Entry.RelativePath}");
                        }

                        long offset = 0;
                        while (offset < planned.Entry.Length)
                        {
                            _cts.Token.ThrowIfCancellationRequested();
                            var count = (int)Math.Min(
                                buffer.Length,
                                planned.Entry.Length - offset);
                            await WaitForCreditAsync(count, _cts.Token).ConfigureAwait(false);
                            stream.ReadExactly(buffer.AsSpan(0, count));

                            var data = new byte[count];
                            Buffer.BlockCopy(buffer, 0, data, 0, count);
                            if (!_owner.Send(new FileChunkMessage(
                                    TransferId,
                                    entryIndex,
                                    offset,
                                    data)))
                            {
                                throw new IOException("无法发送文件数据");
                            }

                            offset += count;
                            totalSent += count;
                            Touch();
                            ReportProgress(totalSent, planned.Entry.RelativePath);
                        }
                    }

                    if (!_owner.Send(new FileFinishMessage(TransferId)))
                    {
                        throw new IOException("无法发送传输完成消息");
                    }

                    FileResultMessage? result = null;
                    try
                    {
                        result = await _result.Task
                            .WaitAsync(TimeSpan.FromSeconds(ResultTimeoutSeconds), _cts.Token)
                            .ConfigureAwait(false);
                    }
                    catch (TimeoutException)
                    {
                        Log.Warn("文件已发送完毕，但未收到对端确认。");
                    }

                    if (result is not null && !result.Ok)
                    {
                        throw new IOException(result.Message);
                    }

                    Log.Info(
                        $"文件发送完成: {fileCount} 个文件、{directoryCount} 个目录，" +
                        $"共 {FormatBytes(Plan.TotalBytes)}，用时 {FormatDuration(_stopwatch.Elapsed)}。");
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            }
            catch (OperationCanceledException)
            {
                if (_cancelReason is not null)
                {
                    Log.Warn($"文件发送已取消: {_cancelReason}");
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"文件发送失败: {ex.Message}");
                SendCancelOnce(ex.Message);
            }
            finally
            {
                _owner.DetachOutgoing(this);
                Dispose();
            }
        }

        private async Task WaitForCreditAsync(int bytes, CancellationToken cancellationToken)
        {
            while (true)
            {
                lock (_creditLock)
                {
                    if (_credit >= bytes)
                    {
                        _credit -= bytes;
                        return;
                    }
                }

                await _creditSignal.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        private void ReportProgress(long totalSent, string relativePath)
        {
            var now = Stopwatch.GetTimestamp();
            if (now - _lastProgressTicks < Stopwatch.Frequency)
            {
                return;
            }

            var elapsed = Stopwatch.GetElapsedTime(_lastProgressTicks, now);
            var deltaBytes = totalSent - _lastProgressBytes;
            var percent = Plan.TotalBytes == 0
                ? 100
                : (int)Math.Clamp(totalSent * 100 / Plan.TotalBytes, 0, 100);
            Log.Info(
                $"发送 {percent}% " +
                $"({FormatBytes(totalSent)} / {FormatBytes(Plan.TotalBytes)}," +
                $"{FormatSpeed(deltaBytes, elapsed)}): {relativePath}");
            _lastProgressBytes = totalSent;
            _lastProgressTicks = now;
        }

        private void SendCancelOnce(string reason)
        {
            if (Interlocked.Exchange(ref _cancelSent, 1) == 0)
            {
                _owner.Send(new FileCancelMessage(TransferId, reason));
            }
        }

        private void Touch()
        {
            Interlocked.Exchange(ref _lastActivityUtcTicks, DateTime.UtcNow.Ticks);
        }

        public void Dispose()
        {
            lock (_cancelLock)
            {
                if (_disposed != 0)
                {
                    return;
                }
                _disposed = 1;
                _cts.Dispose();
            }
        }
    }

    private sealed class Incoming
    {
        private readonly FileTransferSync _owner;
        private readonly TransferEntry[] _entries;
        private readonly string[][] _components;
        private readonly string[] _entryPaths;
        private readonly string[] _topLevelPaths;
        private readonly object _sync = new();
        private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
        private FileStream? _stream;
        private int _currentFileIndex = -1;
        private long _currentFileWritten;
        private long _receivedBytes;
        private long _uncreditedBytes;
        private long _lastActivityUtcTicks = DateTime.UtcNow.Ticks;
        private long _lastProgressBytes;
        private long _lastProgressTicks;
        private bool _cancelled;
        private bool _committed;

        private Incoming(
            FileTransferSync owner,
            string transferId,
            TransferEntry[] entries,
            string[][] components,
            string[] entryPaths,
            string[] topLevelPaths,
            string partialDirectory,
            long totalBytes,
            int fileCount,
            int directoryCount)
        {
            _owner = owner;
            TransferId = transferId;
            _entries = entries;
            _components = components;
            _entryPaths = entryPaths;
            _topLevelPaths = topLevelPaths;
            PartialDirectory = partialDirectory;
            TotalBytes = totalBytes;
            FileCount = fileCount;
            DirectoryCount = directoryCount;
            _lastProgressTicks = Stopwatch.GetTimestamp();
        }

        public string TransferId { get; }

        public string PartialDirectory { get; }

        public long TotalBytes { get; }

        public int FileCount { get; }

        public int DirectoryCount { get; }

        public TimeSpan Elapsed => _stopwatch.Elapsed;

        public long LastActivityUtcTicks => Interlocked.Read(ref _lastActivityUtcTicks);

        public static bool TryCreate(
            FileTransferSync owner,
            FileOfferMessage offer,
            out Incoming? incoming,
            out string error)
        {
            incoming = null;
            error = "";

            if (!IsValidTransferId(offer.TransferId))
            {
                error = "非法传输标识";
                return false;
            }
            if (offer.Entries.Length == 0)
            {
                error = "文件清单为空";
                return false;
            }

            var entries = offer.Entries;
            var components = new string[entries.Length][];
            var entryPaths = new string[entries.Length];
            var topLevelNames = new List<string>();
            var uniquePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long totalBytes = 0;
            var fileCount = 0;
            var directoryCount = 0;

            try
            {
                for (var index = 0; index < entries.Length; index++)
                {
                    var entry = entries[index];
                    if (entry.RelativePath.Length > Wire.MaxTransferPathLength ||
                        entry.RelativePath.StartsWith('/') ||
                        entry.RelativePath.EndsWith('/') ||
                        entry.RelativePath.Contains("//", StringComparison.Ordinal))
                    {
                        error = $"非法文件路径: {entry.RelativePath}";
                        return false;
                    }

                    var parts = entry.RelativePath.Split('/');
                    if (parts.Length == 0)
                    {
                        error = "非法文件路径";
                        return false;
                    }
                    foreach (var part in parts)
                    {
                        if (!PortableNames.IsPortableComponent(part))
                        {
                            error = $"路径包含不兼容的文件名: {part}";
                            return false;
                        }
                    }

                    if (parts.Length == 1)
                    {
                        topLevelNames.Add(parts[0]);
                    }
                    if (!uniquePaths.Add(entry.RelativePath))
                    {
                        error = $"文件路径重复: {entry.RelativePath}";
                        return false;
                    }

                    if (entry.Kind == TransferEntryKind.File)
                    {
                        totalBytes = checked(totalBytes + entry.Length);
                        fileCount++;
                    }
                    else
                    {
                        directoryCount++;
                    }

                    components[index] = parts;
                }

                if (!uniquePaths.Any(path => !path.Contains('/')))
                {
                    error = "文件清单缺少顶层条目";
                    return false;
                }
                if (totalBytes != offer.TotalBytes)
                {
                    error = "文件清单总大小不一致";
                    return false;
                }
                if (!HasEnoughFreeSpace(owner._receiveRoot, totalBytes, out var spaceError))
                {
                    error = spaceError;
                    return false;
                }

                Directory.CreateDirectory(owner._receiveRoot);
                var partialDirectory = CreatePartialDirectory(
                    owner._receiveRoot,
                    offer.TransferId);
                try
                {
                    for (var index = 0; index < entries.Length; index++)
                    {
                        var entry = entries[index];
                        var path = Path.Combine(
                            partialDirectory,
                            Path.Combine(components[index]));
                        var fullPath = Path.GetFullPath(path);
                        if (!IsUnderDirectory(partialDirectory, fullPath))
                        {
                            throw new InvalidOperationException(
                                $"文件路径越界: {entry.RelativePath}");
                        }

                        entryPaths[index] = fullPath;
                        if (entry.Kind == TransferEntryKind.Directory)
                        {
                            Directory.CreateDirectory(fullPath);
                        }
                        else
                        {
                            var parent = Path.GetDirectoryName(fullPath);
                            if (parent is not null)
                            {
                                Directory.CreateDirectory(parent);
                            }
                            if (entry.Length == 0)
                            {
                                using var empty = new FileStream(
                                    fullPath,
                                    FileMode.CreateNew,
                                    FileAccess.Write,
                                    FileShare.None);
                            }
                        }
                    }
                }
                catch
                {
                    DeleteDirectoryIfSafe(owner._receiveRoot, partialDirectory);
                    throw;
                }

                incoming = new Incoming(
                    owner,
                    offer.TransferId,
                    entries,
                    components,
                    entryPaths,
                    topLevelNames.ToArray(),
                    partialDirectory,
                    totalBytes,
                    fileCount,
                    directoryCount);
                return true;
            }
            catch (OverflowException)
            {
                error = "文件总大小超出支持范围";
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public int WriteChunk(FileChunkMessage chunk)
        {
            lock (_sync)
            {
                if (_cancelled || _committed)
                {
                    throw new OperationCanceledException("传输已结束");
                }
                if (chunk.FileIndex < 0 || chunk.FileIndex >= _entries.Length)
                {
                    throw new InvalidDataException("文件索引越界");
                }

                var entry = _entries[chunk.FileIndex];
                if (entry.Kind != TransferEntryKind.File)
                {
                    throw new InvalidDataException("目录条目不应有文件数据");
                }
                if (chunk.FileIndex < _currentFileIndex)
                {
                    throw new InvalidDataException("文件块顺序错误");
                }

                if (chunk.FileIndex != _currentFileIndex)
                {
                    CloseCurrentStream();
                    if (_currentFileIndex >= 0 &&
                        _currentFileWritten != _entries[_currentFileIndex].Length)
                    {
                        throw new InvalidDataException("上一个文件未接收完整");
                    }
                    _currentFileIndex = chunk.FileIndex;
                    _currentFileWritten = 0;
                }

                if (chunk.Offset != _currentFileWritten ||
                    chunk.Offset + chunk.Data.Length > entry.Length)
                {
                    throw new InvalidDataException("文件块偏移错误");
                }

                _stream ??= new FileStream(
                    _entryPaths[chunk.FileIndex],
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    128 * 1024,
                    FileOptions.SequentialScan);
                _stream.Write(chunk.Data);
                _currentFileWritten += chunk.Data.Length;
                _receivedBytes += chunk.Data.Length;
                _uncreditedBytes += chunk.Data.Length;
                Touch();

                if (_currentFileWritten == entry.Length)
                {
                    CloseCurrentStream();
                }

                ReportProgress(chunk.FileIndex);
                if (_uncreditedBytes >= CreditBatchBytes)
                {
                    var credit = (int)_uncreditedBytes;
                    _uncreditedBytes = 0;
                    return credit;
                }
                return 0;
            }
        }

        public string Finish()
        {
            lock (_sync)
            {
                if (_cancelled)
                {
                    throw new OperationCanceledException("传输已取消");
                }

                CloseCurrentStream();
                if (_receivedBytes != TotalBytes)
                {
                    throw new InvalidDataException(
                        $"接收字节数不一致: {_receivedBytes}/{TotalBytes}");
                }

                for (var index = 0; index < _entries.Length; index++)
                {
                    if (_entries[index].Kind != TransferEntryKind.File)
                    {
                        continue;
                    }
                    var info = new FileInfo(_entryPaths[index]);
                    if (!info.Exists || info.Length != _entries[index].Length)
                    {
                        throw new InvalidDataException(
                            $"文件不完整: {_entries[index].RelativePath}");
                    }
                }

                var finalDirectory = CreateFinalDirectory(
                    _owner._receiveRoot,
                    TransferId);
                Directory.Move(PartialDirectory, finalDirectory);
                _committed = true;
                ApplyTimestamps(finalDirectory);
                return finalDirectory;
            }
        }

        public IReadOnlyList<string> GetTopLevelPaths(string finalDirectory) =>
            _topLevelPaths
                .Select(name => Path.Combine(finalDirectory, name))
                .ToArray();

        public void CancelAndCleanup()
        {
            lock (_sync)
            {
                if (_cancelled)
                {
                    return;
                }
                _cancelled = true;
                CloseCurrentStream();
                if (!_committed)
                {
                    DeleteDirectoryIfSafe(_owner._receiveRoot, PartialDirectory);
                }
            }
        }

        private void ReportProgress(int fileIndex)
        {
            var now = Stopwatch.GetTimestamp();
            if (now - _lastProgressTicks < Stopwatch.Frequency)
            {
                return;
            }

            var elapsed = Stopwatch.GetElapsedTime(_lastProgressTicks, now);
            var deltaBytes = _receivedBytes - _lastProgressBytes;
            var percent = TotalBytes == 0
                ? 100
                : (int)Math.Clamp(_receivedBytes * 100 / TotalBytes, 0, 100);
            Log.Info(
                $"接收 {percent}% " +
                $"({FormatBytes(_receivedBytes)} / {FormatBytes(TotalBytes)}," +
                $"{FormatSpeed(deltaBytes, elapsed)}): {_entries[fileIndex].RelativePath}");
            _lastProgressBytes = _receivedBytes;
            _lastProgressTicks = now;
        }

        private void CloseCurrentStream()
        {
            _stream?.Dispose();
            _stream = null;
        }

        private void ApplyTimestamps(string finalDirectory)
        {
            try
            {
                for (var index = 0; index < _entries.Length; index++)
                {
                    var entry = _entries[index];
                    if (entry.Kind != TransferEntryKind.File ||
                        entry.LastWriteUtcTicks <= 0 ||
                        entry.LastWriteUtcTicks > DateTime.MaxValue.Ticks)
                    {
                        continue;
                    }

                    var path = Path.Combine(
                        finalDirectory,
                        Path.Combine(_components[index]));
                    File.SetLastWriteTimeUtc(
                        path,
                        new DateTime(entry.LastWriteUtcTicks, DateTimeKind.Utc));
                }

                for (var index = _entries.Length - 1; index >= 0; index--)
                {
                    var entry = _entries[index];
                    if (entry.Kind != TransferEntryKind.Directory ||
                        entry.LastWriteUtcTicks <= 0 ||
                        entry.LastWriteUtcTicks > DateTime.MaxValue.Ticks)
                    {
                        continue;
                    }

                    var path = Path.Combine(
                        finalDirectory,
                        Path.Combine(_components[index]));
                    Directory.SetLastWriteTimeUtc(
                        path,
                        new DateTime(entry.LastWriteUtcTicks, DateTimeKind.Utc));
                }
            }
            catch (Exception ex)
            {
                Log.Debug($"恢复文件时间戳失败: {ex.Message}");
            }
        }

        private void Touch()
        {
            Interlocked.Exchange(ref _lastActivityUtcTicks, DateTime.UtcNow.Ticks);
        }

        private static bool IsValidTransferId(string transferId)
        {
            if (string.IsNullOrEmpty(transferId) || transferId.Length > 64)
            {
                return false;
            }
            foreach (var character in transferId)
            {
                if (!char.IsAsciiLetterOrDigit(character) &&
                    character is not '-' and not '_')
                {
                    return false;
                }
            }
            return true;
        }

        private static bool HasEnoughFreeSpace(
            string receiveRoot,
            long totalBytes,
            out string error)
        {
            error = "";
            try
            {
                var pathRoot = Path.GetPathRoot(Path.GetFullPath(receiveRoot));
                if (string.IsNullOrEmpty(pathRoot))
                {
                    return true;
                }
                var drive = new DriveInfo(pathRoot);
                const long reserve = 64L * 1024 * 1024;
                if (totalBytes > drive.AvailableFreeSpace - reserve)
                {
                    error =
                        $"目标磁盘空间不足: 需要 {FormatBytes(totalBytes)}，" +
                        $"可用 {FormatBytes(drive.AvailableFreeSpace)}";
                    return false;
                }
            }
            catch
            {
                // 某些文件系统无法查询空间，交给实际写入失败处理。
            }
            return true;
        }

        private static string CreatePartialDirectory(
            string receiveRoot,
            string transferId)
        {
            var basePath = Path.Combine(receiveRoot, $".incoming-{transferId}");
            var candidate = basePath;
            for (var suffix = 2; Directory.Exists(candidate); suffix++)
            {
                candidate = $"{basePath}-{suffix}";
            }
            Directory.CreateDirectory(candidate);
            return candidate;
        }

        private static string CreateFinalDirectory(
            string receiveRoot,
            string transferId)
        {
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var shortId = transferId[..Math.Min(6, transferId.Length)];
            var basePath = Path.Combine(receiveRoot, $"{stamp}-{shortId}");
            var candidate = basePath;
            for (var suffix = 2; Directory.Exists(candidate); suffix++)
            {
                candidate = $"{basePath}-{suffix}";
            }
            return candidate;
        }

    }
}
