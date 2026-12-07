using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace RocoRecorder.Capture;

public enum AutoRecordTrigger
{
    None,
    ConfirmFirst,
    BattleResult
}

public sealed record AutoRecordDetection(
    bool ConfirmFirst,
    bool BattleResult,
    string StartText,
    string ResultText,
    long ElapsedMs);

public enum AutoRecordAction
{
    None,
    Start,
    Stop
}

/// <summary>
/// 对局自动录制的纯状态机。检测去抖在 AutoRecordDetector 内完成，
/// 这里只处理“开始/停止/冷却/重复触发”，便于离线测试。
/// </summary>
public sealed class AutoRecordStateMachine
{
    public static readonly TimeSpan StartProtection = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(5);

    private DateTime _cooldownUntil = DateTime.MinValue;
    private DateTime _startedAt = DateTime.MinValue;
    private bool _confirmLatched;
    private bool _stopScheduled;

    public AutoRecordAction OnTrigger(AutoRecordTrigger trigger, bool recording, bool busy, DateTime now)
    {
        if (trigger == AutoRecordTrigger.None)
        {
            return AutoRecordAction.None;
        }

        if (trigger == AutoRecordTrigger.ConfirmFirst)
        {
            if (recording || busy || _confirmLatched || now < _cooldownUntil)
            {
                return AutoRecordAction.None;
            }

            _confirmLatched = true;
            _stopScheduled = false;
            return AutoRecordAction.Start;
        }

        if (!recording || _stopScheduled || now - _startedAt < StartProtection)
        {
            return AutoRecordAction.None;
        }

        _stopScheduled = true;
        return AutoRecordAction.Stop;
    }

    public void OnRecordingStarted(DateTime now)
    {
        _startedAt = now;
        _stopScheduled = false;
    }

    public void OnRecordingStopped(DateTime now)
    {
        _confirmLatched = false;
        _stopScheduled = false;
        _cooldownUntil = now + Cooldown;
    }

    public void OnPreviewStopped()
    {
        _confirmLatched = false;
        _stopScheduled = false;
        _cooldownUntil = DateTime.MinValue;
        _startedAt = DateTime.MinValue;
    }
}

/// <summary>
/// 用 Windows.Media.Ocr + 版面颜色识别两类固定 UI 文案：
/// 开始画面“确认首发”（底部 ROI，原图 OCR）；
/// 结束画面“战况”（左上角 ROI，黄色斜幅 + 白色块）。
/// 颜色布局用于抵抗预览缩放导致的 OCR 误读，不依赖固定分辨率。
/// 只读取目标窗口/显示器的帧，不落盘、不联网。
/// </summary>
public sealed class AutoRecordDetector : IDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(350);

    private static readonly (double X0, double Y0, double X1, double Y1) StartRoi =
        (0.30, 0.80, 0.70, 0.98);

    private static readonly (double X0, double Y0, double X1, double Y1) ResultRoi =
        (0.02, 0.06, 0.24, 0.20);

    private readonly OcrEngine? _engine;
    private readonly object _gate = new();
    private readonly object _frameGate = new();
    private readonly Timer _timer;
    private CaptureFrame? _latest;
    private int _busy;
    private int _confirmHits;
    private int _resultHits;
    private bool _running;
    private bool _disposed;

    public AutoRecordDetector()
    {
        try
        {
            _engine = OcrEngine.TryCreateFromLanguage(new Language("zh-Hans-CN"));
        }
        catch
        {
            _engine = null;
        }

        _timer = new Timer(_ => Tick(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public event Action<AutoRecordTrigger>? TriggerDetected;

    public bool IsAvailable => _engine is not null;

    public string? UnavailableReason => _engine is null ? "系统未安装中文 OCR 语言包" : null;

    public void Start()
    {
        if (_disposed || _engine is null)
        {
            return;
        }

        lock (_gate)
        {
            _running = true;
            _confirmHits = 0;
            _resultHits = 0;
        }

        _timer.Change(TimeSpan.Zero, Interval);
    }

    public void Stop()
    {
        lock (_gate)
        {
            _running = false;
        }

        _timer.Change(Timeout.Infinite, Timeout.Infinite);
        lock (_frameGate)
        {
            _latest = null;
        }
    }

    public void Submit(CaptureFrame frame)
    {
        if (_disposed || !_running || frame.Width <= 0 || frame.Height <= 0)
        {
            return;
        }

        lock (_frameGate)
        {
            _latest = frame;
        }
    }

    private void Tick()
    {
        if (Interlocked.Exchange(ref _busy, 1) != 0)
        {
            return;
        }

        try
        {
            CaptureFrame? frame;
            lock (_frameGate)
            {
                frame = _latest;
                _latest = null;
            }

            if (frame is null || !_running)
            {
                return;
            }

            var detection = Analyze(frame);
            var trigger = Debounce(detection);
            if (trigger != AutoRecordTrigger.None)
            {
                TriggerDetected?.Invoke(trigger);
            }
        }
        catch (Exception ex)
        {
            CaptureLog.Write("auto-record OCR failed: " + ex.Message);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    private AutoRecordTrigger Debounce(AutoRecordDetection detection)
    {
        lock (_gate)
        {
            if (!_running)
            {
                return AutoRecordTrigger.None;
            }

            if (detection.ConfirmFirst)
            {
                _resultHits = 0;
                _confirmHits++;
                if (_confirmHits >= 2)
                {
                    _confirmHits = 0;
                    return AutoRecordTrigger.ConfirmFirst;
                }

                return AutoRecordTrigger.None;
            }

            _confirmHits = 0;

            if (detection.BattleResult)
            {
                _resultHits++;
                if (_resultHits >= 2)
                {
                    _resultHits = 0;
                    return AutoRecordTrigger.BattleResult;
                }

                return AutoRecordTrigger.None;
            }

            _resultHits = 0;
            return AutoRecordTrigger.None;
        }
    }

    /// <summary>同步分析一帧；仅供后台线程和离线自检调用。</summary>
    public AutoRecordDetection Analyze(CaptureFrame frame)
    {
        var watch = Stopwatch.StartNew();
        if (_engine is null)
        {
            return new AutoRecordDetection(false, false, string.Empty, string.Empty, 0);
        }

        var start = ReadRoi(frame, StartRoi, threshold: 0, maxWidth: 1400);
        var startText = Recognize(start);
        var confirm = IsConfirmFirst(startText);
        if (confirm)
        {
            return new AutoRecordDetection(true, false, startText, string.Empty, watch.ElapsedMilliseconds);
        }

        // 预览缩放后“战况”两个字常被 OCR 读错（例如“战 睨”），
        // 因此改用稳定版面特征：左上黄色斜幅 + 大块白色。OCR 只用于日志核对。
        var result = ReadRoi(frame, ResultRoi, threshold: 0, maxWidth: 1400);
        var resultText = Recognize(result);
        var colors = MeasureColors(frame, ResultRoi);
        var resultLayout = colors.YellowRatio >= 0.12 && colors.WhiteRatio >= 0.08;

        // 预览缩放/编码后 OCR 可能读不出“战况”，但结算标题的版面特征很稳定：
        // 左上黄色斜幅 + 大块白色底。颜色布局单独即可判定，OCR 只用于日志核对。
        var battleEnd = resultLayout;

        return new AutoRecordDetection(false, battleEnd, startText, resultText, watch.ElapsedMilliseconds);
    }

    private string Recognize(RoiFrame roi)
    {
        if (roi.Pixels.Length == 0)
        {
            return string.Empty;
        }

        try
        {
            using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(
                roi.Pixels.AsBuffer(),
                BitmapPixelFormat.Bgra8,
                roi.Width,
                roi.Height,
                BitmapAlphaMode.Premultiplied);
            var task = _engine!.RecognizeAsync(bitmap);
            var result = task.AsTask().ConfigureAwait(false).GetAwaiter().GetResult();
            var text = new StringBuilder();
            foreach (var line in result.Lines)
            {
                text.Append(line.Text);
            }

            return text.ToString();
        }
        catch (Exception ex)
        {
            CaptureLog.Write("auto-record OCR exception: " + ex.Message);
            return string.Empty;
        }
    }

    private static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch) || char.IsPunctuation(ch) || char.IsSymbol(ch))
            {
                continue;
            }

            builder.Append(ch);
        }

        return builder.ToString();
    }

    /// <summary>
    /// 低分辨率下“首发”的“发”可能被认成“菱”，因此只要同时认出
    /// “确/認 + 认 + 首”就认为命中开始按钮；ROI 只覆盖底部按钮，误报很低。
    /// </summary>
    private static bool IsConfirmFirst(string text)
    {
        var normalized = Normalize(text);
        var confirm = normalized.Contains('确') || normalized.Contains('確');
        var ren = normalized.Contains('认') || normalized.Contains('認');
        return normalized.Contains("确认首", StringComparison.Ordinal)
               || normalized.Contains("確認首", StringComparison.Ordinal)
               || (confirm && ren && normalized.Contains('首'));
    }

    private readonly record struct ColorStats(double YellowRatio, double WhiteRatio);

    private static ColorStats MeasureColors(
        CaptureFrame frame,
        (double X0, double Y0, double X1, double Y1) roi)
    {
        var x0 = Math.Clamp((int)(frame.Width * roi.X0), 0, frame.Width - 1);
        var y0 = Math.Clamp((int)(frame.Height * roi.Y0), 0, frame.Height - 1);
        var x1 = Math.Clamp((int)(frame.Width * roi.X1), x0 + 1, frame.Width);
        var y1 = Math.Clamp((int)(frame.Height * roi.Y1), y0 + 1, frame.Height);
        var total = (long)(x1 - x0) * (y1 - y0);
        if (total <= 0)
        {
            return default;
        }

        long yellow = 0;
        long white = 0;
        for (var y = y0; y < y1; y++)
        {
            var row = y * frame.Width * 4;
            for (var x = x0; x < x1; x++)
            {
                var i = row + x * 4;
                var b = frame.Pixels[i];
                var g = frame.Pixels[i + 1];
                var r = frame.Pixels[i + 2];
                if (r > 190 && g > 140 && b < 100 && r - b > 80)
                {
                    yellow++;
                }

                if (r > 225 && g > 225 && b > 215)
                {
                    white++;
                }
            }
        }

        return new ColorStats((double)yellow / total, (double)white / total);
    }

    private static RoiFrame ReadRoi(
        CaptureFrame frame,
        (double X0, double Y0, double X1, double Y1) roi,
        int threshold,
        int maxWidth)
    {
        var x0 = Math.Clamp((int)(frame.Width * roi.X0), 0, frame.Width - 1);
        var y0 = Math.Clamp((int)(frame.Height * roi.Y0), 0, frame.Height - 1);
        var x1 = Math.Clamp((int)(frame.Width * roi.X1), x0 + 1, frame.Width);
        var y1 = Math.Clamp((int)(frame.Height * roi.Y1), y0 + 1, frame.Height);
        var width = x1 - x0;
        var height = y1 - y0;
        var scale = Math.Clamp(maxWidth / Math.Max(1, width), 1, 3);
        var outWidth = width * scale;
        var outHeight = height * scale;
        var output = new byte[outWidth * outHeight * 4];

        for (var y = 0; y < height; y++)
        {
            var sourceRow = (y0 + y) * frame.Width * 4;
            for (var x = 0; x < width; x++)
            {
                var source = sourceRow + (x0 + x) * 4;
                var b = frame.Pixels[source];
                var g = frame.Pixels[source + 1];
                var r = frame.Pixels[source + 2];
                var a = frame.Pixels[source + 3];
                if (threshold > 0)
                {
                    var luma = (r * 299 + g * 587 + b * 114) / 1000;
                    var value = luma < threshold ? (byte)0 : (byte)255;
                    b = g = r = value;
                    a = 255;
                }

                for (var sy = 0; sy < scale; sy++)
                {
                    for (var sx = 0; sx < scale; sx++)
                    {
                        var target = (((y * scale + sy) * outWidth) + (x * scale + sx)) * 4;
                        output[target] = b;
                        output[target + 1] = g;
                        output[target + 2] = r;
                        output[target + 3] = a;
                    }
                }
            }
        }

        return new RoiFrame(output, outWidth, outHeight);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _running = false;
        _timer.Dispose();
    }

    private readonly record struct RoiFrame(byte[] Pixels, int Width, int Height);
}
