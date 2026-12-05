using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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

    private static readonly Dictionary<string, (string Id, string Label)[]> ElementLabels =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["list"] = [("list", "物种列表")],
            ["hero"] =
            [
                ("back", "返回图鉴"),
                ("badge", "编号角标"),
                ("icon", "立绘"),
                ("prev", "上一个"),
                ("next", "下一个"),
                ("name", "名称"),
                ("dex", "编号"),
                ("types", "属性徽章"),
                ("description", "描述"),
                ("radar", "六边形雷达"),
                ("total", "总种族值"),
            ],
            ["abilities"] = [("abilities", "特性内容")],
            ["evolution"] = [("evolution", "进化链")],
            ["variants"] = [("variants", "形态 / 变体")],
            ["skills"] = [("skills", "技能池")],
            ["source"] = [("source", "来源")],
        };

    private static readonly JsonSerializerOptions SnapshotOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly StudioWorkspace _workspace;
    private readonly string _layoutPath;
    private readonly string _themePath;
    private readonly ThemeConfig _theme;
    private readonly Stack<string> _undo = [];
    private CompendiumLayout _layout;
    private string? _selected;
    private string _page = "list";
    private string _elementTag = "button";
    private bool _suppress;
    private List<DesignLayer> _layers = [];
    private bool _panning;
    private Point _panOrigin;
    private Point _panScrollOrigin;

    public LayoutEditorWindow(StudioWorkspace workspace, string? layoutPath = null)
    {
        InitializeComponent();
        PreviewScroll.PreviewMouseWheel += OnPreviewMouseWheel;
        PreviewScroll.PreviewMouseDown += OnPreviewMouseDown;
        PreviewScroll.PreviewMouseMove += OnPreviewMouseMove;
        PreviewScroll.PreviewMouseUp += OnPreviewMouseUp;
        _workspace = workspace;
        _layoutPath = layoutPath ?? Path.Combine(workspace.Root, "ui", "layout.json");
        _themePath = Path.Combine(workspace.Root, "ui", "theme.json");
        _theme = ThemeStore.Load(_themePath);
        _layout = File.Exists(_layoutPath)
            ? LayoutStore.Load(_layoutPath)
            : CompendiumLayout.CreateDefault();

        Preview.LoadSnapshot(workspace.Snapshot);
        Preview.SelectSpiritForTest("spirit-1");
        Preview.LoadLayout(_layout);
        Preview.ApplyThemeForTest(_theme);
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
        ElementCombo.SelectedIndex = 0;
        PreviewKeyDown += OnEditorKeyDown;
        Log("布局编辑器启动：" + _layoutPath);
    }

    public void RotateRadarForTest(double angle)
    {
        var placement = _layout.EnsureElement("hero", "radar");
        placement.Rotation = angle;
        Preview.LoadLayout(_layout);
    }

    public void AddCustomForTest(LayoutItem item)
    {
        _layout.Items.Add(item);
        Preview.LoadLayout(_layout);
    }

    public int CustomCountForTest =>
        _layout.Items.Count(item => item.Id.StartsWith("custom-", StringComparison.OrdinalIgnoreCase));

    public int CustomVisualCountForTest => Preview.CustomVisualCountForTest;

    public bool DeleteCustomForTest(string id)
    {
        var item = _layout.Find(id);
        if (item is null)
        {
            return false;
        }

        _layout.Items.Remove(item);
        Preview.LoadLayout(_layout);
        return true;
    }

    public void ScaleRadarForTest(double scale)
    {
        var placement = _layout.EnsureElement("hero", "radar");
        placement.Scale = scale;
        Preview.LoadLayout(_layout);
    }

    private void OnNewElement(object sender, RoutedEventArgs e)
    {
        var dialog = new NewElementWindow { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Result is not { } item)
        {
            return;
        }

        PushUndo();
        item.Id = "custom-" + Guid.NewGuid().ToString("N")[..8];
        _layout.Items.Add(item);
        Preview.LoadLayout(_layout);
        RefreshCards();
        SelectCard(item.Id);
        UpdateBottom();
        StatusText.Text = "已创建：" + item.Kind + " · " + item.Id;
    }

    private void DeleteCustomItem(string id)
    {
        var item = _layout.Find(id);
        if (item is null)
        {
            return;
        }

        PushUndo();
        _layout.Items.Remove(item);
        Preview.LoadLayout(_layout);
        RefreshCards();
        SelectCard("hero");
        UpdateBottom();
        StatusText.Text = "已删除新建元素：" + id;
    }

    private void OnEditorKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox)
        {
            return;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && e.Key == Key.Z)
        {
            Undo();
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.Q:
                Preview.SetTool(EditorTool.Select);
                StatusText.Text = "选择模式：点击卡片/元素选中（Q）";
                e.Handled = true;
                break;
            case Key.W:
                Preview.SetTool(EditorTool.Move);
                StatusText.Text = "移动模式：拖动卡片/元素（W）";
                e.Handled = true;
                break;
            case Key.E:
                Preview.SetTool(EditorTool.Rotate);
                StatusText.Text = "旋转模式：左右拖动旋转（E）";
                e.Handled = true;
                break;
            case Key.R:
                Preview.SetTool(EditorTool.Scale);
                StatusText.Text = "缩放模式：上下拖动缩放（R）";
                e.Handled = true;
                break;
            case Key.Delete:
                if (Preview.SelectedElementId is not null)
                {
                    Preview.DeleteSelectedElement();
                    StatusText.Text = "已删除选中元素（可用“重置选中元素位置”恢复）";
                }
                else if (Preview.SelectedId is { } id && id.StartsWith("custom-", StringComparison.OrdinalIgnoreCase))
                {
                    DeleteCustomItem(id);
                }
                e.Handled = true;
                break;
        }
    }

    public string SelectedForTest => _selected ?? "";

    public string ModeForTest => Preview.LayoutCanvas.IsFlowMode ? "flow" : "canvas";

    public int UndoDepthForTest => _undo.Count;

    public double CardListWidthForTest => LayerTree.ActualWidth;

    public double FirstItemWidthForTest =>
        LayerTree.ItemContainerGenerator.ContainerFromIndex(0) is TreeViewItem item ? item.ActualWidth : -1;

    public string RectForTest(string id)
    {
        var item = _layout.Find(id, _page);
        return item is null ? "" : $"{item.X:0},{item.Y:0},{item.W:0},{item.H:0},z{item.Z}";
    }

    public void MoveCardForTest(string id, double x, double y)
    {
        var item = _layout.Find(id, _page);
        if (item is null)
        {
            return;
        }

        item.X = x;
        item.Y = y;
        Preview.LoadLayout(_layout);
        Preview.SelectLayoutCard(id);
        Preview.UpdateLayout();
        UpdateInspector();
        UpdateBottom();
    }

    public void SelectForTest(string id) => SelectCard(id);

    public void SelectElementForTest(string card, string element)
    {
        SelectCard(card);
        Preview.LayoutCanvas.SelectElement(card, element);
        UpdateElementPosition();
    }

    public void SelectThemeForTest(string tag)
    {
        foreach (var item in ElementCombo.Items)
        {
            if (item is ComboBoxItem comboItem &&
                string.Equals(comboItem.Tag as string, tag, StringComparison.Ordinal))
            {
                ElementCombo.SelectedItem = comboItem;
                return;
            }
        }
    }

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

    public void PushUndoForTest() => PushUndo();

    public bool ApplyHeroInspectorForTest(double height, bool visible)
    {
        SelectCard("hero");
        HBox.Text = height.ToString("0");
        VisibleCheck.IsChecked = visible;
        OnApplyInspector(this, new RoutedEventArgs());
        return _layout.Find("hero", "detail")?.Visible == true;
    }

    public string HeroRectForTest() => RectForTest("hero");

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
        if (Preview is null || LayerTree is null)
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

    private void OnLayerSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (_suppress || e.NewValue is not DesignLayer layer)
        {
            return;
        }

        if (layer.ElementId is { } element && layer.CardId is { } card)
        {
            _selected = card;
            Preview.SelectLayoutElement(card, element);
            UpdateInspector();
            UpdateElementPosition();
            return;
        }

        if (layer.CardId is { } cardId)
        {
            SelectCard(cardId);
        }
    }

    private void SelectCard(string id)
    {
        _selected = id;
        Preview.SelectLayoutCard(id);
        SelectLayerNode(id, null);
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
        var element = Preview.SelectedElementNameForTest;
        var card = Preview.LayoutCanvas.SelectedElementCard;
        SelectLayerNode(id, card is null ? null : element?.Split('/').LastOrDefault());
        UpdateInspector();
        UpdateElementPosition();
    }

    private void SelectLayerNode(string? card, string? element)
    {
        if (card is null)
        {
            return;
        }

        var target = _layers
            .SelectMany(root => new[] { root }.Concat(root.Children))
            .FirstOrDefault(node => string.Equals(node.CardId, card, StringComparison.OrdinalIgnoreCase)
                                    && string.Equals(node.ElementId, element, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            return;
        }

        _suppress = true;
        LayerTree.UpdateLayout();
        var container = FindContainer(LayerTree, target);
        if (container is not null)
        {
            container.IsSelected = true;
            container.BringIntoView();
        }
        _suppress = false;
    }

    private static TreeViewItem? FindContainer(ItemsControl parent, object item)
    {
        if (parent.ItemContainerGenerator.ContainerFromItem(item) is TreeViewItem direct)
        {
            return direct;
        }

        foreach (var child in parent.Items)
        {
            if (parent.ItemContainerGenerator.ContainerFromItem(child) is TreeViewItem container)
            {
                if (FindContainer(container, item) is { } nested)
                {
                    return nested;
                }
            }
        }

        return null;
    }

    private void UpdateElementPosition()
    {
        var canvas = Preview.LayoutCanvas;
        if (canvas.SelectedElementCard is not { } card || canvas.SelectedElementId is not { } element)
        {
            ElementPosText.Text = "未选中卡内元素";
            return;
        }

        var placement = _layout.FindElement(card, element);
        ElementPosText.Text = placement is null
            ? $"{card} / {element}  X=0 Y=0"
            : $"{card} / {element}  X={placement.X:0} Y={placement.Y:0}";
    }

    public void MoveElementForTest(string card, string element, double x, double y)
    {
        Preview.LayoutCanvas.MoveElementForTest(card, element, x, y);
        Preview.ApplyElementOffsets();
        UpdateElementPosition();
    }

    public string ElementOffsetForTest(string card, string element)
    {
        var placement = _layout.FindElement(card, element);
        return placement is null ? "" : $"{placement.X:0},{placement.Y:0}";
    }

    public string SelectedElementForTest => Preview.SelectedElementNameForTest ?? "";

    public string RadarTransformForTest => Preview.RadarTransformForTest;

    public bool HasElementTargetForTest(string card, string element) =>
        Preview.HasElementTargetForTest(card, element);

    private void OnResetElement(object sender, RoutedEventArgs e)
    {
        var canvas = Preview.LayoutCanvas;
        if (canvas.SelectedElementCard is not { } card || canvas.SelectedElementId is not { } element)
        {
            return;
        }

        PushUndo();
        canvas.ResetElement(card, element);
        Preview.ApplyElementOffsets();
        UpdateElementPosition();
    }

    private void RefreshCards()
    {
        _suppress = true;
        var selected = _selected;
        _layers = BuildLayers();
        LayerTree.ItemsSource = _layers;
        _suppress = false;
        if (selected is not null)
        {
            SelectLayerNode(selected, null);
        }
    }

    private List<DesignLayer> BuildLayers()
    {
        var layers = new List<DesignLayer>();
        foreach (var item in _layout.ItemsFor(_page).OrderByDescending(i => i.Z))
        {
            var card = new DesignLayer
            {
                CardId = item.Id,
                Kind = item.Kind,
                Label = Labels.TryGetValue(item.Id, out var label) ? label : item.Id,
                Detail = $"{item.W:0}×{item.H:0} · Z{item.Z}" +
                         (item.Visible ? "" : " · 隐藏") +
                         (item.Locked ? " · 锁定" : ""),
            };

            if (ElementLabels.TryGetValue(item.Id, out var elements))
            {
                foreach (var element in elements)
                {
                    if (!Preview.HasElementTargetForTest(item.Id, element.Id))
                    {
                        continue;
                    }

                    var placement = _layout.FindElement(item.Id, element.Id);
                    card.Children.Add(new DesignLayer
                    {
                        CardId = item.Id,
                        ElementId = element.Id,
                        Label = element.Label,
                        Detail = placement is null
                            ? "偏移 0,0"
                            : $"偏移 {placement.X:0},{placement.Y:0}" +
                              (placement.Rotation == 0 ? "" : $" · 旋转 {placement.Rotation:0}°") +
                              (Math.Abs(placement.Scale - 1) < 0.001 ? "" : $" · 缩放 {placement.Scale:0.00}×"),
                    });
                }
            }

            layers.Add(card);
        }

        return layers;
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
        var visible = VisibleCheck.IsChecked != false;
        item.Visible = item.Id == "hero" ? true : visible;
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

    private DesignLayer? CurrentLayer => LayerTree.SelectedItem as DesignLayer;

    private void OnRenameLayer(object sender, RoutedEventArgs e)
    {
        var layer = CurrentLayer;
        if (layer?.ElementId is not null || layer?.CardId is null)
        {
            return;
        }

        var item = _layout.Find(layer.CardId, _page);
        if (item is null || item.Kind == "card")
        {
            MessageBox.Show(this, "内置图层使用固定名称，不能重命名。", "图层",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var name = PromptDialog.Ask(this, "重命名图层", "图层名称", layer.Label);
        if (string.IsNullOrWhiteSpace(name) || string.Equals(name, layer.Label, StringComparison.Ordinal))
        {
            return;
        }

        if (_layout.ItemsFor(_page).Any(other => !ReferenceEquals(other, item) &&
                                                 string.Equals(other.Id, name, StringComparison.OrdinalIgnoreCase)))
        {
            MessageBox.Show(this, "同一页面已有同名图层。", "图层",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        PushUndo();
        item.Id = name.Trim();
        _selected = item.Id;
        RefreshCards();
        Preview.ApplyLayoutForTest(_layout);
    }

    private void OnRaiseLayer(object sender, RoutedEventArgs e) => ShiftLayer(1);

    private void OnLowerLayer(object sender, RoutedEventArgs e) => ShiftLayer(-1);

    private void ShiftLayer(int delta)
    {
        var layer = CurrentLayer;
        if (layer?.ElementId is not null || layer?.CardId is null)
        {
            return;
        }

        var item = _layout.Find(layer.CardId, _page);
        if (item is null)
        {
            return;
        }

        PushUndo();
        item.Z = Math.Clamp(item.Z + delta, 0, 99);
        RefreshCards();
        SelectLayerNode(item.Id, null);
        Preview.ApplyLayoutForTest(_layout);
    }

    private void OnDeleteLayer(object sender, RoutedEventArgs e)
    {
        var layer = CurrentLayer;
        if (layer is null)
        {
            return;
        }

        PushUndo();
        if (layer.ElementId is not null && layer.CardId is not null)
        {
            Preview.SelectLayoutElement(layer.CardId, layer.ElementId);
            Preview.DeleteSelectedElement();
            return;
        }

        if (layer.CardId is null)
        {
            return;
        }

        var item = _layout.Find(layer.CardId, _page);
        if (item is null)
        {
            return;
        }

        if (item.Kind == "card")
        {
            // 内置卡片不删除，隐藏后可通过“重置全部”恢复。
            item.Visible = false;
        }
        else
        {
            if (_page == "list")
            {
                _layout.ListItems.Remove(item);
            }
            else
            {
                _layout.Items.Remove(item);
            }
        }

        _selected = null;
        RefreshCards();
        Preview.ApplyLayoutForTest(_layout);
        UpdateInspector();
    }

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
            0 => 0.5,
            1 => 0.75,
            3 => 1.25,
            4 => 1.5,
            5 => 2.0,
            _ => 1.0,
        };
        ZoomTransform.ScaleX = scale;
        ZoomTransform.ScaleY = scale;
    }

    private void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0 || ZoomCombo is null)
        {
            return;
        }

        var next = Math.Clamp(ZoomCombo.SelectedIndex + (e.Delta > 0 ? 1 : -1), 0, ZoomCombo.Items.Count - 1);
        if (next != ZoomCombo.SelectedIndex)
        {
            ZoomCombo.SelectedIndex = next;
        }

        e.Handled = true;
    }

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle)
        {
            return;
        }

        _panning = true;
        _panOrigin = e.GetPosition(PreviewScroll);
        _panScrollOrigin = new Point(PreviewScroll.HorizontalOffset, PreviewScroll.VerticalOffset);
        PreviewScroll.Cursor = Cursors.SizeAll;
        PreviewScroll.CaptureMouse();
        e.Handled = true;
    }

    private void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_panning)
        {
            return;
        }

        var point = e.GetPosition(PreviewScroll);
        PreviewScroll.ScrollToHorizontalOffset(_panScrollOrigin.X - (point.X - _panOrigin.X));
        PreviewScroll.ScrollToVerticalOffset(_panScrollOrigin.Y - (point.Y - _panOrigin.Y));
    }

    private void OnPreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_panning || e.ChangedButton != MouseButton.Middle)
        {
            return;
        }

        _panning = false;
        PreviewScroll.Cursor = Cursors.Arrow;
        PreviewScroll.ReleaseMouseCapture();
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

    private void OnElementChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ElementCombo.SelectedItem is ComboBoxItem { Tag: string tag })
        {
            _elementTag = tag;
            BuildElementProps();
        }
    }

    private void BuildElementProps()
    {
        if (ElementPropsPanel is null)
        {
            return;
        }

        ElementPropsPanel.Children.Clear();
        switch (_elementTag)
        {
            case "button":
                AddColorRow("背景", "buttonBackground");
                AddColorRow("悬停", "buttonHover");
                AddColorRow("文字", "buttonText");
                AddNumberRow("圆角", "buttonRadius", 0, 32);
                AddNumberRow("水平内边距", "buttonPadX", 0, 32);
                AddNumberRow("垂直内边距", "buttonPadY", 0, 32);
                AddNumberRow("字号", "buttonFontSize", 8, 24);
                break;
            case "chip":
                AddColorRow("背景", "chipBackground");
                AddColorRow("边框", "chipBorder");
                AddColorRow("文字", "chipText");
                AddColorRow("选中背景", "chipActiveBackground");
                AddColorRow("选中文字", "chipActiveText");
                AddNumberRow("圆角", "chipRadius", 0, 32);
                AddNumberRow("字号", "chipFontSize", 8, 24);
                break;
            case "evolution":
                AddColorRow("背景", "evolutionBackground");
                AddColorRow("边框", "evolutionBorder");
                AddNumberRow("圆角", "evolutionRadius", 0, 32);
                AddNumberRow("图标尺寸", "evolutionIconSize", 40, 96);
                AddNumberRow("字号", "evolutionFontSize", 8, 24);
                break;
            case "radar":
                AddColorRow("填充", "radarFill");
                AddColorRow("描边", "radarStroke");
                AddColorRow("网格", "radarGrid");
                AddColorRow("轴线", "radarAxis");
                AddColorRow("轴标签", "radarLabel");
                AddColorRow("生命数值", "radarValueHp");
                AddColorRow("物攻数值", "radarValueAtk");
                AddColorRow("魔攻数值", "radarValueSpa");
                AddColorRow("速度数值", "radarValueSpe");
                AddColorRow("魔防数值", "radarValueSpd");
                AddColorRow("物防数值", "radarValueDef");
                AddNumberRow("宽度", "radarWidth", 280, 560);
                AddNumberRow("高度", "radarHeight", 220, 380);
                AddNumberRow("数值上限", "radarMax", 80, 300);
                AddNumberRow("数值字号", "radarValueFontSize", 8, 28);
                AddNumberRow("标签字号", "radarLabelFontSize", 8, 20);
                AddBoolRow("显示数值", "radarShowValues");
                break;
            case "text":
                AddNumberRow("名称字号", "nameFontSize", 16, 56);
                AddNumberRow("编号字号", "dexFontSize", 8, 24);
                AddNumberRow("总种族值字号", "totalFontSize", 10, 36);
                AddColorRow("总种族值底色", "totalBackground");
                AddColorRow("总种族值文字", "totalText");
                break;
        }

        ElementStatusText.Text = "修改立即预览；点“保存元素样式”写入 ui/theme.json。";
    }

    private void AddColorRow(string label, string key)
    {
        var value = ElementColor(key);
        var grid = ElementRow(label);
        var box = new TextBox { Text = value, FontSize = 11 };
        var swatch = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(4),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55)),
            BorderThickness = new Thickness(1),
            Background = BrushOf(value),
            Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = "点击打开取色器；也可直接输入 #RRGGBB / #AARRGGBB",
        };
        Grid.SetColumn(box, 1);
        Grid.SetColumn(swatch, 2);
        grid.Children.Add(box);
        grid.Children.Add(swatch);

        swatch.MouseLeftButtonDown += (_, _) =>
        {
            var initial = CompendiumTheme.TryColor(box.Text, out var current) ? current : Colors.White;
            var picker = new ColorPickerWindow(initial);
            if (Window.GetWindow(this) is { } owner)
            {
                picker.Owner = owner;
            }

            if (picker.ShowDialog() == true)
            {
                box.Text = $"#{picker.SelectedColor.R:X2}{picker.SelectedColor.G:X2}{picker.SelectedColor.B:X2}";
                Commit();
            }
        };

        void Commit()
        {
            if (!CompendiumTheme.TryColor(box.Text, out _))
            {
                ElementStatusText.Text = "颜色格式无效：" + box.Text;
                return;
            }

            _theme.Elements.Colors[key] = box.Text.Trim();
            swatch.Background = BrushOf(box.Text);
            ApplyElementPreview();
        }

        box.LostFocus += (_, _) => Commit();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                Commit();
            }
        };
        ElementPropsPanel.Children.Add(grid);
    }

    private void AddNumberRow(string label, string key, double min, double max)
    {
        var grid = ElementRow(label);
        var box = new TextBox { Text = ElementNumber(key).ToString("0.#"), FontSize = 11 };
        Grid.SetColumn(box, 1);
        Grid.SetColumnSpan(box, 2);
        grid.Children.Add(box);

        void Commit()
        {
            if (!double.TryParse(box.Text, out var value))
            {
                ElementStatusText.Text = "数字无效：" + box.Text;
                return;
            }

            _theme.Elements.Numbers[key] = Math.Clamp(value, min, max);
            ApplyElementPreview();
        }

        box.LostFocus += (_, _) => Commit();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                Commit();
            }
        };
        ElementPropsPanel.Children.Add(grid);
    }

    private void AddBoolRow(string label, string key)
    {
        var grid = ElementRow(label);
        var check = new CheckBox
        {
            IsChecked = ElementFlag(key),
            Content = "启用",
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(check, 1);
        Grid.SetColumnSpan(check, 2);
        grid.Children.Add(check);
        check.Click += (_, _) =>
        {
            _theme.Elements.Flags[key] = check.IsChecked == true;
            ApplyElementPreview();
        };
        ElementPropsPanel.Children.Add(grid);
    }

    private static Grid ElementRow(string label)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        grid.Children.Add(new TextBlock
        {
            Text = label,
            Foreground = new SolidColorBrush(Color.FromRgb(0xAA, 0xAA, 0xAA)),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
        });
        return grid;
    }

    private void ApplyElementPreview()
    {
        if (Preview is null)
        {
            return;
        }

        Preview.ApplyThemeForTest(_theme);
        Preview.UpdateLayout();
        ElementStatusText.Text = "已应用全局主题（未写盘）";
    }

    private void OnSaveElementTheme(object sender, RoutedEventArgs e)
    {
        try
        {
            var backup = ThemeStore.Save(_themePath, _theme);
            ElementStatusText.Text = "已保存：" + _themePath +
                (backup.Length == 0 ? "" : "（备份 " + Path.GetFileName(backup) + "）");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "主题保存失败：" + ex.Message, "元素样式", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private string ElementColor(string key)
    {
        if (_theme.Elements is null)
        {
            _theme.Elements = ElementTheme.Defaults();
        }

        return _theme.Elements.Colors.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : ElementTheme.Defaults().Colors[key];
    }

    private double ElementNumber(string key)
    {
        if (_theme.Elements is null)
        {
            _theme.Elements = ElementTheme.Defaults();
        }

        return _theme.Elements.Numbers.TryGetValue(key, out var value)
            ? value
            : ElementTheme.Defaults().Numbers[key];
    }

    private bool ElementFlag(string key)
    {
        if (_theme.Elements is null)
        {
            _theme.Elements = ElementTheme.Defaults();
        }

        return _theme.Elements.Flags.TryGetValue(key, out var value)
            ? value
            : ElementTheme.Defaults().Flags[key];
    }

    private static Brush BrushOf(string text) =>
        CompendiumTheme.TryColor(text, out var color)
            ? new SolidColorBrush(color)
            : Brushes.Transparent;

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

    public sealed class DesignLayer
    {
        public string? CardId { get; init; }

        public string? ElementId { get; init; }

        public string Kind { get; init; } = "card";

        public string Label { get; init; } = "";

        public string Detail { get; init; } = "";

        public List<DesignLayer> Children { get; } = [];
    }
}
