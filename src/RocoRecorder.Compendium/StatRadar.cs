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
        Color.FromRgb(0xC9, 0xA8, 0x6A),
        Color.FromRgb(0xC9, 0xA8, 0x6A),
        Color.FromRgb(0xC9, 0xA8, 0x6A),
        Color.FromRgb(0xC9, 0xA8, 0x6A),
        Color.FromRgb(0xC9, 0xA8, 0x6A),
        Color.FromRgb(0xC9, 0xA8, 0x6A),
    ];

    private static readonly Brush GridBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x30)));
    private static readonly Brush AxisBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x3A, 0x3A, 0x3E)));
    private static readonly Brush ValueFill = Freeze(new SolidColorBrush(Color.FromArgb(0x33, 0xC9, 0xA8, 0x6A)));
    private static readonly Brush ValueStroke = Freeze(new SolidColorBrush(Color.FromRgb(0xC9, 0xA8, 0x6A)));
    private static readonly Brush LabelBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xA1, 0x9C, 0x93)));
    private static readonly string[] ValueColorKeys =
    [
        "radarValueHp", "radarValueAtk", "radarValueSpa",
        "radarValueSpe", "radarValueSpd", "radarValueDef",
    ];

    private static readonly Brush[] ValueBrushes =
    [
        Freeze(new SolidColorBrush(Colors[0])),
        Freeze(new SolidColorBrush(Colors[1])),
        Freeze(new SolidColorBrush(Colors[2])),
        Freeze(new SolidColorBrush(Colors[3])),
        Freeze(new SolidColorBrush(Colors[4])),
        Freeze(new SolidColorBrush(Colors[5])),
    ];

    private static readonly Typeface ValueTypeface = new(
        new FontFamily("Songti SC, Noto Serif SC, Source Han Serif SC, SimSun"),
        FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
    private static readonly Typeface LabelTypeface = new(
        new FontFamily("PingFang SC, HarmonyOS Sans SC, Microsoft YaHei UI, Segoe UI"),
        FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private SpiritStats? _stats;

    public StatRadar()
    {
        SnapsToDevicePixels = true;
        IsHitTestVisible = true;
        Width = 322;
        Height = 300;
    }

    public void SetStats(SpiritStats? stats)
    {
        _stats = stats;
        InvalidateVisual();
    }

    public bool ShowValuesForTest => TryFindResource("Theme.EF.radarShowValues") is not false;

    public Color ValueColorForTest(int index)
    {
        var i = Math.Clamp(index, 0, 5);
        var brush = FindBrush("Theme.E." + ValueColorKeys[i], ValueBrushes[i]);
        return (brush as SolidColorBrush)?.Color ?? Colors[i];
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

        var gridBrush = FindBrush("Theme.E.radarGrid", GridBrush);
        var axisBrush = FindBrush("Theme.E.radarAxis", AxisBrush);
        var valueFill = FindBrush("Theme.E.radarFill", ValueFill);
        var valueStroke = FindBrush("Theme.E.radarStroke", ValueStroke);
        var labelBrush = FindBrush("Theme.E.radarLabel", LabelBrush);
        var max = FindDouble("Theme.EN.radarMax", 180);
        var valueFont = FindDouble("Theme.EN.radarValueFontSize", 15);
        var labelFont = FindDouble("Theme.EN.radarLabelFontSize", 10.5);
        var showValues = TryFindResource("Theme.EF.radarShowValues") is not false;

        var center = new Point(width / 2, height / 2);
        var radius = Math.Max(24, Math.Min(width, height) / 2 - 50);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // 透明底让整个雷达区域都能命中，便于在 Studio 里直接拖动。
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));

        // 三层网格（外圈略深）
        for (var ring = 1; ring <= 3; ring++)
        {
            var pen = new Pen(ring == 3 ? gridBrush : axisBrush, ring == 3 ? 1.1 : 0.8);
            pen.Freeze();
            drawingContext.DrawGeometry(null, pen, Polygon(center, radius * ring / 3.0));
        }

        for (var i = 0; i < 6; i++)
        {
            var pen = new Pen(axisBrush, 0.8);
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
                var ratio = Math.Clamp(values[i] / Math.Max(1, max), 0.03, 1.0);
                points[i] = PointOn(center, radius * ratio, i);
            }

            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(points[0], isFilled: true, isClosed: true);
                context.PolyLineTo(points[1..], isStroked: true, isSmoothJoin: true);
            }

            geometry.Freeze();
            var outline = new Pen(valueStroke, 1.8);
            outline.Freeze();
            drawingContext.DrawGeometry(valueFill, outline, geometry);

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

            var anchor = PointOn(center, radius + 14, i);
            var valueBrush = FindBrush("Theme.E." + ValueColorKeys[i], ValueBrushes[i]);
            var valueText = new FormattedText(value, CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, ValueTypeface, valueFont, valueBrush, dpi);
            var labelText = new FormattedText(Labels[i], CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, LabelTypeface, labelFont, labelBrush, dpi);

            var topHalf = anchor.Y < center.Y - 8;
            var valueY = topHalf ? anchor.Y - 36 : anchor.Y + 2;
            var labelY = topHalf ? anchor.Y - 15 : anchor.Y + 21;

            if (showValues)
            {
                var valueX = Math.Clamp(anchor.X - valueText.Width / 2, 2, width - valueText.Width - 2);
                drawingContext.DrawText(valueText, new Point(valueX, Math.Max(0, valueY)));
            }

            var labelX = Math.Clamp(anchor.X - labelText.Width / 2, 2, width - labelText.Width - 2);
            drawingContext.DrawText(labelText, new Point(labelX, Math.Min(height - labelText.Height, labelY)));
        }
    }

    private Brush FindBrush(string key, Brush fallback) =>
        TryFindResource(key) as Brush ?? fallback;

    private double FindDouble(string key, double fallback) =>
        TryFindResource(key) is double value ? value : fallback;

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
