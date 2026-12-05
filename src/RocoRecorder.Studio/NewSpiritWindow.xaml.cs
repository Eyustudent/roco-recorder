using System.IO;
using System.Windows;
using Microsoft.Win32;
using RocoRecorder.Data;

namespace RocoRecorder.Studio;

public partial class NewSpiritWindow : Window
{
    private static readonly string[] Types =
    [
        "光", "草", "火", "水", "冰", "电", "地", "翼", "毒", "虫", "龙",
        "幻", "萌", "武", "幽", "恶", "机械", "普通",
    ];

    public NewSpiritWindow()
    {
        InitializeComponent();
        Type1Box.ItemsSource = Types;
        Type2Box.ItemsSource = new[] { "（无）" }.Concat(Types).ToArray();
        Type1Box.SelectedItem = "光";
        Type2Box.SelectedIndex = 0;
        NameBox.Focus();
    }

    public string SpiritName { get; private set; } = "";

    public int DexNo { get; private set; }

    public IReadOnlyList<string> SelectedTypes { get; private set; } = [];

    public SpiritStats Stats { get; private set; } = new(0, 0, 0, 0, 0, 0);

    public string? Description { get; private set; }

    public string? IconPath { get; private set; }

    private void OnBrowseIcon(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择精灵图标",
            Filter = "图片|*.png;*.jpg;*.jpeg;*.webp;*.bmp|所有文件|*.*",
        };
        if (dialog.ShowDialog(this) == true)
        {
            IconBox.Text = dialog.FileName;
        }
    }

    private void OnCreate(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        if (name.Length == 0)
        {
            MessageBox.Show(this, "名称不能为空。", "新增精灵", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!int.TryParse(DexBox.Text.Trim(), out var dexNo) || dexNo <= 0)
        {
            MessageBox.Show(this, "图鉴编号必须是正整数。", "新增精灵", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var stats = new[]
        {
            ReadStat(HpBox.Text, "生命"), ReadStat(AtkBox.Text, "物攻"), ReadStat(SpaBox.Text, "魔攻"),
            ReadStat(DefBox.Text, "物防"), ReadStat(SpdBox.Text, "魔防"), ReadStat(SpeBox.Text, "速度"),
        };
        if (stats.Any(value => value is null))
        {
            return;
        }

        var statValues = stats.Select(value => value!.Value).ToArray();

        var types = new List<string>();
        var type1 = Type1Box.SelectedItem as string;
        if (type1 is not null)
        {
            types.Add(type1);
        }

        if (Type2Box.SelectedItem is string type2 && type2 != "（无）" && type2 != type1)
        {
            types.Add(type2);
        }

        if (types.Count == 0)
        {
            MessageBox.Show(this, "至少选择一个属性。", "新增精灵", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var icon = IconBox.Text.Trim();
        if (icon.Length > 0 && !File.Exists(icon))
        {
            MessageBox.Show(this, "图标文件不存在。", "新增精灵", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SpiritName = name;
        DexNo = dexNo;
        SelectedTypes = types;
        Stats = new SpiritStats(statValues[0], statValues[1], statValues[2], statValues[3], statValues[4], statValues[5]);
        Description = string.IsNullOrWhiteSpace(DescriptionBox.Text) ? null : DescriptionBox.Text.Trim();
        IconPath = icon.Length == 0 ? null : icon;
        DialogResult = true;
    }

    private int? ReadStat(string text, string label)
    {
        if (!int.TryParse(text.Trim(), out var value) || value is < 0 or > 255)
        {
            MessageBox.Show(this, $"{label}必须是 0–255 的整数。", "新增精灵",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }

        return value;
    }
}
