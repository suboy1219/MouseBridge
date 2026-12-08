using System.Text;

namespace MouseBridge.Transfer;

public static class PortableNames
{
    private const int MaxComponentChars = 200;
    private const int MaxComponentBytes = 240;

    private static readonly HashSet<string> WindowsReserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CLOCK$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public static string SanitizeComponent(string value, string fallback = "item")
    {
        if (string.IsNullOrEmpty(value))
        {
            return fallback;
        }

        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            if (char.IsControl(character) ||
                character is '/' or '\\' or '<' or '>' or ':' or '"' or '|' or '?' or '*')
            {
                builder.Append('_');
            }
            else
            {
                builder.Append(character);
            }
        }

        var result = builder.ToString().TrimEnd(' ', '.');
        if (result.Length == 0 || result is "." or "..")
        {
            return fallback;
        }

        result = Truncate(result);
        var baseName = result.Split('.')[0];
        if (WindowsReserved.Contains(baseName))
        {
            result = "_" + result;
        }

        return result;
    }

    public static bool IsPortableComponent(string value)
    {
        if (string.IsNullOrEmpty(value) ||
            value is "." or ".." ||
            value != SanitizeComponent(value, "\u0001"))
        {
            return false;
        }

        var baseName = value.Split('.')[0];
        return !WindowsReserved.Contains(baseName) &&
               Encoding.UTF8.GetByteCount(value) <= MaxComponentBytes;
    }

    public static string MakeUnique(string requested, HashSet<string> used)
    {
        if (used.Add(requested))
        {
            return requested;
        }

        var extension = Path.GetExtension(requested);
        var stem = extension.Length == 0
            ? requested
            : requested[..^extension.Length];
        for (var suffix = 2; suffix < 10_000; suffix++)
        {
            var suffixText = $" ({suffix})";
            var maxStemChars = Math.Max(
                1,
                MaxComponentChars - suffixText.Length - extension.Length);
            var maxStemBytes = Math.Max(
                1,
                MaxComponentBytes -
                Encoding.UTF8.GetByteCount(suffixText + extension));
            var fittedStem = TruncateToFit(stem, maxStemChars, maxStemBytes)
                .TrimEnd(' ', '.');
            if (fittedStem.Length == 0)
            {
                fittedStem = "item";
            }
            var candidate = $"{fittedStem}{suffixText}{extension}";
            if (used.Add(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("无法为重名文件生成唯一名称");
    }

    private static string TruncateToFit(string value, int maxChars, int maxBytes)
    {
        var result = value.Length > maxChars ? value[..maxChars] : value;
        while (result.Length > 0 &&
               Encoding.UTF8.GetByteCount(result) > maxBytes)
        {
            result = result[..^1];
        }
        if (result.Length > 0 && char.IsHighSurrogate(result[^1]))
        {
            result = result[..^1];
        }
        return result;
    }

    private static string Truncate(string value)
    {
        if (value.Length <= MaxComponentChars &&
            Encoding.UTF8.GetByteCount(value) <= MaxComponentBytes)
        {
            return value;
        }

        var extension = Path.GetExtension(value);
        if (extension.Length > 32)
        {
            extension = "";
        }

        var stem = extension.Length == 0 ? value : value[..^extension.Length];
        var maxStemChars = Math.Max(1, MaxComponentChars - extension.Length);
        if (stem.Length > maxStemChars)
        {
            stem = stem[..maxStemChars];
        }

        while (stem.Length > 0 &&
               Encoding.UTF8.GetByteCount(stem + extension) > MaxComponentBytes)
        {
            stem = stem[..^1];
        }
        if (stem.Length > 0 && char.IsHighSurrogate(stem[^1]))
        {
            stem = stem[..^1];
        }

        stem = stem.TrimEnd(' ', '.');
        return (stem.Length == 0 ? "item" : stem) + extension;
    }
}
