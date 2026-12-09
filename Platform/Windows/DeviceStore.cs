using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MouseBridge.Security;

namespace MouseBridge.Platform.Windows;

internal sealed class KnownDevice
{
    public string Name { get; set; } = "";
    public string Endpoint { get; set; } = "";
    public DateTimeOffset LastUsedUtc { get; set; }

    [JsonIgnore]
    public string ListText
    {
        get
        {
            var name = string.IsNullOrWhiteSpace(Name) ? "未命名 Mac" : Name.Trim();
            return $"{name}    —    {Endpoint}";
        }
    }
}

internal static class DeviceStore
{
    private const int MaxDevices = 20;
    private static readonly object Sync = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private static string DevicesPath =>
        Path.Combine(AppPaths.DataDirectory, "devices.json");

    public static IReadOnlyList<KnownDevice> Load()
    {
        lock (Sync)
        {
            return LoadCore(seedFromSettings: true);
        }
    }

    public static void Record(string endpoint, string? name = null)
    {
        var trimmedEndpoint = endpoint.Trim();
        if (trimmedEndpoint.Length == 0)
        {
            return;
        }

        try
        {
            lock (Sync)
            {
                var devices = LoadCore(seedFromSettings: true);
                var device = devices.FirstOrDefault(item =>
                    item.Endpoint.Equals(trimmedEndpoint, StringComparison.OrdinalIgnoreCase));
                if (device is null)
                {
                    device = new KnownDevice { Endpoint = trimmedEndpoint };
                    devices.Insert(0, device);
                }

                if (!string.IsNullOrWhiteSpace(name))
                {
                    var trimmedName = name.Trim();
                    device.Name = trimmedName.Length > 64
                        ? trimmedName[..64]
                        : trimmedName;
                }
                device.LastUsedUtc = DateTimeOffset.UtcNow;

                var ordered = devices
                    .OrderByDescending(item => item.LastUsedUtc)
                    .Take(MaxDevices)
                    .ToList();
                Save(ordered);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"保存 Mac 列表失败: {ex.Message}");
        }
    }

    public static void Remove(string endpoint)
    {
        try
        {
            lock (Sync)
            {
                var devices = LoadCore(seedFromSettings: true)
                    .Where(item => !item.Endpoint.Equals(
                        endpoint,
                        StringComparison.OrdinalIgnoreCase))
                    .ToList();
                Save(devices);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"更新 Mac 列表失败: {ex.Message}");
        }
    }

    private static List<KnownDevice> LoadCore(bool seedFromSettings)
    {
        var devices = new List<KnownDevice>();
        var fileExists = File.Exists(DevicesPath);
        try
        {
            if (fileExists)
            {
                var json = File.ReadAllText(DevicesPath, Encoding.UTF8);
                devices = JsonSerializer.Deserialize<List<KnownDevice>>(json, JsonOptions) ?? [];
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"读取 Mac 列表失败，使用空列表: {ex.Message}");
            devices = [];
        }

        devices = devices
            .Where(item => !string.IsNullOrWhiteSpace(item.Endpoint))
            .GroupBy(item => item.Endpoint, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(item => item.LastUsedUtc).First())
            .OrderByDescending(item => item.LastUsedUtc)
            .ToList();

        if (devices.Count == 0 && seedFromSettings && !fileExists)
        {
            var savedPeer = HostSettings.LoadPeer();
            if (!string.IsNullOrWhiteSpace(savedPeer))
            {
                devices.Add(new KnownDevice
                {
                    Name = "上次使用的 Mac",
                    Endpoint = savedPeer,
                    LastUsedUtc = DateTimeOffset.UtcNow
                });
            }
        }

        return devices;
    }

    private static void Save(List<KnownDevice> devices)
    {
        AppPaths.EnsureDataDirectory();
        var json = JsonSerializer.Serialize(devices, JsonOptions);
        File.WriteAllText(
            DevicesPath,
            json + Environment.NewLine,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        AppPaths.RestrictFile(DevicesPath);
    }
}
