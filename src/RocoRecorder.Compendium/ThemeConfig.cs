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

    /// <summary>卡内元素（按钮/chip/进化卡/雷达/文字）的全局样式。</summary>
    public ElementTheme Elements { get; set; } = new();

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
        Elements = ElementTheme.Defaults(),
    };

    public string? GetColor(string key) =>
        Colors.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    public ThemeConfig Clone()
    {
        var json = JsonSerializer.Serialize(this);
        return JsonSerializer.Deserialize<ThemeConfig>(json) ?? Defaults();
    }
}

/// <summary>theme@1 的 elements 段：卡内按钮、chip、进化卡、雷达与文字。</summary>
public sealed class ElementTheme
{
    public Dictionary<string, string> Colors { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, double> Numbers { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, bool> Flags { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public static ElementTheme Defaults() => new()
    {
        Colors = new(StringComparer.OrdinalIgnoreCase)
        {
            ["buttonBackground"] = "#E8893C",
            ["buttonHover"] = "#D4772A",
            ["buttonText"] = "#FFFFFF",
            ["chipBackground"] = "#F2F2EC",
            ["chipBorder"] = "#DEDED4",
            ["chipText"] = "#33332F",
            ["chipActiveBackground"] = "#E6F0E0",
            ["chipActiveText"] = "#2F6B3A",
            ["evolutionBackground"] = "#FAFAF5",
            ["evolutionBorder"] = "#E7E7DE",
            ["radarFill"] = "#66F2C96B",
            ["radarStroke"] = "#D9A441",
            ["radarGrid"] = "#E5E2D8",
            ["radarAxis"] = "#EDE9DE",
            ["radarLabel"] = "#6D6D66",
            ["radarValue"] = "#3A3A35",
            ["radarValueHp"] = "#5BAE63",
            ["radarValueAtk"] = "#D9563F",
            ["radarValueSpa"] = "#8A63C9",
            ["radarValueSpe"] = "#3A82C4",
            ["radarValueSpd"] = "#6B5AB0",
            ["radarValueDef"] = "#E08A3C",
            ["totalBackground"] = "#1D1D1B",
            ["totalText"] = "#FFFFFF",
        },
        Numbers = new(StringComparer.OrdinalIgnoreCase)
        {
            ["buttonRadius"] = 18,
            ["buttonPadX"] = 18,
            ["buttonPadY"] = 7,
            ["buttonFontSize"] = 12.5,
            ["chipRadius"] = 16,
            ["chipFontSize"] = 12,
            ["evolutionRadius"] = 10,
            ["evolutionIconSize"] = 62,
            ["evolutionFontSize"] = 12,
            ["radarWidth"] = 400,
            ["radarHeight"] = 290,
            ["radarMax"] = 180,
            ["radarValueFontSize"] = 15,
            ["radarLabelFontSize"] = 10.5,
            ["nameFontSize"] = 30,
            ["dexFontSize"] = 10.5,
            ["totalFontSize"] = 17,
        },
        Flags = new(StringComparer.OrdinalIgnoreCase)
        {
            ["radarShowValues"] = true,
        },
    };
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

    /// <summary>写入主题；已有文件先备份，再以临时文件原子替换。</summary>
    public static string Save(string path, ThemeConfig config)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string? backup = null;
        if (File.Exists(path))
        {
            backup = path + ".backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            File.Copy(path, backup, overwrite: true);
        }

        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(config, WriteOptions));
        File.Move(temp, path, overwrite: true);
        return backup ?? "";
    }

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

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
            var value = config.Radii.TryGetValue(pair.Key, out var raw) ? raw : pair.Value;
            root.Resources["Theme.Radius." + pair.Key] = new CornerRadius(Math.Clamp(value, 0, 48));
        }

        foreach (var pair in defaults.Spacing)
        {
            var value = config.Spacing.TryGetValue(pair.Key, out var raw) ? raw : pair.Value;
            value = Math.Clamp(value, 0, 48);
            root.Resources["Theme.Space." + pair.Key] = value;
            if (pair.Key == "cardPadding")
            {
                root.Resources["Theme.Thickness.cardPadding"] = new Thickness(value);
            }
        }

        foreach (var pair in defaults.Fonts)
        {
            var value = config.Fonts.TryGetValue(pair.Key, out var raw) ? raw : pair.Value;
            root.Resources["Theme.Font." + pair.Key] = Math.Clamp(value, 6, 64);
        }

        var elements = config.Elements ?? ElementTheme.Defaults();
        var elementDefaults = ElementTheme.Defaults();
        foreach (var pair in elementDefaults.Colors)
        {
            var raw = elements.Colors.TryGetValue(pair.Key, out var value) ? value : pair.Value;
            if (TryColor(raw, out var color))
            {
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                root.Resources["Theme.E." + pair.Key] = brush;
            }
        }

        foreach (var pair in elementDefaults.Numbers)
        {
            var value = elements.Numbers.TryGetValue(pair.Key, out var raw) ? raw : pair.Value;
            root.Resources["Theme.EN." + pair.Key] = ClampElement(pair.Key, value);
        }

        foreach (var pair in elementDefaults.Flags)
        {
            var value = elements.Flags.TryGetValue(pair.Key, out var raw) ? raw : pair.Value;
            root.Resources["Theme.EF." + pair.Key] = value;
        }

        var padX = (double)root.Resources["Theme.EN.buttonPadX"];
        var padY = (double)root.Resources["Theme.EN.buttonPadY"];
        root.Resources["Theme.E.buttonPadding"] = new Thickness(padX, padY, padX, padY);
        root.Resources["Theme.Radius.button"] = new CornerRadius((double)root.Resources["Theme.EN.buttonRadius"]);
        root.Resources["Theme.Radius.chip"] = new CornerRadius((double)root.Resources["Theme.EN.chipRadius"]);
        root.Resources["Theme.Radius.evolution"] = new CornerRadius((double)root.Resources["Theme.EN.evolutionRadius"]);
    }

    private static double ClampElement(string key, double value) => key switch
    {
        "radarWidth" => Math.Clamp(value, 280, 560),
        "radarHeight" => Math.Clamp(value, 220, 380),
        "radarMax" => Math.Clamp(value, 80, 300),
        "buttonRadius" or "chipRadius" or "evolutionRadius" => Math.Clamp(value, 0, 32),
        "buttonPadX" or "buttonPadY" => Math.Clamp(value, 0, 32),
        "evolutionIconSize" => Math.Clamp(value, 40, 96),
        _ => Math.Clamp(value, 6, 64),
    };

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
