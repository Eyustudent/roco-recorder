using System.Diagnostics;
using System.IO;
using RocoRecorder.Compendium;
using RocoRecorder.Data;

namespace RocoRecorder.Studio;

/// <summary>只读工作区：一个发布目录（data/compendium.json + data/icons + ui/*.json）。</summary>
public sealed class StudioWorkspace
{
    private StudioWorkspace(string root, CompendiumSnapshot snapshot, ThemeConfig theme, CompendiumLayout layout,
        bool themeFromFile, bool layoutFromFile, long loadMilliseconds)
    {
        Root = root;
        Snapshot = snapshot;
        Theme = theme;
        Layout = layout;
        ThemeFromFile = themeFromFile;
        LayoutFromFile = layoutFromFile;
        LoadMilliseconds = loadMilliseconds;
    }

    public string Root { get; }

    public CompendiumSnapshot Snapshot { get; }

    public ThemeConfig Theme { get; }

    public CompendiumLayout Layout { get; }

    public bool ThemeFromFile { get; }

    public bool LayoutFromFile { get; }

    public long LoadMilliseconds { get; }

    public string DataPath => Snapshot.SourcePath ?? Path.Combine(Root, "data", "compendium.json");

    public static StudioWorkspace Load(string root)
    {
        root = Path.GetFullPath(root);
        var dataPath = Path.Combine(root, "data", "compendium.json");
        if (!File.Exists(dataPath))
        {
            dataPath = Path.Combine(root, "compendium.json");
        }

        if (!File.Exists(dataPath))
        {
            throw new FileNotFoundException(
                "工作区缺少 data/compendium.json。请选择包含 data 与 ui 目录的发布目录。", dataPath);
        }

        var stopwatch = Stopwatch.StartNew();
        var snapshot = CompendiumStore.Load(dataPath);
        stopwatch.Stop();
        if (!snapshot.HasData || snapshot.Catalog is null)
        {
            throw new InvalidDataException("数据包无法加载：" + snapshot.Status);
        }

        var themePath = Path.Combine(root, "ui", "theme.json");
        var layoutPath = Path.Combine(root, "ui", "layout.json");
        var themeFromFile = File.Exists(themePath);
        var layoutFromFile = File.Exists(layoutPath);
        var theme = themeFromFile ? ThemeStore.Load(themePath) : ThemeConfig.Defaults();
        var layout = layoutFromFile ? LayoutStore.Load(layoutPath) : CompendiumLayout.CreateDefault();

        return new StudioWorkspace(root, snapshot, theme, layout, themeFromFile, layoutFromFile,
            stopwatch.ElapsedMilliseconds);
    }

    public static string? FindDefault(string[] args)
    {
        var index = Array.IndexOf(args, "--workspace");
        if (index >= 0 && index + 1 < args.Length && Directory.Exists(args[index + 1]))
        {
            return Path.GetFullPath(args[index + 1]);
        }

        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            var directory = new DirectoryInfo(start);
            for (var i = 0; i < 10 && directory is not null; i++)
            {
                var candidate = Path.Combine(directory.FullName, "artifacts", "t12", "publish");
                if (File.Exists(Path.Combine(candidate, "data", "compendium.json")))
                {
                    return candidate;
                }

                directory = directory.Parent;
            }
        }

        return null;
    }
}
