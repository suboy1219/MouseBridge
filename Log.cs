namespace MouseBridge;

public static class Log
{
    private static readonly object Gate = new();

    public static bool Verbose { get; set; }

    public static void Info(string message) => Write(Console.Out, "INFO", message);

    public static void Warn(string message) => Write(Console.Error, "WARN", message);

    public static void Error(string message) => Write(Console.Error, "ERR ", message);

    public static void Debug(string message)
    {
        if (Verbose)
        {
            Write(Console.Out, "DBG ", message);
        }
    }

    private static void Write(TextWriter writer, string level, string message)
    {
        lock (Gate)
        {
            writer.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] {level} {message}");
        }
    }
}
