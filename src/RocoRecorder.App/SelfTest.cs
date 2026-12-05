using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using RocoRecorder.Capture;
using RocoRecorder.Interop;

namespace RocoRecorder;

/// <summary>
/// 无交互自检：枚举窗口 → 自建窗口 → WGC 捕获 → 首帧校验 → 写 JSON 结果并退出。
/// 用于 T2 的自动化验证，不依赖人工观察。
/// </summary>
internal static class SelfTest
{
    public static async Task<int> RunAsync(string outputPath, string? targetHwnd = null)
    {
        var logPath = outputPath + ".log";
        void Log(string message)
        {
            try
            {
                File.AppendAllText(logPath, $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
            catch
            {
                // ignored
            }
        }

        Log("selftest start");
        var stopwatch = Stopwatch.StartNew();
        var result = new Dictionary<string, object?>
        {
            ["ok"] = false,
            ["startedAt"] = DateTimeOffset.Now.ToString("O"),
            ["wgcSupported"] = false
        };

        Window? window = null;
        WgcCapture? capture = null;
        var frames = new List<CaptureFrame>();
        var frameLock = new object();

        try
        {
            result["wgcSupported"] = WgcCapture.IsSupported;
            if (!WgcCapture.IsSupported)
            {
                throw new InvalidOperationException("Windows.Graphics.Capture 不受支持");
            }

            var windows = WindowEnumerator.List();
            Log($"windows={windows.Count}");
            result["windowCount"] = windows.Count;
            result["windowsSample"] = windows.Take(6).Select(w => w.Display).ToArray();

            var title = $"RocoRecorder SelfTest {DateTime.Now:HHmmss}";
            var label = new TextBlock
            {
                Text = "selftest",
                FontSize = 34,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            window = new Window
            {
                Title = title,
                Width = 640,
                Height = 480,
                Left = 120,
                Top = 120,
                Background = System.Windows.Media.Brushes.Black,
                Foreground = System.Windows.Media.Brushes.White,
                Content = label
            };
            window.Show();

            var counter = 0;
            var ticker = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Background,
                (_, _) => label.Text = $"frame {++counter}", window.Dispatcher);
            ticker.Start();

            await Task.Delay(400);

            var hwnd = new WindowInteropHelper(window).Handle;
            var isMonitor = string.Equals(targetHwnd, "monitor", StringComparison.OrdinalIgnoreCase);
            result["target"] = isMonitor ? "primary-monitor" : "window";
            if (!string.IsNullOrWhiteSpace(targetHwnd) && !isMonitor)
            {
                var raw = targetHwnd.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? targetHwnd[2..] : targetHwnd;
                hwnd = new IntPtr(long.Parse(raw, System.Globalization.NumberStyles.HexNumber));
                result["targetHwnd"] = $"0x{hwnd.ToInt64():X}";
            }

            result["selfHandle"] = $"0x{hwnd.ToInt64():X}";

            capture = new WgcCapture();
            capture.FrameArrived += frame =>
            {
                lock (frameLock)
                {
                    frames.Add(frame);
                }
            };

            Log($"window shown, hwnd=0x{hwnd.ToInt64():X}, calling capture.Start");
            result["wgcProbe"] = WgcProbe.Run(hwnd);
            var startWatch = Stopwatch.StartNew();
            if (isMonitor)
            {
                capture.StartMonitor();
            }
            else
            {
                capture.Start(hwnd);
            }
            result["startupMs"] = startWatch.ElapsedMilliseconds;
            result["integrity"] = NativeMethods.GetIntegrityLevel();
            result["captureMode"] = capture.Mode;
            if (capture.FallbackReason is not null)
            {
                result["fallbackReason"] = capture.FallbackReason;
            }

            Log($"capture.Start returned in {startWatch.ElapsedMilliseconds}ms mode={capture.Mode} integrity={result["integrity"]}");

            var waitDeadline = DateTime.UtcNow.AddSeconds(6);
            while (DateTime.UtcNow < waitDeadline)
            {
                lock (frameLock)
                {
                    if (frames.Count > 0)
                    {
                        break;
                    }
                }

                await Task.Delay(50);
            }

            await Task.Delay(1200);
            ticker.Stop();

            int captured;
            CaptureFrame? first = null;
            lock (frameLock)
            {
                captured = frames.Count;
                if (frames.Count > 0)
                {
                    first = frames[0];
                }
            }

            Log($"frames captured={captured}");
            result["frames"] = captured;
            result["elapsedMs"] = stopwatch.ElapsedMilliseconds;
            if (first is not null)
            {
                result["width"] = first.Width;
                result["height"] = first.Height;
                result["pixelBytes"] = first.Pixels.Length;
                result["nonZeroPixels"] = first.Pixels.Any(b => b != 0);
                result["ok"] = captured > 0 && first.Width > 0 && first.Height > 0;
            }
        }
        catch (Exception ex)
        {
            result["error"] = ex.ToString();
            result["ok"] = false;
        }
        finally
        {
            try { capture?.Dispose(); } catch { /* ignored */ }
            try { window?.Close(); } catch { /* ignored */ }
        }

        try
        {
            var directory = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(outputPath, JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // 结果写不出时只影响诊断
        }

        Log($"selftest end, ok={result["ok"]}");
        return result["ok"] is true ? 0 : 1;
    }
}
