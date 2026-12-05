using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;

namespace RocoRecorder.Studio;

public sealed class LearnsetRow : INotifyPropertyChanged
{
    private string _skillId = "";
    private string _method = "精灵技能";
    private string _levelText = "1";

    public string SkillId
    {
        get => _skillId;
        set => Set(ref _skillId, value);
    }

    public string Method
    {
        get => _method;
        set => Set(ref _method, value);
    }

    public string LevelText
    {
        get => _levelText;
        set => Set(ref _levelText, value);
    }

    public int? Level => int.TryParse(LevelText.Trim(), out var level) ? level : null;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set(ref string field, string value, [CallerMemberName] string? name = null)
    {
        if (field == value)
        {
            return;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

public partial class LearnsetEditorWindow : Window
{
    private static readonly string[] Methods = ["精灵技能", "血脉技能", "技能石"];

    private readonly DraftPackage _package;
    private readonly DraftSpirit _spirit;
    private readonly ObservableCollection<LearnsetRow> _rows = [];

    public LearnsetEditorWindow(DraftPackage package, DraftSpirit spirit)
    {
        InitializeComponent();
        _package = package;
        _spirit = spirit;
        TitleText.Text = $"技能池 · {spirit.Name}";
        SubtitleText.Text = $"id：{spirit.Id} · 共 {package.Learnsets.Count(row => row.SpiritId == spirit.Id)} 条学习关系";

        SkillColumn.ItemsSource = package.Skills;
        MethodColumn.ItemsSource = Methods;
        AddSkillCombo.ItemsSource = package.Skills;
        AddSkillCombo.SelectedIndex = 0;

        LearnsetGrid.ItemsSource = _rows;
        foreach (var row in package.Learnsets
                     .Where(row => string.Equals(row.SpiritId, spirit.Id, StringComparison.OrdinalIgnoreCase))
                     .OrderBy(row => MethodOrder(row.Method))
                     .ThenBy(row => row.Level ?? int.MaxValue))
        {
            _rows.Add(new LearnsetRow
            {
                SkillId = row.SkillId,
                Method = row.Method ?? "精灵技能",
                LevelText = row.Level?.ToString() ?? "",
            });
        }

        StatusText.Text = $"当前 {_rows.Count} 条；修改后点“保存学习表”。";
    }

    private void OnAddRow(object sender, RoutedEventArgs e)
    {
        if (AddSkillCombo.SelectedItem is not DraftSkill skill)
        {
            StatusText.Text = "先选择一个技能。";
            return;
        }

        if (_rows.Any(row => string.Equals(row.SkillId, skill.Id, StringComparison.OrdinalIgnoreCase)))
        {
            StatusText.Text = $"“{skill.Name}” 已在该精灵的技能池中。";
            return;
        }

        var method = (AddMethodCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "精灵技能";
        var levelText = AddLevelBox.Text.Trim();
        if (levelText.Length == 0)
        {
            levelText = "1";
        }

        if (!int.TryParse(levelText, out var level) || level is < 0 or > 100)
        {
            StatusText.Text = "等级需要 0–100 的整数。";
            return;
        }

        _rows.Add(new LearnsetRow { SkillId = skill.Id, Method = method, LevelText = level.ToString() });
        StatusText.Text = $"已添加 {skill.Name}（{method} / {level}）。";
    }

    private void OnRemoveRow(object sender, RoutedEventArgs e)
    {
        if (LearnsetGrid.SelectedItem is not LearnsetRow row)
        {
            StatusText.Text = "先选中要删除的一行。";
            return;
        }

        _rows.Remove(row);
        StatusText.Text = "已从技能池移除（点保存后写入草稿）。";
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var result = new List<(string SkillId, string Method, int Level)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var row in _rows)
        {
            if (_package.FindSkill(row.SkillId) is null)
            {
                StatusText.Text = $"技能不存在：{row.SkillId}";
                return;
            }

            if (!Methods.Contains(row.Method))
            {
                StatusText.Text = $"无效学习方式：{row.Method}";
                return;
            }

            if (row.Level is not { } level || level is < 0 or > 100)
            {
                StatusText.Text = $"等级必须在 0–100：{row.LevelText}";
                return;
            }

            if (!seen.Add(row.SkillId))
            {
                StatusText.Text = $"重复技能：{row.SkillId}";
                return;
            }

            result.Add((row.SkillId, row.Method, level));
        }

        _package.ReplaceLearnsets(_spirit.Id, result);
        DialogResult = true;
    }

    private void OnOpenSkills(object sender, RoutedEventArgs e)
    {
        var window = new SkillLibraryWindow(_package) { Owner = this };
        window.ShowDialog();
        var selected = (AddSkillCombo.SelectedItem as DraftSkill)?.Id;
        AddSkillCombo.ItemsSource = null;
        AddSkillCombo.ItemsSource = _package.Skills;
        AddSkillCombo.ItemsSource = _package.Skills.OrderBy(skill => skill.Name, StringComparer.Ordinal).ToList();
        SkillColumn.ItemsSource = _package.Skills;
        AddSkillCombo.SelectedItem = _package.Skills.FirstOrDefault(skill => skill.Id == selected)
                                     ?? _package.Skills.FirstOrDefault();
        StatusText.Text = "技能库已更新；如删除了本页引用的技能会被阻止。";
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private static int MethodOrder(string? method) => method switch
    {
        "精灵技能" => 0,
        "血脉技能" => 1,
        "技能石" => 2,
        _ => 3,
    };
}
