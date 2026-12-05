using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using RocoRecorder.Compendium;

namespace RocoRecorder.Studio;

public partial class ThemeEditorWindow : Window
{
    private static readonly Dictionary<string, string> ColorLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["pageBackground"] = "页面背景",
        ["cardBackground"] = "卡片背景",
        ["cardBorder"] = "卡片描边",
        ["textPrimary"] = "正文主色",
        ["textSecondary"] = "正文次色",
        ["sectionTitle"] = "区块标题",
        ["accent"] = "强调色",
        ["accentHover"] = "强调色悬停",
        ["navBackground"] = "上一个/下一个",
        ["navHover"] = "导航悬停",
        ["chipBackground"] = "标签背景",
        ["chipBorder"] = "标签描边",
        ["chipText"] = "标签文字",
        ["listBackground"] = "列表背景",
        ["listBorder"] = "列表描边",
        ["listText"] = "列表文字",
        ["listSubText"] = "列表次文字",
        ["shellBackground"] = "外壳背景",
        ["shellText"] = "外壳文字",
        ["shellMuted"] = "外壳弱文字",
        ["shellBorder"] = "外壳描边",
        ["shellNavBackground"] = "导航背景",
        ["shellNavText"] = "导航文字",
        ["shellNavHover"] = "导航悬停",
        ["shellNavActive"] = "导航选中",
        ["shellNavActiveText"] = "导航选中文字",
    };

    private static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["card"] = "卡片圆角",
        ["hero"] = "头部卡片圆角",
        ["chip"] = "标签圆角",
        ["cardPadding"] = "卡片内边距",
        ["cardGap"] = "卡片间距",
        ["body"] = "正文字号",
        ["sectionTitle"] = "区块标题字号",
        ["heroName"] = "精灵名字号",
    };

    private readonly Action<ThemeConfig> _preview;
    private readonly Func<ThemeConfig, string> _save;
    private readonly List<ThemeToken> _tokens = [];
    private ThemeConfig _theme;
    private bool _updating;

    public ThemeEditorWindow(ThemeConfig config, Action<ThemeConfig> preview, Func<ThemeConfig, string> save)
    {
        InitializeComponent();
        _theme = config.Clone();
        _preview = preview;
        _save = save;
        BuildTokens();
        TokenList.ItemsSource = _tokens;
        TokenList.SelectedIndex = 0;
        _preview(_theme);
    }

    private void BuildTokens()
    {
        _tokens.Clear();
        foreach (var pair in _theme.Colors.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            _tokens.Add(new ThemeToken("color", pair.Key, "颜色", Label(pair.Key), pair.Value));
        }

        foreach (var pair in _theme.Radii.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            _tokens.Add(new ThemeToken("radius", pair.Key, "圆角", Label(pair.Key), FormatNumber(pair.Value)));
        }

        foreach (var pair in _theme.Spacing.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            _tokens.Add(new ThemeToken("spacing", pair.Key, "间距", Label(pair.Key), FormatNumber(pair.Value)));
        }

        foreach (var pair in _theme.Fonts.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            _tokens.Add(new ThemeToken("font", pair.Key, "字号", Label(pair.Key), FormatNumber(pair.Value)));
        }
    }

    private static string Label(string key) =>
        ColorLabels.TryGetValue(key, out var label) || Labels.TryGetValue(key, out label) ? label : key;

    private static string FormatNumber(double value) =>
        value.ToString("0.##", CultureInfo.InvariantCulture);

    private void OnTokenSelected(object sender, SelectionChangedEventArgs e)
    {
        if (TokenList.SelectedItem is not ThemeToken token)
        {
            return;
        }

        _updating = true;
        TokenTitle.Text = token.Label;
        TokenGroup.Text = $"{token.Group} · {token.Key}";
        ValueBox.Text = token.Kind == "color" ? token.RawValue : token.RawValue;
        HintText.Text = token.Kind switch
        {
            "color" => "颜色：支持 #RRGGBB / #AARRGGBB。",
            "radius" => "圆角：0–48。",
            "spacing" => "间距：0–48。",
            "font" => "字号：6–64。",
            _ => "",
        };
        UpdateSwatch(token.RawValue);
        ErrorText.Text = "";
        _updating = false;
    }

    private void OnValueChanged(object sender, TextChangedEventArgs e)
    {
        if (_updating || TokenList.SelectedItem is not ThemeToken token)
        {
            return;
        }

        var text = ValueBox.Text.Trim();
        if (text.Length == 0)
        {
            return;
        }

        if (token.Kind == "color")
        {
            if (!CompendiumTheme.TryColor(text, out var color))
            {
                ErrorText.Text = "颜色格式无法解析。";
                return;
            }

            var hex = CompendiumTheme.ToHex(color);
            _theme.Colors[token.Key] = hex;
            token.Update(hex);
            UpdateSwatch(hex);
        }
        else
        {
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            {
                ErrorText.Text = "请输入数字。";
                return;
            }

            value = token.Kind switch
            {
                "radius" or "spacing" => Math.Clamp(value, 0, 48),
                "font" => Math.Clamp(value, 6, 64),
                _ => value,
            };
            if (token.Kind == "radius")
            {
                _theme.Radii[token.Key] = value;
            }
            else if (token.Kind == "spacing")
            {
                _theme.Spacing[token.Key] = value;
            }
            else
            {
                _theme.Fonts[token.Key] = value;
            }

            token.Update(FormatNumber(value));
            UpdateSwatch("");
        }

        ErrorText.Text = "";
        _preview(_theme);
        TokenList.Items.Refresh();
    }

    private void UpdateSwatch(string raw)
    {
        if (raw.Length > 0 && CompendiumTheme.TryColor(raw, out var color))
        {
            Swatch.Background = new SolidColorBrush(color);
        }
        else
        {
            Swatch.Background = Brushes.Transparent;
        }
    }

    private void OnReset(object sender, RoutedEventArgs e)
    {
        _theme = ThemeConfig.Defaults();
        BuildTokens();
        TokenList.ItemsSource = null;
        TokenList.ItemsSource = _tokens;
        TokenList.SelectedIndex = 0;
        _preview(_theme);
    }

    private void OnImport(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "导入主题", Filter = "theme JSON|*.json|所有文件|*.*" };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(dialog.FileName);
            var config = JsonSerializer.Deserialize<ThemeConfig>(json, JsonOptions);
            if (config is null || !string.Equals(config.Schema, ThemeStore.Schema, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "不是有效的 theme@1 文件。", "导入主题",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _theme = config;
            BuildTokens();
            TokenList.ItemsSource = null;
            TokenList.ItemsSource = _tokens;
            TokenList.SelectedIndex = 0;
            _preview(_theme);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "导入失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnExport(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "导出主题",
            Filter = "theme JSON|*.json",
            FileName = "theme.json",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(_theme, JsonOptions));
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = _save(_theme);
            MessageBox.Show(this, "主题已保存：\n" + path, "保存主题",
                MessageBoxButton.OK, MessageBoxImage.Information);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "保存失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public void RenderTo(string path)
    {
        var root = (FrameworkElement)Content;
        root.UpdateLayout();
        var bitmap = new RenderTargetBitmap(
            Math.Max(1, (int)Math.Ceiling(root.RenderSize.Width)),
            Math.Max(1, (int)Math.Ceiling(root.RenderSize.Height) + 40),
            96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private sealed class ThemeToken(string kind, string key, string group, string label, string rawValue)
        : INotifyPropertyChanged
    {
        public string Kind { get; } = kind;

        public string Key { get; } = key;

        public string Group { get; } = group;

        public string Label { get; } = label;

        public string RawValue { get; private set; } = rawValue;

        public string Display => Label;

        public string ValueText => RawValue;

        public event PropertyChangedEventHandler? PropertyChanged;

        public void Update(string value)
        {
            RawValue = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RawValue)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ValueText)));
        }
    }
}
