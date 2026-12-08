using System.Text;
using System.Text.Json;
using MouseBridge.Security;

namespace MouseBridge.Platform.Windows;

internal static class HostSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private static string SettingsPath => Path.Combine(AppPaths.DataDirectory, "settings.json");

    public static Edge LoadEdge(Edge fallback)
    {
        try
        {
            if (!File.Exists(SettingsPath))
            {
                return fallback;
            }

            using var document = JsonDocument.Parse(
                File.ReadAllText(SettingsPath, Encoding.UTF8));
            if (!document.RootElement.TryGetProperty("edge", out var element) ||
                element.ValueKind != JsonValueKind.String)
            {
                return fallback;
            }

            return element.GetString()?.ToLowerInvariant() switch
            {
                "left" => Edge.Left,
                "right" => Edge.Right,
                "top" or "up" => Edge.Top,
                "bottom" or "down" => Edge.Bottom,
                _ => fallback
            };
        }
        catch (Exception ex)
        {
            Log.Warn($"读取设置失败，使用默认切出方向: {ex.Message}");
            return fallback;
        }
    }

    public static void SaveEdge(Edge edge)
    {
        try
        {
            AppPaths.EnsureDataDirectory();
            var json = JsonSerializer.Serialize(
                new Dictionary<string, string> { ["edge"] = EdgeText(edge) },
                JsonOptions);
            File.WriteAllText(
                SettingsPath,
                json + Environment.NewLine,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            AppPaths.RestrictFile(SettingsPath);
        }
        catch (Exception ex)
        {
            Log.Warn($"保存设置失败: {ex.Message}");
        }
    }

    private static string EdgeText(Edge edge) => edge switch
    {
        Edge.Left => "left",
        Edge.Right => "right",
        Edge.Top => "top",
        Edge.Bottom => "bottom",
        _ => "right"
    };
}
