using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using MouseBridge.Clipboard;
using MouseBridge.Security;
using MouseBridge.Transfer;
using static MouseBridge.Platform.Windows.Win32;

namespace MouseBridge.Platform.Windows;

public static class WindowsClient
{
    public static async Task<int> RunAsync(CliOptions options)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("WindowsClient 只能在 Windows 上运行");
        }

        var endpoint = ParseBind(options.Bind);
        EnableDpiAwareness();
        var left = GetSystemMetrics(SM_XVIRTUALSCREEN);
        var top = GetSystemMetrics(SM_YVIRTUALSCREEN);
        var width = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        var height = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        if (width <= 0 || height <= 0)
        {
            Log.Error($"客户端虚拟桌面尺寸异常: {width}x{height}");
            return 1;
        }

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

        Log.Info($"客户端监听 {endpoint}，等待主机连接");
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
                                options.DryRun,
                                options.FileSync,
                                options.FileDirectory,
                                left,
                                top,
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
        bool dryRun,
        bool fileSyncEnabled,
        string fileDirectory,
        int left,
        int top,
        int width,
        int height)
    {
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

        var input = dryRun
            ? null
            : new WindowsInput(left, top, width, height, RequestLeaveRemote);
        if (dryRun)
        {
            Log.Info("dry-run 模式：只记录事件，不注入");
        }
        Log.Info($"主机 {hello.Name} ({hello.ScreenWidth}x{hello.ScreenHeight}) 已握手");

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

    private sealed class WindowsInput : IDisposable
    {
        private readonly int _left;
        private readonly int _top;
        private readonly int _width;
        private readonly int _height;
        private readonly Action? _leaveRemote;
        private readonly HashSet<ushort> _keysDown = [];
        private double _x;
        private double _y;
        private Edge _entryEdge;
        private bool _remote;

        public WindowsInput(
            int left,
            int top,
            int width,
            int height,
            Action? leaveRemote = null)
        {
            _left = left;
            _top = top;
            _width = width;
            _height = height;
            _leaveRemote = leaveRemote;
        }

        public void EnterRemote(Edge edge, float ratio)
        {
            _entryEdge = ScreenMath.Opposite(edge);
            (_x, _y) = ScreenMath.EdgePoint(_entryEdge, ratio, _width, _height);
            _remote = true;
            MoveAbsolute(_x, _y);
        }

        public void LeaveRemote()
        {
            _remote = false;
            ReleaseAll();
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
            MoveAbsolute(_x, _y);
        }

        public void Button(MouseButton button, bool down)
        {
            if (!_remote)
            {
                return;
            }

            uint flags;
            uint mouseData = 0;
            switch (button)
            {
                case MouseButton.Left:
                    flags = down ? MOUSEEVENTF_LEFTDOWN : MOUSEEVENTF_LEFTUP;
                    break;
                case MouseButton.Right:
                    flags = down ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_RIGHTUP;
                    break;
                case MouseButton.Middle:
                    flags = down ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_MIDDLEUP;
                    break;
                case MouseButton.X1:
                    flags = down ? MOUSEEVENTF_XDOWN : MOUSEEVENTF_XUP;
                    mouseData = XBUTTON1;
                    break;
                case MouseButton.X2:
                    flags = down ? MOUSEEVENTF_XDOWN : MOUSEEVENTF_XUP;
                    mouseData = XBUTTON2;
                    break;
                default:
                    return;
            }

            var input = new INPUT
            {
                type = INPUT_MOUSE,
                U = new InputUnion
                {
                    mi = new MOUSEINPUT
                    {
                        dx = 0,
                        dy = 0,
                        mouseData = mouseData,
                        dwFlags = flags
                    }
                }
            };
            SendInput(1, [input], Marshal.SizeOf<INPUT>());
        }

        public void Wheel(int delta, bool horizontal)
        {
            if (!_remote || delta == 0)
            {
                return;
            }

            var input = new INPUT
            {
                type = INPUT_MOUSE,
                U = new InputUnion
                {
                    mi = new MOUSEINPUT
                    {
                        dx = 0,
                        dy = 0,
                        mouseData = unchecked((uint)delta),
                        dwFlags = horizontal ? MOUSEEVENTF_HWHEEL : MOUSEEVENTF_WHEEL
                    }
                }
            };
            SendInput(1, [input], Marshal.SizeOf<INPUT>());
        }

        public void Key(ushort code, ushort scan, bool down, bool extended, KeySource source)
        {
            if (!_remote || source != KeySource.WindowsVk)
            {
                return;
            }

            if (down)
            {
                _keysDown.Add(code);
            }
            else
            {
                _keysDown.Remove(code);
            }

            var input = new INPUT
            {
                type = INPUT_KEYBOARD,
                U = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = code,
                        wScan = scan,
                        dwFlags = (down ? 0u : KEYEVENTF_KEYUP) |
                                  (extended ? KEYEVENTF_EXTENDEDKEY : 0u)
                    }
                }
            };
            SendInput(1, [input], Marshal.SizeOf<INPUT>());
        }

        public void ReleaseAll()
        {
            foreach (var key in _keysDown.ToArray())
            {
                var input = new INPUT
                {
                    type = INPUT_KEYBOARD,
                    U = new InputUnion
                    {
                        ki = new KEYBDINPUT
                        {
                            wVk = key,
                            dwFlags = KEYEVENTF_KEYUP
                        }
                    }
                };
                SendInput(1, [input], Marshal.SizeOf<INPUT>());
            }
            _keysDown.Clear();
        }

        private void MoveAbsolute(double x, double y)
        {
            var (nx, ny) = ScreenMath.NormalizeAbsolute(
                _left + x,
                _top + y,
                _left,
                _top,
                _width,
                _height);
            var input = new INPUT
            {
                type = INPUT_MOUSE,
                U = new InputUnion
                {
                    mi = new MOUSEINPUT
                    {
                        dx = nx,
                        dy = ny,
                        dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK
                    }
                }
            };
            SendInput(1, [input], Marshal.SizeOf<INPUT>());
        }

        public void Dispose() => ReleaseAll();
    }
}
