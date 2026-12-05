using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using RocoRecorder.Compendium;

namespace RocoRecorder.Studio;

/// <summary>
/// 统一工作台：顶部设计/数据/图片/主题，四个编辑器以无边框子窗口铺进内容区。
/// 子窗口仍是独立 HWND，但视觉上被主窗口的边框与标签栏包住，避免大规模改写现有编辑器。
/// </summary>
public partial class StudioShellWindow : Window
{
    private readonly string[] _args;
    private readonly Dictionary<string, Window> _children = new(StringComparer.Ordinal);
    private StudioWorkspace? _workspace;
    private string _active = "design";
    private bool _ready;
    private bool _closing;

    public StudioShellWindow(string[] args)
    {
        InitializeComponent();
        _args = args;
        Loaded += OnLoaded;
        LocationChanged += (_, _) => PositionActive();
        SizeChanged += (_, _) => PositionActive();
        StateChanged += OnStateChanged;
        Closing += OnClosing;
    }

    public string ActiveTabForTest => _active;

    public int ChildCountForTest => _children.Count;

    public void SwitchForTest(string key) => Switch(key);

    public bool ActiveChildVisibleForTest =>
        _children.TryGetValue(_active, out var child) && child.IsVisible;

    public Rect ActiveChildBoundsForTest
    {
        get
        {
            if (!_children.TryGetValue(_active, out var child))
            {
                return Rect.Empty;
            }

            return new Rect(child.Left, child.Top, child.Width, child.Height);
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var root = StudioWorkspace.FindDefault(_args);
        if (root is null)
        {
            StatusText.Text = "没有找到默认工作区，请点击“打开工作区…”选择发布目录";
            return;
        }

        OpenWorkspace(root);
        _ready = true;
        Switch("design");
    }

    private void OpenWorkspace(string root)
    {
        CloseChildren();
        try
        {
            _workspace = StudioWorkspace.Load(root);
        }
        catch (Exception ex)
        {
            StatusText.Text = "工作区加载失败：" + ex.Message;
            return;
        }

        WorkspaceText.Text = _workspace.Root;
        WorkspaceText.ToolTip = _workspace.Root;
        StatusText.Text = $"已加载 {_workspace.Snapshot.SpeciesCount} 个物种 · {_workspace.Snapshot.SpiritCount} 个形态";
    }

    private void OnTabChecked(object sender, RoutedEventArgs e)
    {
        if (!_ready || _workspace is null)
        {
            return;
        }

        Switch(ReferenceEquals(sender, DataTab) ? "data"
            : ReferenceEquals(sender, ImageTab) ? "images"
            : ReferenceEquals(sender, ThemeTab) ? "theme"
            : "design");
    }

    private void Switch(string key)
    {
        _active = key;
        foreach (var (name, child) in _children)
        {
            if (!string.Equals(name, key, StringComparison.Ordinal))
            {
                child.Hide();
            }
        }

        var window = EnsureChild(key);
        if (window is null)
        {
            return;
        }

        window.Show();
        window.WindowState = WindowState.Normal;
        PositionActive();
        StatusText.Text = key switch
        {
            "design" => "设计：图层 / 画布 / 属性（layout@2）",
            "data" => "数据：草稿编辑与发布",
            "images" => "图片：替换、裁剪、备份与批量导入",
            _ => "主题：颜色 / 圆角 / 间距 / 字号",
        };
    }

    private Window? EnsureChild(string key)
    {
        if (_children.TryGetValue(key, out var existing))
        {
            return existing;
        }

        if (_workspace is null)
        {
            return null;
        }

        Window child = key switch
        {
            "data" => new StudioWindow(_workspace),
            "images" => CreateImageWindow(),
            "theme" => CreateThemeWindow(),
            _ => new LayoutEditorWindow(_workspace),
        };

        child.WindowStyle = WindowStyle.None;
        child.ResizeMode = ResizeMode.NoResize;
        child.ShowInTaskbar = false;
        child.WindowStartupLocation = WindowStartupLocation.Manual;
        child.Owner = this;
        child.Background = new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x14));
        child.Closed += (_, _) =>
        {
            if (_closing)
            {
                return;
            }

            _children.Remove(key);
        };
        _children[key] = child;
        return child;
    }

    private Window CreateImageWindow()
    {
        var draft = DraftPackage.Load(_workspace!.DataPath);
        var library = new StudioImageLibrary(Path.Combine(_workspace.Root, "data"), draft);
        return new ImageLibraryWindow(library, () => { });
    }

    private Window CreateThemeWindow()
    {
        var themePath = Path.Combine(_workspace!.Root, "ui", "theme.json");
        var theme = ThemeStore.Load(themePath);
        return new ThemeEditorWindow(theme, _ => { }, config => ThemeStore.Save(themePath, config));
    }

    private void PositionActive()
    {
        if (!_ready || !_children.TryGetValue(_active, out var child))
        {
            return;
        }

        if (WorkspaceHost.ActualWidth < 4 || WorkspaceHost.ActualHeight < 4)
        {
            return;
        }

        var origin = WorkspaceHost.PointToScreen(new Point(0, 0));
        var dpi = VisualTreeHelper.GetDpi(this);
        child.Left = origin.X / dpi.DpiScaleX;
        child.Top = origin.Y / dpi.DpiScaleY;
        child.Width = WorkspaceHost.ActualWidth;
        child.Height = WorkspaceHost.ActualHeight;
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized)
        {
            foreach (var child in _children.Values)
            {
                child.Hide();
            }
        }
        else if (_ready)
        {
            EnsureChild(_active)?.Show();
            PositionActive();
        }
    }

    private void OnChooseWorkspace(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "选择发布目录（包含 data/compendium.json 与 data/icons）",
            InitialDirectory = _workspace?.Root ?? "",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        OpenWorkspace(dialog.FolderName);
        if (_workspace is not null)
        {
            _ready = true;
            Switch(_active);
        }
    }

    private void CloseChildren()
    {
        _closing = true;
        foreach (var child in _children.Values.ToList())
        {
            child.Close();
        }

        _children.Clear();
        _closing = false;
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _closing = true;
        foreach (var child in _children.Values.ToList())
        {
            child.Close();
        }

        _children.Clear();
    }
}
