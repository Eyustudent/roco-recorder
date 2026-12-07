using System.Diagnostics;
using System.Text;
using RocoRecorder.Interop;

namespace RocoRecorder.Capture;

public sealed record WindowInfo(IntPtr Handle, string Title, string ProcessName, int Width, int Height, bool IsMinimized = false)
{
    public string Display => $"{Title}  —  {ProcessName}  ({Width}×{Height})" + (IsMinimized ? "  ·  最小化" : "");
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
                var minimized = NativeMethods.IsIconic(hWnd);
                if (!NativeMethods.IsWindowVisible(hWnd) && !minimized)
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

                if (!NativeMethods.GetWindowRect(hWnd, out var rect))
                {
                    return true;
                }

                // 最小化窗口的 GetWindowRect 只有任务栏缩略图大小（常见 158×26），
                // 不能用高度过滤，否则游戏/启动器会从列表里消失。
                if (minimized ? rect.Width < 64 : (rect.Width < 64 || rect.Height < 64))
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

                result.Add(new WindowInfo(hWnd, text, GetProcessName(pid), rect.Width, rect.Height, minimized));
            }
            catch
            {
                // 枚举失败不阻塞其他窗口
            }

            return true;
        }, IntPtr.Zero);

        return result
            .OrderBy(w => w.IsMinimized)
            .ThenBy(w => w.ProcessName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(w => w.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// 取消最小化，但强制回到普通窗口尺寸，且不激活窗口。
    /// 直接用 SW_RESTORE 时，如果窗口最小化前是最大化状态，会恢复成最大化。
    /// </summary>
    public static bool Restore(WindowInfo window)
    {
        var placement = new NativeMethods.WindowPlacement
        {
            Length = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.WindowPlacement>(),
        };

        if (NativeMethods.GetWindowPlacement(window.Handle, ref placement))
        {
            const int swShowNoActivate = 4;
            placement.ShowCmd = swShowNoActivate;
            if (NativeMethods.SetWindowPlacement(window.Handle, ref placement))
            {
                return true;
            }
        }

        // 兜底：只显示，不激活；仍比 SW_RESTORE 更不容易触发“最大化恢复”。
        return NativeMethods.ShowWindow(window.Handle, 4);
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
