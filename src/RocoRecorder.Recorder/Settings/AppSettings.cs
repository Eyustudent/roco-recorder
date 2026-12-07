using System.IO;
using System.Text.Json;

namespace RocoRecorder.Settings;

public sealed class AppSettings
{
    public string OutputDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "洛克王国复盘");

    public int Fps { get; set; } = 60;

    public string LastWindowTitle { get; set; } = string.Empty;

    /// <summary>配合标题使用，区分同名的启动器与游戏窗口。</summary>
    public string LastWindowProcess { get; set; } = string.Empty;

    public bool CaptureCursor { get; set; } = true;

    /// <summary>录制时是否采集系统声音（WASAPI loopback）。</summary>
    public bool CaptureAudio { get; set; } = true;

    /// <summary>F9 / 点「开始录制」前的倒计时秒数（0 表示立即开始）。</summary>
    public int CountdownSeconds { get; set; } = 3;

    /// <summary>
    /// 关闭主窗口时是否最小化到托盘。默认 false：关闭窗口即退出进程，
    /// 避免用户以为已退出、后台仍占用单实例锁。
    /// </summary>
    public bool CloseToTray { get; set; }

    /// <summary>录制时是否显示屏幕角落的“● REC”指示窗（不会被录进画面）。</summary>
    public bool ShowIndicator { get; set; } = true;

    /// <summary>指示窗位置：TopLeft / TopRight / BottomLeft / BottomRight。</summary>
    public string IndicatorCorner { get; set; } = "TopRight";

    /// <summary>开始/停止录制时播放系统提示音。</summary>
    public bool BeepEnabled { get; set; } = true;

    /// <summary>开始/停止录制时弹出托盘系统通知。</summary>
    public bool NotifyEnabled { get; set; } = true;

    /// <summary>停止后自动把 MKV 转封装为 MP4（失败保留 MKV）。</summary>
    public bool ConvertToMp4 { get; set; } = true;

    /// <summary>视频目标码率（kbps）。1080p60 建议 8000–12000，越高越清晰、文件越大。</summary>
    public int VideoBitrateKbps { get; set; } = 8000;

    /// <summary>录制分辨率高度：0 = 原始窗口尺寸，1080/720/480 = 缩放到该高度（不放大）。</summary>
    public int RecordHeight { get; set; }
}

public static class SettingsStore
{
    /// <summary>测试用：把配置目录重定向到临时目录，避免污染真实用户配置。</summary>
    internal static string? DirectoryOverride { get; set; }

    private static string DirectoryPath => string.IsNullOrEmpty(DirectoryOverride)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RocoRecorder")
        : DirectoryOverride!;

    /// <summary>设置与崩溃日志所在目录（供“打开配置目录”使用）。</summary>
    public static string ConfigDirectory => DirectoryPath;

    private static string FilePath => Path.Combine(DirectoryPath, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions) ?? new AppSettings();
            }
        }
        catch
        {
            // 配置损坏时回退默认值
        }

        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(settings, JsonOptions));
        }
        catch
        {
            // 受限环境（低完整性/只读配置目录）可能写不了用户配置；
            // 写失败不应影响预览和录制，仅在本次会话内保留设置。
        }
    }
}
