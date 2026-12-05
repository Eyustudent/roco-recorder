using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using RocoRecorder.Data;

namespace RocoRecorder.Studio;

public sealed record ValidationIssue(string Severity, string Message, string? Target = null)
{
    public bool IsError => Severity == "错误";
}

/// <summary>
/// 可编辑的 compendium@1 草稿。内部保留原始 JsonObject，编辑只改已知字段，
/// 保存时未知字段原样写回，避免编辑器吞掉未来扩展。
/// </summary>
public sealed partial class DraftPackage
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly JsonSerializerOptions WriterOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    private readonly JsonObject _root;
    private readonly JsonArray _spiritNodes;
    private readonly JsonArray _skillNodes;
    private readonly JsonArray _learnsetNodes;

    private DraftPackage(JsonObject root, string sourcePath)
    {
        _root = root;
        SourcePath = sourcePath;
        _spiritNodes = root["spirits"] as JsonArray
                       ?? throw new InvalidDataException("数据包缺少 spirits 数组");
        _skillNodes = root["skills"] as JsonArray
                      ?? throw new InvalidDataException("数据包缺少 skills 数组");
        _learnsetNodes = root["learnsets"] as JsonArray
                         ?? throw new InvalidDataException("数据包缺少 learnsets 数组");

        foreach (var node in _spiritNodes.OfType<JsonObject>())
        {
            Spirits.Add(new DraftSpirit(this, node));
        }

        foreach (var node in _skillNodes.OfType<JsonObject>())
        {
            Skills.Add(new DraftSkill(this, node));
        }

        foreach (var node in _learnsetNodes.OfType<JsonObject>())
        {
            Learnsets.Add(new DraftLearnset(this, node));
        }
    }

    public string SourcePath { get; }

    public List<DraftSpirit> Spirits { get; } = [];

    public List<DraftSkill> Skills { get; } = [];

    public List<DraftLearnset> Learnsets { get; } = [];

    public JsonObject Root => _root;

    public static DraftPackage Load(string path)
    {
        path = Path.GetFullPath(path);
        var json = File.ReadAllText(path);
        return FromJson(json, path);
    }

    public static DraftPackage FromJson(string json, string sourcePath)
    {
        var root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        }) as JsonObject ?? throw new InvalidDataException("数据包根节点不是 JSON 对象");
        return new DraftPackage(root, sourcePath);
    }

    public string ToJson() => _root.ToJsonString(WriterOptions);

    public CompendiumPackage? BuildPackage()
    {
        try
        {
            return JsonSerializer.Deserialize<CompendiumPackage>(ToJson(), SerializerOptions);
        }
        catch
        {
            return null;
        }
    }

    public CompendiumSnapshot BuildSnapshot()
    {
        var package = BuildPackage();
        if (package is null)
        {
            return new CompendiumSnapshot(null, "草稿 JSON 无法反序列化", SourcePath);
        }

        var catalog = new CompendiumCatalog(package);
        return new CompendiumSnapshot(package, "草稿", SourcePath, catalog);
    }

    public DraftSpirit? FindSpirit(string? id) =>
        id is null ? null : Spirits.FirstOrDefault(row =>
            string.Equals(row.Id, id, StringComparison.OrdinalIgnoreCase));

    public DraftSkill? FindSkill(string? id) =>
        id is null ? null : Skills.FirstOrDefault(row =>
            string.Equals(row.Id, id, StringComparison.OrdinalIgnoreCase));

    public DraftSpirit? FindSpecies(DraftSpirit? spirit)
    {
        if (spirit is null)
        {
            return null;
        }

        if (spirit.IsSpecies)
        {
            return spirit;
        }

        return FindSpirit(spirit.SpeciesId) ?? FindSpirit(spirit.Id);
    }

    public string NextSpiritId()
    {
        var max = 0;
        foreach (var spirit in Spirits)
        {
            var match = SpiritIdPattern().Match(spirit.Id);
            if (match.Success && int.TryParse(match.Groups[1].Value, out var number))
            {
                max = Math.Max(max, number);
            }
        }

        return $"spirit-{max + 1}";
    }

    public string NextSkillId()
    {
        var max = 0;
        foreach (var skill in Skills)
        {
            var match = SkillIdPattern().Match(skill.Id);
            if (match.Success && int.TryParse(match.Groups[1].Value, out var number))
            {
                max = Math.Max(max, number);
            }
        }

        return $"skill-{max + 1:0000}";
    }

    public DraftSpirit AddSpirit(string name, int dexNo, IReadOnlyList<string> types, SpiritStats? stats,
        string? description = null)
    {
        var id = NextSpiritId();
        var maxOrder = Spirits.Where(spirit => spirit.IsSpecies).Select(spirit => spirit.Order).DefaultIfEmpty(0).Max();
        var node = new JsonObject
        {
            ["id"] = id,
            ["dexNo"] = dexNo,
            ["name"] = name.Trim(),
            ["nameEn"] = null,
            ["baseName"] = name.Trim(),
            ["formName"] = null,
            ["speciesId"] = id,
            ["order"] = maxOrder + 1,
            ["types"] = new JsonArray(types.Where(type => !string.IsNullOrWhiteSpace(type))
                .Select(type => (JsonNode?)JsonValue.Create(type.Trim())).ToArray()),
            ["stats"] = new JsonObject
            {
                ["hp"] = stats?.Hp ?? 0,
                ["atk"] = stats?.Atk ?? 0,
                ["spa"] = stats?.Spa ?? 0,
                ["def"] = stats?.Def ?? 0,
                ["spd"] = stats?.Spd ?? 0,
                ["spe"] = stats?.Spe ?? 0,
            },
            ["abilities"] = new JsonArray(),
            ["evolution"] = new JsonObject { ["from"] = null, ["to"] = null },
            ["evolutionChain"] = new JsonArray(),
            ["variants"] = new JsonArray(),
            ["height"] = null,
            ["weight"] = null,
            ["description"] = description?.Trim(),
            ["assets"] = new JsonObject { ["icon"] = null, ["portrait"] = null },
        };

        _spiritNodes.Add(node);
        var spirit = new DraftSpirit(this, node);
        Spirits.Add(spirit);
        return spirit;
    }

    public DraftSpirit AddVariant(DraftSpirit parent, string? formName = null)
    {
        var species = FindSpecies(parent) ?? parent;
        var id = NextSpiritId();
        formName = string.IsNullOrWhiteSpace(formName) ? "新形态" : formName.Trim();
        var name = $"{species.BaseName ?? species.Name}（{formName}）";

        var node = (JsonObject)(parent.Node.DeepClone());
        node["id"] = id;
        node["dexNo"] = parent.DexNo;
        node["name"] = name;
        node["nameEn"] = null;
        node["baseName"] = species.BaseName ?? species.Name;
        node["formName"] = formName;
        node["speciesId"] = species.Id;
        node["order"] = 10000 + Spirits.Count;
        node["evolution"] = new JsonObject { ["from"] = null, ["to"] = null };
        node["evolutionChain"] = new JsonArray();
        node["variants"] = new JsonArray();
        node["assets"] = new JsonObject { ["icon"] = null, ["portrait"] = null };

        _spiritNodes.Add(node);
        var variant = new DraftSpirit(this, node);
        Spirits.Add(variant);

        var variants = species.Node["variants"] as JsonArray ?? new JsonArray();
        species.Node["variants"] = variants;
        variants.Add(new JsonObject
        {
            ["id"] = id,
            ["name"] = name,
            ["formName"] = formName,
            ["assets"] = new JsonObject { ["icon"] = null, ["portrait"] = null },
        });

        return variant;
    }

    public bool RemoveSpirit(DraftSpirit spirit)
    {
        if (ReferenceEquals(FindSpecies(spirit), spirit) && FormsOf(spirit).Count > 1)
        {
            return false;
        }

        _spiritNodes.Remove(spirit.Node);
        Spirits.Remove(spirit);

        foreach (var other in Spirits)
        {
            if (other.Node["variants"] is not JsonArray variants)
            {
                continue;
            }

            for (var i = variants.Count - 1; i >= 0; i--)
            {
                if (variants[i] is JsonObject variant &&
                    string.Equals(Str(variant, "id"), spirit.Id, StringComparison.OrdinalIgnoreCase))
                {
                    variants.RemoveAt(i);
                }
            }
        }

        ReplaceLearnsets(spirit.Id, []);
        return true;
    }

    public List<DraftSpirit> FormsOf(DraftSpirit spirit)
    {
        var species = FindSpecies(spirit) ?? spirit;
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { species.Id };
        if (species.Node["variants"] is JsonArray variants)
        {
            foreach (var node in variants.OfType<JsonObject>())
            {
                if (Str(node, "id") is { } id)
                {
                    ids.Add(id);
                }
            }
        }

        return Spirits.Where(row => ids.Contains(row.Id)).ToList();
    }

    public DraftSkill AddSkill()
    {
        var id = NextSkillId();
        var node = new JsonObject
        {
            ["id"] = id,
            ["name"] = "新技能",
            ["type"] = "普通",
            ["category"] = "状态",
            ["power"] = 0,
            ["cost"] = 0,
            ["accuracy"] = null,
            ["target"] = null,
            ["text"] = null,
            ["tags"] = new JsonArray(),
        };
        _skillNodes.Add(node);
        var skill = new DraftSkill(this, node);
        Skills.Add(skill);
        return skill;
    }

    public bool RemoveSkill(DraftSkill skill)
    {
        if (Learnsets.Any(row => string.Equals(row.SkillId, skill.Id, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        _skillNodes.Remove(skill.Node);
        Skills.Remove(skill);
        return true;
    }

    public DraftLearnset AddLearnset(string spiritId, string skillId, string method = "精灵技能", int level = 1)
    {
        var node = new JsonObject
        {
            ["spirit"] = spiritId,
            ["skill"] = skillId,
            ["method"] = method,
            ["level"] = level,
        };
        _learnsetNodes.Add(node);
        var learnset = new DraftLearnset(this, node);
        Learnsets.Add(learnset);
        return learnset;
    }

    public void ReplaceLearnsets(string spiritId, IEnumerable<(string SkillId, string Method, int Level)> rows)
    {
        for (var i = _learnsetNodes.Count - 1; i >= 0; i--)
        {
            if (_learnsetNodes[i] is JsonObject node &&
                string.Equals(Str(node, "spirit"), spiritId, StringComparison.OrdinalIgnoreCase))
            {
                _learnsetNodes.RemoveAt(i);
            }
        }

        Learnsets.RemoveAll(row => string.Equals(row.SpiritId, spiritId, StringComparison.OrdinalIgnoreCase));

        foreach (var (skillId, method, level) in rows)
        {
            AddLearnset(spiritId, skillId, method, level);
        }
    }

    public IReadOnlyList<ValidationIssue> Validate()
    {
        var issues = new List<ValidationIssue>();

        if (!string.Equals(Str(_root, "schema"), CompendiumSchema.Version, StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(new ValidationIssue("错误", $"schema 必须是 {CompendiumSchema.Version}", "schema"));
        }

        if (string.IsNullOrWhiteSpace(Str(_root, "gamePatch")))
        {
            issues.Add(new ValidationIssue("错误", "缺少 gamePatch", "gamePatch"));
        }

        if (Spirits.Count == 0)
        {
            issues.Add(new ValidationIssue("错误", "没有精灵记录", "spirits"));
        }

        if (Skills.Count == 0)
        {
            issues.Add(new ValidationIssue("错误", "没有技能记录", "skills"));
        }

        var spiritIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var spirit in Spirits)
        {
            var label = string.IsNullOrWhiteSpace(spirit.Name) ? spirit.Id : spirit.Name;
            if (string.IsNullOrWhiteSpace(spirit.Id))
            {
                issues.Add(new ValidationIssue("错误", "精灵 id 不能为空", label));
            }
            else if (!spiritIds.Add(spirit.Id))
            {
                issues.Add(new ValidationIssue("错误", $"精灵 id 重复：{spirit.Id}", label));
            }

            if (string.IsNullOrWhiteSpace(spirit.Name))
            {
                issues.Add(new ValidationIssue("错误", $"精灵 {spirit.Id} 缺少名称", label));
            }

            if (spirit.DexNo <= 0)
            {
                issues.Add(new ValidationIssue("错误", $"精灵 {label} 的 dexNo 必须大于 0", label));
            }

            var typeCount = spirit.TypeList.Count;
            if (typeCount is < 1 or > 2)
            {
                issues.Add(new ValidationIssue("错误", $"精灵 {label} 需要 1–2 个属性（当前 {typeCount}）", label));
            }

            foreach (var (name, value) in spirit.StatValues)
            {
                if (value is < 0 or > 255)
                {
                    issues.Add(new ValidationIssue("错误", $"精灵 {label} 的 {name}={value} 超出 0–255", label));
                }
            }

            if (!string.IsNullOrWhiteSpace(spirit.SpeciesId) && !spiritIds.Contains(spirit.SpeciesId))
            {
                issues.Add(new ValidationIssue("错误", $"精灵 {label} 的 speciesId 悬空：{spirit.SpeciesId}", label));
            }

            if (!string.IsNullOrWhiteSpace(spirit.EvolutionTo) && !spiritIds.Contains(spirit.EvolutionTo))
            {
                issues.Add(new ValidationIssue("警告", $"精灵 {label} 的进化目标不存在：{spirit.EvolutionTo}", label));
            }

            if (string.IsNullOrWhiteSpace(spirit.Icon))
            {
                issues.Add(new ValidationIssue("警告", $"精灵 {label} 没有图标", label));
            }
            else if (!string.IsNullOrWhiteSpace(SourcePath))
            {
                var iconPath = Path.Combine(Path.GetDirectoryName(SourcePath)!, spirit.Icon.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(iconPath))
                {
                    issues.Add(new ValidationIssue("警告", $"精灵 {label} 的图标文件不存在：{spirit.Icon}", label));
                }
            }
        }

        var skillIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var skill in Skills)
        {
            if (string.IsNullOrWhiteSpace(skill.Id) || !skillIds.Add(skill.Id))
            {
                issues.Add(new ValidationIssue("错误", $"技能 id 为空或重复：{skill.Id}", skill.Name));
            }

            if (string.IsNullOrWhiteSpace(skill.Name))
            {
                issues.Add(new ValidationIssue("错误", $"技能 {skill.Id} 缺少名称", skill.Id));
            }

            if (skill.Power is < 0 or > 999)
            {
                issues.Add(new ValidationIssue("错误", $"技能 {skill.Name} 的威力超出 0–999", skill.Name));
            }

            if (skill.Cost is < 0 or > 99)
            {
                issues.Add(new ValidationIssue("错误", $"技能 {skill.Name} 的消耗超出 0–99", skill.Name));
            }
        }

        var pairs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var learnset in Learnsets)
        {
            if (!spiritIds.Contains(learnset.SpiritId))
            {
                issues.Add(new ValidationIssue("错误", $"学习表引用了不存在的精灵：{learnset.SpiritId}", learnset.SpiritId));
            }

            if (!skillIds.Contains(learnset.SkillId))
            {
                issues.Add(new ValidationIssue("错误", $"学习表引用了不存在的技能：{learnset.SkillId}", learnset.SpiritId));
            }

            var key = $"{learnset.SpiritId}\u0001{learnset.SkillId}";
            if (!pairs.Add(key))
            {
                issues.Add(new ValidationIssue("错误", $"学习表重复：{learnset.SpiritId} × {learnset.SkillId}", learnset.SpiritId));
            }

            if (learnset.Level is < 0 or > 100)
            {
                issues.Add(new ValidationIssue("错误", $"学习表等级必须在 0–100：{learnset.SpiritId} × {learnset.SkillId}", learnset.SpiritId));
            }

            if (learnset.Method is not ("精灵技能" or "血脉技能" or "技能石"))
            {
                issues.Add(new ValidationIssue("错误", $"未知学习方式：{learnset.Method}", learnset.SpiritId));
            }
        }

        return issues;
    }

    public void SaveDraft(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, ToJson(), new UTF8Encoding(false));
    }

    /// <summary>备份后原子替换目标文件，返回备份路径。</summary>
    public string ApplyTo(string targetPath)
    {
        targetPath = Path.GetFullPath(targetPath);
        var directory = Path.GetDirectoryName(targetPath)!;
        Directory.CreateDirectory(directory);
        var backup = Path.Combine(directory,
            $"compendium.backup-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        File.Copy(targetPath, backup, overwrite: false);

        var temp = targetPath + ".tmp";
        File.WriteAllText(temp, ToJson(), new UTF8Encoding(false));
        File.Move(temp, targetPath, overwrite: true);
        return backup;
    }

    [GeneratedRegex(@"^spirit-(\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex SpiritIdPattern();

    [GeneratedRegex(@"^skill-(\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex SkillIdPattern();

    internal static string? Str(JsonObject node, string key) =>
        node.TryGetPropertyValue(key, out var value) && value is JsonValue jsonValue &&
        jsonValue.TryGetValue<string>(out var text)
            ? text
            : null;

    internal static int? Int(JsonObject node, string key) =>
        node.TryGetPropertyValue(key, out var value) && value is JsonValue jsonValue &&
        jsonValue.TryGetValue<int>(out var number)
            ? number
            : null;

    internal static double? Number(JsonObject node, string key) =>
        node.TryGetPropertyValue(key, out var value) && value is JsonValue jsonValue &&
        jsonValue.TryGetValue<double>(out var number)
            ? number
            : null;
}

public sealed class DraftSpirit
{
    private readonly DraftPackage _package;

    public DraftSpirit(DraftPackage package, JsonObject node)
    {
        _package = package;
        Node = node;
    }

    public JsonObject Node { get; }

    public string Id => DraftPackage.Str(Node, "id") ?? "";

    public int DexNo
    {
        get => DraftPackage.Int(Node, "dexNo") ?? 0;
        set => Node["dexNo"] = value;
    }

    public string Name
    {
        get => DraftPackage.Str(Node, "name") ?? "";
        set => Node["name"] = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public string? NameEn
    {
        get => DraftPackage.Str(Node, "nameEn");
        set => Node["nameEn"] = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public string? BaseName
    {
        get => DraftPackage.Str(Node, "baseName");
        set => Node["baseName"] = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public string? FormName
    {
        get => DraftPackage.Str(Node, "formName");
        set => Node["formName"] = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public string? Description
    {
        get => DraftPackage.Str(Node, "description");
        set => Node["description"] = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public string? SpeciesId
    {
        get => DraftPackage.Str(Node, "speciesId");
        set => Node["speciesId"] = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public string? EvolutionFrom
    {
        get => EvolutionNode() is { } node ? DraftPackage.Str(node, "from") : null;
        set
        {
            var node = EvolutionNode() ?? new JsonObject();
            Node["evolution"] = node;
            node["from"] = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }
    }

    public string? EvolutionTo
    {
        get => EvolutionNode() is { } node ? DraftPackage.Str(node, "to") : null;
        set
        {
            var node = EvolutionNode() ?? new JsonObject();
            Node["evolution"] = node;
            node["to"] = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }
    }

    public int Order => DraftPackage.Int(Node, "order") ?? 0;

    public bool IsSpecies => Order < 10000;

    public string? Icon => AssetNode() is { } node ? DraftPackage.Str(node, "icon") : null;

    public void SetIcon(string? relative)
    {
        var node = AssetNode() ?? new JsonObject();
        Node["assets"] = node;
        node["icon"] = string.IsNullOrWhiteSpace(relative) ? null : relative.Trim();
    }

    public List<string> TypeList
    {
        get => Node["types"] is JsonArray array
            ? array.OfType<JsonValue>()
                .Select(value => value.TryGetValue<string>(out var text) ? text : null)
                .Where(text => !string.IsNullOrWhiteSpace(text))
                .Cast<string>()
                .ToList()
            : [];
    }

    public string TypesText
    {
        get => string.Join(" / ", TypeList);
        set
        {
            var parts = SplitList(value);
            var array = new JsonArray();
            foreach (var part in parts)
            {
                array.Add(part);
            }

            Node["types"] = array;
        }
    }

    public string AliasesText
    {
        get => Node["aliases"] is JsonArray array
            ? string.Join("，", array.OfType<JsonValue>()
                .Select(value => value.TryGetValue<string>(out var text) ? text : null)
                .Where(text => !string.IsNullOrWhiteSpace(text)))
            : "";
        set
        {
            var array = new JsonArray();
            foreach (var part in SplitList(value))
            {
                array.Add(part);
            }

            Node["aliases"] = array;
        }
    }

    public int Hp
    {
        get => Stat("hp");
        set => Stat("hp", value);
    }

    public int Atk
    {
        get => Stat("atk");
        set => Stat("atk", value);
    }

    public int Spa
    {
        get => Stat("spa");
        set => Stat("spa", value);
    }

    public int Def
    {
        get => Stat("def");
        set => Stat("def", value);
    }

    public int Spd
    {
        get => Stat("spd");
        set => Stat("spd", value);
    }

    public int Spe
    {
        get => Stat("spe");
        set => Stat("spe", value);
    }

    public int Total => Hp + Atk + Spa + Def + Spd + Spe;

    public IEnumerable<(string Name, int Value)> StatValues
    {
        get
        {
            yield return ("HP", Hp);
            yield return ("攻击", Atk);
            yield return ("魔攻", Spa);
            yield return ("防御", Def);
            yield return ("魔防", Spd);
            yield return ("速度", Spe);
        }
    }

    private JsonObject? EvolutionNode() => Node["evolution"] as JsonObject;

    private JsonObject? AssetNode() => Node["assets"] as JsonObject;

    private int Stat(string key) =>
        Node["stats"] is JsonObject stats ? DraftPackage.Int(stats, key) ?? 0 : 0;

    private void Stat(string key, int value)
    {
        var stats = Node["stats"] as JsonObject ?? new JsonObject();
        Node["stats"] = stats;
        stats[key] = Math.Clamp(value, 0, 255);
    }

    internal static List<string> SplitList(string? text) =>
        (text ?? "")
        .Split(['/', ',', '，', '、', ';', '；'], StringSplitOptions.RemoveEmptyEntries)
        .Select(part => part.Trim())
        .Where(part => part.Length > 0)
        .Distinct(StringComparer.Ordinal)
        .ToList();
}

public sealed class DraftSkill
{
    public DraftSkill(DraftPackage package, JsonObject node)
    {
        Package = package;
        Node = node;
    }

    public DraftPackage Package { get; }

    public JsonObject Node { get; }

    public string Id => DraftPackage.Str(Node, "id") ?? "";

    public string Subtitle => $"{Id} · {Type ?? "?"} · {Category ?? "?"}";

    public string DisplayName => $"{Name}（{Id}）";

    public string Name
    {
        get => DraftPackage.Str(Node, "name") ?? "";
        set => Node["name"] = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public string? Type
    {
        get => DraftPackage.Str(Node, "type");
        set => Node["type"] = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public string? Category
    {
        get => DraftPackage.Str(Node, "category");
        set => Node["category"] = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public int? Power
    {
        get => DraftPackage.Int(Node, "power");
        set => Node["power"] = value;
    }

    public int? Cost
    {
        get => DraftPackage.Int(Node, "cost");
        set => Node["cost"] = value;
    }

    public int? Accuracy
    {
        get => DraftPackage.Int(Node, "accuracy");
        set => Node["accuracy"] = value;
    }

    public string? Target
    {
        get => DraftPackage.Str(Node, "target");
        set => Node["target"] = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public string? Text
    {
        get => DraftPackage.Str(Node, "text");
        set => Node["text"] = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public string TagsText
    {
        get => Node["tags"] is JsonArray array
            ? string.Join("，", array.OfType<JsonValue>()
                .Select(value => value.TryGetValue<string>(out var text) ? text : null)
                .Where(text => !string.IsNullOrWhiteSpace(text)))
            : "";
        set
        {
            var array = new JsonArray();
            foreach (var part in DraftSpirit.SplitList(value))
            {
                array.Add(part);
            }

            Node["tags"] = array;
        }
    }
}

public sealed class DraftLearnset
{
    public DraftLearnset(DraftPackage package, JsonObject node)
    {
        Package = package;
        Node = node;
    }

    public DraftPackage Package { get; }

    public JsonObject Node { get; }

    public string SpiritId => DraftPackage.Str(Node, "spirit") ?? "";

    public string SkillId
    {
        get => DraftPackage.Str(Node, "skill") ?? "";
        set => Node["skill"] = value;
    }

    public string? Method
    {
        get => DraftPackage.Str(Node, "method");
        set => Node["method"] = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public int? Level
    {
        get => DraftPackage.Int(Node, "level");
        set => Node["level"] = value;
    }

    public string SkillName => Package.FindSkill(SkillId)?.Name ?? SkillId;
}
