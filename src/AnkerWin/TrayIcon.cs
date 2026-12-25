using System.Runtime.InteropServices;

namespace AnkerWin;

/// <summary>Notification area icon, backed by a hidden window on the UI thread.</summary>
internal sealed class TrayIcon : IDisposable
{
    private const string ClassName = "AnkerWinTray";
    private const string DefaultTooltip = "AnkerWin";

    private const uint WM_SETTINGCHANGE = 0x001A;
    private const uint WM_CONTEXTMENU = 0x007B;
    private const uint WM_TRAY = 0x8001;
    private const uint NIN_SELECT = 0x0400;
    private const uint NIN_KEYSELECT = 0x0401;
    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    private const uint NIF_MESSAGE = 0x01, NIF_ICON = 0x02, NIF_TIP = 0x04, NIF_SHOWTIP = 0x80;
    private const uint NOTIFYICON_VERSION_4 = 4;
    private const uint MF_SEPARATOR = 0x0800, MF_CHECKED = 0x0008;
    private const uint TPM_RIGHTBUTTON = 0x0002, TPM_RETURNCMD = 0x0100;
    private const uint IMAGE_ICON = 1, LR_LOADFROMFILE = 0x0010;
    private const int SM_CXSMICON = 49, SM_CYSMICON = 50;
    private const int OpenItem = 1, StartupItem = 2, ExitItem = 3;

    // Kept in a field because Windows holds a raw pointer to it.
    private readonly WndProc _wndProc;
    private readonly nint _window;
    private readonly uint _taskbarCreated;
    private nint _icon;
    private string _tooltip = DefaultTooltip;

    public TrayIcon()
    {
        _wndProc = HandleMessage;
        var instance = GetModuleHandle(null);
        var windowClass = new WNDCLASS { lpfnWndProc = _wndProc, hInstance = instance, lpszClassName = ClassName };
        RegisterClass(ref windowClass);
        // A normal hidden window, since message-only windows do not get theme and taskbar broadcasts.
        _window = CreateWindowEx(0, ClassName, ClassName, 0, 0, 0, 0, 0, 0, 0, instance, 0);
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        AllowDarkMenus();
        LoadThemedIcon();
        Add();
    }

    public event Action? Clicked;
    public event Action? OpenRequested;
    public event Action? ExitRequested;
    public event Action? ThemeChanged;

    public void SetTooltip(string? text)
    {
        _tooltip = string.IsNullOrEmpty(text) ? DefaultTooltip : text[..Math.Min(text.Length, 127)];
        Notify(NIM_MODIFY);
    }

    public void Dispose()
    {
        Notify(NIM_DELETE);
        DestroyWindow(_window);
        DestroyIcon(_icon);
    }

    private void Add()
    {
        Notify(NIM_ADD);
        Notify(NIM_SETVERSION);
    }

    private void Notify(uint message)
    {
        var data = new NOTIFYICONDATA
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
            hWnd = _window,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP,
            uCallbackMessage = WM_TRAY,
            hIcon = _icon,
            szTip = _tooltip,
            uVersion = NOTIFYICON_VERSION_4,
        };
        Shell_NotifyIcon(message, ref data);
    }

    private void LoadThemedIcon()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "Assets", SystemTheme.IsLight ? "tray-light.ico" : "tray-dark.ico");
        var dpi = GetDpiForSystem();
        var previous = _icon;
        _icon = LoadImage(0, file, IMAGE_ICON, GetSystemMetricsForDpi(SM_CXSMICON, dpi), GetSystemMetricsForDpi(SM_CYSMICON, dpi), LR_LOADFROMFILE);
        if (previous != 0) DestroyIcon(previous);
    }

    private nint HandleMessage(nint window, uint message, nint wParam, nint lParam)
    {
        if (message == WM_TRAY)
        {
            switch ((uint)(lParam & 0xFFFF))
            {
                case NIN_SELECT or NIN_KEYSELECT:
                    Clicked?.Invoke();
                    break;
                case WM_CONTEXTMENU:
                    ShowMenu((short)(wParam & 0xFFFF), (short)(wParam >> 16 & 0xFFFF));
                    break;
            }

            return 0;
        }

        if (message == _taskbarCreated)
        {
            Add();
        }
        else if (message == WM_SETTINGCHANGE && lParam != 0 && Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet")
        {
            LoadThemedIcon();
            Notify(NIM_MODIFY);
            ThemeChanged?.Invoke();
        }

        return DefWindowProc(window, message, wParam, lParam);
    }

    private void ShowMenu(int x, int y)
    {
        var startsWithWindows = StartupRegistration.IsEnabled;
        var menu = CreatePopupMenu();
        AppendMenu(menu, 0, OpenItem, "Open");
        AppendMenu(menu, startsWithWindows ? MF_CHECKED : 0, StartupItem, "Start with Windows");
        AppendMenu(menu, MF_SEPARATOR, 0, null);
        AppendMenu(menu, 0, ExitItem, "Exit");
        // Without foreground the menu would stay open when the user clicks elsewhere.
        SetForegroundWindow(_window);
        var choice = TrackPopupMenuEx(menu, TPM_RIGHTBUTTON | TPM_RETURNCMD, x, y, _window, 0);
        DestroyMenu(menu);

        switch (choice)
        {
            case OpenItem: OpenRequested?.Invoke(); break;
            case StartupItem: StartupRegistration.IsEnabled = !startsWithWindows; break;
            case ExitItem: ExitRequested?.Invoke(); break;
        }
    }

    /// <summary>Win32 menus only follow dark mode through this unnamed uxtheme export.</summary>
    private static void AllowDarkMenus()
    {
        const int allowDark = 1;
        try
        {
            SetPreferredAppMode(allowDark);
        }
        catch (EntryPointNotFoundException)
        {
            // Menu stays light.
        }
    }

    private delegate nint WndProc(nint window, uint message, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASS
    {
        public uint style;
        public WndProc lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public nint hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public uint cbSize;
        public nint hWnd;
        public uint uID, uFlags, uCallbackMessage;
        public nint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public uint dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public nint hBalloonIcon;
    }

    [DllImport("shell32", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint message, ref NOTIFYICONDATA data);
    [DllImport("user32", EntryPoint = "RegisterClassW", CharSet = CharSet.Unicode)] private static extern ushort RegisterClass(ref WNDCLASS windowClass);
    [DllImport("user32", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)] private static extern nint CreateWindowEx(uint exStyle, string className, string name, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32", EntryPoint = "DefWindowProcW")] private static extern nint DefWindowProc(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32", EntryPoint = "LoadImageW", CharSet = CharSet.Unicode)] private static extern nint LoadImage(nint instance, string name, uint type, int width, int height, uint flags);
    [DllImport("user32")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32")] private static extern uint GetDpiForSystem();
    [DllImport("user32")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32")] private static extern nint CreatePopupMenu();
    [DllImport("user32")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32", EntryPoint = "AppendMenuW", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(nint menu, uint flags, nint id, string? text);
    [DllImport("user32")] private static extern int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint parameters);
    [DllImport("user32")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("kernel32", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string? name);
    [DllImport("uxtheme", EntryPoint = "#135")] private static extern int SetPreferredAppMode(int mode);
}
