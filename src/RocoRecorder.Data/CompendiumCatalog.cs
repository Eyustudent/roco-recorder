using System.IO;

namespace RocoRecorder.Data;

/// <summary>技能池中的一行：技能 + 获取方式/等级。</summary>
public sealed record SpiritSkill(Skill Skill, string? Method, int? Level)
{
    public string MethodLabel => string.IsNullOrWhiteSpace(Method) ? "—" : Method;

    public string LevelLabel => Level?.ToString() ?? "—";
}

/// <summary>
/// 已校验数据包的内存索引。T12 的列表、详情、进化/变体跳转都只依赖它。
/// 构造时只做一次分组，不预加载图标。
/// </summary>
public sealed class CompendiumCatalog
{
    private readonly Dictionary<string, Spirit> _byId;
    private readonly Dictionary<string, Skill> _skillsById;
    private readonly Dictionary<string, List<MoveLearnset>> _learnsetsBySpirit;

    public CompendiumCatalog(CompendiumPackage package)
    {
        Package = package;
        Spirits = package.Spirits ?? [];
        _byId = new Dictionary<string, Spirit>(StringComparer.OrdinalIgnoreCase);
        foreach (var spirit in Spirits)
        {
            _byId[spirit.Id] = spirit;
        }

        _skillsById = new Dictionary<string, Skill>(StringComparer.OrdinalIgnoreCase);
        foreach (var skill in package.Skills ?? [])
        {
            _skillsById[skill.Id] = skill;
        }

        _learnsetsBySpirit = new Dictionary<string, List<MoveLearnset>>(StringComparer.OrdinalIgnoreCase);
        foreach (var learnset in package.Learnsets ?? [])
        {
            if (!_learnsetsBySpirit.TryGetValue(learnset.Spirit, out var list))
            {
                list = [];
                _learnsetsBySpirit[learnset.Spirit] = list;
            }

            list.Add(learnset);
        }

        Species = Spirits
            .Where(spirit => spirit.IsSpecies)
            .OrderBy(spirit => spirit.Order)
            .ThenBy(spirit => spirit.DexNo)
            .ThenBy(spirit => spirit.Name, StringComparer.Ordinal)
            .ToList();
    }

    public CompendiumPackage Package { get; }

    public IReadOnlyList<Spirit> Spirits { get; }

    /// <summary>列表页展示的物种（形态已合并）。</summary>
    public IReadOnlyList<Spirit> Species { get; }

    public IReadOnlyDictionary<string, Spirit> ById => _byId;

    public Spirit? Find(string? id) =>
        id is not null && _byId.TryGetValue(id, out var spirit) ? spirit : null;

    /// <summary>返回该精灵所属的物种行；形态/变体会回到物种。</summary>
    public Spirit? FindSpecies(Spirit? spirit)
    {
        if (spirit is null)
        {
            return null;
        }

        if (spirit.IsSpecies)
        {
            return spirit;
        }

        return Find(spirit.SpeciesId) ?? Species.FirstOrDefault(row => row.DexNo == spirit.DexNo);
    }

    /// <summary>同物种的形态列表（含自身），用于详情页切换。</summary>
    public IReadOnlyList<Spirit> FormsOf(Spirit spirit)
    {
        var species = FindSpecies(spirit);
        if (species is null)
        {
            return [spirit];
        }

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { species.Id };
        if (species.Variants is not null)
        {
            foreach (var variant in species.Variants)
            {
                ids.Add(variant.Id);
            }
        }

        if (spirit.Variants is not null)
        {
            foreach (var variant in spirit.Variants)
            {
                ids.Add(variant.Id);
            }
        }

        var rows = ids.Select(Find).Where(row => row is not null).Cast<Spirit>().ToList();
        rows.Sort((left, right) => string.CompareOrdinal(left.Id, right.Id));
        return rows.Count == 0 ? [spirit] : rows;
    }

    /// <summary>技能池：按获取方式（精灵/血脉/技能石）与等级排序，同名技能只保留一条。</summary>
    public IReadOnlyList<SpiritSkill> SkillsOf(Spirit? spirit)
    {
        if (spirit is null || !_learnsetsBySpirit.TryGetValue(spirit.Id, out var learnsets))
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<SpiritSkill>();
        foreach (var learnset in learnsets
                     .OrderBy(row => MethodOrder(row.Method))
                     .ThenBy(row => row.Level ?? int.MaxValue)
                     .ThenBy(row => row.Skill, StringComparer.OrdinalIgnoreCase))
        {
            if (!_skillsById.TryGetValue(learnset.Skill, out var skill) || !seen.Add(skill.Id))
            {
                continue;
            }

            rows.Add(new SpiritSkill(skill, learnset.Method, learnset.Level));
        }

        return rows;
    }

    public IReadOnlyDictionary<string, Skill> SkillsById => _skillsById;

    public Spirit? EvolutionFrom(Spirit spirit) => Find(spirit.Evolution?.From);

    public Spirit? EvolutionTo(Spirit spirit) => Find(spirit.Evolution?.To);

    private static int MethodOrder(string? method) => method switch
    {
        "精灵技能" => 0,
        "血脉技能" => 1,
        "技能石" => 2,
        _ => 3,
    };
}
