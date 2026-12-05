using System.Windows;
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
    private readonly List<GuideLine> _guides = [];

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

    public event EventHandler? SelectionChanged;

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
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        InvalidateMeasure();
        InvalidateArrange();
        InvalidateVisual();
    }

    public void Refresh() => InvalidateMeasure();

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
            canvas.SelectionChanged?.Invoke(canvas, EventArgs.Empty);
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

        _mode = handle;
        if (_mode == DragMode.None)
        {
            _mode = DragMode.Move;
        }

        _dragId = id;
        _dragStart = point;
        _originalX = item.X;
        _originalY = item.Y;
        _originalW = item.W;
        _originalH = item.H;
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

        if (Layout is null || _dragId is null || Layout.Find(_dragId) is not { } dragItem)
        {
            return;
        }

        var dx = point.X - _dragStart.X;
        var dy = point.Y - _dragStart.Y;
        var snap = SnapEnabled && !Keyboard.Modifiers.HasFlag(ModifierKeys.Alt);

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

        var id = _dragId;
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
        _guides.Clear();
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        InvalidateVisual();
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
    }

    private readonly record struct GuideLine(bool Vertical, double Position);
}

public sealed class LayoutEditEventArgs(string id, CompendiumLayout layout, bool finished) : EventArgs
{
    public string Id { get; } = id;

    public CompendiumLayout Layout { get; } = layout;

    public bool Finished { get; } = finished;
}

