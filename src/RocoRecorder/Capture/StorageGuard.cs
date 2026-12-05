using System.IO;

namespace RocoRecorder.Capture;

/// <summary>
/// T7：磁盘空间守护。开始前 &lt;2 GB 警告、&lt;1 GB 拒绝；录制中 &lt;1 GB 自动停止。
/// </summary>
public static class StorageGuard
{
    public const long WarnBytes = 2L * 1024 * 1024 * 1024;
    public const long RefuseBytes = 1L * 1024 * 1024 * 1024;

    /// <summary>返回目录所在卷的可用字节数；拿不到时返回 null（不阻断录制）。</summary>
    public static long? GetFreeBytes(string directory)
    {
        try
        {
            var full = Path.GetFullPath(directory);
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root))
            {
                return null;
            }

            return new DriveInfo(root).AvailableFreeSpace;
        }
        catch
        {
            return null;
        }
    }

    public static string Format(long bytes)
    {
        var gb = bytes / (1024.0 * 1024 * 1024);
        if (gb >= 1)
        {
            return $"{gb:F1} GB";
        }

        return $"{bytes / (1024.0 * 1024):F0} MB";
    }

    /// <summary>按“0.07 bit/像素/帧”粗估每分钟体积；仅用于开始前提示。</summary>
    public static string EstimatedUsagePerMinute(int width, int height, int fps)
    {
        var bitsPerSecond = width * (double)height * fps * 0.07;
        var mbPerMinute = bitsPerSecond / 8 / 1024 / 1024 * 60;
        return $"{mbPerMinute:F0} MB/分钟";
    }
}
