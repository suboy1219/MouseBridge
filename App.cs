using System.Text;
using MouseBridge.Platform;
using MouseBridge.Security;

namespace MouseBridge;

public static class App
{
    public static string Version { get; } = ResolveVersion();

    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            return await RunCoreAsync(args);
        }
        catch (OperationCanceledException)
        {
            Log.Info("已停止");
            return 0;
        }
        catch (HelpRequestedException)
        {
            PrintUsage();
            return 0;
        }
        catch (Exception ex)
        {
            Log.Error(ex.Message);
            if (Log.Verbose)
            {
                Log.Error(ex.ToString());
            }
            return 1;
        }
    }

    private static async Task<int> RunCoreAsync(string[] args)
    {
        if (args.Length == 0)
        {
            if (OperatingSystem.IsWindows())
            {
                return await InteractiveStartup.RunAsync();
            }

            PrintUsage();
            return 1;
        }

        if (args[0] is "-h" or "--help" or "help")
        {
            PrintUsage();
            return 0;
        }

        if (args[0] == "--version" || args[0] == "version")
        {
            Console.WriteLine($"MouseBridge {Version}");
            return 0;
        }

        var command = args[0].ToLowerInvariant();
        if (command == "check-update")
        {
            return await UpdateChecker.RunCliAsync(args.Skip(1).ToArray());
        }

        var options = CliOptions.Parse(args.Skip(1).ToArray());
        Log.Verbose = options.Verbose;

        switch (command)
        {
            case "host":
            {
                if (options.Peer is null)
                {
                    Log.Error("host 需要 --peer <ip:port>");
                    PrintUsage();
                    return 1;
                }

                return await PlatformHost.RunAsync(options);
            }
            case "client":
            {
                return await PlatformClient.RunAsync(options);
            }
            case "doctor":
            {
                return PlatformDoctor.Run(options);
            }
            case "selftest":
            {
                return SelfTest.Run();
            }
            default:
            {
                Log.Error($"未知命令: {command}");
                PrintUsage();
                return 1;
            }
        }
    }

    internal static void PrintUsage()
    {
        Console.WriteLine(
            $"""
            MouseBridge {Version} - 跨 Windows/macOS 的软件 KVM (PoC)

            用法:
              MouseBridge                      Windows 上显示 Mac 选择窗口
              MouseBridge host   --peer <ip:port> [选项]
              MouseBridge client [--bind <ip:port>] [选项]
              MouseBridge doctor
              MouseBridge selftest
              MouseBridge check-update [--json]

            host:
              在接着鼠标键盘的电脑上运行，捕获输入并连接客户端。
              键盘跟随鼠标所在电脑：鼠标在本机时控制本机，进入客户端后转发给客户端。
              --peer <ip:port>       客户端地址，例如 192.168.1.20:24800
              --edge left|right|top|bottom
                                     切出边缘，默认 right；未指定时用托盘保存值
              --physical-modifiers   Ctrl 保持 Ctrl，不映射为 macOS Command
              --pair                 首次配对，启动时提示输入客户端显示的配对码
              --file-dir <目录>      接收文件的落盘目录，默认 ~/Downloads/MouseBridge
              --no-file-sync         禁用剪贴板同步（文件与文字）
              --no-tray              不显示 Windows 托盘图标
              --no-hooks             调试：不安装键鼠钩子，仅测试连接/托盘

            client:
              在另一台电脑上运行，监听连接并注入输入。
              --bind <ip:port>       监听地址，默认 0.0.0.0:24800
              --physical-modifiers   Ctrl 保持 Ctrl，不映射为 macOS Command
              --dry-run              只打印收到的输入事件，不注入（单机调试）
              --pair                 进入 10 分钟配对模式并显示 8 位配对码
              --file-dir <目录>      接收文件的落盘目录，默认 ~/Downloads/MouseBridge
              --no-file-sync         禁用剪贴板同步（文件与文字）
              --allow-system-sleep   macOS 客户端不阻止系统空闲休眠（触边唤醒将失效）

            通用:
              --verbose              输出调试日志
              -h, --help             显示帮助
              --version              显示版本

            返回: 在客户端滑回相邻边界边缘，或按 Ctrl + Alt + Space
            安全: TLS 双向证书 + 一次性配对码；首次连接需双方都加 --pair。
            项目主页: {ProjectInfo.RepositoryUrl}
            """);
    }

    private static string ResolveVersion()
    {
        var version = typeof(App).Assembly.GetName().Version;
        if (version is null)
        {
            return "0.0.0";
        }
        return version.Build >= 0
            ? $"{version.Major}.{version.Minor}.{version.Build}"
            : $"{version.Major}.{version.Minor}";
    }

    public static string PromptPairingCode()
    {
        Console.Write("请输入客户端显示的 8 位配对码（输入隐藏）: ");
        var raw = new StringBuilder();
        if (Console.IsInputRedirected)
        {
            var line = Console.ReadLine();
            if (line is null)
            {
                throw new OperationCanceledException("没有读到配对码");
            }
            raw.Append(line);
        }
        else
        {
            while (true)
            {
                var key = Console.ReadKey(intercept: true);
                if (key.Key == ConsoleKey.Enter)
                {
                    Console.WriteLine();
                    break;
                }
                if (key.Key == ConsoleKey.Escape)
                {
                    Console.WriteLine();
                    throw new OperationCanceledException("已取消配对");
                }
                if (key.Key == ConsoleKey.Backspace)
                {
                    if (raw.Length > 0)
                    {
                        raw.Length--;
                        Console.Write("\b \b");
                    }
                    continue;
                }
                if (!char.IsControl(key.KeyChar) && raw.Length < 16)
                {
                    raw.Append(key.KeyChar);
                    Console.Write('*');
                }
            }
        }

        if (!Pairing.TryNormalizeCode(raw.ToString(), out var normalized))
        {
            throw new ArgumentException(
                $"配对码格式不正确，应为 {Pairing.CodeLength} 位（可带一个连字符）。");
        }
        return normalized;
    }
}

public sealed class CliOptions
{
    public string? Peer { get; private init; }
    public string Bind { get; private init; } = "0.0.0.0:24800";
    public Edge Edge { get; private init; } = Edge.Right;
    public bool EdgeSpecified { get; private init; }
    public bool CtrlAsCommand { get; private init; } = true;
    public bool Pair { get; private init; }
    public bool NoTray { get; private init; }
    public bool NoHooks { get; private init; }
    public bool DryRun { get; private init; }
    public bool Verbose { get; private init; }
    public bool FileSync { get; private init; } = true;
    public bool AllowSystemSleep { get; private init; }
    public string FileDirectory { get; private init; } = DefaultFileDirectory();
    public bool FileDirectorySpecified { get; private init; }

    public static CliOptions Parse(string[] args)
    {
        string? peer = null;
        var bind = "0.0.0.0:24800";
        var edge = Edge.Right;
        var edgeSpecified = false;
        var ctrlAsCommand = true;
        var pair = false;
        var noTray = false;
        var noHooks = false;
        var dryRun = false;
        var verbose = false;
        var fileSync = true;
        var allowSystemSleep = false;
        var fileDirectory = DefaultFileDirectory();
        var fileDirectorySpecified = false;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            string Next()
            {
                if (i + 1 >= args.Length)
                {
                    throw new ArgumentException($"{arg} 缺少参数");
                }
                return args[++i];
            }

            switch (arg)
            {
                case "--peer":
                    peer = Next();
                    break;
                case "--bind":
                    bind = Next();
                    break;
                case "--edge":
                    edge = Next().ToLowerInvariant() switch
                    {
                        "left" => Edge.Left,
                        "right" => Edge.Right,
                        "top" or "up" => Edge.Top,
                        "bottom" or "down" => Edge.Bottom,
                        var value => throw new ArgumentException(
                            $"--edge 只能是 left、right、top/up 或 bottom/down: {value}")
                    };
                    edgeSpecified = true;
                    break;
                case "--physical-modifiers":
                    ctrlAsCommand = false;
                    break;
                case "--pair":
                    pair = true;
                    break;
                case "--no-tray":
                    noTray = true;
                    break;
                case "--no-hooks":
                    noHooks = true;
                    break;
                case "--dry-run":
                    dryRun = true;
                    break;
                case "--file-dir":
                    fileDirectory = ResolveDirectory(Next());
                    fileDirectorySpecified = true;
                    break;
                case "--no-file-sync":
                    fileSync = false;
                    break;
                case "--allow-system-sleep":
                    allowSystemSleep = true;
                    break;
                case "--verbose":
                case "-v":
                    verbose = true;
                    break;
                case "-h":
                case "--help":
                    throw new HelpRequestedException();
                default:
                    throw new ArgumentException($"未知参数: {arg}");
            }
        }

        return new CliOptions
        {
            Peer = peer,
            Bind = bind,
            Edge = edge,
            EdgeSpecified = edgeSpecified,
            CtrlAsCommand = ctrlAsCommand,
            Pair = pair,
            NoTray = noTray,
            NoHooks = noHooks,
            DryRun = dryRun,
            Verbose = verbose,
            FileSync = fileSync,
            AllowSystemSleep = allowSystemSleep,
            FileDirectory = fileDirectory,
            FileDirectorySpecified = fileDirectorySpecified
        };
    }

    private static string DefaultFileDirectory()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.GetFullPath(Path.Combine(home, "Downloads", "MouseBridge"));
    }

    private static string ResolveDirectory(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("--file-dir 不能为空");
        }

        var expanded = value.Trim();
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (expanded == "~")
        {
            expanded = home;
        }
        else if (expanded.StartsWith("~/", StringComparison.Ordinal) ||
                 expanded.StartsWith("~\\", StringComparison.Ordinal))
        {
            expanded = Path.Combine(home, expanded[2..]);
        }
        else
        {
            expanded = Environment.ExpandEnvironmentVariables(expanded);
        }

        return Path.GetFullPath(expanded);
    }
}

public sealed class HelpRequestedException : Exception;
