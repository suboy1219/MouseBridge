using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using static MouseBridge.Platform.Windows.Win32;

namespace MouseBridge.Clipboard;

public sealed class WindowsFileClipboard : IFileClipboard, ITextClipboard
{
    private const uint DragQueryFileCount = 0xFFFFFFFF;
    private static readonly Lazy<IntPtr> OwnerWindow = new(CreateOwnerWindow);
    private readonly IntPtr _ownerWindow;

    public WindowsFileClipboard(IntPtr ownerWindow = default)
    {
        _ownerWindow = ownerWindow != IntPtr.Zero ? ownerWindow : OwnerWindow.Value;
    }

    public ClipboardFileSnapshot ReadFiles()
    {
        var before = GetClipboardSequenceNumber();
        if (!TryOpenClipboard(_ownerWindow))
        {
            return new ClipboardFileSnapshot(before, [], Valid: false);
        }

        try
        {
            if (!IsClipboardFormatAvailable(CF_HDROP))
            {
                return new ClipboardFileSnapshot(before, [], Valid: true);
            }

            var handle = GetClipboardData(CF_HDROP);
            if (handle == IntPtr.Zero)
            {
                return new ClipboardFileSnapshot(before, [], Valid: false);
            }

            var count = DragQueryFileW(handle, DragQueryFileCount, null, 0);
            if (count == 0)
            {
                return new ClipboardFileSnapshot(before, [], Valid: true);
            }

            var paths = new List<string>((int)Math.Min(count, 1024));
            for (uint i = 0; i < count; i++)
            {
                var length = DragQueryFileW(handle, i, null, 0);
                if (length == 0)
                {
                    continue;
                }

                var buffer = new StringBuilder((int)length + 1);
                if (DragQueryFileW(handle, i, buffer, (uint)buffer.Capacity) > 0)
                {
                    var path = buffer.ToString();
                    if (!string.IsNullOrWhiteSpace(path))
                    {
                        paths.Add(path);
                    }
                }
            }

            var after = GetClipboardSequenceNumber();
            return new ClipboardFileSnapshot(
                after,
                paths.ToArray(),
                Valid: after == before);
        }
        finally
        {
            CloseClipboard();
        }
    }

    public uint WriteFiles(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
        {
            throw new ArgumentException("文件列表不能为空", nameof(paths));
        }

        if (!TryOpenClipboard(_ownerWindow))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "无法打开 Windows 剪贴板");
        }

        try
        {
            var handle = CreateDropFilesHandle(paths);
            if (!EmptyClipboard())
            {
                var error = Marshal.GetLastWin32Error();
                GlobalFree(handle);
                throw new Win32Exception(error, "无法清空 Windows 剪贴板");
            }

            if (SetClipboardData(CF_HDROP, handle) == IntPtr.Zero)
            {
                var error = Marshal.GetLastWin32Error();
                GlobalFree(handle);
                throw new Win32Exception(error, "无法写入 Windows 文件剪贴板");
            }
        }
        finally
        {
            CloseClipboard();
        }

        return GetClipboardSequenceNumber();
    }

    public ClipboardTextSnapshot ReadText()
    {
        var before = GetClipboardSequenceNumber();
        if (!TryOpenClipboard(_ownerWindow))
        {
            return new ClipboardTextSnapshot(before, null, Valid: false);
        }

        try
        {
            if (IsClipboardFormatAvailable(CF_HDROP) ||
                !IsClipboardFormatAvailable(CF_UNICODETEXT))
            {
                return new ClipboardTextSnapshot(before, null, Valid: true);
            }

            var handle = GetClipboardData(CF_UNICODETEXT);
            if (handle == IntPtr.Zero)
            {
                return new ClipboardTextSnapshot(before, null, Valid: false);
            }

            var pointer = GlobalLock(handle);
            if (pointer == IntPtr.Zero)
            {
                return new ClipboardTextSnapshot(before, null, Valid: false);
            }

            string? text;
            try
            {
                text = Marshal.PtrToStringUni(pointer);
            }
            finally
            {
                GlobalUnlock(handle);
            }

            var after = GetClipboardSequenceNumber();
            return new ClipboardTextSnapshot(after, text, Valid: after == before);
        }
        finally
        {
            CloseClipboard();
        }
    }

    public uint? TryGetChangeToken()
    {
        var token = GetClipboardSequenceNumber();
        return token == 0 ? null : token;
    }

    public uint WriteText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!TryOpenClipboard(_ownerWindow))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "无法打开 Windows 剪贴板");
        }

        try
        {
            var textBytes = Encoding.Unicode.GetBytes(text + '\0');
            var handle = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)(uint)textBytes.Length);
            if (handle == IntPtr.Zero)
            {
                throw new Win32Exception(
                    Marshal.GetLastWin32Error(),
                    "无法分配剪贴板内存");
            }

            var pointer = GlobalLock(handle);
            if (pointer == IntPtr.Zero)
            {
                var error = Marshal.GetLastWin32Error();
                GlobalFree(handle);
                throw new Win32Exception(error, "无法锁定剪贴板内存");
            }

            try
            {
                Marshal.Copy(textBytes, 0, pointer, textBytes.Length);
            }
            finally
            {
                GlobalUnlock(handle);
            }

            if (!EmptyClipboard())
            {
                var error = Marshal.GetLastWin32Error();
                GlobalFree(handle);
                throw new Win32Exception(error, "无法清空 Windows 剪贴板");
            }

            if (SetClipboardData(CF_UNICODETEXT, handle) == IntPtr.Zero)
            {
                var error = Marshal.GetLastWin32Error();
                GlobalFree(handle);
                throw new Win32Exception(error, "无法写入 Windows 文本剪贴板");
            }
        }
        finally
        {
            CloseClipboard();
        }

        return GetClipboardSequenceNumber();
    }

    private static IntPtr CreateDropFilesHandle(IReadOnlyList<string> paths)
    {
        var text = new StringBuilder();
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path) || path.Contains('\0'))
            {
                throw new ArgumentException("文件路径无效", nameof(paths));
            }
            text.Append(path);
            text.Append('\0');
        }
        text.Append('\0');

        var textBytes = Encoding.Unicode.GetBytes(text.ToString());
        var headerSize = Marshal.SizeOf<DROPFILES>();
        var totalSize = headerSize + textBytes.Length;
        var handle = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)(uint)totalSize);
        if (handle == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "无法分配剪贴板内存");
        }

        var pointer = GlobalLock(handle);
        if (pointer == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            GlobalFree(handle);
            throw new Win32Exception(error, "无法锁定剪贴板内存");
        }

        try
        {
            var header = new DROPFILES
            {
                pFiles = (uint)headerSize,
                fWide = 1
            };
            Marshal.StructureToPtr(header, pointer, fDeleteOld: false);
            Marshal.Copy(textBytes, 0, IntPtr.Add(pointer, headerSize), textBytes.Length);
        }
        finally
        {
            GlobalUnlock(handle);
        }

        return handle;
    }

    private static IntPtr CreateOwnerWindow()
    {
        var window = CreateWindowExW(
            0,
            "STATIC",
            "MouseBridgeClipboard",
            0,
            0,
            0,
            0,
            0,
            HWND_MESSAGE,
            IntPtr.Zero,
            IntPtr.Zero,
            IntPtr.Zero);
        return window != IntPtr.Zero ? window : GetConsoleWindow();
    }

    private static bool TryOpenClipboard(IntPtr ownerWindow)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            if (OpenClipboard(ownerWindow))
            {
                return true;
            }

            Thread.Sleep(15);
        }

        return false;
    }
}
