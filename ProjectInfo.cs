using System.Diagnostics;

namespace MouseBridge;

public static class ProjectInfo
{
    public const string RepositoryUrl = "https://github.com/suboy1219/MouseBridge";
    public const string ReadmeUrl = RepositoryUrl + "#readme";
    public const string ReleasesUrl = RepositoryUrl + "/releases";
    public const string LatestReleaseApi =
        "https://api.github.com/repos/suboy1219/MouseBridge/releases/latest";

    public static bool IsProjectUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var segments = uri.AbsolutePath.Split(
            '/',
            StringSplitOptions.RemoveEmptyEntries);
        return segments.Length >= 2 &&
               segments[0].Equals("suboy1219", StringComparison.OrdinalIgnoreCase) &&
               segments[1].Equals("MouseBridge", StringComparison.OrdinalIgnoreCase) &&
               segments.All(segment => segment is not "." and not "..");
    }

    public static bool TryOpenUrl(string url, out string error)
    {
        error = "";
        if (!IsProjectUrl(url))
        {
            error = "拒绝打开非项目地址";
            return false;
        }

        try
        {
            var process = Process.Start(new ProcessStartInfo(url)
            {
                UseShellExecute = true
            });
            if (process is null)
            {
                error = "无法启动浏览器";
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
}
