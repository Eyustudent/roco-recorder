using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using RocoRecorder.Capture;
using RocoRecorder.Interop;

namespace RocoRecorder.UI;

/// <summary>
/// T5：录制指示窗。置顶小窗显示“● REC 00:12 · 音频 ✓”，
/// 通过 WDA_EXCLUDEFROMCAPTURE 保证不会被录进画面（Win10 2004+）。
/// </summary>
public sealed class RecordingIndicator : Window
{
    private readonly TextBlock _text;
    private readonly DispatcherTimer _timer;
    private DateTime _startedAt;
    private bool _audio;

    public RecordingIndicator()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;

        _text = new TextBlock
        {
            Text = "● REC 00:00",
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x8A)),
            Margin = new Thickness(12, 6, 12, 6),
        };

        Content = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x14, 0x14, 0x14)),
            CornerRadius = new CornerRadius(8),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x88, 0xB3, 0x33, 0x33)),
            BorderThickness = new Thickness(1),
            Child = _text,
        };

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += (_, _) => UpdateText();
    }

    public void ShowFor(DateTime startedAt, bool audio, string corner = "TopRight")
    {
        _startedAt = startedAt;
        _audio = audio;
        UpdateText();

        if (!IsVisible)
        {
            Show();
        }

        UpdateLayout();
        var area = SystemParameters.WorkArea;
        const double margin = 16;
        var width = ActualWidth > 0 ? ActualWidth : 220;
        var height = ActualHeight > 0 ? ActualHeight : 34;
        var isRight = corner is not ("TopLeft" or "BottomLeft");
        var isBottom = corner is "BottomLeft" or "BottomRight";
        Left = isRight ? area.Right - margin - width : area.Left + margin;
        Top = isBottom ? area.Bottom - margin - height : area.Top + margin;

        _timer.Start();
    }

    public void HideIndicator()
    {
        _timer.Stop();
        if (IsVisible)
        {
            Hide();
        }
    }

    private void UpdateText()
    {
        var elapsed = DateTime.Now - _startedAt;
        _text.Text = $"● REC {elapsed:mm\\:ss} · {(_audio ? "音频 ✓" : "音频 ×")}";
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        if (!NativeMethods.SetWindowDisplayAffinity(hwnd, NativeMethods.WDA_EXCLUDEFROMCAPTURE))
        {
            CaptureLog.Write("indicator: SetWindowDisplayAffinity failed（录像中可能包含指示窗）");
        }
    }
}
