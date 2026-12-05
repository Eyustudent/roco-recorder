using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RocoRecorder.Studio;

/// <summary>一张精灵图标的当前状态（路径、尺寸、缩略图）。</summary>
public sealed class StudioImageEntry
{
    private readonly StudioImageLibrary _library;

    public StudioImageEntry(StudioImageLibrary library, DraftSpirit spirit)
    {
        _library = library;
        Spirit = spirit;
        RelativePath = string.IsNullOrWhiteSpace(spirit.Icon) ? $"icons/{spirit.Id}.png" : spirit.Icon!;
        Refresh();
    }

    public DraftSpirit Spirit { get; }

    public string Id => Spirit.Id;

    public string Name => Spirit.Name;

    public string DexLabel => $"NO.{Spirit.DexNo:000}";

    public int DexNo => Spirit.DexNo;

    public string FormLabel => string.IsNullOrWhiteSpace(Spirit.FormName) ? "" : Spirit.FormName!;

    public string RelativePath { get; private set; }

    public string FullPath => Path.Combine(_library.DataDirectory, RelativePath.Replace('/', Path.DirectorySeparatorChar));

    public bool Exists { get; private set; }

    public long FileSize { get; private set; }

    public int PixelWidth { get; private set; }

    public int PixelHeight { get; private set; }

    public BitmapImage? Thumbnail { get; private set; }

    public string Status => !Exists ? "缺失" : PixelWidth < 256 || PixelHeight < 256 ? "低清" : "";

    public bool IsMissing => !Exists;

    public bool IsLowRes => Exists && (PixelWidth < 256 || PixelHeight < 256);

    public string Detail => Exists
        ? $"{PixelWidth}×{PixelHeight} · {FileSize / 1024.0:0.#} KB · {RelativePath}"
        : $"缺失 · 预期 {RelativePath}";

    public void Refresh()
    {
        Exists = File.Exists(FullPath);
        Thumbnail = null;
        FileSize = 0;
        PixelWidth = 0;
        PixelHeight = 0;

        if (!Exists)
        {
            return;
        }

        try
        {
            FileSize = new FileInfo(FullPath).Length;
            using var stream = File.OpenRead(FullPath);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var frame = decoder.Frames[0];
            PixelWidth = frame.PixelWidth;
            PixelHeight = frame.PixelHeight;

            var thumb = new BitmapImage();
            thumb.BeginInit();
            thumb.CacheOption = BitmapCacheOption.OnLoad;
            thumb.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            thumb.DecodePixelWidth = 64;
            thumb.UriSource = new Uri(FullPath, UriKind.Absolute);
            thumb.EndInit();
            thumb.Freeze();
            Thumbnail = thumb;
        }
        catch (Exception)
        {
            // 损坏图片保留“存在”状态，但尺寸未知。
        }
    }

    public void SetRelativePath(string relative)
    {
        RelativePath = relative;
        Refresh();
    }
}

/// <summary>E4 图片库：读取、备份、替换、批量导入与恢复。</summary>
public sealed class StudioImageLibrary
{
    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".webp", ".bmp"];

    private readonly string _backupStamp;

    public StudioImageLibrary(string dataDirectory, DraftPackage draft)
    {
        DataDirectory = dataDirectory;
        IconDirectory = Path.Combine(dataDirectory, "icons");
        BackupRoot = Path.Combine(dataDirectory, "icons-backup");
        _backupStamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        Entries = draft.Spirits.Select(spirit => new StudioImageEntry(this, spirit)).ToList();
    }

    public string DataDirectory { get; }

    public string IconDirectory { get; }

    public string BackupRoot { get; }

    public List<StudioImageEntry> Entries { get; }

    public string BackupDirectory => Path.Combine(BackupRoot, _backupStamp);

    public static BitmapSource LoadBitmap(string path)
    {
        using var stream = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0];
        frame.Freeze();
        return frame;
    }

    public static BitmapSource CenterCrop256(BitmapSource source)
    {
        var side = Math.Min(source.PixelWidth, source.PixelHeight);
        var x = (source.PixelWidth - side) / 2;
        var y = (source.PixelHeight - side) / 2;
        var cropped = new CroppedBitmap(source, new System.Windows.Int32Rect(x, y, side, side));
        if (side == 256)
        {
            cropped.Freeze();
            return cropped;
        }

        var scaled = new TransformedBitmap(cropped, new ScaleTransform(256.0 / side, 256.0 / side));
        scaled.Freeze();
        return scaled;
    }

    public static void SavePng(BitmapSource bitmap, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    public string Replace(StudioImageEntry entry, BitmapSource bitmap)
    {
        var relative = string.IsNullOrWhiteSpace(entry.Spirit.Icon)
            ? $"icons/{entry.Spirit.Id}.png"
            : entry.Spirit.Icon!;
        var target = Path.Combine(DataDirectory, relative.Replace('/', Path.DirectorySeparatorChar));
        Backup(target);
        SavePng(bitmap, target);
        if (!string.Equals(entry.Spirit.Icon, relative, StringComparison.Ordinal))
        {
            entry.Spirit.SetIcon(relative);
        }

        entry.SetRelativePath(relative);
        return target;
    }

    public bool RestoreLatest(StudioImageEntry entry)
    {
        var file = Path.GetFileName(entry.FullPath);
        if (!Directory.Exists(BackupRoot))
        {
            return false;
        }

        var latest = Directory.GetDirectories(BackupRoot)
            .OrderByDescending(path => Path.GetFileName(path), StringComparer.Ordinal)
            .FirstOrDefault();
        if (latest is null)
        {
            return false;
        }

        var source = Path.Combine(latest, file);
        if (!File.Exists(source))
        {
            return false;
        }

        Directory.CreateDirectory(IconDirectory);
        File.Copy(source, entry.FullPath, overwrite: true);
        entry.Refresh();
        return true;
    }

    public int RestoreAllLatest()
    {
        if (!Directory.Exists(BackupRoot))
        {
            return 0;
        }

        var latest = Directory.GetDirectories(BackupRoot)
            .OrderByDescending(path => Path.GetFileName(path), StringComparer.Ordinal)
            .FirstOrDefault();
        if (latest is null)
        {
            return 0;
        }

        var count = 0;
        foreach (var source in Directory.GetFiles(latest, "*.*", SearchOption.TopDirectoryOnly)
                     .Where(path => ImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant())))
        {
            var target = Path.Combine(IconDirectory, Path.GetFileName(source));
            File.Copy(source, target, overwrite: true);
            count++;
        }

        foreach (var entry in Entries)
        {
            entry.Refresh();
        }

        return count;
    }

    public BatchImportReport BatchImport(string folder, IProgress<(int Done, int Total, string Name)>? progress,
        CancellationToken cancellationToken = default)
    {
        var report = new BatchImportReport();
        var files = Directory.GetFiles(folder, "*.*", SearchOption.TopDirectoryOnly)
            .Where(path => ImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant()))
            .ToList();
        var index = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            var key = Path.GetFileNameWithoutExtension(file);
            index.TryAdd(key, file);
        }

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var done = 0;
        foreach (var entry in Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            done++;
            progress?.Report((done, Entries.Count, entry.Name));

            var file = FindSource(entry, index);
            if (file is null)
            {
                report.Failures.Add($"{entry.Name}（{entry.Id}）：未找到匹配图片");
                continue;
            }

            if (!used.Add(file))
            {
                report.Failures.Add($"{Path.GetFileName(file)}：已被其他形态使用");
                continue;
            }

            try
            {
                var source = LoadBitmap(file);
                var square = CenterCrop256(source);
                Replace(entry, square);
                report.Succeeded++;
            }
            catch (Exception ex)
            {
                report.Failures.Add($"{Path.GetFileName(file)}：{ex.Message}");
            }
        }

        report.Scanned = files.Count;
        return report;
    }

    public void ExportFailures(string path, BatchImportReport report)
    {
        var lines = new List<string>
        {
            $"批量导入失败清单 {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
            $"扫描 {report.Scanned} 张，成功 {report.Succeeded} 张，失败 {report.Failures.Count} 项",
            ""
        };
        lines.AddRange(report.Failures);
        File.WriteAllLines(path, lines);
    }

    private void Backup(string target)
    {
        if (!File.Exists(target))
        {
            return;
        }

        Directory.CreateDirectory(BackupDirectory);
        File.Copy(target, Path.Combine(BackupDirectory, Path.GetFileName(target)), overwrite: true);
    }

    private static string? FindSource(StudioImageEntry entry, IReadOnlyDictionary<string, string> index)
    {
        var iconBase = Path.GetFileNameWithoutExtension(entry.RelativePath);
        var candidates = new[]
        {
            entry.Id,
            iconBase,
            $"NO.{entry.DexNo:000}",
            entry.DexNo.ToString("000"),
            entry.DexNo.ToString(),
            entry.Name
        };

        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate) && index.TryGetValue(candidate, out var path))
            {
                return path;
            }
        }

        return null;
    }
}

public sealed class BatchImportReport
{
    public int Scanned { get; set; }

    public int Succeeded { get; set; }

    public List<string> Failures { get; } = [];
}
