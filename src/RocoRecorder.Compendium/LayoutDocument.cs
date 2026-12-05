using System.Text.Json.Serialization;

namespace RocoRecorder.Compendium;

/// <summary>
/// layout@2 文档：把 layout@1 的扁平卡片与卡内元素偏移组织成“页面 → 节点 → 子元素”的树。
/// 运行时仍由 <see cref="CompendiumCanvas"/> 按展平后的卡片坐标渲染，加载/保存负责树与扁平的互转。
/// </summary>
public sealed class LayoutDocument
{
    public const string Schema = "layout@2";

    [JsonPropertyName("schema")]
    public string SchemaName { get; set; } = Schema;

    public double FlowBreakpoint { get; set; } = 840;

    public double Gap { get; set; } = 12;

    public double FlowListWidth { get; set; } = 356;

    public string StartPage { get; set; } = "list";

    public List<LayoutPage> Pages { get; set; } = [];

    public static LayoutDocument FromLayout(CompendiumLayout layout) => new()
    {
        FlowBreakpoint = layout.FlowBreakpoint,
        Gap = layout.Gap,
        FlowListWidth = layout.FlowListWidth,
        StartPage = layout.StartPage,
        Pages =
        [
            BuildPage("list", layout.ListCanvas, layout.ListItems, layout.ListFlowOrder, layout),
            BuildPage("detail", layout.Canvas, layout.Items, layout.FlowOrder, layout),
        ],
    };

    /// <summary>把树展平回 layout@1 结构；元素节点进入 Elements，卡片/自定义节点进入 Items。</summary>
    public CompendiumLayout ToLayout()
    {
        var layout = new CompendiumLayout
        {
            SchemaName = Schema,
            FlowBreakpoint = FlowBreakpoint,
            Gap = Gap,
            FlowListWidth = FlowListWidth,
            StartPage = StartPage,
        };

        foreach (var page in Pages)
        {
            var isList = string.Equals(page.Id, "list", StringComparison.OrdinalIgnoreCase);
            var target = isList ? layout.ListItems : layout.Items;
            if (isList)
            {
                layout.ListCanvas = page.Canvas ?? layout.ListCanvas;
                layout.ListFlowOrder = page.FlowOrder.Count == 0 ? ["list"] : page.FlowOrder;
            }
            else
            {
                layout.Canvas = page.Canvas ?? layout.Canvas;
                layout.FlowOrder = page.FlowOrder.Count == 0 ? layout.FlowOrder : page.FlowOrder;
            }

            foreach (var node in page.Nodes)
            {
                if (string.Equals(node.Type, "element", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                target.Add(ToItem(node));
                foreach (var child in node.Children)
                {
                    if (!string.Equals(child.Type, "element", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    layout.Elements.Add(new LayoutElement
                    {
                        Card = node.Id,
                        Element = child.Element,
                        X = child.X,
                        Y = child.Y,
                        Hidden = child.Hidden,
                        Rotation = child.Rotation,
                        Scale = child.Scale,
                    });
                }
            }
        }

        if (layout.Items.Count == 0 && layout.ListItems.Count == 0)
        {
            return CompendiumLayout.CreateDefault();
        }

        return layout.Normalize();
    }

    private static LayoutPage BuildPage(
        string id,
        LayoutCanvas canvas,
        List<LayoutItem> items,
        List<string> flowOrder,
        CompendiumLayout layout)
    {
        return new LayoutPage
        {
            Id = id,
            Canvas = canvas,
            FlowOrder = [.. flowOrder],
            Nodes = items.Select(item => new LayoutNode
            {
                Id = item.Id,
                Type = item.Kind,
                X = item.X,
                Y = item.Y,
                W = item.W,
                H = item.H,
                Z = item.Z,
                Visible = item.Visible,
                Locked = item.Locked,
                Rotation = item.Rotation,
                Scale = item.Scale,
                Text = item.Text,
                Background = item.Background,
                Foreground = item.Foreground,
                FontSize = item.FontSize,
                ImagePath = item.ImagePath,
                DataBinding = item.DataBinding,
                Children = layout.Elements
                    .Where(element => string.Equals(element.Card, item.Id, StringComparison.OrdinalIgnoreCase))
                    .Select(element => new LayoutNode
                    {
                        Id = element.Element,
                        Type = "element",
                        Element = element.Element,
                        X = element.X,
                        Y = element.Y,
                        Hidden = element.Hidden,
                        Rotation = element.Rotation,
                        Scale = element.Scale,
                    })
                    .ToList(),
            }).ToList(),
        };
    }

    private static LayoutItem ToItem(LayoutNode node) => new()
    {
        Id = node.Id,
        Kind = string.IsNullOrWhiteSpace(node.Type) ? "card" : node.Type,
        X = node.X,
        Y = node.Y,
        W = node.W,
        H = node.H,
        Z = node.Z,
        Visible = node.Visible,
        Locked = node.Locked,
        Rotation = node.Rotation,
        Scale = node.Scale,
        Text = node.Text,
        Background = node.Background,
        Foreground = node.Foreground,
        FontSize = node.FontSize,
        ImagePath = node.ImagePath,
        DataBinding = node.DataBinding,
    };
}

public sealed class LayoutPage
{
    public string Id { get; set; } = "detail";

    public LayoutCanvas Canvas { get; set; } = new();

    public List<string> FlowOrder { get; set; } = [];

    public List<LayoutNode> Nodes { get; set; } = [];
}

/// <summary>layout@2 节点：卡片、自定义元素（text/rect/...）或卡内 element。</summary>
public sealed class LayoutNode
{
    public string Id { get; set; } = "";

    public string Type { get; set; } = "card";

    /// <summary>type=element 时的内置元素名（radar/prev/...）。</summary>
    public string Element { get; set; } = "";

    public double X { get; set; }

    public double Y { get; set; }

    public double W { get; set; } = 300;

    public double H { get; set; } = 200;

    public int Z { get; set; }

    public bool Visible { get; set; } = true;

    public bool Locked { get; set; }

    public bool Hidden { get; set; }

    public double Rotation { get; set; }

    public double Scale { get; set; } = 1;

    public string Text { get; set; } = "";

    public string Background { get; set; } = "#00000000";

    public string Foreground { get; set; } = "#1D1D1B";

    public double FontSize { get; set; } = 14;

    public string ImagePath { get; set; } = "";

    public string DataBinding { get; set; } = "";

    public List<LayoutNode> Children { get; set; } = [];
}
