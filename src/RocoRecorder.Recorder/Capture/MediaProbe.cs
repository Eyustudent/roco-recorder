using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace RocoRecorder.Capture;

/// <summary>T8：录制结束后快速校验（可解析、时长 &gt; 0、是否含音轨）。</summary>
public static class MediaProbe
{
    public sealed record Result(bool Ok, double DurationSeconds, bool HasAudio, string? Error);

    public static Result Check(string file)
    {
        try
        {
            var ffprobe = Recorder.FindFfprobe(Recorder.FindFfmpeg(null));
            if (ffprobe is null)
            {
                // 没有 ffprobe 时不阻断：按文件非空视为可播放。
                var size = new FileInfo(file).Length;
                return size > 0
                    ? new Result(true, 0, false, null)
                    : new Result(false, 0, false, "文件为空");
            }

            var psi = new ProcessStartInfo(ffprobe,
                $"-v error -show_entries stream=codec_type,duration -of json \"{file}\"")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return new Result(false, 0, false, "无法启动 ffprobe");
            }

            var json = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(30000);
            if (proc.ExitCode != 0)
            {
                return new Result(false, 0, false, stderr.Trim());
            }

            using var doc = JsonDocument.Parse(json);
            var duration = 0d;
            var hasAudio = false;
            foreach (var stream in doc.RootElement.GetProperty("streams").EnumerateArray())
            {
                var type = stream.TryGetProperty("codec_type", out var t) ? t.GetString() : null;
                if (type == "audio")
                {
                    hasAudio = true;
                }

                if (stream.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.String &&
                    double.TryParse(d.GetString(), System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var value))
                {
                    duration = Math.Max(duration, value);
                }
            }

            return new Result(duration > 0, duration, hasAudio, null);
        }
        catch (Exception ex)
        {
            return new Result(false, 0, false, ex.Message);
        }
    }
}
