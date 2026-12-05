using System.IO;
using System.Text;
using System.Text.Json;

namespace RocoRecorder.Compendium;

/// <summary>favorites@1：收藏、分组与最近查看的最小本地状态，不写入数据包。</summary>
public sealed class FavoritesState
{
    public string Schema { get; set; } = FavoritesStore.SchemaVersion;

    public List<string> Spirits { get; set; } = [];

    public List<string> Skills { get; set; } = [];

    /// <summary>最近查看的精灵，队首最新，最多 20 条。</summary>
    public List<string> RecentSpirits { get; set; } = [];

    public List<string> RecentSkills { get; set; } = [];

    /// <summary>精灵收藏分组，缺省为“默认”。</summary>
    public Dictionary<string, string> SpiritGroups { get; set; } = new(StringComparer.Ordinal);

    public Dictionary<string, string> SkillGroups { get; set; } = new(StringComparer.Ordinal);

    public bool IsSpiritFavorite(string id) => Spirits.Contains(id, StringComparer.Ordinal);

    public bool IsSkillFavorite(string id) => Skills.Contains(id, StringComparer.Ordinal);

    public string GroupOfSpirit(string id) =>
        SpiritGroups.TryGetValue(id, out var group) && !string.IsNullOrWhiteSpace(group)
            ? group
            : FavoritesStore.DefaultGroup;

    public string GroupOfSkill(string id) =>
        SkillGroups.TryGetValue(id, out var group) && !string.IsNullOrWhiteSpace(group)
            ? group
            : FavoritesStore.DefaultGroup;

    public void Normalize()
    {
        Schema = FavoritesStore.SchemaVersion;
        Spirits = Clean(Spirits, int.MaxValue);
        Skills = Clean(Skills, int.MaxValue);
        RecentSpirits = Clean(RecentSpirits, FavoritesStore.RecentLimit);
        RecentSkills = Clean(RecentSkills, FavoritesStore.RecentLimit);
        SpiritGroups = CleanGroups(SpiritGroups, Spirits);
        SkillGroups = CleanGroups(SkillGroups, Skills);
    }

    private static List<string> Clean(IEnumerable<string>? values, int limit)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>();
        foreach (var value in values ?? [])
        {
            if (!string.IsNullOrWhiteSpace(value) && seen.Add(value) && result.Count < limit)
            {
                result.Add(value);
            }
        }

        return result;
    }

    private static Dictionary<string, string> CleanGroups(
        Dictionary<string, string>? groups,
        IEnumerable<string> favorites)
    {
        var favoriteIds = new HashSet<string>(favorites, StringComparer.Ordinal);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (id, group) in groups ?? [])
        {
            if (favoriteIds.Contains(id) && !string.IsNullOrWhiteSpace(group))
            {
                result[id] = group.Trim();
            }
        }

        return result;
    }
}

public static class FavoritesStore
{
    public const string SchemaVersion = "favorites@1";

    public const int RecentLimit = 20;

    public const string DefaultGroup = "默认";

    public static readonly string[] Groups = ["默认", "主力", "素材"];

    /// <summary>测试时可指向临时文件，避免动到用户收藏。</summary>
    public static string? OverridePath { get; set; }

    public static string DefaultPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "RocoRecorder",
            "favorites.json");

    public static string PathForStorage => OverridePath ?? DefaultPath;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public static FavoritesState Load(string? path = null)
    {
        var target = string.IsNullOrWhiteSpace(path) ? PathForStorage : path;
        try
        {
            if (!File.Exists(target))
            {
                return new FavoritesState();
            }

            var json = File.ReadAllText(target, Encoding.UTF8);
            var state = JsonSerializer.Deserialize<FavoritesState>(json, JsonOptions);
            if (state is null ||
                !string.Equals(state.Schema, SchemaVersion, StringComparison.OrdinalIgnoreCase))
            {
                return new FavoritesState();
            }

            state.Normalize();
            return state;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new FavoritesState();
        }
    }

    public static bool Save(FavoritesState state, string? path = null)
    {
        var target = string.IsNullOrWhiteSpace(path) ? PathForStorage : path;
        try
        {
            state.Normalize();
            var directory = Path.GetDirectoryName(target);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var temp = target + ".tmp";
            var json = JsonSerializer.Serialize(state, JsonOptions);
            File.WriteAllText(temp, json, new UTF8Encoding(false));
            File.Move(temp, target, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    public static void DeleteForTests(string? path = null)
    {
        var target = string.IsNullOrWhiteSpace(path) ? PathForStorage : path;
        try
        {
            if (File.Exists(target))
            {
                File.Delete(target);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 测试清理失败不阻塞自检。
        }
    }
}
