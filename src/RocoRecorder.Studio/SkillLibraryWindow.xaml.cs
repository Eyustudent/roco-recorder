using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace RocoRecorder.Studio;

public partial class SkillLibraryWindow : Window
{
    private readonly DraftPackage _package;
    private readonly ObservableCollection<DraftSkill> _rows = [];
    private DraftSkill? _selected;
    private bool _loading;

    public SkillLibraryWindow(DraftPackage package, string? initialSkillId = null)
    {
        InitializeComponent();
        _package = package;
        SkillList.ItemsSource = _rows;
        RebuildList(initialSkillId);
    }

    private void RebuildList(string? selectId = null)
    {
        var filter = SearchBox.Text.Trim();
        var rows = _package.Skills
            .Where(skill => filter.Length == 0 ||
                            skill.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                            skill.Id.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                            (skill.Type?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false))
            .OrderBy(skill => skill.Name, StringComparer.Ordinal)
            .ToList();

        _loading = true;
        _rows.Clear();
        foreach (var row in rows)
        {
            _rows.Add(row);
        }

        CountText.Text = $"显示 {rows.Count} / {_package.Skills.Count} 个技能";
        var target = rows.FirstOrDefault(skill =>
                         string.Equals(skill.Id, selectId, StringComparison.OrdinalIgnoreCase))
                     ?? rows.FirstOrDefault(skill =>
                         string.Equals(skill.Id, _selected?.Id, StringComparison.OrdinalIgnoreCase))
                     ?? rows.FirstOrDefault();
        SkillList.SelectedItem = target;
        _loading = false;
        if (target is not null)
        {
            FillForm(target);
        }
        else
        {
            EditorPanel.IsEnabled = false;
            EditTitle.Text = "没有匹配的技能";
        }
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => RebuildList();

    private void OnSkillSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || SkillList.SelectedItem is not DraftSkill skill)
        {
            return;
        }

        FillForm(skill);
    }

    private void FillForm(DraftSkill skill)
    {
        _selected = skill;
        EditorPanel.IsEnabled = true;
        EditTitle.Text = skill.Name;
        EditIdText.Text = $"id：{skill.Id}";
        NameBox.Text = skill.Name;
        CategoryBox.Text = skill.Category ?? "";
        TypeBox.Text = skill.Type ?? "";
        PowerBox.Text = skill.Power?.ToString() ?? "";
        CostBox.Text = skill.Cost?.ToString() ?? "";
        AccuracyBox.Text = skill.Accuracy?.ToString() ?? "";
        TargetBox.Text = skill.Target ?? "";
        TextBox2.Text = skill.Text ?? "";
        TagsBox.Text = skill.TagsText;
        StatusText.Text = "";
    }

    private void OnSaveSkill(object sender, RoutedEventArgs e)
    {
        if (_selected is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(NameBox.Text))
        {
            StatusText.Text = "技能名称不能为空。";
            return;
        }

        if (!TryOptionalInt(PowerBox, "威力", 0, 999, out var power) ||
            !TryOptionalInt(CostBox, "消耗", 0, 99, out var cost) ||
            !TryOptionalInt(AccuracyBox, "命中", 0, 999, out var accuracy))
        {
            return;
        }

        _selected.Name = NameBox.Text;
        _selected.Category = CategoryBox.Text;
        _selected.Type = TypeBox.Text;
        _selected.Power = power;
        _selected.Cost = cost;
        _selected.Accuracy = accuracy;
        _selected.Target = TargetBox.Text;
        _selected.Text = TextBox2.Text;
        _selected.TagsText = TagsBox.Text;
        StatusText.Text = $"已修改 {_selected.Id}（尚未保存到文件）";
        EditTitle.Text = _selected.Name;
        var id = _selected.Id;
        RebuildList(id);
    }

    private bool TryOptionalInt(TextBox box, string label, int min, int max, out int? value)
    {
        var text = box.Text.Trim();
        if (text.Length == 0)
        {
            value = null;
            return true;
        }

        if (!int.TryParse(text, out var number) || number < min || number > max)
        {
            StatusText.Text = $"{label} 需要 {min}–{max} 的整数，或留空。";
            value = null;
            return false;
        }

        value = number;
        return true;
    }

    private void OnAddSkill(object sender, RoutedEventArgs e)
    {
        var skill = _package.AddSkill();
        _selected = skill;
        RebuildList(skill.Id);
        FillForm(skill);
        StatusText.Text = $"已新增 {skill.Id}，请填写后点“保存当前技能”。";
    }

    private void OnDeleteSkill(object sender, RoutedEventArgs e)
    {
        if (_selected is null)
        {
            return;
        }

        var references = _package.Learnsets.Count(row =>
            string.Equals(row.SkillId, _selected.Id, StringComparison.OrdinalIgnoreCase));
        if (references > 0)
        {
            StatusText.Text = $"不能删除：{_selected.Name} 仍被 {references} 条学习表引用。";
            return;
        }

        var confirm = MessageBox.Show(this, $"删除技能“{_selected.Name}”？", "确认删除",
            MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        var id = _selected.Id;
        _package.RemoveSkill(_selected);
        _selected = null;
        RebuildList();
        StatusText.Text = $"已删除 {id}（尚未保存到文件）。";
    }

    private void OnClose(object sender, RoutedEventArgs e) => DialogResult = true;
}
