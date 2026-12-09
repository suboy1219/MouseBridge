using MouseBridge.Platform.Mac;
using MouseBridge.Platform.Windows;

namespace MouseBridge.Clipboard;

public readonly record struct ClipboardFileSnapshot(
    uint ChangeToken,
    string[] Paths,
    bool Valid);

public readonly record struct ClipboardTextSnapshot(
    uint ChangeToken,
    string? Text,
    bool Valid);

public interface IFileClipboard
{
    ClipboardFileSnapshot ReadFiles();

    uint WriteFiles(IReadOnlyList<string> paths);
}

public interface ITextClipboard
{
    uint? TryGetChangeToken();

    ClipboardTextSnapshot ReadText();

    uint WriteText(string text);
}

public static class FileClipboardFactory
{
    public static IFileClipboard? Create(IntPtr windowsOwner = default)
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsFileClipboard(windowsOwner);
        }

        if (OperatingSystem.IsMacOS())
        {
            return MacFileClipboard.EnsureAvailable() ? new MacFileClipboard() : null;
        }

        return null;
    }
}
