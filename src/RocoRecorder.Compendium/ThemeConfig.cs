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
            ["pageBackground"] = "#0E0E10",
            ["cardBackground"] = "#18181B",
            ["cardBorder"] = "#2C2C30",
            ["textPrimary"] = "#F2EFE9",
            ["textSecondary"] = "#A19C93",
            ["sectionTitle"] = "#E8E2D6",
            ["accent"] = "#C9A86A",
            ["accentHover"] = "#B8965A",
            ["navBackground"] = "#C9A86A",
            ["navHover"] = "#D6B77C",
            ["chipBackground"] = "#202024",
            ["chipBorder"] = "#2C2C30",
            ["chipText"] = "#E8E2D6",
            ["listBackground"] = "#121214",
            ["listBorder"] = "#2C2C30",
            ["listText"] = "#F2EFE9",
            ["listSubText"] = "#A19C93",
            ["shellBackground"] = "#0E0E10",
            ["shellText"] = "#F2EFE9",
            ["shellMuted"] = "#706C65",
            ["shellBorder"] = "#2C2C30",
            ["shellNavBackground"] = "#0A0A0C",
            ["shellNavText"] = "#A19C93",
            ["shellNavHover"] = "#18181B",
            ["shellNavActive"] = "#1F1B14",
            ["shellNavActiveText"] = "#C9A86A",
        },
        Radii = new(StringComparer.OrdinalIgnoreCase) { ["card"] = 12, ["hero"] = 12, ["chip"] = 12 },
        Spacing = new(StringComparer.OrdinalIgnoreCase) { ["cardPadding"] = 22, ["cardGap"] = 14 },
        Fonts = new(StringComparer.OrdinalIgnoreCase) { ["body"] = 12.5, ["sectionTitle"] = 16, ["heroName"] = 34 },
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
            ["buttonBackground"] = "#C9A86A",
            ["buttonHover"] = "#D6B77C",
            ["buttonText"] = "#17140E",
            ["chipBackground"] = "#202024",
            ["chipBorder"] = "#2C2C30",
            ["chipText"] = "#E8E2D6",
            ["chipActiveBackground"] = "#2A2419",
            ["chipActiveText"] = "#E8C98F",
            ["evolutionBackground"] = "#141416",
            ["evolutionBorder"] = "#2C2C30",
            ["radarFill"] = "#33C9A86A",
            ["radarStroke"] = "#C9A86A",
            ["radarGrid"] = "#2C2C30",
            ["radarAxis"] = "#3A3A3E",
            ["radarLabel"] = "#A19C93",
            ["radarValue"] = "#E8E2D6",
            ["radarValueHp"] = "#E8C98F",
            ["radarValueAtk"] = "#E8C98F",
            ["radarValueSpa"] = "#E8C98F",
            ["radarValueSpe"] = "#E8C98F",
            ["radarValueSpd"] = "#E8C98F",
            ["radarValueDef"] = "#E8C98F",
            ["totalBackground"] = "#C9A86A",
            ["totalText"] = "#17140E",
        },
        Numbers = new(StringComparer.OrdinalIgnoreCase)
        {
            ["buttonRadius"] = 10,
            ["buttonPadX"] = 16,
            ["buttonPadY"] = 7,
            ["buttonFontSize"] = 12,
            ["chipRadius"] = 12,
            ["chipFontSize"] = 11.5,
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
