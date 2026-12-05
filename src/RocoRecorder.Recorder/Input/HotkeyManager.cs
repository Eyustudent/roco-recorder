using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using RocoRecorder.Capture;
using RocoRecorder.Interop;

namespace RocoRecorder.Input;

/// <summary>
/// T5：全局热键。F9 开始 / F10 停止，用 RegisterHotKey 注册到主窗口句柄，
/// 不需要键盘钩子，也不干扰游戏本身。注册失败（被其他程序占用）时返回明确原因。
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    private const int HotkeyStart = 0xA001;
    private const int HotkeyStop = 0xA002;
    private const uint VkF9 = 0x78;
    private const uint VkF10 = 0x79;
    private const int ErrorHotkeyAlreadyRegistered = 1409;

    private readonly HwndSource _source;
    private readonly IntPtr _handle;
    private bool _startRegistered;
    private bool _stopRegistered;
    private bool _disposed;

    public event Action? StartPressed;

    public event Action? StopPressed;

    public string? StartError { get; private set; }

    public string? StopError { get; private set; }

    /// <summary>测试用：直接向热键窗口投递 WM_HOTKEY，绕开操作系统输入注入（UIPI 可能拦截 keybd_event）。</summary>
    public static void PostForTest(Window window, bool start)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var id = start ? HotkeyStart : HotkeyStop;
        var vk = start ? VkF9 : VkF10;
        NativeMethods.PostMessage(handle, NativeMethods.WM_HOTKEY, (IntPtr)id, (IntPtr)((vk << 16) | 1));
    }

    public HotkeyManager(Window window)
    {
        _handle = new WindowInteropHelper(window).EnsureHandle();
        _source = HwndSource.FromHwnd(_handle) ?? throw new InvalidOperationException("窗口尚未创建 HWND");
        _source.AddHook(WndProc);

        _startRegistered = NativeMethods.RegisterHotKey(_handle, HotkeyStart, NativeMethods.MOD_NOREPEAT, VkF9);
        if (!_startRegistered)
        {
            StartError = Describe("F9");
        }

        _stopRegistered = NativeMethods.RegisterHotKey(_handle, HotkeyStop, NativeMethods.MOD_NOREPEAT, VkF10);
        if (!_stopRegistered)
        {
            StopError = Describe("F10");
        }

        CaptureLog.Write($"hotkeys start(F9)={_startRegistered} stop(F10)={_stopRegistered} " +
                         $"err={StartError ?? "-"} / {StopError ?? "-"}");
    }

    private static string Describe(string key)
    {
        var code = Marshal.GetLastWin32Error();
        return code == ErrorHotkeyAlreadyRegistered
            ? $"{key} 已被其他程序占用"
            : $"{key} 注册失败（Win32 {code}）";
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != NativeMethods.WM_HOTKEY)
        {
            return IntPtr.Zero;
        }

        switch (wParam.ToInt32())
        {
            case HotkeyStart:
                handled = true;
                StartPressed?.Invoke();
                break;
            case HotkeyStop:
                handled = true;
                StopPressed?.Invoke();
                break;
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_startRegistered)
        {
            NativeMethods.UnregisterHotKey(_handle, HotkeyStart);
        }

        if (_stopRegistered)
        {
            NativeMethods.UnregisterHotKey(_handle, HotkeyStop);
        }

        _source.RemoveHook(WndProc);
    }
}
