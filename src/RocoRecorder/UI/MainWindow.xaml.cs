using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RocoRecorder.Capture;
using RocoRecorder.Input;
using RocoRecorder.Settings;

namespace RocoRecorder.UI;

public partial class MainWindow : Window
{
    private AppSettings _settings = new();
    private WgcCapture? _capture;
    private WriteableBitmap? _bitmap;
    private readonly DispatcherTimer _fpsTimer;
    private int _framesThisSecond;
    private int _framesLastSecond;
    private bool _allowClose;
    private bool _closing;

    private Recorder? _recorder;
    private bool _recordingPending;
    private bool _startingRecord;
    private bool _stopAfterStart;
    private bool _recording;
    private bool _recordFinishing;
    private RecordTarget? _recordTarget;
    private DateTime _recordStartedAt;
    private string _recordAudioLabel = "音频 —";
    private Task? _recordStartTask;
    private Task? _stopTask;
    private readonly DispatcherTimer _recordTimer;

    private HotkeyManager? _hotkeys;
    private RecordingIndicator? _indicator;
    private bool _countdownActive;
    private int _diskTicks;

    public event Action<bool>? PreviewStateChanged;
    public event Action<bool>? RecordingStateChanged;

    /// <summary>托盘气泡通知（由 TrayIcon 订阅）。</summary>
    public event Action<string, string>? NotifyRequested;

    public MainWindow()
    {
        InitializeComponent();

        _fpsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _fpsTimer.Tick += (_, _) =>
        {
            FpsText.Text = $"FPS {_framesLastSecond}";
            _framesLastSecond = _framesThisSecond;
            _framesThisSecond = 0;
        };
        _fpsTimer.Start();

        _recordTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _recordTimer.Tick += (_, _) =>
        {
            if (!_recording)
            {
                return;
            }

            var elapsed = DateTime.Now - _recordStartedAt;
            RecordText.Text = $"● REC {elapsed:mm\\:ss} · {_recordAudioLabel}";

            // 约每 5 秒检查一次磁盘剩余空间（T7 自动停止）。
            if (++_diskTicks % 10 == 0)
            {
                CheckDiskDuringRecording();
            }
        };

        Closing += OnClosing;
    }

    public void Initialize(AppSettings settings)
    {
        _settings = settings;
        ApplySettingsToUi();
        RefreshScreens();
        RefreshWindows();
    }

    /// <summary>把当前设置同步到主窗口控件（初始化与设置页保存后调用）。</summary>
    private void ApplySettingsToUi()
    {
        var kbps = Math.Clamp(_settings.VideoBitrateKbps, 500, 100_000);
        var perMinuteMb = kbps * 60.0 / 8 / 1024;
        RecordBtn.ToolTip =
            $"{kbps} kbps ≈ {perMinuteMb:F0} MB/分钟（视频，另加 192 kbps 音频）";
    }

    public void OpenSettings()
    {
        var saved = SettingsWindow.ShowFor(this, _settings);
        if (saved == true)
        {
            ApplySettingsToUi();
            StatusText.Text = "设置已保存";
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        try
        {
            _hotkeys = new HotkeyManager(this);
            _hotkeys.StartPressed += OnHotkeyStart;
            _hotkeys.StopPressed += OnHotkeyStop;

            var errors = new[] { _hotkeys.StartError, _hotkeys.StopError }
                .Where(x => !string.IsNullOrEmpty(x))
                .ToArray();
            if (errors.Length > 0)
            {
                StatusText.Text = "热键注册失败：" + string.Join("；", errors);
            }
            else
            {
                StatusText.Text = "就绪：F9 开始录制，F10 停止录制";
            }
        }
        catch (Exception ex)
        {
            CaptureLog.Write("hotkey init failed: " + ex);
            StatusText.Text = "热键不可用：" + ex.Message;
        }
    }

    /// <summary>提示音 + 托盘通知（都可以在设置里关闭）。</summary>
    private void NotifyUser(string title, string text)
    {
        if (_settings.BeepEnabled)
        {
            try
            {
                System.Media.SystemSounds.Asterisk.Play();
            }
            catch
            {
                // ignored
            }
        }

        if (_settings.NotifyEnabled)
        {
            try
            {
                NotifyRequested?.Invoke(title, text);
            }
            catch
            {
                // ignored
            }
        }
    }

    /// <summary>T7：开始前检查磁盘。返回 false 表示拒绝开始。</summary>
    private bool CheckDiskBeforeStart()
    {
        var free = StorageGuard.GetFreeBytes(_settings.OutputDirectory);
        if (free is null)
        {
            return true;
        }

        if (free.Value < StorageGuard.RefuseBytes)
        {
            var message = $"磁盘空间不足（剩余 {StorageGuard.Format(free.Value)}，低于 1 GB），无法开始录制。";
            StatusText.Text = message;
            CaptureLog.Write("disk guard refused start: " + message);
            NotifyUser("无法开始录制", message);
            return false;
        }

        if (free.Value < StorageGuard.WarnBytes)
        {
            StatusText.Text = $"磁盘空间偏低：剩余 {StorageGuard.Format(free.Value)}（低于 2 GB）";
            NotifyUser("磁盘空间偏低", $"剩余 {StorageGuard.Format(free.Value)}，建议先清理磁盘。");
        }

        return true;
    }

    /// <summary>T7：录制中低于 1 GB 自动停止并保存已录内容。</summary>
    private void CheckDiskDuringRecording()
    {
        if (!_recording)
        {
            return;
        }

        var free = StorageGuard.GetFreeBytes(_settings.OutputDirectory);
        if (free is null || free.Value >= StorageGuard.RefuseBytes)
        {
            return;
        }

        CaptureLog.Write("disk guard auto stop, free=" + free.Value);
        StatusText.Text = $"磁盘空间不足（剩余 {StorageGuard.Format(free.Value)}），正在自动停止并保存…";
        NotifyUser("磁盘空间不足", "录像已自动停止并保存，请清理磁盘。");
        StopRecording();
    }

    private void OnHotkeyStart()
    {
        Capture.CaptureLog.Write("hotkey F9 received");
        if (_recording || _startingRecord || _recordFinishing || _recordingPending || _countdownActive)
        {
            return;
        }

        _ = StartRecordingWithCountdownAsync();
    }

    private void OnHotkeyStop()
    {
        if (_recording || _startingRecord)
        {
            StopRecording();
        }
    }

    private void StartRecording()
    {
        _ = StartRecordingWithCountdownAsync();
    }

    /// <summary>从托盘菜单开始录制（同样走倒计时）。</summary>
    public void StartRecordingFromTray() => _ = StartRecordingWithCountdownAsync();

    // 自检/诊断用只读快照（--uitest）。
    public int WindowCount => WindowCombo.Items.Count;

    public int ScreenCount => ScreenCombo.Items.Count;

    /// <summary>测试用：切换到整屏模式（等同于勾选“录全屏”）。</summary>
    public void UseScreenModeForTest(bool enabled) => ScreenCheck.IsChecked = enabled;

    public string ScreenCheckForegroundForTest =>
        (ScreenCheck.Foreground as System.Windows.Media.SolidColorBrush)?.Color.ToString()
        ?? ScreenCheck.Foreground?.ToString()
        ?? "null";

    public bool RecordingActive => _recording;

    public string HotkeyStateForTest =>
        _hotkeys is null
            ? "none"
            : $"{_hotkeys.StartError ?? "ok"}|{_hotkeys.StopError ?? "ok"}";

    public string? SelectedTitle => SelectedWindow?.Title;

    public string StatusSnapshot => StatusText.Text;

    /// <summary>录制生命周期是否仍在中途（含停止后的 remux 收尾）。</summary>
    public bool IsBusy => _recording || _startingRecord || _recordFinishing || _recordingPending;

    private async Task StartRecordingWithCountdownAsync()
    {
        if (_recording || _startingRecord || _recordFinishing || _recordingPending || _countdownActive)
        {
            return;
        }

        var target = CurrentTarget();
        if (target is null)
        {
            StatusText.Text = ScreenMode ? "未找到可用显示器" : "请先选择目标窗口";
            return;
        }

        try
        {
            Directory.CreateDirectory(_settings.OutputDirectory);
        }
        catch (Exception ex)
        {
            StatusText.Text = "输出目录不可写：" + ex.Message;
            return;
        }

        // T7：<1 GB 拒绝开始，<2 GB 警告。
        if (!CheckDiskBeforeStart())
        {
            return;
        }

        var seconds = _settings.CountdownSeconds;
        if (seconds > 0)
        {
            _countdownActive = true;
            RecordBtn.IsEnabled = false;
            StatusText.Text = $"{seconds} 秒后开始录制…";
            try
            {
                await CountdownWindow.ShowAsync(this, seconds);
            }
            catch (Exception ex)
            {
                CaptureLog.Write("countdown failed: " + ex);
            }
            finally
            {
                _countdownActive = false;
                RecordBtn.IsEnabled = true;
            }

            if (_recording || _startingRecord || _recordingPending)
            {
                return;
            }

            // 倒计时期间用户可能切换过窗口或改了整屏选项，重新取一次。
            target = CurrentTarget();
            if (target is null)
            {
                StatusText.Text = ScreenMode ? "未找到可用显示器" : "请先选择目标窗口";
                return;
            }
        }

        StartRecordingCore(target);
    }

    private void StartRecordingCore(RecordTarget target)
    {
        if (_recording || _startingRecord || _recordFinishing || _recordingPending)
        {
            return;
        }

        if (_capture is null)
        {
            StartPreview();
            if (_capture is null)
            {
                return;
            }
        }

        _recordTarget = target;
        _recordingPending = true;
        StatusText.Text = "正在准备录制，等待首帧…";
        RecordBtn.IsEnabled = false;
        StopRecordBtn.IsEnabled = true;
    }

    private void RefreshWindows()
    {
        var windows = WindowEnumerator.List();
        WindowCombo.ItemsSource = windows;
        WindowCombo.DisplayMemberPath = nameof(WindowInfo.Display);

        var selectedIndex = windows
            .Select((w, i) => (w, i))
            .Where(p => p.w.Title == _settings.LastWindowTitle)
            .Select(p => p.i)
            .DefaultIfEmpty(-1)
            .First();

        if (selectedIndex >= 0)
        {
            WindowCombo.SelectedIndex = selectedIndex;
        }
        else if (windows.Count > 0)
        {
            WindowCombo.SelectedIndex = 0;
        }
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => RefreshWindows();

    private void OnWindowSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (ScreenMode)
        {
            return;
        }

        if (WindowCombo.SelectedItem is WindowInfo info && !string.IsNullOrWhiteSpace(info.Title))
        {
            _settings.LastWindowTitle = info.Title;
            SettingsStore.Save(_settings);
        }
    }

    private WindowInfo? SelectedWindow => WindowCombo.SelectedItem as WindowInfo;

    private ScreenInfo? SelectedScreen => ScreenCombo.SelectedItem as ScreenInfo;

    private bool ScreenMode => ScreenCheck.IsChecked == true;

    private void RefreshScreens()
    {
        var screens = ScreenSource.List();
        ScreenCombo.ItemsSource = screens;
        ScreenCombo.DisplayMemberPath = nameof(ScreenInfo.Display);
        if (screens.Count == 0)
        {
            return;
        }

        ScreenCombo.SelectedIndex = screens
            .Select((s, i) => (s, i))
            .Where(p => p.s.IsPrimary)
            .Select(p => p.i)
            .DefaultIfEmpty(0)
            .First();
    }

    private void OnScreenSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        // 切换显示器时若正在预览，重开预览让帧源跟着切换。
        if (_capture is not null && !_recording && !_startingRecord)
        {
            StopPreview();
            StartPreview();
        }
    }

    private void OnScreenModeChanged(object sender, RoutedEventArgs e)
    {
        if (ScreenCombo is null || WindowCombo is null)
        {
            return;
        }

        var screen = ScreenMode;
        // 窗口/屏幕下拉共用左上角同一位置，仅切换标签与下拉内容；“刷新”只对窗口列表有意义。
        WindowLabel.Visibility = screen ? Visibility.Collapsed : Visibility.Visible;
        ScreenLabel.Visibility = screen ? Visibility.Visible : Visibility.Collapsed;
        WindowCombo.Visibility = screen ? Visibility.Collapsed : Visibility.Visible;
        ScreenCombo.Visibility = screen ? Visibility.Visible : Visibility.Collapsed;
        RefreshBtn.Visibility = screen ? Visibility.Collapsed : Visibility.Visible;
        WindowCombo.IsEnabled = !screen;
        RefreshBtn.IsEnabled = !screen;
        StatusText.Text = screen
            ? "已切换到整屏模式：开始预览 / 录制整个显示器"
            : "已切换回窗口模式";
        if (_capture is not null)
        {
            StopPreview();
        }
    }

    private RecordTarget? CurrentTarget()
    {
        if (ScreenMode)
        {
            var screen = SelectedScreen ?? ScreenSource.Primary();
            return screen is null ? null : RecordTarget.FromScreen(screen);
        }

        var window = SelectedWindow;
        return window is null ? null : RecordTarget.FromWindow(window);
    }

    private void OnPreviewClick(object sender, RoutedEventArgs e) => TogglePreview();

    private void OnRecordClick(object sender, RoutedEventArgs e) => StartRecording();

    private void OnStopRecordClick(object sender, RoutedEventArgs e) => StopRecording();

    /// <summary>UI「停止录制」入口：后台完成 ffmpeg 收尾与 MP4 remux，不阻塞界面。</summary>
    public void StopRecording()
    {
        _ = StopRecordingAsync();
    }

    private async Task StopRecordingAsync()
    {
        if (_recordFinishing)
        {
            return;
        }

        if (_startingRecord)
        {
            _stopAfterStart = true;
            StatusText.Text = "录制正在启动，随后立即停止…";
            return;
        }

        var recorder = _recorder;
        if (recorder is null)
        {
            ResetRecordUi();
            return;
        }

        _recordFinishing = true;
        _recordingPending = false;
        _recording = false;
        _recorder = null;
        _recordTimer.Stop();
        StopRecordBtn.IsEnabled = false;
        StatusText.Text = "正在停止录制并封装 MP4…";
        RecordText.Text = "正在保存…";
        _indicator?.HideIndicator();
        RecordingStateChanged?.Invoke(false);

        try
        {
            var stopTask = Task.Run(recorder.Stop);
            _stopTask = stopTask;
            var result = await stopTask;
            ApplyRecordResult(result);
        }
        catch (Exception ex)
        {
            StatusText.Text = "停止录制失败：" + ex.Message;
            CaptureLog.Write("recorder stop exception: " + ex);
        }
        finally
        {
            _recordFinishing = false;
            _stopTask = null;
            ResetRecordUi();
        }
    }

    private void ApplyRecordResult(RecorderResult result)
    {
        if (result.Ok)
        {
            var sizeMb = result.SizeBytes / (1024.0 * 1024.0);
            StatusText.Text = $"已保存 {result.DurationSeconds:F1}s / {sizeMb:F1} MB：{result.Mp4Path}";
            RecordText.Text = result.AudioEnabled
                ? $"已保存 · 含系统声音"
                : $"已保存 · 无音频（{result.AudioError ?? "未启用"}）";
            RecordText.ToolTip = string.IsNullOrEmpty(result.Sha256)
                ? null
                : "SHA-256: " + result.Sha256;
            if (_recordTarget is { IsScreen: false } recorded)
            {
                _settings.LastWindowTitle = recorded.Title;
                SettingsStore.Save(_settings);
            }

            NotifyUser("录制已保存", $"{result.DurationSeconds:F0}s / {sizeMb:F1} MB");
        }
        else
        {
            StatusText.Text = "录制失败：" + (result.Error ?? "未知原因");
            RecordText.Text = "录制失败";
            NotifyUser("录制失败", result.Error ?? "未知原因");
        }
    }

    private void ResetRecordUi()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(ResetRecordUi));
            return;
        }

        _recordingPending = false;
        _startingRecord = false;
        RecordBtn.IsEnabled = true;
        StopRecordBtn.IsEnabled = false;
        WindowCombo.IsEnabled = !ScreenMode;
        RefreshBtn.IsEnabled = !ScreenMode;
        ScreenCheck.IsEnabled = true;
        ScreenCombo.IsEnabled = true;
        if (!_recording)
        {
            _recordTimer.Stop();
        }
    }

    private async Task BeginRecordingAsync(RecordTarget target, CaptureFrame firstFrame)
    {
        var mode = _capture?.Mode ?? "gdi";
        // GDI 兜底是 33ms 定时采样，按 30fps 写，避免 ffmpeg 时间基与真实帧率不符。
        var fps = mode == "wgc" ? Math.Clamp(_settings.Fps, 10, 120) : 30;
        var ffmpeg = Recorder.FindFfmpeg(null);
        if (ffmpeg is null)
        {
            StatusText.Text = "未找到 ffmpeg，无法录制";
            ResetRecordUi();
            return;
        }

        var width = firstFrame.Width;
        var height = firstFrame.Height;
        var recorder = new Recorder();
        _recorder = recorder;
        _startingRecord = true;
        _stopAfterStart = false;

        // 触发开始录制的这一帧必须交给 recorder：若目标窗口静止，WGC 之后不再出帧，
        // 写线程会一直等不到首帧而超时。先预置，Start 里的写线程立刻就能落盘。
        recorder.WriteFrame(firstFrame);

        var settings = _settings;
        var pid = 0;
        if (!target.IsScreen)
        {
            Interop.NativeMethods.GetWindowThreadProcessId(target.Handle, out var pidValue);
            pid = (int)pidValue;
        }

        try
        {
            _recordStartTask = Task.Run(() => recorder.Start(
                settings.OutputDirectory,
                width,
                height,
                fps,
                ffmpeg,
                target.Title,
                target.ProcessName,
                pid,
                settings.CaptureAudio,
                Naming.Sanitize(target.ProcessName),
                settings.ConvertToMp4,
                settings.VideoBitrateKbps,
                settings.RecordHeight));
            await _recordStartTask;
        }
        catch (Exception ex)
        {
            _startingRecord = false;
            _recorder = null;
            _recordStartTask = null;
            try { recorder.Dispose(); } catch { /* ignored */ }
            StatusText.Text = "启动录制失败：" + ex.Message;
            CaptureLog.Write("recorder start exception: " + ex);
            ResetRecordUi();
            return;
        }

        _startingRecord = false;
        _recordStartTask = null;

        if (_stopAfterStart)
        {
            _stopAfterStart = false;
            await StopRecordingAsync();
            return;
        }

        _recording = true;
        _recordStartedAt = DateTime.Now;
        _recordAudioLabel = recorder.AudioEnabled ? "音频 ✓" : "音频 ×";
        StatusText.Text = $"● 录制中（{mode.ToUpperInvariant()} {fps}fps / {recorder.AudioDescription}）：{target.Title}";
        RecordText.Text = $"● REC 00:00 · {_recordAudioLabel}";
        RecordBtn.IsEnabled = false;
        StopRecordBtn.IsEnabled = true;
        WindowCombo.IsEnabled = false;
        RefreshBtn.IsEnabled = false;
        ScreenCheck.IsEnabled = false;
        ScreenCombo.IsEnabled = false;
        _recordTimer.Start();
        _diskTicks = 0;
        if (_settings.ShowIndicator)
        {
            _indicator ??= new RecordingIndicator();
            _indicator.ShowFor(_recordStartedAt, recorder.AudioEnabled, _settings.IndicatorCorner);
        }

        RecordingStateChanged?.Invoke(true);
        NotifyUser("开始录制", $"{target.Title} · {fps}fps{(recorder.AudioEnabled ? " · 含系统声音" : string.Empty)}");
    }

    public void TogglePreview()
    {
        if (_capture is null)
        {
            StartPreview();
        }
        else
        {
            StopPreview();
        }
    }

    private void StartPreview()
    {
        var screen = ScreenMode ? (SelectedScreen ?? ScreenSource.Primary()) : null;
        var window = ScreenMode ? null : SelectedWindow;
        if (ScreenMode && screen is null)
        {
            StatusText.Text = "未找到可用显示器";
            return;
        }

        if (!ScreenMode && window is null)
        {
            StatusText.Text = "请先选择目标窗口";
            return;
        }

        if (!WgcCapture.IsSupported)
        {
            // 系统不支持 WGC 时仍可用 GDI 兜底捕获，仅提示一次。
            StatusText.Text = "该系统不支持 WGC，将使用 GDI 兼容模式";
        }

        var title = ScreenMode ? screen!.Display : window!.Title;

        try
        {
            _closeRequested = false;
            _capture = new WgcCapture();
            _capture.FrameArrived += OnFrame;
            _capture.Stopped += OnCaptureStopped;
            if (ScreenMode)
            {
                _capture.StartMonitor(screen!.Handle, screen.Bounds);
            }
            else
            {
                _capture.Start(window!.Handle);
            }

            var integrity = Interop.NativeMethods.GetIntegrityLevel();
            var targetDesc = ScreenMode
                ? $"monitor={screen!.DeviceName} bounds={screen.Bounds.Width}x{screen.Bounds.Height}"
                : $"hwnd=0x{window!.Handle.ToInt64():X}";
            CaptureLog.Write($"Preview {(ScreenMode ? "screen" : "window")} '{title}' {targetDesc} " +
                             $"mode={_capture.Mode} fallback={_capture.FallbackReason} integrity={integrity}");

            if (_capture.Mode == "wgc")
            {
                StatusText.Text = $"预览中（WGC）：{title}";
                HintText.Visibility = Visibility.Collapsed;
            }
            else
            {
                StatusText.Text = $"预览中（GDI 兼容模式｜进程完整性 {integrity}）：{title}";
                HintText.Text = ScreenMode
                    ? "整屏捕获走 GDI BitBlt（WGC 被拒绝时的兜底），通常可用；" +
                      "全屏独占的 Direct3D 游戏仍可能黑屏。\n" +
                      $"原因：本程序以 {integrity} 完整性运行。\n" +
                      "处理：关闭本程序后，从桌面/开始菜单正常双击启动。"
                    : "WGC 被拒绝，已切换 GDI 兼容模式。GDI 对 Direct3D 游戏窗口通常只能得到黑屏。\n" +
                      $"原因：本程序以 {integrity} 完整性运行，或目标游戏以管理员权限运行。\n" +
                      "处理：关闭本程序后，从桌面/开始菜单正常双击启动；若游戏以管理员运行，请右键本程序“以管理员身份运行”。";
                HintText.Visibility = Visibility.Visible;
            }

            PreviewBtn.Content = "停止预览";
            ApplyCapturePrivacy(ScreenMode ? screen!.Handle : window!.Handle);
            PreviewStateChanged?.Invoke(true);
        }
        catch (Exception ex)
        {
            StatusText.Text = "启动失败：" + ex.Message;
            _capture?.Dispose();
            _capture = null;
        }
    }

    private void ApplyCapturePrivacy(IntPtr targetHwnd)
    {
        _ = targetHwnd;
        // 把主窗口自身从捕获中排除：整屏录制/预览时避免“窗口套窗口”的递归预览，
        // 也保证本程序界面不会出现在最终录像里。
        var self = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (self == IntPtr.Zero)
        {
            return;
        }

        var ok = Interop.NativeMethods.SetWindowDisplayAffinity(self, Interop.NativeMethods.WDA_EXCLUDEFROMCAPTURE);
        if (!ok)
        {
            // 旧系统不支持 EXCLUDEFROMCAPTURE 时退回 WDA_MONITOR。
            ok = Interop.NativeMethods.SetWindowDisplayAffinity(self, 0x00000001);
        }

        CaptureLog.Write($"display affinity self=0x{self.ToInt64():X} exclude={ok}");
    }

    private void ClearCapturePrivacy()
    {
        var self = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (self != IntPtr.Zero)
        {
            Interop.NativeMethods.SetWindowDisplayAffinity(self, 0);
        }
    }

    private void OnCaptureStopped(string reason)
    {
        // 捕获线程回调：关闭流程中或窗口已关时直接忽略，避免向已停用的 Dispatcher 投递。
        if (_closeRequested)
        {
            return;
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_closeRequested)
            {
                return;
            }

            StatusText.Text = "预览已停止：" + reason;
            if (reason.Contains("GDI", StringComparison.Ordinal))
            {
                HintText.Text = "GDI 对 Direct3D 游戏窗口无法取帧（常见为黑屏）。请关闭本程序后，从桌面/开始菜单正常双击启动（普通用户会话，WGC 才可用）；若游戏以管理员运行，本程序也需管理员权限。";
                HintText.Visibility = Visibility.Visible;
            }
            StopPreview();
        }));
    }

    private void OnFrame(CaptureFrame frame)
    {
        if (_closeRequested)
        {
            return;
        }

        // 直接在捕获线程入队，避免 UI 线程忙时把 60fps 帧堵在 Dispatcher 里导致大量丢帧。
        _recorder?.WriteFrame(frame);

        Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(() =>
        {
            if (_closeRequested)
            {
                return;
            }

            if (_bitmap is null || _bitmap.PixelWidth != frame.Width || _bitmap.PixelHeight != frame.Height)
            {
                _bitmap = new WriteableBitmap(frame.Width, frame.Height, 96, 96, PixelFormats.Bgra32, null);
                PreviewImage.Source = _bitmap;
            }

            _bitmap.WritePixels(new Int32Rect(0, 0, frame.Width, frame.Height), frame.Pixels, frame.Width * 4, 0);
            _framesThisSecond++;
            SizeText.Text = $"{frame.Width}×{frame.Height}";

            if (_recordingPending && !_startingRecord && !_recordFinishing &&
                frame.Width > 0 && frame.Height > 0)
            {
                _recordingPending = false;
                var target = _recordTarget;
                if (target is not null)
                {
                    _ = BeginRecordingAsync(target, frame);
                }
            }
        }));
    }

    public void StopPreview()
    {
        // 停止预览会断掉帧源；若仍在录制，先收尾，避免 MKV 里出现长静帧。
        if (_recording || _startingRecord)
        {
            StopRecording();
        }

        _recordingPending = false;

        var capture = _capture;
        _capture = null;
        if (capture is not null)
        {
            capture.FrameArrived -= OnFrame;
            capture.Stopped -= OnCaptureStopped;
            try { capture.Dispose(); } catch { /* ignored */ }
        }

        _bitmap = null;
        PreviewImage.Source = null;
        PreviewBtn.Content = "开始预览";
        HintText.Visibility = Visibility.Visible;
        FpsText.Text = "FPS —";
        SizeText.Text = "—";
        ClearCapturePrivacy();
        PreviewStateChanged?.Invoke(false);
    }

    private bool _closeRequested;

    public void OpenOutputDirectory()
    {
        try
        {
            Directory.CreateDirectory(_settings.OutputDirectory);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_settings.OutputDirectory}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "无法打开目录：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e) => OpenSettings();

    /// <summary>切换录像保存目录（设置页与测试共用；录制中禁止）。</summary>
    public bool SetOutputDirectory(string directory)
    {
        if (_recording || _startingRecord)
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
            MessageBox.Show(this, "无法使用该目录：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        _settings.OutputDirectory = directory;
        SettingsStore.Save(_settings);
        StatusText.Text = "录像保存位置已改为：" + _settings.OutputDirectory;
        CaptureLog.Write("output directory changed: " + _settings.OutputDirectory);
        return true;
    }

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
        _closeRequested = true;
        DisposeCapture();

        if (!_allowClose && Application.Current is App app && app.MainWindowInstance is not null && _settings.CloseToTray)
        {
            // 仅当用户显式开启“关闭到托盘”时才隐藏；默认关闭窗口即退出进程。
            e.Cancel = true;
            Hide();
            _closing = false;
            return;
        }
    }

    public void DisposeCapture()
    {
        // 退出前同步等待录制收尾（remux 可能要几秒），避免进程退出杀掉 ffmpeg 留下半截 MP4。
        _recordingPending = false;
        try
        {
            _hotkeys?.Dispose();
        }
        catch
        {
            // ignored
        }

        _hotkeys = null;

        try
        {
            _indicator?.HideIndicator();
            _indicator?.Close();
        }
        catch
        {
            // ignored
        }

        _indicator = null;
        try
        {
            _recordStartTask?.Wait(TimeSpan.FromSeconds(20));
        }
        catch
        {
            // ignored
        }

        var recorder = _recorder;
        if (recorder is not null)
        {
            _recordFinishing = true;
            _recording = false;
            _recorder = null;
            _recordTimer.Stop();
            try
            {
                Task.Run(recorder.Stop).Wait(TimeSpan.FromMinutes(2));
            }
            catch
            {
                // ignored
            }
        }
        else if (_stopTask is not null)
        {
            try { _stopTask.Wait(TimeSpan.FromMinutes(2)); } catch { /* ignored */ }
        }

        StopPreview();
    }
}

/// <summary>录制目标：一个窗口，或一整块显示器。</summary>
public sealed record RecordTarget(
    IntPtr Handle,
    string Title,
    string ProcessName,
    bool IsScreen,
    Interop.NativeMethods.Rect Bounds)
{
    public static RecordTarget FromWindow(WindowInfo window) =>
        new(window.Handle, window.Title, window.ProcessName, false, default);

    public static RecordTarget FromScreen(ScreenInfo screen) =>
        new(screen.Handle, $"全屏 {screen.Index}", "全屏" + screen.Index, true, screen.Bounds);
}
