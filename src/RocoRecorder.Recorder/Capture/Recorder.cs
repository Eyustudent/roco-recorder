using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;

namespace RocoRecorder.Capture;

public sealed record RecorderResult(
    bool Ok,
    string? Error,
    string MkvPath,
    string Mp4Path,
    string SidecarPath,
    long Frames,
    long Dropped,
    long Paced,
    double DurationSeconds,
    string Encoder,
    string Sha256,
    long SizeBytes,
    bool AudioEnabled,
    long AudioBytes,
    string? AudioError);

/// <summary>
/// T3/T4：把捕获帧经 ffmpeg 编码写入 MKV（崩溃安全），停止后 remux 成 MP4，
/// 并生成 capture@1 sidecar。系统声音经 WASAPI loopback 采集后，
/// 通过第二路命名管道以 s16le 原始 PCM 送入同一个 ffmpeg，实时混入 MKV。
/// </summary>
public sealed class Recorder : IDisposable
{
    public const string ToolVersion = "0.1.0";

    private Process? _ffmpeg;
    private Stream? _stdin;
    private byte[]? _latestFrame;
    private long _latestFrameTicks;
    private readonly object _frameLock = new();
    private long _videoStartQpc100;
    private long _stopAtTicks = long.MaxValue;
    private Thread? _writer;
    private WasapiLoopbackCapture? _audio;
    private TcpListener? _audioListener;
    private TcpClient? _audioClient;
    private Stream? _audioPipe;
    private BlockingCollection<AudioChunk>? _audioQueue;
    private Thread? _audioWriter;
    private AudioFormatInfo? _audioFormat;
    private int _audioSampleRate;
    private bool _audioEnabled;
    private long _audioBytes;
    private long _audioDropped;
    private string? _audioError;
    private string _audioPipeName = string.Empty;
    private int _width;
    private int _height;
    private int _fps;
    private long _written;
    private long _dropped;
    private long _duplicated;
    private DateTime _startedAt;
    private volatile bool _stopping;
    private bool _disposed;
    private string _mkv = string.Empty;
    private string _mp4 = string.Empty;
    private string _encoder = string.Empty;
    private int _videoBitrateKbps = 8000;
    private int _targetHeight;
    private bool _convertToMp4 = true;
    private string _sourceTitle = string.Empty;
    private string _sourceProcess = string.Empty;
    private int _sourcePid;
    private string _ffmpegError = string.Empty;

    private readonly record struct AudioChunk(byte[] Data, long Qpc100);

    public bool IsRecording => _writer is not null && !_stopping;

    public string Encoder => _encoder;

    public bool AudioEnabled => _audioEnabled;

    public string AudioDescription => _audioEnabled
        ? $"WASAPI {_audioSampleRate}Hz → 48kHz s16 立体声"
        : "未启用系统声音";

    public long FramesWritten => Interlocked.Read(ref _written);

    public long FramesDropped => Interlocked.Read(ref _dropped);

    public long AudioBytes => Interlocked.Read(ref _audioBytes);

    public string LastError { get; private set; } = string.Empty;

    /// <summary>查找 ffprobe：优先 ffmpeg 同目录，其次程序目录、PATH。</summary>
    public static string? FindFfprobe(string? ffmpegPath = null)
    {
        if (!string.IsNullOrEmpty(ffmpegPath))
        {
            var dir = Path.GetDirectoryName(ffmpegPath);
            if (!string.IsNullOrEmpty(dir))
            {
                var candidate = Path.Combine(dir, "ffprobe.exe");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        foreach (var candidate in new[]
                 {
                     Path.Combine(AppContext.BaseDirectory, "tools", "ffprobe.exe"),
                     Path.Combine(AppContext.BaseDirectory, "ffprobe.exe"),
                 })
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        try
        {
            using var probe = Process.Start(new ProcessStartInfo("ffprobe", "-version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (probe is not null)
            {
                probe.StandardOutput.ReadToEnd();
                probe.StandardError.ReadToEnd();
                probe.WaitForExit(3000);
                if (probe.ExitCode == 0)
                {
                    return "ffprobe";
                }
            }
        }
        catch
        {
            // ignored
        }

        return null;
    }

    /// <summary>按“配置路径 → 程序目录 tools → PATH → WinGet 包”的顺序找 ffmpeg。</summary>
    public static string? FindFfmpeg(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var expanded = Environment.ExpandEnvironmentVariables(configured);
            if (File.Exists(expanded))
            {
                return expanded;
            }
        }

        foreach (var candidate in new[]
                 {
                     Path.Combine(AppContext.BaseDirectory, "tools", "ffmpeg.exe"),
                     Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe"),
                 })
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        try
        {
            using var probe = Process.Start(new ProcessStartInfo("ffmpeg", "-version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (probe is not null && probe.WaitForExit(3000) && probe.ExitCode == 0)
            {
                return "ffmpeg";
            }
        }
        catch
        {
            // PATH 里没有，继续找 WinGet
        }

        var wingetRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WinGet", "Packages");
        try
        {
            if (Directory.Exists(wingetRoot))
            {
                foreach (var dir in Directory.EnumerateDirectories(wingetRoot, "*FFmpeg*"))
                {
                    var found = Directory.EnumerateFiles(dir, "ffmpeg.exe", SearchOption.AllDirectories)
                        .FirstOrDefault();
                    if (found is not null)
                    {
                        return found;
                    }
                }
            }
        }
        catch
        {
            // 忽略：最终返回 null 由调用方给出提示
        }

        return null;
    }

    /// <summary>探测可用的 H.264 编码器，优先硬件编码。</summary>
    public static string PickEncoder(string ffmpeg, out string? probeError)
    {
        probeError = null;
        string text = string.Empty;
        try
        {
            using var probe = Process.Start(new ProcessStartInfo(ffmpeg, "-hide_banner -encoders")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (probe is not null)
            {
                text = probe.StandardOutput.ReadToEnd();
                probe.WaitForExit(8000);
            }
        }
        catch (Exception ex)
        {
            probeError = ex.Message;
        }

        foreach (var candidate in new[] { "h264_nvenc", "h264_qsv", "h264_amf", "libx264", "mpeg4" })
        {
            if (text.Contains(candidate, StringComparison.Ordinal))
            {
                return candidate;
            }
        }

        return "libx264";
    }

    private static string EncoderArgs(string encoder, int bitrateKbps)
    {
        var rate = Math.Clamp(bitrateKbps, 500, 100_000);
        return encoder switch
        {
            "h264_nvenc" => $"-c:v h264_nvenc -preset p5 -tune hq -rc vbr -b:v {rate}k -maxrate {rate}k -bufsize {rate * 2}k -pix_fmt yuv420p",
            "h264_qsv" => $"-c:v h264_qsv -b:v {rate}k -maxrate {rate}k -pix_fmt nv12",
            "h264_amf" => $"-c:v h264_amf -quality balanced -rc cbr -b:v {rate}k -pix_fmt yuv420p",
            "libx264" => $"-c:v libx264 -preset veryfast -b:v {rate}k -maxrate {rate}k -bufsize {rate * 2}k -pix_fmt yuv420p",
            _ => $"-c:v mpeg4 -b:v {rate}k -pix_fmt yuv420p",
        };
    }

    public void Start(
        string outputDirectory,
        int width,
        int height,
        int fps,
        string ffmpegPath,
        string sourceTitle,
        string sourceProcess,
        int sourcePid,
        bool captureAudio = true,
        string? gameName = null,
        bool convertToMp4 = true,
        int videoBitrateKbps = 8000,
        int targetHeight = 0)
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(Recorder));
        }

        if (_writer is not null)
        {
            throw new InvalidOperationException("recorder already running");
        }

        if (width <= 0 || height <= 0)
        {
            throw new ArgumentException("capture size is empty");
        }

        Directory.CreateDirectory(outputDirectory);
        _width = width;
        _height = height;
        _fps = Math.Clamp(fps, 5, 240);
        _sourceTitle = sourceTitle;
        _sourceProcess = sourceProcess;
        _sourcePid = sourcePid;
        _encoder = PickEncoder(ffmpegPath, out var probeError);
        if (!string.IsNullOrEmpty(probeError))
        {
            LastError = "encoder probe: " + probeError;
        }

        _convertToMp4 = convertToMp4;
        _videoBitrateKbps = Math.Clamp(videoBitrateKbps, 500, 100_000);
        _targetHeight = targetHeight > 0 ? Math.Clamp(targetHeight, 240, 4320) : 0;
        var (mkv, mp4) = Naming.CreatePaths(outputDirectory, gameName ?? sourceTitle);
        _mkv = mkv;
        _mp4 = mp4;
        CaptureLog.Write($"output files: {_mkv} → {_mp4} (convert={_convertToMp4})");

        if (captureAudio)
        {
            TryStartAudio();
        }

        var withAudio = _audioEnabled;

        // 关键顺序：ffmpeg 要读到 stdin 上的第一帧视频才会去打开第二路音频输入，
        // 所以视频写线程必须在等待音频连接之前就就绪，否则两边互等。
        _writer = new Thread(WriterLoop)
        {
            IsBackground = true,
            Name = "RocoRecorder.VideoWriter",
        };
        _writer.Start();

        StartFfmpeg(ffmpegPath, withAudio);
        if (withAudio && !WaitForAudioPipe())
        {
            // 音频连接没建立（ffmpeg 启动失败/参数不支持）：降级为纯视频重来一次。
            var reason = string.IsNullOrEmpty(_ffmpegError) ? "音频连接超时" : _ffmpegError;
            CaptureLog.Write($"audio connect failed ({reason}); retrying video-only");
            _audioError = "音频接入失败，已降级为纯视频：" + reason;
            KillFfmpeg();
            StopAudio();
            _audioEnabled = false;
            StartFfmpeg(ffmpegPath, false);
        }
        else if (withAudio)
        {
            StartAudioWriter();
        }

        _startedAt = DateTime.Now;
        CaptureLog.Write($"recorder start {_mkv} encoder={_encoder} {_width}x{_height}@{_fps} " +
                         $"audio={(_audioEnabled ? _audioFormat?.SampleRate + "Hz" : "off")}");
    }

    private void StartFfmpeg(string ffmpegPath, bool withAudio)
    {
        _ffmpegError = string.Empty;
        var args =
            $"-y -hide_banner -loglevel error " +
            $"-f rawvideo -pix_fmt bgra -video_size {_width}x{_height} -framerate {_fps} -i pipe:0 ";

        if (withAudio)
        {
            // 第二路输入：WASAPI loopback 已转换好的 16bit 立体声 PCM。
            // 两路输入都不打 wallclock 时间戳：视频从 stdin 读到即播，音频按采样数计时，
            // 两路都从 0 开始，muxer 才能正常交错。漂移由 aresample async 吸收。
            // 注意：ffmpeg 9.x 的 -thread_queue_size 是 muxer 选项，放到输入前会报
            // "cannot be applied to input url ... Invalid argument"，这里不要加。
            args +=
                $"-f s16le -ar {_audioFormat!.SampleRate} -ac 2 " +
                $"-i \"{_audioPipeName}\" ";
            args += "-map 0:v:0 -map 1:a:0 ";
        }
        else
        {
            args += "-map 0:v:0 -an ";
        }

        args += EncoderArgs(_encoder, _videoBitrateKbps);
        // 分辨率限制：只缩小不放大，宽度按比例取偶数（scale=-2）。
        if (_targetHeight > 0 && _targetHeight < _height)
        {
            args += $" -vf scale=-2:{_targetHeight}:flags=lanczos";
        }

        if (withAudio)
        {
            args += " -c:a aac -b:a 192k -ar 48000 -af aresample=async=1:first_pts=0";
        }

        args += $" -f matroska -flush_packets 1 \"{_mkv}\"";

        var psi = new ProcessStartInfo(ffmpegPath, args)
        {
            RedirectStandardInput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        _ffmpeg = new Process { StartInfo = psi };
        _ffmpeg.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data))
            {
                _ffmpegError = e.Data!;
            }
        };
        _ffmpeg.Start();
        _ffmpeg.BeginErrorReadLine();
        _stdin = _ffmpeg.StandardInput.BaseStream;
        CaptureLog.Write("ffmpeg args: " + args);
    }

    private void TryStartAudio()
    {
        try
        {
            _audioQueue = new BlockingCollection<AudioChunk>(boundedCapacity: 600);
            _audio = new WasapiLoopbackCapture();
            _audio.DataChunk += OnAudioData;
            _audioFormat = _audio.Start();
            _audioSampleRate = _audioFormat.SampleRate;

            _audioListener = new TcpListener(IPAddress.Loopback, 0);
            _audioListener.Start();
            var port = ((IPEndPoint)_audioListener.LocalEndpoint).Port;
            _audioPipeName = $"tcp://127.0.0.1:{port}";
            _audioEnabled = true;
            CaptureLog.Write($"audio endpoint ready: {_audioPipeName}");
        }
        catch (Exception ex)
        {
            _audioError = "系统声音不可用：" + ex.Message;
            CaptureLog.Write("audio start failed: " + ex);
            _audioEnabled = false;
            try { _audio?.Dispose(); } catch { /* ignored */ }
            _audio = null;
            _audioFormat = null;
            _audioQueue = null;
        }
    }

    private void OnAudioData(byte[] data, long qpc100)
    {
        var queue = _audioQueue;
        if (queue is null || _stopping)
        {
            return;
        }

        if (!queue.TryAdd(new AudioChunk(data, qpc100)))
        {
            Interlocked.Increment(ref _audioDropped);
        }
    }

    private bool WaitForAudioPipe()
    {
        var listener = _audioListener;
        if (listener is null)
        {
            return false;
        }

        try
        {
            var accept = listener.AcceptTcpClientAsync();
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (DateTime.UtcNow < deadline)
            {
                if (accept.Wait(100))
                {
                    var client = accept.Result;
                    client.NoDelay = true;
                    _audioClient = client;
                    _audioPipe = client.GetStream();
                    return true;
                }

                if (_ffmpeg is null || _ffmpeg.HasExited)
                {
                    return false;
                }
            }

            return false;
        }
        catch (Exception ex)
        {
            CaptureLog.Write("audio connect failed: " + ex.Message);
            return false;
        }
    }

    private void StartAudioWriter()
    {
        _audioWriter = new Thread(AudioWriterLoop)
        {
            IsBackground = true,
            Name = "RocoRecorder.AudioWriter",
        };
        _audioWriter.Start();
    }

    private void AudioWriterLoop()
    {
        try
        {
            // 音频采集比视频首帧早开始几百毫秒。等视频写线程确定起点后，只写起点之后的
            // 采样，并把跨越起点的那一块裁掉前导采样，让音轨和视频从同一墙钟时刻开始。
            var waited = 0;
            while (Interlocked.Read(ref _videoStartQpc100) == 0)
            {
                if (_stopping || waited > 20000)
                {
                    return;
                }

                Thread.Sleep(5);
                waited += 5;
            }

            var startQpc = Interlocked.Read(ref _videoStartQpc100);
            var rate = Math.Max(8000, _audioSampleRate);
            var skipped = 0;
            var first = true;
            long firstChunkQpc = 0;

            foreach (var chunk in _audioQueue!.GetConsumingEnumerable())
            {
                var pipe = _audioPipe;
                if (pipe is null)
                {
                    break;
                }

                var data = chunk.Data;
                var chunkQpc = chunk.Qpc100;
                if (first)
                {
                    first = false;
                    firstChunkQpc = chunkQpc;
                }
                var chunkFrames = data.Length / 4L;
                var chunkDuration100 = chunkFrames * 10_000_000L / rate;

                if (chunkQpc + chunkDuration100 <= startQpc)
                {
                    skipped++;
                    continue;
                }

                if (chunkQpc < startQpc)
                {
                    var lead100 = startQpc - chunkQpc;
                    var leadFrames = (int)(lead100 * rate / 10_000_000L);
                    var leadBytes = leadFrames * 4;
                    if (leadBytes >= data.Length)
                    {
                        skipped++;
                        continue;
                    }

                    if (leadBytes > 0)
                    {
                        data = data.AsSpan(leadBytes).ToArray();
                    }
                }

                pipe.Write(data, 0, data.Length);
                Interlocked.Add(ref _audioBytes, data.Length);
            }

            if (skipped > 0)
            {
                CaptureLog.Write($"audio pre-start chunks skipped: {skipped}");
            }

            CaptureLog.Write($"audio align: first chunk {(firstChunkQpc - startQpc) / 10000.0:F1}ms vs video start, skipped={skipped}");

            try { _audioPipe?.Flush(); } catch { /* ignored */ }
        }
        catch (Exception ex)
        {
            _audioError = "音频写入失败：" + ex.Message;
            CaptureLog.Write("audio writer: " + ex.Message);
        }
    }

    private void StopAudio()
    {
        try { _audio?.Stop(); } catch { /* ignored */ }

        if (_audio is not null)
        {
            CaptureLog.Write(
                $"audio stop: emitted={_audio.EmittedFrames} bytes={Interlocked.Read(ref _audioBytes)}");
        }

        var queue = _audioQueue;
        if (queue is not null)
        {
            try { queue.CompleteAdding(); } catch { /* ignored */ }
        }

        var writer = _audioWriter;
        if (writer is not null && !writer.Join(3000))
        {
            // 写入阻塞时关闭管道让写线程退出。
            try { _audioPipe?.Dispose(); } catch { /* ignored */ }
            writer.Join(1000);
        }

        try { _audioPipe?.Dispose(); } catch { /* ignored */ }
        try { _audioClient?.Dispose(); } catch { /* ignored */ }
        try { _audioListener?.Stop(); } catch { /* ignored */ }
        try { _audio?.Dispose(); } catch { /* ignored */ }
        _audio = null;
        _audioPipe = null;
        _audioClient = null;
        _audioListener = null;
        _audioQueue = null;
        _audioWriter = null;
        _audioFormat = null;
        _audioPipeName = string.Empty;
    }

    private void KillFfmpeg()
    {
        var ffmpeg = _ffmpeg;
        _ffmpeg = null;
        try { _stdin?.Dispose(); } catch { /* ignored */ }
        _stdin = null;
        if (ffmpeg is null)
        {
            return;
        }

        try
        {
            if (!ffmpeg.HasExited)
            {
                ffmpeg.Kill(entireProcessTree: true);
            }

            ffmpeg.WaitForExit(3000);
        }
        catch
        {
            // ignored
        }
        finally
        {
            ffmpeg.Dispose();
        }
    }

    public void WriteFrame(CaptureFrame frame)
    {
        if (_stopping)
        {
            return;
        }

        // 允许在 Start 之前预置一帧：目标窗口静止时 WGC 不会再有新帧，
        // 调用方把“触发开始录制的那一帧”先塞进来，写线程才不会卡在等首帧。
        var running = _writer is not null;

        // 只保留“最新一帧”，真正的出帧节奏由 WriterLoop 按墙钟驱动：采集端快于 fps
        // 时旧帧被覆盖（记 dropped），慢于 fps 时写线程重复上一帧（记 duplicated）。
        // 这样视频时间轴始终等于墙钟，不会因目标窗口帧率低于录制 fps 而被压缩。
        lock (_frameLock)
        {
            if (_latestFrame is not null && running)
            {
                Interlocked.Increment(ref _dropped);
            }

            _latestFrame = frame.Pixels;
            _latestFrameTicks = Stopwatch.GetTimestamp();
        }
    }

    private void WriterLoop()
    {
        try
        {
            var stdin = WaitForStdin();
            if (stdin is null)
            {
                return;
            }

            // 等到第一帧到达再确定时间轴起点。
            byte[]? current = null;
            var waitStart = Stopwatch.GetTimestamp();
            while (true)
            {
                lock (_frameLock)
                {
                    current = _latestFrame;
                }

                if (current is not null || _stopping)
                {
                    break;
                }

                if ((Stopwatch.GetTimestamp() - waitStart) > 5 * Stopwatch.Frequency)
                {
                    LastError = "no frame arrived within 5s";
                    return;
                }

                Thread.Sleep(1);
            }

            if (current is null)
            {
                return;
            }

            var startTicks = Stopwatch.GetTimestamp();
            Interlocked.Exchange(ref _videoStartQpc100, Qpc100(startTicks));
            _ = _latestFrameTicks;

            long index = 0;
            while (true)
            {
                if (Stopwatch.GetTimestamp() >= Volatile.Read(ref _stopAtTicks))
                {
                    break;
                }

                var elapsed = (Stopwatch.GetTimestamp() - startTicks) / (double)Stopwatch.Frequency;
                var due = index / (double)_fps;
                if (elapsed < due)
                {
                    Thread.Sleep(1);
                    continue;
                }

                byte[]? next;
                lock (_frameLock)
                {
                    next = _latestFrame;
                }

                if (next is null || ReferenceEquals(next, current))
                {
                    Interlocked.Increment(ref _duplicated);
                }
                else
                {
                    current = next;
                }

                if (!WriteFrameToStdin(current))
                {
                    return;
                }

                index++;
            }
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
        }
        finally
        {
            try
            {
                _stdin?.Flush();
            }
            catch
            {
                // ignored
            }
        }
    }

    private static long Qpc100(long ticks) =>
        (long)(ticks * 10_000_000.0 / Stopwatch.Frequency);

    private bool WriteFrameToStdin(byte[] buffer)
    {
        for (var attempt = 0; ; attempt++)
        {
            var stdin = WaitForStdin();
            if (stdin is null)
            {
                return false;
            }

            try
            {
                stdin.Write(buffer, 0, buffer.Length);
                Interlocked.Increment(ref _written);
                return true;
            }
            catch (Exception ex) when (attempt < 199)
            {
                if (_stopping)
                {
                    return false;
                }

                // 降级重开 ffmpeg 时旧 stdin 被关掉，等新管道接上再重写这一帧。
                CaptureLog.Write("video write retry: " + ex.Message);
                Thread.Sleep(5);
            }
        }
    }

    private Stream? WaitForStdin()
    {
        // 音频管道握手期间视频帧已在队列里，等 StartFfmpeg 把 stdin 接上；
        // 降级重开 ffmpeg 时 _stdin 会短暂为 null，不能因此退出写线程。
        for (var i = 0; i < 6000; i++)
        {
            var stdin = _stdin;
            if (stdin is not null)
            {
                return stdin;
            }

            if (_stopping)
            {
                return null;
            }

            Thread.Sleep(5);
        }

        return null;
    }

    public RecorderResult Stop()
    {
        var writer = _writer;
        if (writer is null)
        {
            return new RecorderResult(false, "not recording", string.Empty, string.Empty, string.Empty,
                0, 0, 0, 0, string.Empty, string.Empty, 0, false, 0, null);
        }

        _stopping = true;
        Interlocked.Exchange(ref _stopAtTicks, Stopwatch.GetTimestamp());

        // 先停音频（音频写线程随队列 CompleteAdding 退出），视频写线程按 stopAtTicks 收尾。
        StopAudio();
        if (!writer.Join(5000))
        {
            LastError = "writer thread did not finish in 5s";
        }

        try
        {
            _stdin?.Dispose();
        }
        catch
        {
            // ignored
        }

        var ffmpeg = _ffmpeg;
        if (ffmpeg is not null)
        {
            if (!ffmpeg.WaitForExit(15000))
            {
                try { ffmpeg.Kill(entireProcessTree: true); } catch { /* ignored */ }
            }
        }

        _writer = null;
        _stdin = null;
        _ffmpeg = null;

        var duration = (DateTime.Now - _startedAt).TotalSeconds;
        var mkvExists = File.Exists(_mkv);
        var frames = Interlocked.Read(ref _written);
        var dropped = Interlocked.Read(ref _dropped);
        var duplicated = Interlocked.Read(ref _duplicated);

        var remuxError = _convertToMp4 ? RemuxToMp4() : null;
        var mp4Exists = File.Exists(_mp4) && new FileInfo(_mp4).Length > 0;

        // T8：停止后快速校验；失败则把损坏文件移到 recover/，并保留 MKV。
        if (mp4Exists && remuxError is null)
        {
            var check = MediaProbe.Check(_mp4);
            if (!check.Ok)
            {
                remuxError = "录制文件校验失败：" + (check.Error ?? "无法解析");
                CaptureLog.Write("media check failed: " + remuxError);
                try
                {
                    var quarantine = Path.Combine(Path.GetDirectoryName(_mp4)!, "recover");
                    Directory.CreateDirectory(quarantine);
                    File.Move(_mp4, Path.Combine(quarantine, Path.GetFileName(_mp4)), overwrite: true);
                    mp4Exists = false;
                }
                catch (Exception ex)
                {
                    CaptureLog.Write("move bad mp4 failed: " + ex.Message);
                }
            }
            else
            {
                CaptureLog.Write($"media check ok: duration={check.DurationSeconds:F2}s audio={check.HasAudio}");
            }
        }

        // 转封装成功后才删除源 MKV：失败时保留 MKV 供人工回退恢复。
        if (mp4Exists && remuxError is null && mkvExists)
        {
            try
            {
                File.Delete(_mkv);
                CaptureLog.Write("mkv removed after remux: " + _mkv);
            }
            catch (Exception ex)
            {
                CaptureLog.Write("mkv delete failed: " + ex.Message);
            }
        }

        var ok = (mp4Exists || mkvExists) && frames > 0 && remuxError is null;
        var kept = mp4Exists ? _mp4 : (mkvExists ? _mkv : string.Empty);
        var sha256 = kept.Length > 0 ? ComputeSha256(kept) : string.Empty;

        var result = new RecorderResult(
            ok,
            remuxError ?? LastError,
            _mkv,
            mp4Exists ? _mp4 : string.Empty,
            string.Empty,
            frames,
            dropped,
            duplicated,
            duration,
            _encoder,
            sha256,
            mp4Exists ? new FileInfo(_mp4).Length : (mkvExists ? new FileInfo(_mkv).Length : 0),
            _audioEnabled,
            Interlocked.Read(ref _audioBytes),
            _audioError);

        CaptureLog.Write($"recorder stop ok={ok} frames={frames} dropped={dropped} dup={duplicated} " +
                         $"dur={duration:F1}s mp4={mp4Exists} audio={_audioEnabled} " +
                         $"audioBytes={result.AudioBytes} sha256={Truncate(sha256)} err={result.Error}");
        return result;
    }

    private static string Truncate(string value) => value.Length <= 16 ? value : value[..16] + "…";

    private static string ComputeSha256(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var sha = System.Security.Cryptography.SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
        }
        catch (Exception ex)
        {
            CaptureLog.Write("sha256 failed: " + ex.Message);
            return string.Empty;
        }
    }

    private string? RemuxToMp4()
    {
        if (!File.Exists(_mkv))
        {
            return "mkv not found: " + _mkv;
        }

        try
        {
            var psi = new ProcessStartInfo(FindFfmpeg(null) ?? "ffmpeg",
                $"-y -hide_banner -loglevel error -i \"{_mkv}\" -c copy -movflags +faststart \"{_mp4}\"")
            {
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return "failed to start remux";
            }

            var err = proc.StandardError.ReadToEnd();
            proc.WaitForExit(180000);
            if (proc.ExitCode != 0)
            {
                return "remux failed: " + err.Trim();
            }

            return null;
        }
        catch (Exception ex)
        {
            return "remux exception: " + ex.Message;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (IsRecording)
        {
            try { Stop(); } catch { /* ignored */ }
        }
    }
}
