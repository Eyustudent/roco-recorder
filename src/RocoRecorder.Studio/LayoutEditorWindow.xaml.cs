using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RocoRecorder.Compendium;

namespace RocoRecorder.Studio;

/// <summary>E6 区块级自由画布编辑器：七张卡片拖拽/缩放/吸附/检查器。</summary>
public partial class LayoutEditorWindow : Window
{
    private static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["list"] = "物种列表",
        ["hero"] = "详情头部（立绘/雷达）",
        ["abilities"] = "特性",
        ["evolution"] = "进化链",
        ["variants"] = "形态 / 变体",
        ["skills"] = "技能池",
        ["source"] = "来源",
    };

    private static readonly JsonSerializerOptions SnapshotOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly StudioWorkspace _workspace;
    private readonly string _layoutPath;
    private readonly Stack<string> _undo = [];
    private CompendiumLayout _layout;
    private string? _selected;
    private string _page = "list";
    private bool _suppress;

    public LayoutEditorWindow(StudioWorkspace workspace, string? layoutPath = null)
    {
        InitializeComponent();
        _workspace = workspace;
        _layoutPath = layoutPath ?? Path.Combine(workspace.Root, "ui", "layout.json");
        _layout = File.Exists(_layoutPath)
            ? LayoutStore.Load(_layoutPath)
            : CompendiumLayout.CreateDefault();

        Preview.LoadSnapshot(workspace.Snapshot);
        Preview.SelectSpiritForTest("spirit-1");
        Preview.LoadLayout(_layout);
        Preview.SetLayoutEditing(true);
        Preview.ShowPage("list");
        Preview.LayoutSelectionChanged += (_, _) => SyncSelectionFromCanvas();
        Preview.LayoutEditStarted += (_, _) => PushUndo();
        Preview.LayoutEdited += (_, _) =>
        {
            RefreshCards();
            UpdateInspector();
            UpdateBottom();
        };

        RefreshCards();
        SelectCard("list");
        UpdateMode();
        UpdateBottom();
        Log("布局编辑器启动：" + _layoutPath);
    }

    public string SelectedForTest => _selected ?? "";

    public string ModeForTest => Preview.LayoutCanvas.IsFlowMode ? "flow" : "canvas";

    public int UndoDepthForTest => _undo.Count;

    public double CardListWidthForTest => CardList.ActualWidth;

    public double FirstItemWidthForTest =>
        CardList.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem item ? item.ActualWidth : -1;

    public string RectForTest(string id)
    {
        var item = _layout.Find(id, _page);
        return item is null ? "" : $"{item.X:0},{item.Y:0},{item.W:0},{item.H:0},z{item.Z}";
    }

    public void SelectForTest(string id) => SelectCard(id);

    public void ApplyRectForTest(string id, double x, double y, double w, double h)
    {
        var item = _layout.Find(id, _page);
        if (item is null)
        {
            return;
        }

        PushUndo();
        item.X = Math.Max(0, x);
        item.Y = Math.Max(0, y);
        item.W = Math.Max(MinCardWidth(id), w);
        item.H = Math.Max(MinCardHeight(id), h);
        Preview.LayoutCanvas.Refresh();
        Preview.SelectLayoutCard(id);
        RefreshCards();
        UpdateInspector();
        UpdateBottom();
    }

    public bool UndoForTest() => Undo();

    public string SaveForTest()
    {
        var backup = LayoutStore.Save(_layoutPath, _layout);
        UpdateBottom("已保存：" + _layoutPath + (backup.Length == 0 ? "" : "（备份 " + Path.GetFileName(backup) + "）"));
        return _layoutPath;
    }

    public void SetModeForTest(bool flow)
    {
        ModeCombo.SelectedIndex = flow ? 1 : 0;
        UpdateMode();
    }

    public string PageForTest => _page;

    public void SetPageForTest(string page)
    {
        PageCombo.SelectedIndex = string.Equals(page, "detail", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        SwitchPage(page);
    }

    private void OnPageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress)
        {
            return;
        }

        SwitchPage(PageCombo.SelectedIndex == 1 ? "detail" : "list");
    }

    private void SwitchPage(string page)
    {
        if (Preview is null || CardList is null)
        {
            return;
        }

        _page = string.Equals(page, "detail", StringComparison.OrdinalIgnoreCase) ? "detail" : "list";
        Preview.ShowPage(_page);
        _selected = _layout.ItemsFor(_page).FirstOrDefault()?.Id;
        RefreshCards();
        if (_selected is not null)
        {
            SelectCard(_selected);
        }
        else
        {
            UpdateInspector();
        }

        UpdateBottom();
    }

    public void RefreshForTest()
    {
        Preview.UpdateLayout();
        RefreshCards();
        UpdateInspector();
    }

    public void RenderTo(string path)
    {
        UpdateLayout();
        var root = (FrameworkElement)Content;
        var bitmap = new RenderTargetBitmap(
            Math.Max(1, (int)Math.Ceiling(root.RenderSize.Width)),
            Math.Max(1, (int)Math.Ceiling(root.RenderSize.Height) + 30),
            96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private void OnCardSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress || CardList.SelectedItem is not LayoutCardRow row)
        {
            return;
        }

        SelectCard(row.Id);
    }

    private void SelectCard(string id)
    {
        _selected = id;
        Preview.SelectLayoutCard(id);
        _suppress = true;
        CardList.SelectedItem = CardList.Items.OfType<LayoutCardRow>()
            .FirstOrDefault(row => string.Equals(row.Id, id, StringComparison.OrdinalIgnoreCase));
        _suppress = false;
        UpdateInspector();
        Preview.LayoutCanvas.Focus();
    }

    private void SyncSelectionFromCanvas()
    {
        if (Preview.SelectedLayoutId is not { } id)
        {
            return;
        }

        _selected = id;
        _suppress = true;
        CardList.SelectedItem = CardList.Items.OfType<LayoutCardRow>()
            .FirstOrDefault(row => string.Equals(row.Id, id, StringComparison.OrdinalIgnoreCase));
        _suppress = false;
        UpdateInspector();
    }

    private void RefreshCards()
    {
        _suppress = true;
        var selected = _selected;
        CardList.ItemsSource = _layout.ItemsFor(_page).Select(item => new LayoutCardRow(
            item.Id,
            Labels.TryGetValue(item.Id, out var label) ? label : item.Id,
            $"{item.W:0}×{item.H:0} · Z{item.Z}" +
            (item.Visible ? "" : " · 隐藏") +
            (item.Locked ? " · 锁定" : ""))).ToList();
        CardList.SelectedItem = CardList.Items.OfType<LayoutCardRow>()
            .FirstOrDefault(row => string.Equals(row.Id, selected, StringComparison.OrdinalIgnoreCase));
        _suppress = false;
    }

    private void UpdateInspector()
    {
        var item = _selected is null ? null : _layout.Find(_selected, _page);
        if (item is null)
        {
            SelectedTitle.Text = "未选中";
            XBox.Text = YBox.Text = WBox.Text = HBox.Text = ZBox.Text = "";
            ActualSizeText.Text = "—";
            return;
        }

        SelectedTitle.Text = Labels.TryGetValue(item.Id, out var label) ? label : item.Id;
        XBox.Text = item.X.ToString("0");
        YBox.Text = item.Y.ToString("0");
        WBox.Text = item.W.ToString("0");
        HBox.Text = item.H.ToString("0");
        ZBox.Text = item.Z.ToString();
        LockCheck.IsChecked = item.Locked;
        VisibleCheck.IsChecked = item.Visible;
        Preview.UpdateLayout();
        var slot = Preview.GetLayoutSlot(item.Id);
        ActualSizeText.Text = slot.IsEmpty ? "未渲染" : $"{slot.Width:0} × {slot.Height:0}";
        var overlap = _layout.ItemsFor(_page).FirstOrDefault(other =>
            !string.Equals(other.Id, item.Id, StringComparison.OrdinalIgnoreCase) && other.Visible &&
            new Rect(item.X, item.Y, item.W, item.H)
                .IntersectsWith(new Rect(other.X, other.Y, other.W, other.H)));
        StatusText.Text = overlap is null
            ? "就绪"
            : $"与「{Labels.GetValueOrDefault(overlap.Id, overlap.Id)}」重叠";
        StatusText.Foreground = overlap is null
            ? new SolidColorBrush(Color.FromRgb(0x8F, 0xD1, 0x8F))
            : new SolidColorBrush(Color.FromRgb(0xE8, 0xB0, 0x6A));
    }

    private void UpdateBottom(string? message = null)
    {
        var canvas = _layout.CanvasFor(_page);
        var pageName = _page == "list" ? "列表页" : "详情页";
        BottomText.Text = message ??
            $"{pageName} {canvas.Width:0}×{canvas.Height:0} · {_layout.ItemsFor(_page).Count} 张卡片 · 坐标写入 {_layoutPath}";
        CardCountText.Text = $"{_layout.ItemsFor(_page).Count} 张 · 撤销 {_undo.Count}";
    }

    private void OnApplyInspector(object sender, RoutedEventArgs e)
    {
        if (_selected is null || _layout.Find(_selected, _page) is not { } item)
        {
            return;
        }

        PushUndo();
        item.X = Math.Max(0, Parse(XBox, item.X));
        item.Y = Math.Max(0, Parse(YBox, item.Y));
        item.W = Math.Max(MinCardWidth(item.Id), Parse(WBox, item.W));
        item.H = Math.Max(MinCardHeight(item.Id), Parse(HBox, item.H));
        item.Z = (int)Math.Clamp(Parse(ZBox, item.Z), 0, 100);
        item.Locked = LockCheck.IsChecked == true;
        item.Visible = VisibleCheck.IsChecked != false && item.Id != "hero";
        Preview.LayoutCanvas.Refresh();
        RefreshCards();
        UpdateInspector();
        UpdateBottom("已应用数值");
    }

    private void OnBringFront(object sender, RoutedEventArgs e) => ChangeZ(front: true);

    private void OnSendBack(object sender, RoutedEventArgs e) => ChangeZ(front: false);

    private void ChangeZ(bool front)
    {
        if (_selected is null || _layout.Find(_selected, _page) is not { } item)
        {
            return;
        }

        PushUndo();
        item.Z = front
            ? _layout.ItemsFor(_page).Max(other => other.Z) + 1
            : Math.Max(0, _layout.ItemsFor(_page).Min(other => other.Z) - 1);
        Preview.LayoutCanvas.Refresh();
        RefreshCards();
        UpdateInspector();
        UpdateBottom(front ? "已置顶" : "已置底");
    }

    private void OnUndo(object sender, RoutedEventArgs e) => Undo();

    private bool Undo()
    {
        if (_undo.Count == 0)
        {
            UpdateBottom("没有可撤销的操作");
            return false;
        }

        _layout = JsonSerializer.Deserialize<CompendiumLayout>(_undo.Pop(), SnapshotOptions)!;
        Preview.LoadLayout(_layout);
        Preview.SelectLayoutCard(_selected ?? "hero");
        RefreshCards();
        UpdateInspector();
        UpdateBottom("已撤销");
        return true;
    }

    private void OnResetSelected(object sender, RoutedEventArgs e)
    {
        if (_selected is null || _layout.Find(_selected, _page) is not { } item)
        {
            return;
        }

        var fallback = CompendiumLayout.CreateDefault().Find(item.Id);
        if (fallback is null)
        {
            return;
        }

        PushUndo();
        item.X = fallback.X;
        item.Y = fallback.Y;
        item.W = fallback.W;
        item.H = fallback.H;
        item.Z = fallback.Z;
        item.Locked = fallback.Locked;
        item.Visible = fallback.Visible;
        Preview.LoadLayout(_layout);
        Preview.SelectLayoutCard(item.Id);
        RefreshCards();
        UpdateInspector();
        UpdateBottom("已重置选中卡片");
    }

    private void OnResetAll(object sender, RoutedEventArgs e)
    {
        var result = MessageBox.Show(this, "把所有卡片恢复为默认画布？", "重置布局",
            MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (result != MessageBoxResult.OK)
        {
            return;
        }

        PushUndo();
        _layout = CompendiumLayout.CreateDefault();
        Preview.LoadLayout(_layout);
        SelectCard(_page == "list" ? "list" : "hero");
        RefreshCards();
        UpdateInspector();
        UpdateBottom("已重置全部");
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        try
        {
            var backup = LayoutStore.Save(_layoutPath, _layout);
            UpdateBottom("已保存：" + _layoutPath + (backup.Length == 0 ? "" : "（备份 " + Path.GetFileName(backup) + "）"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "保存失败：" + ex.Message, "布局编辑", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnModeChanged(object sender, SelectionChangedEventArgs e) => UpdateMode();

    private void UpdateMode()
    {
        if (Preview is null || FlowHint is null)
        {
            return;
        }

        var flow = ModeCombo.SelectedIndex == 1;
        Preview.Width = flow ? 780 : 910;
        Preview.Height = 760;
        Preview.SetLayoutEditing(!flow);
        Preview.UpdateLayout();
        FlowHint.Visibility = flow ? Visibility.Visible : Visibility.Collapsed;
        InspectorPanel.IsEnabled = !flow;
        StatusText.Text = flow ? "980 流式兜底（只读）" : "自由画布（可编辑）";
    }

    private void OnZoomChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ZoomTransform is null)
        {
            return;
        }

        var scale = ZoomCombo.SelectedIndex switch
        {
            0 => 0.75,
            2 => 1.25,
            _ => 1.0,
        };
        ZoomTransform.ScaleX = scale;
        ZoomTransform.ScaleY = scale;
    }

    private void OnSnapChanged(object sender, RoutedEventArgs e)
    {
        if (Preview is not null)
        {
            Preview.LayoutCanvas.SnapEnabled = SnapCheck.IsChecked == true;
        }
    }

    private void PushUndo()
    {
        if (Preview is null || _layout is null)
        {
            return;
        }

        _undo.Push(JsonSerializer.Serialize(_layout));
        while (_undo.Count > 50)
        {
            var keep = _undo.Take(50).Reverse().ToArray();
            _undo.Clear();
            foreach (var entry in keep)
            {
                _undo.Push(entry);
            }
        }

        UpdateBottom();
    }

    private static double Parse(TextBox box, double fallback) =>
        double.TryParse(box.Text, out var value) ? value : fallback;

    private static double MinCardWidth(string id) => id switch
    {
        "list" => 280,
        "hero" => 320,
        _ => 200,
    };

    private static double MinCardHeight(string id) => id switch
    {
        "list" => 300,
        "hero" => 240,
        _ => 80,
    };

    private void Log(string message) => BottomText.Text = message;

    private sealed record LayoutCardRow(string Id, string Label, string Detail);
}
