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

    /// <summary>列表页画布：只承载物种列表卡片。</summary>
    public LayoutCanvas ListCanvas { get; set; } = new() { Width = 846, Height = 688 };

    public double FlowBreakpoint { get; set; } = 840;

    public double Gap { get; set; } = 12;

    public double FlowListWidth { get; set; } = 356;

    public string StartPage { get; set; } = "list";

    public List<string> FlowOrder { get; set; } =
        ["hero", "abilities", "evolution", "variants", "skills", "source"];

    public List<string> ListFlowOrder { get; set; } = ["list"];

    public List<LayoutItem> Items { get; set; } = [];

    public List<LayoutItem> ListItems { get; set; } = [];

    /// <summary>卡内子元素偏移：相对卡片内容原位置的平移量，单位 px。</summary>
    public List<LayoutElement> Elements { get; set; } = [];

    public LayoutElement? FindElement(string card, string element) =>
        Elements.FirstOrDefault(item =>
            string.Equals(item.Card, card, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(item.Element, element, StringComparison.OrdinalIgnoreCase));

    public LayoutElement EnsureElement(string card, string element)
    {
        var placement = FindElement(card, element);
        if (placement is null)
        {
            placement = new LayoutElement { Card = card, Element = element };
            Elements.Add(placement);
        }

        return placement;
    }

    public IReadOnlyList<LayoutItem> ItemsFor(string page) =>
        string.Equals(page, "list", StringComparison.OrdinalIgnoreCase) ? ListItems : Items;

    public LayoutCanvas CanvasFor(string page) =>
        string.Equals(page, "list", StringComparison.OrdinalIgnoreCase) ? ListCanvas : Canvas;

    public LayoutItem? Find(string id, string? page = null) =>
        (page is null ? Items.Concat(ListItems) : ItemsFor(page))
        .FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));

    public static CompendiumLayout CreateDefault()
    {
        var layout = new CompendiumLayout
        {
            Canvas = new LayoutCanvas { Width = 846, Height = 1668 },
            ListCanvas = new LayoutCanvas { Width = 846, Height = 688 },
            FlowBreakpoint = 840,
            Gap = 12,
            FlowListWidth = 356,
            StartPage = "list",
            Items =
            [
                new LayoutItem { Id = "hero", X = 0, Y = 0, W = 846, H = 700, Z = 1 },
                new LayoutItem { Id = "abilities", X = 0, Y = 712, W = 846, H = 140, Z = 2 },
                new LayoutItem { Id = "evolution", X = 0, Y = 864, W = 846, H = 160, Z = 3 },
                new LayoutItem { Id = "variants", X = 0, Y = 1036, W = 846, H = 136, Z = 4 },
                new LayoutItem { Id = "skills", X = 0, Y = 1184, W = 846, H = 430, Z = 5 },
                new LayoutItem { Id = "source", X = 0, Y = 1626, W = 846, H = 28, Z = 6 },
            ],
            ListItems =
            [
                new LayoutItem { Id = "list", X = 0, Y = 0, W = 846, H = 688, Z = 0, Locked = true },
            ],
        };
        return layout;
    }

    /// <summary>补齐缺项、限制非法尺寸，避免配置把界面弄坏。</summary>
    public CompendiumLayout Normalize()
    {
        var fallback = CreateDefault();
        Canvas ??= fallback.Canvas;
        ListCanvas ??= fallback.ListCanvas;
        if (Canvas.Width < 640)
        {
            Canvas.Width = fallback.Canvas.Width;
        }

        if (Canvas.Height < 400)
        {
            Canvas.Height = fallback.Canvas.Height;
        }

        if (ListCanvas.Width < 640)
        {
            ListCanvas.Width = fallback.ListCanvas.Width;
        }

        if (ListCanvas.Height < 400)
        {
            ListCanvas.Height = fallback.ListCanvas.Height;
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

        // E6 及以前的单页布局：把左侧 list 拆成独立列表页，详情卡片改成整宽。
        if (ListItems is null || ListItems.Count == 0)
        {
            var legacyList = Items.FirstOrDefault(item => string.Equals(item.Id, "list", StringComparison.OrdinalIgnoreCase));
            var legacyDetail = Items.Any(item => string.Equals(item.Id, "hero", StringComparison.OrdinalIgnoreCase)
                                                 && Math.Abs(item.X - 372) < 1);
            if (legacyList is not null && legacyDetail)
            {
                ListItems =
                [
                    new LayoutItem
                    {
                        Id = "list", X = 0, Y = 0, W = Canvas.Width, H = Canvas.Height,
                        Z = 0, Locked = true,
                    },
                ];
                Items.Remove(legacyList);
                foreach (var item in Items)
                {
                    if (Math.Abs(item.X - 372) < 1)
                    {
                        item.X = 0;
                    }

                    if (Math.Abs(item.W - 474) < 1)
                    {
                        item.W = Canvas.Width;
                    }
                }
            }
            else
            {
                ListItems = fallback.ListItems;
            }
        }

        foreach (var item in fallback.Items)
        {
            if (Items.All(candidate => !string.Equals(candidate.Id, item.Id, StringComparison.OrdinalIgnoreCase)))
            {
                Items.Add(item);
            }
        }

        foreach (var item in fallback.ListItems)
        {
            if (ListItems.All(candidate => !string.Equals(candidate.Id, item.Id, StringComparison.OrdinalIgnoreCase)))
            {
                ListItems.Add(item);
            }
        }

        NormalizePage(Items, Canvas, detailPage: true);
        NormalizePage(ListItems, ListCanvas, detailPage: false);

        Elements ??= [];
        Elements.RemoveAll(item => string.IsNullOrWhiteSpace(item.Card) || string.IsNullOrWhiteSpace(item.Element));
        foreach (var item in Elements)
        {
            item.X = Math.Clamp(item.X, -800, 800);
            item.Y = Math.Clamp(item.Y, -800, 800);
            if (Math.Abs(item.X) < 0.01)
            {
                item.X = 0;
            }

            if (Math.Abs(item.Y) < 0.01)
            {
                item.Y = 0;
            }
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Elements.RemoveAll(item => !seen.Add(item.Card + "/" + item.Element));

        FlowOrder ??= fallback.FlowOrder;
        ListFlowOrder ??= fallback.ListFlowOrder;
        if (StartPage is not ("list" or "detail"))
        {
            StartPage = fallback.StartPage;
        }

        return this;
    }

    private static void NormalizePage(List<LayoutItem> items, LayoutCanvas canvas, bool detailPage)
    {
        foreach (var item in items)
        {
            item.Kind = string.IsNullOrWhiteSpace(item.Kind) ? "card" : item.Kind.Trim().ToLowerInvariant();
            var isCard = item.Kind == "card";
            item.W = Math.Clamp(item.W, isCard ? (detailPage ? 240 : 280) : 16, canvas.Width);
            item.H = Math.Clamp(item.H, isCard ? (detailPage ? 24 : 300) : 16, 4000);
            item.X = Math.Clamp(item.X, 0, Math.Max(0, canvas.Width - 80));
            item.Y = Math.Clamp(item.Y, 0, 4000);
            item.Z = Math.Clamp(item.Z, 0, 100);
            item.Rotation = Math.Clamp(item.Rotation, -180, 180);
            item.Scale = Math.Clamp(item.Scale <= 0 ? 1 : item.Scale, 0.2, 3);
        }

        var bottom = 400d;
        foreach (var item in items)
        {
            bottom = Math.Max(bottom, item.Y + item.H);
        }

        if (canvas.Height < bottom)
        {
            canvas.Height = bottom;
        }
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

    /// <summary>card（内置卡片）或 text/rect/button/image/data（自主创建）。</summary>
    public string Kind { get; set; } = "card";

    public double X { get; set; }

    public double Y { get; set; }

    public double W { get; set; } = 300;

    public double H { get; set; } = 200;

    public int Z { get; set; }

    public bool Visible { get; set; } = true;

    public bool Locked { get; set; }

    public double Rotation { get; set; }

    public double Scale { get; set; } = 1;

    public string Text { get; set; } = "";

    public string Background { get; set; } = "#00000000";

    public string Foreground { get; set; } = "#1D1D1B";

    public double FontSize { get; set; } = 14;

    public string ImagePath { get; set; } = "";

    public string DataBinding { get; set; } = "";
}

/// <summary>layout@1 的卡内子元素偏移；用于把雷达、按钮、文字在卡片内自由挪动。</summary>
public sealed class LayoutElement
{
    public string Card { get; set; } = "";

    public string Element { get; set; } = "";

    public double X { get; set; }

    public double Y { get; set; }

    public bool Hidden { get; set; }

    public double Rotation { get; set; }

    public double Scale { get; set; } = 1;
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
            using var document = JsonDocument.Parse(json);
            var schema = document.RootElement.TryGetProperty("schema", out var schemaElement)
                ? schemaElement.GetString()
                : null;

            if (string.Equals(schema, LayoutDocument.Schema, StringComparison.OrdinalIgnoreCase))
            {
                var tree = JsonSerializer.Deserialize<LayoutDocument>(json, JsonOptions);
                return tree is null ? CompendiumLayout.CreateDefault() : tree.ToLayout();
            }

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
        File.WriteAllText(temp, JsonSerializer.Serialize(LayoutDocument.FromLayout(layout), JsonWriteOptions));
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
