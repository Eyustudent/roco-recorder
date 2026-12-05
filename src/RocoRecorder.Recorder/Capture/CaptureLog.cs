using System.IO;

namespace RocoRecorder.Capture;

/// <summary>
/// 捕获诊断日志：优先写 %LOCALAPPDATA%\RocoRecorder\capture.log，
/// 不可写时依次回退到 exe 目录、临时目录，保证受限环境下也能留下线索。
/// </summary>
internal static class CaptureLog
{
    private static readonly object Gate = new();

    public static void Write(string message)
    {
        var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}{Environment.NewLine}";
        foreach (var path in Candidates())
        {
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.AppendAllText(path, line);
                }

                return;
            }
            catch
            {
                // 尝试下一个候选位置
            }
        }
    }

    private static IEnumerable<string> Candidates()
    {
        yield return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RocoRecorder", "capture.log");
        yield return Path.Combine(AppContext.BaseDirectory, "capture.log");
        yield return Path.Combine(Path.GetTempPath(), "RocoRecorder-capture.log");
    }
}
