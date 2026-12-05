using System.Windows.Media;

namespace RocoRecorder.Compendium;

/// <summary>18 种属性的徽章配色（官方图鉴属性名）。</summary>
public static class TypePalette
{
    private static readonly Dictionary<string, Brush> Brushes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["普通"] = Make("#8D8D8D"),
        ["草"] = Make("#4E9E52"),
        ["火"] = Make("#D9563F"),
        ["水"] = Make("#3A82C4"),
        ["光"] = Make("#C9A227"),
        ["暗"] = Make("#5B4A7A"),
        ["冰"] = Make("#4FA3B8"),
        ["电"] = Make("#C9A227"),
        ["地"] = Make("#9A7B4F"),
        ["翼"] = Make("#6E9BC4"),
        ["毒"] = Make("#8C4E9E"),
        ["虫"] = Make("#7C9A3E"),
        ["龙"] = Make("#4B5FA8"),
        ["幻"] = Make("#A85C9E"),
        ["萌"] = Make("#D07A9B"),
        ["武"] = Make("#B0523E"),
        ["幽"] = Make("#6B5A9E"),
        ["恶"] = Make("#4A4A4A"),
        ["机械"] = Make("#6D7B86"),
    };

    private static readonly Brush Fallback = Make("#555555");

    public static Brush Brush(string? type) =>
        type is not null && Brushes.TryGetValue(type, out var brush) ? brush : Fallback;

    private static Brush Make(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
