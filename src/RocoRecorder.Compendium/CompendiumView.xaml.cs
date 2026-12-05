using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RocoRecorder.Data;

namespace RocoRecorder.Compendium;

/// <summary>T12 图鉴页：左侧物种列表（虚拟化）+ 右侧详情（种族值、特性、进化、变体、技能池）。</summary>
public partial class CompendiumView : UserControl
{
    private readonly List<SpiritRow> _rows = [];
    private readonly List<SpiritRow> _filteredRows = [];
    private string _page = "list";
    private bool _suppressFilterEvent;

    private CompendiumSnapshot _snapshot = new(null, "未加载", null);
    private CompendiumCatalog? _catalog;
    private Spirit? _currentSpirit;

    public CompendiumView()
    {
        InitializeComponent();
        CompendiumTheme.Apply(this, ThemeStore.Load());
        CanvasHost.Layout = LayoutStore.Load();
        CanvasHost.LayoutEdited += (_, e) =>
        {
            ApplyElementOffsets();
            LayoutEdited?.Invoke(this, e.Layout);
        };
        CanvasHost.LayoutEditStarted += (_, _) => LayoutEditStarted?.Invoke(this, EventArgs.Empty);
        CanvasHost.SelectionChanged += (_, _) => LayoutSelectionChanged?.Invoke(this, EventArgs.Empty);
        CanvasHost.ElementSelectionChanged += (_, _) => LayoutSelectionChanged?.Invoke(this, EventArgs.Empty);
        ApplyElementOffsets();
        Refresh();
    }

    public event EventHandler<CompendiumLayout>? LayoutEdited;

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        ApplyElementOffsets();
    }

    public event EventHandler? LayoutEditStarted;

    public event EventHandler? LayoutSelectionChanged;

    public CompendiumCanvas LayoutCanvas => CanvasHost;

    public CompendiumLayout CurrentLayout => CanvasHost.Layout ?? CompendiumLayout.CreateDefault();

    public string? SelectedLayoutId => CanvasHost.SelectedId;

    public IReadOnlyList<string> LayoutCardIds => ["list", "hero", "abilities", "evolution", "variants", "skills", "source"];

    public void SetLayoutEditing(bool editing)
    {
        CanvasHost.IsEditing = editing;
        if (!editing)
        {
            CanvasHost.Select(null);
        }
    }

    public void SelectLayoutCard(string id) => CanvasHost.Select(id);

    public void SelectLayoutElement(string card, string element) => CanvasHost.SelectElement(card, element);

    public Rect GetLayoutSlot(string id)
    {
        var child = CanvasHost.Children.OfType<FrameworkElement>()
            .FirstOrDefault(element => string.Equals(CompendiumCanvas.GetLayoutId(element), id,
                StringComparison.OrdinalIgnoreCase));
        if (child is null || child.Visibility != Visibility.Visible)
        {
            return Rect.Empty;
        }

        return System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(child);
    }

    public void LoadLayout(CompendiumLayout layout)
    {
        CanvasHost.Layout = layout;
        CanvasHost.EnsureCustomChildren();
        ApplyElementOffsets();
    }

    /// <summary>把 layout@1 的 elements 偏移应用到命名子元素。</summary>
    public void ApplyElementOffsets()
    {
        var layout = CurrentLayout;
        foreach (var (card, element, target) in EnumerateElementTargets())
        {
            var placement = layout.FindElement(card, element);
            if (placement?.Hidden == true)
            {
                target.Visibility = Visibility.Collapsed;
                continue;
            }

            target.Visibility = Visibility.Visible;
            if (CanvasHost.IsFlowMode)
            {
                // 流式布局（窄窗口）使用默认排版，不应用自由偏移。
                CompendiumCanvas.ApplyElementTransform(target, new LayoutElement());
                continue;
            }

            CompendiumCanvas.ApplyElementTransform(target, placement ?? new LayoutElement());
        }
    }

    public void SetToolForTest(EditorTool tool) => CanvasHost.SetTool(tool);

    public void SetTool(EditorTool tool) => CanvasHost.SetTool(tool);

    public string? SelectedElementId => CanvasHost.SelectedElementId;

    public string? SelectedId => CanvasHost.SelectedId;

    public int CustomVisualCountForTest =>
        CanvasHost.Children.OfType<FrameworkElement>()
            .Count(child => CompendiumCanvas.GetLayoutId(child).StartsWith("custom-", StringComparison.OrdinalIgnoreCase));

    public void DeleteSelectedElement() => CanvasHost.DeleteSelectedElement();

    public string? SelectedElementNameForTest =>
        CanvasHost.SelectedElementCard is null
            ? null
            : $"{CanvasHost.SelectedElementCard}/{CanvasHost.SelectedElementId}";

    public string RadarTransformForTest
    {
        get
        {
            var transform = Radar.RenderTransform as TransformGroup;
            var translate = transform?.Children.OfType<TranslateTransform>().FirstOrDefault();
            if (translate is null)
            {
                return "none";
            }

            var rotate = transform!.Children.OfType<RotateTransform>().FirstOrDefault();
            var scale = transform.Children.OfType<ScaleTransform>().FirstOrDefault();
            return $"{translate.X:0},{translate.Y:0};{rotate?.Angle ?? 0:0};{scale?.ScaleX ?? 1:0.##}";
        }
    }

    public bool HasElementTargetForTest(string card, string element) =>
        CanvasHost.HasElementTargetForTest(card, element);

    private IEnumerable<(string Card, string Element, FrameworkElement Target)> EnumerateElementTargets()
    {
        yield return ("hero", "back", BackBtn);
        yield return ("hero", "icon", DetailIcon);
        yield return ("hero", "badge", DexBadge);
        yield return ("hero", "prev", PrevBtn);
        yield return ("hero", "next", NextBtn);
        yield return ("hero", "name", NameText);
        yield return ("hero", "dex", DexText);
        yield return ("hero", "types", TypesPanel);
        yield return ("hero", "description", DescriptionText);
        yield return ("hero", "radar", Radar);
        yield return ("hero", "total", TotalRow);
        yield return ("abilities", "content", AbilitiesHost);
        yield return ("evolution", "content", EvolutionPanel);
        yield return ("variants", "content", VariantsPanel);
        yield return ("skills", "content", SkillsList);
    }

    /// <summary>导航栏/页头显示的数据版本（加载失败时为“无数据（compendium@1）”）。</summary>
    public string DataVersion { get; private set; } = $"无数据（{CompendiumSchema.Version}）";

    public string LayoutModeForTest => CanvasHost.IsFlowMode ? "flow" : "canvas";

    public int LayoutCardCountForTest => CanvasHost.ArrangedCardCount;

    public double LayoutListWidthForTest => CanvasHost.ArrangedListWidth;

    public string AccentHexForTest =>
        Resources["Theme.accent"] is SolidColorBrush brush ? CompendiumTheme.ToHex(brush.Color) : "";

    public double CardRadiusForTest =>
        Resources["Theme.Radius.card"] is CornerRadius value ? value.TopLeft : 0;

    public double HeroNameFontForTest =>
        Resources["Theme.Font.heroName"] is double value ? value : 0;

    public double ElementRadarWidthForTest => Radar.Width;

    public bool ElementShowValuesForTest => Radar.ShowValuesForTest;

    public bool RadarHitTestForTest => Radar.IsHitTestVisible;

    public Color RadarValueColorForTest(int index) => Radar.ValueColorForTest(index);

    public Color? ElementButtonBackgroundForTest =>
        Resources["Theme.E.buttonBackground"] is SolidColorBrush brush ? brush.Color : null;

    public void ApplyThemeForTest(ThemeConfig config)
    {
        CompendiumTheme.Apply(this, config);
        Radar.InvalidateVisual();
    }

    public void ApplyLayoutForTest(CompendiumLayout layout)
    {
        CanvasHost.Layout = layout;
        ApplyElementOffsets();
    }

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

    public int FilterCountForTest(string keyword, string type)
    {
        SearchBox.Text = keyword;
        TypeFilter.SelectedItem = type;
        ApplyFilter();
        return _filteredRows.Count;
    }

    public string ClickFirstRowForTest()
    {
        ShowPage("list");
        SpiritList.SelectedIndex = -1;
        SpiritList.SelectedIndex = 0;
        return PageModeForTest;
    }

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

    /// <summary>供 --compendiumtest 按物种顺序前后切换，返回切换后的详情标题。</summary>
    public string MoveSpeciesForTest(int delta)
    {
        MoveSpecies(delta);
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
        var snapshot = CompendiumStore.Load();
        stopwatch.Stop();
        LoadSnapshot(snapshot);
        LoadMillisecondsForTest = stopwatch.ElapsedMilliseconds;
    }

    /// <summary>用指定数据包刷新视图；Studio 用工作区的 compendium.json 调用。</summary>
    public void LoadSnapshot(CompendiumSnapshot snapshot)
    {
        _snapshot = snapshot;
        _catalog = snapshot.Catalog;

        if (!_snapshot.HasData || _catalog is null)
        {
            DataVersion = _snapshot.DisplayVersion;
            CountText.Text = "0 个物种";
            SpiritList.ItemsSource = null;
            CanvasHost.Visibility = Visibility.Collapsed;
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
        CanvasHost.Visibility = Visibility.Visible;
        EmptyHint.Visibility = Visibility.Collapsed;

        BuildTypeFilter();
        ApplyFilter();
        ShowPage("list");
    }

    private void BuildTypeFilter()
    {
        _suppressFilterEvent = true;
        TypeFilter.Items.Clear();
        TypeFilter.Items.Add("全部属性");
        var types = _rows
            .SelectMany(row => row.Spirit.Types ?? [])
            .Where(type => !string.IsNullOrWhiteSpace(type))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(type => type, StringComparer.Ordinal)
            .ToList();
        foreach (var type in types)
        {
            TypeFilter.Items.Add(type);
        }

        TypeFilter.SelectedIndex = 0;
        _suppressFilterEvent = false;
    }

    private void ApplyFilter()
    {
        if (_rows.Count == 0)
        {
            return;
        }

        var keyword = SearchBox.Text.Trim();
        var type = TypeFilter.SelectedItem as string;
        var filterType = string.IsNullOrWhiteSpace(type) || type == "全部属性" ? null : type;

        _filteredRows.Clear();
        foreach (var row in _rows)
        {
            if (filterType is not null &&
                !(row.Spirit.Types ?? []).Contains(filterType, StringComparer.Ordinal))
            {
                continue;
            }

            if (keyword.Length > 0 &&
                !row.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase) &&
                !row.Spirit.Id.Contains(keyword, StringComparison.OrdinalIgnoreCase) &&
                !row.Subtitle.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            _filteredRows.Add(row);
        }

        SpiritList.ItemsSource = _filteredRows;
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        CountText.Text = filterType is null && keyword.Length == 0
            ? $"{_snapshot.SpeciesCount} 个物种 · {_snapshot.SpiritCount} 条形态 · {_snapshot.SkillCount} 技能"
            : $"筛选 {_filteredRows.Count} / {_rows.Count} 个物种 · 点击进入详情";

        if (_filteredRows.Count == 0)
        {
            EmptyHint.Visibility = Visibility.Visible;
            EmptyStatusText.Text = "没有符合条件的宠物，试试清空搜索或切换属性。";
        }
        else
        {
            EmptyHint.Visibility = Visibility.Collapsed;
        }
    }

    private void OnFilterChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressFilterEvent || _rows.Count == 0)
        {
            return;
        }

        ApplyFilter();
    }

    public void ShowPage(string page)
    {
        _page = string.Equals(page, "detail", StringComparison.OrdinalIgnoreCase) ? "detail" : "list";
        CanvasHost.Page = _page;
        BackBtn.Visibility = _page == "detail" ? Visibility.Visible : Visibility.Collapsed;
        if (_page == "list")
        {
            PageScroll.ScrollToTop();
        }
    }

    public string PageModeForTest => _page;

    private void OnBackClick(object sender, RoutedEventArgs e) => ShowPage("list");

    private void OnSpiritSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_catalog is null || e.AddedItems.Count == 0 || e.AddedItems[0] is not SpiritRow row)
        {
            return;
        }

        if (_page == "list")
        {
            ShowPage("detail");
        }

        ShowDetail(row.Spirit);
    }

    private void ShowDetail(Spirit spirit)
    {
        if (_catalog is null)
        {
            return;
        }

        CanvasHost.Visibility = Visibility.Visible;
        EmptyHint.Visibility = Visibility.Collapsed;

        _currentSpirit = spirit;
        var species = _catalog.FindSpecies(spirit) ?? spirit;
        DetailIcon.Source = IconPathConverter.Load(_snapshot.IconPath(spirit), 256);
        DexBadgeText.Text = $"NO.{spirit.DexNo:000}";
        NameText.Text = spirit.Name;
        NameEnText.Text = spirit.NameEn ?? "";
        NameEnText.Visibility = string.IsNullOrWhiteSpace(NameEnText.Text)
            ? Visibility.Collapsed
            : Visibility.Visible;
        FormNameText.Text = spirit.FormName ?? "";
        FormNameText.Visibility = string.IsNullOrWhiteSpace(FormNameText.Text)
            ? Visibility.Collapsed
            : Visibility.Visible;
        DexText.Text = $"NO.{spirit.DexNo:000} · {spirit.Id}";
        SpeciesRefText.Text = species.Id != spirit.Id ? $"所属物种：{species.Name}" : "";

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

        PageScroll.ScrollToTop();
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

    private void BuildStats(SpiritStats? stats)
    {
        Radar.SetStats(stats);
        StatTotalText.Text = stats?.Total.ToString() ?? "—";
        if (_currentSpirit is not null)
        {
            CanvasHost.UpdateCustomData(_currentSpirit.Name, _currentSpirit.DexNo.ToString(), stats?.Total ?? 0);
        }
    }

    private void BuildAbilities(IReadOnlyList<Ability>? abilities)
    {
        AbilitiesHost.Children.Clear();
        if (abilities is null || abilities.Count == 0)
        {
            AbilitiesHost.Children.Add(new TextBlock
            {
                Text = "未知",
                Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x80)),
                FontSize = 12,
            });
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
                Foreground = new SolidColorBrush(Color.FromRgb(0x24, 0x24, 0x20)),
            });
            if (!string.IsNullOrWhiteSpace(ability.Text))
            {
                panel.Children.Add(new TextBlock
                {
                    Text = ability.Text,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x5E)),
                    FontSize = 11.5,
                    Margin = new Thickness(0, 3, 0, 0),
                    LineHeight = 18,
                });
            }

            AbilitiesHost.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xF8, 0xF8, 0xF2)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xEC, 0xEC, 0xE3)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(11),
                Margin = new Thickness(0, 0, 0, 7),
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
            if (EvolutionPanel.Children.Count > 0)
            {
                EvolutionPanel.Children.Add(new TextBlock
                {
                    Text = "→",
                    FontSize = 18,
                    Foreground = new SolidColorBrush(Color.FromRgb(0xB5, 0xB5, 0xAA)),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 18, 8, 0),
                });
            }

            var active = string.Equals(target.Id, spirit.Id, StringComparison.OrdinalIgnoreCase);
            EvolutionPanel.Children.Add(MakeEvolutionCard(target, active));
        }
    }

    private Button MakeEvolutionCard(Spirit target, bool active)
    {
        var iconSize = ThemeNumber("Theme.EN.evolutionIconSize", 62);
        var panel = new StackPanel { Width = Math.Max(78, iconSize + 16) };
        panel.Children.Add(new Image
        {
            Source = IconPathConverter.Load(_snapshot.IconPath(target), 96),
            Width = iconSize,
            Height = iconSize,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        panel.Children.Add(new TextBlock
        {
            Text = target.Name,
            FontSize = ThemeNumber("Theme.EN.evolutionFontSize", 11),
            FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = active
                ? ThemeBrush("Theme.E.chipActiveText", Color.FromRgb(0x2F, 0x5D, 0x2A))
                : ThemeBrush("Theme.E.chipText", Color.FromRgb(0x3A, 0x3A, 0x35)),
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 5, 0, 0),
        });

        var button = new Button
        {
            Content = panel,
            Style = (Style)FindResource("EvolutionButton"),
            Background = active
                ? ThemeBrush("Theme.E.chipActiveBackground", Color.FromRgb(0xE9, 0xF4, 0xE3))
                : ThemeBrush("Theme.E.evolutionBackground", Color.FromRgb(0xF7, 0xF7, 0xF2)),
            BorderBrush = active
                ? ThemeBrush("Theme.accent", Color.FromRgb(0x6F, 0xAF, 0x5F))
                : ThemeBrush("Theme.E.evolutionBorder", Color.FromRgb(0xE4, 0xE4, 0xDA)),
            Margin = new Thickness(0, 0, 0, 4),
            ToolTip = target.Id,
        };
        button.Click += (_, _) => SelectSpirit(target);
        return button;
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
            Background = active
                ? ThemeBrush("Theme.E.chipActiveBackground", Color.FromRgb(0xDF, 0xEF, 0xD8))
                : ThemeBrush("Theme.E.chipBackground", Color.FromRgb(0xF2, 0xF2, 0xEC)),
            BorderBrush = active
                ? ThemeBrush("Theme.accent", Color.FromRgb(0x6F, 0xAF, 0x5F))
                : ThemeBrush("Theme.E.chipBorder", Color.FromRgb(0xDE, 0xDE, 0xD4)),
            Foreground = active
                ? ThemeBrush("Theme.E.chipActiveText", Color.FromRgb(0x2F, 0x5D, 0x2A))
                : ThemeBrush("Theme.E.chipText", Color.FromRgb(0x33, 0x33, 0x2F)),
            Margin = new Thickness(0, 0, 7, 7),
        };
        button.Click += (_, _) => onClick();
        return button;
    }

    private Brush ThemeBrush(string key, Color fallback) =>
        TryFindResource(key) as Brush ?? new SolidColorBrush(fallback);

    private double ThemeNumber(string key, double fallback) =>
        TryFindResource(key) is double value ? value : fallback;

    private void OnPrevClick(object sender, RoutedEventArgs e) => MoveSpecies(-1);

    private void OnNextClick(object sender, RoutedEventArgs e) => MoveSpecies(1);

    private void MoveSpecies(int delta)
    {
        if (_catalog is null || _catalog.Species.Count == 0)
        {
            return;
        }

        var current = _catalog.FindSpecies(_currentSpirit) ?? _currentSpirit;
        var index = 0;
        for (var i = 0; i < _catalog.Species.Count; i++)
        {
            if (string.Equals(_catalog.Species[i].Id, current?.Id, StringComparison.OrdinalIgnoreCase))
            {
                index = i;
                break;
            }
        }

        var next = (index + delta + _catalog.Species.Count) % _catalog.Species.Count;
        SelectSpirit(_catalog.Species[next]);
    }

    private void SelectSpirit(Spirit spirit)
    {
        ShowPage("detail");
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
