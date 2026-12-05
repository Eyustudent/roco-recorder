using System.Windows;
using System.Windows.Controls;

namespace RocoRecorder.Compendium;

/// <summary>
/// 图鉴页布局面板：宽屏按 layout@1 的坐标自由摆放卡片；窄屏整体回退为“左侧列表 + 右侧纵向卡片”。
/// 卡片本身仍是普通 WPF 控件，内部自动排版。
/// </summary>
public sealed partial class CompendiumCanvas : Panel
{
    public static readonly DependencyProperty LayoutProperty = DependencyProperty.Register(
        nameof(Layout),
        typeof(CompendiumLayout),
        typeof(CompendiumCanvas),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure, OnLayoutChanged));

    public static readonly DependencyProperty LayoutIdProperty = DependencyProperty.RegisterAttached(
        "LayoutId",
        typeof(string),
        typeof(CompendiumCanvas),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static readonly DependencyProperty PageProperty = DependencyProperty.Register(
        nameof(Page),
        typeof(string),
        typeof(CompendiumCanvas),
        new FrameworkPropertyMetadata("list", FrameworkPropertyMetadataOptions.AffectsMeasure, OnLayoutChanged));

    public CompendiumLayout? Layout
    {
        get => (CompendiumLayout?)GetValue(LayoutProperty);
        set => SetValue(LayoutProperty, value);
    }

    /// <summary>list / detail；列表页只排列表卡，详情页只排详情卡。</summary>
    public string Page
    {
        get => (string)GetValue(PageProperty);
        set => SetValue(PageProperty, value);
    }

    public bool IsFlowMode { get; private set; }

    public double ArrangedListWidth { get; private set; }

    public double ArrangedDetailWidth { get; private set; }

    public int ArrangedCardCount { get; private set; }

    public static string GetLayoutId(DependencyObject element) =>
        (string)element.GetValue(LayoutIdProperty);

    public static void SetLayoutId(DependencyObject element, string value) =>
        element.SetValue(LayoutIdProperty, value);

    protected override Size MeasureOverride(Size availableSize)
    {
        var layout = (Layout ?? CompendiumLayout.CreateDefault()).Normalize();
        var canvas = layout.CanvasFor(Page);
        var width = double.IsInfinity(availableSize.Width) || availableSize.Width <= 0
            ? canvas.Width
            : availableSize.Width;

        IsFlowMode = width < layout.FlowBreakpoint;
        return IsFlowMode ? MeasureFlow(layout, width, availableSize.Height) : MeasureCanvas(layout, width);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var layout = (Layout ?? CompendiumLayout.CreateDefault()).Normalize();
        if (IsFlowMode)
        {
            ArrangeFlow(layout, finalSize);
        }
        else
        {
            ArrangeCanvas(layout, finalSize);
        }

        return finalSize;
    }

    private Size MeasureFlow(CompendiumLayout layout, double width, double availableHeight)
    {
        if (IsListPage)
        {
            var listCard = FindChild("list");
            var height = double.IsInfinity(availableHeight) || availableHeight <= 0 ? 600 : availableHeight;
            listCard?.Measure(new Size(width, height));
            ArrangedListWidth = width;
            ArrangedDetailWidth = 0;
            ArrangedCardCount = listCard is null ? 0 : 1;
            return new Size(width, Math.Max(height, listCard?.DesiredSize.Height ?? 0));
        }

        var total = 0d;
        ArrangedListWidth = 0;
        ArrangedDetailWidth = width;
        ArrangedCardCount = 0;
        foreach (var child in OrderedChildren(layout))
        {
            if (child.Visibility == Visibility.Collapsed)
            {
                continue;
            }

            child.Measure(new Size(width, double.PositiveInfinity));
            total += child.DesiredSize.Height + layout.Gap;
            ArrangedCardCount++;
        }

        return new Size(width, Math.Max(total, 0));
    }

    private void ArrangeFlow(CompendiumLayout layout, Size finalSize)
    {
        if (IsListPage)
        {
            var listCard = FindChild("list");
            listCard?.Arrange(new Rect(0, 0, finalSize.Width, Math.Max(finalSize.Height, listCard.DesiredSize.Height)));
            return;
        }

        var y = 0d;
        ArrangedCardCount = 0;
        foreach (var child in OrderedChildren(layout))
        {
            if (child.Visibility == Visibility.Collapsed)
            {
                continue;
            }

            var height = child.DesiredSize.Height;
            child.Arrange(new Rect(0, y, finalSize.Width, height));
            y += height + layout.Gap;
            ArrangedCardCount++;
        }
    }

    private Size MeasureCanvas(CompendiumLayout layout, double width)
    {
        var canvas = layout.CanvasFor(Page);
        var items = layout.ItemsFor(Page);
        var canvasWidth = Math.Min(width, canvas.Width);
        var bottom = 0d;
        ArrangedCardCount = 0;

        foreach (var child in Children.OfType<FrameworkElement>())
        {
            var item = FindItem(items, GetLayoutId(child));
            if (item is null)
            {
                child.Visibility = Visibility.Collapsed;
                continue;
            }

            child.Visibility = item.Visible ? Visibility.Visible : Visibility.Collapsed;
            if (!item.Visible)
            {
                continue;
            }

            SetZIndex(child, IsSelected(item) ? 1000 : item.Z);
            child.Measure(new Size(item.W, item.H));
            bottom = Math.Max(bottom, item.Y + item.H);
            ArrangedCardCount++;
        }

        return new Size(canvasWidth, Math.Max(bottom, canvas.Height));
    }

    private void ArrangeCanvas(CompendiumLayout layout, Size finalSize)
    {
        var items = layout.ItemsFor(Page);
        foreach (var child in Children.OfType<FrameworkElement>())
        {
            var item = FindItem(items, GetLayoutId(child));
            if (item is null || !item.Visible)
            {
                continue;
            }

            SetZIndex(child, IsSelected(item) ? 1000 : item.Z);
            child.Arrange(new Rect(item.X, item.Y, item.W, item.H));
        }
    }

    private bool IsSelected(LayoutItem item) =>
        SelectedId is not null &&
        string.Equals(item.Id, SelectedId, StringComparison.OrdinalIgnoreCase);

    private bool IsListPage => string.Equals(Page, "list", StringComparison.OrdinalIgnoreCase);

    private static LayoutItem? FindItem(IEnumerable<LayoutItem> items, string id) =>
        items.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));

    private IEnumerable<FrameworkElement> OrderedChildren(CompendiumLayout layout)
    {
        var children = Children.OfType<FrameworkElement>().ToList();
        var order = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var flow = IsListPage ? layout.ListFlowOrder : layout.FlowOrder;
        for (var i = 0; i < flow.Count; i++)
        {
            order[flow[i]] = i;
        }

        return children
            .OrderBy(child => order.TryGetValue(GetLayoutId(child), out var index) ? index : int.MaxValue)
            .ThenBy(child => Children.IndexOf(child));
    }

    private FrameworkElement? FindChild(string id) =>
        Children.OfType<FrameworkElement>()
            .FirstOrDefault(child => string.Equals(GetLayoutId(child), id, StringComparison.OrdinalIgnoreCase));

    private static void OnLayoutChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((CompendiumCanvas)d).InvalidateMeasure();
}
