using System.Diagnostics;
using System.IO;

namespace RocoRecorder.Capture;

/// <summary>T8：启动时扫描未完成的录像（崩溃/强杀后遗留的 MKV），修复导出为 MP4。</summary>
public static class RecoveryService
{
    /// <summary>列出目录下没有对应 MP4 的 MKV（排除 recover 子目录）。</summary>
    public static List<string> FindOrphans(string outputDirectory)
    {
        var list = new List<string>();
        try
        {
            if (!Directory.Exists(outputDirectory))
            {
                return list;
            }

            foreach (var mkv in Directory.GetFiles(outputDirectory, "*.mkv"))
            {
                var mp4 = Path.ChangeExtension(mkv, ".mp4");
                if (!File.Exists(mp4))
                {
                    list.Add(mkv);
                }
            }
        }
        catch (Exception ex)
        {
            CaptureLog.Write("recovery scan failed: " + ex.Message);
        }

        return list;
    }

    /// <summary>尝试把残留 MKV 修复导出为 MP4；失败则移到 recover/ 并返回错误。</summary>
    public static (bool Ok, string? Mp4, string? Error, string? Sha256) Recover(string mkv, string outputDirectory)
    {
        var mp4 = Path.ChangeExtension(mkv, ".mp4");
        try
        {
            var ffmpeg = Recorder.FindFfmpeg(null);
            if (ffmpeg is null)
            {
                return (false, null, "未找到 ffmpeg", null);
            }

            var psi = new ProcessStartInfo(ffmpeg,
                $"-y -hide_banner -loglevel error -i \"{mkv}\" -c copy -movflags +faststart \"{mp4}\"")
            {
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            string stderr;
            using (var proc = Process.Start(psi))
            {
                if (proc is null)
                {
                    return (false, null, "无法启动 ffmpeg", null);
                }

                stderr = proc.StandardError.ReadToEnd();
                if (!proc.WaitForExit(180000) || proc.ExitCode != 0)
                {
                    throw new InvalidOperationException("ffmpeg remux 失败：" + stderr.Trim());
                }
            }

            var duration = ProbeDuration(ffmpeg, mp4);
            if (duration is null || duration <= 0)
            {
                throw new InvalidOperationException("修复后的文件无法解析出有效时长");
            }

            var sha256 = ComputeSha256(mp4);
            try
            {
                File.Delete(mkv);
            }
            catch (Exception ex)
            {
                CaptureLog.Write("recovery: 删除残留 MKV 失败：" + ex.Message);
            }

            CaptureLog.Write($"recovery ok: {mkv} → {mp4} duration={duration:F1}s sha256={sha256}");
            return (true, mp4, null, sha256);
        }
        catch (Exception ex)
        {
            CaptureLog.Write("recovery failed: " + mkv + " " + ex.Message);
            var quarantine = Path.Combine(outputDirectory, "recover");
            try
            {
                Directory.CreateDirectory(quarantine);
                File.Move(mkv, Path.Combine(quarantine, Path.GetFileName(mkv)), overwrite: true);
            }
            catch
            {
                // ignored：移动失败时保留原文件
            }

            return (false, null, ex.Message, null);
        }
    }

    private static double? ProbeDuration(string ffmpeg, string file)
    {
        try
        {
            var ffprobe = Recorder.FindFfprobe(ffmpeg);
            if (ffprobe is null)
            {
                return null;
            }

            var psi = new ProcessStartInfo(ffprobe,
                $"-v error -show_entries format=duration -of default=nw=1:nk=1 \"{file}\"")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return null;
            }

            var text = proc.StandardOutput.ReadToEnd().Trim();
            proc.StandardError.ReadToEnd();
            proc.WaitForExit(30000);
            return double.TryParse(text, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : null;
        }
        catch
        {
            return null;
        }
    }

    private static string ComputeSha256(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var sha = System.Security.Cryptography.SHA256.Create();
            return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
        }
        catch
        {
            return string.Empty;
        }
    }
}
