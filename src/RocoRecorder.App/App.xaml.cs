using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RocoRecorder.Capture;
using RocoRecorder.Compendium;
using RocoRecorder.Interop;
using RocoRecorder.Settings;
using RocoRecorder.Shell;
using RocoRecorder.Tray;
using RocoRecorder.UI;

namespace RocoRecorder;

public partial class App : Application
{
    private Mutex? _mutex;
    private bool _ownsMutex;
    private TrayIcon? _tray;
    private EventWaitHandle? _activateEvent;
    private readonly CancellationTokenSource _exitCts = new();
    private Thread? _activateThread;

    private const string MutexName = @"Local\RocoRecorder.SingleInstance";
    private const string ActivateEventName = @"Local\RocoRecorder.Activate";

    public AppSettings Settings { get; private set; } = new();
    public ShellWindow? MainWindowInstance { get; private set; }

    public App()
    {
        Log("App ctor enter");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            WriteCrash(e.ExceptionObject as Exception, "AppDomain");
        DispatcherUnhandledException += (_, e) =>
        {
            WriteCrash(e.Exception, "Dispatcher");
            e.Handled = true;
            Shutdown(1);
        };
    }

    private static string CrashLogPath
    {
        get
        {
            var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RocoRecorder", "crash.log");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(local)!);
                using (File.Open(local, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { }
                return local;
            }
            catch
            {
                return Path.Combine(AppContext.BaseDirectory, "crash.log");
            }
        }
    }

    private static void WriteCrash(Exception? ex, string stage)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CrashLogPath)!);
            File.AppendAllText(CrashLogPath,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] stage={stage} pid={Environment.ProcessId}\n{ex}\n\n");
        }
        catch
        {
            // 日志目录不可写时放弃记录，避免在崩溃处理中再次抛出
        }
    }

    private static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CrashLogPath)!);
            File.AppendAllText(CrashLogPath,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] pid={Environment.ProcessId} {message}\n");
        }
        catch
        {
            // ignored
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        Log("OnStartup enter, args=" + string.Join("|", e.Args));
        base.OnStartup(e);

        if (e.Args.Contains("--selftest"))
        {
            RunSelfTest(e.Args);
            return;
        }

        if (e.Args.Contains("--autorecordtest"))
        {
            RunAutoRecordTest(e.Args);
            return;
        }

        if (e.Args.Contains("--autorecordlive"))
        {
            RunAutoRecordLiveTest(e.Args);
            return;
        }

        if (e.Args.Contains("--rectest"))
        {
            RunRecordingSelfTest(e.Args);
            return;
        }

        if (e.Args.Contains("--hotkeyprobe"))
        {
            RunHotkeyProbe(e.Args);
            return;
        }

        if (e.Args.Contains("--uitest"))
        {
            RunUiTest(e.Args);
            return;
        }

        if (e.Args.Contains("--winshow"))
        {
            RunWindowShow(e.Args);
            return;
        }

        if (e.Args.Contains("--recovertest"))
        {
            RunRecoveryTest(e.Args);
            return;
        }

        if (e.Args.Contains("--settingstest"))
        {
            RunSettingsTest(e.Args);
            return;
        }

        if (e.Args.Contains("--settingsshot"))
        {
            RunSettingsShot(e.Args);
            return;
        }

        if (e.Args.Contains("--uinshot"))
        {
            RunUiShot(e.Args);
            return;
        }

        if (e.Args.Contains("--navtest"))
        {
            RunNavTest(e.Args);
            return;
        }

        if (e.Args.Contains("--compendiumtest"))
        {
            RunCompendiumTest(e.Args);
            return;
        }

        if (e.Args.Contains("--themetest") || e.Args.Contains("--layouttest"))
        {
            RunThemeLayoutTest(e.Args);
            return;
        }

        if (e.Args.Contains("--hotkeytest"))
        {
            RunHotkeyTest(e.Args);
            return;
        }

        try
        {
            StartNormal();
        }
        catch (Exception ex)
        {
            WriteCrash(ex, "startup");
            try
            {
                MessageBox.Show(
                    "RocoRecorder 启动失败：" + ex.Message +
                    "\n\n详情见日志：" + CrashLogPath,
                    "RocoRecorder", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch
            {
                // MessageBox 在受限会话里也可能不可用
            }

            Shutdown(1);
        }
    }

    private void StartNormal()
    {
        // 1) 已有实例：先唤醒，避免重复提权产生多余的 UAC 提示。
        var existing = TrySignalExistingInstance();
        if (existing != ExistingInstance.None)
        {
            if (existing == ExistingInstance.Unreachable)
            {
                MessageBox.Show("RocoRecorder 已在运行（管理员权限实例），但当前进程无权唤起它。\n" +
                                "请从任务栏托盘图标打开已有窗口。",
                    "RocoRecorder", MessageBoxButton.OK, MessageBoxImage.Information);
            }

            Shutdown();
            return;
        }

        // 2) 未提权：自动以管理员身份重启。游戏客户端通常以管理员运行，
        //    同级完整性才能让 WGC 捕获它的窗口。
        if (!NativeMethods.IsProcessElevated())
        {
            Log("not elevated, requesting elevation");
            if (TryRelaunchElevated())
            {
                Shutdown();
                return;
            }

            MessageBox.Show("RocoRecorder 需要管理员权限才能捕获游戏窗口。\n" +
                            "你取消了授权，程序将退出；请重新打开，并在用户账户控制提示中选择“是”。",
                "RocoRecorder", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown();
            return;
        }

        Log($"elevated, integrity={Interop.NativeMethods.GetIntegrityLevel()}");
        try
        {
            _mutex = new Mutex(true, MutexName, out var createdNew);
            _ownsMutex = createdNew;
            Log($"mutex createdNew={createdNew}");
            if (!createdNew)
            {
                // 已有实例在运行：静默唤醒它的窗口，然后退出，避免弹“已在运行”的提示。
                var signaled = false;
                try
                {
                    if (EventWaitHandle.TryOpenExisting(ActivateEventName, out var existingEvent))
                    {
                        existingEvent.Set();
                        existingEvent.Dispose();
                        signaled = true;
                    }
                }
                catch (Exception activateEx)
                {
                    Log("activate signal failed: " + activateEx.Message);
                }

                if (!signaled)
                {
                    // 典型场景：已有实例以管理员权限运行，本进程无法向其发送信号。
                    MessageBox.Show("RocoRecorder 已在运行（可能是以管理员身份启动的实例）。\n" +
                                    "请从任务栏托盘图标打开它，或用管理员权限重新启动。",
                        "RocoRecorder", MessageBoxButton.OK, MessageBoxImage.Information);
                }

                Shutdown();
                return;
            }
        }
        catch (Exception ex)
        {
            // 受限会话可能不允许创建内核对象；此时放弃单实例保护，继续启动
            WriteCrash(ex, "mutex");
            _mutex = null;
            _ownsMutex = false;
        }

        try
        {
            _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
            _activateThread = new Thread(ActivateLoop)
            {
                IsBackground = true,
                Name = "RocoRecorder.Activate"
            };
            _activateThread.Start();
        }
        catch (Exception ex)
        {
            WriteCrash(ex, "activate-event");
        }

        Settings = SettingsStore.Load();
        Log($"settings loaded, outputDir={Settings.OutputDirectory}");
        try
        {
            Directory.CreateDirectory(Settings.OutputDirectory);
        }
        catch (Exception ex)
        {
            WriteCrash(ex, "output-dir");
        }

        MainWindowInstance = new ShellWindow();
        Log("main window constructed");
        MainWindowInstance.Initialize(Settings);
        try
        {
            _tray = new TrayIcon(MainWindowInstance);
        }
        catch (Exception ex)
        {
            WriteCrash(ex, "tray");
        }

        MainWindowInstance.Show();
        Log($"main window shown, hwnd=0x{new System.Windows.Interop.WindowInteropHelper(MainWindowInstance).Handle.ToInt64():X}, visible={MainWindowInstance.IsVisible}");

        RunStartupRecovery();
    }

    /// <summary>T8：启动时扫描未完成录像（强杀/断电遗留的 MKV），用户确认后修复导出为 MP4。</summary>
    private void RunStartupRecovery()
    {
        List<string> orphans;
        try
        {
            orphans = RecoveryService.FindOrphans(Settings.OutputDirectory);
        }
        catch
        {
            return;
        }

        if (orphans.Count == 0)
        {
            return;
        }

        Log($"startup recovery: found {orphans.Count} orphan mkv");
        var preview = string.Join("\n", orphans.Take(5).Select(Path.GetFileName));
        var answer = MessageBox.Show(
            $"检测到 {orphans.Count} 个未完成的录像（上次可能异常退出）。\n\n" +
            $"是否立即修复并导出为 MP4？\n\n{preview}",
            "RocoRecorder 崩溃恢复", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        Task.Run(() =>
        {
            var succeeded = 0;
            var failed = 0;
            foreach (var mkv in orphans)
            {
                var (ok, _, _, _) = RecoveryService.Recover(mkv, Settings.OutputDirectory);
                if (ok)
                {
                    succeeded++;
                }
                else
                {
                    failed++;
                }
            }

            Dispatcher.InvokeAsync(() => MessageBox.Show(
                $"恢复完成：成功 {succeeded} 个，失败 {failed} 个。\n失败文件已移到 recover/ 子目录，可在那里手动处理。",
                "RocoRecorder 恢复", MessageBoxButton.OK, MessageBoxImage.Information));
        });
    }

    private enum ExistingInstance
    {
        None,
        Signaled,
        Unreachable,
    }

    private ExistingInstance TrySignalExistingInstance()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(ActivateEventName, out var existing))
            {
                existing.Set();
                existing.Dispose();
                Log("existing instance signaled");
                return ExistingInstance.Signaled;
            }
        }
        catch (Exception ex)
        {
            Log("open activate event failed: " + ex.Message);
        }

        try
        {
            if (Mutex.TryOpenExisting(MutexName, out var mutex))
            {
                mutex.Dispose();
                Log("existing mutex found but activate event not accessible");
                return ExistingInstance.Unreachable;
            }
        }
        catch (Exception ex)
        {
            Log("open mutex failed: " + ex.Message);
        }

        return ExistingInstance.None;
    }

    /// <summary>
    /// 以管理员身份重启自身（会触发一次 UAC 确认）；用户取消时返回 false。
    /// </summary>
    private bool TryRelaunchElevated()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe))
            {
                return false;
            }

            var psi = new ProcessStartInfo
            {
                FileName = exe,
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = AppContext.BaseDirectory,
            };
            foreach (var arg in Environment.GetCommandLineArgs().Skip(1))
            {
                psi.ArgumentList.Add(arg);
            }

            Process.Start(psi);
            Log("elevation requested: " + exe);
            return true;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            Log("elevation cancelled by user");
            return false;
        }
        catch (Exception ex)
        {
            WriteCrash(ex, "elevate");
            return false;
        }
    }

    private void RunSelfTest(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--selftest");
        var outputPath = index >= 0 && index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("selftest-result.json");
        var targetHwnd = index >= 0 && index + 2 < args.Length ? args[index + 2] : null;

        Dispatcher.InvokeAsync(async () =>
        {
            var code = 1;
            try
            {
                code = await SelfTest.RunAsync(outputPath, targetHwnd);
            }
            catch (Exception ex)
            {
                WriteCrash(ex, "selftest");
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                    File.WriteAllText(outputPath, JsonSerializer.Serialize(new
                    {
                        ok = false,
                        error = ex.ToString()
                    }, new JsonSerializerOptions { WriteIndented = true }));
                }
                catch
                {
                    // ignored
                }
            }

            Shutdown(code);
        });
    }

    /// <summary>
    /// 自动录制离线自检：识别两张参考帧 + 验证开始/停止/保护期/冷却状态机。
    /// 用法：--autorecordtest result.json [confirm.png] [result.png]
    /// </summary>
    private void RunAutoRecordTest(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--autorecordtest");
        var outputPath = index >= 0 && index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("autorecordtest-result.json");
        var startPath = index + 2 < args.Length ? Path.GetFullPath(args[index + 2]) : null;
        var endPath = index + 3 < args.Length ? Path.GetFullPath(args[index + 3]) : null;

        Dispatcher.InvokeAsync(async () =>
        {
            var code = 1;
            try
            {
                var result = await Task.Run(() => RunAutoRecordChecks(startPath, endPath));
                Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                File.WriteAllText(outputPath, JsonSerializer.Serialize(
                    result,
                    new JsonSerializerOptions { WriteIndented = true }));
                code = result.Ok ? 0 : 1;
            }
            catch (Exception ex)
            {
                WriteCrash(ex, "autorecordtest");
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                    File.WriteAllText(outputPath, JsonSerializer.Serialize(new
                    {
                        ok = false,
                        error = ex.ToString()
                    }, new JsonSerializerOptions { WriteIndented = true }));
                }
                catch
                {
                    // ignored
                }
            }

            Shutdown(code);
        });
    }

    private static AutoRecordTestResult RunAutoRecordChecks(string? startPath, string? endPath)
    {
        var result = new AutoRecordTestResult();
        using var detector = new AutoRecordDetector();
        result.OcrAvailable = detector.IsAvailable;

        if (detector.IsAvailable && startPath is not null && endPath is not null &&
            File.Exists(startPath) && File.Exists(endPath))
        {
            var startBitmap = LoadBitmap(startPath);
            var endBitmap = LoadBitmap(endPath);

            var start = detector.Analyze(new CaptureFrame(
                startBitmap.Pixels, startBitmap.Width, startBitmap.Height, TimeSpan.Zero));
            var end = detector.Analyze(new CaptureFrame(
                endBitmap.Pixels, endBitmap.Width, endBitmap.Height, TimeSpan.Zero));

            result.StartDetected = start.ConfirmFirst;
            result.StartText = start.StartText;
            result.StartMs = start.ElapsedMs;
            result.EndDetected = end.BattleResult;
            result.EndText = end.ResultText;
            result.EndMs = end.ElapsedMs;
        }

        var now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Local);
        var machine = new AutoRecordStateMachine();
        result.FirstStart = machine.OnTrigger(AutoRecordTrigger.ConfirmFirst, false, false, now);
        result.SecondStart = machine.OnTrigger(AutoRecordTrigger.ConfirmFirst, false, false, now.AddSeconds(1));
        machine.OnRecordingStarted(now.AddSeconds(1));
        result.EarlyStop = machine.OnTrigger(AutoRecordTrigger.BattleResult, true, false, now.AddSeconds(2));
        result.NormalStop = machine.OnTrigger(AutoRecordTrigger.BattleResult, true, false, now.AddSeconds(7));
        result.DuplicateStop = machine.OnTrigger(AutoRecordTrigger.BattleResult, true, false, now.AddSeconds(8));
        machine.OnRecordingStopped(now.AddSeconds(8));
        result.CooldownStart = machine.OnTrigger(AutoRecordTrigger.ConfirmFirst, false, false, now.AddSeconds(9));
        result.Restart = machine.OnTrigger(AutoRecordTrigger.ConfirmFirst, false, false, now.AddSeconds(14));

        result.Ok = (!detector.IsAvailable ||
                     (startPath is null && endPath is null) ||
                     (result.StartDetected && result.EndDetected)) &&
                    result.FirstStart == AutoRecordAction.Start &&
                    result.SecondStart == AutoRecordAction.None &&
                    result.EarlyStop == AutoRecordAction.None &&
                    result.NormalStop == AutoRecordAction.Stop &&
                    result.DuplicateStop == AutoRecordAction.None &&
                    result.CooldownStart == AutoRecordAction.None &&
                    result.Restart == AutoRecordAction.Start;
        return result;
    }

    private static ImageSource LoadImageSource(string path)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri(path);
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static (byte[] Pixels, int Width, int Height) LoadBitmap(string path)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.UriSource = new Uri(path);
        image.EndInit();
        image.Freeze();

        var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        converted.Freeze();
        var width = converted.PixelWidth;
        var height = converted.PixelHeight;
        var stride = width * 4;
        var pixels = new byte[stride * height];
        converted.CopyPixels(pixels, stride, 0);
        return (pixels, width, height);
    }

    private sealed class AutoRecordTestResult
    {
        public bool Ok { get; set; }
        public bool OcrAvailable { get; set; }
        public bool StartDetected { get; set; }
        public string StartText { get; set; } = string.Empty;
        public long StartMs { get; set; }
        public bool EndDetected { get; set; }
        public string EndText { get; set; } = string.Empty;
        public long EndMs { get; set; }
        public AutoRecordAction FirstStart { get; set; }
        public AutoRecordAction SecondStart { get; set; }
        public AutoRecordAction EarlyStop { get; set; }
        public AutoRecordAction NormalStop { get; set; }
        public AutoRecordAction DuplicateStop { get; set; }
        public AutoRecordAction CooldownStart { get; set; }
        public AutoRecordAction Restart { get; set; }
    }

    /// <summary>
    /// 端到端自动录制自检：目标窗口先显示“确认首发”，随后切换成“我方战况”，
    /// 验证预览→自动开录→3 秒延迟→自动停止→MP4 落盘。
    /// 用法：--autorecordlive result.json "窗口标题"
    /// </summary>
    private void RunAutoRecordLiveTest(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--autorecordlive");
        var outputPath = index >= 0 && index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("autorecordlive-result.json");
        var title = index + 2 < args.Length ? args[index + 2] : "RocoRecorder AutoRecord Demo";

        Dispatcher.InvokeAsync(async () =>
        {
            var code = 1;
            var original = SettingsStore.Load();
            try
            {
                var root = Path.Combine(Path.GetDirectoryName(outputPath)!, "autorecord-live");
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }

                Directory.CreateDirectory(root);
                var settings = new AppSettings
                {
                    OutputDirectory = root,
                    Fps = 30,
                    CountdownSeconds = 0,
                    CaptureAudio = false,
                    ConvertToMp4 = true,
                    ShowIndicator = false,
                    BeepEnabled = false,
                    NotifyEnabled = false,
                };

                var window = new ShellWindow
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -4000,
                    Top = -4000,
                    ShowInTaskbar = false,
                };
                window.Initialize(settings);
                window.Show();
                await Task.Delay(600);

                var result = new AutoRecordLiveResult();
                result.Selected = window.SelectRecorderWindowForTest(title);
                if (!result.Selected)
                {
                    result.Status = "未找到测试窗口：" + title;
                }
                else
                {
                    window.StartRecorderPreviewForTest();
                    var watch = Stopwatch.StartNew();
                    while (!window.RecordingActive && watch.Elapsed < TimeSpan.FromSeconds(20))
                    {
                        await Task.Delay(200);
                    }

                    result.Started = window.RecordingActive;
                    result.StartMs = watch.ElapsedMilliseconds;

                    if (result.Started)
                    {
                        var stopWatch = Stopwatch.StartNew();
                        while (window.IsBusy && stopWatch.Elapsed < TimeSpan.FromSeconds(45))
                        {
                            await Task.Delay(200);
                        }

                        result.Stopped = !window.IsBusy;
                        result.AutoStopped = window.RecorderAutoStopTriggeredForTest;
                        result.StopMs = stopWatch.ElapsedMilliseconds;
                    }

                    result.Status = window.StatusSnapshot;
                    window.StopRecorderPreviewForTest();
                    await Task.Delay(800);

                    var files = Directory.Exists(root)
                        ? Directory.GetFiles(root, "*.*", SearchOption.AllDirectories)
                            .Where(f => f.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) ||
                                        f.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase))
                            .Select(f => new FileInfo(f))
                            .OrderByDescending(f => f.LastWriteTime)
                            .ToList()
                        : [];
                    var latest = files.FirstOrDefault();
                    if (latest is not null)
                    {
                        result.File = latest.FullName;
                        result.FileBytes = latest.Length;
                    }
                }

                result.Ok = result.Selected && result.Started && result.Stopped && result.AutoStopped &&
                            result.FileBytes > 10_000;
                File.WriteAllText(outputPath, JsonSerializer.Serialize(result,
                    new JsonSerializerOptions { WriteIndented = true }));

                code = result.Ok ? 0 : 1;
            }
            catch (Exception ex)
            {
                WriteCrash(ex, "autorecordlive");
                try
                {
                    File.WriteAllText(outputPath, JsonSerializer.Serialize(new
                    {
                        ok = false,
                        error = ex.ToString()
                    }, new JsonSerializerOptions { WriteIndented = true }));
                }
                catch
                {
                    // ignored
                }
            }
            finally
            {
                SettingsStore.Save(original);
            }

            Shutdown(code);
        });
    }

    private sealed class AutoRecordLiveResult
    {
        public bool Ok { get; set; }
        public bool Selected { get; set; }
        public bool Started { get; set; }
        public long StartMs { get; set; }
        public bool Stopped { get; set; }
        public bool AutoStopped { get; set; }
        public long StopMs { get; set; }
        public string Status { get; set; } = string.Empty;
        public string File { get; set; } = string.Empty;
        public long FileBytes { get; set; }
    }

    private void RunRecordingSelfTest(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--rectest");
        var outputPath = index >= 0 && index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("rectest-result.json");
        var seconds = index + 2 < args.Length && int.TryParse(args[index + 2], out var parsed)
            ? parsed
            : 8;
        var target = index + 3 < args.Length ? args[index + 3] : null;
        var audioArg = index + 4 < args.Length ? args[index + 4] : "audio:1";
        var audio = !string.Equals(audioArg, "audio:0", StringComparison.OrdinalIgnoreCase);
        var fpsArg = index + 5 < args.Length ? args[index + 5] : null;
        var fps = fpsArg is not null && fpsArg.StartsWith("fps:", StringComparison.OrdinalIgnoreCase) &&
                  int.TryParse(fpsArg.AsSpan(4), out var parsedFps)
            ? parsedFps
            : 30;
        var sizeArg = index + 6 < args.Length ? args[index + 6] : null;
        var targetHeight = sizeArg is not null && sizeArg.StartsWith("size:", StringComparison.OrdinalIgnoreCase) &&
                           int.TryParse(sizeArg.AsSpan(5), out var parsedHeight)
            ? parsedHeight
            : 0;

        Dispatcher.InvokeAsync(async () =>
        {
            var code = 1;
            try
            {
                code = await RecordingSelfTest.RunAsync(outputPath, seconds, target, audio, fps, targetHeight);
            }
            catch (Exception ex)
            {
                WriteCrash(ex, "rectest");
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                    File.WriteAllText(outputPath, JsonSerializer.Serialize(new
                    {
                        ok = false,
                        error = ex.ToString()
                    }, new JsonSerializerOptions { WriteIndented = true }));
                }
                catch
                {
                    // ignored
                }
            }

            Shutdown(code);
        });
    }

    private void RunHotkeyProbe(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--hotkeyprobe");
        var outputPath = index >= 0 && index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("hotkey-probe.json");

        Dispatcher.InvokeAsync(() =>
        {
            object payload;
            try
            {
                // 用一个不显示的小窗口挂热键，和主窗口走同一套 HotkeyManager 逻辑。
                var window = new Window
                {
                    Width = 1,
                    Height = 1,
                    WindowStyle = WindowStyle.None,
                    ShowInTaskbar = false,
                    Opacity = 0,
                };
                var handle = new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();

                using (var manager = new Input.HotkeyManager(window))
                {
                    // 冲突检测：F9 已被自己注册，换一个 id 再注册同一组合应当失败（1409）。
                    var conflict = !NativeMethods.RegisterHotKey(handle, 0xB001, NativeMethods.MOD_NOREPEAT, 0x78);
                    var conflictCode = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                    if (!conflict)
                    {
                        NativeMethods.UnregisterHotKey(handle, 0xB001);
                    }

                    payload = new
                    {
                        startOk = manager.StartError is null,
                        stopOk = manager.StopError is null,
                        startError = manager.StartError,
                        stopError = manager.StopError,
                        conflictDetected = conflict,
                        conflictCode,
                        integrity = NativeMethods.GetIntegrityLevel(),
                    };
                }
            }
            catch (Exception ex)
            {
                WriteCrash(ex, "hotkeyprobe");
                payload = new { error = ex.ToString() };
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                File.WriteAllText(outputPath, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch
            {
                // ignored
            }

            Shutdown(0);
        });
    }

    /// <summary>
    /// T5 端到端 UI 自检：真实创建主窗口 → 走倒计时 → 开始录制 → 停止 →
    /// 校验 MP4/sidecar 与指示窗生命周期，覆盖托盘/F9 所走的同一条状态机。
    /// 用法：RocoRecorder.exe --uitest result.json [screen:1]
    /// </summary>
    private void RunUiTest(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--uitest");
        var outputPath = index >= 0 && index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("uitest-result.json");
        var screenMode = index >= 0 && index + 2 < args.Length &&
                         string.Equals(args[index + 2], "screen:1", StringComparison.OrdinalIgnoreCase);

        Dispatcher.InvokeAsync(async () =>
        {
            var result = new Dictionary<string, object?>();
            var code = 1;
            ShellWindow? main = null;
            Process? targetProc = null;
            try
            {
                var assetDir = Path.Combine(Path.GetDirectoryName(outputPath)!, "uitest-assets");
                Directory.CreateDirectory(assetDir);
                SettingsStore.DirectoryOverride = Path.Combine(assetDir, "settings-test");

                // 被录制目标必须是“另一个进程”的窗口（WindowEnumerator 会跳过本进程窗口）。
                // 整屏模式则不需要目标窗口。
                var targetTitle = "RocoRecorder UiTest Target";
                Capture.WindowInfo? targetInfo = null;
                if (!screenMode)
                {
                    var exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "RocoRecorder.exe");
                    var targetProcStarted = Process.Start(new ProcessStartInfo(exePath, $"--winshow \"{targetTitle}\" 120")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    });
                    targetProc = targetProcStarted;
                    result["targetPid"] = targetProc?.Id;

                    for (var i = 0; i < 50 && targetInfo is null; i++)
                    {
                        await Task.Delay(100);
                        targetInfo = Capture.WindowEnumerator.List()
                            .FirstOrDefault(w => w.Title == targetTitle);
                    }

                    if (targetInfo is null)
                    {
                        throw new InvalidOperationException("未找到 --winshow 目标窗口");
                    }

                    result["targetHwnd"] = $"0x{targetInfo.Handle.ToInt64():X}";
                    result["targetSize"] = $"{targetInfo.Width}x{targetInfo.Height}";
                }

                var settings = new AppSettings
                {
                    OutputDirectory = assetDir,
                    CountdownSeconds = 3,
                    Fps = 30,
                    LastWindowTitle = screenMode ? string.Empty : targetTitle,
                };

                main = new ShellWindow();
                main.Initialize(settings);
                main.Show();
                result["screenMode"] = screenMode;
                result["screenCount"] = main.ScreenCount;
                if (screenMode)
                {
                    main.UseScreenModeForTest(true);
                }

                await Task.Delay(800);

                if (screenMode)
                {
                    // 回归：整屏预览中取消勾选“录全屏”不得崩溃，且能回到窗口模式后继续录。
                    main.TogglePreview();
                    await Task.Delay(1500);
                    result["previewStatus"] = main.StatusSnapshot;
                    main.UseScreenModeForTest(false);
                    await Task.Delay(1200);
                    result["afterUncheckStatus"] = main.StatusSnapshot;
                    result["aliveAfterUncheck"] = true;
                    main.UseScreenModeForTest(true);
                    await Task.Delay(600);
                }

                var states = new List<string>();
                var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var stopped = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                var startAt = DateTime.Now;
                main.RecordingStateChanged += recording =>
                {
                    states.Add(recording ? "recording" : "idle");
                    if (recording)
                    {
                        result["countdownSeconds"] = Math.Round((DateTime.Now - startAt).TotalSeconds, 2);
                        started.TrySetResult(true);
                    }
                    else
                    {
                        stopped.TrySetResult(true);
                    }
                };

                result["windowCountBeforeStart"] = main.WindowCount;
                result["selectedBeforeStart"] = main.SelectedTitle;
                main.StartRecordingFromTray();

                var statusTrail = new List<string>();
                for (var i = 0; i < 20; i++)
                {
                    await Task.Delay(250);
                    statusTrail.Add($"{i * 0.25:F1}s|{main.WindowCount}|{main.SelectedTitle}|{main.StatusSnapshot}");
                }

                result["statusTrail"] = statusTrail.ToArray();

                var entered = await Task.WhenAny(started.Task, Task.Delay(20000)) == started.Task;
                result["enteredRecording"] = entered;
                if (!entered)
                {
                    throw new InvalidOperationException("20 秒内未进入录制（倒计时/首帧/启动失败）");
                }

                await Task.Delay(8000);
                main.StopRecording();

                var exited = await Task.WhenAny(stopped.Task, Task.Delay(120000)) == stopped.Task;
                result["exitedRecording"] = exited;
                result["states"] = states.ToArray();
                if (!exited)
                {
                    throw new InvalidOperationException("停止录制超时");
                }

                // RecordingStateChanged(false) 在 remux 开始前就触发，需等 IsBusy 结束再取文件。
                for (var i = 0; i < 120 && main.IsBusy; i++)
                {
                    await Task.Delay(500);
                }

                result["stopStatus"] = main.StatusSnapshot;

                var mp4 = Directory.GetFiles(assetDir, "*.mp4")
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault();
                result["mp4Path"] = mp4;
                result["mp4Bytes"] = mp4 is null ? 0 : new FileInfo(mp4).Length;

                var streams = mp4 is null ? null : ProbeStreams(mp4);
                result["streams"] = streams;
                var hasVideo = streams?.Any(s => s.codec == "h264") == true;
                var hasAudio = streams?.Any(s => s.codec == "aac") == true;
                var duration = streams?.Select(s => s.duration).DefaultIfEmpty(0).Max() ?? 0;
                result["videoOk"] = hasVideo;
                result["audioOk"] = hasAudio;
                result["durationSeconds"] = duration;
                result["durationOk"] = duration >= 6;

                // 不再生成 capture@1 sidecar（用户要求只保留视频文件）。
                var sidecar = mp4 is null ? null : Path.ChangeExtension(mp4, ".capture.json");
                var sidecarGone = sidecar is null || !File.Exists(sidecar);
                result["sidecarPath"] = sidecar;
                result["sidecarGone"] = sidecarGone;

                // 转封装成功后源 MKV 应被删除。
                var mkvPath = mp4 is null ? null : Path.ChangeExtension(mp4, ".mkv");
                var mkvRemoved = mkvPath is not null && !File.Exists(mkvPath);
                result["mkvPath"] = mkvPath;
                result["mkvRemoved"] = mkvRemoved;

                // 修改保存位置：写入设置、创建目录、持久化。
                var altDir = Path.Combine(assetDir, "alt-out");
                var changed = main is not null && main.SetOutputDirectory(altDir);
                var saved = SettingsStore.Load().OutputDirectory == altDir;
                result["changeOutputDir"] = changed;
                result["outputDirSaved"] = saved;
                result["outputDirExists"] = Directory.Exists(altDir);

                result["ok"] = hasVideo && hasAudio && duration >= 6 && sidecarGone && mkvRemoved &&
                               changed && saved;
                code = result["ok"] is true ? 0 : 1;
            }
            catch (Exception ex)
            {
                result["error"] = ex.ToString();
                result["ok"] = false;
                WriteCrash(ex, "uitest");
            }
            finally
            {
                try { SettingsStore.DirectoryOverride = null; } catch { /* ignored */ }
                try { main?.DisposeCapture(); } catch { /* ignored */ }
                try { main?.Close(); } catch { /* ignored */ }
                try { targetProc?.Kill(); } catch { /* ignored */ }
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                    File.WriteAllText(outputPath,
                        JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
                }
                catch
                {
                    // ignored
                }

                Shutdown(code);
            }
        });
    }

    /// <summary>T9 自检：构建设置页并验证 XAML 可加载、字段可回填。</summary>
    private void RunSettingsTest(string[] args)    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--settingstest");
        var outputPath = index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("settingstest-result.json");

        Dispatcher.InvokeAsync(() =>
        {
            var result = new Dictionary<string, object?>();
            var code = 1;
            try
            {
                var settings = new AppSettings
                {
                    OutputDirectory = Path.GetFullPath("settingstest-assets"),
                    Fps = 60,
                    CountdownSeconds = 5,
                    ShowIndicator = true,
                    IndicatorCorner = "BottomLeft",
                    BeepEnabled = false,
                    NotifyEnabled = false,
                    ConvertToMp4 = true,
                    CloseToTray = true,
                };
                Directory.CreateDirectory(settings.OutputDirectory);

                var window = new SettingsWindow(settings);
                result["constructed"] = true;
                result["title"] = window.Title;
                window.Close();

                // 设置写盘往返（不污染真实用户配置）。
                SettingsStore.DirectoryOverride = Path.Combine(settings.OutputDirectory, "settings-test");
                try
                {
                    settings.CloseToTray = false;
                    SettingsStore.Save(settings);
                    var reloaded = SettingsStore.Load();
                    result["roundTripOk"] = reloaded.CountdownSeconds == 5 &&
                                            reloaded.IndicatorCorner == "BottomLeft" &&
                                            !reloaded.BeepEnabled &&
                                            !reloaded.CloseToTray;
                    result["roundTripPath"] = SettingsStore.ConfigDirectory;
                }
                finally
                {
                    SettingsStore.DirectoryOverride = null;
                }

                result["ok"] = result["roundTripOk"] is true;
                code = result["ok"] is true ? 0 : 1;
            }
            catch (Exception ex)
            {
                WriteCrash(ex, "settingstest");
                result["error"] = ex.ToString();
                result["ok"] = false;
            }
            finally
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                    File.WriteAllText(outputPath,
                        JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
                }
                catch
                {
                    // ignored
                }

                Shutdown(code);
            }
        });
    }

    /// <summary>T11：导航自检，确认默认停在录制页、可切到图鉴占位页并切回。</summary>
    private void RunNavTest(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--navtest");
        var outputPath = index >= 0 && index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("navtest.json");

        Dispatcher.InvokeAsync(async () =>
        {
            var result = new Dictionary<string, object?>();
            var code = 1;
            ShellWindow? main = null;
            try
            {
                var assets = Path.Combine(Path.GetDirectoryName(outputPath)!, "navtest-assets");
                Directory.CreateDirectory(assets);
                SettingsStore.DirectoryOverride = Path.Combine(assets, "settings-navtest");

                main = new ShellWindow
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -4000,
                    Top = -4000,
                    ShowInTaskbar = false,
                };
                main.Initialize(new AppSettings
                {
                    OutputDirectory = assets,
                    CountdownSeconds = 0,
                    Fps = 30,
                });
                main.Show();
                await Task.Delay(700);

                // 托盘仍由外壳持有：构造/销毁一次，确认拆分后托盘链路可用。
                using (var tray = new TrayIcon(main))
                {
                    result["trayCreated"] = true;
                    await Task.Delay(200);
                }

                result["defaultRecorderVisible"] = main.IsRecorderVisibleForTest;
                result["defaultCompendiumVisible"] = main.IsCompendiumVisibleForTest;
                result["dataVersion"] = main.CompendiumDataVersionForTest;
                var defaultOk = main.IsRecorderVisibleForTest && !main.IsCompendiumVisibleForTest;

                main.SelectCompendiumForTest();
                await Task.Delay(400);
                result["compendiumVisible"] = main.IsCompendiumVisibleForTest;
                result["recorderHidden"] = !main.IsRecorderVisibleForTest;
                var compendiumOk = main.IsCompendiumVisibleForTest && !main.IsRecorderVisibleForTest;

                main.SelectRecorderForTest();
                await Task.Delay(400);
                var backOk = main.IsRecorderVisibleForTest && !main.IsCompendiumVisibleForTest;
                result["backToRecorder"] = backOk;

                var versionOk = !string.IsNullOrWhiteSpace(main.CompendiumDataVersionForTest);
                var ok = defaultOk && compendiumOk && backOk && versionOk;
                result["defaultOk"] = defaultOk;
                result["compendiumOk"] = compendiumOk;
                result["versionOk"] = versionOk;
                result["ok"] = ok;
                code = ok ? 0 : 1;
            }
            catch (Exception ex)
            {
                WriteCrash(ex, "navtest");
                result["error"] = ex.Message;
            }
            finally
            {
                try
                {
                    main?.Close();
                }
                catch
                {
                    // ignored
                }

                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                    File.WriteAllText(outputPath,
                        JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
                }
                catch
                {
                    // ignored
                }

                Shutdown(code);
            }
        });
    }

    /// <summary>T12：图鉴自检，验证数据加载、默认列表、虚拟化、变体与技能池。</summary>
    private void RunCompendiumTest(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--compendiumtest");
        var outputPath = index >= 0 && index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("compendiumtest.json");

        Dispatcher.InvokeAsync(async () =>
        {
            var result = new Dictionary<string, object?>();
            var code = 1;
            ShellWindow? main = null;
            try
            {
                var root = Path.GetDirectoryName(outputPath) ?? Path.GetFullPath(".");
                var assets = Path.Combine(root, "compendiumtest-assets");
                Directory.CreateDirectory(assets);
                SettingsStore.DirectoryOverride = Path.Combine(assets, "settings-compendium");
                FavoritesStore.OverridePath = Path.Combine(assets, "favorites-test.json");
                FavoritesStore.DeleteForTests();

                main = new ShellWindow
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -4000,
                    Top = -4000,
                    ShowInTaskbar = false,
                };
                main.Initialize(new AppSettings
                {
                    OutputDirectory = assets,
                    CountdownSeconds = 0,
                    Fps = 30,
                });
                main.Show();
                await Task.Delay(900);

                main.SelectCompendiumForTest();
                await Task.Delay(500);
                main.UpdateLayout();

                var species = main.CompendiumSpeciesCountForTest;
                var realized = main.CompendiumRealizedRowsForTest;
                var loadMs = main.CompendiumLoadMillisecondsForTest;
                var initialPage = main.CompendiumPageModeForTest;
                var fireCount = main.CompendiumFilterCountForTest("", "火");
                var keywordCount = main.CompendiumFilterCountForTest("迪莫", "全部属性");
                main.CompendiumFilterCountForTest("", "全部属性");

                var totalSpirits = main.CompendiumTotalSpiritCountForTest;
                main.CompendiumSetSortForTest("dex-desc");
                var dexDescFirst = main.CompendiumFirstVisibleDexForTest;
                main.CompendiumSetSortForTest("total-desc");
                var totalDescFirstTotal = main.CompendiumFirstVisibleTotalForTest;
                main.CompendiumSetSortForTest("name");
                var nameSortFirst = main.CompendiumFirstVisibleSpiritForTest;
                main.CompendiumSetSortForTest("dex-asc");
                var dexAscFirst = main.CompendiumFirstVisibleDexForTest;

                var clickPage = main.CompendiumClickFirstRowForTest();
                var defaultTitle = main.CompendiumSelectForTest("spirit-1");
                var defaultSkills = main.CompendiumSkillCountForTest;
                var defaultFirstSkill = main.CompendiumFirstSkillForTest;
                var defaultVariants = main.CompendiumVariantCountForTest;

                var nextTitle = main.CompendiumMoveSpeciesForTest(1);
                var prevTitle = main.CompendiumMoveSpeciesForTest(-1);

                var formTitle = main.CompendiumShowSpiritForTest("spirit-2");
                var formSkills = main.CompendiumSkillCountForTest;
                var formVariants = main.CompendiumVariantCountForTest;

                var evolutionTitle = main.CompendiumSelectForTest("spirit-13");

                var skillCount = main.CompendiumSkillCatalogCountForTest;
                var skillsTab = main.CompendiumShowTabForTest("skills");
                var fireSkillCount = main.CompendiumSkillFilterCountForTest("", "火", null);
                var allSkillCount = main.CompendiumClearSkillFiltersForTest();
                var firstSkillName = main.CompendiumOpenFirstSkillForTest();
                var skillDetailPage = main.CompendiumSkillPageModeForTest;
                var learnerCount = main.CompendiumSkillLearnerCountForTest;
                var firstLearner = main.CompendiumFirstSkillLearnerForTest;
                var skillBackPage = main.CompendiumBackFromSkillDetailForTest();
                var learnerTitle = main.CompendiumOpenFirstLearnerForTest();
                var returnSkillPage = main.CompendiumBackToSkillForTest();
                main.CompendiumBackFromSkillDetailForTest();
                var reopenedSkillPage = main.CompendiumOpenFirstSkillForTest();
                var reopenedSkillMode = main.CompendiumSkillPageModeForTest;
                var typesTab = main.CompendiumShowTabForTest("types");
                var typePlaceholder = main.CompendiumTypePlaceholderForTest;
                var typeBadges = main.CompendiumTypeBadgeCountForTest;
                var typeView = main.CompendiumTypeViewForTest;
                var typeRows = main.CompendiumTypeMatrixRowCountForTest;
                var typeCells = main.CompendiumTypeMatrixCellCountForTest;
                var wuVsNormal = main.CompendiumTypeMultiplierForTest("武", "普通");
                var normalVsWu = main.CompendiumTypeMultiplierForTest("普通", "武");
                var waterVsFire = main.CompendiumTypeMultiplierForTest("水", "火");
                var fireVsWater = main.CompendiumTypeMultiplierForTest("火", "水");
                var defenseView = main.CompendiumSetTypeViewForTest("defense");
                var defenseCells = main.CompendiumTypeMatrixCellCountForTest;
                var attackView = main.CompendiumSetTypeViewForTest("attack");

                var compareTab = main.CompendiumCompareFirstForTest(2);
                var compareCount = main.CompendiumCompareCountForTest;
                var compareNames = main.CompendiumCompareNamesForTest;
                var compareColumns = main.CompendiumCompareColumnCountForTest;
                var compareBaseline = main.CompendiumCompareBaselineForTest;
                var compareTotal0 = main.CompendiumCompareStatForTest("种族值总和", 0);
                var compareTotal1 = main.CompendiumCompareStatForTest("种族值总和", 1);
                var compareCommon = main.CompendiumCompareCommonCountForTest;
                var compareUnique0 = main.CompendiumCompareUniqueCountForTest(0);
                var compareUnique1 = main.CompendiumCompareUniqueCountForTest(1);
                main.CompendiumSetCompareBaselineForTest("spirit-6");
                var compareBaselineAfter = main.CompendiumCompareBaselineForTest;
                var compareTotalAfter = main.CompendiumCompareStatForTest("种族值总和", 1);
                main.CompendiumCompareRemoveForTest("spirit-1");
                var compareCountAfterRemove = main.CompendiumCompareCountForTest;
                var compareColumnsAfterRemove = main.CompendiumCompareColumnCountForTest;
                main.CompendiumCompareClearForTest();
                var compareClearCount = main.CompendiumCompareCountForTest;

                main.CompendiumShowTabForTest("spirits");
                main.CompendiumClearFiltersForTest();
                var favoriteInitial = main.CompendiumFavoriteSpiritCountForTest;
                var favoriteSpiritCount = main.CompendiumToggleSpiritFavoriteForTest("spirit-1");
                var favoriteSpiritScope = main.CompendiumSetScopeForTest("favorites");
                main.CompendiumSetSpiritFavoriteGroupForTest("spirit-1", "主力");
                var favoriteSpiritGroup = main.CompendiumFavoriteSpiritGroupForTest("spirit-1");
                var favoriteReloaded = FavoritesStore.Load();
                var favoriteRecentScope = main.CompendiumSetScopeForTest("recent");
                main.CompendiumSetScopeForTest("all");
                main.CompendiumShowTabForTest("skills");
                var favoriteSkillCount = main.CompendiumToggleSkillFavoriteForTest("skill-0001");
                var favoriteSkillScope = main.CompendiumSetSkillScopeForTest("favorites");
                var favoriteSkillGroup = main.CompendiumFavoriteSkillGroupForTest("skill-0001");
                var recentSkillCount = main.CompendiumRecentSkillCountForTest;
                main.CompendiumSetSkillScopeForTest("all");
                main.CompendiumClearFavoritesForTest();
                var favoriteCleared = main.CompendiumFavoriteSpiritCountForTest
                                      + main.CompendiumFavoriteSkillCountForTest;

                main.CompendiumShowTabForTest("spirits");
                var clearedCount = main.CompendiumClearFiltersForTest();

                var ok = species >= 460
                         && species <= 700
                         && realized > 0
                         && realized < species / 2
                         && loadMs < 1500
                         && initialPage == "list"
                         && fireCount > 0 && fireCount < species
                         && keywordCount == 1
                         && totalSpirits == 466
                         && dexDescFirst == 466
                         && dexAscFirst == 1
                         && totalDescFirstTotal >= 800
                         && nameSortFirst == "阿米亚特"
                         && clickPage == "detail"
                         && defaultTitle == "迪莫"
                         && defaultSkills > 0
                         && defaultVariants >= 5
                         && nextTitle == "喵喵"
                         && prevTitle == "迪莫"
                         && formTitle.Contains("圣光", StringComparison.Ordinal)
                         && formSkills > 0
                         && formVariants >= 5
                         && evolutionTitle == "火神"
                         && skillCount == 579
                         && skillsTab == "skills"
                         && fireSkillCount > 0 && fireSkillCount < skillCount
                         && allSkillCount == 579
                         && firstSkillName.Length > 0
                         && skillDetailPage == "detail"
                         && learnerCount > 0
                         && firstLearner.Length > 0
                         && skillBackPage == "list"
                         && learnerTitle.Length > 0
                         && returnSkillPage == "detail"
                         && reopenedSkillPage == firstSkillName
                         && reopenedSkillMode == "detail"
                         && typesTab == "types"
                         && typePlaceholder.Length == 0
                         && typeBadges == 18
                         && typeView == "attack"
                         && typeRows == 18
                         && typeCells == 324
                         && wuVsNormal == "2"
                         && normalVsWu == "1"
                         && waterVsFire == "2"
                         && fireVsWater == "0.5"
                         && defenseView == "defense"
                         && defenseCells == 324
                         && attackView == "attack"
                         && compareTab == "compare"
                         && compareCount == 2
                         && compareNames.Contains("迪莫", StringComparison.Ordinal)
                         && compareNames.Contains("喵喵", StringComparison.Ordinal)
                         && compareColumns == 2
                         && compareBaseline == "迪莫"
                         && compareTotal0 == "582"
                         && compareTotal1 == "370"
                         && compareCommon > 0
                         && compareUnique0 > 0
                         && compareUnique1 > 0
                         && compareBaselineAfter == "喵喵"
                         && compareTotalAfter == "370"
                         && compareCountAfterRemove == 1
                         && compareColumnsAfterRemove == 0
                         && compareClearCount == 0
                         && favoriteInitial == 0
                         && favoriteSpiritCount == 1
                         && favoriteSpiritScope == 1
                         && favoriteSpiritGroup == "主力"
                         && favoriteReloaded.IsSpiritFavorite("spirit-1")
                         && favoriteReloaded.GroupOfSpirit("spirit-1") == "主力"
                         && favoriteRecentScope >= 1
                         && favoriteSkillCount == 1
                         && favoriteSkillScope == 1
                         && favoriteSkillGroup == "默认"
                         && recentSkillCount >= 1
                         && favoriteCleared == 0
                         && clearedCount == 466;

                result["species"] = species;
                result["realizedRows"] = realized;
                result["loadMs"] = loadMs;
                result["initialPage"] = initialPage;
                result["fireFilterCount"] = fireCount;
                result["keywordFilterCount"] = keywordCount;
                result["totalSpirits"] = totalSpirits;
                result["dexDescFirst"] = dexDescFirst;
                result["dexAscFirst"] = dexAscFirst;
                result["totalDescFirstTotal"] = totalDescFirstTotal;
                result["nameSortFirst"] = nameSortFirst;
                result["clickPage"] = clickPage;
                result["defaultTitle"] = defaultTitle;
                result["defaultSkills"] = defaultSkills;
                result["defaultFirstSkill"] = defaultFirstSkill;
                result["defaultVariants"] = defaultVariants;
                result["nextTitle"] = nextTitle;
                result["prevTitle"] = prevTitle;
                result["formTitle"] = formTitle;
                result["formSkills"] = formSkills;
                result["formVariants"] = formVariants;
                result["evolutionTitle"] = evolutionTitle;
                result["skillCount"] = skillCount;
                result["skillsTab"] = skillsTab;
                result["fireSkillCount"] = fireSkillCount;
                result["allSkillCount"] = allSkillCount;
                result["firstSkillName"] = firstSkillName;
                result["skillDetailPage"] = skillDetailPage;
                result["learnerCount"] = learnerCount;
                result["firstLearner"] = firstLearner;
                result["skillBackPage"] = skillBackPage;
                result["learnerTitle"] = learnerTitle;
                result["returnSkillPage"] = returnSkillPage;
                result["reopenedSkillName"] = reopenedSkillPage;
                result["reopenedSkillPage"] = reopenedSkillMode;
                result["typesTab"] = typesTab;
                result["typePlaceholder"] = typePlaceholder;
                result["typeBadges"] = typeBadges;
                result["typeView"] = typeView;
                result["typeRows"] = typeRows;
                result["typeCells"] = typeCells;
                result["wuVsNormal"] = wuVsNormal;
                result["normalVsWu"] = normalVsWu;
                result["waterVsFire"] = waterVsFire;
                result["fireVsWater"] = fireVsWater;
                result["defenseView"] = defenseView;
                result["defenseCells"] = defenseCells;
                result["attackView"] = attackView;
                result["compareTab"] = compareTab;
                result["compareCount"] = compareCount;
                result["compareNames"] = compareNames;
                result["compareColumns"] = compareColumns;
                result["compareBaseline"] = compareBaseline;
                result["compareTotal0"] = compareTotal0;
                result["compareTotal1"] = compareTotal1;
                result["compareCommon"] = compareCommon;
                result["compareUnique0"] = compareUnique0;
                result["compareUnique1"] = compareUnique1;
                result["compareBaselineAfter"] = compareBaselineAfter;
                result["compareTotalAfter"] = compareTotalAfter;
                result["compareCountAfterRemove"] = compareCountAfterRemove;
                result["compareColumnsAfterRemove"] = compareColumnsAfterRemove;
                result["compareClearCount"] = compareClearCount;
                result["favoriteInitial"] = favoriteInitial;
                result["favoriteSpiritCount"] = favoriteSpiritCount;
                result["favoriteSpiritScope"] = favoriteSpiritScope;
                result["favoriteSpiritGroup"] = favoriteSpiritGroup;
                result["favoriteReloadedCount"] = favoriteReloaded.Spirits.Count;
                result["favoriteReloadedGroup"] = favoriteReloaded.GroupOfSpirit("spirit-1");
                result["favoriteRecentScope"] = favoriteRecentScope;
                result["favoriteSkillCount"] = favoriteSkillCount;
                result["favoriteSkillScope"] = favoriteSkillScope;
                result["favoriteSkillGroup"] = favoriteSkillGroup;
                result["recentSkillCount"] = recentSkillCount;
                result["favoriteCleared"] = favoriteCleared;
                result["clearedCount"] = clearedCount;
                result["ok"] = ok;
                code = ok ? 0 : 1;
            }
            catch (Exception ex)
            {
                WriteCrash(ex, "compendiumtest");
                result["error"] = ex.Message;
            }
            finally
            {
                try
                {
                    main?.Close();
                }
                catch
                {
                    // ignored
                }

                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                    File.WriteAllText(outputPath,
                        JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
                }
                catch
                {
                    // ignored
                }

                Shutdown(code);
            }
        });
    }

    /// <summary>E1 联调：验证 theme@1 覆盖与 1100 画布 / 980 流式两种布局。</summary>
    private void RunThemeLayoutTest(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var option = args.Contains("--themetest") ? "--themetest" : "--layouttest";
        var index = Array.IndexOf(args, option);
        var outputPath = index >= 0 && index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("theme-layout-test.json");

        Dispatcher.InvokeAsync(async () =>
        {
            var result = new Dictionary<string, object?>();
            var code = 1;
            ShellWindow? main = null;
            try
            {
                var root = Path.GetDirectoryName(outputPath) ?? Path.GetFullPath(".");
                var assets = Path.Combine(root, "theme-layout-assets");
                Directory.CreateDirectory(assets);
                SettingsStore.DirectoryOverride = Path.Combine(assets, "settings");

                main = new ShellWindow
                {
                    Width = 1100,
                    Height = 760,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -4000,
                    Top = -4000,
                    ShowInTaskbar = false,
                };
                main.Initialize(new AppSettings
                {
                    OutputDirectory = assets,
                    CountdownSeconds = 0,
                    Fps = 30,
                });
                main.Show();
                await Task.Delay(800);
                main.SelectCompendiumForTest();
                await Task.Delay(500);
                main.CompendiumSelectForTest("spirit-1");
                await Task.Delay(300);
                main.UpdateLayout();

                var mode1100 = main.CompendiumLayoutModeForTest;
                var cards1100 = main.CompendiumLayoutCardCountForTest;
                var accentDefault = main.CompendiumAccentHexForTest;

                var red = ThemeConfig.Defaults();
                red.Colors["accent"] = "#FF0000";
                main.CompendiumApplyThemeForTest(red);
                main.UpdateLayout();
                var accentOverride = main.CompendiumAccentHexForTest;

                main.CompendiumApplyThemeForTest(ThemeConfig.Defaults());
                main.Width = 980;
                main.Height = 640;
                await Task.Delay(400);
                main.UpdateLayout();

                var mode980 = main.CompendiumLayoutModeForTest;
                var cards980 = main.CompendiumLayoutCardCountForTest;
                var listWidth980 = main.CompendiumLayoutListWidthForTest;

                var ok = mode1100 == "canvas"
                         && cards1100 >= 6
                         && accentDefault.Equals("#C9A86A", StringComparison.OrdinalIgnoreCase)
                         && accentOverride.Equals("#FF0000", StringComparison.OrdinalIgnoreCase)
                         && mode980 == "flow"
                         && cards980 >= 6;

                result["mode1100"] = mode1100;
                result["cards1100"] = cards1100;
                result["accentDefault"] = accentDefault;
                result["accentOverride"] = accentOverride;
                result["mode980"] = mode980;
                result["cards980"] = cards980;
                result["listWidth980"] = listWidth980;
                result["ok"] = ok;
                code = ok ? 0 : 1;
            }
            catch (Exception ex)
            {
                WriteCrash(ex, "theme-layout-test");
                result["error"] = ex.Message;
            }
            finally
            {
                try
                {
                    main?.Close();
                }
                catch
                {
                    // ignored
                }

                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                    File.WriteAllText(outputPath,
                        JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
                }
                catch
                {
                    // ignored
                }

                Shutdown(code);
            }
        });
    }

    /// <summary>调试：把主窗口离屏渲染成 PNG，用于人工核对配色与布局。</summary>
    private void RunUiShot(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--uinshot");
        var outputPath = index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("ui-shot.png");
        var screenMode = args.Contains("screen:1");
        var requestedWidth = args
            .FirstOrDefault(a => a.StartsWith("width:", StringComparison.OrdinalIgnoreCase))?[6..];
        var requestedHeight = args
            .FirstOrDefault(a => a.StartsWith("height:", StringComparison.OrdinalIgnoreCase))?[7..];

        Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                var settings = new AppSettings
                {
                    OutputDirectory = Path.GetFullPath("uishot-assets"),
                    Fps = 60,
                    CountdownSeconds = 3,
                };
                Directory.CreateDirectory(settings.OutputDirectory);
                FavoritesStore.OverridePath = Path.Combine(settings.OutputDirectory, "favorites-shot.json");
                FavoritesStore.DeleteForTests();

                var window = new ShellWindow
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -4000,
                    Top = -4000,
                    ShowInTaskbar = false,
                };
                if (int.TryParse(requestedWidth, out var shotWidth) && shotWidth >= 900)
                {
                    window.Width = shotWidth;
                }
                if (int.TryParse(requestedHeight, out var shotHeight) && shotHeight >= 600)
                {
                    window.Height = shotHeight;
                }
                window.Initialize(settings);
                window.Show();
                await Task.Delay(700);

                if (screenMode)
                {
                    window.UseScreenModeForTest(true);
                    await Task.Delay(500);
                }

                if (args.Contains("compendium:1"))
                {
                    window.SelectCompendiumForTest();
                    await Task.Delay(400);

                    if (args.Contains("detail:1") || args.Contains("skills:1"))
                    {
                        window.CompendiumSelectForTest("spirit-1");
                        await Task.Delay(400);
                    }

                    if (args.Contains("skills:1"))
                    {
                        window.CompendiumScrollToSkillsForTest();
                        await Task.Delay(500);
                    }

                    var tabArg = args.FirstOrDefault(a => a.StartsWith("tab:", StringComparison.OrdinalIgnoreCase));
                    if (tabArg is not null)
                    {
                        window.CompendiumShowTabForTest(tabArg[4..]);
                        await Task.Delay(500);
                    }

                    if (args.Contains("skilldetail:1"))
                    {
                        window.CompendiumOpenFirstSkillForTest();
                        await Task.Delay(500);
                    }

                    var typeViewArg = args.FirstOrDefault(a =>
                        a.StartsWith("typeview:", StringComparison.OrdinalIgnoreCase));
                    if (typeViewArg is not null)
                    {
                        window.CompendiumSetTypeViewForTest(typeViewArg[9..]);
                        await Task.Delay(400);
                    }

                    if (args.Contains("compare:1"))
                    {
                        window.CompendiumCompareFirstForTest(2);
                        await Task.Delay(500);
                    }

                    if (args.Contains("compare4:1"))
                    {
                        window.CompendiumCompareSpiritsForTest(["spirit-1", "spirit-11", "spirit-15", "spirit-6"]);
                        await Task.Delay(500);
                    }

                    if (args.Contains("checked:1"))
                    {
                        window.CompendiumCompareFirstForTest(2);
                        window.CompendiumShowTabForTest("spirits");
                        await Task.Delay(400);
                    }

                    if (args.Contains("favorites:1"))
                    {
                        window.CompendiumClearFavoritesForTest();
                        window.CompendiumToggleSpiritFavoriteForTest("spirit-1");
                        window.CompendiumToggleSpiritFavoriteForTest("spirit-11");
                        window.CompendiumShowTabForTest("spirits");
                        window.CompendiumSetScopeForTest("favorites");
                        await Task.Delay(500);
                    }

                    if (args.Contains("skillfavorites:1"))
                    {
                        window.CompendiumClearFavoritesForTest();
                        window.CompendiumToggleSkillFavoriteForTest("skill-0001");
                        window.CompendiumShowTabForTest("skills");
                        window.CompendiumSetSkillScopeForTest("favorites");
                        await Task.Delay(500);
                    }

                    if (args.Contains("favoritedetail:1"))
                    {
                        window.CompendiumClearFavoritesForTest();
                        window.CompendiumToggleSpiritFavoriteForTest("spirit-1");
                        window.CompendiumSetSpiritFavoriteGroupForTest("spirit-1", "主力");
                        window.CompendiumSelectForTest("spirit-1");
                        await Task.Delay(500);
                    }
                }

                var root = (FrameworkElement)window.Content;
                root.UpdateLayout();
                var width = Math.Max(1, (int)Math.Ceiling(root.ActualWidth));
                var height = Math.Max(1, (int)Math.Ceiling(root.ActualHeight));
                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(root);

                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                using (var stream = File.Create(outputPath))
                {
                    encoder.Save(stream);
                }

                File.WriteAllText(outputPath + ".txt",
                    $"size={width}x{height}\nscreenMode={screenMode}\ncheckForeground={window.ScreenCheckForegroundForTest}\n");
                window.Close();
                Shutdown(0);
            }
            catch (Exception ex)
            {
                WriteCrash(ex, "uinshot");
                Shutdown(1);
            }
        });
    }

    /// <summary>T10 联调（E-R-01）：用模拟 F9/F10 跑完整热键录制流程，测延迟并检查产物。</summary>
    private void RunHotkeyTest(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--hotkeytest");
        var outputPath = index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("hotkeytest.json");
        var count = 3;
        if (index + 2 < args.Length && int.TryParse(args[index + 2], out var parsed))
        {
            count = Math.Clamp(parsed, 1, 10);
        }
        var screenMode = args.Contains("screen:1");

        Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                var root = Path.GetDirectoryName(outputPath) ?? Path.GetFullPath(".");
                var assets = Path.Combine(root, "hotkey-assets-" + DateTime.Now.ToString("HHmmss"));
                Directory.CreateDirectory(assets);
                SettingsStore.DirectoryOverride = Path.Combine(root, "settings-hotkey");

                var main = new ShellWindow
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -4000,
                    Top = -4000,
                    ShowInTaskbar = false,
                };
                main.Initialize(new AppSettings
                {
                    OutputDirectory = assets,
                    Fps = 30,
                    CountdownSeconds = 0,
                    CaptureAudio = true,
                    ConvertToMp4 = true,
                });
                main.Show();
                await Task.Delay(700);
                if (screenMode)
                {
                    main.UseScreenModeForTest(true);
                    await Task.Delay(500);
                }

                var iterations = new List<Dictionary<string, object?>>();
                var ok = true;
                long maxStartMs = 0;
                long maxStopMs = 0;

                for (var i = 1; i <= count; i++)
                {
                    var startWatch = Stopwatch.StartNew();
                    NativeMethods.SendKey(NativeMethods.VK_F9);
                    var started = await WaitUntilAsync(() => main.RecordingActive, 1200);
                    var trigger = "keybd_event";
                    if (!started)
                    {
                        CaptureLog.Write("hotkey: keybd_event 未触发（前台窗口完整性更高时会被 UIPI 拦截），回退为直接投递 WM_HOTKEY");
                        startWatch.Restart();
                        Input.HotkeyManager.PostForTest(main, true);
                        started = await WaitUntilAsync(() => main.RecordingActive, 10000);
                        trigger = "wm_hotkey_post";
                    }
                    startWatch.Stop();
                    var startMs = started ? (long)startWatch.Elapsed.TotalMilliseconds : -1;

                    await Task.Delay(2500);

                    var stopWatch = Stopwatch.StartNew();
                    NativeMethods.SendKey(NativeMethods.VK_F10);
                    var stopped = await WaitUntilAsync(() => !main.RecordingActive && !main.IsBusy, 1500);
                    if (!stopped)
                    {
                        stopWatch.Restart();
                        Input.HotkeyManager.PostForTest(main, false);
                        stopped = await WaitUntilAsync(() => !main.RecordingActive && !main.IsBusy, 20000);
                    }
                    stopWatch.Stop();
                    var stopMs = stopped ? (long)stopWatch.Elapsed.TotalMilliseconds : -1;

                    iterations.Add(new Dictionary<string, object?>
                    {
                        ["index"] = i,
                        ["started"] = started,
                        ["startLatencyMs"] = startMs,
                        ["stopped"] = stopped,
                        ["stopLatencyMs"] = stopMs,
                        ["trigger"] = trigger,
                    });

                    if (started)
                    {
                        maxStartMs = Math.Max(maxStartMs, startMs);
                    }
                    if (stopped)
                    {
                        maxStopMs = Math.Max(maxStopMs, stopMs);
                    }
                    if (!started || !stopped)
                    {
                        ok = false;
                        break;
                    }

                    await Task.Delay(600);
                }

                var mp4s = Directory.GetFiles(assets, "*.mp4");
                var mkvLeft = Directory.GetFiles(assets, "*.mkv").Length;
                var zeroByte = mp4s.Count(f => new FileInfo(f).Length == 0);
                var names = mp4s.Select(Path.GetFileName).ToList();
                var duplicateNames = names.Count - names.Distinct().Count();
                ok = ok && mp4s.Length >= count && mkvLeft == 0 && zeroByte == 0 && duplicateNames == 0;

                var payload = new Dictionary<string, object?>
                {
                    ["ok"] = ok,
                    ["mode"] = screenMode ? "screen" : "window",
                    ["hotkeyState"] = main.HotkeyStateForTest,
                    ["iterations"] = iterations,
                    ["maxStartLatencyMs"] = maxStartMs,
                    ["maxStopLatencyMs"] = maxStopMs,
                    ["mp4Count"] = mp4s.Length,
                    ["duplicateNames"] = duplicateNames,
                    ["zeroByteFiles"] = zeroByte,
                    ["mkvLeft"] = mkvLeft,
                    ["files"] = names,
                };
                File.WriteAllText(outputPath, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
                CaptureLog.Write($"hotkeytest ok={ok} startMax={maxStartMs}ms stopMax={maxStopMs}ms files={mp4s.Length}");
                main.Close();
                Shutdown(ok ? 0 : 1);
            }
            catch (Exception ex)
            {
                WriteCrash(ex, "hotkeytest");
                Shutdown(1);
            }
        });
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, int timeoutMs)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < timeoutMs)
        {
            if (condition())
            {
                return true;
            }
            await Task.Delay(25);
        }
        return condition();
    }

    /// <summary>调试：把设置页离屏渲染成 PNG，用于人工核对配色（黑底黑字问题）。</summary>
    private void RunSettingsShot(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--settingsshot");
        var outputPath = index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("settings-shot.png");

        Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                var settings = new AppSettings
                {
                    OutputDirectory = Path.GetFullPath("settingshot-assets"),
                    Fps = 60,
                    CountdownSeconds = 3,
                    ShowIndicator = true,
                    IndicatorCorner = "TopRight",
                };
                Directory.CreateDirectory(settings.OutputDirectory);

                var window = new SettingsWindow(settings)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = -4000,
                    Top = -4000,
                    ShowInTaskbar = false,
                };
                window.Show();
                await Task.Delay(400);

                var root = (FrameworkElement)window.Content;
                root.UpdateLayout();
                var width = Math.Max(1, (int)Math.Ceiling(root.ActualWidth));
                var height = Math.Max(1, (int)Math.Ceiling(root.ActualHeight));
                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(root);

                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                using (var stream = File.Create(outputPath))
                {
                    encoder.Save(stream);
                }

                File.WriteAllText(outputPath + ".txt",
                    $"size={width}x{height}\nwindowBackground={window.Background}\nrootBackground={(root as Border)?.Background}\n");
                window.Close();
                Shutdown(0);
            }
            catch (Exception ex)
            {
                WriteCrash(ex, "settingsshot");
                Shutdown(1);
            }
        });
    }

    /// <summary>T8 自检：对目录内残留 MKV 执行恢复流程并输出 JSON。</summary>
    private void RunRecoveryTest(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--recovertest");
        var directory = index + 1 < args.Length
            ? Path.GetFullPath(args[index + 1])
            : Path.GetFullPath("recovertest-assets");
        var outputPath = index + 2 < args.Length
            ? Path.GetFullPath(args[index + 2])
            : Path.GetFullPath("recovertest-result.json");

        Dispatcher.InvokeAsync(() =>
        {
            var result = new Dictionary<string, object?>();
            var code = 1;
            try
            {
                Directory.CreateDirectory(directory);
                var orphans = RecoveryService.FindOrphans(directory);
                var details = new List<object>();
                var succeeded = 0;
                foreach (var mkv in orphans)
                {
                    var (ok, mp4, error, sha256) = RecoveryService.Recover(mkv, directory);
                    if (ok)
                    {
                        succeeded++;
                    }

                    details.Add(new
                    {
                        file = Path.GetFileName(mkv),
                        ok,
                        mp4,
                        error,
                        sha256,
                    });
                }

                result["found"] = orphans.Count;
                result["succeeded"] = succeeded;
                result["details"] = details.ToArray();
                result["recoverDir"] = Directory.Exists(Path.Combine(directory, "recover"));
                result["ok"] = orphans.Count > 0 && succeeded == orphans.Count;
                code = result["ok"] is true ? 0 : 1;
            }
            catch (Exception ex)
            {
                WriteCrash(ex, "recovertest");
                result["error"] = ex.ToString();
                result["ok"] = false;
            }
            finally
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
                    File.WriteAllText(outputPath,
                        JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
                }
                catch
                {
                    // ignored
                }

                Shutdown(code);
            }
        });
    }

    /// <summary>测试辅助：显示一个可被录制的窗口，供 --uitest 作为目标进程。</summary>
    private void RunWindowShow(string[] args)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var index = Array.IndexOf(args, "--winshow");
        var title = index + 1 < args.Length ? args[index + 1] : "RocoRecorder Target Window";
        var seconds = index + 2 < args.Length && int.TryParse(args[index + 2], out var parsed) ? parsed : 60;
        var startImage = index + 3 < args.Length && File.Exists(args[index + 3]) ? args[index + 3] : null;
        var switchSeconds = index + 4 < args.Length && int.TryParse(args[index + 4], out var switchParsed)
            ? switchParsed
            : 0;
        var endImage = index + 5 < args.Length && File.Exists(args[index + 5]) ? args[index + 5] : null;

        Dispatcher.InvokeAsync(async () =>
        {
            var image = new Image
            {
                Stretch = Stretch.UniformToFill,
                Source = startImage is null ? null : LoadImageSource(startImage),
            };
            var window = new Window
            {
                Title = title,
                Width = startImage is null ? 480 : 854,
                Height = startImage is null ? 360 : 480,
                Left = 120,
                Top = 120,
                WindowStyle = WindowStyle.None,
                Background = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(0x1E, 0x2A, 0x4A)),
                Content = startImage is null
                    ? new TextBlock
                    {
                        Text = title,
                        FontSize = 28,
                        Foreground = System.Windows.Media.Brushes.White,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                    }
                    : image,
            };
            window.Show();

            if (startImage is not null && endImage is not null && switchSeconds > 0)
            {
                var firstLeg = Math.Clamp(switchSeconds, 2, Math.Max(2, seconds - 2));
                await Task.Delay(TimeSpan.FromSeconds(firstLeg));
                image.Source = LoadImageSource(endImage);
                CaptureLog.Write("winshow switched to end image");
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, seconds - firstLeg)));
            }
            else
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(seconds, 5, 3600)));
            }

            Shutdown(0);
        });
    }

    private sealed record ProbeStream(string codec, string type, double duration);

    private static List<ProbeStream>? ProbeStreams(string file)
    {
        try
        {
            var ffprobe = RocoRecorder.Capture.Recorder.FindFfprobe(RocoRecorder.Capture.Recorder.FindFfmpeg(null));
            if (ffprobe is null)
            {
                return null;
            }

            var psi = new ProcessStartInfo(ffprobe,
                $"-v error -show_entries stream=codec_type,codec_name,duration -of json \"{file}\"")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var process = Process.Start(psi);
            if (process is null)
            {
                return null;
            }

            var output = process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            process.WaitForExit(30000);

            using var doc = JsonDocument.Parse(output);
            var list = new List<ProbeStream>();
            foreach (var stream in doc.RootElement.GetProperty("streams").EnumerateArray())
            {
                var duration = 0d;
                if (stream.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.String)
                {
                    double.TryParse(d.GetString(), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out duration);
                }

                list.Add(new ProbeStream(
                    stream.TryGetProperty("codec_name", out var c) ? c.GetString() ?? "" : "",
                    stream.TryGetProperty("codec_type", out var t) ? t.GetString() ?? "" : "",
                    duration));
            }

            return list;
        }
        catch
        {
            return null;
        }
    }

    private void ActivateLoop()
    {
        var ev = _activateEvent;
        if (ev is null)
        {
            return;
        }

        while (!_exitCts.IsCancellationRequested)
        {
            bool signaled;
            try
            {
                signaled = ev.WaitOne(500);
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch
            {
                return;
            }

            if (!signaled)
            {
                continue;
            }

            try
            {
                Dispatcher.InvokeAsync(() =>
                {
                    if (MainWindowInstance is null)
                    {
                        return;
                    }

                    if (!MainWindowInstance.IsVisible)
                    {
                        MainWindowInstance.Show();
                    }

                    if (MainWindowInstance.WindowState == WindowState.Minimized)
                    {
                        MainWindowInstance.WindowState = WindowState.Normal;
                    }

                    MainWindowInstance.Activate();
                    MainWindowInstance.Topmost = true;
                    MainWindowInstance.Topmost = false;
                    MainWindowInstance.Focus();
                });
            }
            catch (Exception ex)
            {
                WriteCrash(ex, "activate");
            }
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log($"OnExit, exitCode={e.ApplicationExitCode}, shutdownMode={ShutdownMode}");
        try { _exitCts.Cancel(); } catch { /* ignored */ }
        _activateEvent?.Dispose();
        _tray?.Dispose();
        MainWindowInstance?.DisposeCapture();
        if (_ownsMutex)
        {
            try { _mutex?.ReleaseMutex(); } catch { /* ignored */ }
        }

        _mutex?.Dispose();
        base.OnExit(e);
    }
}
