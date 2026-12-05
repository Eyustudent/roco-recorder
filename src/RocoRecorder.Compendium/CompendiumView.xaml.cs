using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using RocoRecorder.Data;

namespace RocoRecorder.Compendium;

/// <summary>T12 图鉴页：左侧物种列表（虚拟化）+ 右侧详情（种族值、特性、进化、变体、技能池）。</summary>
public partial class CompendiumView : UserControl
{
    private readonly List<SpiritRow> _rows = [];
    private readonly List<SpiritRow> _filteredRows = [];
    private readonly List<SkillRow> _skillRows = [];
    private readonly List<SkillRow> _filteredSkillRows = [];
    private string _page = "list";
    private string _tab = "spirits";
    private string _skillPage = "list";
    private string _sort = "dex-asc";
    private bool _suppressFilterEvent;
    private bool _suppressSkillFilterEvent;
    private string? _returnToSkillId;
    private string _typeView = "attack";
    private int _typeRowCount;
    private readonly Dictionary<(string Row, string Column), TextBlock> _typeCells = [];
    private const int MaxCompareSpirits = 4;
    private readonly List<Spirit> _compareSpirits = [];
    private string? _compareBaselineId;
    private bool _suppressSpiritSelection;
    private readonly Dictionary<(string Label, int Index), string> _compareValues = [];
    private int _compareCommonCount;
    private readonly List<int> _compareUniqueCounts = [];
    private FavoritesState _favorites = new();
    private string _scope = "all";
    private string _skillScope = "all";
    private bool _suppressFavoriteEvent;

    private CompendiumSnapshot _snapshot = new(null, "未加载", null);
    private CompendiumCatalog? _catalog;
    private Spirit? _currentSpirit;
    private Skill? _currentSkill;

    public CompendiumView()
    {
        InitializeComponent();
        _favorites = FavoritesStore.Load();
        _suppressFilterEvent = true;
        SortFilter.SelectedIndex = 0;
        ScopeFilter.SelectedIndex = 0;
        _suppressFilterEvent = false;
        _suppressSkillFilterEvent = true;
        SkillScopeFilter.SelectedIndex = 0;
        _suppressSkillFilterEvent = false;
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
            CountText.Text = "匹配 0 / 总数 0";
            SkillListCountText.Text = "匹配 0 / 总数 0";
            SpiritList.ItemsSource = null;
            SkillList.ItemsSource = null;
            SkillLearnersList.ItemsSource = null;
            PageScroll.Visibility = Visibility.Collapsed;
            SkillScroll.Visibility = Visibility.Collapsed;
            TypeScroll.Visibility = Visibility.Collapsed;
            CompareScroll.Visibility = Visibility.Collapsed;
            CanvasHost.Visibility = Visibility.Collapsed;
            EmptyHint.Visibility = Visibility.Visible;
            EmptyStatusText.Text = _snapshot.Status +
                                   (_snapshot.SourcePath is null ? "" : "\n" + _snapshot.SourcePath);
            return;
        }

        DataVersion = _snapshot.DisplayVersion;

        var compareIds = _compareSpirits.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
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
                SearchText = BuildSearchText(spirit),
                Type1 = types.ElementAtOrDefault(0) ?? "?",
                Type1Brush = TypePalette.Brush(types.ElementAtOrDefault(0)),
                Type2 = types.ElementAtOrDefault(1) ?? "",
                Type2Brush = TypePalette.Brush(types.ElementAtOrDefault(1)),
                Type2Visibility = types.Count > 1 ? Visibility.Visible : Visibility.Collapsed,
                IsCompared = compareIds.Contains(spirit.Id),
                IsFavorite = _favorites.IsSpiritFavorite(spirit.Id),
                FavoriteGroup = _favorites.GroupOfSpirit(spirit.Id),
            });
        }

        _compareSpirits.Clear();
        foreach (var row in _rows.Where(r => r.IsCompared))
        {
            _compareSpirits.Add(row.Spirit);
        }

        SpiritList.ItemsSource = _rows;
        CanvasHost.Visibility = Visibility.Visible;
        PageScroll.Visibility = Visibility.Visible;
        EmptyHint.Visibility = Visibility.Collapsed;
        UpdateCompareUi();

        BuildTypeFilter();
        BuildSkillCatalog();
        BuildTypeMatrix();
        ApplyFilter();
        ShowPage("list");
        ShowTab("spirits");
    }

    /// <summary>列表搜索文本：名称、编号、别名、形态名与形态别名。</summary>
    private string BuildSearchText(Spirit spirit)
    {
        var parts = new List<string>
        {
            spirit.Name,
            spirit.Id,
            spirit.DexNo.ToString(),
            $"NO.{spirit.DexNo:000}",
            spirit.BaseName ?? "",
            spirit.FormName ?? "",
        };
        if (spirit.Aliases is not null)
        {
            parts.AddRange(spirit.Aliases);
        }

        if (_catalog is not null)
        {
            foreach (var form in _catalog.FormsOf(spirit))
            {
                parts.Add(form.Name);
                parts.Add(form.BaseName ?? "");
                parts.Add(form.FormName ?? "");
                if (form.Aliases is not null)
                {
                    parts.AddRange(form.Aliases);
                }
            }
        }

        return string.Join("\n", parts
            .Where(part => !string.IsNullOrWhiteSpace(part))
            .Distinct(StringComparer.OrdinalIgnoreCase));
    }

    private void BuildSkillCatalog()
    {
        _skillRows.Clear();
        if (_catalog is not null)
        {
            foreach (var skill in _catalog.SkillsById.Values
                         .OrderBy(skill => skill.Id, StringComparer.OrdinalIgnoreCase))
            {
                _skillRows.Add(new SkillRow
                {
                    Skill = skill,
                    Name = skill.Name,
                    Type = skill.Type ?? "?",
                    TypeBrush = TypePalette.Brush(skill.Type),
                    Category = skill.Category ?? "",
                    PowerText = skill.Power?.ToString() ?? "—",
                    CostText = skill.Cost?.ToString() ?? "—",
                    Text = string.IsNullOrWhiteSpace(skill.Text) ? "—" : skill.Text.Trim(),
                    IsFavorite = _favorites.IsSkillFavorite(skill.Id),
                    FavoriteGroup = _favorites.GroupOfSkill(skill.Id),
                });
            }
        }

        BuildSkillFilters();
        SkillList.ItemsSource = _skillRows;
        ApplySkillFilter();
    }

    private void BuildSkillFilters()
    {
        _suppressSkillFilterEvent = true;
        SkillTypeFilter.Items.Clear();
        SkillTypeFilter.Items.Add("全部属性");
        foreach (var type in _skillRows
                     .Select(row => row.Type)
                     .Where(type => !string.IsNullOrWhiteSpace(type) && type != "?")
                     .Distinct(StringComparer.Ordinal)
                     .OrderBy(type => type, StringComparer.Ordinal))
        {
            SkillTypeFilter.Items.Add(type);
        }

        SkillCategoryFilter.Items.Clear();
        SkillCategoryFilter.Items.Add("全部类别");
        foreach (var category in new[] { "物攻", "魔攻", "防御", "状态" })
        {
            if (_skillRows.Any(row => string.Equals(row.Category, category, StringComparison.Ordinal)))
            {
                SkillCategoryFilter.Items.Add(category);
            }
        }

        SkillTypeFilter.SelectedIndex = 0;
        SkillCategoryFilter.SelectedIndex = 0;
        _suppressSkillFilterEvent = false;
    }

    private void BuildTypeMatrix()
    {
        TypeMatrixHost.Children.Clear();
        TypeMatrixHost.RowDefinitions.Clear();
        TypeMatrixHost.ColumnDefinitions.Clear();
        _typeCells.Clear();
        _typeRowCount = 0;

        var chart = _snapshot.Package?.TypeChart?.Attack;
        if (chart is not { Count: > 0 } ||
            !CanonicalTypes.All(type => chart.ContainsKey(type)))
        {
            TypeMatrixScroll.Visibility = Visibility.Collapsed;
            TypeEmptyPanel.Visibility = Visibility.Visible;
            TypeDataStatusText.Text = chart is { Count: > 0 }
                ? $"typeChart 数据不完整（{chart.Count} 个攻击属性），为避免误导，本页不展示残缺矩阵。"
                : "compendium.json 的 typeChart 为空。为避免误导，本页不展示猜测倍率。";
            TypeSourceText.Visibility = Visibility.Collapsed;
            return;
        }

        TypeMatrixScroll.Visibility = Visibility.Visible;
        TypeEmptyPanel.Visibility = Visibility.Collapsed;
        TypeSourceText.Visibility = Visibility.Visible;

        var defenseView = _typeView == "defense";
        TypeMatrixHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        foreach (var _ in CanonicalTypes)
        {
            TypeMatrixHost.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(1, GridUnitType.Star),
            });
        }

        TypeMatrixHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
        foreach (var _ in CanonicalTypes)
        {
            TypeMatrixHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
        }

        AddTypeCell(CreateTypeCorner(defenseView ? "守＼攻" : "攻＼守"), 0, 0);

        for (var index = 0; index < CanonicalTypes.Length; index++)
        {
            AddTypeCell(CreateTypeHeader(CanonicalTypes[index], isRow: false), 0, index + 1);
            AddTypeCell(CreateTypeHeader(CanonicalTypes[index], isRow: true), index + 1, 0);
        }

        for (var row = 0; row < CanonicalTypes.Length; row++)
        {
            var rowType = CanonicalTypes[row];
            for (var column = 0; column < CanonicalTypes.Length; column++)
            {
                var columnType = CanonicalTypes[column];
                var attacker = defenseView ? columnType : rowType;
                var defender = defenseView ? rowType : columnType;
                var multiplier = chart.TryGetValue(attacker, out var attackRow) &&
                                 attackRow is not null &&
                                 attackRow.TryGetValue(defender, out var value)
                    ? value
                    : 1d;
                var cell = CreateTypeValueCell(attacker, defender, multiplier);
                AddTypeCell(cell, row + 1, column + 1);
                _typeCells[(rowType, columnType)] = cell;
            }
        }

        _typeRowCount = CanonicalTypes.Length;
        UpdateTypeViewButtons();
    }

    private void AddTypeCell(UIElement element, int row, int column)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        TypeMatrixHost.Children.Add(element);
    }

    private static Border CreateTypeCorner(string text)
    {
        return new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x22)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x30)),
            BorderThickness = new Thickness(0.5),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 9,
                Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }

    private static Border CreateTypeHeader(string type, bool isRow)
    {
        var brush = TypePalette.Brush(type);
        return new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2C)),
            BorderThickness = new Thickness(0.5),
            ToolTip = isRow ? $"行：{type}" : $"列：{type}",
            Child = new TextBlock
            {
                Text = type,
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = brush,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
    }

    private static TextBlock CreateTypeValueCell(string attacker, string defender, double multiplier)
    {
        var (text, background, foreground) = multiplier switch
        {
            >= 2 => ("2", new SolidColorBrush(Color.FromRgb(0x2A, 0x1A, 0x1A)),
                new SolidColorBrush(Color.FromRgb(0xE8, 0xA0, 0xA0))),
            <= 0.5 => ("0.5", new SolidColorBrush(Color.FromRgb(0x18, 0x25, 0x1C)),
                new SolidColorBrush(Color.FromRgb(0x9B, 0xD0, 0xA6))),
            _ => ("1", new SolidColorBrush(Color.FromRgb(0x17, 0x17, 0x1A)),
                new SolidColorBrush(Color.FromRgb(0x70, 0x6C, 0x65))),
        };

        return new TextBlock
        {
            Text = text,
            FontSize = 9.5,
            Background = background,
            Foreground = foreground,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(0, 6, 0, 0),
            Margin = new Thickness(0.5),
            ToolTip = $"{attacker} → {defender}：×{FormatMultiplier(multiplier)}",
        };
    }

    private static string FormatMultiplier(double value) =>
        value == Math.Floor(value) ? value.ToString("0") : value.ToString("0.0#");

    private void UpdateTypeViewButtons()
    {
        var defenseView = _typeView == "defense";
        SetTabActive(AttackViewBtn, !defenseView);
        SetTabActive(DefenseViewBtn, defenseView);
        TypeViewHint.Text = defenseView
            ? "行=防守方，列=攻击方；数值为攻击方打防守方的倍率"
            : "行=攻击方，列=防守方；数值为攻击方打防守方的倍率";
    }

    private void OnTypeViewClick(object sender, RoutedEventArgs e)
    {
        var view = sender is FrameworkElement { Name: "DefenseViewBtn" } ? "defense" : "attack";
        if (string.Equals(_typeView, view, StringComparison.Ordinal))
        {
            return;
        }

        _typeView = view;
        BuildTypeMatrix();
    }

    public string TypeViewForTest => _typeView;

    public int TypeMatrixRowCountForTest => _typeRowCount;

    public int TypeMatrixCellCountForTest => _typeCells.Count;

    public string TypeMultiplierForTest(string attacker, string defender)
    {
        var chart = _snapshot.Package?.TypeChart?.Attack;
        var value = chart is not null && chart.TryGetValue(attacker, out var row) &&
                    row.TryGetValue(defender, out var found)
            ? found
            : 1d;
        return FormatMultiplier(value);
    }

    public string SetTypeViewForTest(string view)
    {
        _typeView = string.Equals(view, "defense", StringComparison.OrdinalIgnoreCase) ? "defense" : "attack";
        BuildTypeMatrix();
        return _typeView;
    }

    private static readonly string[] CanonicalTypes =
    [
        "普通", "草", "火", "水", "光", "冰", "电", "地",
        "翼", "毒", "虫", "龙", "幻", "萌", "武", "幽", "恶", "机械",
    ];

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
        _sort = SelectedSort();
        _scope = SelectedScope();

        _filteredRows.Clear();
        foreach (var row in _rows)
        {
            if (filterType is not null &&
                !(row.Spirit.Types ?? []).Contains(filterType, StringComparer.Ordinal))
            {
                continue;
            }

            if (_scope == "favorites" && !row.IsFavorite)
            {
                continue;
            }

            if (_scope == "recent" && !_favorites.RecentSpirits.Contains(row.Spirit.Id, StringComparer.Ordinal))
            {
                continue;
            }

            if (keyword.Length > 0 &&
                !row.SearchText.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            _filteredRows.Add(row);
        }

        if (_scope == "recent")
        {
            SortRowsByRecent(_filteredRows);
        }
        else
        {
            SortRows(_filteredRows);
        }

        SpiritList.ItemsSource = null;
        SpiritList.ItemsSource = _filteredRows;
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        CountText.Text = $"匹配 {_filteredRows.Count} / 总数 {_rows.Count}";
        CountText.ToolTip = $"{_snapshot.SpeciesCount} 个物种 · {_snapshot.SpiritCount} 条形态 · {_snapshot.SkillCount} 技能" +
                            $"\n收藏 {_favorites.Spirits.Count} · 最近 {_favorites.RecentSpirits.Count}";
        ScopeFilter.ToolTip = $"收藏 {_favorites.Spirits.Count} 只 · 最近 {_favorites.RecentSpirits.Count} 只";

        ListEmptyText.Text = _scope switch
        {
            "favorites" => "还没有收藏的宠物；点行尾 ☆ 即可收藏。",
            "recent" => "还没有最近查看的宠物。",
            _ => "没有符合条件的宠物，试试清空搜索或切换属性。",
        };
        ListEmptyText.Visibility = _filteredRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyHint.Visibility = Visibility.Collapsed;
    }

    private string SelectedSort() =>
        SortFilter.SelectedItem is ComboBoxItem { Tag: string tag } ? tag : "dex-asc";

    private string SelectedScope() =>
        ScopeFilter.SelectedItem is ComboBoxItem { Tag: string tag } ? tag : "all";

    private string SelectedSkillScope() =>
        SkillScopeFilter.SelectedItem is ComboBoxItem { Tag: string tag } ? tag : "all";

    private void SortRowsByRecent(List<SpiritRow> rows)
    {
        var order = _favorites.RecentSpirits
            .Select((id, index) => (id, index))
            .ToDictionary(pair => pair.id, pair => pair.index, StringComparer.Ordinal);
        rows.Sort((left, right) =>
        {
            var leftIndex = order.TryGetValue(left.Spirit.Id, out var leftValue) ? leftValue : int.MaxValue;
            var rightIndex = order.TryGetValue(right.Spirit.Id, out var rightValue) ? rightValue : int.MaxValue;
            return leftIndex.CompareTo(rightIndex);
        });
    }

    private void SortRows(List<SpiritRow> rows)
    {
        switch (_sort)
        {
            case "dex-desc":
                rows.Sort((left, right) =>
                {
                    var byDex = right.Spirit.DexNo.CompareTo(left.Spirit.DexNo);
                    return byDex != 0 ? byDex : string.Compare(left.Name, right.Name, StringComparison.CurrentCulture);
                });
                break;
            case "name":
                rows.Sort((left, right) =>
                {
                    var byName = string.Compare(left.Name, right.Name, StringComparison.CurrentCulture);
                    return byName != 0 ? byName : left.Spirit.DexNo.CompareTo(right.Spirit.DexNo);
                });
                break;
            case "total-desc":
                rows.Sort((left, right) =>
                {
                    var byTotal = (right.Spirit.Stats?.Total ?? 0).CompareTo(left.Spirit.Stats?.Total ?? 0);
                    return byTotal != 0 ? byTotal : left.Spirit.DexNo.CompareTo(right.Spirit.DexNo);
                });
                break;
            default:
                rows.Sort((left, right) =>
                {
                    var byDex = left.Spirit.DexNo.CompareTo(right.Spirit.DexNo);
                    return byDex != 0 ? byDex : string.Compare(left.Name, right.Name, StringComparison.CurrentCulture);
                });
                break;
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

    private void OnClearFilterClick(object sender, RoutedEventArgs e) => ClearFilters();

    private void ClearFilters()
    {
        _suppressFilterEvent = true;
        SearchBox.Text = "";
        TypeFilter.SelectedIndex = 0;
        ScopeFilter.SelectedIndex = 0;
        _suppressFilterEvent = false;
        ApplyFilter();
    }

    public int ClearFiltersForTest()
    {
        ClearFilters();
        return _filteredRows.Count;
    }

    public int SetSortForTest(string sort)
    {
        foreach (var item in SortFilter.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag as string, sort, StringComparison.OrdinalIgnoreCase))
            {
                _suppressFilterEvent = true;
                SortFilter.SelectedItem = item;
                _suppressFilterEvent = false;
                break;
            }
        }

        ApplyFilter();
        return _filteredRows.Count;
    }

    private void OnTabClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement element)
        {
            return;
        }

        var tab = element.Name.StartsWith("Skill", StringComparison.Ordinal)
            ? "skills"
            : element.Name.StartsWith("Type", StringComparison.Ordinal)
                ? "types"
                : element.Name.StartsWith("Compare", StringComparison.Ordinal) ? "compare" : "spirits";
        ShowTab(tab);
    }

    public void ShowTab(string tab)
    {
        _tab = tab is "skills" or "types" or "compare" ? tab : "spirits";
        PageScroll.Visibility = _tab == "spirits" ? Visibility.Visible : Visibility.Collapsed;
        SkillScroll.Visibility = _tab == "skills" ? Visibility.Visible : Visibility.Collapsed;
        TypeScroll.Visibility = _tab == "types" ? Visibility.Visible : Visibility.Collapsed;
        CompareScroll.Visibility = _tab == "compare" ? Visibility.Visible : Visibility.Collapsed;

        SetTabActive(SpiritTab, _tab == "spirits");
        SetTabActive(SpiritTab2, _tab == "spirits");
        SetTabActive(SpiritTab3, _tab == "spirits");
        SetTabActive(SpiritTab4, _tab == "spirits");
        SetTabActive(SkillTab, _tab == "skills");
        SetTabActive(SkillTab2, _tab == "skills");
        SetTabActive(SkillTab3, _tab == "skills");
        SetTabActive(SkillTab4, _tab == "skills");
        SetTabActive(TypeTab, _tab == "types");
        SetTabActive(TypeTab2, _tab == "types");
        SetTabActive(TypeTab3, _tab == "types");
        SetTabActive(TypeTab4, _tab == "types");
        SetTabActive(CompareTab, _tab == "compare");
        SetTabActive(CompareTab2, _tab == "compare");
        SetTabActive(CompareTab3, _tab == "compare");
        SetTabActive(CompareTab4, _tab == "compare");

        if (_tab == "skills")
        {
            ShowSkillPage(_skillPage);
        }
        else if (_tab == "types")
        {
            if (_typeCells.Count == 0)
            {
                BuildTypeMatrix();
            }

            TypeScroll.ScrollToTop();
        }
        else if (_tab == "compare")
        {
            BuildCompare();
            CompareScroll.ScrollToTop();
        }
        else
        {
            PageScroll.ScrollToTop();
        }
    }

    private static void SetTabActive(Button button, bool active)
    {
        if (active)
        {
            button.Tag = "active";
        }
        else
        {
            button.ClearValue(FrameworkElement.TagProperty);
        }
    }

    private static readonly (string Label, Func<Spirit, int> Selector)[] CompareStatRows =
    [
        ("种族值总和", spirit => spirit.Stats?.Total ?? 0),
        ("体力", spirit => spirit.Stats?.Hp ?? 0),
        ("攻击", spirit => spirit.Stats?.Atk ?? 0),
        ("魔攻", spirit => spirit.Stats?.Spa ?? 0),
        ("防御", spirit => spirit.Stats?.Def ?? 0),
        ("魔抗", spirit => spirit.Stats?.Spd ?? 0),
        ("速度", spirit => spirit.Stats?.Spe ?? 0),
    ];

    private void OnCompareCheckPreview(object sender, MouseButtonEventArgs e)
    {
        _suppressSpiritSelection = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => _suppressSpiritSelection = false));
    }

    private void OnCompareCheckClick(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: SpiritRow row } box)
        {
            return;
        }

        var exists = _compareSpirits.Any(spirit => spirit.Id == row.Spirit.Id);
        if (box.IsChecked == true)
        {
            if (!exists)
            {
                if (_compareSpirits.Count >= MaxCompareSpirits)
                {
                    box.IsChecked = false;
                    row.IsCompared = false;
                    return;
                }

                _compareSpirits.Add(row.Spirit);
            }
        }
        else if (exists)
        {
            _compareSpirits.RemoveAll(spirit => spirit.Id == row.Spirit.Id);
        }

        if (_compareSpirits.Count == 0)
        {
            _compareBaselineId = null;
        }

        UpdateCompareUi();
        if (_tab == "compare")
        {
            BuildCompare();
        }
    }

    private void OnCompareOpenClick(object sender, RoutedEventArgs e)
    {
        if (_compareSpirits.Count >= 2)
        {
            ShowTab("compare");
        }
    }

    private void OnCompareGoListClick(object sender, RoutedEventArgs e)
    {
        ShowPage("list");
        ShowTab("spirits");
    }

    private void OnCompareClearClick(object sender, RoutedEventArgs e)
    {
        ClearCompare();
    }

    private void OnCompareRemoveClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string id })
        {
            return;
        }

        _compareSpirits.RemoveAll(spirit => spirit.Id == id);
        if (_compareSpirits.Count == 0)
        {
            _compareBaselineId = null;
        }

        SyncCompareRows();
        UpdateCompareUi();
        BuildCompare();
    }

    private void OnCompareBaselineClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string id } ||
            !_compareSpirits.Any(spirit => spirit.Id == id))
        {
            return;
        }

        _compareBaselineId = id;
        BuildCompare();
    }

    private void ClearCompare()
    {
        _compareSpirits.Clear();
        _compareBaselineId = null;
        foreach (var row in _rows)
        {
            row.IsCompared = false;
        }

        UpdateCompareUi();
        BuildCompare();
    }

    private void SyncCompareRows()
    {
        var ids = _compareSpirits.Select(spirit => spirit.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var row in _rows)
        {
            row.IsCompared = ids.Contains(row.Spirit.Id);
        }
    }

    private void UpdateCompareUi()
    {
        var count = _compareSpirits.Count;
        var label = count > 0 ? $"对比 {count}" : "对比";
        CompareTab.Content = label;
        CompareTab2.Content = label;
        CompareTab3.Content = label;
        CompareTab4.Content = label;

        CompareOpenBtn.Content = $"对比 ({count}/{MaxCompareSpirits})";
        CompareOpenBtn.IsEnabled = count >= 2;
        CompareOpenBtn.Opacity = count >= 2 ? 1 : 0.45;
        CompareClearBtn.IsEnabled = count > 0;

        CompareSelectionText.Text = count switch
        {
            0 => "已选 0 只 · 至少 2 只才能对比",
            1 => $"已选 {count} 只 · 再选 1 只即可对比",
            _ => $"已选 {count} 只 · 点「设为基准」可切换比较基准",
        };
    }

    private void BuildCompare()
    {
        if (_catalog is null)
        {
            return;
        }

        var count = _compareSpirits.Count;
        CompareEmptyPanel.Visibility = count >= 2 ? Visibility.Collapsed : Visibility.Visible;
        CompareContent.Visibility = count >= 2 ? Visibility.Visible : Visibility.Collapsed;
        CompareSelectionText.Text = count switch
        {
            0 => "已选 0 只 · 至少 2 只才能对比",
            1 => $"已选 {count} 只 · 再选 1 只即可对比",
            _ => $"已选 {count} 只 · 点「设为基准」可切换比较基准",
        };

        if (count < 2)
        {
            CompareStatsHost.Children.Clear();
            CompareStatsHost.RowDefinitions.Clear();
            CompareStatsHost.ColumnDefinitions.Clear();
            _compareValues.Clear();
            _compareCommonCount = 0;
            _compareUniqueCounts.Clear();
            CompareUniqueHost.Children.Clear();
            CompareCommonText.Text = "";
            CompareSkillSummaryText.Text = "";
            return;
        }

        if (_compareBaselineId is null ||
            !_compareSpirits.Any(spirit => spirit.Id == _compareBaselineId))
        {
            _compareBaselineId = _compareSpirits[0].Id;
        }

        var columns = _compareSpirits.ToList();
        _compareValues.Clear();
        BuildCompareStats(columns);
        BuildCompareSkills(columns);
    }

    private void BuildCompareStats(IReadOnlyList<Spirit> spirits)
    {
        var host = CompareStatsHost;
        host.Children.Clear();
        host.RowDefinitions.Clear();
        host.ColumnDefinitions.Clear();

        host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
        for (var i = 0; i < spirits.Count; i++)
        {
            host.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(96) });
        host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(46) });
        for (var i = 0; i < CompareStatRows.Length; i++)
        {
            host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });
        }

        host.RowDefinitions.Add(new RowDefinition { Height = new GridLength(54) });

        var corner = new Border
        {
            Background = HexBrush("#17171A"),
            CornerRadius = new CornerRadius(4),
            Margin = new Thickness(1),
            Padding = new Thickness(8, 4, 8, 4),
            Child = new TextBlock
            {
                Text = "对比项",
                Foreground = HexBrush("#A19C93"),
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        Grid.SetRow(corner, 0);
        Grid.SetColumn(corner, 0);
        host.Children.Add(corner);

        for (var i = 0; i < spirits.Count; i++)
        {
            var header = BuildCompareHeader(spirits[i]);
            Grid.SetRow(header, 0);
            Grid.SetColumn(header, i + 1);
            host.Children.Add(header);
        }

        AddCompareLabel(host, 1, "属性");
        for (var i = 0; i < spirits.Count; i++)
        {
            AddCompareTypes(host, 1, i + 1, spirits[i]);
        }

        for (var rowIndex = 0; rowIndex < CompareStatRows.Length; rowIndex++)
        {
            var (label, selector) = CompareStatRows[rowIndex];
            AddCompareStatRow(host, rowIndex + 2, label, selector, spirits);
        }

        AddCompareLabel(host, CompareStatRows.Length + 2, "特性");
        for (var i = 0; i < spirits.Count; i++)
        {
            AddCompareAbilities(host, CompareStatRows.Length + 2, i + 1, spirits[i]);
        }
    }

    private Border BuildCompareHeader(Spirit spirit)
    {
        var isBaseline = spirit.Id == _compareBaselineId;
        var stack = new StackPanel();

        var top = new StackPanel { Orientation = Orientation.Horizontal };
        var icon = new Image
        {
            Width = 30,
            Height = 30,
            Stretch = Stretch.Uniform,
            Margin = new Thickness(0, 0, 5, 0),
            Source = IconPathConverter.Load(_snapshot.IconPath(spirit), 64),
        };
        top.Children.Add(icon);

        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(new TextBlock
        {
            Text = spirit.Name,
            Foreground = HexBrush("#F2EFE9"),
            FontFamily = new FontFamily("Songti SC, Noto Serif SC, Source Han Serif SC, SimSun"),
            FontSize = 13,
            FontWeight = FontWeights.Medium,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 150,
        });
        names.Children.Add(new TextBlock
        {
            Text = $"NO.{spirit.DexNo:000} · {string.Join("/", spirit.Types ?? [])}",
            Foreground = HexBrush("#A19C93"),
            FontSize = 9,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 150,
        });
        top.Children.Add(names);
        stack.Children.Add(top);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 5, 0, 0) };
        if (isBaseline)
        {
            actions.Children.Add(new Border
            {
                Background = HexBrush("#2A2419"),
                BorderBrush = HexBrush("#6B5836"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(5, 1, 5, 1),
                Margin = new Thickness(0, 0, 4, 0),
                Child = new TextBlock { Text = "基准", Foreground = HexBrush("#E8C98F"), FontSize = 9 },
            });
        }
        else
        {
            var baseline = new Button
            {
                Content = "设为基准",
                Tag = spirit.Id,
                FontSize = 9,
                Padding = new Thickness(4, 1, 4, 1),
                Margin = new Thickness(0, 0, 4, 0),
                Style = (Style)FindResource("DarkChipButton"),
            };
            baseline.Click += OnCompareBaselineClick;
            actions.Children.Add(baseline);
        }

        var remove = new Button
        {
            Content = "移除",
            Tag = spirit.Id,
            FontSize = 9,
            Padding = new Thickness(4, 1, 4, 1),
            Style = (Style)FindResource("DarkChipButton"),
        };
        remove.Click += OnCompareRemoveClick;
        actions.Children.Add(remove);
        stack.Children.Add(actions);

        return new Border
        {
            Background = HexBrush(isBaseline ? "#1F1B14" : "#17171A"),
            BorderBrush = HexBrush(isBaseline ? "#C9A86A" : "#2C2C30"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(2),
            Padding = new Thickness(5, 4, 5, 4),
            Child = stack,
        };
    }

    private void AddCompareLabel(Grid host, int row, string text)
    {
        var border = new Border
        {
            Background = HexBrush("#17171A"),
            CornerRadius = new CornerRadius(4),
            Margin = new Thickness(1),
            Padding = new Thickness(8, 2, 8, 2),
            Child = new TextBlock
            {
                Text = text,
                Foreground = HexBrush("#A19C93"),
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        Grid.SetRow(border, row);
        Grid.SetColumn(border, 0);
        host.Children.Add(border);
    }

    private void AddCompareTypes(Grid host, int row, int column, Spirit spirit)
    {
        var types = spirit.Types ?? [];
        var wrap = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 3, 0) };
        if (types.Count == 0)
        {
            wrap.Children.Add(CompareText("—", 10.5, "#706C65"));
        }
        else
        {
            foreach (var type in types)
            {
                wrap.Children.Add(new Border
                {
                    Background = TypePalette.Brush(type),
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(5, 1, 5, 1),
                    Margin = new Thickness(0, 0, 3, 0),
                    Child = new TextBlock { Text = type, Foreground = Brushes.White, FontSize = 9.5 },
                });
            }
        }

        var border = new Border
        {
            Background = HexBrush("#17171A"),
            CornerRadius = new CornerRadius(4),
            Margin = new Thickness(1),
            Child = wrap,
        };
        Grid.SetRow(border, row);
        Grid.SetColumn(border, column);
        host.Children.Add(border);
        _compareValues[("属性", column - 1)] = string.Join("/", types);
    }

    private void AddCompareStatRow(
        Grid host,
        int row,
        string label,
        Func<Spirit, int> selector,
        IReadOnlyList<Spirit> spirits)
    {
        AddCompareLabel(host, row, label);

        var baseline = spirits.First(spirit => spirit.Id == _compareBaselineId);
        var baselineValue = selector(baseline);
        var best = spirits.Max(selector);

        for (var i = 0; i < spirits.Count; i++)
        {
            var spirit = spirits[i];
            var value = selector(spirit);
            var isBaseline = spirit.Id == _compareBaselineId;
            var isBest = value == best;
            var delta = value - baselineValue;

            var stack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            stack.Children.Add(new TextBlock
            {
                Text = value.ToString(),
                Foreground = HexBrush(isBest ? "#E8C98F" : "#F2EFE9"),
                FontSize = 13,
                FontWeight = isBest ? FontWeights.SemiBold : FontWeights.Normal,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            if (!isBaseline)
            {
                stack.Children.Add(new TextBlock
                {
                    Text = delta == 0 ? "= 基准" : delta > 0 ? $"+{delta}" : delta.ToString(),
                    Foreground = HexBrush(delta > 0 ? "#C9A86A" : delta < 0 ? "#D69A9A" : "#8C877C"),
                    FontSize = 9,
                    HorizontalAlignment = HorizontalAlignment.Center,
                });
            }

            var border = new Border
            {
                Background = HexBrush(isBest ? "#2A2419" : "#17171A"),
                BorderBrush = HexBrush(isBest ? "#6B5836" : "#2C2C30"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Margin = new Thickness(1),
                Child = stack,
            };
            Grid.SetRow(border, row);
            Grid.SetColumn(border, i + 1);
            host.Children.Add(border);
            _compareValues[(label, i)] = value.ToString();
        }
    }

    private void AddCompareAbilities(Grid host, int row, int column, Spirit spirit)
    {
        var abilities = spirit.Abilities ?? [];
        var text = abilities.Count == 0
            ? "未知"
            : string.Join(" / ", abilities.Select(ability => ability.Name ?? ability.Text ?? "未知"));
        var block = new TextBlock
        {
            Text = text,
            Foreground = HexBrush("#E8E2D6"),
            FontSize = 10,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 48,
            ToolTip = text,
        };
        var border = new Border
        {
            Background = HexBrush("#17171A"),
            CornerRadius = new CornerRadius(4),
            Margin = new Thickness(1),
            Padding = new Thickness(7, 3, 7, 3),
            Child = block,
        };
        Grid.SetRow(border, row);
        Grid.SetColumn(border, column);
        host.Children.Add(border);
        _compareValues[("特性", column - 1)] = text;
    }

    private void BuildCompareSkills(IReadOnlyList<Spirit> spirits)
    {
        var catalog = _catalog;
        if (catalog is null)
        {
            return;
        }

        var sets = spirits
            .Select(spirit => catalog.SkillsOf(spirit)
                .Select(row => row.Skill)
                .GroupBy(skill => skill.Id, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal))
            .ToList();

        var unionIds = sets.SelectMany(set => set.Keys).Distinct(StringComparer.Ordinal).ToList();
        var common = unionIds
            .Where(id => sets.All(set => set.ContainsKey(id)))
            .Select(id => catalog.SkillsById[id])
            .OrderBy(skill => skill.Name, StringComparer.CurrentCulture)
            .ToList();

        _compareCommonCount = common.Count;
        CompareSkillSummaryText.Text = $"共同 {common.Count} / 并集 {unionIds.Count}";

        if (common.Count == 0)
        {
            CompareCommonText.Text = "没有共同技能。";
        }
        else
        {
            var names = string.Join(" · ", common.Take(60).Select(skill => skill.Name));
            CompareCommonText.Text = common.Count > 60 ? names + " …" : names;
        }

        CompareUniqueHost.Children.Clear();
        _compareUniqueCounts.Clear();
        CompareUniqueHost.Columns = Math.Min(spirits.Count, MaxCompareSpirits);

        for (var i = 0; i < sets.Count; i++)
        {
            var others = sets.Where((_, index) => index != i)
                .SelectMany(set => set.Keys)
                .ToHashSet(StringComparer.Ordinal);
            var unique = sets[i]
                .Where(pair => !others.Contains(pair.Key))
                .Select(pair => pair.Value)
                .OrderBy(skill => skill.Name, StringComparer.CurrentCulture)
                .ToList();
            _compareUniqueCounts.Add(unique.Count);

            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = $"仅 {spirits[i].Name}",
                Foreground = HexBrush("#F2EFE9"),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
            });
            stack.Children.Add(new TextBlock
            {
                Text = $"{unique.Count} 条",
                Foreground = HexBrush("#A19C93"),
                FontSize = 9.5,
                Margin = new Thickness(0, 1, 0, 4),
            });

            var scroll = new ScrollViewer
            {
                MaxHeight = 130,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };
            scroll.Content = new TextBlock
            {
                Text = unique.Count == 0
                    ? "没有独有技能。"
                    : string.Join(" · ", unique.Take(40).Select(skill => skill.Name)) +
                      (unique.Count > 40 ? " …" : ""),
                Foreground = HexBrush("#B8B8B8"),
                FontSize = 9.5,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 16,
            };
            stack.Children.Add(scroll);

            CompareUniqueHost.Children.Add(new Border
            {
                Background = HexBrush("#17171A"),
                CornerRadius = new CornerRadius(6),
                Margin = new Thickness(2),
                Padding = new Thickness(8, 6, 8, 6),
                Child = stack,
            });
        }
    }

    private static TextBlock CompareText(string text, double size, string color) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = HexBrush(color),
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static SolidColorBrush HexBrush(string hex) =>
        new((Color)ColorConverter.ConvertFromString(hex));

    private void ShowSkillPage(string page)
    {
        _skillPage = string.Equals(page, "detail", StringComparison.OrdinalIgnoreCase) ? "detail" : "list";
        SkillListPanel.Visibility = _skillPage == "list" ? Visibility.Visible : Visibility.Collapsed;
        SkillDetailPanel.Visibility = _skillPage == "detail" ? Visibility.Visible : Visibility.Collapsed;
        if (_skillPage == "list")
        {
            SkillList.SelectedItem = null;
        }
    }

    private void OnSkillSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_skillPage != "list" || e.AddedItems.Count == 0 || e.AddedItems[0] is not SkillRow row)
        {
            return;
        }

        OpenSkill(row.Skill);
    }

    private void OpenSkill(Skill skill)
    {
        _currentSkill = skill;
        RecordSkillRecent(skill.Id);
        UpdateSkillFavoriteUi();
        SkillNameText.Text = skill.Name;
        SkillMetaText.Text = $"技能 ID：{skill.Id}";
        SkillTypeText.Text = string.IsNullOrWhiteSpace(skill.Type) ? "未知" : skill.Type;
        SkillTypeBadge.Background = TypePalette.Brush(skill.Type);
        SkillCategoryText.Text = string.IsNullOrWhiteSpace(skill.Category) ? "类别 —" : $"类别 {skill.Category}";
        SkillPowerText.Text = skill.Power is null ? "威力 —" : $"威力 {skill.Power}";
        SkillCostText.Text = $"耗能 {skill.Cost}";
        SkillDescriptionText.Text = string.IsNullOrWhiteSpace(skill.Text) ? "暂无技能描述。" : skill.Text.Trim();

        BuildSkillLearners(skill);
        ShowSkillPage("detail");
        SkillScroll.ScrollToTop();
    }

    private void BuildSkillLearners(Skill skill)
    {
        var rows = new List<SkillLearnerRow>();
        var learnsets = _snapshot.Package?.Learnsets;
        if (_catalog is not null && learnsets is not null)
        {
            foreach (var learnset in learnsets
                         .Where(item => string.Equals(item.Skill, skill.Id, StringComparison.OrdinalIgnoreCase)))
            {
                var spirit = _catalog.Find(learnset.Spirit);
                if (spirit is null)
                {
                    continue;
                }

                rows.Add(new SkillLearnerRow
                {
                    Spirit = spirit,
                    IconPath = _snapshot.IconPath(spirit) ?? "",
                    Name = spirit.Name,
                    Subtitle = $"NO.{spirit.DexNo:000} · {string.Join(" / ", spirit.Types ?? [])}",
                    MethodLabel = string.IsNullOrWhiteSpace(learnset.Method) ? "—" : learnset.Method,
                    LevelLabel = learnset.Level is > 0 ? $"Lv.{learnset.Level}" : "—",
                    MethodOrder = MethodOrder(learnset.Method),
                    Level = learnset.Level ?? int.MaxValue,
                });
            }
        }

        rows.Sort((left, right) =>
        {
            var byMethod = left.MethodOrder.CompareTo(right.MethodOrder);
            if (byMethod != 0)
            {
                return byMethod;
            }

            var byLevel = left.Level.CompareTo(right.Level);
            if (byLevel != 0)
            {
                return byLevel;
            }

            var byDex = left.Spirit.DexNo.CompareTo(right.Spirit.DexNo);
            return byDex != 0 ? byDex : string.Compare(left.Name, right.Name, StringComparison.CurrentCulture);
        });

        SkillLearnersList.ItemsSource = rows;
        SkillLearnerCountText.Text = rows.Count == 0 ? "暂无学习记录" : $"{rows.Count} 条学习记录";
    }

    private static int MethodOrder(string? method) => method switch
    {
        "精灵技能" => 0,
        "血脉技能" => 1,
        "技能石" => 2,
        _ => 3,
    };

    private void OnSkillBackClick(object sender, RoutedEventArgs e)
    {
        ShowSkillPage("list");
        SkillScroll.ScrollToTop();
    }

    private void OnSkillLearnerSelected(object sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count == 0 || e.AddedItems[0] is not SkillLearnerRow row)
        {
            return;
        }

        _returnToSkillId = _currentSkill?.Id;
        ShowTab("spirits");
        ShowPage("detail");
        ShowDetail(row.Spirit);
        SkillLearnersList.SelectedItem = null;
    }

    private void OnSkillFilterChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressSkillFilterEvent || _skillRows.Count == 0)
        {
            return;
        }

        ApplySkillFilter();
    }

    private void OnClearSkillFilterClick(object sender, RoutedEventArgs e) => ClearSkillFilters();

    private void ClearSkillFilters()
    {
        _suppressSkillFilterEvent = true;
        SkillSearchBox.Text = "";
        SkillTypeFilter.SelectedIndex = 0;
        SkillCategoryFilter.SelectedIndex = 0;
        SkillScopeFilter.SelectedIndex = 0;
        _suppressSkillFilterEvent = false;
        ApplySkillFilter();
    }

    private void ApplySkillFilter()
    {
        var keyword = SkillSearchBox.Text.Trim();
        var type = SkillTypeFilter.SelectedItem as string;
        var category = SkillCategoryFilter.SelectedItem as string;
        var filterType = string.IsNullOrWhiteSpace(type) || type == "全部属性" ? null : type;
        var filterCategory = string.IsNullOrWhiteSpace(category) || category == "全部类别" ? null : category;
        _skillScope = SelectedSkillScope();

        _filteredSkillRows.Clear();
        foreach (var row in _skillRows)
        {
            if (filterType is not null && !string.Equals(row.Type, filterType, StringComparison.Ordinal))
            {
                continue;
            }

            if (filterCategory is not null && !string.Equals(row.Category, filterCategory, StringComparison.Ordinal))
            {
                continue;
            }

            if (_skillScope == "favorites" && !row.IsFavorite)
            {
                continue;
            }

            if (_skillScope == "recent" && !_favorites.RecentSkills.Contains(row.Skill.Id, StringComparer.Ordinal))
            {
                continue;
            }

            if (keyword.Length > 0 &&
                !row.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase) &&
                !row.Text.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            _filteredSkillRows.Add(row);
        }

        if (_skillScope == "recent")
        {
            var order = _favorites.RecentSkills
                .Select((id, index) => (id, index))
                .ToDictionary(pair => pair.id, pair => pair.index, StringComparer.Ordinal);
            _filteredSkillRows.Sort((left, right) =>
            {
                var leftIndex = order.TryGetValue(left.Skill.Id, out var leftValue) ? leftValue : int.MaxValue;
                var rightIndex = order.TryGetValue(right.Skill.Id, out var rightValue) ? rightValue : int.MaxValue;
                return leftIndex.CompareTo(rightIndex);
            });
        }

        SkillList.ItemsSource = null;
        SkillList.ItemsSource = _filteredSkillRows;
        SkillSearchHint.Visibility = SkillSearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        SkillListCountText.Text = $"匹配 {_filteredSkillRows.Count} / 总数 {_skillRows.Count}";
        SkillListCountText.ToolTip = $"收藏 {_favorites.Skills.Count} · 最近 {_favorites.RecentSkills.Count}";
        SkillScopeFilter.ToolTip = $"收藏 {_favorites.Skills.Count} 个 · 最近 {_favorites.RecentSkills.Count} 个";
        SkillEmptyHint.Text = _skillScope switch
        {
            "favorites" => "还没有收藏的技能；点行尾 ☆ 即可收藏。",
            "recent" => "还没有最近查看的技能。",
            _ => "没有符合条件的技能。",
        };
        SkillEmptyHint.Visibility = _filteredSkillRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnFavoritePreview(object sender, MouseButtonEventArgs e)
    {
        _suppressSpiritSelection = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() => _suppressSpiritSelection = false));
    }

    private void OnSpiritFavoriteClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: SpiritRow row })
        {
            ToggleSpiritFavorite(row.Spirit.Id, row);
        }
    }

    private void OnSkillFavoriteClick(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, SkillFavBtn))
        {
            if (_currentSkill is not null)
            {
                ToggleSkillFavorite(_currentSkill.Id);
            }

            return;
        }

        if (sender is Button { DataContext: SkillRow row })
        {
            ToggleSkillFavorite(row.Skill.Id, row);
        }
    }

    private Spirit? FavoriteSpiritTarget =>
        _currentSpirit is null ? null : _catalog?.FindSpecies(_currentSpirit) ?? _currentSpirit;

    private void OnDetailFavoriteClick(object sender, RoutedEventArgs e)
    {
        if (FavoriteSpiritTarget is { } target)
        {
            ToggleSpiritFavorite(target.Id);
        }
    }

    private void OnDetailFavGroupChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressFavoriteEvent || FavoriteSpiritTarget is not { } target ||
            !_favorites.IsSpiritFavorite(target.Id) ||
            DetailFavGroup.SelectedItem is not ComboBoxItem { Tag: string group })
        {
            return;
        }

        _favorites.SpiritGroups[target.Id] = group;
        FavoritesStore.Save(_favorites);
        var row = _rows.FirstOrDefault(candidate => candidate.Spirit.Id == target.Id);
        if (row is not null)
        {
            row.FavoriteGroup = group;
        }

        DetailFavBtn.ToolTip = $"已收藏 · {group}";
    }

    private void OnSkillFavGroupChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressFavoriteEvent || _currentSkill is null ||
            !_favorites.IsSkillFavorite(_currentSkill.Id) ||
            SkillFavGroup.SelectedItem is not ComboBoxItem { Tag: string group })
        {
            return;
        }

        _favorites.SkillGroups[_currentSkill.Id] = group;
        FavoritesStore.Save(_favorites);
        var row = _skillRows.FirstOrDefault(candidate => candidate.Skill.Id == _currentSkill.Id);
        if (row is not null)
        {
            row.FavoriteGroup = group;
        }

        SkillFavBtn.ToolTip = $"已收藏 · {group}";
    }

    private void ToggleSpiritFavorite(string id, SpiritRow? source = null)
    {
        if (_favorites.IsSpiritFavorite(id))
        {
            _favorites.Spirits.RemoveAll(value => string.Equals(value, id, StringComparison.Ordinal));
            _favorites.SpiritGroups.Remove(id);
        }
        else
        {
            _favorites.Spirits.Add(id);
            _favorites.SpiritGroups[id] = FavoritesStore.DefaultGroup;
        }

        foreach (var row in _rows.Where(row => row.Spirit.Id == id))
        {
            row.IsFavorite = _favorites.IsSpiritFavorite(id);
            row.FavoriteGroup = _favorites.GroupOfSpirit(id);
        }

        FavoritesStore.Save(_favorites);
        UpdateDetailFavoriteUi();

        if (_scope is "favorites" or "recent")
        {
            ApplyFilter();
        }
    }

    private void ToggleSkillFavorite(string id, SkillRow? source = null)
    {
        if (_favorites.IsSkillFavorite(id))
        {
            _favorites.Skills.RemoveAll(value => string.Equals(value, id, StringComparison.Ordinal));
            _favorites.SkillGroups.Remove(id);
        }
        else
        {
            _favorites.Skills.Add(id);
            _favorites.SkillGroups[id] = FavoritesStore.DefaultGroup;
        }

        foreach (var row in _skillRows.Where(row => row.Skill.Id == id))
        {
            row.IsFavorite = _favorites.IsSkillFavorite(id);
            row.FavoriteGroup = _favorites.GroupOfSkill(id);
        }

        FavoritesStore.Save(_favorites);
        UpdateSkillFavoriteUi();

        if (_skillScope is "favorites" or "recent")
        {
            ApplySkillFilter();
        }
    }

    private void UpdateDetailFavoriteUi()
    {
        if (FavoriteSpiritTarget is not { } target)
        {
            return;
        }

        var favorite = _favorites.IsSpiritFavorite(target.Id);
        var group = _favorites.GroupOfSpirit(target.Id);
        DetailFavBtn.Content = favorite ? "★ 已收藏" : "☆ 收藏";
        DetailFavBtn.Style = (Style)FindResource(favorite ? "GoldButton" : "NavButton");
        DetailFavBtn.ToolTip = favorite ? $"已收藏 · {group}" : "收藏这只精灵";
        DetailFavGroup.Visibility = favorite ? Visibility.Visible : Visibility.Collapsed;
        SelectFavoriteGroup(DetailFavGroup, group);
    }

    private void UpdateSkillFavoriteUi()
    {
        if (_currentSkill is null)
        {
            return;
        }

        var favorite = _favorites.IsSkillFavorite(_currentSkill.Id);
        var group = _favorites.GroupOfSkill(_currentSkill.Id);
        SkillFavBtn.Content = favorite ? "★ 已收藏" : "☆ 收藏";
        SkillFavBtn.Style = (Style)FindResource(favorite ? "GoldButton" : "NavButton");
        SkillFavBtn.ToolTip = favorite ? $"已收藏 · {group}" : "收藏这个技能";
        SkillFavGroup.Visibility = favorite ? Visibility.Visible : Visibility.Collapsed;
        SelectFavoriteGroup(SkillFavGroup, group);
    }

    private void SelectFavoriteGroup(ComboBox combo, string group)
    {
        _suppressFavoriteEvent = true;
        combo.SelectedIndex = 0;
        foreach (var item in combo.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag as string, group, StringComparison.Ordinal))
            {
                combo.SelectedItem = item;
                break;
            }
        }

        _suppressFavoriteEvent = false;
    }

    private void RecordSpiritRecent(string id)
    {
        _favorites.RecentSpirits.RemoveAll(value => string.Equals(value, id, StringComparison.Ordinal));
        _favorites.RecentSpirits.Insert(0, id);
        if (_favorites.RecentSpirits.Count > FavoritesStore.RecentLimit)
        {
            _favorites.RecentSpirits.RemoveRange(
                FavoritesStore.RecentLimit,
                _favorites.RecentSpirits.Count - FavoritesStore.RecentLimit);
        }

        FavoritesStore.Save(_favorites);
    }

    private void RecordSkillRecent(string id)
    {
        _favorites.RecentSkills.RemoveAll(value => string.Equals(value, id, StringComparison.Ordinal));
        _favorites.RecentSkills.Insert(0, id);
        if (_favorites.RecentSkills.Count > FavoritesStore.RecentLimit)
        {
            _favorites.RecentSkills.RemoveRange(
                FavoritesStore.RecentLimit,
                _favorites.RecentSkills.Count - FavoritesStore.RecentLimit);
        }

        FavoritesStore.Save(_favorites);
    }

    public int ToggleSpiritFavoriteForTest(string id)
    {
        ToggleSpiritFavorite(id);
        return _favorites.Spirits.Count;
    }

    public int ToggleSkillFavoriteForTest(string id)
    {
        ToggleSkillFavorite(id);
        return _favorites.Skills.Count;
    }

    public int FavoriteSpiritCountForTest => _favorites.Spirits.Count;

    public int FavoriteSkillCountForTest => _favorites.Skills.Count;

    public int RecentSpiritCountForTest => _favorites.RecentSpirits.Count;

    public int RecentSkillCountForTest => _favorites.RecentSkills.Count;

    public string FavoriteSpiritGroupForTest(string id) => _favorites.GroupOfSpirit(id);

    public string FavoriteSkillGroupForTest(string id) => _favorites.GroupOfSkill(id);

    public void SetSpiritFavoriteGroupForTest(string id, string group)
    {
        if (!_favorites.IsSpiritFavorite(id))
        {
            return;
        }

        _favorites.SpiritGroups[id] = group;
        FavoritesStore.Save(_favorites);
        var row = _rows.FirstOrDefault(candidate => candidate.Spirit.Id == id);
        if (row is not null)
        {
            row.FavoriteGroup = group;
        }
    }

    public int SetScopeForTest(string scope)
    {
        SelectScope(ScopeFilter, scope);
        ApplyFilter();
        return _filteredRows.Count;
    }

    public int SetSkillScopeForTest(string scope)
    {
        SelectScope(SkillScopeFilter, scope);
        ApplySkillFilter();
        return _filteredSkillRows.Count;
    }

    private static void SelectScope(ComboBox combo, string scope)
    {
        for (var index = 0; index < combo.Items.Count; index++)
        {
            if (combo.Items[index] is ComboBoxItem { Tag: string tag } &&
                string.Equals(tag, scope, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedIndex = index;
                return;
            }
        }
    }

    public void ClearFavoritesForTest()
    {
        _favorites = new FavoritesState();
        FavoritesStore.Save(_favorites);
        foreach (var row in _rows)
        {
            row.IsFavorite = false;
            row.FavoriteGroup = FavoritesStore.DefaultGroup;
        }

        foreach (var row in _skillRows)
        {
            row.IsFavorite = false;
            row.FavoriteGroup = FavoritesStore.DefaultGroup;
        }

        ApplyFilter();
        ApplySkillFilter();
        UpdateDetailFavoriteUi();
        UpdateSkillFavoriteUi();
    }

    public string TabForTest => _tab;

    public int CompareCountForTest => _compareSpirits.Count;

    public string CompareNamesForTest => string.Join(" / ", _compareSpirits.Select(spirit => spirit.Name));

    public string CompareBaselineForTest =>
        _compareSpirits.FirstOrDefault(spirit => spirit.Id == _compareBaselineId)?.Name ?? "";

    public int CompareColumnCountForTest =>
        CompareStatsHost.ColumnDefinitions.Count > 0 ? CompareStatsHost.ColumnDefinitions.Count - 1 : 0;

    public int CompareCommonCountForTest => _compareCommonCount;

    public int CompareUniqueCountForTest(int index) =>
        index >= 0 && index < _compareUniqueCounts.Count ? _compareUniqueCounts[index] : -1;

    public string CompareStatForTest(string label, int index) =>
        _compareValues.TryGetValue((label, index), out var value) ? value : "";

    public string CompareFirstForTest(int count)
    {
        return CompareSpiritsForTest(_rows.Take(Math.Clamp(count, 0, MaxCompareSpirits))
            .Select(row => row.Spirit.Id));
    }

    public string CompareSpiritsForTest(IEnumerable<string> ids)
    {
        _compareSpirits.Clear();
        foreach (var row in _rows)
        {
            row.IsCompared = false;
        }

        foreach (var id in ids.Distinct(StringComparer.Ordinal).Take(MaxCompareSpirits))
        {
            var row = _rows.FirstOrDefault(candidate => candidate.Spirit.Id == id);
            if (row is null)
            {
                continue;
            }

            row.IsCompared = true;
            _compareSpirits.Add(row.Spirit);
        }

        _compareBaselineId = _compareSpirits.FirstOrDefault()?.Id;
        UpdateCompareUi();
        ShowTab("compare");
        return _tab;
    }

    public void SetCompareBaselineForTest(string id)
    {
        if (!_compareSpirits.Any(spirit => spirit.Id == id))
        {
            return;
        }

        _compareBaselineId = id;
        if (_tab == "compare")
        {
            BuildCompare();
        }
    }

    public void CompareRemoveForTest(string id)
    {
        _compareSpirits.RemoveAll(spirit => spirit.Id == id);
        if (_compareSpirits.Count == 0)
        {
            _compareBaselineId = null;
        }

        SyncCompareRows();
        UpdateCompareUi();
        if (_tab == "compare")
        {
            BuildCompare();
        }
    }

    public void CompareClearForTest()
    {
        ClearCompare();
    }

    public string SkillPageModeForTest => _skillPage;

    public int SkillCatalogCountForTest => _skillRows.Count;

    public string OpenSkillForTest(string id)
    {
        if (_catalog is null || !_catalog.SkillsById.TryGetValue(id, out var skill))
        {
            return "";
        }

        OpenSkill(skill);
        return skill.Name;
    }

    public string BackFromSkillDetailForTest()
    {
        ShowSkillPage("list");
        return _skillPage;
    }

    public string OpenFirstSkillForTest()
    {
        var learnsets = _snapshot.Package?.Learnsets;
        var row = _filteredSkillRows.FirstOrDefault(candidate =>
                      learnsets?.Any(item =>
                          string.Equals(item.Skill, candidate.Skill.Id, StringComparison.OrdinalIgnoreCase)) == true)
                  ?? _filteredSkillRows.FirstOrDefault();
        if (row is null)
        {
            return "";
        }

        OpenSkill(row.Skill);
        return row.Name;
    }

    public string OpenFirstLearnerForTest()
    {
        var row = SkillLearnersList.Items.OfType<SkillLearnerRow>().FirstOrDefault();
        if (row is null)
        {
            return "";
        }

        SkillLearnersList.SelectedItem = row;
        return DetailTitleForTest;
    }

    public string BackToSkillForTest()
    {
        OnBackClick(this, new RoutedEventArgs());
        return _skillPage;
    }

    public string ShowTabForTest(string tab)
    {
        ShowTab(tab);
        return _tab;
    }

    public int ClearSkillFiltersForTest()
    {
        ClearSkillFilters();
        return _filteredSkillRows.Count;
    }

    public int SkillLearnerCountForTest => SkillLearnersList.Items.Count;

    public string FirstSkillLearnerForTest =>
        SkillLearnersList.Items.OfType<SkillLearnerRow>().FirstOrDefault()?.Name ?? "";

    public int SkillFilterCountForTest(string keyword, string? type, string? category)
    {
        _suppressSkillFilterEvent = true;
        SkillSearchBox.Text = keyword ?? "";
        SelectComboValue(SkillTypeFilter, type);
        SelectComboValue(SkillCategoryFilter, category);
        _suppressSkillFilterEvent = false;
        ApplySkillFilter();
        return _filteredSkillRows.Count;
    }

    private static void SelectComboValue(ComboBox combo, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            combo.SelectedIndex = 0;
            return;
        }

        foreach (var item in combo.Items)
        {
            if (string.Equals(item as string, value, StringComparison.Ordinal))
            {
                combo.SelectedItem = item;
                return;
            }
        }

        combo.SelectedIndex = 0;
    }

    public string FirstVisibleSpiritForTest => _filteredRows.FirstOrDefault()?.Name ?? "";

    public int FirstVisibleDexForTest => _filteredRows.FirstOrDefault()?.Spirit.DexNo ?? 0;

    public int FirstVisibleTotalForTest => _filteredRows.FirstOrDefault()?.Spirit.Stats?.Total ?? 0;

    public int FilteredCountForTest => _filteredRows.Count;

    public int TotalSpiritCountForTest => _rows.Count;

    public string TypePlaceholderForTest =>
        TypeEmptyPanel.Visibility == Visibility.Visible ? TypeDataStatusText.Text : "";

    public int TypeBadgeCountForTest => CanonicalTypes.Length;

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

    private void OnBackClick(object sender, RoutedEventArgs e)
    {
        if (_returnToSkillId is { } skillId && _catalog is not null &&
            _catalog.SkillsById.TryGetValue(skillId, out var skill))
        {
            _returnToSkillId = null;
            ShowTab("skills");
            OpenSkill(skill);
            return;
        }

        ShowPage("list");
    }

    private void OnSpiritSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSpiritSelection)
        {
            return;
        }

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
        RecordSpiritRecent(species.Id);
        UpdateDetailFavoriteUi();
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
                Foreground = new SolidColorBrush(Color.FromRgb(0xA1, 0x9C, 0x93)),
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
                Foreground = new SolidColorBrush(Color.FromRgb(0xF2, 0xEF, 0xE9)),
            });
            if (!string.IsNullOrWhiteSpace(ability.Text))
            {
                panel.Children.Add(new TextBlock
                {
                    Text = ability.Text,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = new SolidColorBrush(Color.FromRgb(0xA1, 0x9C, 0x93)),
                    FontSize = 11.5,
                    Margin = new Thickness(0, 3, 0, 0),
                    LineHeight = 18,
                });
            }

            AbilitiesHost.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0x17, 0x17, 0x1A)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x30)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12),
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
                    Foreground = new SolidColorBrush(Color.FromRgb(0x70, 0x6C, 0x65)),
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
                ? ThemeBrush("Theme.E.chipActiveText", Color.FromRgb(0xE8, 0xC9, 0x8F))
                : ThemeBrush("Theme.E.chipText", Color.FromRgb(0xA1, 0x9C, 0x93)),
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 5, 0, 0),
        });

        var button = new Button
        {
            Content = panel,
            Style = (Style)FindResource("EvolutionButton"),
            Background = active
                ? ThemeBrush("Theme.E.chipActiveBackground", Color.FromRgb(0x2A, 0x24, 0x19))
                : ThemeBrush("Theme.E.evolutionBackground", Color.FromRgb(0x17, 0x17, 0x1A)),
            BorderBrush = active
                ? ThemeBrush("Theme.accent", Color.FromRgb(0xC9, 0xA8, 0x6A))
                : ThemeBrush("Theme.E.evolutionBorder", Color.FromRgb(0x2C, 0x2C, 0x30)),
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
                ? ThemeBrush("Theme.E.chipActiveBackground", Color.FromRgb(0x2A, 0x24, 0x19))
                : ThemeBrush("Theme.E.chipBackground", Color.FromRgb(0x20, 0x20, 0x24)),
            BorderBrush = active
                ? ThemeBrush("Theme.accent", Color.FromRgb(0xC9, 0xA8, 0x6A))
                : ThemeBrush("Theme.E.chipBorder", Color.FromRgb(0x2C, 0x2C, 0x30)),
            Foreground = active
                ? ThemeBrush("Theme.E.chipActiveText", Color.FromRgb(0xE8, 0xC9, 0x8F))
                : ThemeBrush("Theme.E.chipText", Color.FromRgb(0xF2, 0xEF, 0xE9)),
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
public sealed class SpiritRow : INotifyPropertyChanged
{
    private static readonly Brush FavoriteOn = new SolidColorBrush(Color.FromRgb(0xC9, 0xA8, 0x6A));
    private static readonly Brush FavoriteOff = new SolidColorBrush(Color.FromRgb(0x70, 0x6C, 0x65));
    private bool _isCompared;
    private bool _isFavorite;
    private string _favoriteGroup = FavoritesStore.DefaultGroup;

    public required Spirit Spirit { get; init; }

    public required string IconPath { get; init; }

    public required string Name { get; init; }

    public required string Subtitle { get; init; }

    /// <summary>名称、编号、别名、形态名的合并检索文本。</summary>
    public required string SearchText { get; init; }

    public required string Type1 { get; init; }

    public required Brush Type1Brush { get; init; }

    public required string Type2 { get; init; }

    public required Brush Type2Brush { get; init; }

    public required Visibility Type2Visibility { get; init; }

    /// <summary>是否已加入对比栏（最多 4 只）。</summary>
    public bool IsCompared
    {
        get => _isCompared;
        set
        {
            if (_isCompared == value)
            {
                return;
            }

            _isCompared = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsCompared)));
        }
    }

    public bool IsFavorite
    {
        get => _isFavorite;
        set
        {
            if (_isFavorite == value)
            {
                return;
            }

            _isFavorite = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsFavorite)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FavoriteGlyph)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FavoriteBrush)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FavoriteTooltip)));
        }
    }

    public string FavoriteGroup
    {
        get => _favoriteGroup;
        set
        {
            if (string.Equals(_favoriteGroup, value, StringComparison.Ordinal))
            {
                return;
            }

            _favoriteGroup = string.IsNullOrWhiteSpace(value) ? FavoritesStore.DefaultGroup : value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FavoriteGroup)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FavoriteTooltip)));
        }
    }

    public string FavoriteGlyph => IsFavorite ? "★" : "☆";

    public Brush FavoriteBrush => IsFavorite ? FavoriteOn : FavoriteOff;

    public string FavoriteTooltip => IsFavorite ? $"已收藏 · {FavoriteGroup}" : "收藏这只精灵";

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>技能列表行：579 条技能一次性建轻量行，筛选只换 ItemsSource。</summary>
public sealed class SkillRow : INotifyPropertyChanged
{
    private static readonly Brush FavoriteOn = new SolidColorBrush(Color.FromRgb(0xC9, 0xA8, 0x6A));
    private static readonly Brush FavoriteOff = new SolidColorBrush(Color.FromRgb(0x70, 0x6C, 0x65));
    private bool _isFavorite;
    private string _favoriteGroup = FavoritesStore.DefaultGroup;

    public required Skill Skill { get; init; }

    public required string Name { get; init; }

    public required string Type { get; init; }

    public required Brush TypeBrush { get; init; }

    public required string Category { get; init; }

    public required string PowerText { get; init; }

    public required string CostText { get; init; }

    public required string Text { get; init; }

    public bool IsFavorite
    {
        get => _isFavorite;
        set
        {
            if (_isFavorite == value)
            {
                return;
            }

            _isFavorite = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsFavorite)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FavoriteGlyph)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FavoriteBrush)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FavoriteTooltip)));
        }
    }

    public string FavoriteGroup
    {
        get => _favoriteGroup;
        set
        {
            if (string.Equals(_favoriteGroup, value, StringComparison.Ordinal))
            {
                return;
            }

            _favoriteGroup = string.IsNullOrWhiteSpace(value) ? FavoritesStore.DefaultGroup : value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FavoriteGroup)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FavoriteTooltip)));
        }
    }

    public string FavoriteGlyph => IsFavorite ? "★" : "☆";

    public Brush FavoriteBrush => IsFavorite ? FavoriteOn : FavoriteOff;

    public string FavoriteTooltip => IsFavorite ? $"已收藏 · {FavoriteGroup}" : "收藏这个技能";

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>“谁会这招”行：形态 + 学习方式 + 等级。</summary>
public sealed class SkillLearnerRow
{
    public required Spirit Spirit { get; init; }

    public required string IconPath { get; init; }

    public required string Name { get; init; }

    public required string Subtitle { get; init; }

    public required string MethodLabel { get; init; }

    public required string LevelLabel { get; init; }

    public required int MethodOrder { get; init; }

    public required int Level { get; init; }
}
