using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using RocoRecorder.Interop;

namespace RocoRecorder.UI;

/// <summary>
/// 目标窗口外面的淡金色预览框。
/// Windows 11 的 GraphicsCapture 自带一圈高亮黄色边框，系统不提供改色接口；
/// 这里关闭系统边框，用独立、鼠标穿透、置顶但不抢焦点的小窗口画一圈淡色框。
/// 窗口捕获只取目标窗口内容，因此这圈框不会被录进视频。
/// </summary>
internal sealed class PreviewBorderWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private readonly IntPtr _target;
    private readonly DispatcherTimer _timer;

    public PreviewBorderWindow(IntPtr target)
    {
        _target = target;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Focusable = false;
        IsHitTestVisible = false;

        Content = new Border
        {
            Background = Brushes.Transparent,
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0xC9, 0xA8, 0x6A)),
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(6),
            SnapsToDevicePixels = true,
        };

        SourceInitialized += (_, _) => MakeClickThrough();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => FollowTarget();
        _timer.Start();
        FollowTarget();
    }

    private void MakeClickThrough()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var style = NativeMethods.GetWindowLongPtr(handle, GWL_EXSTYLE).ToInt64();
        NativeMethods.SetWindowLongPtr(handle, GWL_EXSTYLE,
            new IntPtr(style | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
    }

    private void FollowTarget()
    {
        if (_target == IntPtr.Zero || NativeMethods.IsIconic(_target) ||
            !NativeMethods.GetWindowRect(_target, out var rect))
        {
            Visibility = Visibility.Hidden;
            return;
        }

        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        if (width < 32 || height < 32)
        {
            Visibility = Visibility.Hidden;
            return;
        }

        // WPF 用 DIP，Win32 用物理像素；目标窗口与宿主通常同一 DPI。
        var dpi = NativeMethods.GetDpiForWindow(_target);
        var scale = dpi <= 0 ? 1.0 : dpi / 96.0;
        Left = rect.Left / scale;
        Top = rect.Top / scale;
        Width = width / scale;
        Height = height / scale;
        if (Visibility != Visibility.Visible)
        {
            Visibility = Visibility.Visible;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        base.OnClosed(e);
    }
}
