using System.Security.Cryptography;
using System.Text;

namespace MouseBridge.Security;

public static class Pairing
{
    public const int CodeLength = 8;

    private const int NonceLength = 32;
    private const int KdfIterations = 210_000;
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public static string GenerateCode()
    {
        Span<char> code = stackalloc char[CodeLength];
        for (var i = 0; i < code.Length; i++)
        {
            code[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        }
        return new string(code);
    }

    public static string FormatCode(string code) =>
        code.Length == CodeLength ? $"{code[..4]}-{code[4..]}" : code;

    public static string NormalizeCode(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var raw in value)
        {
            if (char.IsWhiteSpace(raw) || raw is '-' or '_')
            {
                continue;
            }

            var character = char.ToUpperInvariant(raw);
            character = character switch
            {
                'O' => '0',
                'I' or 'L' => '1',
                _ => character
            };
            if (Alphabet.Contains(character))
            {
                builder.Append(character);
            }
            else
            {
                throw new FormatException($"配对码包含非法字符: {raw}");
            }
        }

        var normalized = builder.ToString();
        if (normalized.Length != CodeLength)
        {
            throw new FormatException($"配对码应为 {CodeLength} 位");
        }
        return normalized;
    }

    public static bool TryNormalizeCode(string? value, out string normalized)
    {
        try
        {
            normalized = NormalizeCode(value ?? "");
            return true;
        }
        catch (FormatException)
        {
            normalized = "";
            return false;
        }
    }

    public static byte[] CreateNonce() => RandomNumberGenerator.GetBytes(NonceLength);

    public static string ToNonce(byte[] nonce)
    {
        if (nonce.Length != NonceLength)
        {
            throw new ArgumentException("nonce 必须是 32 字节", nameof(nonce));
        }
        return Convert.ToBase64String(nonce);
    }

    public static byte[] FromNonce(string value)
    {
        var nonce = Convert.FromBase64String(value);
        if (nonce.Length != NonceLength)
        {
            throw new FormatException("nonce 必须是 32 字节");
        }
        return nonce;
    }

    public static byte[] BuildTranscript(
        string clientFingerprint,
        string hostFingerprint,
        byte[] clientNonce,
        byte[] hostNonce,
        string clientName,
        string hostName)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write((byte)1);
        WriteBlob(writer, Convert.FromHexString(Fingerprint.Normalize(clientFingerprint)));
        WriteBlob(writer, Convert.FromHexString(Fingerprint.Normalize(hostFingerprint)));
        WriteBlob(writer, clientNonce);
        WriteBlob(writer, hostNonce);
        WriteString(writer, clientName);
        WriteString(writer, hostName);
        writer.Flush();
        return stream.ToArray();
    }

    public static byte[] DeriveKey(string code, byte[] transcript) =>
        Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(NormalizeCode(code)),
            transcript,
            KdfIterations,
            HashAlgorithmName.SHA256,
            32);

    public static byte[] ComputeProof(byte[] key, string role, byte[] transcript)
    {
        using var hmac = new HMACSHA256(key);
        using var stream = new MemoryStream();
        var roleBytes = Encoding.UTF8.GetBytes(role);
        stream.Write(roleBytes);
        stream.Write(transcript);
        return hmac.ComputeHash(stream.ToArray());
    }

    public static bool VerifyProof(byte[] key, string role, byte[] transcript, byte[] proof)
    {
        var expected = ComputeProof(key, role, transcript);
        return proof.Length == expected.Length &&
               CryptographicOperations.FixedTimeEquals(expected, proof);
    }

    private static void WriteBlob(BinaryWriter writer, byte[] value)
    {
        writer.Write((ushort)value.Length);
        writer.Write(value);
    }

    private static void WriteString(BinaryWriter writer, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        writer.Write((ushort)bytes.Length);
        writer.Write(bytes);
    }
}
