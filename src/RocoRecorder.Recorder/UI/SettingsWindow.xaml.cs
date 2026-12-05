using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using RocoRecorder.Capture;
using RocoRecorder.Settings;

namespace RocoRecorder.UI;

/// <summary>T9：设置页。所有项保存后立即写盘（FR-R-11），并回传给主窗口应用。</summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;

    public SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        LoadFrom(new AppSettings
        {
            OutputDirectory = settings.OutputDirectory,
            Fps = settings.Fps,
            CaptureAudio = settings.CaptureAudio,
            CountdownSeconds = settings.CountdownSeconds,
            ShowIndicator = settings.ShowIndicator,
            IndicatorCorner = settings.IndicatorCorner,
            BeepEnabled = settings.BeepEnabled,
            NotifyEnabled = settings.NotifyEnabled,
            ConvertToMp4 = settings.ConvertToMp4,
            CloseToTray = settings.CloseToTray,
            VideoBitrateKbps = settings.VideoBitrateKbps,
            RecordHeight = settings.RecordHeight,
        });
        UpdateSpaceText();
    }

    private void LoadFrom(AppSettings source)
    {
        OutputBox.Text = source.OutputDirectory;
        SelectByTag(FpsCombo, source.Fps.ToString());
        SelectByTag(ResolutionCombo, source.RecordHeight >= 1080 ? "1080" : source.RecordHeight >= 720 ? "720" : source.RecordHeight > 0 ? "480" : "0");
        BitrateBox.Text = Math.Clamp(source.VideoBitrateKbps, 500, 100_000).ToString();
        SelectByTag(CountdownCombo, source.CountdownSeconds >= 5 ? "5" : source.CountdownSeconds > 0 ? "3" : "0");
        IndicatorCheck.IsChecked = source.ShowIndicator;
        SelectByTag(CornerCombo, source.IndicatorCorner);
        AudioCheck.IsChecked = source.CaptureAudio;
        ConvertCheck.IsChecked = source.ConvertToMp4;
        BeepCheck.IsChecked = source.BeepEnabled;
        NotifyCheck.IsChecked = source.NotifyEnabled;
        TrayCheck.IsChecked = source.CloseToTray;
    }

    private static void SelectByTag(ComboBox combo, string tag)
    {
        foreach (var item in combo.Items)
        {
            if (item is ComboBoxItem { Tag: string value } && string.Equals(value, tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }

        if (combo.Items.Count > 0)
        {
            combo.SelectedIndex = 0;
        }
    }

    private static string TagOf(ComboBox combo, string fallback) =>
        (combo.SelectedItem as ComboBoxItem)?.Tag as string ?? fallback;

    private void UpdateSpaceText()
    {
        var dir = OutputBox.Text.Trim();
        var free = string.IsNullOrEmpty(dir) ? null : StorageGuard.GetFreeBytes(dir);
        var kbps = int.TryParse(BitrateBox.Text.Trim(), out var parsed) ? Math.Clamp(parsed, 500, 100_000) : 8000;
        var perMinuteMb = kbps * 60.0 / 8 / 1024;
        SpaceText.Text = free is null
            ? "无法读取磁盘剩余空间（不影响录制）"
            : $"该磁盘剩余 {StorageGuard.Format(free.Value)}；按 {kbps} kbps 预计每分钟约 {perMinuteMb:F0} MB（视频，另加音频）";
    }

    private void OnBrowseClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "选择录像保存位置",
            Multiselect = false,
            InitialDirectory = Directory.Exists(OutputBox.Text)
                ? OutputBox.Text
                : Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
        };

        if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            OutputBox.Text = dialog.FolderName;
            UpdateSpaceText();
        }
    }

    private void OnResetClick(object sender, RoutedEventArgs e)
    {
        LoadFrom(new AppSettings());
        UpdateSpaceText();
    }

    private void OnOpenConfigClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.ConfigDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{SettingsStore.ConfigDirectory}\"")
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "无法打开配置目录：" + ex.Message, "错误",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var directory = OutputBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(directory))
        {
            MessageBox.Show(this, "保存目录不能为空。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            Directory.CreateDirectory(directory);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "无法使用该目录：" + ex.Message, "错误",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        _settings.OutputDirectory = directory;
        if (int.TryParse(TagOf(FpsCombo, "60"), out var fps))
        {
            _settings.Fps = Math.Clamp(fps, 30, 120);
        }

        if (!int.TryParse(BitrateBox.Text.Trim(), out var bitrate) || bitrate < 500 || bitrate > 100_000)
        {
            MessageBox.Show(this, "录制码率需为 500–100000 之间的整数（单位 kbps）。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _settings.VideoBitrateKbps = bitrate;
        _settings.RecordHeight = int.TryParse(TagOf(ResolutionCombo, "0"), out var height) ? Math.Max(0, height) : 0;
        _settings.CountdownSeconds = int.TryParse(TagOf(CountdownCombo, "3"), out var countdown) ? countdown : 3;
        _settings.ShowIndicator = IndicatorCheck.IsChecked == true;
        _settings.IndicatorCorner = TagOf(CornerCombo, "TopRight");
        _settings.CaptureAudio = AudioCheck.IsChecked == true;
        _settings.ConvertToMp4 = ConvertCheck.IsChecked == true;
        _settings.BeepEnabled = BeepCheck.IsChecked == true;
        _settings.NotifyEnabled = NotifyCheck.IsChecked == true;
        _settings.CloseToTray = TrayCheck.IsChecked == true;
        SettingsStore.Save(_settings);
        CaptureLog.Write("settings saved via settings window");
        DialogResult = true;
    }

    public static bool? ShowFor(Window owner, AppSettings settings) =>
        new SettingsWindow(settings) { Owner = owner }.ShowDialog();
}
