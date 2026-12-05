using System.Runtime.InteropServices;
using System.Windows.Interop;
using RocoRecorder.Shell;

namespace RocoRecorder.Tray;

/// <summary>
/// 纯 Win32 Shell_NotifyIcon 托盘实现（不依赖 WinForms），只支持 Windows 10/11。
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const int WM_TRAYICON = 0x8001; // WM_APP + 1
    private const int WM_CONTEXTMENU = 0x007B;
    private const int WM_LBUTTONDBLCLK = 0x0203;

    private const uint NIM_ADD = 0;
    private const uint NIM_MODIFY = 1;
    private const uint NIM_DELETE = 2;
    private const uint NIM_SETVERSION = 4;

    private const uint NIF_MESSAGE = 0x01;
    private const uint NIF_ICON = 0x02;
    private const uint NIF_TIP = 0x04;
    private const uint NIF_INFO = 0x10;
    private const uint NIF_SHOWTIP = 0x80;
    private const uint NIIF_INFO = 0x01;

    private const uint NOTIFYICON_VERSION_4 = 4;

    private const uint TPM_RETURNCMD = 0x0100;
    private const uint TPM_NONOTIFY = 0x0080;

    private const uint MF_STRING = 0x0000;
    private const uint MF_SEPARATOR = 0x0800;
    private const uint MF_GRAYED = 0x0001;

    private const uint IDI_APPLICATION = 32512;

    private enum MenuCommand : uint
    {
        Toggle = 1,
        OpenDirectory = 2,
        ShowWindow = 3,
        StartRecording = 4,
        StopRecording = 5,
        Settings = 6,
        Exit = 9,
    }

    private readonly ShellWindow _window;
    private readonly HwndSource _source;
    private NOTIFYICONDATAW _data;
    private bool _iconAdded;
    private bool _previewing;
    private bool _recording;
    private bool _disposed;

    public TrayIcon(ShellWindow window)
    {
        _window = window;

        var parameters = new HwndSourceParameters("RocoRecorderTray")
        {
            WindowStyle = 0,
            Width = 0,
            Height = 0,
            ParentWindow = new IntPtr(-3), // HWND_MESSAGE：仅消息窗口
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);

        _data = new NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _source.Handle,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP,
            uCallbackMessage = WM_TRAYICON,
            hIcon = LoadIconW(IntPtr.Zero, new IntPtr(IDI_APPLICATION)),
            szTip = "RocoRecorder · 空闲",
        };

        _iconAdded = Shell_NotifyIconW(NIM_ADD, ref _data);
        if (_iconAdded)
        {
            _data.uTimeoutOrVersion = NOTIFYICON_VERSION_4;
            Shell_NotifyIconW(NIM_SETVERSION, ref _data);
        }

        window.PreviewStateChanged += OnPreviewStateChanged;
        window.RecordingStateChanged += OnRecordingStateChanged;
        window.NotifyRequested += OnNotifyRequested;
    }

    private void OnNotifyRequested(string title, string text) => ShowBalloon(title, text);

    /// <summary>托盘的系统通知（气泡）。在受限会话里失败也不应影响录制。</summary>
    public void ShowBalloon(string title, string text)
    {
        if (!_iconAdded)
        {
            return;
        }

        try
        {
            _data.szInfoTitle = title;
            _data.szInfo = text;
            _data.dwInfoFlags = NIIF_INFO;
            _data.uTimeoutOrVersion = 5000;
            _data.uFlags = NIF_INFO;
            Shell_NotifyIconW(NIM_MODIFY, ref _data);
            _data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP;
        }
        catch
        {
            // ignored
        }
    }

    private void OnPreviewStateChanged(bool previewing)
    {
        _previewing = previewing;
        UpdateTip();
    }

    private void OnRecordingStateChanged(bool recording)
    {
        _recording = recording;
        UpdateTip();
    }

    private void UpdateTip()
    {
        _data.szTip = _recording
            ? "RocoRecorder · 录制中"
            : _previewing ? "RocoRecorder · 预览中" : "RocoRecorder · 空闲";
        if (_iconAdded)
        {
            _data.uFlags = NIF_TIP;
            Shell_NotifyIconW(NIM_MODIFY, ref _data);
            _data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_TRAYICON)
        {
            return IntPtr.Zero;
        }

        // NOTIFYICON_VERSION_4：LOWORD(lParam) 为通知消息，HIWORD(lParam) 为图标 id。
        var notification = (int)(lParam.ToInt64() & 0xFFFF);
        switch (notification)
        {
            case WM_CONTEXTMENU:
                ShowMenu();
                handled = true;
                break;
            case WM_LBUTTONDBLCLK:
                _window.ShowFromTray();
                handled = true;
                break;
        }

        return IntPtr.Zero;
    }

    private void ShowMenu()
    {
        GetCursorPos(out var point);

        var menu = CreatePopupMenu();
        if (menu == IntPtr.Zero)
        {
            return;
        }

        try
        {
            AppendMenuW(menu, MF_STRING, (uint)MenuCommand.Toggle, _previewing ? "停止预览" : "开始预览");
            AppendMenuW(menu, _recording ? MF_STRING | MF_GRAYED : MF_STRING,
                (uint)MenuCommand.StartRecording, "开始录制（F9）");
            AppendMenuW(menu, _recording ? MF_STRING : MF_STRING | MF_GRAYED,
                (uint)MenuCommand.StopRecording, "停止录制（F10）");
            AppendMenuW(menu, MF_STRING, (uint)MenuCommand.OpenDirectory, "打开录像目录");
            AppendMenuW(menu, MF_STRING, (uint)MenuCommand.Settings, "设置…");
            AppendMenuW(menu, MF_STRING, (uint)MenuCommand.ShowWindow, "显示主窗口");
            AppendMenuW(menu, MF_SEPARATOR, 0, null);
            AppendMenuW(menu, MF_STRING, (uint)MenuCommand.Exit, "退出");

            // 必须先置前，否则点击菜单外部时菜单不会消失。
            SetForegroundWindow(_source.Handle);
            var command = TrackPopupMenuEx(
                menu,
                TPM_RETURNCMD | TPM_NONOTIFY,
                point.X,
                point.Y,
                _source.Handle,
                IntPtr.Zero);

            // MSDN：TrackPopupMenu 之后向窗口 PostMessage(WM_NULL) 以正确关闭菜单。
            PostMessageW(_source.Handle, 0, IntPtr.Zero, IntPtr.Zero);

            switch ((MenuCommand)command)
            {
                case MenuCommand.Toggle:
                    _window.TogglePreview();
                    break;
                case MenuCommand.StartRecording:
                    _window.StartRecordingFromTray();
                    break;
                case MenuCommand.StopRecording:
                    _window.StopRecording();
                    break;
                case MenuCommand.OpenDirectory:
                    _window.OpenOutputDirectory();
                    break;
                case MenuCommand.Settings:
                    _window.OpenSettings();
                    break;
                case MenuCommand.ShowWindow:
                    _window.ShowFromTray();
                    break;
                case MenuCommand.Exit:
                    _window.RequestExit();
                    break;
            }
        }
        finally
        {
            DestroyMenu(menu);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _window.PreviewStateChanged -= OnPreviewStateChanged;
        _window.RecordingStateChanged -= OnRecordingStateChanged;
        _window.NotifyRequested -= OnNotifyRequested;

        if (_iconAdded)
        {
            Shell_NotifyIconW(NIM_DELETE, ref _data);
            _iconAdded = false;
        }

        _source.RemoveHook(WndProc);
        _source.Dispose();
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

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Shell_NotifyIconW(uint dwMessage, ref NOTIFYICONDATAW lpData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadIconW(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, uint uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenuEx(IntPtr hMenu, uint uFlags, int x, int y, IntPtr hWnd, IntPtr lptpm);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);
}
