using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using MouseBridge.Clipboard;
using MouseBridge.Security;
using MouseBridge.Transfer;
using static MouseBridge.Platform.Windows.Win32;

namespace MouseBridge.Platform.Windows;

public static class WindowsHost
{
    private const string WindowClassName = "MouseBridgeHostWindow";

    private static readonly WndProc WndProcDelegate = WndProc;
    private static readonly HookProc MouseHookDelegate = MouseHook;
    private static readonly HookProc KeyboardHookDelegate = KeyboardHook;
    private const int InjectedKeyMarker = 0x4D424B42;

    private static HostRuntime? _runtime;
    private static IntPtr _window;
    private static IntPtr _mouseHook;
    private static IntPtr _keyboardHook;
    private static TrayIcon? _tray;
    private static Task? _networkTask;
    private static int _checkingUpdate;
    private static UpdateCheckResult? _updateResult;

    public static int Run(CliOptions options)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("WindowsHost 只能在 Windows 上运行");
        }

        EnableDpiAwareness();
        var peer = ParseEndpoint(options.Peer ?? throw new ArgumentException("缺少 --peer"));
        HostSettings.SavePeer(options.Peer);
        DeviceStore.Record(options.Peer);
        var left = GetSystemMetrics(SM_XVIRTUALSCREEN);
        var top = GetSystemMetrics(SM_YVIRTUALSCREEN);
        var width = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        var height = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        if (width <= 0 || height <= 0)
        {
            throw new InvalidOperationException($"无法获取虚拟桌面尺寸: {width}x{height}");
        }

        using var identity = LocalIdentity.LoadOrCreate();
        var peers = PeerStore.Load();
        var initialEdge = options.EdgeSpecified
            ? options.Edge
            : HostSettings.LoadEdge(options.Edge);
        string? pairingCode = null;
        if (options.Pair)
        {
            try
            {
                pairingCode = App.PromptPairingCode();
                Log.Info("配对模式已启用，首次连接会验证客户端配对码。");
            }
            catch (ArgumentException ex)
            {
                Log.Error(ex.Message);
                return 1;
            }
            catch (OperationCanceledException)
            {
                Log.Info("已取消配对");
                return 0;
            }
        }
        else if (peers.Count == 0)
        {
            Log.Warn("尚未配对。首次连接请让客户端和主机都加 --pair。");
        }
        Log.Info($"本机身份: {identity.DisplayFingerprint}");

        var runtime = new HostRuntime
        {
            Edge = initialEdge,
            PeerAddress = options.Peer!,
            CtrlAsCommand = options.CtrlAsCommand,
            VirtualLeft = left,
            VirtualTop = top,
            VirtualWidth = width,
            VirtualHeight = height,
            Identity = identity,
            Peers = peers,
            FileSyncEnabled = options.FileSync,
            FileDirectory = options.FileDirectory,
            FileDirectorySpecified = options.FileDirectorySpecified,
            PairingCode = pairingCode,
            PairingMode = pairingCode is not null,
            PairingExpiresAt = pairingCode is not null
                ? DateTimeOffset.UtcNow.AddMinutes(10)
                : default
        };
        _runtime = runtime;

        using var cts = new CancellationTokenSource();
        ConsoleCancelEventHandler cancelHandler = (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
            if (_window != IntPtr.Zero)
            {
                PostMessageW(_window, WM_APP_STOP, IntPtr.Zero, IntPtr.Zero);
            }
        };
        Console.CancelKeyPress += cancelHandler;

        try
        {
            CreateHostWindow(runtime);
            if (options.NoHooks)
            {
                Log.Warn("调试模式：未安装键鼠钩子，只测试连接与托盘。");
            }
            else
            {
                InstallHooks();
            }
            if (!options.NoTray)
            {
                try
                {
                    _tray = new TrayIcon(_window, "MouseBridge - 等待连接");
                }
                catch (Exception ex)
                {
                    Log.Warn($"托盘图标创建失败，继续以控制台模式运行: {ex.Message}");
                }
            }
            var edgeSource = options.EdgeSpecified ? "命令行" : "设置";
            Log.Info(
                $"主机已启动，屏幕 {width}x{height}，切出方向 {EdgeLabel(runtime.Edge)}" +
                $"（{edgeSource}），等待连接 {peer}");
            if (options.NoHooks)
            {
                Log.Info("未安装键鼠钩子：边缘切换和返回热键当前不可用。");
            }
            else
            {
                Log.Info("鼠标移到屏幕边缘可切到另一台电脑；在客户端滑回相邻边界边缘返回，或按 Ctrl+Alt+Space");
            }

            _networkTask = Task.Run(() => NetworkLoopAsync(runtime, peer, cts.Token), cts.Token);
            RunMessageLoop();
        }
        finally
        {
            Console.CancelKeyPress -= cancelHandler;
            cts.Cancel();
            try
            {
                _networkTask?.Wait(TimeSpan.FromSeconds(2));
            }
            catch
            {
                // 网络任务正在退出。
            }
            _networkTask = null;
            ExitRemote(runtime, sendLeave: false);
            UninstallHooks();
            _tray?.Dispose();
            _tray = null;
            if (_window != IntPtr.Zero)
            {
                DestroyWindow(_window);
                _window = IntPtr.Zero;
            }
            _runtime = null;
        }

        return 0;
    }

    private static void CreateHostWindow(HostRuntime runtime)
    {
        var instance = GetModuleHandleW(null);
        var windowClass = new WNDCLASSW
        {
            lpfnWndProc = WndProcDelegate,
            hInstance = instance,
            lpszClassName = WindowClassName
        };

        var atom = RegisterClassW(ref windowClass);
        if (atom == 0 && Marshal.GetLastWin32Error() != ERROR_CLASS_ALREADY_EXISTS)
        {
            throw new InvalidOperationException($"RegisterClassW 失败: {Marshal.GetLastWin32Error()}");
        }

        _window = CreateWindowExW(
            WS_EX_TOOLWINDOW,
            WindowClassName,
            "MouseBridge",
            0,
            0,
            0,
            0,
            0,
            IntPtr.Zero,
            IntPtr.Zero,
            instance,
            IntPtr.Zero);
        if (_window == IntPtr.Zero)
        {
            throw new InvalidOperationException($"CreateWindowExW 失败: {Marshal.GetLastWin32Error()}");
        }

        runtime.Window = _window;
        var devices = new[]
        {
            new RAWINPUTDEVICE
            {
                usUsagePage = 0x01,
                usUsage = 0x02,
                dwFlags = RIDEV_INPUTSINK,
                hwndTarget = _window
            }
        };
        if (!RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf<RAWINPUTDEVICE>()))
        {
            throw new InvalidOperationException($"RegisterRawInputDevices 失败: {Marshal.GetLastWin32Error()}");
        }
    }

    private static void InstallHooks()
    {
        var instance = GetModuleHandleW(null);
        _mouseHook = SetWindowsHookExW(WH_MOUSE_LL, MouseHookDelegate, instance, 0);
        if (_mouseHook == IntPtr.Zero)
        {
            throw new InvalidOperationException($"鼠标钩子安装失败: {Marshal.GetLastWin32Error()}");
        }

        _keyboardHook = SetWindowsHookExW(WH_KEYBOARD_LL, KeyboardHookDelegate, instance, 0);
        if (_keyboardHook == IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
            throw new InvalidOperationException($"键盘钩子安装失败: {Marshal.GetLastWin32Error()}");
        }
    }

    private static void UninstallHooks()
    {
        if (_keyboardHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = IntPtr.Zero;
        }
        if (_mouseHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }
    }

    private static void RunMessageLoop()
    {
        while (true)
        {
            var result = GetMessageW(out var message, IntPtr.Zero, 0, 0);
            if (result == 0)
            {
                break;
            }
            if (result == -1)
            {
                throw new InvalidOperationException($"GetMessageW 失败: {Marshal.GetLastWin32Error()}");
            }
            TranslateMessage(ref message);
            DispatchMessageW(ref message);
        }
    }

    private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        var runtime = _runtime;
        switch (msg)
        {
            case WM_INPUT:
                if (runtime is not null)
                {
                    HandleRawInput(runtime, lParam);
                }
                return DefWindowProcW(hWnd, msg, wParam, lParam);
            case WM_APP_CONNECTED:
                UpdateTray(runtime);
                if (runtime is not null)
                {
                    _tray?.ShowBalloon(
                        "MouseBridge",
                        runtime.Paired
                            ? $"已配对并连接 {runtime.PeerName}"
                            : $"已连接 {runtime.PeerName}");
                }
                Log.Info("客户端已连接");
                return IntPtr.Zero;
            case WM_APP_DISCONNECTED:
                if (runtime is not null)
                {
                    var wasRemote = runtime.Remote;
                    ExitRemote(runtime, sendLeave: false);
                    UpdateTray(runtime);
                    _tray?.ShowBalloon("MouseBridge", "连接已断开，等待重连", warning: true);
                    Log.Warn(wasRemote ? "客户端已断开，回到本机控制" : "客户端已断开，等待重连");
                }
                return IntPtr.Zero;
            case WM_APP_CLIENT_LEAVE:
                if (runtime is not null)
                {
                    ExitRemote(runtime, sendLeave: false);
                    UpdateTray(runtime);
                }
                return IntPtr.Zero;
            case WM_APP_UPDATE_RESULT:
            {
                Interlocked.Exchange(ref _checkingUpdate, 0);
                var result = Interlocked.Exchange(ref _updateResult, null);
                if (result is not null)
                {
                    ShowUpdateResult(result);
                }
                return IntPtr.Zero;
            }
            case WM_APP_TRAY:
            {
                var mouseMessage = (int)(lParam.ToInt64() & 0xFFFF);
                if (mouseMessage is WM_RBUTTONUP or WM_CONTEXTMENU)
                {
                    var command = _tray?.ShowMenu(
                        runtime?.Remote == true,
                        runtime?.Edge ?? Edge.Right,
                        Volatile.Read(ref _checkingUpdate) != 0,
                        StartupRegistration.IsEnabled()) ?? TrayCommand.None;
                    switch (command)
                    {
                        case TrayCommand.Status:
                            ShowStatus(runtime);
                            break;
                        case TrayCommand.EdgeLeft:
                            if (runtime is not null)
                            {
                                SetEdge(runtime, Edge.Left);
                            }
                            break;
                        case TrayCommand.EdgeRight:
                            if (runtime is not null)
                            {
                                SetEdge(runtime, Edge.Right);
                            }
                            break;
                        case TrayCommand.EdgeTop:
                            if (runtime is not null)
                            {
                                SetEdge(runtime, Edge.Top);
                            }
                            break;
                        case TrayCommand.EdgeBottom:
                            if (runtime is not null)
                            {
                                SetEdge(runtime, Edge.Bottom);
                            }
                            break;
                        case TrayCommand.ToggleStartup:
                            ToggleStartup(runtime);
                            break;
                        case TrayCommand.ReturnLocal:
                            if (runtime is not null)
                            {
                                ExitRemote(runtime, sendLeave: true);
                                UpdateTray(runtime);
                            }
                            break;
                        case TrayCommand.OpenProjectPage:
                            OpenUrl(ProjectInfo.RepositoryUrl);
                            break;
                        case TrayCommand.OpenReadme:
                            OpenUrl(ProjectInfo.ReadmeUrl);
                            break;
                        case TrayCommand.CheckUpdates:
                            StartUpdateCheck();
                            break;
                        case TrayCommand.About:
                            ShowAbout();
                            break;
                        case TrayCommand.Exit:
                            PostQuitMessage(0);
                            break;
                    }
                }
                else if (mouseMessage == WM_LBUTTONDBLCLK)
                {
                    ShowStatus(runtime);
                }
                return IntPtr.Zero;
            }
            case WM_APP_STOP:
                PostQuitMessage(0);
                return IntPtr.Zero;
            case WM_CLOSE:
                PostQuitMessage(0);
                return IntPtr.Zero;
            default:
                return DefWindowProcW(hWnd, msg, wParam, lParam);
        }
    }

    private static void SetEdge(HostRuntime runtime, Edge edge)
    {
        if (runtime.Edge == edge)
        {
            return;
        }

        runtime.Edge = edge;
        HostSettings.SaveEdge(edge);
        Log.Info($"切出方向已设置为 {EdgeLabel(edge)}");
        UpdateTray(runtime);
        var suffix = runtime.Remote ? "（返回后进入时生效）" : "";
        _tray?.ShowBalloon(
            "MouseBridge",
            $"切出方向已设置为 {EdgeLabel(edge)}{suffix}");
    }

    private static void ToggleStartup(HostRuntime? runtime)
    {
        if (runtime is null)
        {
            return;
        }

        if (StartupRegistration.IsEnabled())
        {
            if (StartupRegistration.Disable(out var disableError))
            {
                Log.Info("已关闭开机启动");
                _tray?.ShowBalloon("MouseBridge", "已关闭开机启动");
            }
            else
            {
                TrayIcon.ShowInfo(
                    _window,
                    $"关闭开机启动失败：{disableError}",
                    "MouseBridge",
                    warning: true);
            }
            return;
        }

        var command = BuildStartupCommand(runtime);
        if (command is null)
        {
            TrayIcon.ShowInfo(
                _window,
                "无法确定当前程序路径，请在发布版 MouseBridge.exe 中设置开机启动。",
                "MouseBridge",
                warning: true);
            return;
        }

        HostSettings.SaveEdge(runtime.Edge);
        if (StartupRegistration.Enable(command, out var enableError))
        {
            Log.Info($"已开启开机启动: {command}");
            _tray?.ShowBalloon("MouseBridge", "已开启开机启动（登录后自动运行）");
        }
        else
        {
            TrayIcon.ShowInfo(
                _window,
                $"开启开机启动失败：{enableError}",
                "MouseBridge",
                warning: true);
        }
    }

    private static string? BuildStartupCommand(HostRuntime runtime)
    {
        var executable = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executable) ||
            string.Equals(
                Path.GetFileNameWithoutExtension(executable),
                "dotnet",
                StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return StartupCommand.Build(
            executable,
            runtime.PeerAddress,
            runtime.FileSyncEnabled,
            runtime.FileDirectorySpecified ? runtime.FileDirectory : null);
    }

    private static void StartUpdateCheck()
    {
        if (Interlocked.CompareExchange(ref _checkingUpdate, 1, 0) != 0)
        {
            return;
        }

        var window = _window;
        _ = Task.Run(async () =>
        {
            UpdateCheckResult result;
            try
            {
                result = await UpdateChecker.CheckAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                result = new UpdateCheckResult(
                    UpdateStatus.Error,
                    App.Version,
                    null,
                    ProjectInfo.ReleasesUrl,
                    $"检测更新失败：{ex.Message}");
            }

            Interlocked.Exchange(ref _updateResult, result);
            if (window != IntPtr.Zero &&
                PostMessageW(window, WM_APP_UPDATE_RESULT, IntPtr.Zero, IntPtr.Zero))
            {
                return;
            }
            Interlocked.Exchange(ref _checkingUpdate, 0);
        });
    }

    private static void ShowUpdateResult(UpdateCheckResult result)
    {
        switch (result.Status)
        {
            case UpdateStatus.UpdateAvailable:
                if (TrayIcon.AskYesNo(
                        _window,
                        $"发现新版本 v{result.LatestVersion}" +
                        $"（当前 v{result.CurrentVersion}）。\n\n是否打开 GitHub 发布页？",
                        "检测更新"))
                {
                    OpenUrl(result.ReleaseUrl ?? ProjectInfo.ReleasesUrl);
                }
                break;
            case UpdateStatus.UpToDate:
                TrayIcon.ShowInfo(_window, result.Message, "检测更新");
                break;
            case UpdateStatus.NoRelease:
            case UpdateStatus.Error:
                if (TrayIcon.AskYesNo(
                        _window,
                        $"{result.Message}\n\n是否打开 GitHub Releases 页面？",
                        "检测更新"))
                {
                    OpenUrl(ProjectInfo.ReleasesUrl);
                }
                break;
        }
    }

    private static void ShowAbout()
    {
        var text =
            $"MouseBridge {App.Version}\n\n" +
            "跨 Windows / macOS 的软件 KVM 原型。\n\n" +
            $"GitHub 项目主页：\n{ProjectInfo.RepositoryUrl}";
        if (TrayIcon.AskYesNo(_window, text, "关于 MouseBridge"))
        {
            OpenUrl(ProjectInfo.RepositoryUrl);
        }
    }

    private static void OpenUrl(string url)
    {
        if (ProjectInfo.TryOpenUrl(url, out var error))
        {
            return;
        }

        TrayIcon.ShowInfo(
            _window,
            $"无法打开浏览器：{error}\n\n请手动复制地址：\n{url}",
            "MouseBridge",
            warning: true);
    }

    private static string EdgeLabel(Edge edge) => edge switch
    {
        Edge.Left => "左边缘",
        Edge.Right => "右边缘",
        Edge.Top => "上边缘",
        Edge.Bottom => "下边缘",
        _ => edge.ToString()
    };

    private static void UpdateTray(HostRuntime? runtime)
    {
        if (_tray is null)
        {
            return;
        }

        if (runtime is null)
        {
            _tray.Update("MouseBridge");
        }
        else if (!runtime.Connected)
        {
            _tray.Update("MouseBridge - 等待连接");
        }
        else if (runtime.Remote)
        {
            _tray.Update($"MouseBridge - 控制 {runtime.PeerName}（键盘跟随）");
        }
        else
        {
            _tray.Update($"MouseBridge - 已连接 {runtime.PeerName}（键盘本机）");
        }
    }

    private static void ShowStatus(HostRuntime? runtime)
    {
        var lines = new List<string> { $"MouseBridge {App.Version}" };
        if (runtime is null)
        {
            lines.Add("状态: 未初始化");
        }
        else
        {
            lines.Add(!runtime.Connected
                ? "状态: 等待客户端连接"
                : runtime.Remote
                    ? $"状态: 正在远程控制 {runtime.PeerName}"
                    : $"状态: 已连接 {runtime.PeerName}");
            lines.Add($"切出方向: {EdgeLabel(runtime.Edge)}（托盘菜单可修改）");
            lines.Add(StartupRegistration.IsEnabled()
                ? "开机启动: 已开启（当前用户登录项）"
                : "开机启动: 未开启");
            if (runtime.Connected)
            {
                lines.Add($"客户端画面: {runtime.ClientWidth}x{runtime.ClientHeight}");
                lines.Add(runtime.Remote
                    ? $"键盘输入: 远程 {runtime.PeerName}"
                    : "键盘输入: Windows 本机");
            }
            if (!string.IsNullOrEmpty(runtime.RemoteFingerprint))
            {
                lines.Add($"对端指纹: {Fingerprint.Format(runtime.RemoteFingerprint)}");
            }
            lines.Add($"已配对设备: {runtime.Peers.Count}");
            if (runtime.FileSyncEnabled)
            {
                lines.Add("剪贴板同步: 启用（文件 + 文本）");
                lines.Add($"文件接收目录: {runtime.FileDirectory}");
            }
            else
            {
                lines.Add("剪贴板同步: 已禁用（文件 + 文本）");
            }
            lines.Add($"本机指纹: {runtime.Identity.DisplayFingerprint}");
        }
        lines.Add($"数据目录: {AppPaths.DataDirectory}");
        TrayIcon.ShowInfo(
            runtime?.Window ?? IntPtr.Zero,
            string.Join(Environment.NewLine, lines));
    }

    private static IntPtr MouseHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        var runtime = _runtime;
        if (nCode < 0 || runtime is null)
        {
            return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        var message = (int)wParam;
        var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);

        if (runtime.Remote)
        {
            if (!runtime.Connected)
            {
                ExitRemote(runtime, sendLeave: false);
                return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
            }

            switch (message)
            {
                case WM_MOUSEMOVE:
                    // 相对位移由 Raw Input 负责，避免低级钩子里做额外计算。
                    return new IntPtr(1);
                case WM_LBUTTONDOWN:
                    runtime.LeftDown = true;
                    Send(runtime, new MouseButtonMessage(MouseButton.Left, true));
                    return new IntPtr(1);
                case WM_LBUTTONUP:
                    runtime.LeftDown = false;
                    Send(runtime, new MouseButtonMessage(MouseButton.Left, false));
                    return new IntPtr(1);
                case WM_RBUTTONDOWN:
                    runtime.RightDown = true;
                    Send(runtime, new MouseButtonMessage(MouseButton.Right, true));
                    return new IntPtr(1);
                case WM_RBUTTONUP:
                    runtime.RightDown = false;
                    Send(runtime, new MouseButtonMessage(MouseButton.Right, false));
                    return new IntPtr(1);
                case WM_MBUTTONDOWN:
                    runtime.MiddleDown = true;
                    Send(runtime, new MouseButtonMessage(MouseButton.Middle, true));
                    return new IntPtr(1);
                case WM_MBUTTONUP:
                    runtime.MiddleDown = false;
                    Send(runtime, new MouseButtonMessage(MouseButton.Middle, false));
                    return new IntPtr(1);
                case WM_XBUTTONDOWN:
                case WM_XBUTTONUP:
                {
                    var button = ((data.mouseData >> 16) & 0xFFFF) == XBUTTON1
                        ? MouseButton.X1
                        : MouseButton.X2;
                    var down = message == WM_XBUTTONDOWN;
                    if (button == MouseButton.X1)
                    {
                        runtime.X1Down = down;
                    }
                    else
                    {
                        runtime.X2Down = down;
                    }
                    Send(runtime, new MouseButtonMessage(button, down));
                    return new IntPtr(1);
                }
                case WM_MOUSEWHEEL:
                {
                    var delta = unchecked((short)(data.mouseData >> 16));
                    Send(runtime, new MouseWheelMessage(delta, false));
                    return new IntPtr(1);
                }
                case WM_MOUSEHWHEEL:
                {
                    var delta = unchecked((short)(data.mouseData >> 16));
                    Send(runtime, new MouseWheelMessage(delta, true));
                    return new IntPtr(1);
                }
                default:
                    return new IntPtr(1);
            }
        }

        switch (message)
        {
            case WM_LBUTTONDOWN:
                runtime.LeftDown = true;
                break;
            case WM_LBUTTONUP:
                runtime.LeftDown = false;
                break;
            case WM_RBUTTONDOWN:
                runtime.RightDown = true;
                break;
            case WM_RBUTTONUP:
                runtime.RightDown = false;
                break;
            case WM_MBUTTONDOWN:
                runtime.MiddleDown = true;
                break;
            case WM_MBUTTONUP:
                runtime.MiddleDown = false;
                break;
            case WM_XBUTTONDOWN:
            {
                var button = ((data.mouseData >> 16) & 0xFFFF) == XBUTTON1;
                if (button)
                {
                    runtime.X1Down = true;
                }
                else
                {
                    runtime.X2Down = true;
                }
                break;
            }
            case WM_XBUTTONUP:
            {
                var button = ((data.mouseData >> 16) & 0xFFFF) == XBUTTON1;
                if (button)
                {
                    runtime.X1Down = false;
                }
                else
                {
                    runtime.X2Down = false;
                }
                break;
            }
            case WM_MOUSEMOVE:
                if (runtime.Connected && !AnyButtonDown(runtime) && AtEdge(runtime, data.pt))
                {
                    EnterRemote(runtime, data.pt);
                    return new IntPtr(1);
                }
                break;
        }

        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private static IntPtr KeyboardHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        var runtime = _runtime;
        if (nCode < 0 || runtime is null)
        {
            return CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
        }

        var message = (int)wParam;
        var data = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
        var down = message is WM_KEYDOWN or WM_SYSKEYDOWN;
        var vk = (ushort)data.vkCode;
        var extended = (data.flags & LLKHF_EXTENDED) != 0;

        if (data.dwExtraInfo.ToUInt64() == (uint)InjectedKeyMarker)
        {
            return CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
        }

        if (!runtime.Remote)
        {
            runtime.Keyboard.TrackLocal(vk, (ushort)data.scanCode, down, extended);
            return CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
        }

        if (!runtime.Connected)
        {
            ExitRemote(runtime, sendLeave: false);
            runtime.Keyboard.TrackLocal(vk, (ushort)data.scanCode, down, extended);
            return CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
        }

        if (IsControl(vk))
        {
            runtime.CtrlDown = down;
        }
        else if (IsAlt(vk))
        {
            runtime.AltDown = down;
        }

        if (down && vk == VK_SPACE && runtime.CtrlDown && runtime.AltDown)
        {
            ExitRemote(runtime, sendLeave: true);
            return new IntPtr(1);
        }

        runtime.Keyboard.TrackRemote(vk, (ushort)data.scanCode, down, extended);

        Log.Debug($"键盘转发 VK=0x{vk:X2} scan=0x{data.scanCode:X2} down={down}");
        Send(runtime, new KeyMessage(vk, (ushort)data.scanCode, down, extended, KeySource.WindowsVk));
        if (vk == VK_CAPITAL)
        {
            // 同时让 Windows 更新 Caps Lock 指示灯，保持两端锁定状态一致。
            return CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
        }
        return new IntPtr(1);
    }

    private static bool IsCapsLockOn() => (GetKeyState(VK_CAPITAL) & 1) != 0;

    private static void HandleRawInput(HostRuntime runtime, IntPtr rawInput)
    {
        if (!runtime.Remote || !runtime.Connected)
        {
            return;
        }

        var headerSize = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
        uint size = 0;
        GetRawInputData(rawInput, RID_INPUT, IntPtr.Zero, ref size, headerSize);
        if (size == 0)
        {
            return;
        }

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            var copied = GetRawInputData(rawInput, RID_INPUT, buffer, ref size, headerSize);
            if (copied != size)
            {
                return;
            }

            var raw = Marshal.PtrToStructure<RAWINPUT>(buffer);
            if (raw.header.dwType != RIM_TYPEMOUSE)
            {
                return;
            }

            var mouse = raw.data.mouse;
            if ((mouse.usFlags & MOUSE_MOVE_ABSOLUTE) != 0)
            {
                if (!runtime.WarnedAbsoluteMouse)
                {
                    runtime.WarnedAbsoluteMouse = true;
                    Log.Warn("检测到绝对坐标鼠标设备，v0.3.0 暂只支持相对位移鼠标");
                }
                return;
            }

            if (mouse.lLastX != 0 || mouse.lLastY != 0)
            {
                Send(runtime, new MouseMoveMessage(mouse.lLastX, mouse.lLastY));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static bool AtEdge(HostRuntime runtime, POINT point)
    {
        return runtime.Edge switch
        {
            Edge.Left => point.X <= runtime.VirtualLeft,
            Edge.Right => point.X >= runtime.VirtualLeft + runtime.VirtualWidth - 1,
            Edge.Top => point.Y <= runtime.VirtualTop,
            Edge.Bottom => point.Y >= runtime.VirtualTop + runtime.VirtualHeight - 1,
            _ => false
        };
    }

    private static bool AnyButtonDown(HostRuntime runtime) =>
        runtime.LeftDown || runtime.RightDown || runtime.MiddleDown || runtime.X1Down || runtime.X2Down;

    private static void EnterRemote(HostRuntime runtime, POINT point)
    {
        if (runtime.Remote || !runtime.Connected)
        {
            return;
        }

        runtime.Remote = true;
        runtime.EntryEdge = runtime.Edge;
        runtime.SavedCursor = point;
        runtime.CtrlDown = false;
        runtime.AltDown = false;

        var localHeld = runtime.Keyboard.ClearLocal();
        foreach (var key in localHeld)
        {
            ReleaseLocalKey(key);
        }

        var ratio = ScreenMath.EdgeRatio(
            runtime.EntryEdge,
            point.X,
            point.Y,
            runtime.VirtualLeft,
            runtime.VirtualTop,
            runtime.VirtualWidth,
            runtime.VirtualHeight);
        Send(runtime, new EnterRemoteMessage(runtime.EntryEdge, ratio));
        Send(runtime, new KeyboardStateMessage(IsCapsLockOn()));
        HideCursor(runtime);
        Log.Info(
            $"进入远程模式（切出 {EdgeLabel(runtime.EntryEdge)}，" +
            $"客户端 {runtime.ClientWidth}x{runtime.ClientHeight}），" +
            "键盘输入已跟随鼠标切换到客户端");
        UpdateTray(runtime);
    }

    private static void ExitRemote(HostRuntime runtime, bool sendLeave)
    {
        if (!runtime.Remote)
        {
            return;
        }

        ReleaseAllKeys(runtime);
        if (sendLeave)
        {
            Send(runtime, new LeaveRemoteMessage());
        }

        runtime.Remote = false;
        ShowCursorForce(runtime);

        var edge = runtime.EntryEdge;
        var x = runtime.SavedCursor.X;
        var y = runtime.SavedCursor.Y;
        switch (edge)
        {
            case Edge.Left:
                x = runtime.VirtualLeft + Math.Min(4, Math.Max(0, runtime.VirtualWidth - 1));
                y = Math.Clamp(
                    runtime.SavedCursor.Y,
                    runtime.VirtualTop,
                    runtime.VirtualTop + Math.Max(0, runtime.VirtualHeight - 1));
                break;
            case Edge.Top:
                x = Math.Clamp(
                    runtime.SavedCursor.X,
                    runtime.VirtualLeft,
                    runtime.VirtualLeft + Math.Max(0, runtime.VirtualWidth - 1));
                y = runtime.VirtualTop + Math.Min(4, Math.Max(0, runtime.VirtualHeight - 1));
                break;
            case Edge.Bottom:
                x = Math.Clamp(
                    runtime.SavedCursor.X,
                    runtime.VirtualLeft,
                    runtime.VirtualLeft + Math.Max(0, runtime.VirtualWidth - 1));
                y = runtime.VirtualTop + Math.Max(0, runtime.VirtualHeight - 4);
                break;
            default:
                x = runtime.VirtualLeft + Math.Max(0, runtime.VirtualWidth - 4);
                y = Math.Clamp(
                    runtime.SavedCursor.Y,
                    runtime.VirtualTop,
                    runtime.VirtualTop + Math.Max(0, runtime.VirtualHeight - 1));
                break;
        }
        SetCursorPos(x, y);

        runtime.LeftDown = false;
        runtime.RightDown = false;
        runtime.MiddleDown = false;
        runtime.X1Down = false;
        runtime.X2Down = false;
        Log.Info("回到本机控制，键盘输入已跟随鼠标切换回 Windows");
        UpdateTray(runtime);
    }

    private static void ReleaseAllKeys(HostRuntime runtime)
    {
        foreach (var key in runtime.Keyboard.ClearRemote())
        {
            Send(runtime, new KeyMessage(
                key.Code,
                key.Scan,
                false,
                key.Extended,
                KeySource.WindowsVk));
        }
        runtime.CtrlDown = false;
        runtime.AltDown = false;
    }

    private static void ReleaseLocalKey(HeldKey key)
    {
        var input = new INPUT
        {
            type = INPUT_KEYBOARD,
            U = new InputUnion
            {
                ki = new KEYBDINPUT
                {
                    wVk = key.Code,
                    wScan = key.Scan,
                    dwFlags = KEYEVENTF_KEYUP |
                              (key.Extended ? KEYEVENTF_EXTENDEDKEY : 0u),
                    dwExtraInfo = new IntPtr(InjectedKeyMarker)
                }
            }
        };
        if (SendInput(1, [input], Marshal.SizeOf<INPUT>()) == 0)
        {
            Log.Debug($"释放本机按键失败: VK=0x{key.Code:X2}, " +
                      $"Win32={Marshal.GetLastWin32Error()}");
        }
    }

    private static void HideCursor(HostRuntime runtime)
    {
        if (runtime.CursorHidden)
        {
            return;
        }

        for (var i = 0; i < 32; i++)
        {
            if (ShowCursor(false) < 0)
            {
                break;
            }
        }
        runtime.CursorHidden = true;
    }

    private static void ShowCursorForce(HostRuntime runtime)
    {
        if (!runtime.CursorHidden)
        {
            return;
        }

        for (var i = 0; i < 32; i++)
        {
            if (ShowCursor(true) >= 0)
            {
                break;
            }
        }
        runtime.CursorHidden = false;
    }

    private static bool IsControl(ushort vk) =>
        vk is VK_CONTROL or VK_LCONTROL or VK_RCONTROL;

    private static bool IsAlt(ushort vk) =>
        vk is VK_MENU or VK_LMENU or VK_RMENU;

    private static void Send(HostRuntime runtime, WireMessage message)
    {
        var writer = Volatile.Read(ref runtime.Writer);
        writer?.TryWrite(message);
    }

    private static async Task NetworkLoopAsync(
        HostRuntime runtime,
        IPEndPoint peer,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            TcpClient? client = null;
            var wasConnected = false;
            FileTransferSync? fileSync = null;
            try
            {
                client = new TcpClient
                {
                    NoDelay = true
                };
                using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    connectCts.CancelAfter(TimeSpan.FromSeconds(5));
                    await client.ConnectAsync(peer.Address, peer.Port, connectCts.Token)
                        .ConfigureAwait(false);
                }
                using var closeOnCancel = cancellationToken.Register(
                    () =>
                    {
                        try
                        {
                            client.Close();
                        }
                        catch
                        {
                            // ignored
                        }
                    });

                using var tlsCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                tlsCts.CancelAfter(TimeSpan.FromSeconds(15));
                var pairingMode = runtime.PairingMode &&
                                  DateTimeOffset.UtcNow < runtime.PairingExpiresAt;
                if (runtime.PairingMode && !pairingMode)
                {
                    runtime.PairingMode = false;
                    runtime.PairingCode = null;
                    Log.Warn("主机配对模式已过期；如需配对，请重新启动并加 --pair。");
                }
                using var stream = await TlsSession.ConnectAsync(
                    client,
                    runtime.Identity,
                    runtime.Peers,
                    pairingMode,
                    tlsCts.Token).ConfigureAwait(false);
                var handshake = SecureHandshake.Host(
                    stream,
                    runtime.Identity,
                    runtime.Peers,
                    Environment.MachineName,
                    runtime.VirtualWidth,
                    runtime.VirtualHeight,
                    pairingMode ? runtime.PairingCode : null,
                    pairingMode,
                    tlsCts.Token);
                stream.ReadTimeout = Timeout.Infinite;
                stream.WriteTimeout = 10_000;

                runtime.ClientWidth = handshake.RemoteHello.ScreenWidth;
                runtime.ClientHeight = handshake.RemoteHello.ScreenHeight;
                runtime.PeerName = handshake.RemoteHello.Name;
                runtime.RemoteFingerprint = handshake.RemoteFingerprint;
                runtime.Paired = handshake.Paired;
                runtime.LastNetworkError = "";
                if (handshake.Paired)
                {
                    runtime.PairingMode = false;
                    runtime.PairingCode = null;
                    Log.Info("主机配对码已失效。");
                }

                var channel = Channel.CreateUnbounded<WireMessage>(new UnboundedChannelOptions
                {
                    SingleReader = true,
                    SingleWriter = false,
                    AllowSynchronousContinuations = false
                });
                Volatile.Write(ref runtime.Writer, channel.Writer);
                runtime.Connected = true;
                wasConnected = true;
                PostMessageW(runtime.Window, WM_APP_CONNECTED, IntPtr.Zero, IntPtr.Zero);
                Log.Info(
                    $"已连接 {handshake.RemoteHello.Name} " +
                    $"({handshake.RemoteHello.ScreenWidth}x{handshake.RemoteHello.ScreenHeight})" +
                    (handshake.Paired ? "，已配对" : ""));
                DeviceStore.Record(runtime.PeerAddress, handshake.RemoteHello.Name);
                using var connectionCts =
                    CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                fileSync = new FileTransferSync(
                    runtime.FileSyncEnabled
                        ? FileClipboardFactory.Create(runtime.Window)
                        : null,
                    runtime.FileDirectory,
                    message =>
                    {
                        var writer = Volatile.Read(ref runtime.Writer);
                        return writer?.TryWrite(message) == true;
                    },
                    connectionCts.Token);
                fileSync.Start();
                var readerTask = Task.Run(
                    () => ReadLoop(runtime, stream, fileSync, connectionCts.Token),
                    connectionCts.Token);
                var writerTask = Task.Run(
                    () => WriteLoop(stream, channel.Reader, connectionCts.Token),
                    connectionCts.Token);

                await Task.WhenAny(readerTask, writerTask).ConfigureAwait(false);
                if (fileSync is not null)
                {
                    await fileSync.StopAsync().ConfigureAwait(false);
                    fileSync = null;
                }
                connectionCts.Cancel();
                try
                {
                    client.Close();
                }
                catch
                {
                    // ignored
                }
                try
                {
                    await Task.WhenAll(readerTask, writerTask)
                        .WaitAsync(TimeSpan.FromSeconds(2), CancellationToken.None)
                        .ConfigureAwait(false);
                }
                catch
                {
                    // 连接异常已经由读写循环记录
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    var message = ex.Message;
                    if (!string.Equals(message, runtime.LastNetworkError, StringComparison.Ordinal))
                    {
                        runtime.LastNetworkError = message;
                        Log.Warn($"连接 {peer} 失败: {message}");
                    }
                    else
                    {
                        Log.Debug($"连接 {peer} 失败: {message}");
                    }
                }
            }
            finally
            {
                if (fileSync is not null)
                {
                    await fileSync.DisposeAsync().ConfigureAwait(false);
                }
                runtime.Connected = false;
                Volatile.Write(ref runtime.Writer, null);
                if (wasConnected)
                {
                    PostMessageW(runtime.Window, WM_APP_DISCONNECTED, IntPtr.Zero, IntPtr.Zero);
                }
                client?.Dispose();
                if (!cancellationToken.IsCancellationRequested)
                {
                    try
                    {
                        await Task.Delay(2000, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                }
            }
        }
    }

    private static void ReadLoop(
        HostRuntime runtime,
        SslStream stream,
        FileTransferSync? fileSync,
        CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var message = Wire.Read(stream);
                if (fileSync?.TryHandle(message) == true)
                {
                    continue;
                }
                switch (message)
                {
                    case LeaveRemoteMessage:
                        PostMessageW(runtime.Window, WM_APP_CLIENT_LEAVE, IntPtr.Zero, IntPtr.Zero);
                        break;
                    case HeartbeatMessage:
                        break;
                    case HelloMessage:
                        break;
                    default:
                        Log.Debug($"收到客户端消息: {message.GetType().Name}");
                        break;
                }
            }
        }
        catch (Exception ex) when (
            ex is IOException or ObjectDisposedException or EndOfStreamException or OperationCanceledException)
        {
            Log.Debug($"读取循环结束: {ex.Message}");
        }
    }

    private static void WriteLoop(
        SslStream stream,
        ChannelReader<WireMessage> reader,
        CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                if (!reader.WaitToReadAsync(cancellationToken).AsTask().GetAwaiter().GetResult())
                {
                    break;
                }

                while (reader.TryRead(out var message))
                {
                    Wire.Write(stream, message);
                }
            }
        }
        catch (Exception ex) when (
            ex is IOException or ObjectDisposedException or OperationCanceledException)
        {
            Log.Debug($"写入循环结束: {ex.Message}");
        }
    }

    private static IPEndPoint ParseEndpoint(string value)
    {
        if (IPEndPoint.TryParse(value, out var endpoint))
        {
            return endpoint;
        }

        var separator = value.LastIndexOf(':');
        if (separator <= 0)
        {
            throw new ArgumentException($"--peer 格式应为 ip:port: {value}");
        }

        var host = value[..separator];
        var port = int.Parse(value[(separator + 1)..]);
        var addresses = Dns.GetHostAddresses(host);
        var address = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
            ?? addresses.FirstOrDefault()
            ?? throw new ArgumentException($"无法解析主机: {host}");
        return new IPEndPoint(address, port);
    }

    private sealed class HostRuntime
    {
        public required Edge Edge { get; set; }
        public required string PeerAddress { get; init; }
        public required bool CtrlAsCommand { get; init; }
        public required int VirtualLeft { get; init; }
        public required int VirtualTop { get; init; }
        public required int VirtualWidth { get; init; }
        public required int VirtualHeight { get; init; }
        public required LocalIdentity Identity { get; init; }
        public required PeerStore Peers { get; init; }
        public required bool FileSyncEnabled { get; init; }
        public required string FileDirectory { get; init; }
        public required bool FileDirectorySpecified { get; init; }
        public string? PairingCode;
        public volatile bool PairingMode;
        public DateTimeOffset PairingExpiresAt;

        public IntPtr Window;
        public volatile bool Connected;
        public volatile bool Remote;
        public ChannelWriter<WireMessage>? Writer;
        public int ClientWidth;
        public int ClientHeight;
        public string PeerName = "";
        public string RemoteFingerprint = "";
        public bool Paired;
        public string LastNetworkError = "";
        public POINT SavedCursor;
        public Edge EntryEdge = Edge.Right;
        public bool CursorHidden;
        public bool WarnedAbsoluteMouse;

        public readonly KeyboardKeyTracker Keyboard = new();
        public bool CtrlDown;
        public bool AltDown;
        public bool LeftDown;
        public bool RightDown;
        public bool MiddleDown;
        public bool X1Down;
        public bool X2Down;
    }
}
