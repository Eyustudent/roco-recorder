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

    public CompendiumLayout? Layout
    {
        get => (CompendiumLayout?)GetValue(LayoutProperty);
        set => SetValue(LayoutProperty, value);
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
        var width = double.IsInfinity(availableSize.Width) || availableSize.Width <= 0
            ? layout.Canvas.Width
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
        var list = FindChild("list");
        ArrangedListWidth = Math.Min(layout.FlowListWidth, Math.Max(280, width * 0.46));
        ArrangedDetailWidth = Math.Max(300, width - ArrangedListWidth - layout.Gap);

        var listMeasureHeight = double.IsInfinity(availableHeight) || availableHeight <= 0 ? 600 : availableHeight;
        list?.Measure(new Size(ArrangedListWidth, listMeasureHeight));

        var total = 0d;
        ArrangedCardCount = list is null ? 0 : 1;
        foreach (var child in OrderedChildren(layout))
        {
            if (ReferenceEquals(child, list) || child.Visibility == Visibility.Collapsed)
            {
                continue;
            }

            child.Measure(new Size(ArrangedDetailWidth, double.PositiveInfinity));
            total += child.DesiredSize.Height + layout.Gap;
            ArrangedCardCount++;
        }

        return new Size(width, Math.Max(total, list?.DesiredSize.Height ?? 0));
    }

    private void ArrangeFlow(CompendiumLayout layout, Size finalSize)
    {
        var list = FindChild("list");
        var detailX = ArrangedListWidth + layout.Gap;
        var totalHeight = finalSize.Height;

        list?.Arrange(new Rect(0, 0, ArrangedListWidth, Math.Max(totalHeight, list.DesiredSize.Height)));

        var y = 0d;
        ArrangedCardCount = list is null ? 0 : 1;
        foreach (var child in OrderedChildren(layout))
        {
            if (ReferenceEquals(child, list) || child.Visibility == Visibility.Collapsed)
            {
                continue;
            }

            var height = child.DesiredSize.Height;
            child.Arrange(new Rect(detailX, y, ArrangedDetailWidth, height));
            y += height + layout.Gap;
            ArrangedCardCount++;
        }
    }

    private Size MeasureCanvas(CompendiumLayout layout, double width)
    {
        var canvasWidth = Math.Min(width, layout.Canvas.Width);
        var bottom = 0d;
        ArrangedCardCount = 0;

        foreach (var child in Children.OfType<FrameworkElement>())
        {
            var item = layout.Find(GetLayoutId(child));
            if (item is null)
            {
                child.Visibility = Visibility.Visible;
                child.Measure(new Size(canvasWidth, double.PositiveInfinity));
                bottom = Math.Max(bottom, child.DesiredSize.Height);
                continue;
            }

            child.Visibility = item.Visible ? Visibility.Visible : Visibility.Collapsed;
            if (!item.Visible)
            {
                continue;
            }

            SetZIndex(child, item.Z);
            child.Measure(new Size(item.W, item.H));
            bottom = Math.Max(bottom, item.Y + item.H);
            ArrangedCardCount++;
        }

        return new Size(canvasWidth, bottom);
    }

    private void ArrangeCanvas(CompendiumLayout layout, Size finalSize)
    {
        foreach (var child in Children.OfType<FrameworkElement>())
        {
            var item = layout.Find(GetLayoutId(child));
            if (item is null || !item.Visible)
            {
                continue;
            }

            child.Arrange(new Rect(item.X, item.Y, item.W, item.H));
        }
    }

    private IEnumerable<FrameworkElement> OrderedChildren(CompendiumLayout layout)
    {
        var children = Children.OfType<FrameworkElement>().ToList();
        var order = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < layout.FlowOrder.Count; i++)
        {
            order[layout.FlowOrder[i]] = i;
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
