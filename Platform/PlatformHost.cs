using MouseBridge.Platform.Windows;

namespace MouseBridge.Platform;

public static class PlatformHost
{
    public static Task<int> RunAsync(CliOptions options)
    {
        if (OperatingSystem.IsWindows())
        {
            return Task.FromResult(WindowsHost.Run(options));
        }

        if (OperatingSystem.IsMacOS())
        {
            Log.Error("v0.3.5 暂不支持 macOS 作为主机。请把鼠标键盘接在 Windows 电脑上，macOS 作为客户端。");
            Log.Error("macOS 主机捕获计划在下一阶段实现（CGEventTap）。");
            return Task.FromResult(2);
        }

        Log.Error("host 目前只支持 Windows");
        return Task.FromResult(2);
    }
}
