using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using RocoRecorder.Capture;
using RocoRecorder.Compendium;
using RocoRecorder.Input;
using RocoRecorder.Settings;
using RocoRecorder.UI;

namespace RocoRecorder.Shell;

/// <summary>
/// 程序外壳：左侧导航（录制 / 图鉴）+ 右侧内容区。
/// 托盘、单实例、全局设置、崩溃恢复仍由 App 持有；F9/F10 热键由本窗口注册。
/// </summary>
public partial class ShellWindow : Window
{
    private AppSettings _settings = new();
    private HotkeyManager? _hotkeys;
    private bool _allowClose;
    private bool _closing;

    public event Action<bool>? PreviewStateChanged;
    public event Action<bool>? RecordingStateChanged;
    public event Action<string, string>? NotifyRequested;

    public ShellWindow()
    {
        InitializeComponent();
        CompendiumTheme.Apply(this, ThemeStore.Load());

        // 录制面板仍只负责录制；通知/状态变化由外壳转发给托盘。
        Recorder.PreviewStateChanged += v => PreviewStateChanged?.Invoke(v);
        Recorder.RecordingStateChanged += v => RecordingStateChanged?.Invoke(v);
        Recorder.NotifyRequested += (title, text) => NotifyRequested?.Invoke(title, text);
        Recorder.SettingsRequested += OpenSettings;
        Closing += OnClosing;
    }

    public void Initialize(AppSettings settings)
    {
        _settings = settings;
        Recorder.Initialize(settings);
        UpdateDataVersion();
    }

    private void UpdateDataVersion()
    {
        Compendium.Refresh();
        DataVersionText.Text = "数据版本：" + Compendium.DataVersion;
    }

    private void OnNavChecked(object sender, RoutedEventArgs e)
    {
        if (Recorder is null || Compendium is null)
        {
            // XAML 解析阶段 IsChecked=True 先于内容区字段赋值，默认布局由 XAML 保证。
            return;
        }

        var showCompendium = ReferenceEquals(sender, CompendiumNav);
        Recorder.Visibility = showCompendium ? Visibility.Collapsed : Visibility.Visible;
        Compendium.Visibility = showCompendium ? Visibility.Visible : Visibility.Collapsed;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        try
        {
            _hotkeys = new HotkeyManager(this);
            _hotkeys.StartPressed += Recorder.StartRecordingWithCountdown;
            _hotkeys.StopPressed += Recorder.StopRecordingFromHotkey;

            var errors = new[] { _hotkeys.StartError, _hotkeys.StopError }
                .Where(x => !string.IsNullOrEmpty(x))
                .ToArray();
            Recorder.SetStatus(errors.Length > 0
                ? "热键注册失败：" + string.Join("；", errors)
                : "就绪：F9 开始录制，F10 停止录制");
        }
        catch (Exception ex)
        {
            CaptureLog.Write("hotkey init failed: " + ex);
            Recorder.SetStatus("热键不可用：" + ex.Message);
        }
    }

    public void OpenSettings()
    {
        var saved = SettingsWindow.ShowFor(this, _settings);
        if (saved == true)
        {
            Recorder.RefreshSettings();
            Recorder.SetStatus("设置已保存");
        }
    }

    public void OpenOutputDirectory()
    {
        try
        {
            Directory.CreateDirectory(_settings.OutputDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_settings.OutputDirectory}\"")
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "无法打开目录：" + ex.Message, "错误",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>切换录像保存目录（设置页与测试共用；录制中禁止）。</summary>
    public bool SetOutputDirectory(string directory)
    {
        if (Recorder.IsBusy)
        {
            MessageBox.Show(this, "录制中不能更改保存位置，请先停止录制。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }

        if (string.IsNullOrWhiteSpace(directory))
        {
            return false;
        }

        try
        {
            Directory.CreateDirectory(directory);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "无法使用该目录：" + ex.Message, "错误",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        _settings.OutputDirectory = directory;
        SettingsStore.Save(_settings);
        Recorder.SetStatus("录像保存位置已改为：" + _settings.OutputDirectory);
        CaptureLog.Write("output directory changed: " + _settings.OutputDirectory);
        return true;
    }

    public void TogglePreview() => Recorder.TogglePreview();

    public void StartRecordingFromTray() => Recorder.StartRecordingFromTray();

    public void StopRecording() => Recorder.StopRecording();

    public void ShowFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    public void RequestExit()
    {
        _allowClose = true;
        Close();
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_closing)
        {
            return;
        }

        _closing = true;
        try
        {
            DisposeCapture();

            if (!_allowClose && Application.Current is App app &&
                app.MainWindowInstance is not null && _settings.CloseToTray)
            {
                // 仅当用户显式开启“关闭到托盘”时才隐藏；默认关闭窗口即退出进程。
                e.Cancel = true;
                Hide();
            }
        }
        finally
        {
            _closing = false;
        }
    }

    public void DisposeCapture()
    {
        try
        {
            _hotkeys?.Dispose();
        }
        catch
        {
            // ignored
        }

        _hotkeys = null;
        Recorder.DisposeCapture();
    }

    // ---- 自检/诊断转发（--uitest / --hotkeytest / --uinshot） ----

    public int WindowCount => Recorder.WindowCount;

    public int ScreenCount => Recorder.ScreenCount;

    public void UseScreenModeForTest(bool enabled) => Recorder.UseScreenModeForTest(enabled);

    public bool SelectRecorderWindowForTest(string titlePart) => Recorder.SelectWindowForTest(titlePart);

    public bool RecorderAutoStopTriggeredForTest => Recorder.AutoStopTriggeredForTest;

    public void StartRecorderPreviewForTest() => Recorder.StartPreviewForTest();

    public void StopRecorderPreviewForTest() => Recorder.StopPreview();

    public string ScreenCheckForegroundForTest => Recorder.ScreenCheckForegroundForTest;

    public bool RecordingActive => Recorder.RecordingActive;

    public string HotkeyStateForTest =>
        _hotkeys is null
            ? "none"
            : $"{_hotkeys.StartError ?? "ok"}|{_hotkeys.StopError ?? "ok"}";

    public string? SelectedTitle => Recorder.SelectedTitle;

    public string StatusSnapshot => Recorder.StatusSnapshot;

    public bool IsBusy => Recorder.IsBusy;

    // ---- 导航自检（--navtest）：验证默认录制页与“图鉴”切换 ----

    public bool IsRecorderVisibleForTest => Recorder.Visibility == Visibility.Visible;

    public bool IsCompendiumVisibleForTest => Compendium.Visibility == Visibility.Visible;

    public string CompendiumDataVersionForTest => Compendium.DataVersion;

    public void SelectCompendiumForTest() => CompendiumNav.IsChecked = true;

    public void SelectRecorderForTest() => RecorderNav.IsChecked = true;

    // ---- 图鉴自检（--compendiumtest）：数据加载、详情、变体、虚拟化 ----

    public int CompendiumSpeciesCountForTest => Compendium.SpeciesCountForTest;

    public string CompendiumPageModeForTest => Compendium.PageModeForTest;

    public int CompendiumRealizedRowsForTest => Compendium.RealizedRowCountForTest;

    public string CompendiumDetailTitleForTest => Compendium.DetailTitleForTest;

    public int CompendiumSkillCountForTest => Compendium.SkillCountForTest;

    public string CompendiumFirstSkillForTest => Compendium.FirstSkillForTest;

    public int CompendiumVariantCountForTest => Compendium.VariantCountForTest;

    public long CompendiumLoadMillisecondsForTest => Compendium.LoadMillisecondsForTest;

    public string CompendiumSelectForTest(string id) => Compendium.SelectSpiritForTest(id);

    public int CompendiumFilterCountForTest(string keyword, string type) =>
        Compendium.FilterCountForTest(keyword, type);

    public string CompendiumClickFirstRowForTest() => Compendium.ClickFirstRowForTest();

    public string CompendiumShowSpiritForTest(string id) => Compendium.ShowSpiritForTest(id);

    public string CompendiumMoveSpeciesForTest(int delta) => Compendium.MoveSpeciesForTest(delta);

    public void CompendiumScrollToSkillsForTest() => Compendium.ScrollToSkillsForTest();

    // ---- T13 自检：排序、清空筛选、技能图鉴、属性占位 ----

    public int CompendiumSetSortForTest(string sort) => Compendium.SetSortForTest(sort);

    public string CompendiumFirstVisibleSpiritForTest => Compendium.FirstVisibleSpiritForTest;

    public int CompendiumFirstVisibleDexForTest => Compendium.FirstVisibleDexForTest;

    public int CompendiumFirstVisibleTotalForTest => Compendium.FirstVisibleTotalForTest;

    public int CompendiumFilteredCountForTest => Compendium.FilteredCountForTest;

    public int CompendiumTotalSpiritCountForTest => Compendium.TotalSpiritCountForTest;

    public int CompendiumClearFiltersForTest() => Compendium.ClearFiltersForTest();

    public string CompendiumShowTabForTest(string tab) => Compendium.ShowTabForTest(tab);

    public string CompendiumTabForTest => Compendium.TabForTest;

    public int CompendiumSkillCatalogCountForTest => Compendium.SkillCatalogCountForTest;

    public string CompendiumOpenFirstSkillForTest() => Compendium.OpenFirstSkillForTest();

    public string CompendiumSkillPageModeForTest => Compendium.SkillPageModeForTest;

    public string CompendiumBackFromSkillDetailForTest() => Compendium.BackFromSkillDetailForTest();

    public int CompendiumSkillLearnerCountForTest => Compendium.SkillLearnerCountForTest;

    public string CompendiumFirstSkillLearnerForTest => Compendium.FirstSkillLearnerForTest;

    public string CompendiumOpenFirstLearnerForTest() => Compendium.OpenFirstLearnerForTest();

    public string CompendiumBackToSkillForTest() => Compendium.BackToSkillForTest();

    public int CompendiumSkillFilterCountForTest(string keyword, string? type, string? category) =>
        Compendium.SkillFilterCountForTest(keyword, type, category);

    public int CompendiumClearSkillFiltersForTest() => Compendium.ClearSkillFiltersForTest();

    public string CompendiumTypePlaceholderForTest => Compendium.TypePlaceholderForTest;

    public int CompendiumTypeBadgeCountForTest => Compendium.TypeBadgeCountForTest;

    public string CompendiumTypeViewForTest => Compendium.TypeViewForTest;

    public int CompendiumTypeMatrixRowCountForTest => Compendium.TypeMatrixRowCountForTest;

    public int CompendiumTypeMatrixCellCountForTest => Compendium.TypeMatrixCellCountForTest;

    public string CompendiumTypeMultiplierForTest(string attacker, string defender) =>
        Compendium.TypeMultiplierForTest(attacker, defender);

    public string CompendiumSetTypeViewForTest(string view) => Compendium.SetTypeViewForTest(view);

    public string CompendiumCompareFirstForTest(int count) => Compendium.CompareFirstForTest(count);

    public string CompendiumCompareSpiritsForTest(string[] ids) => Compendium.CompareSpiritsForTest(ids);

    public int CompendiumCompareCountForTest => Compendium.CompareCountForTest;

    public string CompendiumCompareNamesForTest => Compendium.CompareNamesForTest;

    public string CompendiumCompareBaselineForTest => Compendium.CompareBaselineForTest;

    public int CompendiumCompareColumnCountForTest => Compendium.CompareColumnCountForTest;

    public int CompendiumCompareCommonCountForTest => Compendium.CompareCommonCountForTest;

    public int CompendiumCompareUniqueCountForTest(int index) => Compendium.CompareUniqueCountForTest(index);

    public string CompendiumCompareStatForTest(string label, int index) =>
        Compendium.CompareStatForTest(label, index);

    public void CompendiumSetCompareBaselineForTest(string id) =>
        Compendium.SetCompareBaselineForTest(id);

    public void CompendiumCompareRemoveForTest(string id) => Compendium.CompareRemoveForTest(id);

    public void CompendiumCompareClearForTest() => Compendium.CompareClearForTest();

    public int CompendiumToggleSpiritFavoriteForTest(string id) =>
        Compendium.ToggleSpiritFavoriteForTest(id);

    public int CompendiumToggleSkillFavoriteForTest(string id) =>
        Compendium.ToggleSkillFavoriteForTest(id);

    public int CompendiumFavoriteSpiritCountForTest => Compendium.FavoriteSpiritCountForTest;

    public int CompendiumFavoriteSkillCountForTest => Compendium.FavoriteSkillCountForTest;

    public int CompendiumRecentSpiritCountForTest => Compendium.RecentSpiritCountForTest;

    public int CompendiumRecentSkillCountForTest => Compendium.RecentSkillCountForTest;

    public string CompendiumFavoriteSpiritGroupForTest(string id) =>
        Compendium.FavoriteSpiritGroupForTest(id);

    public string CompendiumFavoriteSkillGroupForTest(string id) =>
        Compendium.FavoriteSkillGroupForTest(id);

    public void CompendiumSetSpiritFavoriteGroupForTest(string id, string group) =>
        Compendium.SetSpiritFavoriteGroupForTest(id, group);

    public int CompendiumSetScopeForTest(string scope) => Compendium.SetScopeForTest(scope);

    public int CompendiumSetSkillScopeForTest(string scope) => Compendium.SetSkillScopeForTest(scope);

    public void CompendiumClearFavoritesForTest() => Compendium.ClearFavoritesForTest();

    public string CompendiumLayoutModeForTest => Compendium.LayoutModeForTest;

    public int CompendiumLayoutCardCountForTest => Compendium.LayoutCardCountForTest;

    public double CompendiumLayoutListWidthForTest => Compendium.LayoutListWidthForTest;

    public string CompendiumAccentHexForTest => Compendium.AccentHexForTest;

    public void CompendiumApplyThemeForTest(ThemeConfig config) => Compendium.ApplyThemeForTest(config);

    public void CompendiumApplyLayoutForTest(CompendiumLayout layout) => Compendium.ApplyLayoutForTest(layout);
}
