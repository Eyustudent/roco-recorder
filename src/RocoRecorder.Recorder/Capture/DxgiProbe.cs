using System.Runtime.InteropServices;
using RocoRecorder.Interop;

namespace RocoRecorder.Capture;

/// <summary>
/// DXGI Desktop Duplication 可用性探测。WGC 在低完整性/受限环境下会被拒绝，
/// 此探测用于判断能否退到桌面复制路径（按窗口矩形裁剪）。
/// </summary>
public static class DxgiProbe
{
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetAdapterFn(IntPtr self, out IntPtr adapter);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int EnumOutputsFn(IntPtr self, uint index, out IntPtr output);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int DuplicateOutputFn(IntPtr self, IntPtr device, out IntPtr duplication);

    public static Dictionary<string, object?> Run()
    {
        var result = new Dictionary<string, object?>();
        IntPtr device = IntPtr.Zero, context = IntPtr.Zero;
        IntPtr dxgiDevice = IntPtr.Zero, adapter = IntPtr.Zero, output = IntPtr.Zero;
        IntPtr output1 = IntPtr.Zero, duplication = IntPtr.Zero;

        try
        {
            var levels = new[] { 0xb100, 0xb000 };
            var hr = NativeMethods.D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20, levels, (uint)levels.Length,
                7, out device, out _, out context);
            result["d3d11Device"] = $"0x{hr:X8}";
            if (hr < 0)
            {
                return result;
            }

            var iid = NativeMethods.IID_IDXGIDevice;
            hr = Marshal.QueryInterface(device, ref iid, out dxgiDevice);
            result["qiIdxgiDevice"] = $"0x{hr:X8}";
            if (hr < 0)
            {
                return result;
            }

            var getAdapter = Marshal.GetDelegateForFunctionPointer<GetAdapterFn>(Slot(dxgiDevice, 7));
            hr = getAdapter(dxgiDevice, out adapter);
            result["getAdapter"] = $"0x{hr:X8}";
            if (hr < 0)
            {
                return result;
            }

            var enumOutputs = Marshal.GetDelegateForFunctionPointer<EnumOutputsFn>(Slot(adapter, 7));
            hr = enumOutputs(adapter, 0, out output);
            result["enumOutputs0"] = $"0x{hr:X8}";
            if (hr < 0)
            {
                return result;
            }

            var iidOutput1 = new Guid("00CDDEA8-939B-4B83-A340-A685226666CC");
            hr = Marshal.QueryInterface(output, ref iidOutput1, out output1);
            result["qiOutput1"] = $"0x{hr:X8}";
            if (hr < 0)
            {
                return result;
            }

            var duplicate = Marshal.GetDelegateForFunctionPointer<DuplicateOutputFn>(Slot(output1, 18));
            hr = duplicate(output1, device, out duplication);
            result["duplicateOutput"] = $"0x{hr:X8}";
        }
        catch (Exception ex)
        {
            result["error"] = ex.GetType().Name + ": " + ex.Message;
        }
        finally
        {
            if (duplication != IntPtr.Zero) Marshal.Release(duplication);
            if (output1 != IntPtr.Zero) Marshal.Release(output1);
            if (output != IntPtr.Zero) Marshal.Release(output);
            if (adapter != IntPtr.Zero) Marshal.Release(adapter);
            if (dxgiDevice != IntPtr.Zero) Marshal.Release(dxgiDevice);
            if (context != IntPtr.Zero) Marshal.Release(context);
            if (device != IntPtr.Zero) Marshal.Release(device);
        }

        return result;
    }

    private static IntPtr Slot(IntPtr obj, int index) =>
        Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), index * IntPtr.Size);
}
