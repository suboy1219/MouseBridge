using System.Globalization;
using System.Net;
using System.Text.Json;

namespace MouseBridge;

public enum UpdateStatus
{
    UpdateAvailable,
    UpToDate,
    NoRelease,
    Error
}

public sealed record UpdateCheckResult(
    UpdateStatus Status,
    string CurrentVersion,
    string? LatestVersion,
    string? ReleaseUrl,
    string Message)
{
    public string StatusText => Status switch
    {
        UpdateStatus.UpdateAvailable => "update",
        UpdateStatus.UpToDate => "latest",
        UpdateStatus.NoRelease => "none",
        UpdateStatus.Error => "error",
        _ => "error"
    };

    public string ToJson()
    {
        return JsonSerializer.Serialize(new Dictionary<string, string?>
        {
            ["status"] = StatusText,
            ["current"] = CurrentVersion,
            ["latest"] = LatestVersion,
            ["release_url"] = ReleaseUrl,
            ["message"] = Message
        });
    }
}

public static class UpdateChecker
{
    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(10)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"MouseBridge/{App.Version}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        return client;
    }

    public static async Task<UpdateCheckResult> CheckAsync(
        CancellationToken cancellationToken = default)
    {
        return await CheckAsync(
            Http,
            ProjectInfo.LatestReleaseApi,
            cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<UpdateCheckResult> CheckAsync(
        HttpClient client,
        string apiUrl,
        CancellationToken cancellationToken = default)
    {
        var currentText = App.Version;
        var current = ParseVersion(currentText);
        if (current is null)
        {
            return Error(currentText, "无法读取当前版本号。");
        }

        try
        {
            using var response = await client.GetAsync(
                apiUrl,
                cancellationToken).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new UpdateCheckResult(
                    UpdateStatus.NoRelease,
                    currentText,
                    null,
                    ProjectInfo.ReleasesUrl,
                    "暂无正式发布版。");
            }

            if (response.StatusCode is HttpStatusCode.Forbidden or
                HttpStatusCode.TooManyRequests)
            {
                return Error(
                    currentText,
                    $"GitHub 限流或拒绝请求（HTTP {(int)response.StatusCode}），请稍后再试。");
            }

            if (!response.IsSuccessStatusCode)
            {
                return Error(
                    currentText,
                    $"GitHub 返回 HTTP {(int)response.StatusCode}。");
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken)
                .ConfigureAwait(false);
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var draft = root.TryGetProperty("draft", out var draftElement) &&
                        draftElement.ValueKind == JsonValueKind.True;
            var prerelease = root.TryGetProperty("prerelease", out var prereleaseElement) &&
                             prereleaseElement.ValueKind == JsonValueKind.True;
            if (draft || prerelease)
            {
                return new UpdateCheckResult(
                    UpdateStatus.NoRelease,
                    currentText,
                    null,
                    ProjectInfo.ReleasesUrl,
                    "暂无正式发布版。");
            }

            var tag = root.TryGetProperty("tag_name", out var tagElement)
                ? tagElement.GetString()
                : null;
            var latest = ParseVersion(tag);
            if (latest is null)
            {
                return Error(currentText, "GitHub 返回的发布版本号无效。");
            }

            var latestText = FormatVersion(latest);
            var releaseUrl = root.TryGetProperty("html_url", out var urlElement) &&
                             ProjectInfo.IsProjectUrl(urlElement.GetString())
                ? urlElement.GetString()!
                : ProjectInfo.ReleasesUrl;
            var comparison = latest.CompareTo(current);
            if (comparison > 0)
            {
                return new UpdateCheckResult(
                    UpdateStatus.UpdateAvailable,
                    currentText,
                    latestText,
                    releaseUrl,
                    $"发现新版本 v{latestText}（当前 v{currentText}）。");
            }

            var message = comparison == 0
                ? $"当前已是最新版本（v{currentText}）。"
                : $"当前版本 v{currentText} 高于最新正式版 v{latestText}。";
            return new UpdateCheckResult(
                UpdateStatus.UpToDate,
                currentText,
                latestText,
                ProjectInfo.ReleasesUrl,
                message);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Error(currentText, "检测更新超时（10 秒），请检查网络后重试。");
        }
        catch (OperationCanceledException)
        {
            return Error(currentText, "检测更新已取消。");
        }
        catch (HttpRequestException ex)
        {
            return Error(currentText, $"网络请求失败：{ex.Message}");
        }
        catch (JsonException)
        {
            return Error(currentText, "GitHub 返回的数据无法解析。");
        }
        catch (Exception ex)
        {
            return Error(currentText, $"检测更新失败：{ex.Message}");
        }
    }

    public static async Task<int> RunCliAsync(string[] args)
    {
        var json = false;
        foreach (var arg in args)
        {
            if (arg == "--json")
            {
                json = true;
                continue;
            }

            Console.Error.WriteLine($"未知参数: {arg}");
            return 1;
        }

        var result = await CheckAsync().ConfigureAwait(false);
        if (json)
        {
            Console.WriteLine(result.ToJson());
        }
        else
        {
            Console.WriteLine(result.Message);
            if (result.LatestVersion is not null)
            {
                Console.WriteLine(
                    $"当前版本: v{result.CurrentVersion}，最新正式版: v{result.LatestVersion}");
            }
            if (result.ReleaseUrl is not null)
            {
                Console.WriteLine($"发布页: {result.ReleaseUrl}");
            }
        }

        return result.Status == UpdateStatus.Error ? 1 : 0;
    }

    internal static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var value = text.Trim();
        if (value.StartsWith('v') || value.StartsWith('V'))
        {
            value = value[1..];
        }
        if (value.Length == 0 || value.Contains('-') || value.Contains('+'))
        {
            return null;
        }

        var parts = value.Split('.');
        if (parts.Length is < 2 or > 4)
        {
            return null;
        }

        var numbers = new int[4];
        for (var index = 0; index < parts.Length; index++)
        {
            if (!int.TryParse(
                    parts[index],
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var number) ||
                number < 0)
            {
                return null;
            }
            numbers[index] = number;
        }

        return new Version(numbers[0], numbers[1], numbers[2], numbers[3]);
    }

    internal static string FormatVersion(Version version) =>
        version.Revision > 0
            ? $"{version.Major}.{version.Minor}.{version.Build}.{version.Revision}"
            : $"{version.Major}.{version.Minor}.{version.Build}";

    private static UpdateCheckResult Error(string current, string message) =>
        new(
            UpdateStatus.Error,
            current,
            null,
            ProjectInfo.ReleasesUrl,
            message);
}
