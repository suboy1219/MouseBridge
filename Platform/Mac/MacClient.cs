using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using MouseBridge.Clipboard;
using MouseBridge.Security;
using MouseBridge.Platform.Windows;
using MouseBridge.Transfer;

namespace MouseBridge.Platform.Mac;

public static class MacClient
{
    public static async Task<int> RunAsync(CliOptions options)
    {
        if (!OperatingSystem.IsMacOS())
        {
            throw new PlatformNotSupportedException("MacClient 只能在 macOS 上运行");
        }

        if (options.FileSync && !options.DryRun)
        {
            MacFileClipboard.EnsureAvailable();
        }

        if (!MacNative.AXIsProcessTrusted())
        {
            Log.Warn("macOS 辅助功能权限未授予，注入的鼠标/键盘事件会被系统丢弃。");
            Log.Warn("请到 系统设置 -> 隐私与安全性 -> 辅助功能，勾选运行本程序的终端或 MouseBridge.app。");
        }

        var bounds = MacNative.CGDisplayBounds(MacNative.CGMainDisplayID());
        var width = (int)Math.Round(bounds.Size.Width);
        var height = (int)Math.Round(bounds.Size.Height);
        if (width <= 0 || height <= 0)
        {
            Log.Error($"macOS 主显示器尺寸异常: {width}x{height}");
            return 1;
        }

        using IDisposable? systemAwake = options.AllowSystemSleep || options.DryRun
            ? null
            : MacPower.KeepSystemAwake();
        if (systemAwake is not null)
        {
            Log.Info("已保持系统唤醒，显示器仍可休眠；触边进入远控时会自动点亮显示器");
        }

        var endpoint = ParseBind(options.Bind);
        using var identity = LocalIdentity.LoadOrCreate();
        var peers = PeerStore.Load();
        var offer = options.Pair ? PairingOffer.Create() : null;
        Log.Info($"本机身份: {identity.DisplayFingerprint}");
        if (offer is not null)
        {
            offer.Print(endpoint.ToString(), endpoint.Port);
        }
        else if (peers.Count == 0)
        {
            Log.Warn("尚未配对的主机。首次使用请加 --pair，客户端会显示一次性配对码。");
        }

        var listener = new TcpListener(endpoint);
        listener.Start();

        using var cts = new CancellationTokenSource();
        TcpClient? activeClient = null;
        ConsoleCancelEventHandler cancelHandler = (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
            try
            {
                activeClient?.Close();
            }
            catch
            {
                // ignored
            }
            listener.Stop();
        };
        Console.CancelKeyPress += cancelHandler;

        Log.Info($"macOS 客户端监听 {endpoint}");
        try
        {
            while (!cts.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await listener.AcceptTcpClientAsync(cts.Token);
                }
                catch (Exception ex) when (
                    ex is OperationCanceledException or ObjectDisposedException or SocketException)
                {
                    break;
                }

                activeClient = client;
                client.NoDelay = true;
                using (client)
                {
                    Log.Info($"主机已连接: {client.Client.RemoteEndPoint}");
                    try
                    {
                        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
                        sessionCts.CancelAfter(TimeSpan.FromSeconds(15));
                        var pairingMode = offer?.IsActive == true;
                        using var stream = await TlsSession.AcceptAsync(
                            client,
                            identity,
                            peers,
                            pairingMode,
                            sessionCts.Token);
                        var pairingCode = pairingMode ? offer!.Code : null;
                        var handshake = SecureHandshake.Client(
                            stream,
                            identity,
                            peers,
                            Environment.MachineName,
                            width,
                            height,
                            pairingCode,
                            pairingMode,
                            sessionCts.Token);
                        stream.ReadTimeout = Timeout.Infinite;
                        stream.WriteTimeout = 10_000;
                        if (handshake.Paired)
                        {
                            offer?.Consume();
                            Log.Info("配对完成，配对码已失效。");
                        }

                        await Task.Run(
                            () => HandleSession(
                                stream,
                                handshake.RemoteHello,
                                cts.Token,
                                options.CtrlAsCommand,
                                options.DryRun,
                                options.FileSync,
                                options.FileDirectory,
                                width,
                                height),
                            cts.Token);
                    }
                    catch (OperationCanceledException) when (!cts.IsCancellationRequested)
                    {
                        Log.Warn("握手超时，已放弃本次连接，继续监听。");
                    }
                    catch (ObjectDisposedException) when (!cts.IsCancellationRequested)
                    {
                        Log.Warn("连接在握手期间被关闭，继续监听。");
                    }
                    catch (Exception ex) when (
                        ex is not OperationCanceledException and not ObjectDisposedException)
                    {
                        Log.Warn($"会话异常: {ex.Message}");
                    }
                }
                activeClient = null;
                Log.Info("主机已断开，继续监听");
            }
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
            cts.Cancel();
            try
            {
                activeClient?.Close();
            }
            catch
            {
                // ignored
            }
            listener.Stop();
        }

        return 0;
    }

    private static void HandleSession(
        SslStream stream,
        HelloMessage hello,
        CancellationToken cancellationToken,
        bool ctrlAsCommand,
        bool dryRun,
        bool fileSyncEnabled,
        string fileDirectory,
        int width,
        int height)
    {
        Log.Info($"主机 {hello.Name} ({hello.ScreenWidth}x{hello.ScreenHeight}) 已握手");

        var writeLock = new object();
        bool Send(WireMessage message)
        {
            try
            {
                lock (writeLock)
                {
                    Wire.Write(stream, message);
                }
                return true;
            }
            catch (Exception ex)
            {
                Log.Debug($"发送 {message.GetType().Name} 失败: {ex.Message}");
                return false;
            }
        }

        void RequestLeaveRemote()
        {
            if (Send(new LeaveRemoteMessage()))
            {
                Log.Info("到达客户端返回边缘，回到主机");
            }
        }

        var fileSync = new FileTransferSync(
            fileSyncEnabled && !dryRun ? FileClipboardFactory.Create() : null,
            fileDirectory,
            Send,
            cancellationToken);
        fileSync.Start();

        var input = dryRun ? null : new MacInput(width, height, ctrlAsCommand, RequestLeaveRemote);
        if (dryRun)
        {
            Log.Info("dry-run 模式：只记录事件，不注入");
        }
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var message = Wire.Read(stream);
                if (fileSync.TryHandle(message))
                {
                    continue;
                }
                switch (message)
                {
                    case EnterRemoteMessage enter:
                        input?.EnterRemote(enter.Edge, enter.Ratio);
                        Log.Info($"收到 EnterRemote，从 {enter.Edge} 侧进入");
                        break;
                    case LeaveRemoteMessage:
                        input?.LeaveRemote();
                        Log.Info("收到 LeaveRemote，远程控制结束");
                        break;
                    case MouseMoveMessage move:
                        input?.Move(move.Dx, move.Dy);
                        Log.Debug($"MouseMove {move.Dx},{move.Dy}");
                        break;
                    case MouseButtonMessage button:
                        input?.Button(button.Button, button.Down);
                        Log.Info($"MouseButton {button.Button} down={button.Down}");
                        break;
                    case MouseWheelMessage wheel:
                        input?.Wheel(wheel.Delta, wheel.Horizontal);
                        Log.Info($"MouseWheel delta={wheel.Delta} horizontal={wheel.Horizontal}");
                        break;
                    case KeyMessage key:
                        input?.Key(key.Code, key.Scan, key.Down, key.Extended, key.Source);
                        Log.Info($"Key VK=0x{key.Code:X2} down={key.Down}");
                        break;
                    case KeyboardStateMessage keyboardState:
                        input?.SetCapsLock(keyboardState.CapsLock);
                        Log.Debug(
                            $"同步 Caps Lock: {(keyboardState.CapsLock ? "开" : "关")}");
                        break;
                    case HeartbeatMessage:
                        break;
                }
            }
        }
        catch (Exception ex) when (
            ex is IOException or ObjectDisposedException or EndOfStreamException or OperationCanceledException)
        {
            Log.Debug($"会话结束: {ex.Message}");
        }
        finally
        {
            fileSync.DisposeAsync().AsTask().GetAwaiter().GetResult();
            input?.Dispose();
        }
    }

    private static IPEndPoint ParseBind(string value)
    {
        if (IPEndPoint.TryParse(value, out var endpoint))
        {
            return endpoint;
        }

        var separator = value.LastIndexOf(':');
        if (separator <= 0)
        {
            throw new ArgumentException($"--bind 格式应为 ip:port: {value}");
        }

        var host = value[..separator];
        var port = int.Parse(value[(separator + 1)..]);
        if (host is "0.0.0.0" or "*")
        {
            return new IPEndPoint(IPAddress.Any, port);
        }

        var addresses = Dns.GetHostAddresses(host);
        var address = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
            ?? addresses.FirstOrDefault()
            ?? throw new ArgumentException($"无法解析主机: {host}");
        return new IPEndPoint(address, port);
    }

    private sealed class MacInput : IDisposable
    {
        private readonly int _width;
        private readonly int _height;
        private readonly bool _ctrlAsCommand;
        private readonly IntPtr _source;
        private readonly Action? _leaveRemote;
        private readonly HashSet<ushort> _pressed = [];
        private readonly Dictionary<ushort, MacModifier> _pressedModifiers = [];
        private readonly MacClickSequence _leftClicks = new();
        private double _x;
        private double _y;
        private Edge _entryEdge;
        private ulong _flags;
        private bool _remote;
        private bool _warnedUnknownKey;
        private bool _capsLockHeld;
        private bool _leftDown;
        private int _leftClickState = 1;
        private bool _rightDown;
        private uint? _otherButton;
        private IDisposable? _displayAssertion;

        public MacInput(
            int width,
            int height,
            bool ctrlAsCommand,
            Action? leaveRemote = null)
        {
            _width = width;
            _height = height;
            _ctrlAsCommand = ctrlAsCommand;
            _source = MacNative.CGEventSourceCreate(MacNative.kCGEventSourceStateHIDSystemState);
            _leaveRemote = leaveRemote;
            SyncCapsLockFlag();
        }

        public void EnterRemote(Edge edge, float ratio)
        {
            var displayWasAsleep = MacPower.IsDisplayAsleep();
            if (displayWasAsleep)
            {
                _displayAssertion?.Dispose();
                _displayAssertion = null;
            }
            _displayAssertion ??= MacPower.WakeDisplay();
            if (displayWasAsleep)
            {
                Log.Info("Mac 显示器处于休眠，已请求系统唤醒");
            }

            _entryEdge = ScreenMath.Opposite(edge);
            (_x, _y) = ScreenMath.EdgePoint(_entryEdge, ratio, _width, _height);
            _remote = true;
            SyncCapsLockFlag();
            _leftDown = false;
            _rightDown = false;
            _otherButton = null;
            _leftClicks.Reset();
            _leftClickState = 1;
            Warp();
        }

        public void LeaveRemote()
        {
            if (_leftDown)
            {
                PostMouse(MacNative.kCGEventLeftMouseUp, 0, _leftClickState);
            }
            if (_rightDown)
            {
                PostMouse(MacNative.kCGEventRightMouseUp, 1);
            }
            if (_otherButton is { } other)
            {
                PostMouse(MacNative.kCGEventOtherMouseUp, other);
            }
            _remote = false;
            ReleaseAll();
            _leftDown = false;
            _rightDown = false;
            _otherButton = null;
            _leftClicks.Reset();
            _leftClickState = 1;
            _displayAssertion?.Dispose();
            _displayAssertion = null;
        }

        public void Move(int dx, int dy)
        {
            if (!_remote)
            {
                return;
            }

            _x = Math.Clamp(_x + dx, 0, Math.Max(0, _width - 1));
            _y = Math.Clamp(_y + dy, 0, Math.Max(0, _height - 1));
            if (ScreenMath.ReachedReturnEdge(
                    _entryEdge,
                    _x,
                    _y,
                    _width,
                    _height,
                    dx,
                    dy))
            {
                LeaveRemote();
                _leaveRemote?.Invoke();
                return;
            }
            if (_leftDown)
            {
                _leftClicks.Reset();
                PostMouse(MacNative.kCGEventLeftMouseDragged, 0, _leftClickState);
            }
            else if (_rightDown)
            {
                PostMouse(MacNative.kCGEventRightMouseDragged, 1);
            }
            else if (_otherButton is { } other)
            {
                PostMouse(MacNative.kCGEventOtherMouseDragged, other);
            }
            else
            {
                PostMouse(MacNative.kCGEventMouseMoved, 0);
            }
        }

        public void Button(MouseButton button, bool down)
        {
            if (!_remote)
            {
                return;
            }

            var (type, cgButton) = button switch
            {
                MouseButton.Left => (down ? MacNative.kCGEventLeftMouseDown : MacNative.kCGEventLeftMouseUp, 0u),
                MouseButton.Right => (down ? MacNative.kCGEventRightMouseDown : MacNative.kCGEventRightMouseUp, 1u),
                MouseButton.Middle => (down ? MacNative.kCGEventOtherMouseDown : MacNative.kCGEventOtherMouseUp, 2u),
                MouseButton.X1 => (down ? MacNative.kCGEventOtherMouseDown : MacNative.kCGEventOtherMouseUp, 3u),
                MouseButton.X2 => (down ? MacNative.kCGEventOtherMouseDown : MacNative.kCGEventOtherMouseUp, 4u),
                _ => (0u, 0u)
            };
            if (type != 0)
            {
                var clickState = 1;
                if (button == MouseButton.Left)
                {
                    if (down)
                    {
                        _leftClickState = _leftClicks.RegisterDown(
                            _x,
                            _y,
                            Stopwatch.GetTimestamp());
                    }
                    clickState = _leftClickState;
                    _leftDown = down;
                }
                else if (button == MouseButton.Right)
                {
                    _rightDown = down;
                }
                else if (down)
                {
                    _leftClicks.Reset();
                    _otherButton = cgButton;
                }
                else if (_otherButton == cgButton)
                {
                    _otherButton = null;
                }
                PostMouse(type, cgButton, clickState);
            }
        }

        public void Wheel(int delta, bool horizontal)
        {
            if (!_remote || delta == 0)
            {
                return;
            }

            var lines = (int)Math.Round(delta / (double)Win32.WHEEL_DELTA);
            if (lines == 0)
            {
                lines = Math.Sign(delta);
            }

            var wheel1 = horizontal ? 0 : lines;
            var wheel2 = horizontal ? lines : 0;
            var @event = MacNative.CGEventCreateScrollWheelEvent2(
                _source,
                MacNative.kCGScrollEventUnitLine,
                2,
                wheel1,
                wheel2,
                0);
            PostAndRelease(@event);
        }

        public void Key(ushort code, ushort scan, bool down, bool extended, KeySource source)
        {
            if (!_remote || source != KeySource.WindowsVk)
            {
                return;
            }

            if (!MacKeyMap.TryMapWindowsVk(code, scan, extended, _ctrlAsCommand, out var macKey, out var modifier))
            {
                if (!_warnedUnknownKey)
                {
                    _warnedUnknownKey = true;
                    Log.Warn($"macOS 暂未映射该按键: VK=0x{code:X2}, scan=0x{scan:X2}");
                }
                return;
            }

            Log.Debug(
                $"macOS 按键 VK=0x{code:X2} -> key={macKey} " +
                $"modifier={modifier} down={down}");

            var @event = MacNative.CGEventCreateKeyboardEvent(_source, macKey, down);
            if (@event == IntPtr.Zero)
            {
                return;
            }

            try
            {
                if (modifier == MacModifier.CapsLock)
                {
                    if (!down)
                    {
                        _capsLockHeld = false;
                        return;
                    }
                    if (_capsLockHeld)
                    {
                        return;
                    }

                    _capsLockHeld = true;
                    ToggleCapsLockFlag();
                    MacNative.CGEventSetType(@event, MacNative.kCGEventFlagsChanged);
                    MacNative.CGEventSetFlags(@event, _flags);
                    MacNative.CGEventPost(MacNative.kCGHIDEventTap, @event);
                    return;
                }

                if (modifier != MacModifier.None)
                {
                    var flag = MacKeyMap.FlagFor(modifier);
                    if (down)
                    {
                        _flags |= flag;
                    }
                    else
                    {
                        _flags &= ~flag;
                    }
                    MacNative.CGEventSetType(@event, MacNative.kCGEventFlagsChanged);
                }
                else if (macKey == 48 && down)
                {
                    // 让终端拿到与硬件 Tab 一致的字符信息。
                    MacNative.CGEventKeyboardSetUnicodeString(
                        @event,
                        (UIntPtr)1,
                        "\t");
                }

                MacNative.CGEventSetFlags(@event, _flags);
                MacNative.CGEventPost(MacNative.kCGHIDEventTap, @event);
                if (down)
                {
                    _pressed.Add(macKey);
                    if (modifier != MacModifier.None)
                    {
                        _pressedModifiers[macKey] = modifier;
                    }
                }
                else
                {
                    _pressed.Remove(macKey);
                    _pressedModifiers.Remove(macKey);
                }
            }
            finally
            {
                MacNative.CFRelease(@event);
            }
        }

        public void ReleaseAll()
        {
            foreach (var (macKey, modifier) in _pressedModifiers.ToArray())
            {
                _flags &= ~MacKeyMap.FlagFor(modifier);
                var @event = MacNative.CGEventCreateKeyboardEvent(_source, macKey, false);
                if (@event == IntPtr.Zero)
                {
                    continue;
                }
                try
                {
                    MacNative.CGEventSetType(@event, MacNative.kCGEventFlagsChanged);
                    MacNative.CGEventSetFlags(@event, _flags);
                    MacNative.CGEventPost(MacNative.kCGHIDEventTap, @event);
                }
                finally
                {
                    MacNative.CFRelease(@event);
                }
            }

            foreach (var macKey in _pressed.ToArray())
            {
                if (_pressedModifiers.ContainsKey(macKey))
                {
                    continue;
                }
                var @event = MacNative.CGEventCreateKeyboardEvent(_source, macKey, false);
                if (@event == IntPtr.Zero)
                {
                    continue;
                }
                try
                {
                    MacNative.CGEventSetFlags(@event, _flags);
                    MacNative.CGEventPost(MacNative.kCGHIDEventTap, @event);
                }
                finally
                {
                    MacNative.CFRelease(@event);
                }
            }
            _pressed.Clear();
            _pressedModifiers.Clear();
            _capsLockHeld = false;
            _flags &= MacNative.kCGEventFlagMaskAlphaShift;
        }

        private void SyncCapsLockFlag()
        {
            var flags = MacNative.CGEventSourceFlagsState(
                MacNative.kCGEventSourceStateCombinedSessionState);
            if ((flags & MacNative.kCGEventFlagMaskAlphaShift) != 0)
            {
                _flags |= MacNative.kCGEventFlagMaskAlphaShift;
            }
            else
            {
                _flags &= ~MacNative.kCGEventFlagMaskAlphaShift;
            }
        }

        private void ToggleCapsLockFlag()
        {
            _flags ^= MacNative.kCGEventFlagMaskAlphaShift;
        }

        public void SetCapsLock(bool enabled)
        {
            if (!_remote)
            {
                return;
            }

            var currentlyEnabled =
                (_flags & MacNative.kCGEventFlagMaskAlphaShift) != 0;
            if (currentlyEnabled == enabled)
            {
                return;
            }

            if (enabled)
            {
                _flags |= MacNative.kCGEventFlagMaskAlphaShift;
            }
            else
            {
                _flags &= ~MacNative.kCGEventFlagMaskAlphaShift;
            }
            _capsLockHeld = false;

            var @event = MacNative.CGEventCreateKeyboardEvent(_source, 57, true);
            if (@event == IntPtr.Zero)
            {
                return;
            }
            try
            {
                MacNative.CGEventSetType(@event, MacNative.kCGEventFlagsChanged);
                MacNative.CGEventSetFlags(@event, _flags);
                MacNative.CGEventPost(MacNative.kCGHIDEventTap, @event);
            }
            finally
            {
                MacNative.CFRelease(@event);
            }
        }

        public void Dispose()
        {
            ReleaseAll();
            _leftDown = false;
            _rightDown = false;
            _otherButton = null;
            _displayAssertion?.Dispose();
            _displayAssertion = null;
            if (_source != IntPtr.Zero)
            {
                MacNative.CFRelease(_source);
            }
        }

        private void Warp()
        {
            MacNative.CGWarpMouseCursorPosition(new MacNative.CGPoint
            {
                X = _x,
                Y = _y
            });
        }

        private void PostMouse(uint type, uint button, int clickState = 1)
        {
            var @event = MacNative.CGEventCreateMouseEvent(
                _source,
                type,
                new MacNative.CGPoint { X = _x, Y = _y },
                button);
            if (@event != IntPtr.Zero)
            {
                MacNative.CGEventSetIntegerValueField(
                    @event,
                    MacNative.kCGMouseEventClickState,
                    clickState);
            }
            PostAndRelease(@event);
        }

        private void PostAndRelease(IntPtr @event)
        {
            if (@event == IntPtr.Zero)
            {
                return;
            }

            try
            {
                MacNative.CGEventSetFlags(@event, _flags);
                MacNative.CGEventPost(MacNative.kCGHIDEventTap, @event);
            }
            finally
            {
                MacNative.CFRelease(@event);
            }
        }
    }
}
