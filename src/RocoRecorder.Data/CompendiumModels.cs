namespace RocoRecorder.Data;

/// <summary>
/// 图鉴数据包（schema = compendium@1）的实体骨架。
/// T11 只定义结构与读取/校验入口，不实现图鉴业务。
/// 字段沿用《阶段二-精灵图鉴-需求分析》§4.2，保留英文键名。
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
    List<string>? Aliases,
    List<string>? Types,
    SpiritStats? Stats,
    List<Ability>? Abilities,
    Evolution? Evolution,
    List<Variant>? Variants,
    SpiritAssets? Assets);

public sealed record SpiritStats(int Hp, int Atk, int Spa, int Def, int Spd, int Spe);

public sealed record Ability(string Name, string? Text);

public sealed record Evolution(string? From, string? To);

public sealed record Variant(
    string Id,
    string Name,
    List<string>? Types,
    SpiritStats? Stats,
    List<Ability>? Abilities,
    SpiritAssets? Assets);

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
