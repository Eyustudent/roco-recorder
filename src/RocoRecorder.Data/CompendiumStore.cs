using System.IO;
using System.Text.Json;

namespace RocoRecorder.Data;

public static class CompendiumSchema
{
    /// <summary>当前程序认识的唯一数据包版本。</summary>
    public const string Version = "compendium@1";
}

/// <summary>一次加载的结果。数据缺失或校验失败时 Package 为 null，但 Status 始终可展示。</summary>
public sealed record CompendiumSnapshot(CompendiumPackage? Package, string Status, string? SourcePath)
{
    public bool HasData => Package is not null;

    public int SpiritCount => Package?.Spirits?.Count ?? 0;

    public int SkillCount => Package?.Skills?.Count ?? 0;

    public int LearnsetCount => Package?.Learnsets?.Count ?? 0;

    /// <summary>导航栏/占位页显示的数据版本。</summary>
    public string DisplayVersion => Package is null
        ? $"无数据（{CompendiumSchema.Version}）"
        : $"{Package.GamePatch}（{CompendiumSchema.Version}）";

    public string Summary => Package is null
        ? "未找到内置数据包；T12 将随程序提供 compendium@1 数据。"
        : $"{SpiritCount} 精灵 / {SkillCount} 技能 / {LearnsetCount} 学习表";
}

/// <summary>
/// compendium@1 数据包加载器（T11 占位实现）：只读取并校验 schema，
/// 找不到文件或结构不符时返回空快照，由 UI 显示“无数据”。
/// </summary>
public static class CompendiumStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>数据包默认放在 exe 旁的 data/compendium.json。</summary>
    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "data", "compendium.json");

    public static CompendiumSnapshot Load(string? explicitPath = null)
    {
        var path = explicitPath ?? FindDefaultPath();
        if (path is null)
        {
            return new CompendiumSnapshot(null, $"未找到数据包（预期 {DefaultPath}）", null);
        }

        try
        {
            var json = File.ReadAllText(path);
            var package = JsonSerializer.Deserialize<CompendiumPackage>(json, Options);
            if (package is null)
            {
                return new CompendiumSnapshot(null, "数据包为空或格式不正确", path);
            }

            if (!string.Equals(package.Schema, CompendiumSchema.Version, StringComparison.OrdinalIgnoreCase))
            {
                return new CompendiumSnapshot(
                    null,
                    $"数据包 schema 不匹配：{package.Schema ?? "(空)"}，需要 {CompendiumSchema.Version}",
                    path);
            }

            return new CompendiumSnapshot(package, "已加载", path);
        }
        catch (Exception ex)
        {
            return new CompendiumSnapshot(null, "数据包读取失败：" + ex.Message, path);
        }
    }

    private static string? FindDefaultPath()
    {
        var candidates = new[]
        {
            DefaultPath,
            Path.Combine(AppContext.BaseDirectory, "compendium.json"),
        };

        return candidates.FirstOrDefault(File.Exists);
    }
}
