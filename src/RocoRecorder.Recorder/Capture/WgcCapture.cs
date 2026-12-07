using System.Runtime.InteropServices;
using RocoRecorder.Interop;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using WinRT;

namespace RocoRecorder.Capture;

public sealed record CaptureFrame(byte[] Pixels, int Width, int Height, TimeSpan Timestamp);

/// <summary>
/// Windows.Graphics.Capture 封装：按窗口句柄捕获，帧以 BGRA 字节数组交给上层。
/// T2 阶段只做捕获与首帧校验，编码在 T3 接入。
/// </summary>
public sealed class WgcCapture : IDisposable
{
    private GraphicsCaptureItem? _item;
    private Direct3D11CaptureFramePool? _pool;
    private GraphicsCaptureSession? _session;
    private IDirect3DDevice? _device;
    private GdiCapture? _gdi;
    private SizeInt32 _size;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile bool _running;
    private bool _disposed;

    public event Action<CaptureFrame>? FrameArrived;

    public event Action<string>? Stopped;

    public static bool IsSupported => GraphicsCaptureSession.IsSupported();

    public int Width => _size.Width;

    public int Height => _size.Height;

    public void Start(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            throw new ArgumentException("window handle is null", nameof(hwnd));
        }

        CaptureLog.Write($"Start hwnd=0x{hwnd.ToInt64():X}");
        try
        {
            StartCore(CreateItemForWindow(hwnd));
            Mode = "wgc";
            CaptureLog.Write("WGC start ok");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or COMException)
        {
            // WGC 在低完整性级别 / 受限 DWM 会话下会被拒绝，退回 GDI 捕获。
            FallbackReason = ex.Message;
            CaptureLog.Write($"WGC failed: {ex.GetType().Name} 0x{ex.HResult:X8} {ex.Message} -> GDI");
            StartGdi(hwnd);
        }
    }

    public string Mode { get; private set; } = "unknown";

    public string? FallbackReason { get; private set; }

    private void StartGdi(IntPtr hwnd)
    {
        _gdi = new GdiCapture(hwnd);
        _gdi.FrameArrived += frame => FrameArrived?.Invoke(frame);
        _gdi.Stopped += reason =>
        {
            _running = false;
            Stopped?.Invoke(reason);
        };
        _gdi.Start();
        _running = true;
        Mode = "gdi";
    }

    public void StartMonitor() => StartMonitor(IntPtr.Zero, default);

    /// <summary>捕获指定显示器整屏（bounds 为该显示器在虚拟桌面中的矩形）。</summary>
    public void StartMonitor(IntPtr monitor, NativeMethods.Rect bounds)
    {
        if (monitor == IntPtr.Zero)
        {
            monitor = NativeMethods.MonitorFromPoint(default, 1); // MONITOR_DEFAULTTOPRIMARY
        }

        if (monitor == IntPtr.Zero)
        {
            throw new InvalidOperationException("无法获取显示器句柄");
        }

        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            var info = new NativeMethods.MonitorInfoEx
            {
                Size = Marshal.SizeOf<NativeMethods.MonitorInfoEx>(),
                DeviceName = string.Empty,
            };
            if (NativeMethods.GetMonitorInfo(monitor, ref info))
            {
                bounds = info.Monitor;
            }
        }

        CaptureLog.Write($"StartMonitor hmon=0x{monitor.ToInt64():X} " +
                         $"bounds={bounds.Width}x{bounds.Height}@{bounds.Left},{bounds.Top}");
        try
        {
            StartCore(CreateItemForMonitor(monitor));
            Mode = "wgc";
            CaptureLog.Write("WGC monitor start ok");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or COMException or InvalidOperationException)
        {
            FallbackReason = ex.Message;
            CaptureLog.Write($"WGC monitor failed: {ex.GetType().Name} 0x{ex.HResult:X8} {ex.Message} -> GDI screen");
            StartGdiScreen(bounds);
        }
    }

    private void StartGdiScreen(NativeMethods.Rect bounds)
    {
        _gdi = new GdiCapture(bounds);
        _gdi.FrameArrived += frame => FrameArrived?.Invoke(frame);
        _gdi.Stopped += reason =>
        {
            _running = false;
            Stopped?.Invoke(reason);
        };
        _gdi.Start();
        _running = true;
        Mode = "gdi";
    }

    private void StartCore(GraphicsCaptureItem item)
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(WgcCapture));
        }

        if (_running)
        {
            throw new InvalidOperationException("capture already running");
        }

        _item = item;
        _item.Closed += OnItemClosed;
        _device = CreateDevice();
        _size = _item.Size;

        _pool = Direct3D11CaptureFramePool.Create(
            _device,
            DirectXPixelFormat.B8G8R8A8UIntNormalized,
            2,
            _size);
        _pool.FrameArrived += OnFrameArrived;

        _session = _pool.CreateCaptureSession(_item);
        _session.IsCursorCaptureEnabled = true;
        // Windows 11 的捕获提示框是系统黄色高亮，没有颜色接口；能关就关，
        // 由 RecorderView 画一圈淡金色框代替。旧系统没有该属性时忽略。
        try
        {
            var borderProperty = _session.GetType().GetProperty("IsBorderRequired");
            borderProperty?.SetValue(_session, false);
        }
        catch
        {
            // ignored
        }
        _session.StartCapture();
        _running = true;
    }

    public void Stop()
    {
        // 注意：不能再按 _running 提前返回——Stopped 事件会先把 _running 置 false，
        // 若此时直接返回，session/pool 会泄漏并在 Dispose 设备后触发原生崩溃。
        _running = false;
        if (_gdi is not null)
        {
            try { _gdi.Stop(); } catch { /* ignored */ }
            try { _gdi.Dispose(); } catch { /* ignored */ }
            _gdi = null;
        }

        try { _session?.Dispose(); } catch { /* ignored */ }
        _session = null;

        if (_pool is not null)
        {
            try { _pool.FrameArrived -= OnFrameArrived; } catch { /* ignored */ }
            try { _pool.Dispose(); } catch { /* ignored */ }
            _pool = null;
        }

        if (_item is not null)
        {
            try { _item.Closed -= OnItemClosed; } catch { /* ignored */ }
            _item = null;
        }
    }

    private void OnItemClosed(GraphicsCaptureItem sender, object args)
    {
        _running = false;
        if (!_disposed)
        {
            Stopped?.Invoke("目标窗口已关闭");
        }
    }

    private async void OnFrameArrived(Direct3D11CaptureFramePool sender, object args)
    {
        if (!_running || _disposed)
        {
            return;
        }

        bool entered;
        try
        {
            entered = await _gate.WaitAsync(0).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return; // 预览停止过程中池已释放，忽略在途回调。
        }

        if (!entered)
        {
            return;
        }

        try
        {
            using var frame = sender.TryGetNextFrame();
            if (frame is null || !_running || _disposed)
            {
                return;
            }

            var content = frame.ContentSize;
            if (content.Width != _size.Width || content.Height != _size.Height || content.Width <= 0 || content.Height <= 0)
            {
                _running = false;
                Stopped?.Invoke($"窗口尺寸变化（{content.Width}×{content.Height}），请重新开始");
                return;
            }

            using var bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface, BitmapAlphaMode.Ignore);
            var width = bitmap.PixelWidth;
            var height = bitmap.PixelHeight;
            var length = checked(width * height * 4);

            var buffer = new Windows.Storage.Streams.Buffer((uint)length);
            bitmap.CopyToBuffer(buffer);

            var pixels = new byte[length];
            using (var reader = DataReader.FromBuffer(buffer))
            {
                reader.ReadBytes(pixels);
            }

            FrameArrived?.Invoke(new CaptureFrame(pixels, width, height, frame.SystemRelativeTime));
        }
        catch (Exception ex)
        {
            if (!_disposed)
            {
                _running = false;
                Stopped?.Invoke("捕获失败：" + ex.Message);
            }
        }
        finally
        {
            try { _gate.Release(); }
            catch (ObjectDisposedException) { /* ignored */ }
        }
    }

    private static GraphicsCaptureItem CreateItemForMonitor(IntPtr monitor)
    {
        return CreateItem(interop =>
        {
            var itemIid = NativeMethods.IID_IGraphicsCaptureItem;
            return interop.CreateForMonitor(monitor, ref itemIid);
        });
    }

    private static GraphicsCaptureItem CreateItemForWindow(IntPtr hwnd)
    {
        return CreateItem(interop =>
        {
            var itemIid = NativeMethods.IID_IGraphicsCaptureItem;
            return interop.CreateForWindow(hwnd, ref itemIid);
        });
    }

    private static GraphicsCaptureItem CreateItem(Func<IGraphicsCaptureItemInterop, IntPtr> create)
    {
        const string className = "Windows.Graphics.Capture.GraphicsCaptureItem";
        var hr = NativeMethods.WindowsCreateString(className, className.Length, out var hstring);
        Marshal.ThrowExceptionForHR(hr);

        try
        {
            var factoryIid = NativeMethods.IID_IActivationFactory;
            hr = NativeMethods.RoGetActivationFactory(hstring, ref factoryIid, out var factoryPtr);
            Marshal.ThrowExceptionForHR(hr);

            try
            {
                var interop = (IGraphicsCaptureItemInterop)Marshal.GetObjectForIUnknown(factoryPtr);
                var itemPtr = create(interop);
                if (itemPtr == IntPtr.Zero)
                {
                    throw new InvalidOperationException("CreateForWindow/CreateForMonitor 返回空指针");
                }

                try
                {
                    return MarshalInspectable<GraphicsCaptureItem>.FromAbi(itemPtr);
                }
                finally
                {
                    Marshal.Release(itemPtr);
                }
            }
            finally
            {
                Marshal.Release(factoryPtr);
            }
        }
        finally
        {
            NativeMethods.WindowsDeleteString(hstring);
        }
    }

    private static IDirect3DDevice CreateDevice()
    {
        int[] featureLevels = [0xb100, 0xb000]; // 11_1, 11_0
        var hr = NativeMethods.D3D11CreateDevice(
            IntPtr.Zero,
            NativeMethods.D3D_DRIVER_TYPE_HARDWARE,
            IntPtr.Zero,
            NativeMethods.D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            featureLevels,
            (uint)featureLevels.Length,
            NativeMethods.D3D11_SDK_VERSION,
            out var devicePtr,
            out _,
            out var contextPtr);

        if (hr < 0)
        {
            // 硬件设备失败时退回 WARP 软件设备
            hr = NativeMethods.D3D11CreateDevice(
                IntPtr.Zero,
                NativeMethods.D3D_DRIVER_TYPE_WARP,
                IntPtr.Zero,
                NativeMethods.D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                featureLevels,
                (uint)featureLevels.Length,
                NativeMethods.D3D11_SDK_VERSION,
                out devicePtr,
                out _,
                out contextPtr);
        }

        Marshal.ThrowExceptionForHR(hr);

        try
        {
            var dxgiIid = NativeMethods.IID_IDXGIDevice;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(devicePtr, ref dxgiIid, out var dxgiPtr));
            try
            {
                Marshal.ThrowExceptionForHR(NativeMethods.CreateDirect3D11DeviceFromDXGIDevice(dxgiPtr, out var d3dPtr));
                try
                {
                    return MarshalInspectable<IDirect3DDevice>.FromAbi(d3dPtr);
                }
                finally
                {
                    Marshal.Release(d3dPtr);
                }
            }
            finally
            {
                Marshal.Release(dxgiPtr);
            }
        }
        finally
        {
            Marshal.Release(devicePtr);
            if (contextPtr != IntPtr.Zero)
            {
                Marshal.Release(contextPtr);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _running = false;
        Stop();
        try { _device?.Dispose(); } catch { /* ignored */ }
        _device = null;
        // 不释放 _gate：在途 FrameArrived 回调仍可能 Release，释放会抛 ObjectDisposedException。
        // SemaphoreSlim 未使用 WaitHandle 时不释放也不会有内核资源泄漏。
    }
}
