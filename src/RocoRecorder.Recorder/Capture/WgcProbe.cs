using System.Runtime.InteropServices;
using RocoRecorder.Interop;
using Windows.Graphics.Capture;

namespace RocoRecorder.Capture;

/// <summary>
/// WGC 可用性探测：逐步报告 IsSupported、激活工厂、interop QI、CreateForWindow、
/// CreateForMonitor 的结果，便于区分“系统不支持 / 权限被拒 / 接口不可用”。
/// </summary>
public static class WgcProbe
{
    public static Dictionary<string, object?> Run(IntPtr hwnd)
    {
        var result = new Dictionary<string, object?>
        {
            ["wgcSupported"] = GraphicsCaptureSession.IsSupported(),
            ["integrityLevel"] = NativeMethods.GetIntegrityLevel(),
        };

        const string className = "Windows.Graphics.Capture.GraphicsCaptureItem";
        var hr = NativeMethods.WindowsCreateString(className, className.Length, out var hstring);
        if (hr < 0)
        {
            result["createStringHr"] = Hr(hr);
            return result;
        }

        try
        {
            var factoryIid = NativeMethods.IID_IActivationFactory;
            hr = NativeMethods.RoGetActivationFactory(hstring, ref factoryIid, out var factoryPtr);
            result["activationHr"] = Hr(hr);
            if (hr < 0)
            {
                return result;
            }

            try
            {
                var interop = (IGraphicsCaptureItemInterop)Marshal.GetObjectForIUnknown(factoryPtr);
                result["interopQi"] = true;

                result["createForWindow"] = TryCall(() =>
                {
                    var iid = NativeMethods.IID_IGraphicsCaptureItem;
                    var ptr = interop.CreateForWindow(hwnd, ref iid);
                    if (ptr != IntPtr.Zero)
                    {
                        Marshal.Release(ptr);
                    }
                });

                result["createForMonitor"] = TryCall(() =>
                {
                    var monitor = NativeMethods.MonitorFromPoint(default, 1);
                    var iid = NativeMethods.IID_IGraphicsCaptureItem;
                    var ptr = interop.CreateForMonitor(monitor, ref iid);
                    if (ptr != IntPtr.Zero)
                    {
                        Marshal.Release(ptr);
                    }
                });

                result["dxgiProbe"] = DxgiProbe.Run();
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

        return result;
    }

    private static string TryCall(Action call)
    {
        try
        {
            call();
            return "ok";
        }
        catch (COMException ex)
        {
            return Hr(ex.HResult);
        }
        catch (Exception ex)
        {
            return ex.GetType().Name + ": " + ex.Message;
        }
    }

    private static string Hr(int hr) => $"0x{hr:X8}";
}
