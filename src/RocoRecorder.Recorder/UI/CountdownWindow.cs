using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using RocoRecorder.Capture;
using RocoRecorder.Interop;

namespace RocoRecorder.UI;

/// <summary>
/// T5：F9 开始前的 3 秒倒计时浮窗。无边框、置顶、不抢焦点，
/// 并标记为“从捕获中排除”，不会出现在录像里。
/// </summary>
public sealed class CountdownWindow : Window
{
    private readonly TextBlock _number;
    private readonly DispatcherTimer _timer;
    private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _remaining;

    public CountdownWindow(int seconds)
    {
        _remaining = Math.Max(1, seconds);

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _number = new TextBlock
        {
            Text = _remaining.ToString(),
            FontSize = 88,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 0, 0, 4),
        };

        var hint = new TextBlock
        {
            Text = "即将开始录制",
            FontSize = 16,
            Foreground = new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xC8)),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
        };

        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xD8, 0x11, 0x11, 0x11)),
            CornerRadius = new CornerRadius(14),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xB3, 0x33, 0x33)),
            BorderThickness = new Thickness(2),
            Padding = new Thickness(64, 28, 64, 32),
            Child = new StackPanel { Children = { _number, hint } },
        };

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += OnTick;
        Loaded += (_, _) => _timer.Start();
    }

    public Task Completion => _done.Task;

    public static async Task ShowAsync(Window? owner, int seconds)
    {
        var window = new CountdownWindow(seconds);
        if (owner is not null && owner.IsVisible)
        {
            window.Owner = owner;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

        window.Show();
        await window.Completion;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        _remaining--;
        if (_remaining <= 0)
        {
            _timer.Stop();
            Close();
            return;
        }

        _number.Text = _remaining.ToString();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (!NativeMethods.SetWindowDisplayAffinity(hwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE))
        {
            CaptureLog.Write("countdown: SetWindowDisplayAffinity failed");
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        _done.TrySetResult();
        base.OnClosed(e);
    }
}
