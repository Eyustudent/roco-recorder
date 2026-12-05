using System.Diagnostics;
using System.Text;
using RocoRecorder.Interop;

namespace RocoRecorder.Capture;

public sealed record WindowInfo(IntPtr Handle, string Title, string ProcessName, int Width, int Height)
{
    public string Display => $"{Title}  —  {ProcessName}  ({Width}×{Height})";
}

public static class WindowEnumerator
{
    public static IReadOnlyList<WindowInfo> List()
    {
        var result = new List<WindowInfo>();
        var selfPid = Environment.ProcessId;

        NativeMethods.EnumWindows((hWnd, _) =>
        {
            try
            {
                if (!NativeMethods.IsWindowVisible(hWnd) || NativeMethods.IsIconic(hWnd))
                {
                    return true;
                }

                if (NativeMethods.GetWindowTextLength(hWnd) == 0)
                {
                    return true;
                }

                var exStyle = NativeMethods.GetWindowLongPtr(hWnd, NativeMethods.GWL_EXSTYLE).ToInt64();
                if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0)
                {
                    return true;
                }

                if (NativeMethods.DwmGetWindowAttribute(hWnd, NativeMethods.DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0)
                {
                    return true;
                }

                NativeMethods.GetWindowThreadProcessId(hWnd, out var pid);
                if (pid == selfPid)
                {
                    return true;
                }

                if (!NativeMethods.GetWindowRect(hWnd, out var rect) || rect.Width < 64 || rect.Height < 64)
                {
                    return true;
                }

                var title = new StringBuilder(1024);
                NativeMethods.GetWindowText(hWnd, title, title.Capacity);
                var text = title.ToString().Trim();
                if (text.Length == 0)
                {
                    return true;
                }

                result.Add(new WindowInfo(hWnd, text, GetProcessName(pid), rect.Width, rect.Height));
            }
            catch
            {
                // 枚举失败不阻塞其他窗口
            }

            return true;
        }, IntPtr.Zero);

        return result
            .OrderBy(w => w.ProcessName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(w => w.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static string GetProcessName(uint pid)
    {
        try
        {
            return Process.GetProcessById((int)pid).ProcessName;
        }
        catch
        {
            return "unknown";
        }
    }
}
