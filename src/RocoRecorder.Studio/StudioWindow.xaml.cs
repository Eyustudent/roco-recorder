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

/// <summary>E2：只读工作区 + 真实图鉴控件预览。工具本身不写任何文件。</summary>
public partial class StudioWindow : Window
{
    private readonly ObservableCollection<string> _logs = new();
    private StudioWorkspace? _workspace;
    private bool _suppressSizeEvent;

    public StudioWindow()
    {
        InitializeComponent();
        LogList.ItemsSource = _logs;
        CompendiumTheme.Apply(this, ThemeConfig.Defaults());
        PreviewSizeCombo.SelectedIndex = 0;
        Loaded += OnLoaded;
        Log("Studio 启动（E2 只读预览）");
    }

    public int TreeSpeciesCountForTest { get; private set; }

    public string PreviewModeForTest => CompendiumPreview.LayoutModeForTest;

    public int PreviewCardCountForTest => CompendiumPreview.LayoutCardCountForTest;

    public string DataVersionForTest => _workspace?.Snapshot.DisplayVersion ?? "";

    public string WorkspaceRootForTest => _workspace?.Root ?? "";

    public string SelectedNameForTest => SelectedNameText.Text;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_workspace is not null)
        {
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
            _workspace = workspace;

            WorkspacePathText.Text = workspace.Root;
            WorkspacePathText.ToolTip = workspace.Root;
            RootText.Text = workspace.Root;
            VersionText.Text = $"数据版本：{workspace.Snapshot.DisplayVersion}\n" +
                               $"schema：{workspace.Snapshot.Package?.Schema ?? "?"}";
            CountsText.Text = $"{workspace.Snapshot.SpeciesCount} 物种 · " +
                              $"{workspace.Snapshot.SpiritCount} 形态 · " +
                              $"{workspace.Snapshot.SkillCount} 技能 · " +
                              $"{workspace.Snapshot.LearnsetCount} 学习关系";
            LoadText.Text = $"加载 {workspace.LoadMilliseconds} ms";
            ThemeLayoutText.Text =
                $"主题：{(workspace.ThemeFromFile ? "ui/theme.json" : "内置默认")}\n" +
                $"布局：{(workspace.LayoutFromFile ? "ui/layout.json" : "内置默认")}";

            CompendiumTheme.Apply(this, workspace.Theme);
            CompendiumPreview.ApplyThemeForTest(workspace.Theme);
            CompendiumPreview.ApplyLayoutForTest(workspace.Layout);
            CompendiumPreview.LoadSnapshot(workspace.Snapshot);
            BuildTree(workspace.Snapshot);

            SetPreviewSize(1100, 760);
            StatusText.Text = $"已加载：{workspace.Root}";
            Log($"工作区加载完成：{workspace.Snapshot.SpeciesCount} 物种，" +
                $"{workspace.Snapshot.SpiritCount} 形态，{workspace.LoadMilliseconds} ms");
        }
        catch (Exception ex)
        {
            _workspace = null;
            WorkspaceTree.Items.Clear();
            TreeSpeciesCountForTest = 0;
            StatusText.Text = "工作区加载失败：" + ex.Message;
            Log("加载失败：" + ex.Message);
        }
    }

    private void BuildTree(CompendiumSnapshot snapshot)
    {
        WorkspaceTree.Items.Clear();
        var species = snapshot.Catalog?.Species ?? [];
        TreeSpeciesCountForTest = species.Count;

        var root = new TreeViewItem
        {
            Header = $"精灵图鉴（{species.Count} 物种）",
            IsExpanded = true,
            FontWeight = FontWeights.SemiBold,
        };

        foreach (var spirit in species)
        {
            root.Items.Add(new TreeViewItem
            {
                Header = $"NO.{spirit.DexNo:000}  {spirit.Name}",
                Tag = spirit,
            });
        }

        WorkspaceTree.Items.Add(root);

        if (root.Items.Count > 0 && root.Items[0] is TreeViewItem first)
        {
            first.IsSelected = true;
        }
    }

    private void OnTreeSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is TreeViewItem { Tag: Spirit spirit })
        {
            SelectSpirit(spirit);
        }
    }

    private void SelectSpirit(Spirit spirit)
    {
        if (_workspace?.Snapshot.Catalog is not { } catalog)
        {
            return;
        }

        CompendiumPreview.SelectSpiritForTest(spirit.Id);
        var skills = catalog.SkillsOf(spirit);
        var forms = catalog.FormsOf(spirit);

        SelectedNameText.Text = spirit.Name;
        SelectedMetaText.Text = $"NO.{spirit.DexNo:000} · {spirit.Id}" +
                                (string.IsNullOrWhiteSpace(spirit.FormName)
                                    ? ""
                                    : $"\n形态：{spirit.FormName}");
        SelectedTypesText.Text = "属性：" + string.Join(" / ", spirit.Types ?? []);
        SelectedSkillsText.Text = $"技能：{skills.Count} 条";
        SelectedVariantsText.Text = $"同组形态：{forms.Count} 个";
        StatusText.Text = $"已选中：{spirit.Name}（{spirit.Id}）";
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

        LoadWorkspace(_workspace.Root);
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
