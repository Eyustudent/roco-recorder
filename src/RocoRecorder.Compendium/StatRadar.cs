using System.Globalization;
using System.Windows;
using System.Windows.Media;
using RocoRecorder.Data;

namespace RocoRecorder.Compendium;

/// <summary>
/// 六维能力雷达图：三条网格环 + 六轴 + 数值多边形 + 彩色顶点。
/// 不依赖任何图表库，直接在 OnRender 里绘制，避免为图鉴增加第三方依赖。
/// </summary>
public sealed class StatRadar : FrameworkElement
{
    private static readonly string[] Labels = ["生命", "物攻", "魔攻", "速度", "魔防", "物防"];

    private static readonly Color[] Colors =
    [
        Color.FromRgb(0x5B, 0xAE, 0x63),
        Color.FromRgb(0xD9, 0x56, 0x3F),
        Color.FromRgb(0x8A, 0x63, 0xC9),
        Color.FromRgb(0x3A, 0x82, 0xC4),
        Color.FromRgb(0x6B, 0x5A, 0xB0),
        Color.FromRgb(0xE0, 0x8A, 0x3C),
    ];

    private static readonly Brush GridBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xE6, 0xE6, 0xDD)));
    private static readonly Brush AxisBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xEE, 0xEE, 0xE6)));
    private static readonly Brush ValueFill = Freeze(new SolidColorBrush(Color.FromArgb(0x66, 0xF2, 0xC9, 0x6B)));
    private static readonly Brush ValueStroke = Freeze(new SolidColorBrush(Color.FromRgb(0xD9, 0xA4, 0x41)));
    private static readonly Brush LabelBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x7C, 0x7C, 0x73)));
    private static readonly Typeface ValueTypeface = new(new FontFamily("Microsoft YaHei UI"),
        FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Typeface LabelTypeface = new(new FontFamily("Microsoft YaHei UI"),
        FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private SpiritStats? _stats;

    public StatRadar()
    {
        SnapsToDevicePixels = true;
        IsHitTestVisible = false;
        Width = 322;
        Height = 300;
    }

    public void SetStats(SpiritStats? stats)
    {
        _stats = stats;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var center = new Point(width / 2, height / 2);
        var radius = Math.Max(24, Math.Min(width, height) / 2 - 38);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // 三层网格（外圈略深）
        for (var ring = 1; ring <= 3; ring++)
        {
            var pen = new Pen(ring == 3 ? GridBrush : AxisBrush, ring == 3 ? 1.1 : 0.8);
            pen.Freeze();
            drawingContext.DrawGeometry(null, pen, Polygon(center, radius * ring / 3.0));
        }

        for (var i = 0; i < 6; i++)
        {
            var pen = new Pen(AxisBrush, 0.8);
            pen.Freeze();
            drawingContext.DrawLine(pen, center, PointOn(center, radius, i));
        }

        if (_stats is not null)
        {
            var values = new[]
            {
                _stats.Hp, _stats.Atk, _stats.Spa, _stats.Spe, _stats.Spd, _stats.Def,
            };

            var points = new Point[6];
            for (var i = 0; i < 6; i++)
            {
                var ratio = Math.Clamp(values[i] / 180.0, 0.03, 1.0);
                points[i] = PointOn(center, radius * ratio, i);
            }

            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(points[0], isFilled: true, isClosed: true);
                context.PolyLineTo(points[1..], isStroked: true, isSmoothJoin: true);
            }

            geometry.Freeze();
            var outline = new Pen(ValueStroke, 1.8);
            outline.Freeze();
            drawingContext.DrawGeometry(ValueFill, outline, geometry);

            for (var i = 0; i < 6; i++)
            {
                var dot = new SolidColorBrush(Colors[i]);
                dot.Freeze();
                drawingContext.DrawEllipse(dot, null, points[i], 3.6, 3.6);
            }
        }

        for (var i = 0; i < 6; i++)
        {
            var value = _stats is null
                ? "—"
                : StatValue(_stats, i).ToString(CultureInfo.InvariantCulture);

            var valueBrush = new SolidColorBrush(Colors[i]);
            valueBrush.Freeze();

            var valueText = new FormattedText(value, CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, ValueTypeface, 15, valueBrush, dpi);
            var labelText = new FormattedText(Labels[i], CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, LabelTypeface, 10.5, LabelBrush, dpi);

            var anchor = PointOn(center, radius + 18, i);
            var blockWidth = Math.Max(valueText.Width, labelText.Width);
            var x = Math.Clamp(anchor.X - blockWidth / 2, 2, width - blockWidth - 2);
            var above = anchor.Y < center.Y - 8;
            var y = above ? anchor.Y - 36 : anchor.Y - 2;

            drawingContext.DrawText(valueText, new Point(x + (blockWidth - valueText.Width) / 2, y));
            drawingContext.DrawText(labelText,
                new Point(x + (blockWidth - labelText.Width) / 2, y + 19));
        }
    }

    private static int StatValue(SpiritStats stats, int index) => index switch
    {
        0 => stats.Hp,
        1 => stats.Atk,
        2 => stats.Spa,
        3 => stats.Spe,
        4 => stats.Spd,
        _ => stats.Def,
    };

    private static Point PointOn(Point center, double radius, int index)    {
        var angle = Math.PI * (180 - index * 60) / 180.0;
        return new Point(center.X + radius * Math.Cos(angle), center.Y - radius * Math.Sin(angle));
    }

    private static StreamGeometry Polygon(Point center, double radius)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(PointOn(center, radius, 0), isFilled: false, isClosed: true);
            for (var i = 1; i < 6; i++)
            {
                context.LineTo(PointOn(center, radius, i), isStroked: true, isSmoothJoin: true);
            }
        }

        geometry.Freeze();
        return geometry;
    }

    private static Brush Freeze(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
