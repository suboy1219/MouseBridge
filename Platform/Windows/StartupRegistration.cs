using Microsoft.Win32;

namespace MouseBridge.Platform.Windows;

internal static class StartupRegistration
{
    private const string RunKeyPath =
        @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "MouseBridge";

    public static bool IsEnabled()
    {
        return !string.IsNullOrWhiteSpace(GetCommand());
    }

    public static string? GetCommand()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(ValueName) as string;
        }
        catch (Exception ex)
        {
            Log.Debug($"读取开机启动设置失败: {ex.Message}");
            return null;
        }
    }

    public static bool Enable(string command, out string error)
    {
        error = "";
        if (!OperatingSystem.IsWindows())
        {
            error = "仅支持 Windows";
            return false;
        }

        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (key is null)
            {
                error = "无法打开当前用户的启动项注册表";
                return false;
            }
            key.SetValue(ValueName, command, RegistryValueKind.String);
            if (!string.Equals(
                    key.GetValue(ValueName) as string,
                    command,
                    StringComparison.Ordinal))
            {
                error = "启动项写入后校验失败";
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static bool Disable(out string error)
    {
        error = "";
        if (!OperatingSystem.IsWindows())
        {
            error = "仅支持 Windows";
            return false;
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
