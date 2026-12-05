using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RocoRecorder.Compendium;

/// <summary>layout@1：图鉴内容区的画布与卡片坐标；980 以下由画布回退到流式布局。</summary>
public sealed class CompendiumLayout
{
    public const string Schema = "layout@1";

    [JsonPropertyName("schema")]
    public string SchemaName { get; set; } = Schema;

    public LayoutCanvas Canvas { get; set; } = new();

    public double FlowBreakpoint { get; set; } = 840;

    public double Gap { get; set; } = 12;

    public double FlowListWidth { get; set; } = 356;

    public List<string> FlowOrder { get; set; } = ["list", "hero", "abilities", "evolution", "variants", "skills", "source"];

    public List<LayoutItem> Items { get; set; } = [];

    public LayoutItem? Find(string id) =>
        Items.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));

    public static CompendiumLayout CreateDefault()
    {
        var layout = new CompendiumLayout
        {
            Canvas = new LayoutCanvas { Width = 846, Height = 688 },
            FlowBreakpoint = 840,
            Gap = 12,
            FlowListWidth = 356,
            Items =
            [
                new LayoutItem { Id = "list", X = 0, Y = 0, W = 356, H = 660, Z = 0, Locked = true },
                new LayoutItem { Id = "hero", X = 372, Y = 0, W = 474, H = 660, Z = 1 },
                new LayoutItem { Id = "abilities", X = 372, Y = 672, W = 474, H = 140, Z = 2 },
                new LayoutItem { Id = "evolution", X = 372, Y = 824, W = 474, H = 160, Z = 3 },
                new LayoutItem { Id = "variants", X = 372, Y = 996, W = 474, H = 136, Z = 4 },
                new LayoutItem { Id = "skills", X = 372, Y = 1144, W = 474, H = 430, Z = 5 },
                new LayoutItem { Id = "source", X = 372, Y = 1586, W = 474, H = 28, Z = 6 },
            ],
        };
        return layout;
    }

    /// <summary>补齐缺项、限制非法尺寸，避免配置把界面弄坏。</summary>
    public CompendiumLayout Normalize()
    {
        var fallback = CreateDefault();
        Canvas ??= fallback.Canvas;
        if (Canvas.Width < 640)
        {
            Canvas.Width = fallback.Canvas.Width;
        }

        if (Canvas.Height < 400)
        {
            Canvas.Height = fallback.Canvas.Height;
        }

        if (FlowBreakpoint < 720 || FlowBreakpoint > 1100)
        {
            FlowBreakpoint = fallback.FlowBreakpoint;
        }

        if (Gap < 0 || Gap > 40)
        {
            Gap = fallback.Gap;
        }

        if (FlowListWidth < 280 || FlowListWidth > 460)
        {
            FlowListWidth = fallback.FlowListWidth;
        }

        Items ??= [];
        foreach (var item in fallback.Items)
        {
            if (Find(item.Id) is null)
            {
                Items.Add(item);
            }
        }

        foreach (var item in Items)
        {
            item.W = Math.Clamp(item.W, 240, Canvas.Width);
            item.H = Math.Clamp(item.H, 24, 4000);
            item.X = Math.Clamp(item.X, 0, Math.Max(0, Canvas.Width - 80));
            item.Y = Math.Clamp(item.Y, 0, 4000);
            item.Z = Math.Clamp(item.Z, 0, 100);
        }

        FlowOrder ??= fallback.FlowOrder;
        return this;
    }
}

public sealed class LayoutCanvas
{
    public double Width { get; set; } = 878;

    public double Height { get; set; } = 688;
}

public sealed class LayoutItem
{
    public string Id { get; set; } = "";

    public double X { get; set; }

    public double Y { get; set; }

    public double W { get; set; } = 300;

    public double H { get; set; } = 200;

    public int Z { get; set; }

    public bool Visible { get; set; } = true;

    public bool Locked { get; set; }
}

public static class LayoutStore
{
    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "ui", "layout.json");

    public static CompendiumLayout Load(string? explicitPath = null)
    {
        var path = Resolve(explicitPath);
        if (path is null)
        {
            return CompendiumLayout.CreateDefault();
        }

        try
        {
            var json = File.ReadAllText(path);
            var layout = JsonSerializer.Deserialize<CompendiumLayout>(json, JsonOptions);
            if (layout is null ||
                (!string.IsNullOrWhiteSpace(layout.SchemaName) &&
                 !string.Equals(layout.SchemaName, CompendiumLayout.Schema, StringComparison.OrdinalIgnoreCase)))
            {
                return CompendiumLayout.CreateDefault();
            }

            return layout.Normalize();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return CompendiumLayout.CreateDefault();
        }
    }

    public static string? Resolve(string? explicitPath = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath) && File.Exists(explicitPath))
        {
            return explicitPath;
        }

        if (File.Exists(DefaultPath))
        {
            return DefaultPath;
        }

        var fallback = Path.Combine(AppContext.BaseDirectory, "layout.json");
        return File.Exists(fallback) ? fallback : null;
    }

    /// <summary>保存布局；旧文件先备份，再写临时文件原子替换。返回备份路径（无旧文件时为空）。</summary>
    public static string Save(string path, CompendiumLayout layout)
    {
        layout.Normalize();
        var full = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(directory);

        string backup = "";
        if (File.Exists(full))
        {
            backup = $"{full}.backup-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Copy(full, backup, overwrite: true);
        }

        var temp = full + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(layout, JsonWriteOptions));
        File.Move(temp, full, overwrite: true);
        return backup;
    }

    private static readonly JsonSerializerOptions JsonWriteOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };
}
