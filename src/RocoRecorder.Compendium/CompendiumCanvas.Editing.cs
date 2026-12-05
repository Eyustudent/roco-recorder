using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace RocoRecorder.Compendium;

/// <summary>鐢诲竷缂栬緫锛氶€変腑銆佹嫋鍔ㄣ€? 鐐圭缉鏀俱€?px 鍚搁檮銆佹柟鍚戦敭寰皟銆?/summary>
public sealed partial class CompendiumCanvas
{
    public static readonly DependencyProperty IsEditingProperty = DependencyProperty.Register(
        nameof(IsEditing),
        typeof(bool),
        typeof(CompendiumCanvas),
        new FrameworkPropertyMetadata(false, OnEditingChanged));

    public static readonly DependencyProperty SnapEnabledProperty = DependencyProperty.Register(
        nameof(SnapEnabled),
        typeof(bool),
        typeof(CompendiumCanvas),
        new FrameworkPropertyMetadata(true));

    private DragMode _mode;
    private string? _dragId;
    private Point _dragStart;
    private double _originalX;
    private double _originalY;
    private double _originalW;
    private double _originalH;
    private double _originalRotation;
    private double _originalScale = 1;
    private FrameworkElement? _elementTarget;
    private string? _elementCard;
    private string? _elementId;
    private double _elementOriginalX;
    private double _elementOriginalY;
    private double _elementOriginalRotation;
    private double _elementOriginalScale = 1;
    private AdornerLayer? _elementAdornerLayer;
    private ElementSelectionAdorner? _elementAdorner;
    private readonly List<GuideLine> _guides = [];

    public EditorTool Tool { get; private set; } = EditorTool.Select;

    public void SetTool(EditorTool tool)
    {
        Tool = tool;
        Cursor = tool switch
        {
            EditorTool.Move => Cursors.SizeAll,
            EditorTool.Rotate => Cursors.Hand,
            EditorTool.Scale => Cursors.SizeNWSE,
            _ => Cursors.Arrow,
        };
        InvalidateVisual();
    }

    public void DeleteSelectedElement()
    {
        if (Layout is null || SelectedElementCard is null || SelectedElementId is null)
        {
            return;
        }

        var placement = Layout.EnsureElement(SelectedElementCard, SelectedElementId);
        placement.Hidden = true;
        var target = FindElementTarget(SelectedElementCard, SelectedElementId);
        if (target is not null)
        {
            target.Visibility = Visibility.Collapsed;
        }

        ClearElementAdorner();
        SelectedElementId = null;
        ElementSelectionChanged?.Invoke(this, EventArgs.Empty);
        LayoutEdited?.Invoke(this, new LayoutEditEventArgs(SelectedElementCard, Layout, true));
    }

    public bool IsEditing
    {
        get => (bool)GetValue(IsEditingProperty);
        set => SetValue(IsEditingProperty, value);
    }

    public bool SnapEnabled
    {
        get => (bool)GetValue(SnapEnabledProperty);
        set => SetValue(SnapEnabledProperty, value);
    }

    public string? SelectedId { get; private set; }

    /// <summary>当前选中的卡内子元素所属卡片；无选中时为 null。</summary>
    public string? SelectedElementCard { get; private set; }

    /// <summary>当前选中的卡内子元素 id；无选中时为 null。</summary>
    public string? SelectedElementId { get; private set; }

    public event EventHandler? SelectionChanged;

    /// <summary>卡内子元素选中项变化。</summary>
    public event EventHandler? ElementSelectionChanged;

    /// <summary>鎷栧姩/缂╂斁寮€濮嬪墠瑙﹀彂涓€娆★紝瀹夸富鍙湪姝や繚瀛樻挙閿€蹇収銆?/summary>
    public event EventHandler<LayoutEditEventArgs>? LayoutEditStarted;

    /// <summary>缂栬緫杩囩▼涓Е鍙戯紙Finished=false锛変笌缁撴潫鏃惰Е鍙戯紙Finished=true锛夈€?/summary>
    public event EventHandler<LayoutEditEventArgs>? LayoutEdited;

    public void Select(string? id)
    {
        if (id is not null && Layout?.Find(id) is null)
        {
            id = null;
        }

        if (string.Equals(SelectedId, id, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        SelectedId = id;
        if (SelectedElementCard is not null &&
            !string.Equals(SelectedElementCard, id, StringComparison.OrdinalIgnoreCase))
        {
            SelectedElementCard = null;
            SelectedElementId = null;
            ClearElementAdorner();
            ElementSelectionChanged?.Invoke(this, EventArgs.Empty);
        }

        SelectionChanged?.Invoke(this, EventArgs.Empty);
        InvalidateMeasure();
        InvalidateArrange();
        InvalidateVisual();
    }

    public void SelectElement(string card, string element)
    {
        Select(card);
        SelectedElementCard = card;
        SelectedElementId = element;
        UpdateElementAdorner();
        ElementSelectionChanged?.Invoke(this, EventArgs.Empty);
        InvalidateVisual();
    }

    public void Refresh()
    {
        InvalidateMeasure();
        InvalidateArrange();
        InvalidateVisual();
    }

    private static void OnEditingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var canvas = (CompendiumCanvas)d;
        canvas.Focusable = (bool)e.NewValue;
        if ((bool)e.NewValue)
        {
            canvas.Focus();
        }
        else
        {
            canvas.CancelDrag();
            canvas.SelectedId = null;
            canvas.SelectedElementCard = null;
            canvas.SelectedElementId = null;
            canvas.ClearElementAdorner();
            canvas.SelectionChanged?.Invoke(canvas, EventArgs.Empty);
            canvas.ElementSelectionChanged?.Invoke(canvas, EventArgs.Empty);
        }

        canvas.InvalidateVisual();
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        if (!IsEditing)
        {
            return;
        }

        Focus();
        var point = e.GetPosition(this);
        var selectedItem = SelectedId is null ? null : Layout?.Find(SelectedId);
        var handle = selectedItem is { Locked: false, Visible: true }
            ? HitHandle(point, selectedItem)
            : DragMode.None;

        if (handle == DragMode.None && Layout is not null &&
            FindElementAt(e.OriginalSource as DependencyObject) is { } elementHit)
        {
            var placement = Layout.EnsureElement(elementHit.Card, elementHit.Element);
            SelectElement(elementHit.Card, elementHit.Element);
            if (Tool == EditorTool.Select)
            {
                e.Handled = true;
                return;
            }

            _mode = Tool switch
            {
                EditorTool.Move => DragMode.ElementMove,
                EditorTool.Rotate => DragMode.ElementRotate,
                EditorTool.Scale => DragMode.ElementScale,
                _ => DragMode.None,
            };
            _elementTarget = elementHit.Target;
            _elementCard = elementHit.Card;
            _elementId = elementHit.Element;
            _elementOriginalX = placement.X;
            _elementOriginalY = placement.Y;
            _elementOriginalRotation = placement.Rotation;
            _elementOriginalScale = placement.Scale <= 0 ? 1 : placement.Scale;
            _dragStart = point;
            LayoutEditStarted?.Invoke(this, new LayoutEditEventArgs(elementHit.Card, Layout, false));
            CaptureMouse();
            e.Handled = true;
            return;
        }

        var id = handle == DragMode.None ? FindChildIdAt(point) : SelectedId;
        if (id is null)
        {
            Select(null);
            return;
        }

        Select(id);
        var layout = Layout;
        var item = layout?.Find(id);
        if (layout is null || item is null || item.Locked || !item.Visible)
        {
            return;
        }

        if (Tool == EditorTool.Select && handle == DragMode.None)
        {
            e.Handled = true;
            return;
        }

        _mode = handle != DragMode.None
            ? handle
            : Tool switch
            {
                EditorTool.Move => DragMode.Move,
                EditorTool.Rotate => DragMode.Rotate,
                EditorTool.Scale => DragMode.Scale,
                _ => DragMode.Move,
            };

        _dragId = id;
        _dragStart = point;
        _originalX = item.X;
        _originalY = item.Y;
        _originalW = item.W;
        _originalH = item.H;
        _originalRotation = item.Rotation;
        _originalScale = item.Scale <= 0 ? 1 : item.Scale;
        LayoutEditStarted?.Invoke(this, new LayoutEditEventArgs(id, layout, false));
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsEditing)
        {
            return;
        }

        var point = e.GetPosition(this);
        if (_mode == DragMode.None)
        {
            Cursor = SelectedId is not null && Layout?.Find(SelectedId) is { Locked: false } item &&
                     HitHandle(point, item) != DragMode.None
                ? Cursors.SizeNWSE
                : Cursors.Arrow;
            return;
        }

        var dx = point.X - _dragStart.X;
        var dy = point.Y - _dragStart.Y;
        var snap = SnapEnabled && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);

        if (Layout is not null && _mode is DragMode.ElementMove or DragMode.ElementRotate or DragMode.ElementScale &&
            _elementCard is not null && _elementId is not null && _elementTarget is not null)
        {
            var placement = Layout.EnsureElement(_elementCard, _elementId);
            if (_mode == DragMode.ElementMove)
            {
                var x = _elementOriginalX + dx;
                var y = _elementOriginalY + dy;
                if (snap)
                {
                    x = Math.Round(x / 8) * 8;
                    y = Math.Round(y / 8) * 8;
                }

                placement.X = Math.Clamp(x, -800, 800);
                placement.Y = Math.Clamp(y, -800, 800);
            }
            else if (_mode == DragMode.ElementRotate)
            {
                placement.Rotation = Math.Clamp(_elementOriginalRotation + dx * 0.5, -180, 180);
            }
            else
            {
                placement.Scale = Math.Clamp(_elementOriginalScale * (1 + dy / 200), 0.2, 3);
            }

            ApplyElementTransform(_elementTarget, placement);
            _elementAdornerLayer?.Update(_elementTarget);
            LayoutEdited?.Invoke(this, new LayoutEditEventArgs(_elementCard, Layout, false));
            e.Handled = true;
            return;
        }

        if (Layout is null || _dragId is null || Layout.Find(_dragId) is not { } dragItem)
        {
            return;
        }

        if (_mode == DragMode.Rotate)
        {
            dragItem.Rotation = Math.Clamp(_originalRotation + dx * 0.5, -180, 180);
            ApplyCardTransform(this, dragItem);
            LayoutEdited?.Invoke(this, new LayoutEditEventArgs(_dragId, Layout, false));
            e.Handled = true;
            return;
        }

        if (_mode == DragMode.Scale)
        {
            dragItem.Scale = Math.Clamp(_originalScale * (1 + dy / 200), 0.2, 3);
            ApplyCardTransform(this, dragItem);
            LayoutEdited?.Invoke(this, new LayoutEditEventArgs(_dragId, Layout, false));
            e.Handled = true;
            return;
        }

        if (_mode == DragMode.Move)
        {
            var x = _originalX + dx;
            var y = _originalY + dy;
            if (snap)
            {
                x = Math.Round(x / 8) * 8;
                y = Math.Round(y / 8) * 8;
            }

            dragItem.X = Math.Clamp(x, 0, Math.Max(0, Layout.Canvas.Width - dragItem.W));
            dragItem.Y = Math.Clamp(y, 0, 4000);
        }
        else
        {
            Resize(dragItem, dx, dy, snap);
        }

        UpdateGuides(dragItem);
        InvalidateMeasure();
        InvalidateVisual();
        LayoutEdited?.Invoke(this, new LayoutEditEventArgs(_dragId, Layout, false));
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_mode == DragMode.None)
        {
            return;
        }

        var id = _elementCard ?? _dragId;
        var layout = Layout;
        CancelDrag();
        if (id is not null && layout is not null)
        {
            LayoutEdited?.Invoke(this, new LayoutEditEventArgs(id, layout, true));
        }

        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _mode = DragMode.None;
        _dragId = null;
        _guides.Clear();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (!IsEditing || SelectedId is null || Layout?.Find(SelectedId) is not { } item || item.Locked || !item.Visible)
        {
            return;
        }

        var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10d : 1d;
        var dx = e.Key switch
        {
            Key.Left => -step,
            Key.Right => step,
            _ => 0d,
        };
        var dy = e.Key switch
        {
            Key.Up => -step,
            Key.Down => step,
            _ => 0d,
        };
        if (dx == 0 && dy == 0)
        {
            return;
        }

        LayoutEditStarted?.Invoke(this, new LayoutEditEventArgs(SelectedId, Layout, false));
        item.X = Math.Clamp(item.X + dx, 0, Math.Max(0, Layout.Canvas.Width - item.W));
        item.Y = Math.Clamp(item.Y + dy, 0, 4000);
        InvalidateMeasure();
        InvalidateVisual();
        LayoutEdited?.Invoke(this, new LayoutEditEventArgs(SelectedId, Layout, true));
        e.Handled = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (!IsEditing)
        {
            return;
        }

        var accent = new SolidColorBrush(Color.FromRgb(0xE8, 0x89, 0x3C));
        accent.Freeze();
        var guidePen = new Pen(new SolidColorBrush(Color.FromArgb(0xB0, 0xE8, 0x89, 0x3C)), 1)
        {
            DashStyle = DashStyles.Dash,
        };
        guidePen.Freeze();

        foreach (var guide in _guides)
        {
            if (guide.Vertical)
            {
                dc.DrawLine(guidePen, new Point(guide.Position, 0), new Point(guide.Position, ActualHeight));
            }
            else
            {
                dc.DrawLine(guidePen, new Point(0, guide.Position), new Point(ActualWidth, guide.Position));
            }
        }

        if (SelectedId is null || Layout?.Find(SelectedId) is not { } item || !item.Visible)
        {
            return;
        }

        var rect = new Rect(item.X, item.Y, item.W, item.H);
        var selectionPen = new Pen(accent, 2);
        selectionPen.Freeze();
        dc.DrawRectangle(null, selectionPen, rect);
        if (item.Locked)
        {
            return;
        }

        foreach (var handle in HandlePoints(rect))
        {
            dc.DrawRectangle(Brushes.White, selectionPen, new Rect(handle.X - 4, handle.Y - 4, 8, 8));
        }
    }

    private void Resize(LayoutItem item, double dx, double dy, bool snap)
    {
        var minW = MinCardWidth(item.Id);
        var minH = MinCardHeight(item.Id);
        var left = _originalX;
        var top = _originalY;
        var right = _originalX + _originalW;
        var bottom = _originalY + _originalH;

        if (_mode is DragMode.E or DragMode.NE or DragMode.SE)
        {
            right = Math.Max(left + minW, right + dx);
        }

        if (_mode is DragMode.W or DragMode.NW or DragMode.SW)
        {
            left = Math.Min(right - minW, left + dx);
        }

        if (_mode is DragMode.S or DragMode.SE or DragMode.SW)
        {
            bottom = Math.Max(top + minH, bottom + dy);
        }

        if (_mode is DragMode.N or DragMode.NE or DragMode.NW)
        {
            top = Math.Min(bottom - minH, top + dy);
        }

        left = Math.Clamp(left, 0, Math.Max(0, Layout!.Canvas.Width - minW));
        top = Math.Clamp(top, 0, 4000);
        right = Math.Clamp(right, left + minW, Layout.Canvas.Width);
        bottom = Math.Clamp(bottom, top + minH, 8000);

        if (snap)
        {
            left = Math.Round(left / 8) * 8;
            top = Math.Round(top / 8) * 8;
            right = Math.Round(right / 8) * 8;
            bottom = Math.Round(bottom / 8) * 8;
        }

        item.X = left;
        item.Y = top;
        item.W = Math.Max(minW, right - left);
        item.H = Math.Max(minH, bottom - top);
    }

    private void UpdateGuides(LayoutItem item)
    {
        _guides.Clear();
        if (Layout is null)
        {
            return;
        }

        var xEdges = new[] { item.X, item.X + item.W / 2, item.X + item.W };
        var yEdges = new[] { item.Y, item.Y + item.H / 2, item.Y + item.H };
        foreach (var other in Layout.Items)
        {
            if (string.Equals(other.Id, item.Id, StringComparison.OrdinalIgnoreCase) || !other.Visible)
            {
                continue;
            }

            var otherX = new[] { other.X, other.X + other.W / 2, other.X + other.W };
            var otherY = new[] { other.Y, other.Y + other.H / 2, other.Y + other.H };
            foreach (var x in xEdges)
            {
                if (otherX.Any(value => Math.Abs(value - x) <= 3))
                {
                    _guides.Add(new GuideLine(true, x));
                }
            }

            foreach (var y in yEdges)
            {
                if (otherY.Any(value => Math.Abs(value - y) <= 3))
                {
                    _guides.Add(new GuideLine(false, y));
                }
            }
        }

        if (_guides.Count > 8)
        {
            _guides.RemoveRange(8, _guides.Count - 8);
        }
    }

    public bool HasElementTargetForTest(string card, string element) =>
        FindElementTarget(card, element) is not null;

    public void MoveElementForTest(string card, string element, double x, double y)
    {
        if (Layout is null)
        {
            return;
        }

        var placement = Layout.EnsureElement(card, element);
        placement.X = x;
        placement.Y = y;
        var target = FindElementTarget(card, element);
        if (target is not null)
        {
            ApplyElementTransform(target, placement);
            _elementAdornerLayer?.Update(target);
        }

        SelectElement(card, element);
        LayoutEdited?.Invoke(this, new LayoutEditEventArgs(card, Layout, true));
    }

    public void ResetElement(string card, string element)
    {
        if (Layout?.FindElement(card, element) is not { } placement)
        {
            return;
        }

        placement.X = 0;
        placement.Y = 0;
        placement.Rotation = 0;
        placement.Scale = 1;
        placement.Hidden = false;
        var target = FindElementTarget(card, element);
        if (target is not null)
        {
            target.Visibility = Visibility.Visible;
            ApplyElementTransform(target, placement);
            _elementAdornerLayer?.Update(target);
        }

        LayoutEdited?.Invoke(this, new LayoutEditEventArgs(card, Layout, true));
    }

    private FrameworkElement? FindElementTarget(string card, string element)
    {
        var tag = $"elem:{card}:{element}";
        foreach (var child in Children.OfType<DependencyObject>())
        {
            if (FindByTag(child, tag) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static FrameworkElement? FindByTag(DependencyObject root, string tag)
    {
        if (root is FrameworkElement element &&
            string.Equals(element.Tag as string, tag, StringComparison.Ordinal))
        {
            return element;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            if (FindByTag(VisualTreeHelper.GetChild(root, i), tag) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private ElementHit? FindElementAt(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is FrameworkElement element &&
                element.Tag is string tag &&
                tag.StartsWith("elem:", StringComparison.Ordinal))
            {
                var parts = tag.Split(':', 3);
                if (parts.Length == 3 && parts[1].Length > 0 && parts[2].Length > 0)
                {
                    return new ElementHit(element, parts[1], parts[2]);
                }
            }

            source = source is Visual
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }

        return null;
    }

    private string? FindChildIdAt(Point point)
    {
        foreach (var child in Children.OfType<FrameworkElement>().OrderByDescending(GetZIndex))
        {
            if (child.Visibility != Visibility.Visible)
            {
                continue;
            }

            var rect = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(child);
            if (rect.Contains(point))
            {
                var id = GetLayoutId(child);
                return string.IsNullOrEmpty(id) ? null : id;
            }
        }

        return null;
    }

    private DragMode HitHandle(Point point, LayoutItem item)
    {
        var rect = new Rect(item.X, item.Y, item.W, item.H);
        var points = HandlePoints(rect).ToArray();
        if (points.Any(p => Math.Abs(p.X - point.X) <= 7 && Math.Abs(p.Y - point.Y) <= 7))
        {
            var index = Array.FindIndex(points, p => Math.Abs(p.X - point.X) <= 7 && Math.Abs(p.Y - point.Y) <= 7);
            return (DragMode)(index + 1);
        }

        if (Math.Abs(point.X - rect.Left) <= 5 && point.Y > rect.Top + 8 && point.Y < rect.Bottom - 8)
        {
            return DragMode.W;
        }

        if (Math.Abs(point.X - rect.Right) <= 5 && point.Y > rect.Top + 8 && point.Y < rect.Bottom - 8)
        {
            return DragMode.E;
        }

        if (Math.Abs(point.Y - rect.Top) <= 5 && point.X > rect.Left + 8 && point.X < rect.Right - 8)
        {
            return DragMode.N;
        }

        if (Math.Abs(point.Y - rect.Bottom) <= 5 && point.X > rect.Left + 8 && point.X < rect.Right - 8)
        {
            return DragMode.S;
        }

        return DragMode.None;
    }

    private static IEnumerable<Point> HandlePoints(Rect rect)
    {
        yield return new Point(rect.Left, rect.Top);
        yield return new Point(rect.Left + rect.Width / 2, rect.Top);
        yield return new Point(rect.Right, rect.Top);
        yield return new Point(rect.Right, rect.Top + rect.Height / 2);
        yield return new Point(rect.Right, rect.Bottom);
        yield return new Point(rect.Left + rect.Width / 2, rect.Bottom);
        yield return new Point(rect.Left, rect.Bottom);
        yield return new Point(rect.Left, rect.Top + rect.Height / 2);
    }

    private void CancelDrag()
    {
        _mode = DragMode.None;
        _dragId = null;
        _elementTarget = null;
        _elementCard = null;
        _elementId = null;
        _guides.Clear();
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        InvalidateVisual();
    }

    private void UpdateElementAdorner()
    {
        ClearElementAdorner();
        if (!IsEditing || SelectedElementCard is null || SelectedElementId is null)
        {
            return;
        }

        var target = FindElementTarget(SelectedElementCard, SelectedElementId);
        if (target is null)
        {
            return;
        }

        var layer = AdornerLayer.GetAdornerLayer(target);
        if (layer is null)
        {
            return;
        }

        _elementAdorner = new ElementSelectionAdorner(target);
        _elementAdornerLayer = layer;
        layer.Add(_elementAdorner);
    }

    private void ClearElementAdorner()
    {
        if (_elementAdorner is not null && _elementAdornerLayer is not null)
        {
            _elementAdornerLayer.Remove(_elementAdorner);
        }

        _elementAdorner = null;
        _elementAdornerLayer = null;
    }

    internal static void ApplyElementTransform(FrameworkElement element, LayoutElement placement)
    {
        if (Math.Abs(placement.X) < 0.01 && Math.Abs(placement.Y) < 0.01 &&
            Math.Abs(placement.Rotation) < 0.01 && Math.Abs(placement.Scale - 1) < 0.01)
        {
            element.ClearValue(UIElement.RenderTransformProperty);
            element.ClearValue(UIElement.RenderTransformOriginProperty);
            return;
        }

        var group = new TransformGroup();
        group.Children.Add(new ScaleTransform(placement.Scale, placement.Scale));
        group.Children.Add(new RotateTransform(placement.Rotation));
        group.Children.Add(new TranslateTransform(placement.X, placement.Y));
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = group;
    }

    internal static void ApplyCardTransform(FrameworkElement element, LayoutItem item)
    {
        if (Math.Abs(item.Rotation) < 0.01 && Math.Abs(item.Scale - 1) < 0.01)
        {
            element.ClearValue(UIElement.RenderTransformProperty);
            element.ClearValue(UIElement.RenderTransformOriginProperty);
            return;
        }

        var group = new TransformGroup();
        group.Children.Add(new ScaleTransform(item.Scale, item.Scale));
        group.Children.Add(new RotateTransform(item.Rotation));
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = group;
    }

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

    private enum DragMode
    {
        None,
        NW,
        N,
        NE,
        E,
        SE,
        S,
        SW,
        W,
        Move,
        Rotate,
        Scale,
        ElementMove,
        ElementRotate,
        ElementScale,
    }

    private readonly record struct ElementHit(FrameworkElement Target, string Card, string Element);

    private readonly record struct GuideLine(bool Vertical, double Position);
}

internal sealed class ElementSelectionAdorner : Adorner
{
    private static readonly Pen BorderPen = CreatePen();

    public ElementSelectionAdorner(UIElement adornedElement) : base(adornedElement)
    {
        IsHitTestVisible = false;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var size = AdornedElement.RenderSize;
        if (size.Width <= 0 || size.Height <= 0)
        {
            return;
        }

        var rect = new Rect(1.5, 1.5, Math.Max(0, size.Width - 3), Math.Max(0, size.Height - 3));
        drawingContext.DrawRectangle(null, BorderPen, rect);
    }

    private static Pen CreatePen()
    {
        var brush = new SolidColorBrush(Color.FromRgb(232, 137, 60));
        brush.Freeze();
        var pen = new Pen(brush, 1.5)
        {
            DashStyle = new DashStyle([3, 2], 0),
        };
        pen.Freeze();
        return pen;
    }
}

public enum EditorTool
{
    Select,
    Move,
    Rotate,
    Scale,
}

public sealed class LayoutEditEventArgs(string id, CompendiumLayout layout, bool finished) : EventArgs{
    public string Id { get; } = id;

    public CompendiumLayout Layout { get; } = layout;

    public bool Finished { get; } = finished;
}

