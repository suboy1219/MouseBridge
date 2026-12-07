using System.Text;
using MouseBridge.Platform;
using MouseBridge.Security;

namespace MouseBridge;

public static class App
{
    public const string Version = "0.2.1";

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
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintUsage();
            return args.Length == 0 ? 1 : 0;
        }

        if (args[0] == "--version" || args[0] == "version")
        {
            Console.WriteLine($"MouseBridge {Version}");
            return 0;
        }

        var command = args[0].ToLowerInvariant();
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

    private static void PrintUsage()
    {
        Console.WriteLine(
            $"""
            MouseBridge {Version} - 跨 Windows/macOS 的软件 KVM (PoC)

            用法:
              MouseBridge host   --peer <ip:port> [选项]
              MouseBridge client [--bind <ip:port>] [选项]
              MouseBridge doctor
              MouseBridge selftest

            host:
              在接着鼠标键盘的电脑上运行，捕获输入并连接客户端。
              键盘跟随鼠标所在电脑：鼠标在本机时控制本机，进入客户端后转发给客户端。
              --peer <ip:port>       客户端地址，例如 192.168.1.20:24800
              --edge right|left      从哪一侧屏幕边缘切出，默认 right
              --physical-modifiers   Ctrl 保持 Ctrl，不映射为 macOS Command
              --pair                 首次配对，启动时提示输入客户端显示的配对码
              --no-tray              不显示 Windows 托盘图标
              --no-hooks             调试：不安装键鼠钩子，仅测试连接/托盘

            client:
              在另一台电脑上运行，监听连接并注入输入。
              --bind <ip:port>       监听地址，默认 0.0.0.0:24800
              --physical-modifiers   Ctrl 保持 Ctrl，不映射为 macOS Command
              --dry-run              只打印收到的输入事件，不注入（单机调试）
              --pair                 进入 10 分钟配对模式并显示 8 位配对码

            通用:
              --verbose              输出调试日志
              -h, --help             显示帮助
              --version              显示版本

            返回: 在客户端滑回相邻边界边缘，或按 Ctrl + Alt + Space
            安全: TLS 双向证书 + 一次性配对码；首次连接需双方都加 --pair。
            """);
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
    public bool CtrlAsCommand { get; private init; } = true;
    public bool Pair { get; private init; }
    public bool NoTray { get; private init; }
    public bool NoHooks { get; private init; }
    public bool DryRun { get; private init; }
    public bool Verbose { get; private init; }

    public static CliOptions Parse(string[] args)
    {
        string? peer = null;
        var bind = "0.0.0.0:24800";
        var edge = Edge.Right;
        var ctrlAsCommand = true;
        var pair = false;
        var noTray = false;
        var noHooks = false;
        var dryRun = false;
        var verbose = false;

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
                        var value => throw new ArgumentException($"--edge 只能是 left 或 right: {value}")
                    };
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
            CtrlAsCommand = ctrlAsCommand,
            Pair = pair,
            NoTray = noTray,
            NoHooks = noHooks,
            DryRun = dryRun,
            Verbose = verbose
        };
    }
}

public sealed class HelpRequestedException : Exception;
