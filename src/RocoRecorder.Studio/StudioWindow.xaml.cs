using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using RocoRecorder.Compendium;
using RocoRecorder.Data;

namespace RocoRecorder.Studio;

/// <summary>E3：工作区 + 草稿编辑 + 真实图鉴控件预览。</summary>
public partial class StudioWindow : Window
{
    private readonly ObservableCollection<string> _logs = [];
    private readonly Stack<string> _undo = new();
    private StudioWorkspace? _workspace;
    private DraftPackage? _draft;
    private ThemeConfig? _themeConfig;
    private string? _selectedId;
    private bool _suppressSizeEvent;
    private bool _dirty;

    public StudioWindow()
    {
        InitializeComponent();
        LogList.ItemsSource = _logs;
        CompendiumTheme.Apply(this, ThemeConfig.Defaults());
        PreviewSizeCombo.SelectedIndex = 0;
        Loaded += OnLoaded;
        Log("Studio 启动（E7 卡内元素样式）");
    }

    public StudioWindow(StudioWorkspace workspace) : this()
    {
        _initialWorkspace = workspace;
    }

    private readonly StudioWorkspace? _initialWorkspace;

    public int TreeSpeciesCountForTest { get; private set; }

    public int TreeVisibleCountForTest { get; private set; }

    public string PreviewModeForTest => CompendiumPreview.LayoutModeForTest;

    public int PreviewCardCountForTest => CompendiumPreview.LayoutCardCountForTest;

    public string DataVersionForTest => _workspace?.Snapshot.DisplayVersion ?? "";

    public string WorkspaceRootForTest => _workspace?.Root ?? "";

    public string SelectedNameForTest => SelectedNameText.Text;

    public bool DraftDirtyForTest => _dirty;

    public int UndoDepthForTest => _undo.Count;

    public int DraftSpiritCountForTest => _draft?.Spirits.Count ?? 0;

    public string CardRadiusForTest => CompendiumPreview.CardRadiusForTest.ToString("0.##");

    public double HeroNameFontForTest => CompendiumPreview.HeroNameFontForTest;

    public double ElementRadarWidthForTest => CompendiumPreview.ElementRadarWidthForTest;

    public bool ElementShowValuesForTest => CompendiumPreview.ElementShowValuesForTest;

    public bool RadarHitTestForTest => CompendiumPreview.RadarHitTestForTest;

    public Color RadarValueColorForTest(int index) => CompendiumPreview.RadarValueColorForTest(index);

    public Color? ElementButtonBackgroundForTest => CompendiumPreview.ElementButtonBackgroundForTest;

    public void ApplyThemeForTest(ThemeConfig theme) => CompendiumPreview.ApplyThemeForTest(theme);

    public string SaveThemeForTest(string path, ThemeConfig theme) => ThemeStore.Save(path, theme);

    public string AddSpiritForTest(
        string name,
        int dexNo,
        IReadOnlyList<string> types,
        SpiritStats stats,
        string? description,
        string? iconPath)
    {
        if (_draft is null || _workspace is null)
        {
            throw new InvalidOperationException("工作区尚未加载");
        }

        var before = _draft.ToJson();
        var spirit = _draft.AddSpirit(name, dexNo, types, stats, description);
        if (!string.IsNullOrWhiteSpace(iconPath))
        {
            SaveSpiritIcon(_workspace.Root, spirit, iconPath);
        }

        PushUndo(before);
        MarkDirty();
        RefreshAll(spirit.Id, spirit.Id);
        return spirit.Id;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_workspace is not null)
        {
            return;
        }

        if (_initialWorkspace is not null)
        {
            LoadWorkspace(_initialWorkspace.Root);
            return;
        }

        var root = StudioWorkspace.FindDefault(Environment.GetCommandLineArgs());
        if (root is null)
        {
            StatusText.Text = "请选择工作区（包含 data/compendium.json 与 ui 的发布目录）";
            Log("未找到默认工作区，等待手动选择");
            return;
        }

        LoadWorkspace(root);
    }

    public void LoadWorkspace(string root)
    {
        try
        {
            StatusText.Text = "正在加载工作区…";
            var workspace = StudioWorkspace.Load(root);
            var draftPath = Path.Combine(root, "data", "compendium.json");
            var draft = DraftPackage.Load(draftPath);

            _workspace = workspace;
            _draft = draft;
            _themeConfig = workspace.Theme.Clone();
            _undo.Clear();
            _dirty = false;
            _selectedId = null;

            WorkspacePathText.Text = workspace.Root;
            WorkspacePathText.ToolTip = workspace.Root;
            RootText.Text = workspace.Root;
            LoadText.Text = $"加载 {workspace.LoadMilliseconds} ms";
            ThemeLayoutText.Text =
                $"主题：{(workspace.ThemeFromFile ? "ui/theme.json" : "内置默认")}\n" +
                $"布局：{(workspace.LayoutFromFile ? "ui/layout.json" : "内置默认")}";

            CompendiumTheme.Apply(this, workspace.Theme);
            CompendiumPreview.ApplyThemeForTest(workspace.Theme);
            CompendiumPreview.ApplyLayoutForTest(workspace.Layout);
            RefreshAll(selectId: null, previewId: null);
            SetPreviewSize(1100, 760);
            StatusText.Text = $"已加载：{workspace.Root}";
            Log($"工作区加载完成：{TreeSpeciesCountForTest} 物种，" +
                $"{DraftSpiritCountForTest} 形态，{workspace.LoadMilliseconds} ms");
        }
        catch (Exception ex)
        {
            _workspace = null;
            _draft = null;
            _undo.Clear();
            WorkspaceTree.Items.Clear();
            TreeSpeciesCountForTest = 0;
            StatusText.Text = "工作区加载失败：" + ex.Message;
            Log("加载失败：" + ex.Message);
        }
    }

    private void RefreshAll(string? selectId = null, string? previewId = null)
    {
        if (_draft is null)
        {
            return;
        }

        var snapshot = _draft.BuildSnapshot();
        CompendiumPreview.LoadSnapshot(snapshot);
        CountsText.Text = $"{_draft.Spirits.Count(spirit => spirit.IsSpecies)} 物种 · " +
                          $"{_draft.Spirits.Count} 形态 · " +
                          $"{_draft.Skills.Count} 技能 · " +
                          $"{_draft.Learnsets.Count} 学习关系";
        VersionText.Text = $"数据版本：{snapshot.DisplayVersion}\n" +
                           $"schema：{snapshot.Package?.Schema ?? "?"}";
        BuildTree(selectId);
        if (previewId is not null && _draft.FindSpirit(previewId) is { } preview)
        {
            ShowSpirit(preview);
            CompendiumPreview.SelectSpiritForTest(preview.Id);
        }

        UpdateDraftState();
    }

    private void BuildTree(string? selectId = null)
    {
        if (_draft is null)
        {
            return;
        }

        WorkspaceTree.Items.Clear();
        var species = _draft.Spirits
            .Where(spirit => spirit.IsSpecies)
            .OrderBy(spirit => spirit.Order)
            .ThenBy(spirit => spirit.DexNo)
            .ToList();
        TreeSpeciesCountForTest = species.Count;

        var filter = SearchBox.Text.Trim();
        var visible = filter.Length == 0
            ? species
            : species.Where(spirit =>
                    spirit.Id.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                    spirit.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
                    spirit.NameEn?.Contains(filter, StringComparison.OrdinalIgnoreCase) == true ||
                    $"NO.{spirit.DexNo:000}".Contains(filter, StringComparison.OrdinalIgnoreCase))
                .ToList();
        TreeVisibleCountForTest = visible.Count;

        var root = new TreeViewItem
        {
            Header = filter.Length == 0
                ? $"精灵图鉴（{species.Count} 物种）"
                : $"精灵图鉴（匹配 {visible.Count} / {species.Count}）",
            IsExpanded = true,
            FontWeight = FontWeights.SemiBold,
        };

        TreeViewItem? target = null;
        foreach (var spirit in visible)
        {
            var item = new TreeViewItem
            {
                Header = $"NO.{spirit.DexNo:000}  {spirit.Name}",
                Tag = spirit,
            };
            root.Items.Add(item);
            if (string.Equals(spirit.Id, selectId, StringComparison.OrdinalIgnoreCase))
            {
                target = item;
            }
        }

        WorkspaceTree.Items.Add(root);
        target ??= root.Items.OfType<TreeViewItem>().FirstOrDefault();
        if (target is not null)
        {
            target.IsSelected = true;
            target.BringIntoView();
        }
        else
        {
            StatusText.Text = "没有匹配的精灵。";
            SelectedNameText.Text = "—";
            SelectedMetaText.Text = "";
            SelectedTypesText.Text = "";
            SelectedSkillsText.Text = "";
            SelectedVariantsText.Text = "";
        }
    }

    private void OnTreeSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is TreeViewItem { Tag: DraftSpirit spirit })
        {
            ShowSpirit(spirit);
            CompendiumPreview.SelectSpiritForTest(spirit.Id);
        }
    }

    private void ShowSpirit(DraftSpirit spirit)
    {
        _selectedId = spirit.Id;
        var skills = _draft?.Learnsets.Count(row =>
            string.Equals(row.SpiritId, spirit.Id, StringComparison.OrdinalIgnoreCase)) ?? 0;
        var forms = _draft?.FormsOf(spirit).Count ?? 1;

        SelectedNameText.Text = spirit.Name;
        SelectedMetaText.Text = $"NO.{spirit.DexNo:000} · {spirit.Id}" +
                                (string.IsNullOrWhiteSpace(spirit.FormName)
                                    ? ""
                                    : $"\n形态：{spirit.FormName}");
        SelectedTypesText.Text = "属性：" + spirit.TypesText;
        SelectedSkillsText.Text = $"技能：{skills} 条";
        SelectedVariantsText.Text = $"同组形态：{forms} 个";
        StatusText.Text = $"已选中：{spirit.Name}（{spirit.Id}）";
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        if (_draft is null || WorkspaceTree is null)
        {
            return;
        }

        BuildTree(_selectedId);
        Log($"过滤：{SearchBox.Text.Trim()}");
    }

    private DraftSpirit? SelectedSpirit =>
        _draft?.FindSpirit(_selectedId) ??
        (WorkspaceTree.SelectedItem as TreeViewItem)?.Tag as DraftSpirit;

    private void OnEditSpirit(object sender, RoutedEventArgs e)
    {
        if (_draft is null || SelectedSpirit is not { } spirit)
        {
            return;
        }

        var before = _draft.ToJson();
        var dialog = new SpiritEditorWindow(_draft, spirit) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        PushUndo(before);
        MarkDirty();
        RefreshAll(spirit.Id);
        Log($"编辑精灵：{spirit.Id} {spirit.Name}");
    }

    private void OnAddSpirit(object sender, RoutedEventArgs e)
    {
        if (_draft is null || _workspace is null)
        {
            return;
        }

        var dialog = new NewSpiritWindow { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var before = _draft.ToJson();
        var spirit = _draft.AddSpirit(
            dialog.SpiritName,
            dialog.DexNo,
            dialog.SelectedTypes,
            dialog.Stats,
            dialog.Description);

        if (!string.IsNullOrWhiteSpace(dialog.IconPath))
        {
            try
            {
                SaveSpiritIcon(_workspace.Root, spirit, dialog.IconPath);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "精灵已创建，但图标处理失败：\n" + ex.Message,
                    "新增精灵", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        PushUndo(before);
        MarkDirty();
        RefreshAll(spirit.Id, spirit.Id);
        Log($"新增精灵：No.{spirit.DexNo:000} {spirit.Name}（{spirit.Id}）");
        StatusText.Text = $"已新增 {spirit.Name}；保存草稿或应用到发布后生效";
    }

    private static void SaveSpiritIcon(string root, DraftSpirit spirit, string iconPath)
    {
        var iconDirectory = Path.Combine(root, "data", "icons");
        Directory.CreateDirectory(iconDirectory);
        var target = Path.Combine(iconDirectory, spirit.Id + ".png");
        StudioImageLibrary.SavePng(
            StudioImageLibrary.CenterCrop256(StudioImageLibrary.LoadBitmap(iconPath)),
            target);
        spirit.SetIcon($"icons/{spirit.Id}.png");
        IconPathConverter.ClearCache();
    }

    private void OnOpenTheme(object sender, RoutedEventArgs e)
    {
        if (_workspace is null)
        {
            return;
        }

        _themeConfig ??= _workspace.Theme.Clone();
        var original = _themeConfig;
        var working = original.Clone();
        var saved = false;

        var dialog = new ThemeEditorWindow(
            working,
            theme => CompendiumPreview.ApplyThemeForTest(theme),
            theme =>
            {
                var path = Path.Combine(_workspace.Root, "ui", "theme.json");
                var backup = ThemeStore.Save(path, theme);
                _themeConfig = theme;
                saved = true;
                CompendiumTheme.Apply(this, theme);
                CompendiumPreview.ApplyThemeForTest(theme);
                Log($"保存主题：{path}（备份：{backup}）");
                return path;
            })
        {
            Owner = this,
        };

        dialog.ShowDialog();
        if (!saved)
        {
            CompendiumTheme.Apply(this, original);
            CompendiumPreview.ApplyThemeForTest(original);
            Log("取消主题编辑，已恢复原主题");
        }
        else
        {
            StatusText.Text = "主题已写入 ui/theme.json，重启主程序后生效";
        }
    }

    private void OnOpenLayout(object sender, RoutedEventArgs e)
    {
        if (_workspace is null)
        {
            return;
        }

        var dialog = new LayoutEditorWindow(_workspace)
        {
            Owner = this,
        };
        dialog.ShowDialog();
        RefreshPreviewLayout();
        StatusText.Text = "布局已保存到 ui/layout.json，重启主程序后生效";
    }

    private void RefreshPreviewLayout()
    {
        var path = Path.Combine(_workspace!.Root, "ui", "layout.json");
        if (File.Exists(path))
        {
            CompendiumPreview.LoadLayout(LayoutStore.Load(path));
        }
    }

    private void OnAddVariant(object sender, RoutedEventArgs e)
    {
        if (_draft is null || SelectedSpirit is not { } parent)
        {
            return;
        }

        var formName = PromptDialog.Ask(this, "添加形态", "形态名称（例如：首领形态、圣光形态）", "首领形态");
        if (string.IsNullOrWhiteSpace(formName))
        {
            return;
        }

        var before = _draft.ToJson();
        var variant = _draft.AddVariant(parent, formName);
        PushUndo(before);
        MarkDirty();
        RefreshAll(parent.Id, variant.Id);
        Log($"新增形态：{parent.Name} / {variant.Name}（{variant.Id}）");
    }

    private void OnEditLearnsets(object sender, RoutedEventArgs e)
    {
        if (_draft is null || SelectedSpirit is not { } spirit)
        {
            return;
        }

        var before = _draft.ToJson();
        var dialog = new LearnsetEditorWindow(_draft, spirit) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        PushUndo(before);
        MarkDirty();
        RefreshAll(spirit.Id);
        Log($"更新技能池：{spirit.Name}");
    }

    private void OnEditSkills(object sender, RoutedEventArgs e)
    {
        if (_draft is null)
        {
            return;
        }

        var before = _draft.ToJson();
        var dialog = new SkillLibraryWindow(_draft, (SelectedSpirit is { } spirit
            ? _draft.Learnsets.FirstOrDefault(row => row.SpiritId == spirit.Id)?.SkillId
            : null)) { Owner = this };
        dialog.ShowDialog();
        if (_draft.ToJson() == before)
        {
            return;
        }

        PushUndo(before);
        MarkDirty();
        RefreshAll(_selectedId);
        Log("更新技能库");
    }

    private void OnOpenImages(object sender, RoutedEventArgs e)
    {
        if (_draft is null || _workspace is null)
        {
            return;
        }

        var dataDirectory = Path.GetDirectoryName(_workspace.DataPath)!;
        var library = new StudioImageLibrary(dataDirectory, _draft);
        var window = new ImageLibraryWindow(library, () =>
        {
            IconPathConverter.ClearCache();
            RefreshAll(_selectedId, _selectedId);
        }) { Owner = this };
        window.ShowDialog();
        Log("关闭图片管理");
    }

    private void OnUndo(object sender, RoutedEventArgs e)
    {
        if (_draft is null || _undo.Count == 0)
        {
            return;
        }

        var json = _undo.Pop();
        _draft = DraftPackage.FromJson(json, _draft.SourcePath);
        _dirty = true;
        RefreshAll(_selectedId);
        Log($"撤销（剩余 {_undo.Count} 步）");
    }

    private void PushUndo(string json)
    {
        _undo.Push(json);
        while (_undo.Count > 40)
        {
            var keep = _undo.ToArray();
            _undo.Clear();
            foreach (var item in keep.Take(40).Reverse())
            {
                _undo.Push(item);
            }
        }
    }

    private void MarkDirty()
    {
        _dirty = true;
        UpdateDraftState();
    }

    private void UpdateDraftState()
    {
        DraftStateText.Text = _dirty
            ? $"有未保存修改 · 可撤销 {_undo.Count} 步"
            : "未修改";
        UndoButton.IsEnabled = _undo.Count > 0;
    }

    private void OnSaveDraft(object sender, RoutedEventArgs e)
    {
        if (_draft is null)
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "保存草稿副本",
            Filter = "compendium JSON|*.json",
            FileName = "compendium.draft.json",
            InitialDirectory = _workspace?.Root ?? AppContext.BaseDirectory,
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        _draft.SaveDraft(dialog.FileName);
        StatusText.Text = "草稿已保存：" + dialog.FileName;
        Log("保存草稿：" + dialog.FileName);
    }

    private void OnValidate(object sender, RoutedEventArgs e)
    {
        if (_draft is null)
        {
            return;
        }

        var issues = _draft.Validate();
        var errors = issues.Count(issue => issue.IsError);
        var warnings = issues.Count - errors;
        if (issues.Count == 0)
        {
            ValidationText.Text = "校验通过：0 错误，0 警告。";
            StatusText.Text = "校验通过";
            Log("校验通过");
            return;
        }

        ValidationText.Text = string.Join("\n", issues.Take(8).Select(issue =>
            $"[{issue.Severity}] {issue.Message}")) +
            (issues.Count > 8 ? $"\n… 共 {issues.Count} 条" : "") +
            $"\n错误 {errors} · 警告 {warnings}";
        StatusText.Text = $"校验：{errors} 错误 / {warnings} 警告";
        Log($"校验：{errors} 错误 / {warnings} 警告");
    }

    private void OnApplyToPublish(object sender, RoutedEventArgs e)
    {
        if (_draft is null)
        {
            return;
        }

        var issues = _draft.Validate().Where(issue => issue.IsError).ToList();
        if (issues.Count > 0)
        {
            MessageBox.Show(this,
                "草稿存在错误，先修正：\n\n" +
                string.Join("\n", issues.Take(6).Select(issue => "• " + issue.Message)),
                "无法应用", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var root = _workspace?.Root;
        if (string.IsNullOrWhiteSpace(root))
        {
            return;
        }

        var target = Path.Combine(root, "data", "compendium.json");
        var confirm = MessageBox.Show(this,
            $"将草稿写入：\n{target}\n\n会自动生成一份 compendium.backup-时间戳.json。\n\n" +
            $"精灵 {_draft.Spirits.Count} / 技能 {_draft.Skills.Count} / 学习表 {_draft.Learnsets.Count}",
            "应用到发布目录", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            var backup = _draft.ApplyTo(target);
            _dirty = false;
            UpdateDraftState();
            StatusText.Text = "已应用到发布目录：" + target;
            Log("应用到发布：" + target + "；备份 " + Path.GetFileName(backup));
        }
        catch (Exception ex)
        {
            StatusText.Text = "应用失败：" + ex.Message;
            Log("应用失败：" + ex.Message);
            MessageBox.Show(this, ex.Message, "应用失败", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnChooseWorkspace(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "选择 RocoRecorder 发布目录（包含 data 与 ui）",
            InitialDirectory = _workspace?.Root ?? AppContext.BaseDirectory,
        };
        if (dialog.ShowDialog(this) == true)
        {
            LoadWorkspace(dialog.FolderName);
        }
    }

    private void OnReload(object sender, RoutedEventArgs e)
    {
        if (_workspace is null)
        {
            OnChooseWorkspace(sender, e);
            return;
        }

        if (_dirty && MessageBox.Show(this, "当前有未保存修改，重新加载会丢弃。继续？", "重新加载",
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        LoadWorkspace(_workspace.Root);
    }

    public void SetPreviewSize(double width, double height)
    {
        _suppressSizeEvent = true;
        try
        {
            foreach (var item in PreviewSizeCombo.Items.OfType<ComboBoxItem>())
            {
                if (item.Tag is string tag &&
                    tag.Equals($"{width:0}x{height:0}", StringComparison.Ordinal))
                {
                    PreviewSizeCombo.SelectedItem = item;
                    break;
                }
            }
        }
        finally
        {
            _suppressSizeEvent = false;
        }

        PreviewFrame.Width = width;
        PreviewFrame.Height = height;
        PreviewScroll.UpdateLayout();
        PreviewFrame.UpdateLayout();
        CompendiumPreview.UpdateLayout();

        PreviewModeText.Text = CompendiumPreview.LayoutModeForTest == "flow"
            ? "流式兜底（忽略坐标，按顺序排列）"
            : "自由画布（按 layout@1 坐标排列）";
        PreviewSizeText.Text = $"{width:0} × {height:0} · {CompendiumPreview.LayoutCardCountForTest} 张卡片";
        StatusText.Text = $"预览：{width:0} × {height:0}（{CompendiumPreview.LayoutModeForTest}）";
        Log($"切换预览：{width:0}×{height:0} → {CompendiumPreview.LayoutModeForTest}");
    }

    private void OnPreviewSizeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSizeEvent)
        {
            return;
        }

        if (PreviewFrame is null || PreviewSizeCombo.SelectedItem is not ComboBoxItem item)
        {
            return;
        }

        var text = item.Tag as string ?? "1100x760";
        var parts = text.Split('x');
        if (parts.Length == 2 && double.TryParse(parts[0], out var width) && double.TryParse(parts[1], out var height))
        {
            SetPreviewSize(width, height);
        }
    }

    private void Log(string message)
    {
        _logs.Add($"{DateTime.Now:HH:mm:ss}  {message}");
        while (_logs.Count > 100)
        {
            _logs.RemoveAt(0);
        }

        if (LogList is not null && _logs.Count > 0)
        {
            LogList.ScrollIntoView(_logs[^1]);
        }
    }

    /// <summary>自检：改一个名字、刷新、撤销，返回三态。</summary>
    public string RunDraftEditSelfTest()
    {
        if (_draft is null)
        {
            return "no-draft";
        }

        var spirit = _draft.Spirits.First(spirit => spirit.IsSpecies);
        var original = spirit.Name;
        var before = _draft.ToJson();
        spirit.Name = original + "·测试";
        MarkDirty();
        RefreshAll(spirit.Id);
        var edited = SelectedNameForTest;
        _draft = DraftPackage.FromJson(before, _draft.SourcePath);
        _dirty = false;
        RefreshAll(spirit.Id);
        return $"before={original};edited={edited};undo={SelectedNameForTest}";
    }

    public void RenderTo(string path)
    {
        var root = (FrameworkElement)Content;
        root.UpdateLayout();
        var width = Math.Max(1, (int)Math.Ceiling(root.ActualWidth));
        var height = Math.Max(1, (int)Math.Ceiling(root.ActualHeight));
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
