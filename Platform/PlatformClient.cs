using MouseBridge.Platform.Mac;
using MouseBridge.Platform.Windows;

namespace MouseBridge.Platform;

public static class PlatformClient
{
    public static Task<int> RunAsync(CliOptions options)
    {
        if (OperatingSystem.IsWindows())
        {
            return WindowsClient.RunAsync(options);
        }

        if (OperatingSystem.IsMacOS())
        {
            return MacClient.RunAsync(options);
        }

        Log.Error("client 目前只支持 Windows 和 macOS");
        return Task.FromResult(2);
    }
}
