using System.IO;
using System.Text.Json;

namespace RocoRecorder.Data;

public static class CompendiumSchema
{
    /// <summary>当前程序认识的唯一数据包版本。</summary>
    public const string Version = "compendium@1";
}

/// <summary>一次加载的结果。数据缺失或校验失败时 Catalog 为 null，但 Status 始终可展示。</summary>
public sealed record CompendiumSnapshot(
    CompendiumPackage? Package,
    string Status,
    string? SourcePath,
    CompendiumCatalog? Catalog = null)
{
    public bool HasData => Catalog is not null;

    public int SpiritCount => Catalog?.Spirits.Count ?? 0;

    public int SpeciesCount => Catalog?.Species.Count ?? 0;

    public int SkillCount => Catalog?.Package.Skills?.Count ?? 0;

    public int LearnsetCount => Catalog?.Package.Learnsets?.Count ?? 0;

    /// <summary>图标等资源相对于数据包 JSON 的根目录。</summary>
    public string? PackageRoot => SourcePath is null ? null : Path.GetDirectoryName(SourcePath);

    /// <summary>导航栏/页头显示的数据版本。</summary>
    public string DisplayVersion => Catalog is null
        ? $"无数据（{CompendiumSchema.Version}）"
        : $"{Catalog.Package.GamePatch}（{CompendiumSchema.Version}）";

    public string Summary => Catalog is null
        ? "未找到可用数据包。"
        : $"{SpeciesCount} 物种 / {SpiritCount} 条形态 / {SkillCount} 技能 / {LearnsetCount} 学习表";

    public string? IconPath(Spirit? spirit)
    {
        if (spirit?.Assets?.Icon is null || PackageRoot is null)
        {
            return null;
        }

        return Path.Combine(PackageRoot, spirit.Assets.Icon.Replace('/', Path.DirectorySeparatorChar));
    }
}

/// <summary>
/// compendium@1 数据包加载器：读取、校验 schema/必填字段并建立索引。
/// 找不到文件或结构不符时返回空快照，由 UI 显示“无数据”，不崩溃。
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

        path = Path.GetFullPath(path);
        try
        {
            var json = File.ReadAllText(path);
            var package = JsonSerializer.Deserialize<CompendiumPackage>(json, Options);
            if (package is null)
            {
                return new CompendiumSnapshot(null, "数据包为空或格式不正确", path);
            }

            var error = Validate(package);
            if (error is not null)
            {
                return new CompendiumSnapshot(null, error, path);
            }

            var catalog = new CompendiumCatalog(package);
            return new CompendiumSnapshot(package, "已加载", path, catalog);
        }
        catch (JsonException ex)
        {
            return new CompendiumSnapshot(null, "数据包 JSON 无效：" + ex.Message, path);
        }
        catch (Exception ex)
        {
            return new CompendiumSnapshot(null, "数据包读取失败：" + ex.Message, path);
        }
    }

    private static string? Validate(CompendiumPackage package)
    {
        if (!string.Equals(package.Schema, CompendiumSchema.Version, StringComparison.OrdinalIgnoreCase))
        {
            return $"数据包 schema 不匹配：{package.Schema ?? "(空)"}，需要 {CompendiumSchema.Version}";
        }

        if (string.IsNullOrWhiteSpace(package.GamePatch))
        {
            return "数据包缺少 gamePatch";
        }

        if (package.Spirits is not { Count: > 0 })
        {
            return "数据包没有精灵记录";
        }

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var spirit in package.Spirits)
        {
            if (string.IsNullOrWhiteSpace(spirit.Id) || string.IsNullOrWhiteSpace(spirit.Name))
            {
                return "数据包含有空 id/name 的精灵记录";
            }

            if (!ids.Add(spirit.Id))
            {
                return $"数据包含有重复精灵 id：{spirit.Id}";
            }
        }

        return null;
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
