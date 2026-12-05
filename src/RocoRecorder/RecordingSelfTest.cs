using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using RocoRecorder.Capture;
using RocoRecorder.Interop;

namespace RocoRecorder;

/// <summary>
/// T3/T4 无交互录制自检：自建动画窗口 → 捕获 → Recorder 录制 N 秒 →
/// 停止并 remux → ffprobe/volumedetect 校验音视频流 → 写 JSON。
/// 用法：RocoRecorder.exe --rectest result.json 8 [hwnd|monitor] [audio:0|1]
/// </summary>
internal static class RecordingSelfTest
{
    public static async Task<int> RunAsync(string outputPath, int seconds, string? target, bool audio, int fps = 30,
        int targetHeight = 0)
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

        seconds = Math.Clamp(seconds, 3, 1800);
        fps = Math.Clamp(fps, 5, 240);
        Log($"rectest start seconds={seconds} target={target ?? "self"} audio={audio} fps={fps}");

        // 长录制验证期间阻止显示器休眠/屏保：休眠会让 GDI PrintWindow 挂起，造成“录像静止”假象。
        try
        {
            SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED);
        }
        catch
        {
            // ignored
        }

        var assetDir = Path.Combine(
            Path.GetFullPath(Path.GetDirectoryName(outputPath) ?? "."),
            "rectest-assets");
        Directory.CreateDirectory(assetDir);
        Log($"assetDir={assetDir}");

        var result = new Dictionary<string, object?>
        {
            ["ok"] = false,
            ["startedAt"] = DateTimeOffset.Now.ToString("O"),
            ["requestedSeconds"] = seconds,
            ["audioRequested"] = audio,
            ["targetHeight"] = targetHeight,
        };

        Window? window = null;
        WgcCapture? capture = null;
        Recorder? recorder = null;
        string? tonePath = null;
        var frames = 0;
        var firstFrameArrived = new ManualResetEventSlim(false);
        var recorderStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var recorderStartError = (string?)null;
        var startWatch = new Stopwatch();

        try
        {
            var title = $"RocoRecorder Rectest {DateTime.Now:HHmmss}";
            var label = new TextBlock
            {
                Text = "rectest",
                FontSize = 34,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            window = new Window
            {
                Title = title,
                Width = 640,
                Height = 480,
                Left = 160,
                Top = 140,
                Background = System.Windows.Media.Brushes.Black,
                Foreground = System.Windows.Media.Brushes.White,
                Content = label,
            };
            window.Show();

            var counter = 0;
            var ticker = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Background,
                (_, _) => label.Text = $"frame {++counter} {DateTime.Now:HHmmss.fff}",
                window.Dispatcher);
            ticker.Start();

            await Task.Delay(400);

            var hwnd = new WindowInteropHelper(window).Handle;
            var isMonitor = string.Equals(target, "monitor", StringComparison.OrdinalIgnoreCase);
            var isSelf = string.IsNullOrWhiteSpace(target) ||
                         string.Equals(target, "self", StringComparison.OrdinalIgnoreCase);
            if (!isSelf && !isMonitor)
            {
                var raw = target!.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? target[2..] : target;
                hwnd = new IntPtr(long.Parse(raw, NumberStyles.HexNumber));
            }

            result["target"] = isMonitor ? "primary-monitor" : "window";
            result["targetHwnd"] = $"0x{hwnd.ToInt64():X}";
            result["integrity"] = NativeMethods.GetIntegrityLevel();

            if (audio)
            {
                tonePath = Path.Combine(assetDir, "tone.wav");
                WriteToneWav(tonePath, 440, 1.0);
                if (PlaySound(tonePath, IntPtr.Zero, SND_FILENAME | SND_ASYNC | SND_LOOP | SND_NODEFAULT))
                {
                    result["testTone"] = "playing 440Hz";
                }
                else
                {
                    result["testTone"] = "PlaySound failed (audio may be silent)";
                    Log("PlaySound failed");
                }
            }

            capture = new WgcCapture();
            capture.Stopped += reason => Log("capture stopped: " + reason);
            capture.FrameArrived += frame =>
            {
                Interlocked.Increment(ref frames);
                var current = recorder;
                if (current is not null)
                {
                    current.WriteFrame(frame);
                    return;
                }

                if (!firstFrameArrived.IsSet)
                {
                    firstFrameArrived.Set();
                    var ffmpeg = Recorder.FindFfmpeg(null);
                    if (ffmpeg is null)
                    {
                        recorderStartError = "ffmpeg not found";
                        recorderStarted.TrySetResult(false);
                        return;
                    }

                    var rec = new Recorder();
                    recorder = rec;
                    // 预置触发帧，目标窗口静止时也不会卡在“等首帧”。
                    rec.WriteFrame(frame);
                    startWatch.Restart();
                    _ = Task.Run(() =>
                    {
                        try
                        {
                            rec.Start(assetDir, frame.Width, frame.Height, fps, ffmpeg, title, "RocoRecorder", Environment.ProcessId, audio,
                                gameName: null, convertToMp4: true, videoBitrateKbps: 8000, targetHeight: targetHeight);
                            Log($"recorder started in {startWatch.ElapsedMilliseconds}ms audio={rec.AudioEnabled}");
                            recorderStarted.TrySetResult(true);
                        }
                        catch (Exception ex)
                        {
                            Log("recorder start failed: " + ex);
                            recorderStartError = ex.Message;
                            recorderStarted.TrySetResult(false);
                        }
                    });
                }
            };

            var captureStart = Stopwatch.StartNew();
            if (isMonitor)
            {
                var screen = ScreenSource.Primary();
                if (screen is not null)
                {
                    capture.StartMonitor(screen.Handle, screen.Bounds);
                }
                else
                {
                    capture.StartMonitor();
                }
            }
            else
            {
                capture.Start(hwnd);
            }

            result["startupMs"] = captureStart.ElapsedMilliseconds;
            result["captureMode"] = capture.Mode;
            if (capture.FallbackReason is not null)
            {
                result["fallbackReason"] = capture.FallbackReason;
            }

            var gotFrame = await Task.Run(() => firstFrameArrived.Wait(TimeSpan.FromSeconds(8)));
            if (!gotFrame)
            {
                throw new InvalidOperationException("8 秒内未收到首帧");
            }

            var started = await Task.WhenAny(
                recorderStarted.Task,
                Task.Delay(TimeSpan.FromSeconds(20)));
            if (started != recorderStarted.Task || !recorderStarted.Task.Result)
            {
                throw new InvalidOperationException("录制启动失败：" + (recorderStartError ?? "超时"));
            }

            Log($"recording for {seconds}s, frames so far={frames}");
            var recordClock = Stopwatch.StartNew();
            var progressRunning = true;
            _ = Task.Run(async () =>
            {
                while (progressRunning)
                {
                    await Task.Delay(10000);
                    if (!progressRunning)
                    {
                        break;
                    }

                    var current = recorder;
                    Log($"progress t={recordClock.Elapsed.TotalSeconds:F0}s captured={frames} " +
                        $"written={current?.FramesWritten} dropped={current?.FramesDropped} " +
                        $"audioBytes={current?.AudioBytes}");
                }
            });

            while (recordClock.Elapsed < TimeSpan.FromSeconds(seconds))
            {
                await Task.Delay(250);
            }

            progressRunning = false;

            var rec = recorder;
            recorder = null;
            if (rec is null)
            {
                throw new InvalidOperationException("recorder lost");
            }

            var stopResult = await Task.Run(rec.Stop);
            result["durationSeconds"] = stopResult.DurationSeconds;
            result["frames"] = stopResult.Frames;
            result["droppedFrames"] = stopResult.Dropped;
            result["pacedFrames"] = stopResult.Paced;
            result["encoder"] = stopResult.Encoder;
            result["sizeBytes"] = stopResult.SizeBytes;
            result["audioEnabled"] = stopResult.AudioEnabled;
            result["audioBytes"] = stopResult.AudioBytes;
            result["audioError"] = stopResult.AudioError;
            result["mkvPath"] = stopResult.MkvPath;
            result["mp4Path"] = stopResult.Mp4Path;
            result["recorderError"] = stopResult.Error;
            Log($"stopped ok={stopResult.Ok} frames={stopResult.Frames} dropped={stopResult.Dropped} " +
                $"dup={stopResult.Paced} audio={stopResult.AudioEnabled} bytes={stopResult.AudioBytes} err={stopResult.Error}");

            ticker.Stop();

            var ffmpeg = Recorder.FindFfmpeg(null);
            var ffprobe = FindFfprobe(ffmpeg);
            result["ffprobe"] = ffprobe;
            var probe = ffprobe is null ? null : RunFfprobe(ffprobe, stopResult.Mp4Path);
            result["probe"] = probe;
            if (audio && ffmpeg is not null)
            {
                var volume = RunVolumeDetect(ffmpeg, stopResult.Mp4Path);
                result["meanVolumeDb"] = volume;
            }

            var videoOk = probe is not null && HasVideoStream(probe);
            var audioOk = !audio ||
                          (stopResult.AudioEnabled && probe is not null && HasAudioStream(probe) &&
                           stopResult.AudioBytes > 0);
            var durationOk = stopResult.DurationSeconds >= seconds - 2.5 &&
                             stopResult.DurationSeconds <= seconds + 4.0;
            var framesOk = stopResult.Frames >= seconds * 10L; // 允许 GDI 30fps/WGC 掉帧
            result["videoStreamOk"] = videoOk;
            result["audioStreamOk"] = audioOk;
            result["durationOk"] = durationOk;
            result["framesOk"] = framesOk;
            result["ok"] = stopResult.Ok && videoOk && audioOk && durationOk && framesOk;
            result["assetDirectory"] = assetDir;
        }
        catch (Exception ex)
        {
            result["error"] = ex.ToString();
            result["ok"] = false;
            Log("rectest exception: " + ex);
        }
        finally
        {
            if (audio)
            {
                try { PlaySound(null, IntPtr.Zero, 0); } catch { /* ignored */ }
            }

            // 异常路径也要把录制收尾，避免 ffmpeg 悬挂。
            var leftover = recorder;
            if (leftover is not null)
            {
                try { await Task.Run(leftover.Stop); } catch { /* ignored */ }
            }

            try { capture?.Dispose(); } catch { /* ignored */ }
            try { window?.Close(); } catch { /* ignored */ }
            try { if (tonePath is not null) File.Delete(tonePath); } catch { /* ignored */ }
            try { SetThreadExecutionState(ES_CONTINUOUS); } catch { /* ignored */ }
            result["elapsedMs"] = startWatch.ElapsedMilliseconds;
        }

        try
        {
            var directory = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(outputPath, JsonSerializer.Serialize(result,
                new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // 结果写不出时只影响诊断
        }

        Log($"rectest end, ok={result["ok"]}");
        return result["ok"] is true ? 0 : 1;
    }

    private static string? FindFfprobe(string? ffmpegPath) => Recorder.FindFfprobe(ffmpegPath);

    private static JsonElement? RunFfprobe(string ffprobe, string file)
    {
        try
        {
            var psi = new ProcessStartInfo(ffprobe,
                $"-v error -show_entries stream=index,codec_type,codec_name,width,height,sample_rate,channels," +
                $"r_frame_rate,avg_frame_rate,duration -show_entries format=duration,size,bit_rate -of json \"{file}\"")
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
            return string.IsNullOrWhiteSpace(output) ? null : JsonSerializer.Deserialize<JsonElement>(output);
        }
        catch
        {
            return null;
        }
    }

    private static bool HasVideoStream(JsonElement? probe) =>
        probe is { ValueKind: JsonValueKind.Object } element &&
        element.TryGetProperty("streams", out var streams) &&
        streams.ValueKind == JsonValueKind.Array &&
        streams.EnumerateArray().Any(s =>
            s.TryGetProperty("codec_type", out var type) && type.GetString() == "video");

    private static bool HasAudioStream(JsonElement? probe) =>
        probe is { ValueKind: JsonValueKind.Object } element &&
        element.TryGetProperty("streams", out var streams) &&
        streams.ValueKind == JsonValueKind.Array &&
        streams.EnumerateArray().Any(s =>
            s.TryGetProperty("codec_type", out var type) && type.GetString() == "audio" &&
            s.TryGetProperty("codec_name", out var codec) && codec.GetString() == "aac");

    private static double? RunVolumeDetect(string ffmpeg, string file)
    {
        try
        {
            var psi = new ProcessStartInfo(ffmpeg,
                $"-hide_banner -i \"{file}\" -map 0:a:0 -af volumedetect -f null -")
            {
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var process = Process.Start(psi);
            if (process is null)
            {
                return null;
            }

            var text = process.StandardError.ReadToEnd();
            process.WaitForExit(60000);
            var match = System.Text.RegularExpressions.Regex.Match(text, @"mean_volume:\s*(-?[\d.]+)\s*dB");
            return match.Success && double.TryParse(match.Groups[1].Value, NumberStyles.Float,
                CultureInfo.InvariantCulture, out var db)
                ? db
                : null;
        }
        catch
        {
            return null;
        }
    }

    private static void WriteToneWav(string path, double frequency, double seconds)
    {
        const int sampleRate = 48000;
        const short channels = 2;
        const short bits = 16;
        var sampleCount = (int)(sampleRate * seconds);
        var dataSize = sampleCount * channels * 2;
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream, Encoding.ASCII);
        writer.Write("RIFF"u8.ToArray());
        writer.Write(36 + dataSize);
        writer.Write("WAVE"u8.ToArray());
        writer.Write("fmt "u8.ToArray());
        writer.Write(16);
        writer.Write((short)1);
        writer.Write(channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channels * 2);
        writer.Write((short)(channels * 2));
        writer.Write(bits);
        writer.Write("data"u8.ToArray());
        writer.Write(dataSize);
        for (var i = 0; i < sampleCount; i++)
        {
            var value = (short)(Math.Sin(2 * Math.PI * frequency * i / sampleRate) * 0.25 * short.MaxValue);
            writer.Write(value);
            writer.Write(value);
        }
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool PlaySound(string? sound, IntPtr module, uint flags);

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    private const uint ES_CONTINUOUS = 0x80000000;
    private const uint ES_SYSTEM_REQUIRED = 0x00000001;
    private const uint ES_DISPLAY_REQUIRED = 0x00000002;

    private const uint SND_ASYNC = 0x0001;
    private const uint SND_NODEFAULT = 0x0002;
    private const uint SND_LOOP = 0x0008;
    private const uint SND_FILENAME = 0x00020000;
}
