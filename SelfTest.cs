using MouseBridge.Platform.Mac;
using MouseBridge.Platform.Windows;
using System.Runtime.InteropServices;

namespace MouseBridge;

public static class SelfTest
{
    public static int Run()
    {
        TestWireRoundTrip();
        TestCoordinateMapping();
        TestEdgeReturn();
        TestKeyboardHandoff();
        TestMacKeyMap();
        TestNativeLayouts();
        SecuritySelfTest.Run();
        Log.Info("selftest PASS");
        return 0;
    }

    private static void TestWireRoundTrip()
    {
        WireMessage[] messages =
        [
            new HelloMessage(
                Role.Host,
                "test-pc",
                1920,
                1080,
                PairingRequired: false,
                Nonce: Convert.ToBase64String(new byte[32])),
            new EnterRemoteMessage(Edge.Right, 0.5f),
            new LeaveRemoteMessage(),
            new MouseMoveMessage(-3, 7),
            new MouseButtonMessage(MouseButton.Left, true),
            new MouseWheelMessage(-120, false),
            new KeyMessage(0x41, 0x1E, true, false, KeySource.WindowsVk),
            new PairProofMessage(Convert.ToBase64String(new byte[32])),
            new PairResultMessage(true, "ok"),
            new HeartbeatMessage()
        ];

        foreach (var message in messages)
        {
            using var stream = new MemoryStream();
            Wire.Write(stream, message);
            stream.Position = 0;
            var decoded = Wire.Read(stream);
            if (!Equals(message, decoded))
            {
                throw new InvalidOperationException($"协议往返失败: {message} != {decoded}");
            }
        }
    }

    private static void TestCoordinateMapping()
    {
        var (nx, ny) = ScreenMath.NormalizeAbsolute(960, 540, 0, 0, 1920, 1080);
        var expectedX = (int)Math.Round(960 * 65535.0 / 1919);
        var expectedY = (int)Math.Round(540 * 65535.0 / 1079);
        if (nx != expectedX || ny != expectedY)
        {
            throw new InvalidOperationException($"坐标归一化异常: {nx}, {ny}");
        }

        var (x, y) = ScreenMath.DenormalizeAbsolute(nx, ny, 0, 0, 1920, 1080);
        if (Math.Abs(x - 960) > 2 || Math.Abs(y - 540) > 2)
        {
            throw new InvalidOperationException($"坐标反归一化异常: {x}, {y}");
        }
    }

    private static void TestMacKeyMap()
    {
        if (!MacKeyMap.TryMapWindowsVk(0x41, 0x1E, false, true, out var key, out var modifier))
        {
            throw new InvalidOperationException("无法映射 VK_A");
        }
        if (key != 0 || modifier != MacModifier.None)
        {
            throw new InvalidOperationException($"VK_A 映射异常: key={key}, modifier={modifier}");
        }
    }

    private static void TestEdgeReturn()
    {
        if (!ScreenMath.ReachedReturnEdge(Edge.Right, 2047, 2048, 5))
        {
            throw new InvalidOperationException("Mac 右边缘向外滑时，应返回 Windows");
        }
        if (ScreenMath.ReachedReturnEdge(Edge.Right, 2047, 2048, -5))
        {
            throw new InvalidOperationException("从右边缘向内滑时，不应返回");
        }
        if (!ScreenMath.ReachedReturnEdge(Edge.Left, 0, 1920, -5))
        {
            throw new InvalidOperationException("Mac 左边缘向外滑时，应返回 Windows");
        }
        if (ScreenMath.ReachedReturnEdge(Edge.Left, 0, 1920, 5))
        {
            throw new InvalidOperationException("从左边缘向内滑时，不应返回");
        }
        if (ScreenMath.ReachedReturnEdge(Edge.Right, 1024, 2048, 5))
        {
            throw new InvalidOperationException("屏幕中间不应触发返回");
        }
    }

    private static void TestKeyboardHandoff()
    {
        var tracker = new KeyboardKeyTracker();
        tracker.TrackLocal(0x41, 0x1E, down: true, extended: false);
        tracker.TrackLocal(0x42, 0x30, down: true, extended: false);
        tracker.TrackLocal(0x41, 0x1E, down: false, extended: false);

        var localHeld = tracker.ClearLocal();
        if (localHeld.Length != 1 ||
            localHeld[0].Code != 0x42 ||
            localHeld[0].Scan != 0x30 ||
            tracker.LocalCount != 0)
        {
            throw new InvalidOperationException("切到远程时本机按键清理异常");
        }

        tracker.TrackRemote(0x10, 0x2A, down: true, extended: false);
        tracker.TrackRemote(0x11, 0x1D, down: true, extended: true);
        tracker.TrackRemote(0x10, 0x2A, down: false, extended: false);

        var remoteHeld = tracker.ClearRemote();
        if (remoteHeld.Length != 1 ||
            remoteHeld[0].Code != 0x11 ||
            !remoteHeld[0].Extended ||
            tracker.RemoteCount != 0)
        {
            throw new InvalidOperationException("切回本机时远程按键清理异常");
        }
    }

    private static void TestNativeLayouts()
    {
        if (IntPtr.Size != 8)
        {
            return;
        }

        ExpectSize<Win32.MSLLHOOKSTRUCT>(32);
        ExpectSize<Win32.KBDLLHOOKSTRUCT>(24);
        ExpectSize<Win32.RAWINPUTHEADER>(24);
        ExpectSize<Win32.RAWMOUSE>(24);
        ExpectSize<Win32.RAWINPUT>(48);
        ExpectSize<Win32.INPUT>(40);

        if (Marshal.OffsetOf<Win32.RAWMOUSE>(nameof(Win32.RAWMOUSE.lLastX)) != 12 ||
            Marshal.OffsetOf<Win32.RAWMOUSE>(nameof(Win32.RAWMOUSE.lLastY)) != 16)
        {
            throw new InvalidOperationException("RAWMOUSE 字段偏移异常");
        }
    }

    private static void ExpectSize<T>(int expected) where T : struct
    {
        var actual = Marshal.SizeOf<T>();
        if (actual != expected)
        {
            throw new InvalidOperationException($"{typeof(T).Name} 大小异常: {actual}, 期望 {expected}");
        }
    }
}
