using System.IO;

namespace RocoRecorder.Capture;

/// <summary>
/// T7：录像文件命名。模板 `{game}_{yyyyMMdd_HHmmss}`，文件名冲突时追加序号。
/// </summary>
public static class Naming
{
    public static string Sanitize(string? name)
    {
        var value = (name ?? string.Empty).Trim();
        foreach (var c in Path.GetInvalidFileNameChars())
        {
            value = value.Replace(c, '_');
        }

        value = value.Trim(' ', '.');
        if (value.Length > 40)
        {
            value = value[..40].Trim();
        }

        return string.IsNullOrEmpty(value) ? "录制" : value;
    }

    /// <summary>在目标目录下生成不冲突的 .mkv/.mp4 路径。</summary>
    public static (string Mkv, string Mp4) CreatePaths(string outputDirectory, string game, DateTime? now = null)
    {
        var stamp = (now ?? DateTime.Now).ToString("yyyyMMdd_HHmmss");
        var stem = $"{Sanitize(game)}_{stamp}";

        for (var index = 1; index < 1000; index++)
        {
            var candidate = index == 1 ? stem : $"{stem}_{index}";
            var mkv = Path.Combine(outputDirectory, candidate + ".mkv");
            var mp4 = Path.Combine(outputDirectory, candidate + ".mp4");
            if (!File.Exists(mkv) && !File.Exists(mp4))
            {
                return (mkv, mp4);
            }
        }

        var fallback = $"{stem}_{Environment.TickCount}";
        return (Path.Combine(outputDirectory, fallback + ".mkv"),
                Path.Combine(outputDirectory, fallback + ".mp4"));
    }
}
