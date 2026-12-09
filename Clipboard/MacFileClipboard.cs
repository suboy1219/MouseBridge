using System.Runtime.InteropServices;

namespace MouseBridge.Clipboard;

public sealed class MacFileClipboard : IFileClipboard, ITextClipboard
{
    private static readonly Lazy<bool> RuntimeReady = new(LoadFrameworks);

    public static bool EnsureAvailable() => RuntimeReady.Value;

    public ClipboardFileSnapshot ReadFiles()
    {
        if (!RuntimeReady.Value)
        {
            return new ClipboardFileSnapshot(0, [], Valid: false);
        }

        var pool = ObjC.AutoreleasePoolPush();
        try
        {
            var pasteboard = ObjC.SendPtr(
                ObjC.GetClass("NSPasteboard"),
                ObjC.Selector("generalPasteboard"));
            if (pasteboard == IntPtr.Zero)
            {
                return new ClipboardFileSnapshot(0, [], Valid: false);
            }

            var before = ObjC.SendNInt(pasteboard, ObjC.Selector("changeCount"));
            var paths = ReadModern(pasteboard) ?? ReadLegacy(pasteboard) ?? [];
            var after = ObjC.SendNInt(pasteboard, ObjC.Selector("changeCount"));
            return new ClipboardFileSnapshot(
                unchecked((uint)after),
                paths,
                Valid: before == after);
        }
        catch (Exception ex)
        {
            Log.Debug($"读取 macOS 剪贴板失败: {ex.Message}");
            return new ClipboardFileSnapshot(0, [], Valid: false);
        }
        finally
        {
            ObjC.AutoreleasePoolPop(pool);
        }
    }

    public uint WriteFiles(IReadOnlyList<string> paths)
    {
        if (!RuntimeReady.Value)
        {
            throw new PlatformNotSupportedException("无法加载 macOS AppKit 剪贴板");
        }
        if (paths.Count == 0)
        {
            throw new ArgumentException("文件列表不能为空", nameof(paths));
        }

        var pool = ObjC.AutoreleasePoolPush();
        try
        {
            var pasteboard = ObjC.SendPtr(
                ObjC.GetClass("NSPasteboard"),
                ObjC.Selector("generalPasteboard"));
            if (pasteboard == IntPtr.Zero)
            {
                throw new InvalidOperationException("无法获取 macOS 剪贴板");
            }

            var array = ObjC.SendPtrNInt(
                ObjC.GetClass("NSMutableArray"),
                ObjC.Selector("arrayWithCapacity:"),
                (UIntPtr)paths.Count);
            if (array == IntPtr.Zero)
            {
                throw new InvalidOperationException("无法创建 macOS 剪贴板文件列表");
            }

            foreach (var path in paths)
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    continue;
                }

                var nsPath = ObjC.CreateString(path);
                if (nsPath == IntPtr.Zero)
                {
                    continue;
                }

                var url = ObjC.SendPtr1(
                    ObjC.GetClass("NSURL"),
                    ObjC.Selector("fileURLWithPath:"),
                    nsPath);
                if (url != IntPtr.Zero)
                {
                    ObjC.SendPtr1(array, ObjC.Selector("addObject:"), url);
                }
            }

            ObjC.SendNInt(pasteboard, ObjC.Selector("clearContents"));
            if (ObjC.SendBool1(pasteboard, ObjC.Selector("writeObjects:"), array) == 0)
            {
                throw new InvalidOperationException("写入 macOS 文件剪贴板失败");
            }

            var changeCount = ObjC.SendNInt(pasteboard, ObjC.Selector("changeCount"));
            return unchecked((uint)changeCount);
        }
        finally
        {
            ObjC.AutoreleasePoolPop(pool);
        }
    }

    public ClipboardTextSnapshot ReadText()
    {
        if (!RuntimeReady.Value)
        {
            return new ClipboardTextSnapshot(0, null, Valid: false);
        }

        var pool = ObjC.AutoreleasePoolPush();
        try
        {
            var pasteboard = ObjC.SendPtr(
                ObjC.GetClass("NSPasteboard"),
                ObjC.Selector("generalPasteboard"));
            if (pasteboard == IntPtr.Zero)
            {
                return new ClipboardTextSnapshot(0, null, Valid: false);
            }

            var before = ObjC.SendNInt(pasteboard, ObjC.Selector("changeCount"));
            string? text = null;
            if (ReadModern(pasteboard) is null && ReadLegacy(pasteboard) is null)
            {
                var type = ObjC.CreateString("public.utf8-plain-text");
                if (type != IntPtr.Zero)
                {
                    text = ReadString(ObjC.SendPtr1(
                        pasteboard,
                        ObjC.Selector("stringForType:"),
                        type));
                }
            }
            var after = ObjC.SendNInt(pasteboard, ObjC.Selector("changeCount"));
            return new ClipboardTextSnapshot(
                unchecked((uint)after),
                text,
                Valid: before == after);
        }
        catch (Exception ex)
        {
            Log.Debug($"读取 macOS 文本剪贴板失败: {ex.Message}");
            return new ClipboardTextSnapshot(0, null, Valid: false);
        }
        finally
        {
            ObjC.AutoreleasePoolPop(pool);
        }
    }

    public uint? TryGetChangeToken()
    {
        if (!RuntimeReady.Value)
        {
            return null;
        }

        var pool = ObjC.AutoreleasePoolPush();
        try
        {
            var pasteboard = ObjC.SendPtr(
                ObjC.GetClass("NSPasteboard"),
                ObjC.Selector("generalPasteboard"));
            if (pasteboard == IntPtr.Zero)
            {
                return null;
            }

            return unchecked((uint)ObjC.SendNInt(
                pasteboard,
                ObjC.Selector("changeCount")));
        }
        catch (Exception ex)
        {
            Log.Debug($"读取 macOS 剪贴板变更序号失败: {ex.Message}");
            return null;
        }
        finally
        {
            ObjC.AutoreleasePoolPop(pool);
        }
    }

    public uint WriteText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!RuntimeReady.Value)
        {
            throw new PlatformNotSupportedException("无法加载 macOS AppKit 剪贴板");
        }

        var pool = ObjC.AutoreleasePoolPush();
        try
        {
            var pasteboard = ObjC.SendPtr(
                ObjC.GetClass("NSPasteboard"),
                ObjC.Selector("generalPasteboard"));
            if (pasteboard == IntPtr.Zero)
            {
                throw new InvalidOperationException("无法获取 macOS 剪贴板");
            }

            var value = ObjC.CreateString(text);
            var type = ObjC.CreateString("public.utf8-plain-text");
            if (value == IntPtr.Zero || type == IntPtr.Zero)
            {
                throw new InvalidOperationException("无法创建 macOS 剪贴板文本");
            }

            ObjC.SendNInt(pasteboard, ObjC.Selector("clearContents"));
            if (ObjC.SendBool2(
                    pasteboard,
                    ObjC.Selector("setString:forType:"),
                    value,
                    type) == 0)
            {
                throw new InvalidOperationException("写入 macOS 文本剪贴板失败");
            }

            var changeCount = ObjC.SendNInt(pasteboard, ObjC.Selector("changeCount"));
            return unchecked((uint)changeCount);
        }
        finally
        {
            ObjC.AutoreleasePoolPop(pool);
        }
    }

    public static void ValidateFileUrlInterop()
    {
        if (!RuntimeReady.Value)
        {
            throw new PlatformNotSupportedException("无法加载 macOS AppKit 剪贴板");
        }

        var pool = ObjC.AutoreleasePoolPush();
        try
        {
            var expected = Path.Combine(
                Path.GetTempPath(),
                "MouseBridge-剪贴板自测.txt");
            var nsPath = ObjC.CreateString(expected);
            var url = nsPath == IntPtr.Zero
                ? IntPtr.Zero
                : ObjC.SendPtr1(
                    ObjC.GetClass("NSURL"),
                    ObjC.Selector("fileURLWithPath:"),
                    nsPath);
            if (url == IntPtr.Zero)
            {
                throw new InvalidOperationException("无法创建 macOS 文件 URL");
            }

            var actual = ReadString(ObjC.SendPtr(url, ObjC.Selector("path")));
            if (actual != expected)
            {
                throw new InvalidOperationException(
                    $"macOS 文件 URL 往返不一致: {actual}");
            }

            var array = ObjC.SendPtrNInt(
                ObjC.GetClass("NSMutableArray"),
                ObjC.Selector("arrayWithCapacity:"),
                (UIntPtr)1);
            if (array == IntPtr.Zero)
            {
                throw new InvalidOperationException("无法创建 macOS 文件列表");
            }
            ObjC.SendPtr1(array, ObjC.Selector("addObject:"), url);
            if ((int)(nuint)ObjC.SendUIntPtr(array, ObjC.Selector("count")) != 1)
            {
                throw new InvalidOperationException("macOS 文件列表写入失败");
            }
        }
        finally
        {
            ObjC.AutoreleasePoolPop(pool);
        }
    }

    private static string[]? ReadModern(IntPtr pasteboard)
    {
        var classes = ObjC.SendPtr1(
            ObjC.GetClass("NSArray"),
            ObjC.Selector("arrayWithObject:"),
            ObjC.GetClass("NSURL"));
        if (classes == IntPtr.Zero)
        {
            return null;
        }

        var objects = ObjC.SendPtr2(
            pasteboard,
            ObjC.Selector("readObjectsForClasses:options:"),
            classes,
            IntPtr.Zero);
        if (objects == IntPtr.Zero)
        {
            return null;
        }

        var count = (int)(nuint)ObjC.SendUIntPtr(objects, ObjC.Selector("count"));
        if (count <= 0)
        {
            return null;
        }

        var paths = new List<string>(Math.Min(count, 1024));
        for (var i = 0; i < count; i++)
        {
            var url = ObjC.SendPtrNInt(
                objects,
                ObjC.Selector("objectAtIndex:"),
                (UIntPtr)i);
            if (url == IntPtr.Zero || ObjC.SendBool(url, ObjC.Selector("isFileURL")) == 0)
            {
                continue;
            }

            var path = ReadString(ObjC.SendPtr(url, ObjC.Selector("path")));
            if (!string.IsNullOrWhiteSpace(path))
            {
                paths.Add(path);
            }
        }

        return paths.Count == 0 ? null : paths.ToArray();
    }

    private static string[]? ReadLegacy(IntPtr pasteboard)
    {
        var type = ObjC.CreateString("NSFilenamesPboardType");
        if (type == IntPtr.Zero)
        {
            return null;
        }

        var list = ObjC.SendPtr1(
            pasteboard,
            ObjC.Selector("propertyListForType:"),
            type);
        if (list == IntPtr.Zero)
        {
            return null;
        }

        var count = (int)(nuint)ObjC.SendUIntPtr(list, ObjC.Selector("count"));
        if (count <= 0)
        {
            return null;
        }

        var paths = new List<string>(Math.Min(count, 1024));
        for (var i = 0; i < count; i++)
        {
            var item = ObjC.SendPtrNInt(
                list,
                ObjC.Selector("objectAtIndex:"),
                (UIntPtr)i);
            var path = ReadString(item);
            if (!string.IsNullOrWhiteSpace(path))
            {
                paths.Add(path);
            }
        }

        return paths.Count == 0 ? null : paths.ToArray();
    }

    private static string? ReadString(IntPtr nsString)
    {
        if (nsString == IntPtr.Zero)
        {
            return null;
        }

        var utf8 = ObjC.SendPtr(nsString, ObjC.Selector("UTF8String"));
        return utf8 == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(utf8);
    }

    private static bool LoadFrameworks()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return false;
        }

        try
        {
            LoadFramework(
                "/System/Library/Frameworks/Foundation.framework/Foundation",
                "Foundation");
            LoadFramework(
                "/System/Library/Frameworks/AppKit.framework/AppKit",
                "AppKit");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"加载 macOS AppKit 失败，文件剪贴板不可用: {ex.Message}");
            return false;
        }
    }

    private static void LoadFramework(string path, string name)
    {
        try
        {
            NativeLibrary.Load(path);
        }
        catch
        {
            NativeLibrary.Load(name);
        }
    }

    private static class ObjC
    {
        private const string Library = "/usr/lib/libobjc.A.dylib";

        [DllImport(Library, CharSet = CharSet.Ansi)]
        private static extern IntPtr objc_getClass(string name);

        [DllImport(Library, CharSet = CharSet.Ansi)]
        private static extern IntPtr sel_registerName(string name);

        [DllImport(Library)]
        private static extern IntPtr objc_autoreleasePoolPush();

        [DllImport(Library)]
        private static extern void objc_autoreleasePoolPop(IntPtr pool);

        [DllImport(Library, EntryPoint = "objc_msgSend")]
        private static extern IntPtr MsgSend0Ptr(IntPtr receiver, IntPtr selector);

        [DllImport(Library, EntryPoint = "objc_msgSend")]
        private static extern IntPtr MsgSend1Ptr(IntPtr receiver, IntPtr selector, IntPtr arg1);

        [DllImport(Library, EntryPoint = "objc_msgSend")]
        private static extern IntPtr MsgSend2Ptr(
            IntPtr receiver,
            IntPtr selector,
            IntPtr arg1,
            IntPtr arg2);

        [DllImport(Library, EntryPoint = "objc_msgSend")]
        private static extern IntPtr MsgSendPtrWithUIntPtr(
            IntPtr receiver,
            IntPtr selector,
            UIntPtr arg1);

        [DllImport(Library, EntryPoint = "objc_msgSend")]
        private static extern UIntPtr MsgSend0UIntPtr(IntPtr receiver, IntPtr selector);

        [DllImport(Library, EntryPoint = "objc_msgSend")]
        private static extern IntPtr MsgSend1Utf8(
            IntPtr receiver,
            IntPtr selector,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string arg1);

        [DllImport(Library, EntryPoint = "objc_msgSend")]
        private static extern byte MsgSend0Byte(IntPtr receiver, IntPtr selector);

        [DllImport(Library, EntryPoint = "objc_msgSend")]
        private static extern byte MsgSend1Byte(
            IntPtr receiver,
            IntPtr selector,
            IntPtr arg1);

        [DllImport(Library, EntryPoint = "objc_msgSend")]
        private static extern byte MsgSend2Byte(
            IntPtr receiver,
            IntPtr selector,
            IntPtr arg1,
            IntPtr arg2);

        [DllImport(Library, EntryPoint = "objc_msgSend")]
        private static extern IntPtr MsgSend0NInt(IntPtr receiver, IntPtr selector);

        public static IntPtr AutoreleasePoolPush() => objc_autoreleasePoolPush();

        public static void AutoreleasePoolPop(IntPtr pool) => objc_autoreleasePoolPop(pool);

        public static IntPtr GetClass(string name) => objc_getClass(name);

        public static IntPtr Selector(string name) => sel_registerName(name);

        public static IntPtr SendPtr(IntPtr receiver, IntPtr selector) =>
            MsgSend0Ptr(receiver, selector);

        public static IntPtr SendPtr1(IntPtr receiver, IntPtr selector, IntPtr arg1) =>
            MsgSend1Ptr(receiver, selector, arg1);

        public static IntPtr SendPtr2(
            IntPtr receiver,
            IntPtr selector,
            IntPtr arg1,
            IntPtr arg2) => MsgSend2Ptr(receiver, selector, arg1, arg2);

        public static IntPtr SendPtrNInt(IntPtr receiver, IntPtr selector, UIntPtr arg1) =>
            MsgSendPtrWithUIntPtr(receiver, selector, arg1);

        public static UIntPtr SendUIntPtr(IntPtr receiver, IntPtr selector) =>
            MsgSend0UIntPtr(receiver, selector);

        public static IntPtr SendPtrUtf8(IntPtr receiver, IntPtr selector, string arg1) =>
            MsgSend1Utf8(receiver, selector, arg1);

        public static byte SendBool(IntPtr receiver, IntPtr selector) =>
            MsgSend0Byte(receiver, selector);

        public static byte SendBool1(IntPtr receiver, IntPtr selector, IntPtr arg1) =>
            MsgSend1Byte(receiver, selector, arg1);

        public static byte SendBool2(
            IntPtr receiver,
            IntPtr selector,
            IntPtr arg1,
            IntPtr arg2) =>
            MsgSend2Byte(receiver, selector, arg1, arg2);

        public static nint SendNInt(IntPtr receiver, IntPtr selector) =>
            MsgSend0NInt(receiver, selector);

        public static IntPtr CreateString(string value) =>
            MsgSend1Utf8(GetClass("NSString"), Selector("stringWithUTF8String:"), value);
    }
}
