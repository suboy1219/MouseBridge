using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace MouseBridge.Security;

public static class Fingerprint
{
    public static string Of(X509Certificate2 certificate) => OfRaw(certificate.RawData);

    public static string OfRaw(byte[] rawCertificate) =>
        Convert.ToHexString(SHA256.HashData(rawCertificate)).ToLowerInvariant();

    public static string Normalize(string value) =>
        value.Replace(":", "", StringComparison.Ordinal)
            .Replace("-", "", StringComparison.Ordinal)
            .Replace(" ", "", StringComparison.Ordinal)
            .Trim()
            .ToLowerInvariant();

    public static string Format(string value)
    {
        var normalized = Normalize(value);
        if (normalized.Length == 0)
        {
            return "";
        }

        var parts = new string[(normalized.Length + 1) / 2];
        for (var i = 0; i < parts.Length; i++)
        {
            parts[i] = normalized.Substring(i * 2, Math.Min(2, normalized.Length - i * 2));
        }
        return string.Join(":", parts).ToUpperInvariant();
    }
}
