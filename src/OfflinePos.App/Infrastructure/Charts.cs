using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace OfflinePos.App.Infrastructure;

/// <summary>One column of a chart: <see cref="A"/> is drawn as a bar, <see cref="B"/> as the line.</summary>
public sealed record ChartPoint(string Label, string Title, double A, double B, bool Highlight);

/// <summary>One slice of a donut chart.</summary>
public sealed record ChartSlice(string Name, double Value, Brush Brush)
{
    public string Percent { get; init; } = "";
    public string Amount { get; init; } = "";
}

internal static class ChartText
{
    private static readonly Typeface Ui = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface UiBold = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    public static FormattedText Make(Visual v, string text, double size, Brush brush, bool bold = false) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            bold ? UiBold : Ui, size, brush, VisualTreeHelper.GetDpi(v).PixelsPerDip);

    /// <summary>12,500 → "12.5k", 1,250,000 → "1.25M".</summary>
    public static string Compact(double v)
    {
        var a = Math.Abs(v);
        return a >= 1_000_000 ? (v / 1_000_000).ToString("0.##") + "M"
             : a >= 1_000 ? (v / 1_000).ToString("0.#") + "k"
             : v.ToString("0");
    }

    /// <summary>A round number at or above <paramref name="max"/> that splits into 4 nice steps.</summary>
    public static double NiceMax(double max)
    {
        if (max <= 0) return 4;
        var step = max / 4;
        var mag = Math.Pow(10, Math.Floor(Math.Log10(step)));
        var norm = step / mag;
        var nice = norm <= 1 ? 1 : norm <= 2 ? 2 : norm <= 2.5 ? 2.5 : norm <= 5 ? 5 : 10;
        return nice * mag * 4;
    }

    public static SolidColorBrush Brush(string hex)
    {
        var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        b.Freeze();
        return b;
    }
}

/// <summary>
/// Bar chart (sales) with a line (profit), horizontal gridlines with values, day labels and a hover card.
/// Drawn directly, so it stays fast on low-end laptops.
/// </summary>
public sealed class TrendChart : FrameworkElement
{
    public static readonly DependencyProperty PointsProperty = DependencyProperty.Register(nameof(Points), typeof(IList<ChartPoint>), typeof(TrendChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LabelEveryProperty = DependencyProperty.Register(nameof(LabelEvery), typeof(int), typeof(TrendChart),
        new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ShowLineProperty = DependencyProperty.Register(nameof(ShowLine), typeof(bool), typeof(TrendChart),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ALabelProperty = DependencyProperty.Register(nameof(ALabel), typeof(string), typeof(TrendChart), new PropertyMetadata("Sales"));
    public static readonly DependencyProperty BLabelProperty = DependencyProperty.Register(nameof(BLabel), typeof(string), typeof(TrendChart), new PropertyMetadata("Profit"));

    public IList<ChartPoint>? Points { get => (IList<ChartPoint>?)GetValue(PointsProperty); set => SetValue(PointsProperty, value); }
    public int LabelEvery { get => (int)GetValue(LabelEveryProperty); set => SetValue(LabelEveryProperty, value); }
    public bool ShowLine { get => (bool)GetValue(ShowLineProperty); set => SetValue(ShowLineProperty, value); }
    public string ALabel { get => (string)GetValue(ALabelProperty); set => SetValue(ALabelProperty, value); }
    public string BLabel { get => (string)GetValue(BLabelProperty); set => SetValue(BLabelProperty, value); }

    private static readonly Brush BarBrush = ChartText.Brush("#1D2939");
    private static readonly Brush BarHighlight = ChartText.Brush("#F5A524");
    private static readonly Brush BarHover = ChartText.Brush("#475467");
    private static readonly Brush LineBrush = ChartText.Brush("#12B76A");
    private static readonly Brush GridBrush = ChartText.Brush("#EAECF0");
    private static readonly Brush TextBrush = ChartText.Brush("#667085");
    private static readonly Brush StrongText = ChartText.Brush("#101828");
    private static readonly Brush HoverBand = ChartText.Brush("#F2F4F7");
    private static readonly Pen GridPen = Freeze(new Pen(GridBrush, 1) { DashStyle = new DashStyle(new double[] { 3, 3 }, 0) });
    private static readonly Pen LinePen = Freeze(new Pen(LineBrush, 2.5) { LineJoin = PenLineJoin.Round });
    private static readonly Pen CardPen = Freeze(new Pen(ChartText.Brush("#D0D5DD"), 1));

    private int _hover = -1;

    private static Pen Freeze(Pen p) { p.Freeze(); return p; }

    public TrendChart()
    {
        // Charts are drawn by hand in left-to-right coordinates; in Urdu the window's
        // right-to-left mirroring would otherwise flip the numbers and labels.
        FlowDirection = FlowDirection.LeftToRight;
        MinHeight = 180;
        Cursor = Cursors.Hand;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var idx = IndexAt(e.GetPosition(this).X);
        if (idx != _hover) { _hover = idx; InvalidateVisual(); }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _hover = -1;
        InvalidateVisual();
    }

    private const double Left = 46, Right = 8, Top = 12, Bottom = 28;

    private int IndexAt(double x)
    {
        var pts = Points;
        if (pts == null || pts.Count == 0) return -1;
        var slot = (ActualWidth - Left - Right) / pts.Count;
        var i = (int)Math.Floor((x - Left) / slot);
        return i >= 0 && i < pts.Count ? i : -1;
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight)); // hit-testing
        var pts = Points;
        if (pts == null || pts.Count == 0 || ActualWidth < 100) return;
        double w = ActualWidth - Left - Right, h = ActualHeight - Top - Bottom;
        var max = ChartText.NiceMax(pts.Max(p => Math.Max(p.A, ShowLine ? p.B : 0)));
        double Y(double v) => Top + h - Math.Max(0, v) / max * h;

        // Gridlines and values
        for (int g = 0; g <= 4; g++)
        {
            var v = max / 4 * g;
            var y = Math.Round(Y(v)) + 0.5;
            dc.DrawLine(g == 0 ? new Pen(GridBrush, 1) : GridPen, new Point(Left, y), new Point(Left + w, y));
            var t = ChartText.Make(this, ChartText.Compact(v), 11, TextBrush);
            dc.DrawText(t, new Point(Left - 8 - t.Width, y - t.Height / 2));
        }

        var slot = w / pts.Count;
        var barW = Math.Clamp(slot * 0.56, 3, 30);
        if (_hover >= 0 && _hover < pts.Count)
            dc.DrawRoundedRectangle(HoverBand, null, new Rect(Left + slot * _hover + 1, Top, slot - 2, h), 6, 6);

        for (int i = 0; i < pts.Count; i++)
        {
            var p = pts[i];
            var x = Left + slot * i + (slot - barW) / 2;
            var top = Y(p.A);
            var height = Top + h - top;
            var brush = p.Highlight ? BarHighlight : i == _hover ? BarHover : BarBrush;
            if (height >= 1)
            {
                var r = Math.Min(5, barW / 2);
                dc.DrawRoundedRectangle(brush, null, new Rect(x, top, barW, height), r, r);
                if (height > r) dc.DrawRectangle(brush, null, new Rect(x, top + height - r, barW, r)); // square bottom
            }
            var every = Math.Max(1, LabelEvery);
            var showLabel = every == 1 || i == pts.Count - 1 || (i % every == 0 && pts.Count - 1 - i >= every / 2.0);
            if (showLabel)
            {
                var lt = ChartText.Make(this, p.Label, 11, p.Highlight ? StrongText : TextBrush, p.Highlight);
                dc.DrawText(lt, new Point(Left + slot * i + slot / 2 - lt.Width / 2, Top + h + 8));
            }
        }

        if (ShowLine && pts.Count > 1)
        {
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                for (int i = 0; i < pts.Count; i++)
                {
                    var pt = new Point(Left + slot * i + slot / 2, Y(pts[i].B));
                    if (i == 0) g.BeginFigure(pt, false, false); else g.LineTo(pt, true, true);
                }
            }
            geo.Freeze();
            dc.DrawGeometry(null, LinePen, geo);
            if (pts.Count <= 14 || _hover >= 0)
                for (int i = 0; i < pts.Count; i++)
                {
                    if (pts.Count > 14 && i != _hover) continue;
                    var c = new Point(Left + slot * i + slot / 2, Y(pts[i].B));
                    dc.DrawEllipse(Brushes.White, LinePen, c, 3.5, 3.5);
                }
        }

        // Hover card
        if (_hover >= 0 && _hover < pts.Count)
        {
            var p = pts[_hover];
            var title = ChartText.Make(this, p.Title, 12, StrongText, true);
            var l1 = ChartText.Make(this, $"{Loc.T(ALabel)}  {p.A:N0}", 12, TextBrush);
            var l2 = ChartText.Make(this, $"{Loc.T(BLabel)}  {p.B:N0}", 12, LineBrush);
            var cw = Math.Max(title.Width, Math.Max(l1.Width, ShowLine ? l2.Width : 0)) + 24;
            var ch = 14 + title.Height + 4 + l1.Height + (ShowLine ? l2.Height + 2 : 0) + 10;
            var cx = Left + slot * _hover + slot / 2 + 12;
            if (cx + cw > ActualWidth) cx = Left + slot * _hover + slot / 2 - 12 - cw;
            var cy = Top + 4;
            dc.DrawRoundedRectangle(Brushes.White, CardPen, new Rect(cx, cy, cw, ch), 8, 8);
            var y = cy + 10;
            dc.DrawText(title, new Point(cx + 12, y)); y += title.Height + 4;
            dc.DrawText(l1, new Point(cx + 12, y)); y += l1.Height + 2;
            if (ShowLine) dc.DrawText(l2, new Point(cx + 12, y));
        }
    }
}

/// <summary>Donut chart with the total in the middle.</summary>
public sealed class DonutChart : FrameworkElement
{
    public static readonly DependencyProperty SlicesProperty = DependencyProperty.Register(nameof(Slices), typeof(IList<ChartSlice>), typeof(DonutChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CenterTitleProperty = DependencyProperty.Register(nameof(CenterTitle), typeof(string), typeof(DonutChart),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty CenterValueProperty = DependencyProperty.Register(nameof(CenterValue), typeof(string), typeof(DonutChart),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public IList<ChartSlice>? Slices { get => (IList<ChartSlice>?)GetValue(SlicesProperty); set => SetValue(SlicesProperty, value); }
    public string CenterTitle { get => (string)GetValue(CenterTitleProperty); set => SetValue(CenterTitleProperty, value); }
    public string CenterValue { get => (string)GetValue(CenterValueProperty); set => SetValue(CenterValueProperty, value); }

    private static readonly Brush Empty = ChartText.Brush("#EAECF0");

    public DonutChart() => FlowDirection = FlowDirection.LeftToRight; // never mirrored, see TrendChart

    protected override void OnRender(DrawingContext dc)
    {
        var size = Math.Min(ActualWidth, ActualHeight);
        if (size < 40) return;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        const double thickness = 20;
        var r = size / 2 - thickness / 2 - 2;
        var slices = Slices?.Where(s => s.Value > 0).ToList() ?? new();
        var total = slices.Sum(s => s.Value);
        if (total <= 0)
            dc.DrawEllipse(null, new Pen(Empty, thickness), center, r, r);
        else
        {
            double angle = -90;
            foreach (var s in slices)
            {
                var sweep = s.Value / total * 360;
                var gap = slices.Count > 1 ? Math.Min(1.6, sweep / 3) : 0;
                DrawArc(dc, center, r, angle + gap / 2, Math.Max(0.1, sweep - gap), new Pen(s.Brush, thickness));
                angle += sweep;
            }
        }
        var title = ChartText.Make(this, CenterTitle, 11, ChartText.Brush("#667085"));
        var value = ChartText.Make(this, CenterValue, 17, ChartText.Brush("#101828"), true);
        dc.DrawText(value, new Point(center.X - value.Width / 2, center.Y - value.Height / 2 + 6));
        dc.DrawText(title, new Point(center.X - title.Width / 2, center.Y - value.Height / 2 - title.Height + 6));
    }

    private static void DrawArc(DrawingContext dc, Point c, double r, double startDeg, double sweepDeg, Pen pen)
    {
        if (sweepDeg >= 359.9) { dc.DrawEllipse(null, pen, c, r, r); return; }
        Point P(double deg) => new(c.X + r * Math.Cos(deg * Math.PI / 180), c.Y + r * Math.Sin(deg * Math.PI / 180));
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            g.BeginFigure(P(startDeg), false, false);
            g.ArcTo(P(startDeg + sweepDeg), new Size(r, r), 0, sweepDeg > 180, SweepDirection.Clockwise, true, false);
        }
        geo.Freeze();
        dc.DrawGeometry(null, pen, geo);
    }
}
