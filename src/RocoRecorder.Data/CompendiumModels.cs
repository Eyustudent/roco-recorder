namespace RocoRecorder.Data;

/// <summary>
/// 图鉴数据包（schema = compendium@1）的实体。
/// 字段沿用《阶段二-精灵图鉴-需求分析》§4.2，保留英文键名；缺省字段一律为 null。
/// </summary>
public sealed record CompendiumPackage(
    string Schema,
    string GamePatch,
    CompendiumSource? Source,
    List<Spirit>? Spirits,
    List<Skill>? Skills,
    List<MoveLearnset>? Learnsets,
    TypeChart? TypeChart);

public sealed record CompendiumSource(string? Site, string? SnapshotDate);

public sealed record Spirit(
    string Id,
    int DexNo,
    string Name,
    string? NameEn = null,
    string? BaseName = null,
    string? FormName = null,
    List<string>? Aliases = null,
    List<string>? Types = null,
    SpiritStats? Stats = null,
    List<Ability>? Abilities = null,
    Evolution? Evolution = null,
    List<string>? EvolutionChain = null,
    string? SpeciesId = null,
    List<Variant>? Variants = null,
    string? Height = null,
    string? Weight = null,
    string? Description = null,
    SpiritAssets? Assets = null,
    int Order = 0)
{
    /// <summary>列表里是否作为独立物种展示（形态默认合并到物种内）。</summary>
    public bool IsSpecies => Order < 10000;
}

public sealed record SpiritStats(int Hp, int Atk, int Spa, int Def, int Spd, int Spe)
{
    public int Total => Hp + Atk + Spa + Def + Spd + Spe;
}

public sealed record Ability(string Name, string? Text);

public sealed record Evolution(string? From, string? To);

public sealed record Variant(string Id, string? Name, string? FormName = null, SpiritAssets? Assets = null);

public sealed record SpiritAssets(string? Icon, string? Portrait);

public sealed record Skill(
    string Id,
    string Name,
    string? Type,
    string? Category,
    int? Power,
    int? Cost,
    int? Accuracy,
    string? Target,
    string? Text,
    List<string>? Tags);

public sealed record MoveLearnset(string Spirit, string Skill, string? Method, int? Level);

/// <summary>属性克制表：TypeChart.Attack[攻击属性][防守属性] = 倍率。</summary>
public sealed record TypeChart(Dictionary<string, Dictionary<string, double>>? Attack);
