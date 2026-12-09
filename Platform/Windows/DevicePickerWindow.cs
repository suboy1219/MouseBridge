using System.Runtime.InteropServices;
using System.Text;

namespace MouseBridge.Platform.Windows;

internal sealed record DeviceSelection(string Endpoint, bool Pair);

internal static class DevicePickerWindow
{
    private const string WindowClassName = "MouseBridgeDevicePicker";
    private const int IdList = 100;
    private const int IdEdit = 101;
    private const int IdConnect = 102;
    private const int IdDelete = 104;
    private const int IdCancel = 105;
    private const int IdPairCheck = 106;
    private const int IdOk = 1;
    private const int IdCancelMessage = 2;

    private const uint WsChild = 0x40000000;
    private const uint WsVisible = 0x10000000;
    private const uint WsTabStop = 0x00010000;
    private const uint WsVScroll = 0x00200000;
    private const uint WsCaption = 0x00C00000;
    private const uint WsSysMenu = 0x00080000;
    private const uint WsClipChildren = 0x02000000;
    private const uint WsExClientEdge = 0x00000200;
    private const uint WsExDialogModalFrame = 0x00000001;
    private const uint WsExControlParent = 0x00010000;
    private const uint LbsNotify = 0x0001;
    private const uint LbsHasStrings = 0x0040;
    private const uint LbsNoIntegralHeight = 0x0100;
    private const uint EsAutoHScroll = 0x0080;
    private const uint BsDefPushButton = 0x0001;
    private const uint BsPushButton = 0x0000;
    private const uint BsAutoCheckBox = 0x0003;

    private const uint WmCreate = 0x0001;
    private const uint WmDestroy = 0x0002;
    private const uint WmClose = 0x0010;
    private const uint WmCommand = 0x0111;
    private const uint WmSetFont = 0x0030;
    private const uint LbAddString = 0x0180;
    private const uint LbDeleteString = 0x0182;
    private const uint LbSetCurSel = 0x0186;
    private const uint LbGetCurSel = 0x0188;
    private const uint EmSetLimitText = 0x00C5;
    private const uint BmGetCheck = 0x00F0;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpShowWindow = 0x0040;
    private const int BnClicked = 0;
    private const int LbnSelChange = 1;
    private const int LbnDoubleClick = 2;
    private const int BstChecked = 1;

    private const int SwShow = 5;
    private const int DefaultGuiFont = 17;
    private const int ColorBtnFace = 16;
    private const int IdcArrow = 32512;
    private const uint MbYesNo = 0x00000004;
    private const uint MbIconQuestion = 0x00000020;
    private const uint MbIconWarning = 0x00000030;
    private const uint MbSetForeground = 0x00010000;
    private const int IdYes = 6;

    private static readonly Win32.WndProc WndProcDelegate = WndProc;

    private static IntPtr _window;
    private static IntPtr _list;
    private static IntPtr _edit;
    private static IntPtr _pairCheck;
    private static IntPtr _module;
    private static IntPtr _font;
    private static List<KnownDevice> _devices = [];
    private static DeviceSelection? _selection;
    private static bool _completed;
    private static double _scale = 1;
    private static long _shownAt;

    public static bool TryShow(
        IReadOnlyList<KnownDevice> devices,
        out DeviceSelection? selection)
    {
        selection = null;
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        _devices = devices.ToList();
        _selection = null;
        _completed = false;
        _window = IntPtr.Zero;
        _module = Win32.GetModuleHandleW(null);
        _font = GetStockObject(DefaultGuiFont);
        _scale = GetSystemScale();

        var windowClass = new Win32.WNDCLASSW
        {
            lpfnWndProc = WndProcDelegate,
            hInstance = _module,
            hCursor = LoadCursorW(IntPtr.Zero, new IntPtr(IdcArrow)),
            hbrBackground = new IntPtr(ColorBtnFace),
            lpszClassName = WindowClassName
        };
        var atom = Win32.RegisterClassW(ref windowClass);
        if (atom == 0 && Marshal.GetLastWin32Error() != Win32.ERROR_CLASS_ALREADY_EXISTS)
        {
            return false;
        }

        const uint style =
            WsCaption | WsSysMenu | WsClipChildren | WsVisible;
        const uint exStyle =
            WsExDialogModalFrame | WsExControlParent;
        var bounds = new Win32.RECT
        {
            Right = Scale(560),
            Bottom = Scale(340)
        };
        AdjustWindowRectEx(ref bounds, style, false, exStyle);
        var width = bounds.Right - bounds.Left;
        var height = bounds.Bottom - bounds.Top;
        var screenWidth = Win32.GetSystemMetrics(0);
        var screenHeight = Win32.GetSystemMetrics(1);

        _window = Win32.CreateWindowExW(
            exStyle,
            WindowClassName,
            "MouseBridge - 选择 Mac",
            style,
            Math.Max(0, (screenWidth - width) / 2),
            Math.Max(0, (screenHeight - height) / 2),
            width,
            height,
            IntPtr.Zero,
            IntPtr.Zero,
            _module,
            IntPtr.Zero);
        if (_window == IntPtr.Zero)
        {
            return false;
        }

        ShowWindow(_window, SwShow);
        UpdateWindow(_window);
        SetWindowPos(
            _window,
            new IntPtr(-1),
            0,
            0,
            0,
            0,
            SwpNoMove | SwpNoSize | SwpShowWindow);
        SetForegroundWindow(_window);
        SetActiveWindow(_window);
        SetFocus(_devices.Count > 0 ? _list : _edit);
        _shownAt = Environment.TickCount64;
        while (Win32.GetMessageW(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            if (IsDialogMessageW(_window, ref message))
            {
                continue;
            }

            Win32.TranslateMessage(ref message);
            Win32.DispatchMessageW(ref message);
        }

        selection = _selection;
        return true;
    }

    private static IntPtr WndProc(
        IntPtr window,
        uint message,
        IntPtr wParam,
        IntPtr lParam)
    {
        switch (message)
        {
            case WmCreate:
                CreateControls(window);
                return IntPtr.Zero;
            case WmCommand:
            {
                var id = LowWord(wParam);
                var notification = HighWord(wParam);
                if (id == IdList)
                {
                    if (notification == LbnSelChange)
                    {
                        UpdateEditFromSelection();
                    }
                    else if (notification == LbnDoubleClick)
                    {
                        Accept();
                    }
                    return IntPtr.Zero;
                }

                if (notification == BnClicked)
                {
                    switch (id)
                    {
                        case IdConnect:
                        case IdOk:
                            Accept();
                            return IntPtr.Zero;
                        case IdDelete:
                            DeleteSelected();
                            return IntPtr.Zero;
                        case IdCancel:
                        case IdCancelMessage:
                            CloseWith(null);
                            return IntPtr.Zero;
                    }
                }

                if (id == IdOk)
                {
                    Accept();
                }
                else if (id == IdCancelMessage)
                {
                    CloseWith(null);
                }
                return IntPtr.Zero;
            }
            case WmClose:
                CloseWith(null);
                return IntPtr.Zero;
            case WmDestroy:
                _window = IntPtr.Zero;
                Win32.PostQuitMessage(0);
                return IntPtr.Zero;
            default:
                return Win32.DefWindowProcW(window, message, wParam, lParam);
        }
    }

    private static void CreateControls(IntPtr window)
    {
        var margin = 18;
        var contentWidth = 524;
        CreateStatic(
            window,
            "已保存的 Mac（双击可以直接连接）",
            margin,
            14,
            contentWidth,
            20);
        _list = Win32.CreateWindowExW(
            WsExClientEdge,
            "LISTBOX",
            "",
            WsChild | WsVisible | WsTabStop | WsVScroll |
            LbsNotify | LbsHasStrings | LbsNoIntegralHeight,
            Scale(margin),
            Scale(38),
            Scale(contentWidth),
            Scale(150),
            window,
            new IntPtr(IdList),
            _module,
            IntPtr.Zero);
        SendMessageW(_list, WmSetFont, _font, new IntPtr(1));

        CreateStatic(
            window,
            "Mac 地址（IP 或主机名，默认端口 24800）",
            margin,
            198,
            contentWidth,
            20);
        _edit = Win32.CreateWindowExW(
            WsExClientEdge,
            "EDIT",
            "",
            WsChild | WsVisible | WsTabStop | EsAutoHScroll,
            Scale(margin),
            Scale(220),
            Scale(contentWidth),
            Scale(26),
            window,
            new IntPtr(IdEdit),
            _module,
            IntPtr.Zero);
        SendMessageW(_edit, WmSetFont, _font, new IntPtr(1));
        SendMessageW(_edit, EmSetLimitText, new IntPtr(128), IntPtr.Zero);

        CreateStatic(
            window,
            "第一次连接请勾选“首次配对”，然后在控制台输入 Mac 上的 8 位配对码。",
            margin,
            254,
            contentWidth,
            20);

        CreateButton(window, "取消", IdCancel, 18, 292, 80, false);
        CreateButton(window, "删除记录", IdDelete, 110, 292, 96, false);
        _pairCheck = CreateCheckBox(
            window,
            "首次配对（需要配对码）",
            IdPairCheck,
            226,
            296,
            200);
        CreateButton(window, "连接", IdConnect, 446, 292, 96, true);

        foreach (var device in _devices)
        {
            SendMessageW(_list, LbAddString, IntPtr.Zero, device.ListText);
        }

        if (_devices.Count > 0)
        {
            SendMessageW(_list, LbSetCurSel, IntPtr.Zero, IntPtr.Zero);
            UpdateEditFromSelection();
            SetFocus(_list);
        }
        else
        {
            SetFocus(_edit);
        }
    }

    private static void CreateStatic(
        IntPtr parent,
        string text,
        int x,
        int y,
        int width,
        int height)
    {
        var control = Win32.CreateWindowExW(
            0,
            "STATIC",
            text,
            WsChild | WsVisible,
            Scale(x),
            Scale(y),
            Scale(width),
            Scale(height),
            parent,
            IntPtr.Zero,
            _module,
            IntPtr.Zero);
        SendMessageW(control, WmSetFont, _font, new IntPtr(1));
    }

    private static void CreateButton(
        IntPtr parent,
        string text,
        int id,
        int x,
        int y,
        int width,
        bool isDefault)
    {
        var control = Win32.CreateWindowExW(
            0,
            "BUTTON",
            text,
            WsChild | WsVisible | WsTabStop |
            (isDefault ? BsDefPushButton : BsPushButton),
            Scale(x),
            Scale(y),
            Scale(width),
            Scale(32),
            parent,
            new IntPtr(id),
            _module,
            IntPtr.Zero);
        SendMessageW(control, WmSetFont, _font, new IntPtr(1));
    }

    private static IntPtr CreateCheckBox(
        IntPtr parent,
        string text,
        int id,
        int x,
        int y,
        int width)
    {
        var control = Win32.CreateWindowExW(
            0,
            "BUTTON",
            text,
            WsChild | WsVisible | WsTabStop | BsAutoCheckBox,
            Scale(x),
            Scale(y),
            Scale(width),
            Scale(24),
            parent,
            new IntPtr(id),
            _module,
            IntPtr.Zero);
        SendMessageW(control, WmSetFont, _font, new IntPtr(1));
        return control;
    }

    private static void UpdateEditFromSelection()
    {
        var index = SendMessageW(
            _list,
            LbGetCurSel,
            IntPtr.Zero,
            IntPtr.Zero).ToInt32();
        if (index >= 0 && index < _devices.Count)
        {
            SetWindowTextW(_edit, _devices[index].Endpoint);
        }
    }

    private static void Accept()
    {
        if (Environment.TickCount64 - _shownAt < 400)
        {
            return;
        }

        var endpoint = GetWindowText(_edit).Trim();
        if (endpoint.Length == 0)
        {
            ShowMessage("请先选择一个 Mac，或在下方输入 IP 地址。", warning: true);
            SetFocus(_edit);
            return;
        }

        if (!InteractiveStartup.TryNormalizePeer(endpoint, out var normalized, out var error))
        {
            ShowMessage(error, warning: true);
            SetFocus(_edit);
            return;
        }

        var pair = SendMessageW(
            _pairCheck,
            BmGetCheck,
            IntPtr.Zero,
            IntPtr.Zero).ToInt32() == BstChecked;
        CloseWith(new DeviceSelection(normalized, pair));
    }

    private static void DeleteSelected()
    {
        var index = SendMessageW(
            _list,
            LbGetCurSel,
            IntPtr.Zero,
            IntPtr.Zero).ToInt32();
        if (index < 0 || index >= _devices.Count)
        {
            ShowMessage("请先选择要删除的 Mac。", warning: true);
            return;
        }

        var device = _devices[index];
        var result = MessageBoxW(
            _window,
            $"从列表中移除“{device.ListText}”？\r\n\r\n" +
            "只会删除这条快捷记录，不会解除已配对证书。",
            "MouseBridge",
            MbYesNo | MbIconQuestion | MbSetForeground);
        if (result != IdYes)
        {
            return;
        }

        DeviceStore.Remove(device.Endpoint);
        _devices.RemoveAt(index);
        SendMessageW(_list, LbDeleteString, new IntPtr(index), IntPtr.Zero);
        if (_devices.Count == 0)
        {
            SetWindowTextW(_edit, "");
            SetFocus(_edit);
        }
        else
        {
            SendMessageW(
                _list,
                LbSetCurSel,
                new IntPtr(Math.Min(index, _devices.Count - 1)),
                IntPtr.Zero);
            UpdateEditFromSelection();
        }
    }

    private static void ShowMessage(string text, bool warning)
    {
        MessageBoxW(
            _window,
            text,
            "MouseBridge",
            (warning ? MbIconWarning : 0) | MbSetForeground);
    }

    private static void CloseWith(DeviceSelection? selection)
    {
        if (_completed)
        {
            return;
        }

        _completed = true;
        _selection = selection;
        if (_window != IntPtr.Zero)
        {
            Win32.DestroyWindow(_window);
        }
    }

    private static string GetWindowText(IntPtr control)
    {
        var length = GetWindowTextLengthW(control);
        if (length <= 0)
        {
            return "";
        }

        var builder = new StringBuilder(length + 1);
        GetWindowTextW(control, builder, builder.Capacity);
        return builder.ToString();
    }

    private static int LowWord(IntPtr value) =>
        (int)(value.ToInt64() & 0xFFFF);

    private static int HighWord(IntPtr value) =>
        (int)((value.ToInt64() >> 16) & 0xFFFF);

    private static int Scale(int value) =>
        (int)Math.Round(value * _scale);

    private static double GetSystemScale()
    {
        try
        {
            return Math.Max(1, GetDpiForSystem() / 96.0);
        }
        catch
        {
            return 1;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateWindow(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsDialogMessageW(
        IntPtr window,
        ref Win32.MSG message);

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern IntPtr SetActiveWindow(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr window,
        IntPtr insertAfter,
        int x,
        int y,
        int width,
        int height,
        uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AdjustWindowRectEx(
        ref Win32.RECT rect,
        uint style,
        [MarshalAs(UnmanagedType.Bool)] bool menu,
        uint exStyle);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadCursorW(
        IntPtr instance,
        IntPtr cursorName);

    [DllImport("gdi32.dll")]
    private static extern IntPtr GetStockObject(int objectType);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageW(
        IntPtr window,
        uint message,
        IntPtr wParam,
        IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageW(
        IntPtr window,
        uint message,
        IntPtr wParam,
        string lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLengthW(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(
        IntPtr window,
        StringBuilder text,
        int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowTextW(IntPtr window, string text);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(
        IntPtr window,
        string text,
        string caption,
        uint type);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();
}
