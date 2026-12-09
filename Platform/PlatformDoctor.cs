using System.Runtime.InteropServices;
using MouseBridge.Platform.Mac;
using MouseBridge.Platform.Windows;
using MouseBridge.Security;

namespace MouseBridge.Platform;

public static class PlatformDoctor
{
    public static int Run(CliOptions options)
    {
        Console.WriteLine($"MouseBridge {App.Version}");
        Console.WriteLine($"OS: {RuntimeInformation.OSDescription}");
        Console.WriteLine($"Runtime: {RuntimeInformation.FrameworkDescription}");
        Console.WriteLine($"Arch: {RuntimeInformation.ProcessArchitecture}");
        Console.WriteLine($"文件接收目录: {options.FileDirectory}");
        Console.WriteLine(options.FileSync
            ? "剪贴板同步: 启用（文件 + 文本）"
            : "剪贴板同步: 已禁用（文件 + 文本）");

        try
        {
            using var identity = LocalIdentity.LoadOrCreate();
            var peers = PeerStore.Load();
            Console.WriteLine($"数据目录: {AppPaths.DataDirectory}");
            Console.WriteLine($"本机指纹: {identity.DisplayFingerprint}");
            Console.WriteLine($"已配对设备: {peers.Count}");
            foreach (var peer in peers.Peers.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
            {
                Console.WriteLine(
                    $"  - {peer.Name} ({peer.Role}) {Fingerprint.Format(peer.Fingerprint)}");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"身份/配对信息读取失败: {ex.Message}");
        }

        if (OperatingSystem.IsWindows())
        {
            Win32.EnableDpiAwareness();
            var left = Win32.GetSystemMetrics(Win32.SM_XVIRTUALSCREEN);
            var top = Win32.GetSystemMetrics(Win32.SM_YVIRTUALSCREEN);
            var width = Win32.GetSystemMetrics(Win32.SM_CXVIRTUALSCREEN);
            var height = Win32.GetSystemMetrics(Win32.SM_CYVIRTUALSCREEN);
            Console.WriteLine($"虚拟桌面: left={left}, top={top}, width={width}, height={height}");
            Console.WriteLine("Windows 提示:");
            Console.WriteLine("  - 若要控制管理员权限窗口，请以管理员身份运行本程序。");
            Console.WriteLine("  - UAC 安全桌面、锁屏和 Ctrl+Alt+Del 无法注入。");
            Console.WriteLine("  - 首次运行如弹出防火墙提示，请允许专用网络访问。");
        }
        else if (OperatingSystem.IsMacOS())
        {
            var bounds = MacNative.CGDisplayBounds(MacNative.CGMainDisplayID());
            Console.WriteLine($"主显示器: {bounds.Size.Width:0} x {bounds.Size.Height:0} points");
            Console.WriteLine(
                $"显示器状态: {(MacPower.IsDisplayAsleep() ? "休眠" : "唤醒")}");
            var trusted = MacNative.AXIsProcessTrusted();
            Console.WriteLine($"辅助功能权限: {(trusted ? "已授予" : "未授予")}");
            if (!trusted)
            {
                Console.WriteLine("  请打开 系统设置 -> 隐私与安全性 -> 辅助功能，");
                Console.WriteLine("  勾选运行本程序的终端（或打包后的 MouseBridge.app），然后重启程序。");
            }
        }
        else
        {
            Console.WriteLine("当前平台不在支持范围内。");
        }

        Console.WriteLine("使用前请确认两台电脑在同一局域网，且 TCP 24800 端口可达。");
        Console.WriteLine("首次连接需双方都加 --pair；之后依赖已保存的证书指纹自动认证。");
        return 0;
    }
}
