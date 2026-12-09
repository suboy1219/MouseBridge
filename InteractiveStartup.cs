using System.Runtime.InteropServices;
using MouseBridge.Platform;
using MouseBridge.Platform.Windows;

namespace MouseBridge;

internal static class InteractiveStartup
{
    private const int DefaultPort = 24800;
    private const int SwHide = 0;
    private const int SwShow = 5;

    public static async Task<int> RunAsync()
    {
        if (CanUseGui())
        {
            var console = Win32.GetConsoleWindow();
            var hideConsole = console != IntPtr.Zero && IsOnlyProcessInConsole();
            if (hideConsole)
            {
                ShowWindow(console, SwHide);
            }

            DeviceSelection? selection;
            bool shown;
            try
            {
                shown = DevicePickerWindow.TryShow(
                    DeviceStore.Load(),
                    out selection);
            }
            finally
            {
                if (hideConsole)
                {
                    ShowWindow(console, SwShow);
                }
            }

            if (shown)
            {
                return selection is null
                    ? 0
                    : await LaunchAsync(selection.Endpoint, selection.Pair);
            }
        }

        return await RunConsoleMenuAsync();
    }

    private static async Task<int> RunConsoleMenuAsync()
    {
        Console.WriteLine($"MouseBridge {App.Version}");
        Console.WriteLine("Windows 主机 - 选择要连接的 Mac");
        Console.WriteLine();

        var lastPeer = HostSettings.LoadPeer();
        while (true)
        {
            Console.WriteLine("请选择:");
            Console.WriteLine(lastPeer is null
                ? "  [1] 连接上次使用的 Mac（暂无记录）"
                : $"  [1] 连接上次使用的 Mac（{lastPeer}）");
            Console.WriteLine("  [2] 输入 Mac 的 IP 或主机名");
            Console.WriteLine("  [3] 配对新的 Mac");
            Console.WriteLine("  [4] 显示命令行帮助");
            Console.WriteLine("  [0] 退出");
            Console.Write("输入序号: ");

            var line = Console.ReadLine();
            if (line is null)
            {
                return 1;
            }

            switch (line.Trim())
            {
                case "1":
                    if (lastPeer is null)
                    {
                        Console.WriteLine("还没有上次连接记录，请先选择 2。");
                        Console.WriteLine();
                        continue;
                    }
                    return await LaunchAsync(lastPeer, pair: false);
                case "2":
                {
                    var peer = PromptPeer();
                    if (peer is null)
                    {
                        continue;
                    }
                    return await LaunchAsync(peer, pair: false);
                }
                case "3":
                {
                    var peer = PromptPeer();
                    if (peer is null)
                    {
                        continue;
                    }
                    Console.WriteLine(
                        "请确认 Mac 客户端已以 --pair 启动，并准备好它显示的 8 位配对码。");
                    return await LaunchAsync(peer, pair: true);
                }
                case "4":
                    Console.WriteLine();
                    App.PrintUsage();
                    Console.WriteLine();
                    break;
                case "0":
                case "q":
                case "Q":
                    return 0;
                default:
                    Console.WriteLine("无效选择，请输入 0-4。");
                    Console.WriteLine();
                    break;
            }
        }
    }

    private static async Task<int> LaunchAsync(string peer, bool pair)
    {
        var args = new List<string> { "--peer", peer };
        if (pair)
        {
            args.Add("--pair");
        }

        Console.WriteLine();
        Console.WriteLine(pair
            ? $"正在以配对模式连接 {peer}..."
            : $"正在连接 {peer}...");
        Console.WriteLine();

        var exitCode = await PlatformHost.RunAsync(CliOptions.Parse(args.ToArray()));
        PauseIfOwnConsole();
        return exitCode;
    }

    private static string? PromptPeer()
    {
        while (true)
        {
            Console.Write("Mac 的 IP 或主机名（留空返回）: ");
            var input = Console.ReadLine();
            if (input is null)
            {
                return null;
            }

            var value = input.Trim();
            if (value.Length == 0)
            {
                return null;
            }

            if (!TryNormalizePeer(value, out var peer, out var error))
            {
                Console.WriteLine(error);
                continue;
            }

            return peer;
        }
    }

    internal static bool TryNormalizePeer(
        string value,
        out string peer,
        out string error)
    {
        peer = "";
        error = "";
        var text = value.Trim();
        if (text.Contains(' ') || text.Contains('/') || text.Contains('\\'))
        {
            error = "地址格式不正确，应形如 192.168.1.20 或 192.168.1.20:24800。";
            return false;
        }

        string host;
        int port;
        if (text.StartsWith('['))
        {
            var close = text.IndexOf(']');
            if (close < 0)
            {
                error = "IPv6 地址缺少右方括号。";
                return false;
            }

            host = text[1..close];
            port = DefaultPort;
            var rest = text[(close + 1)..];
            if (rest.Length > 0 &&
                (!rest.StartsWith(':') ||
                 !int.TryParse(rest[1..], out port)))
            {
                error = "IPv6 端口格式不正确，应形如 [::1]:24800。";
                return false;
            }
        }
        else
        {
            var separator = text.LastIndexOf(':');
            if (separator < 0)
            {
                host = text;
                port = DefaultPort;
            }
            else
            {
                if (text.Count(ch => ch == ':') > 1)
                {
                    error = "IPv6 地址请使用 [地址]:端口 格式。";
                    return false;
                }

                host = text[..separator];
                if (!int.TryParse(text[(separator + 1)..], out port))
                {
                    error = "端口无效，应形如 192.168.1.20:24800。";
                    return false;
                }
            }
        }

        if (host.Length == 0 || port is < 1 or > 65535)
        {
            error = "地址或端口无效，应形如 192.168.1.20:24800。";
            return false;
        }

        peer = host.Contains(':') ? $"[{host}]:{port}" : $"{host}:{port}";
        return true;
    }

    private static void PauseIfOwnConsole()
    {
        if (!OperatingSystem.IsWindows() ||
            Console.IsInputRedirected ||
            !IsOnlyProcessInConsole())
        {
            return;
        }

        Console.WriteLine();
        Console.WriteLine("MouseBridge 已退出，按任意键关闭窗口...");
        try
        {
            Console.ReadKey(intercept: true);
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static bool IsOnlyProcessInConsole()
    {
        try
        {
            var processes = new uint[8];
            return GetConsoleProcessList(processes, (uint)processes.Length) == 1;
        }
        catch
        {
            return false;
        }
    }

    private static bool CanUseGui()
    {
        return OperatingSystem.IsWindows() &&
               Environment.UserInteractive &&
               !Console.IsInputRedirected &&
               Environment.GetEnvironmentVariable(
                   "MOUSEBRIDGE_CONSOLE_LAUNCHER") != "1";
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetConsoleProcessList(
        [Out] uint[] processList,
        uint processCount);
}
