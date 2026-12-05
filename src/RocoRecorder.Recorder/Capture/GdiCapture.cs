using System.Diagnostics;
using System.Runtime.InteropServices;
using RocoRecorder.Interop;

namespace RocoRecorder.Capture;

/// <summary>
/// GDI 兜底捕获：优先 PrintWindow(PW_RENDERFULLCONTENT)，失败再试普通 PrintWindow 与 BitBlt。
/// 适用于 WGC 不可用的环境（低完整性级别、DWM 受限等）。对 D3D 全屏游戏通常无效，
/// 但窗口化游戏/普通窗口可用，T2 自检以此验证预览管线。
/// </summary>
public sealed class GdiCapture : IDisposable
{
    private readonly IntPtr _hwnd;
    private readonly NativeMethods.Rect? _screenBounds;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private Timer? _timer;
    private int _busy;
    private int _emptyStreak;
    private bool _disposed;

    public GdiCapture(IntPtr hwnd)
    {
        _hwnd = hwnd;
    }

    /// <summary>整屏模式：从屏幕 DC 直接 BitBlt 指定显示器区域。</summary>
    public GdiCapture(NativeMethods.Rect screenBounds)
    {
        _screenBounds = screenBounds;
    }

    public event Action<CaptureFrame>? FrameArrived;

    public event Action<string>? Stopped;

    public int Width { get; private set; }

    public int Height { get; private set; }

    public void Start()
    {
        _timer = new Timer(_ => Tick(), null, 0, 33);
    }

    private void Tick()
    {
        if (_disposed || Interlocked.Exchange(ref _busy, 1) == 1)
        {
            return;
        }

        try
        {
            if (!TryCapture(out var pixels))
            {
                if (++_emptyStreak > 15)
                {
                    _emptyStreak = 0;
                    Stopped?.Invoke("GDI 捕获持续为空（可能是 D3D 独占窗口或权限不足）");
                    Stop();
                }

                return;
            }

            _emptyStreak = 0;
            FrameArrived?.Invoke(new CaptureFrame(pixels, Width, Height, _clock.Elapsed));
        }
        catch (Exception ex)
        {
            Stopped?.Invoke("GDI 捕获失败：" + ex.Message);
            Stop();
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    public bool TryCapture(out byte[] pixels)
    {
        pixels = Array.Empty<byte>();
        int width;
        int height;
        var sourceX = 0;
        var sourceY = 0;

        if (_screenBounds is { } bounds)
        {
            width = bounds.Width;
            height = bounds.Height;
            sourceX = bounds.Left;
            sourceY = bounds.Top;
        }
        else
        {
            if (!NativeMethods.GetClientRect(_hwnd, out var rect))
            {
                return false;
            }

            width = rect.Right - rect.Left;
            height = rect.Bottom - rect.Top;
        }

        if (width <= 0 || height <= 0)
        {
            return false;
        }

        Width = width;
        Height = height;

        var screenDc = NativeMethods.GetDC(IntPtr.Zero);
        var memDc = NativeMethods.CreateCompatibleDC(screenDc);
        var bitmap = NativeMethods.CreateCompatibleBitmap(screenDc, width, height);
        var previous = NativeMethods.SelectObject(memDc, bitmap);

        try
        {
            if (_screenBounds is not null)
            {
                if (!NativeMethods.BitBlt(memDc, 0, 0, width, height, screenDc, sourceX, sourceY,
                        NativeMethods.SRCCOPY | NativeMethods.CAPTUREBLT))
                {
                    return false;
                }
            }
            else if (!NativeMethods.PrintWindow(_hwnd, memDc, 2 /*PW_RENDERFULLCONTENT*/))
            {
                NativeMethods.PrintWindow(_hwnd, memDc, 0);
            }

            var buffer = new byte[width * height * 4];
            var header = new NativeMethods.BitmapInfoHeader
            {
                biSize = Marshal.SizeOf<NativeMethods.BitmapInfoHeader>(),
                biWidth = width,
                biHeight = -height,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0,
                biSizeImage = (uint)buffer.Length,
            };

            var lines = NativeMethods.GetDIBits(memDc, bitmap, 0, (uint)height, buffer, ref header, 0);
            if (lines == 0)
            {
                return false;
            }

            if (NativeMethods.CountNonZero(buffer) < 16)
            {
                return false;
            }

            pixels = buffer;
            return true;
        }
        finally
        {
            NativeMethods.SelectObject(memDc, previous);
            NativeMethods.DeleteObject(bitmap);
            NativeMethods.DeleteDC(memDc);
            NativeMethods.ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    public void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
    }
}
