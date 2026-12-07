using System.Runtime.InteropServices;
using static MouseBridge.Platform.Windows.Win32;

namespace MouseBridge.Platform.Windows;

public enum TrayCommand
{
    None,
    Status,
    ReturnLocal,
    Exit
}

public sealed class TrayIcon : IDisposable
{
    private const uint NIM_ADD = 0;
    private const uint NIM_MODIFY = 1;
    private const uint NIM_DELETE = 2;

    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;
    private const uint NIF_INFO = 0x00000010;

    private const uint NIIF_INFO = 0x00000001;
    private const uint NIIF_WARNING = 0x00000002;

    private const uint MF_STRING = 0x00000000;
    private const uint MF_SEPARATOR = 0x00000800;
    private const uint MF_GRAYED = 0x00000001;

    private const uint TPM_RIGHTBUTTON = 0x0002;
    private const uint TPM_RETURNCMD = 0x0100;
    private const uint TPM_NONOTIFY = 0x0080;

    private const uint MB_OK = 0x00000000;
    private const uint MB_ICONINFORMATION = 0x00000040;
    private const uint MB_ICONWARNING = 0x00000030;

    private const int IDI_APPLICATION = 32512;

    private readonly IntPtr _window;
    private readonly IntPtr _icon;
    private readonly bool _ownsIcon;
    private NOTIFYICONDATAW _data;
    private bool _disposed;

    public TrayIcon(IntPtr window, string tooltip)
    {
        _window = window;
        (_icon, _ownsIcon) = LoadAppIcon();
        _data = CreateData(NIF_MESSAGE | NIF_ICON | NIF_TIP, tooltip);
        if (!Shell_NotifyIconW(NIM_ADD, ref _data))
        {
            throw new InvalidOperationException(
                $"Shell_NotifyIconW(NIM_ADD) 失败: {Marshal.GetLastWin32Error()}");
        }
    }

    public void Update(string tooltip)
    {
        if (_disposed)
        {
            return;
        }

        var data = _data;
        data.uFlags = NIF_TIP;
        data.szTip = Truncate(tooltip, 127);
        if (!Shell_NotifyIconW(NIM_MODIFY, ref data))
        {
            Log.Debug($"托盘提示更新失败: {Marshal.GetLastWin32Error()}");
        }
    }

    public void ShowBalloon(string title, string text, bool warning = false)
    {
        if (_disposed)
        {
            return;
        }

        var data = _data;
        data.uFlags = NIF_INFO;
        data.szInfoTitle = Truncate(title, 63);
        data.szInfo = Truncate(text, 255);
        data.dwInfoFlags = warning ? NIIF_WARNING : NIIF_INFO;
        if (!Shell_NotifyIconW(NIM_MODIFY, ref data))
        {
            Log.Debug($"托盘气泡显示失败: {Marshal.GetLastWin32Error()}");
        }
    }

    public TrayCommand ShowMenu(bool canReturnLocal)
    {
        if (_disposed)
        {
            return TrayCommand.None;
        }

        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero)
        {
            return TrayCommand.None;
        }

        try
        {
            AppendMenuW(menu, MF_STRING, new UIntPtr(1), "状态...");
            AppendMenuW(menu, MF_SEPARATOR, UIntPtr.Zero, null);
            AppendMenuW(
                menu,
                MF_STRING | (canReturnLocal ? 0u : MF_GRAYED),
                new UIntPtr(2),
                "返回本机");
            AppendMenuW(menu, MF_SEPARATOR, UIntPtr.Zero, null);
            AppendMenuW(menu, MF_STRING, new UIntPtr(3), "退出");

            GetCursorPos(out var point);
            SetForegroundWindow(_window);
            var command = TrackPopupMenu(
                menu,
                TPM_RIGHTBUTTON | TPM_RETURNCMD | TPM_NONOTIFY,
                point.X,
                point.Y,
                0,
                _window,
                IntPtr.Zero);
            PostMessageW(_window, WM_NULL, IntPtr.Zero, IntPtr.Zero);
            return command switch
            {
                1 => TrayCommand.Status,
                2 => TrayCommand.ReturnLocal,
                3 => TrayCommand.Exit,
                _ => TrayCommand.None
            };
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    public static void ShowInfo(
        IntPtr owner,
        string text,
        string caption = "MouseBridge",
        bool warning = false)
    {
        MessageBoxW(
            owner,
            text,
            caption,
            MB_OK | (warning ? MB_ICONWARNING : MB_ICONINFORMATION));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Shell_NotifyIconW(NIM_DELETE, ref _data);
        if (_ownsIcon && _icon != IntPtr.Zero)
        {
            DestroyIcon(_icon);
        }
    }

    private NOTIFYICONDATAW CreateData(uint flags, string tooltip) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
        hWnd = _window,
        uID = 1,
        uFlags = flags,
        uCallbackMessage = WM_APP_TRAY,
        hIcon = _icon,
        szTip = Truncate(tooltip, 127),
        szInfo = "",
        szInfoTitle = ""
    };

    private static string Truncate(string value, int max) =>
        value.Length <= max ? value : value[..max];

    private static (IntPtr Icon, bool Owns) LoadAppIcon()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path) &&
                ExtractIconExW(path, 0, out var large, out var small, 1) > 0)
            {
                if (small != IntPtr.Zero)
                {
                    if (large != IntPtr.Zero)
                    {
                        DestroyIcon(large);
                    }
                    return (small, true);
                }
                if (large != IntPtr.Zero)
                {
                    return (large, true);
                }
            }
        }
        catch
        {
            // 回退到系统默认图标。
        }

        return (LoadIconW(IntPtr.Zero, new IntPtr(IDI_APPLICATION)), false);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;

        public uint dwState;
        public uint dwStateMask;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;

        public uint uTimeoutOrVersion;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;

        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenuW(
        IntPtr hMenu,
        uint uFlags,
        UIntPtr uIDNewItem,
        string? lpNewItem);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int TrackPopupMenu(
        IntPtr hMenu,
        uint uFlags,
        int x,
        int y,
        int nReserved,
        IntPtr hWnd,
        IntPtr prcRect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint ExtractIconExW(
        string lpszFile,
        int nIconIndex,
        out IntPtr phiconLarge,
        out IntPtr phiconSmall,
        uint nIcons);
}
