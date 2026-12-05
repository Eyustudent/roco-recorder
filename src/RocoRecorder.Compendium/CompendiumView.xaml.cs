using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RocoRecorder.Data;

namespace RocoRecorder.Compendium;

/// <summary>T12 图鉴页：左侧物种列表（虚拟化）+ 右侧详情（种族值、特性、进化、变体、技能池）。</summary>
public partial class CompendiumView : UserControl
{
    private static readonly string[] StatLabels = ["HP", "攻击", "魔攻", "防御", "魔防", "速度"];

    private readonly TextBlock[] _statValues = new TextBlock[6];
    private readonly ProgressBar[] _statBars = new ProgressBar[6];
    private readonly List<SpiritRow> _rows = [];

    private CompendiumSnapshot _snapshot = new(null, "未加载", null);
    private CompendiumCatalog? _catalog;

    public CompendiumView()
    {
        InitializeComponent();
        BuildStatRows();
        Refresh();
    }

    /// <summary>导航栏/页头显示的数据版本（加载失败时为“无数据（compendium@1）”）。</summary>
    public string DataVersion { get; private set; } = $"无数据（{CompendiumSchema.Version}）";

    /// <summary>供 --compendiumtest 检查列表行数。</summary>
    public int SpeciesCountForTest => _rows.Count;

    /// <summary>供 --compendiumtest 验证虚拟化：当前真正生成容器的行数应远小于总行数。</summary>
    public int RealizedRowCountForTest =>
        _rows.Count == 0
            ? 0
            : Enumerable.Range(0, _rows.Count)
                .Count(index => SpiritList.ItemContainerGenerator.ContainerFromIndex(index) is not null);

    public string DetailTitleForTest => NameText.Text;

    public long LoadMillisecondsForTest { get; private set; }

    public int SkillCountForTest => SkillsList.Items.Count;

    public string FirstSkillForTest =>
        SkillsList.Items.Count > 0 && SkillsList.Items[0] is SpiritSkill skill
            ? $"{skill.Skill.Name}|{skill.Method}|{skill.Level}"
            : "";

    public int VariantCountForTest => VariantsPanel.Children.Count;

    public void ScrollToSkillsForTest() => SkillsList.BringIntoView();

    /// <summary>供 --compendiumtest 按 id 选中并返回当前详情标题。</summary>
    public string SelectSpiritForTest(string id)
    {
        var spirit = _catalog?.Find(id);
        if (spirit is null)
        {
            return "";
        }

        SelectSpirit(spirit);
        return NameText.Text;
    }

    /// <summary>供 --compendiumtest 直接展示某个形态（不改变左侧物种选中行）。</summary>
    public string ShowSpiritForTest(string id)
    {
        var spirit = _catalog?.Find(id);
        if (spirit is null)
        {
            return "";
        }

        ShowDetail(spirit);
        return NameText.Text;
    }

    public void Refresh()
    {
        var stopwatch = Stopwatch.StartNew();
        _snapshot = CompendiumStore.Load();
        stopwatch.Stop();
        LoadMillisecondsForTest = stopwatch.ElapsedMilliseconds;
        _catalog = _snapshot.Catalog;

        if (!_snapshot.HasData || _catalog is null)
        {
            DataVersion = _snapshot.DisplayVersion;
            CountText.Text = "0 个物种";
            SpiritList.ItemsSource = null;
            DetailPanel.Visibility = Visibility.Collapsed;
            EmptyHint.Visibility = Visibility.Visible;
            EmptyStatusText.Text = _snapshot.Status +
                                   (_snapshot.SourcePath is null ? "" : "\n" + _snapshot.SourcePath);
            return;
        }

        DataVersion = _snapshot.DisplayVersion;
        CountText.Text = $"{_snapshot.SpeciesCount} 个物种 · {_snapshot.SpiritCount} 条形态 · {_snapshot.SkillCount} 技能";

        _rows.Clear();
        foreach (var spirit in _catalog.Species)
        {
            var types = spirit.Types ?? [];
            var variantCount = (spirit.Variants?.Count ?? 0) + 1;
            _rows.Add(new SpiritRow
            {
                Spirit = spirit,
                IconPath = _snapshot.IconPath(spirit) ?? "",
                Name = spirit.Name,
                Subtitle = $"NO.{spirit.DexNo:000} · {string.Join(" / ", types)}" +
                           (variantCount > 1 ? $" · {variantCount} 形态" : ""),
                Type1 = types.ElementAtOrDefault(0) ?? "?",
                Type1Brush = TypePalette.Brush(types.ElementAtOrDefault(0)),
                Type2 = types.ElementAtOrDefault(1) ?? "",
                Type2Brush = TypePalette.Brush(types.ElementAtOrDefault(1)),
                Type2Visibility = types.Count > 1 ? Visibility.Visible : Visibility.Collapsed,
            });
        }

        SpiritList.ItemsSource = _rows;
        DetailPanel.Visibility = Visibility.Visible;
        EmptyHint.Visibility = Visibility.Collapsed;

        if (_rows.Count > 0)
        {
            SpiritList.SelectedIndex = 0;
            SpiritList.ScrollIntoView(_rows[0]);
        }
    }

    private void OnSpiritSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_catalog is null || e.AddedItems.Count == 0 || e.AddedItems[0] is not SpiritRow row)
        {
            return;
        }

        ShowDetail(row.Spirit);
    }

    private void ShowDetail(Spirit spirit)
    {
        if (_catalog is null)
        {
            return;
        }

        DetailPanel.Visibility = Visibility.Visible;
        EmptyHint.Visibility = Visibility.Collapsed;

        var species = _catalog.FindSpecies(spirit) ?? spirit;
        DetailIcon.Source = IconPathConverter.Load(_snapshot.IconPath(spirit), 192);
        NameText.Text = spirit.Name;
        DexText.Text = $"NO.{spirit.DexNo:000} · {spirit.Id}" +
                       (string.IsNullOrWhiteSpace(spirit.FormName) ? "" : $" · {spirit.FormName}") +
                       (species.Id != spirit.Id ? $" · 物种 {species.Name}" : "");

        var aliases = spirit.Aliases ?? [];
        AliasText.Text = aliases.Count > 0 ? "别名：" + string.Join("、", aliases) : "";
        AliasText.Visibility = aliases.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        DescriptionText.Text = string.IsNullOrWhiteSpace(spirit.Description)
            ? "暂无图鉴描述。"
            : spirit.Description.Trim();

        BuildTypes(spirit.Types);
        BuildStats(spirit.Stats);
        BuildAbilities(spirit.Abilities);
        BuildEvolution(spirit);
        BuildVariants(spirit, species);
        BuildSkills(spirit);

        SourceText.Text = $"数据版本：{_snapshot.DisplayVersion}";
        if (_snapshot.SourcePath is not null)
        {
            SourceText.Text += $"　来源：{_snapshot.SourcePath}";
        }

        DetailScroll.ScrollToTop();
    }

    private void BuildTypes(IReadOnlyList<string>? types)
    {
        TypesPanel.Children.Clear();
        if (types is null || types.Count == 0)
        {
            AddTypeBadge("未知");
            return;
        }

        foreach (var type in types)
        {
            AddTypeBadge(type);
        }
    }

    private void AddTypeBadge(string type)
    {
        TypesPanel.Children.Add(new Border
        {
            Background = TypePalette.Brush(type),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(8, 2, 8, 2),
            Margin = new Thickness(0, 0, 5, 0),
            Child = new TextBlock { Text = type, FontSize = 11, Foreground = Brushes.White },
        });
    }

    private void BuildStatRows()
    {
        StatsHost.Children.Clear();
        for (var index = 0; index < StatLabels.Length; index++)
        {
            var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var label = new TextBlock
            {
                Text = StatLabels[index],
                Foreground = new SolidColorBrush(Color.FromRgb(0xB8, 0xB8, 0xB8)),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var value = new TextBlock
            {
                Text = "—",
                Foreground = new SolidColorBrush(Color.FromRgb(0xE6, 0xE6, 0xE6)),
                FontSize = 11.5,
                TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
            };

            var bar = new ProgressBar
            {
                Maximum = 180,
                Height = 7,
                Background = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33)),
                Foreground = new SolidColorBrush(Color.FromRgb(0x6F, 0xBF, 0x73)),
                BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
            };

            Grid.SetColumn(label, 0);
            Grid.SetColumn(value, 1);
            Grid.SetColumn(bar, 2);
            grid.Children.Add(label);
            grid.Children.Add(value);
            grid.Children.Add(bar);

            _statValues[index] = value;
            _statBars[index] = bar;
            StatsHost.Children.Add(grid);
        }
    }

    private void BuildStats(SpiritStats? stats)
    {
        if (stats is null)
        {
            StatTotalText.Text = "未知";
            for (var index = 0; index < _statValues.Length; index++)
            {
                _statValues[index].Text = "—";
                _statBars[index].Value = 0;
            }

            return;
        }

        var values = new[] { stats.Hp, stats.Atk, stats.Spa, stats.Def, stats.Spd, stats.Spe };
        for (var index = 0; index < values.Length; index++)
        {
            _statValues[index].Text = values[index].ToString();
            _statBars[index].Value = values[index];
        }

        StatTotalText.Text = $"总和 {stats.Total}";
    }

    private void BuildAbilities(IReadOnlyList<Ability>? abilities)
    {
        AbilitiesHost.Children.Clear();
        if (abilities is null || abilities.Count == 0)
        {
            AbilitiesHost.Children.Add(new TextBlock { Text = "未知", Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x8A)) });
            return;
        }

        foreach (var ability in abilities)
        {
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(ability.Name) ? "未知特性" : ability.Name,
                FontWeight = FontWeights.SemiBold,
                FontSize = 12.5,
            });
            if (!string.IsNullOrWhiteSpace(ability.Text))
            {
                panel.Children.Add(new TextBlock
                {
                    Text = ability.Text,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = new SolidColorBrush(Color.FromRgb(0xA8, 0xA8, 0xA8)),
                    FontSize = 11.5,
                    Margin = new Thickness(0, 2, 0, 0),
                });
            }

            AbilitiesHost.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x2A, 0x2A, 0x2A)),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(9),
                Margin = new Thickness(0, 0, 0, 6),
                Child = panel,
            });
        }
    }

    private void BuildEvolution(Spirit spirit)
    {
        EvolutionPanel.Children.Clear();
        var chain = spirit.EvolutionChain ?? [];
        var targets = chain.Select(_catalog!.Find).Where(row => row is not null).Cast<Spirit>().ToList();
        if (targets.Count < 2)
        {
            EvolutionCard.Visibility = Visibility.Collapsed;
            return;
        }

        EvolutionCard.Visibility = Visibility.Visible;
        foreach (var target in targets)
        {
            var active = string.Equals(target.Id, spirit.Id, StringComparison.OrdinalIgnoreCase);
            EvolutionPanel.Children.Add(MakeChip(target.Name, active, () => SelectSpirit(target)));
        }
    }

    private void BuildVariants(Spirit spirit, Spirit species)
    {
        VariantsPanel.Children.Clear();
        var forms = _catalog!.FormsOf(species);
        if (forms.Count < 2)
        {
            VariantsCard.Visibility = Visibility.Collapsed;
            return;
        }

        VariantsCard.Visibility = Visibility.Visible;
        foreach (var form in forms)
        {
            var active = string.Equals(form.Id, spirit.Id, StringComparison.OrdinalIgnoreCase);
            VariantsPanel.Children.Add(MakeChip(form.Name, active, () => ShowDetail(form)));
        }
    }

    private void BuildSkills(Spirit spirit)
    {
        var skills = _catalog!.SkillsOf(spirit);
        SkillsList.ItemsSource = skills;
        SkillCountText.Text = skills.Count == 0 ? "该形态暂无学习表" : $"{skills.Count} 条";
    }

    private Button MakeChip(string text, bool active, Action onClick)
    {
        var button = new Button
        {
            Content = text,
            Style = (Style)FindResource("ChipButton"),
            Background = new SolidColorBrush(active
                ? Color.FromRgb(0x3E, 0x5A, 0x3E)
                : Color.FromRgb(0x2D, 0x2D, 0x2D)),
            BorderBrush = new SolidColorBrush(active
                ? Color.FromRgb(0x6F, 0xBF, 0x73)
                : Color.FromRgb(0x3C, 0x3C, 0x3C)),
        };
        button.Click += (_, _) => onClick();
        return button;
    }

    private void SelectSpirit(Spirit spirit)
    {
        var row = _rows.FirstOrDefault(candidate => string.Equals(candidate.Spirit.Id, spirit.Id, StringComparison.OrdinalIgnoreCase))
                  ?? _rows.FirstOrDefault(candidate => candidate.Spirit.DexNo == spirit.DexNo);
        if (row is null)
        {
            ShowDetail(spirit);
            return;
        }

        if (ReferenceEquals(SpiritList.SelectedItem, row))
        {
            ShowDetail(row.Spirit);
        }
        else
        {
            SpiritList.SelectedItem = row;
        }

        SpiritList.ScrollIntoView(row);
    }
}

/// <summary>列表行：只存展示所需的轻量字段，图标按路径延迟加载。</summary>
public sealed class SpiritRow
{
    public required Spirit Spirit { get; init; }

    public required string IconPath { get; init; }

    public required string Name { get; init; }

    public required string Subtitle { get; init; }

    public required string Type1 { get; init; }

    public required Brush Type1Brush { get; init; }

    public required string Type2 { get; init; }

    public required Brush Type2Brush { get; init; }

    public required Visibility Type2Visibility { get; init; }
}
