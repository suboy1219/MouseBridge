using System.Runtime.InteropServices;

namespace MouseBridge.Platform.Mac;

internal static class MacNative
{
    private const string ApplicationServices =
        "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";

    private const string CoreFoundation =
        "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    public const uint kCGEventLeftMouseDown = 1;
    public const uint kCGEventLeftMouseUp = 2;
    public const uint kCGEventRightMouseDown = 3;
    public const uint kCGEventRightMouseUp = 4;
    public const uint kCGEventMouseMoved = 5;
    public const uint kCGEventLeftMouseDragged = 6;
    public const uint kCGEventRightMouseDragged = 7;
    public const uint kCGEventKeyDown = 10;
    public const uint kCGEventKeyUp = 11;
    public const uint kCGEventFlagsChanged = 12;
    public const uint kCGEventScrollWheel = 22;
    public const uint kCGEventOtherMouseDown = 25;
    public const uint kCGEventOtherMouseUp = 26;
    public const uint kCGEventOtherMouseDragged = 27;

    public const uint kCGHIDEventTap = 0;
    public const uint kCGScrollEventUnitLine = 1;
    public const uint kCGEventSourceStateHIDSystemState = 1;
    public const uint kCGEventSourceStateCombinedSessionState = 0;

    public const uint kCGMouseEventClickState = 1;

    public const ulong kCGEventFlagMaskAlphaShift = 0x00010000;
    public const ulong kCGEventFlagMaskShift = 0x00020000;
    public const ulong kCGEventFlagMaskControl = 0x00040000;
    public const ulong kCGEventFlagMaskAlternate = 0x00080000;
    public const ulong kCGEventFlagMaskCommand = 0x00100000;

    [StructLayout(LayoutKind.Sequential)]
    public struct CGPoint
    {
        public double X;
        public double Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct CGSize
    {
        public double Width;
        public double Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct CGRect
    {
        public CGPoint Origin;
        public CGSize Size;
    }

    [DllImport(ApplicationServices)]
    public static extern uint CGMainDisplayID();

    [DllImport(ApplicationServices)]
    public static extern CGRect CGDisplayBounds(uint display);

    [DllImport(ApplicationServices)]
    public static extern int CGDisplayIsAsleep(uint display);

    [DllImport(ApplicationServices)]
    public static extern IntPtr CGEventSourceCreate(uint stateID);

    [DllImport(ApplicationServices)]
    public static extern IntPtr CGEventCreateMouseEvent(
        IntPtr source,
        uint mouseType,
        CGPoint mouseCursorPosition,
        uint mouseButton);

    [DllImport(ApplicationServices)]
    public static extern IntPtr CGEventCreateKeyboardEvent(
        IntPtr source,
        ushort virtualKey,
        [MarshalAs(UnmanagedType.I1)] bool keyDown);

    [DllImport(ApplicationServices, CharSet = CharSet.Unicode)]
    public static extern void CGEventKeyboardSetUnicodeString(
        IntPtr @event,
        UIntPtr stringLength,
        string unicodeString);

    [DllImport(ApplicationServices)]
    public static extern IntPtr CGEventCreateScrollWheelEvent2(
        IntPtr source,
        uint units,
        uint wheelCount,
        int wheel1,
        int wheel2,
        int wheel3);

    [DllImport(ApplicationServices)]
    public static extern void CGEventSetFlags(IntPtr @event, ulong flags);

    [DllImport(ApplicationServices)]
    public static extern void CGEventSetType(IntPtr @event, uint type);

    [DllImport(ApplicationServices)]
    public static extern void CGEventSetIntegerValueField(
        IntPtr @event,
        uint field,
        long value);

    [DllImport(ApplicationServices)]
    public static extern void CGEventPost(uint tap, IntPtr @event);

    [DllImport(ApplicationServices)]
    public static extern ulong CGEventSourceFlagsState(uint stateID);

    [DllImport(ApplicationServices)]
    public static extern int CGWarpMouseCursorPosition(CGPoint newCursorPosition);

    [DllImport(ApplicationServices)]
    [return: MarshalAs(UnmanagedType.I1)]
    public static extern bool AXIsProcessTrusted();

    [DllImport(CoreFoundation)]
    public static extern void CFRelease(IntPtr cf);
}
