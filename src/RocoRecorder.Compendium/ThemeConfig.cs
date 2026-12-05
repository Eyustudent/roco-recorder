using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace RocoRecorder.Compendium;

/// <summary>theme@1：只描述颜色/圆角/间距/字号，不生成 XAML。</summary>
public sealed class ThemeConfig
{
    public string Schema { get; set; } = "theme@1";

    public Dictionary<string, string> Colors { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, double> Radii { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, double> Spacing { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, double> Fonts { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public static ThemeConfig Defaults() => new()
    {
        Colors = new(StringComparer.OrdinalIgnoreCase)
        {
            ["pageBackground"] = "#1E1E1E",
            ["cardBackground"] = "#FFFFFF",
            ["cardBorder"] = "#E7E7DE",
            ["textPrimary"] = "#1D1D1B",
            ["textSecondary"] = "#5F5F57",
            ["sectionTitle"] = "#1D1D1B",
            ["accent"] = "#6FAF5F",
            ["accentHover"] = "#5C994E",
            ["navBackground"] = "#E8893C",
            ["navHover"] = "#D4772A",
            ["chipBackground"] = "#F2F2EC",
            ["chipBorder"] = "#DEDED4",
            ["chipText"] = "#33332F",
            ["listBackground"] = "#222222",
            ["listBorder"] = "#333333",
            ["listText"] = "#EFEFEF",
            ["listSubText"] = "#8D8D8D",
            ["shellBackground"] = "#1E1E1E",
            ["shellText"] = "#E6E6E6",
            ["shellMuted"] = "#6D6D6D",
            ["shellBorder"] = "#2A2A2A",
            ["shellNavBackground"] = "#181818",
            ["shellNavText"] = "#C8C8C8",
            ["shellNavHover"] = "#242424",
            ["shellNavActive"] = "#2D3B2D",
            ["shellNavActiveText"] = "#8FD18F",
        },
        Radii = new(StringComparer.OrdinalIgnoreCase) { ["card"] = 12, ["hero"] = 14, ["chip"] = 16 },
        Spacing = new(StringComparer.OrdinalIgnoreCase) { ["cardPadding"] = 18, ["cardGap"] = 12 },
        Fonts = new(StringComparer.OrdinalIgnoreCase) { ["body"] = 12.5, ["sectionTitle"] = 15, ["heroName"] = 30 },
    };

    public string? GetColor(string key) =>
        Colors.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;
}

/// <summary>读取 ui/theme.json；缺失或损坏时回退默认主题。</summary>
public static class ThemeStore
{
    public const string Schema = "theme@1";

    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "ui", "theme.json");

    public static ThemeConfig Load(string? explicitPath = null)
    {
        var path = Resolve(explicitPath);
        if (path is null)
        {
            return ThemeConfig.Defaults();
        }

        try
        {
            var json = File.ReadAllText(path);
            var config = JsonSerializer.Deserialize<ThemeConfig>(json, JsonOptions);
            if (config is null || !string.Equals(config.Schema, Schema, StringComparison.OrdinalIgnoreCase))
            {
                return ThemeConfig.Defaults();
            }

            return config;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return ThemeConfig.Defaults();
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

        var fallback = Path.Combine(AppContext.BaseDirectory, "theme.json");
        return File.Exists(fallback) ? fallback : null;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };
}

/// <summary>把主题色写到控件资源，XAML 通过 DynamicResource 使用。</summary>
public static class CompendiumTheme
{
    public static void Apply(FrameworkElement root, ThemeConfig? config)
    {
        config ??= ThemeConfig.Defaults();
        var defaults = ThemeConfig.Defaults();
        foreach (var pair in defaults.Colors)
        {
            var raw = config.GetColor(pair.Key) ?? pair.Value;
            if (TryColor(raw, out var color))
            {
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                root.Resources["Theme." + pair.Key] = brush;
            }
        }

        foreach (var pair in defaults.Radii)
        {
            root.Resources["Theme.Radius." + pair.Key] = pair.Value;
        }

        foreach (var pair in defaults.Spacing)
        {
            root.Resources["Theme.Space." + pair.Key] = pair.Value;
        }
    }

    public static bool TryColor(string? text, out Color color)
    {
        color = Colors.Transparent;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        try
        {
            var parsed = (Color)ColorConverter.ConvertFromString(text.Trim());
            color = parsed;
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public static string ToHex(Color color) =>
        string.Create(CultureInfo.InvariantCulture, $"#{color.R:X2}{color.G:X2}{color.B:X2}");
}
