using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RocoRecorder.Capture;

public sealed record AudioFormatInfo(
    int SampleRate,
    int Channels,
    int BitsPerSample,
    string SampleFormat,
    string DeviceName)
{
    public int BlockAlign => Channels * BitsPerSample / 8;
}

/// <summary>
/// T4：WASAPI loopback 采集系统声音（默认输出设备），输出 16bit/立体声 PCM。
/// 不依赖第三方库：直接使用 IMMDeviceEnumerator/IAudioClient/IAudioCaptureClient。
///
/// 优先请求 48kHz/16bit/立体声（AUTOCONVERTPCM 由音频引擎重采样）；
/// 若驱动拒绝，则退回设备混音格式并自行转换为 16bit 立体声。
///
/// 时间轴：以 Start() 的 QPC 为 0 点，按墙钟补齐静音（loopback 在没有声音时
/// 不产生数据包），保证音频时长跟随视频时长，避免长时间静音后声画不同步。
/// </summary>
public sealed class WasapiLoopbackCapture : IDisposable
{
    private const int AUDCLNT_SHAREMODE_SHARED = 0;
    private const int AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000;
    private const int AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM = unchecked((int)0x80000000);
    private const int AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY = 0x08000000;
    private const uint AUDCLNT_BUFFERFLAGS_SILENT = 0x2;
    private const int CLSCTX_ALL = 23;

    private const int TargetSampleRate = 48000;
    private const int TargetChannels = 2;

    private Thread? _thread;
    private volatile bool _running;
    private readonly ManualResetEventSlim _ready = new(false);
    private string? _initError;
    private AudioFormatInfo? _format;
    private bool _disposed;
    private long _emittedFrames;

    /// <summary>输出 PCM 数据（16bit 小端、双声道、<see cref="SampleRate"/>）。</summary>
    public event Action<byte[]>? DataAvailable;

    /// <summary>输出 PCM 数据及其起始 QPC 时间戳（100ns，与 Stopwatch 同基准）。</summary>
    public event Action<byte[], long>? DataChunk;

    public AudioFormatInfo Format => _format ?? throw new InvalidOperationException("audio capture not started");

    /// <summary>实际输出采样率（AUTOCONVERT 成功时固定 48k，回退时为设备混音采样率）。</summary>
    public int SampleRate => _format?.SampleRate ?? TargetSampleRate;

    /// <summary>已交给调用方的 PCM 帧数，用于核对音频时长与墙钟是否一致。</summary>
    public long EmittedFrames => Interlocked.Read(ref _emittedFrames);

    /// <summary>启动采集并等待设备就绪；失败抛异常（调用方可降级为纯视频录制）。</summary>
    public AudioFormatInfo Start()
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(WasapiLoopbackCapture));
        }

        if (_thread is not null)
        {
            throw new InvalidOperationException("audio capture already started");
        }

        _running = true;
        _thread = new Thread(CaptureThread)
        {
            IsBackground = true,
            Name = "RocoRecorder.AudioCapture",
        };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();

        if (!_ready.Wait(8000))
        {
            _running = false;
            throw new TimeoutException("WASAPI 初始化超时（8s）");
        }

        if (_initError is not null)
        {
            _running = false;
            throw new InvalidOperationException(_initError);
        }

        return _format!;
    }

    public void Stop()
    {
        _running = false;
        var thread = _thread;
        if (thread is not null && !thread.Join(3000))
        {
            CaptureLog.Write("audio capture thread did not stop in 3s");
        }

        _thread = null;
    }

    private void CaptureThread()
    {
        IAudioClient? client = null;
        IAudioCaptureClient? capture = null;
        var comInitialized = false;
        try
        {
            var hr = CoInitializeEx(IntPtr.Zero, 0 /* COINIT_MULTITHREADED */);
            comInitialized = hr >= 0;
            if (hr < 0)
            {
                throw new COMException("CoInitializeEx 失败", hr);
            }

            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            hr = enumerator.GetDefaultAudioEndpoint(0 /* eRender */, 0 /* eConsole */, out var device);
            if (hr < 0)
            {
                throw new COMException("没有可用的默认播放设备（0x" + hr.ToString("X8") + "）", hr);
            }

            try
            {
                var iid = typeof(IAudioClient).GUID;
                hr = device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out var clientPtr);
                if (hr < 0)
                {
                    throw new COMException("IAudioClient 激活失败", hr);
                }

                client = (IAudioClient)Marshal.GetObjectForIUnknown(clientPtr);
                Marshal.Release(clientPtr);
            }
            finally
            {
                Marshal.ReleaseComObject(device);
            }

            // 先尝试让音频引擎直接输出 48k/16bit/立体声。
            var requested = new WaveFormatEx
            {
                wFormatTag = 1, // WAVE_FORMAT_PCM
                nChannels = TargetChannels,
                nSamplesPerSec = TargetSampleRate,
                wBitsPerSample = 16,
                nBlockAlign = TargetChannels * 2,
                nAvgBytesPerSec = TargetSampleRate * TargetChannels * 2,
                cbSize = 0,
            };

            var flags = AUDCLNT_STREAMFLAGS_LOOPBACK |
                        AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM |
                        AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY;
            hr = Initialize(client, flags, requested);
            var converted = hr >= 0;
            var deviceRate = TargetSampleRate;
            var deviceChannels = TargetChannels;
            var deviceBits = 16;
            var sampleFormat = "pcm16";
            var deviceName = "默认播放设备";

            if (!converted)
            {
                // 退回设备混音格式（通常是 48k/32bit float），由本类转换。
                var mixHr = client.GetMixFormat(out var mixPtr);
                if (mixHr < 0 || mixPtr == IntPtr.Zero)
                {
                    throw new COMException("GetMixFormat 失败", mixHr);
                }

                try
                {
                    var mix = Marshal.PtrToStructure<WaveFormatEx>(mixPtr);
                    var (tag, bits) = ReadSubFormat(mixPtr, mix);
                    deviceRate = (int)mix.nSamplesPerSec;
                    deviceChannels = mix.nChannels;
                    deviceBits = bits > 0 ? bits : mix.wBitsPerSample;
                    sampleFormat = tag switch
                    {
                        1 => "pcm",
                        3 => "float",
                        _ => "unknown",
                    };
                    CaptureLog.Write($"audio autoconvert rejected 0x{hr:X8}; mix={deviceRate}Hz/{deviceChannels}ch/" +
                                     $"{deviceBits}bit/{sampleFormat} blockAlign={mix.nBlockAlign}");
                }
                finally
                {
                    Marshal.FreeCoTaskMem(mixPtr);
                }

                hr = Initialize(client, AUDCLNT_STREAMFLAGS_LOOPBACK, null);
                if (hr < 0)
                {
                    throw new COMException("IAudioClient.Initialize(loopback) 失败", hr);
                }

                // 以设备混音格式初始化后，重新读取实际格式（避免 GetMixFormat 与 Initialize 间格式变化）。
                var mixHr2 = client.GetMixFormat(out var mixPtr2);
                if (mixHr2 >= 0 && mixPtr2 != IntPtr.Zero)
                {
                    Marshal.FreeCoTaskMem(mixPtr2);
                }
            }

            var serviceIid = typeof(IAudioCaptureClient).GUID;
            hr = client.GetService(ref serviceIid, out var capturePtr);
            if (hr < 0)
            {
                throw new COMException("IAudioCaptureClient 获取失败", hr);
            }

            capture = (IAudioCaptureClient)Marshal.GetObjectForIUnknown(capturePtr);
            Marshal.Release(capturePtr);

            _format = new AudioFormatInfo(
                converted ? TargetSampleRate : deviceRate,
                TargetChannels,
                16,
                converted ? "pcm16" : sampleFormat + deviceBits,
                deviceName);

            hr = client.Start();
            if (hr < 0)
            {
                throw new COMException("IAudioClient.Start 失败", hr);
            }

            _ready.Set();
            CaptureLog.Write($"audio capture started {_format.SampleRate}Hz/{_format.SampleFormat} " +
                             $"mix={deviceRate}Hz/{deviceChannels}ch/{deviceBits}bit converted={converted}");

            PumpLoop(capture, converted ? null : new PcmConverter(deviceRate, deviceChannels, deviceBits, sampleFormat));
        }
        catch (Exception ex)
        {
            _initError = ex.Message;
            CaptureLog.Write("audio capture failed: " + ex);
            try { _ready.Set(); } catch { /* ignored */ }
        }
        finally
        {
            _running = false;
            try { client?.Stop(); } catch { /* ignored */ }
            if (capture is not null)
            {
                try { Marshal.ReleaseComObject(capture); } catch { /* ignored */ }
            }

            if (client is not null)
            {
                try { Marshal.ReleaseComObject(client); } catch { /* ignored */ }
            }

            if (comInitialized)
            {
                CoUninitialize();
            }
        }
    }

    private static int Initialize(IAudioClient client, int streamFlags, WaveFormatEx? format)
    {
        // 200ms 缓冲；共享模式周期为 0（由引擎决定）。
        const long bufferDuration = 2_000_000;
        IntPtr ptr = IntPtr.Zero;
        try
        {
            if (format is null)
            {
                // 使用设备混音格式初始化。
                var hr = client.GetMixFormat(out var mix);
                if (hr < 0 || mix == IntPtr.Zero)
                {
                    return hr < 0 ? hr : unchecked((int)0x80004005);
                }

                try
                {
                    return client.Initialize(AUDCLNT_SHAREMODE_SHARED, streamFlags, bufferDuration, 0, mix, IntPtr.Zero);
                }
                finally
                {
                    Marshal.FreeCoTaskMem(mix);
                }
            }

            ptr = Marshal.AllocHGlobal(Marshal.SizeOf<WaveFormatEx>());
            Marshal.StructureToPtr(format, ptr, false);
            return client.Initialize(AUDCLNT_SHAREMODE_SHARED, streamFlags, bufferDuration, 0, ptr, IntPtr.Zero);
        }
        finally
        {
            if (ptr != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(ptr);
            }
        }
    }

    private void PumpLoop(IAudioCaptureClient capture, PcmConverter? converter)
    {
        var startQpc = Qpc100();
        var outRate = SampleRate;
        long emittedFrames = 0;
        long lastPacketQpc = startQpc;
        var silenceThresholdFrames = outRate / 10; // 100ms

        // 客户端的 loopback 缓冲里可能已经有本程序 Start 之前录下的音频（初始化期间设备仍在采样）。
        // 这些数据的时间戳与视频时间轴无关，先整体丢弃，避免音轨比画面提前。
        long drained = 0;
        while (true)
        {
            var hr0 = capture.GetNextPacketSize(out var pending);
            if (hr0 < 0 || pending == 0)
            {
                break;
            }

            var hr1 = capture.GetBuffer(out _, out var drainFrames, out _, out _, out _);
            if (hr1 < 0)
            {
                break;
            }

            drained += drainFrames;
            capture.ReleaseBuffer(drainFrames);
        }

        if (drained > 0)
        {
            CaptureLog.Write($"audio pre-buffer drained: {drained} frames ({drained * 1000L / outRate}ms)");
        }

        while (_running)
        {
            var gotData = false;
            while (_running)
            {
                var hr = capture.GetNextPacketSize(out var packetFrames);
                if (hr < 0)
                {
                    CaptureLog.Write($"GetNextPacketSize failed 0x{hr:X8}");
                    return;
                }

                if (packetFrames == 0)
                {
                    break;
                }

                hr = capture.GetBuffer(out var data, out var frames, out var flags, out _, out _);
                if (hr < 0)
                {
                    CaptureLog.Write($"GetBuffer failed 0x{hr:X8}");
                    return;
                }

                try
                {
                    if (frames == 0)
                    {
                        continue;
                    }

                    // 设备返回的 QPC 位置与本地 Stopwatch 有固定偏移（实测约 +150ms），
                    // 不能直接用于对齐；改用“取包时刻 - 本包时长”作为该块在墙钟上的起点。
                    var silent = (flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0;
                    var useFrames = (int)frames;
                    byte[] pcm;
                    if (converter is null)
                    {
                        var block = 4; // 16bit stereo
                        pcm = new byte[useFrames * block];
                        if (!silent && data != IntPtr.Zero)
                        {
                            Marshal.Copy(data, pcm, 0, pcm.Length);
                        }
                    }
                    else
                    {
                        pcm = silent || data == IntPtr.Zero
                            ? new byte[useFrames * 4]
                            : converter.Value.Convert(data, 0, useFrames);
                    }

                    if (pcm.Length > 0)
                    {
                        emittedFrames += useFrames;
                        Interlocked.Exchange(ref _emittedFrames, emittedFrames);
                        lastPacketQpc = Qpc100();
                        var chunkQpc = lastPacketQpc - useFrames * 10_000_000L / outRate;
                        DataChunk?.Invoke(pcm, chunkQpc);
                        DataAvailable?.Invoke(pcm);
                        gotData = true;
                    }
                }
                finally
                {
                    capture.ReleaseBuffer(frames);
                }
            }

            // loopback 在系统静音时不产生数据包：按墙钟补静音，保持音频时长与视频一致。
            var expectedFrames = (Qpc100() - startQpc) * outRate / 10_000_000;
            var deficit = expectedFrames - emittedFrames;
            if (deficit > Math.Max(silenceThresholdFrames, outRate / 20))
            {
                var fill = (int)Math.Min(deficit, outRate / 5); // 单次最多补 200ms
                fill &= ~1; // 对齐到帧
                if (fill > 0)
                {
                    var silence = new byte[fill * 4];
                    DataChunk?.Invoke(silence, Qpc100() - fill * 10_000_000L / outRate);
                    DataAvailable?.Invoke(silence);
                    emittedFrames += fill;
                    Interlocked.Exchange(ref _emittedFrames, emittedFrames);
                }
            }
            else if (!gotData)
            {
                Thread.Sleep(5);
            }
        }

        _ = lastPacketQpc;
        var wallSeconds = (Qpc100() - startQpc) / 10_000_000.0;
        CaptureLog.Write(
            $"audio pump exit: emitted={emittedFrames} ({emittedFrames / (double)outRate:F2}s) wall={wallSeconds:F2}s");
    }

    private readonly record struct PcmConverter(int SampleRate, int Channels, int Bits, string Format)
    {
        public byte[] Convert(IntPtr data, int skipFrames, int frames)
        {
            var output = new byte[frames * 4];
            var sourceBlock = Channels * Math.Max(1, Bits / 8);
            var baseOffset = skipFrames * sourceBlock;
            for (var i = 0; i < frames; i++)
            {
                var frameOffset = baseOffset + i * sourceBlock;
                var left = ReadSample(data, frameOffset, 0);
                var right = Channels == 1 ? left : ReadSample(data, frameOffset, 1);

                var l = ToInt16(left);
                var r = ToInt16(right);
                var o = i * 4;
                output[o] = (byte)l;
                output[o + 1] = (byte)(l >> 8);
                output[o + 2] = (byte)r;
                output[o + 3] = (byte)(r >> 8);
            }

            return output;
        }

        private double ReadSample(IntPtr data, int frameOffset, int channel)
        {
            var bytesPerSample = Math.Max(1, Bits / 8);
            var offset = frameOffset + channel * bytesPerSample;
            return Format switch
            {
                "float" when Bits == 32 => BitConverter.ToSingle(ReadBytes(data, offset, 4), 0),
                "float" when Bits == 64 => BitConverter.ToDouble(ReadBytes(data, offset, 8), 0),
                "pcm" when Bits == 16 => BitConverter.ToInt16(ReadBytes(data, offset, 2), 0) / 32768.0,
                "pcm" when Bits == 24 => ReadInt24(data, offset) / 8388608.0,
                "pcm" when Bits == 32 => BitConverter.ToInt32(ReadBytes(data, offset, 4), 0) / 2147483648.0,
                _ => 0,
            };
        }

        private static byte[] ReadBytes(IntPtr data, int offset, int count)
        {
            var buffer = new byte[count];
            Marshal.Copy(data + offset, buffer, 0, count);
            return buffer;
        }

        private static int ReadInt24(IntPtr data, int offset)
        {
            var b0 = Marshal.ReadByte(data, offset);
            var b1 = Marshal.ReadByte(data, offset + 1);
            var b2 = Marshal.ReadByte(data, offset + 2);
            var value = b0 | (b1 << 8) | (b2 << 16);
            if ((value & 0x800000) != 0)
            {
                value |= unchecked((int)0xFF000000);
            }

            return value;
        }

        private static short ToInt16(double sample)
        {
            var value = sample * 32767.0;
            if (value > 32767) value = 32767;
            if (value < -32768) value = -32768;
            return (short)value;
        }
    }

    private static (int FormatTag, int Bits) ReadSubFormat(IntPtr formatPtr, WaveFormatEx format)
    {
        if (format.wFormatTag != 0xFFFE || format.cbSize < 22)
        {
            return (format.wFormatTag, format.wBitsPerSample);
        }

        // WAVEFORMATEXTENSIBLE：SubFormat GUID 的第一个 DWORD 即格式标签。
        var extensible = Marshal.PtrToStructure<WaveFormatExExtensible>(formatPtr);
        var tag = BitConverter.ToInt32(extensible.SubFormat.ToByteArray(), 0);
        return (tag, format.wBitsPerSample);
    }

    private static long Qpc100() => (long)(Stopwatch.GetTimestamp() * 10_000_000.0 / Stopwatch.Frequency);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try { Stop(); } catch { /* ignored */ }
        _ready.Dispose();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormatEx
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormatExExtensible
    {
        public WaveFormatEx Format;
        public ushort wValidBitsPerSample;
        public uint dwChannelMask;
        public Guid SubFormat;
    }

    [ComImport]
    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator
    {
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);

        [PreserveSig]
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);

        [PreserveSig]
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);

        [PreserveSig]
        int RegisterEndpointNotificationCallback(IntPtr client);

        [PreserveSig]
        int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, out IntPtr device);

        [PreserveSig]
        int OpenPropertyStore(int access, out IntPtr properties);

        [PreserveSig]
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);

        [PreserveSig]
        int GetState(out int state);
    }

    [ComImport]
    [Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig]
        int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr sessionGuid);

        [PreserveSig]
        int GetBufferSize(out uint bufferFrames);

        [PreserveSig]
        int GetStreamLatency(out long latency);

        [PreserveSig]
        int GetCurrentPadding(out uint padding);

        [PreserveSig]
        int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closestMatch);

        [PreserveSig]
        int GetMixFormat(out IntPtr deviceFormat);

        [PreserveSig]
        int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);

        [PreserveSig]
        int Start();

        [PreserveSig]
        int Stop();

        [PreserveSig]
        int Reset();

        [PreserveSig]
        int SetEventHandle(IntPtr eventHandle);

        [PreserveSig]
        int GetService(ref Guid iid, out IntPtr service);
    }

    [ComImport]
    [Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig]
        int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);

        [PreserveSig]
        int ReleaseBuffer(uint frames);

        [PreserveSig]
        int GetNextPacketSize(out uint frames);
    }

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(IntPtr reserved, int coInit);

    [DllImport("ole32.dll")]
    private static extern void CoUninitialize();
}
