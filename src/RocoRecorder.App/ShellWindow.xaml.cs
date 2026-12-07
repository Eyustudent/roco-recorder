using System.Diagnostics;
using System.IO;
using System.Windows;
using RocoRecorder.Capture;
using RocoRecorder.Input;
using RocoRecorder.Settings;
using RocoRecorder.UI;

namespace RocoRecorder.Shell;

/// <summary>
/// 录制版外壳：只承载 RecorderView。托盘、单实例、全局设置、崩溃恢复由 App 持有；
/// F9/F10 热键由本窗口注册。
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

    // ---- 自检/诊断转发（--uitest / --hotkeytest / --autorecordlive） ----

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
}
