using System.Text;

namespace MouseBridge;

public static class StartupCommand
{
    public static string Build(
        string executable,
        string peer,
        bool fileSync,
        string? fileDirectory)
    {
        var parts = new List<string>
        {
            Quote(executable),
            "host",
            "--peer",
            Quote(peer)
        };
        if (!fileSync)
        {
            parts.Add("--no-file-sync");
        }
        if (!string.IsNullOrWhiteSpace(fileDirectory))
        {
            parts.Add("--file-dir");
            parts.Add(Quote(fileDirectory));
        }
        return string.Join(' ', parts);
    }

    public static string Quote(string value)
    {
        if (value.Length == 0)
        {
            return "\"\"";
        }
        if (!value.Any(ch => char.IsWhiteSpace(ch) || ch == '"'))
        {
            return value;
        }

        var builder = new StringBuilder("\"");
        var backslashes = 0;
        foreach (var ch in value)
        {
            if (ch == '\\')
            {
                backslashes++;
                continue;
            }
            if (ch == '"')
            {
                builder.Append('\\', backslashes * 2 + 1);
                builder.Append('"');
                backslashes = 0;
                continue;
            }
            if (backslashes > 0)
            {
                builder.Append('\\', backslashes);
                backslashes = 0;
            }
            builder.Append(ch);
        }
        if (backslashes > 0)
        {
            builder.Append('\\', backslashes * 2);
        }
        builder.Append('"');
        return builder.ToString();
    }
}
