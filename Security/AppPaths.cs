namespace MouseBridge.Security;

public static class AppPaths
{
    public static string DataDirectory => ResolveDataDirectory();

    public static string IdentityPath => Path.Combine(DataDirectory, "identity.pfx");

    public static string PeersPath => Path.Combine(DataDirectory, "peers.json");

    public static string ResolveDataDirectory()
    {
        var overridePath = Environment.GetEnvironmentVariable("MOUSEBRIDGE_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(overridePath))
        {
            return Path.GetFullPath(overridePath);
        }

        if (OperatingSystem.IsWindows())
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(local, "MouseBridge");
        }

        if (OperatingSystem.IsMacOS())
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, "Library", "Application Support", "MouseBridge");
        }

        var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (string.IsNullOrWhiteSpace(config))
        {
            config = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".config");
        }
        return Path.Combine(config, "MouseBridge");
    }

    public static void EnsureDataDirectory() => EnsureDirectory(DataDirectory);

    public static void EnsureDirectory(string path)
    {
        Directory.CreateDirectory(path);
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        catch (PlatformNotSupportedException)
        {
            // 某些文件系统不支持 Unix 权限位，保留默认权限。
        }
    }

    public static void RestrictFile(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (PlatformNotSupportedException)
        {
            // 某些文件系统不支持 Unix 权限位，保留默认权限。
        }
    }
}
