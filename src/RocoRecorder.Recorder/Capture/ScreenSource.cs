using System.Runtime.InteropServices;
using RocoRecorder.Interop;

namespace RocoRecorder.Capture;

/// <summary>一台显示器的信息（用于“直接录制屏幕”）。</summary>
public sealed record ScreenInfo(IntPtr Handle, int Index, NativeMethods.Rect Bounds, bool IsPrimary, string DeviceName)
{
    public string Display =>
        $"整个屏幕 {Index}（{Bounds.Width}×{Bounds.Height}）{(IsPrimary ? " · 主屏" : string.Empty)}";
}

/// <summary>枚举当前会话的显示器。</summary>
public static class ScreenSource
{
    public static IReadOnlyList<ScreenInfo> List()
    {
        var monitors = new List<(IntPtr Handle, NativeMethods.Rect Bounds, bool Primary, string Device)>();
        NativeMethods.MonitorEnumProc callback = (IntPtr hMonitor, IntPtr hdc, ref NativeMethods.Rect rect, IntPtr data) =>
        {
            var info = new NativeMethods.MonitorInfoEx
            {
                Size = Marshal.SizeOf<NativeMethods.MonitorInfoEx>(),
                DeviceName = string.Empty,
            };

            var device = string.Empty;
            if (NativeMethods.GetMonitorInfo(hMonitor, ref info))
            {
                rect = info.Monitor;
                device = info.DeviceName ?? string.Empty;
            }

            monitors.Add((hMonitor, rect, (info.Flags & NativeMethods.MONITORINFOF_PRIMARY) != 0, device));
            return true;
        };

        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        GC.KeepAlive(callback);

        return monitors
            .OrderBy(m => m.Bounds.Left)
            .Select((m, index) => new ScreenInfo(m.Handle, index + 1, m.Bounds, m.Primary, m.Device))
            .ToList();
    }

    public static ScreenInfo? Primary() =>
        List().FirstOrDefault(s => s.IsPrimary) ?? List().FirstOrDefault();
}
