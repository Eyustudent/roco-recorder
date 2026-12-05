using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using RocoRecorder.Compendium;

namespace RocoRecorder.Studio;

/// <summary>轻量取色器：预设色板 + RGB/HSV 滑杆 + 十六进制输入，不引入第三方依赖。</summary>
public sealed class ColorPickerWindow : Window
{
    private static readonly string[] Presets =
    [
        "#FFFFFF", "#F8F8F8", "#E6E6E6", "#B8B8B8", "#8A8A8A", "#555555", "#2A2A2A", "#1E1E1E", "#000000",
        "#F2C96B", "#E8893C", "#D4772A", "#C0392B", "#E74C3C", "#F5A25C", "#F7DC6F", "#F4D03F", "#B7950B",
        "#6FAF5F", "#8FD18F", "#27AE60", "#1E8449", "#2ECC71", "#A9DFBF", "#3A82C4", "#5DADE2", "#1F618D",
        "#6B5AB0", "#8A63C9", "#A569BD", "#D2B4DE", "#E08A3C", "#D9563F", "#5BAE63", "#7C7C73", "#33332F",
    ];

    private readonly Border _preview;
    private readonly TextBox _hex;
    private readonly Slider _r;
    private readonly Slider _g;
    private readonly Slider _b;
    private readonly Slider _h;
    private readonly Slider _s;
    private readonly Slider _v;
    private readonly TextBlock _rgbText;
    private readonly TextBlock _hsvText;
    private bool _sync;
    private Color _color;

    public ColorPickerWindow(Color initial)
    {
        Title = "选择颜色";
        Width = 500;
        Height = 660;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E));
        Foreground = new SolidColorBrush(Color.FromRgb(0xE6, 0xE6, 0xE6));
        _color = initial;

        var root = new StackPanel { Margin = new Thickness(16), Width = 452 };

        var header = new Grid { Height = 44 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _preview = new Border
        {
            Width = 44,
            Height = 44,
            CornerRadius = new CornerRadius(8),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55)),
            BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(initial),
        };
        _hex = new TextBox
        {
            Text = ToHex(initial),
            FontSize = 14,
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0),
        };
        _hex.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                CommitHex();
            }
        };
        _hex.LostFocus += (_, _) => CommitHex();
        header.Children.Add(_preview);
        var hexHost = new Grid();
        hexHost.Children.Add(_hex);
        Grid.SetColumn(hexHost, 1);
        header.Children.Add(hexHost);
        root.Children.Add(header);

        root.Children.Add(Label("预设颜色", 10));
        var palette = new UniformGrid { Columns = 9, Margin = new Thickness(0, 4, 0, 12) };
        foreach (var text in Presets)
        {
            var color = (Color)ColorConverter.ConvertFromString(text)!;
            var swatch = new Border
            {
                Width = 34,
                Height = 26,
                Margin = new Thickness(2),
                CornerRadius = new CornerRadius(4),
                Background = new SolidColorBrush(color),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x44, 0x44, 0x44)),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                ToolTip = text,
            };
            swatch.MouseLeftButtonDown += (_, _) => SetColor(color);
            palette.Children.Add(swatch);
        }

        root.Children.Add(palette);

        _rgbText = Label("RGB", 10);
        root.Children.Add(_rgbText);
        _r = SliderRow(root, "R", 0, 255, initial.R, out var rValue);
        _g = SliderRow(root, "G", 0, 255, initial.G, out var gValue);
        _b = SliderRow(root, "B", 0, 255, initial.B, out var bValue);

        _hsvText = Label("HSV", 10);
        root.Children.Add(_hsvText);
        var hsv = ToHsv(initial);
        _h = SliderRow(root, "H", 0, 360, hsv.H, out var hValue);
        _s = SliderRow(root, "S", 0, 100, hsv.S, out var sValue);
        _v = SliderRow(root, "V", 0, 100, hsv.V, out var vValue);

        _r.ValueChanged += (_, _) => FromRgb();
        _g.ValueChanged += (_, _) => FromRgb();
        _b.ValueChanged += (_, _) => FromRgb();
        _h.ValueChanged += (_, _) => FromHsv();
        _s.ValueChanged += (_, _) => FromHsv();
        _v.ValueChanged += (_, _) => FromHsv();

        var buttons = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var cancel = new Button { Content = "取消", Height = 34, Margin = new Thickness(0, 0, 6, 0), IsCancel = true };
        var ok = new Button { Content = "确定", Height = 34, Margin = new Thickness(6, 0, 0, 0), IsDefault = true };
        ok.Click += (_, _) =>
        {
            DialogResult = true;
            Close();
        };
        cancel.Click += (_, _) =>
        {
            DialogResult = false;
            Close();
        };
        buttons.Children.Add(cancel);
        Grid.SetColumn(ok, 1);
        buttons.Children.Add(ok);
        root.Children.Add(buttons);

        Content = root;
        SetColor(initial);
    }

    public Color SelectedColor => _color;

    public void RenderTo(string outputPath)
    {
        var root = (FrameworkElement)Content;
        root.Measure(new Size(Width, Height));
        root.Arrange(new Rect(0, 0, Width, Height));
        root.UpdateLayout();
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
            Math.Max(1, (int)Math.Ceiling(root.ActualWidth) + 32),
            Math.Max(1, (int)Math.Ceiling(root.ActualHeight) + 32),
            96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var stream = System.IO.File.Create(outputPath);
        encoder.Save(stream);
    }

    private static TextBlock Label(string text, double top) => new()
    {
        Text = text,
        Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x8A)),
        FontSize = 11,
        Margin = new Thickness(0, top, 0, 2),
    };

    private Slider SliderRow(Panel parent, string label, double min, double max, double value,
        out TextBlock valueText)
    {
        var grid = new Grid { Height = 28 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        var name = new TextBlock
        {
            Text = label,
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromRgb(0xB8, 0xB8, 0xB8)),
        };
        var slider = new Slider
        {
            Minimum = min,
            Maximum = max,
            Value = value,
            IsSnapToTickEnabled = true,
            TickFrequency = 1,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 6, 0),
        };
        valueText = new TextBlock
        {
            Text = value.ToString("0", CultureInfo.InvariantCulture),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Right,
            Foreground = new SolidColorBrush(Color.FromRgb(0xB8, 0xB8, 0xB8)),
        };
        var text = valueText;
        slider.ValueChanged += (_, _) =>
            text.Text = slider.Value.ToString("0", CultureInfo.InvariantCulture);
        grid.Children.Add(name);
        Grid.SetColumn(slider, 1);
        grid.Children.Add(slider);
        Grid.SetColumn(valueText, 2);
        grid.Children.Add(valueText);
        parent.Children.Add(grid);
        return slider;
    }

    private void FromRgb()
    {
        if (_sync)
        {
            return;
        }

        SetColor(Color.FromRgb((byte)_r.Value, (byte)_g.Value, (byte)_b.Value), updateRgb: false, updateHsv: true);
    }

    private void FromHsv()
    {
        if (_sync)
        {
            return;
        }

        SetColor(FromHsv(_h.Value, _s.Value / 100.0, _v.Value / 100.0), updateRgb: true, updateHsv: false);
    }

    private void CommitHex()
    {
        if (!CompendiumTheme.TryColor(_hex.Text, out var color))
        {
            return;
        }

        SetColor(color);
    }

    private void SetColor(Color color, bool updateRgb = true, bool updateHsv = true)
    {
        _sync = true;
        _color = color;
        _preview.Background = new SolidColorBrush(color);
        _hex.Text = ToHex(color);
        if (updateRgb)
        {
            _r.Value = color.R;
            _g.Value = color.G;
            _b.Value = color.B;
        }

        _rgbText.Text = $"RGB  {color.R}, {color.G}, {color.B}";
        if (updateHsv)
        {
            var hsv = ToHsv(color);
            _h.Value = hsv.H;
            _s.Value = hsv.S;
            _v.Value = hsv.V;
            _hsvText.Text = $"HSV  {hsv.H:0}°, {hsv.S:0}%, {hsv.V:0}%";
        }
        else
        {
            var hsv = ToHsv(color);
            _hsvText.Text = $"HSV  {hsv.H:0}°, {hsv.S:0}%, {hsv.V:0}%";
        }

        _sync = false;
    }

    private static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    private static (double H, double S, double V) ToHsv(Color color)
    {
        double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;
        var h = 0.0;
        if (delta > 0.00001)
        {
            if (max == r)
            {
                h = 60 * (((g - b) / delta) % 6);
            }
            else if (max == g)
            {
                h = 60 * (((b - r) / delta) + 2);
            }
            else
            {
                h = 60 * (((r - g) / delta) + 4);
            }
        }

        if (h < 0)
        {
            h += 360;
        }

        var s = max <= 0.00001 ? 0 : delta / max;
        return (h, s * 100, max * 100);
    }

    private static Color FromHsv(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360;
        var c = v * s;
        var x = c * (1 - Math.Abs((h / 60) % 2 - 1));
        var m = v - c;
        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return Color.FromRgb(
            (byte)Math.Round((r + m) * 255),
            (byte)Math.Round((g + m) * 255),
            (byte)Math.Round((b + m) * 255));
    }
}
