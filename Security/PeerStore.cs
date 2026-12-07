using System.Text;
using System.Text.Json;

namespace MouseBridge.Security;

public sealed record PeerRecord(
    string Name,
    string Fingerprint,
    string Role,
    DateTimeOffset LastSeenUtc);

public sealed class PeerStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _path;
    private readonly Dictionary<string, PeerRecord> _peers;

    private PeerStore(string path, Dictionary<string, PeerRecord> peers)
    {
        _path = path;
        _peers = peers;
    }

    public static PeerStore Load(string? path = null)
    {
        path ??= AppPaths.PeersPath;
        if (!File.Exists(path))
        {
            return new PeerStore(path, new Dictionary<string, PeerRecord>(StringComparer.OrdinalIgnoreCase));
        }

        try
        {
            var json = File.ReadAllText(path, Encoding.UTF8);
            var records = JsonSerializer.Deserialize<PeerRecord[]>(json, JsonOptions) ?? [];
            var peers = new Dictionary<string, PeerRecord>(StringComparer.OrdinalIgnoreCase);
            foreach (var record in records)
            {
                if (record is null)
                {
                    throw new InvalidDataException($"配对记录包含空项: {path}");
                }
                var fingerprint = Fingerprint.Normalize(record.Fingerprint);
                if (!IsHexFingerprint(fingerprint))
                {
                    throw new InvalidDataException($"配对记录中的证书指纹非法: {record.Fingerprint}");
                }
                peers[fingerprint] = record with { Fingerprint = fingerprint };
            }
            return new PeerStore(path, peers);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"配对记录损坏: {path}", ex);
        }
    }

    public int Count => _peers.Count;

    public IReadOnlyCollection<PeerRecord> Peers => _peers.Values.ToArray();

    public bool IsTrusted(string fingerprint) =>
        _peers.ContainsKey(Fingerprint.Normalize(fingerprint));

    public PeerRecord? Find(string fingerprint) =>
        _peers.GetValueOrDefault(Fingerprint.Normalize(fingerprint));

    public void Trust(string fingerprint, string name, string role)
    {
        var normalized = Fingerprint.Normalize(fingerprint);
        if (!IsHexFingerprint(normalized))
        {
            throw new ArgumentException("证书指纹必须是 32 字节的 SHA-256", nameof(fingerprint));
        }
        _peers[normalized] = new PeerRecord(name, normalized, role, DateTimeOffset.UtcNow);
    }

    public void Save()
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
        {
            AppPaths.EnsureDirectory(directory);
        }

        var json = JsonSerializer.Serialize(
            _peers.Values.OrderBy(peer => peer.Name, StringComparer.OrdinalIgnoreCase).ToArray(),
            JsonOptions);
        var temporaryPath = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temporaryPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        AppPaths.RestrictFile(temporaryPath);
        File.Move(temporaryPath, _path, overwrite: true);
        AppPaths.RestrictFile(_path);
    }

    private static bool IsHexFingerprint(string value)
    {
        if (value.Length != 64)
        {
            return false;
        }

        foreach (var character in value)
        {
            if (!Uri.IsHexDigit(character))
            {
                return false;
            }
        }
        return true;
    }
}
