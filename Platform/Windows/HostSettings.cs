using System.Text;
using System.Text.Json;
using MouseBridge.Security;

namespace MouseBridge.Platform.Windows;

internal static class HostSettings
{
    private static readonly object Sync = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private static string SettingsPath => Path.Combine(AppPaths.DataDirectory, "settings.json");

    public static Edge LoadEdge(Edge fallback)
    {
        try
        {
            lock (Sync)
            {
                var values = LoadValues();
                if (!values.TryGetValue("edge", out var value))
                {
                    return fallback;
                }

                return value.ToLowerInvariant() switch
                {
                    "left" => Edge.Left,
                    "right" => Edge.Right,
                    "top" or "up" => Edge.Top,
                    "bottom" or "down" => Edge.Bottom,
                    _ => fallback
                };
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"读取设置失败，使用默认切出方向: {ex.Message}");
            return fallback;
        }
    }

    public static string? LoadPeer()
    {
        try
        {
            lock (Sync)
            {
                return LoadValues().TryGetValue("peer", out var peer) &&
                       !string.IsNullOrWhiteSpace(peer)
                    ? peer
                    : null;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"读取上次连接地址失败: {ex.Message}");
            return null;
        }
    }

    public static void SaveEdge(Edge edge)
    {
        try
        {
            lock (Sync)
            {
                var values = LoadValues();
                values["edge"] = EdgeText(edge);
                SaveValues(values);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"保存设置失败: {ex.Message}");
        }
    }

    public static void SavePeer(string peer)
    {
        try
        {
            lock (Sync)
            {
                var values = LoadValues();
                values["peer"] = peer;
                SaveValues(values);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"保存上次连接地址失败: {ex.Message}");
        }
    }

    private static Dictionary<string, string> LoadValues()
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(SettingsPath))
        {
            return values;
        }

        using var document = JsonDocument.Parse(
            File.ReadAllText(SettingsPath, Encoding.UTF8));
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            return values;
        }

        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String &&
                property.Value.GetString() is { } value)
            {
                values[property.Name] = value;
            }
        }
        return values;
    }

    private static void SaveValues(Dictionary<string, string> values)
    {
        AppPaths.EnsureDataDirectory();
        var json = JsonSerializer.Serialize(values, JsonOptions);
        File.WriteAllText(
            SettingsPath,
            json + Environment.NewLine,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        AppPaths.RestrictFile(SettingsPath);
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
