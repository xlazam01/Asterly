using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Planner.Core;

namespace Planner.App.Controls;

/// <summary>A clamp that never throws: in a plot narrower than its label the label sits at the low end.</summary>
internal static class ChartMath
{
    public static double Clamp(double value, double min, double max) => Math.Max(min, Math.Min(max, value));
}

/// <summary>Brushes of the current theme by name, so the drawings follow Basic, Pro, day and night alike.</summary>
internal static class ThemeBrush
{
    public static IBrush Get(Control control, string key) =>
        control.TryFindResource(key, control.ActualThemeVariant, out var found) && found is IBrush brush ? brush : Brushes.Gray;

    /// <summary>Opacity of a twilight stage: the brighter the sky, the stronger the shade, fading into the dark of the night.</summary>
    public static double TwilightOpacity(string name) => name switch
    {
        "Civil twilight" => 0.32,
        "Nautical twilight" => 0.20,
        _ => 0.10,
    };

    public static FormattedText Text(Control control, string text, double size, IBrush brush) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face(control), size, brush);

    /// <summary>The interface font the control inherits, so chart labels are set in the same face as the text around them.</summary>
    public static Typeface Face(Control control) => new(control.GetValue(Avalonia.Controls.Documents.TextElement.FontFamilyProperty));
}

/// <summary>
/// The compact Night strip: one bar from dusk to dawn with the Usable windows filled, a second thin bar for the stretches
/// the Moon blocks, and a dashed line at the meridian. It only draws what the <see cref="PickTimeline"/> says; the same
/// facts are written out in its caption.
/// </summary>
public sealed class TimelineStrip : Control
{
    public static readonly StyledProperty<PickTimeline?> TimelineProperty =
        AvaloniaProperty.Register<TimelineStrip, PickTimeline?>(nameof(Timeline));

    static TimelineStrip() => AffectsRender<TimelineStrip>(TimelineProperty);

    public TimelineStrip() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public PickTimeline? Timeline { get => GetValue(TimelineProperty); set => SetValue(TimelineProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width, 62);

    public override void Render(DrawingContext context)
    {
        if (Timeline is not { } timeline)
            return;

        var grid = ThemeBrush.Get(this, "AsterlyGridBrush");
        var usable = ThemeBrush.Get(this, "AsterlyUsableBrush");
        var blocked = ThemeBrush.Get(this, "AsterlyBlockedBrush");
        var dim = ThemeBrush.Get(this, "AsterlyDimBrush");
        var line = ThemeBrush.Get(this, "AsterlyLineBrush");
        var outline = new Pen(grid, 1);
        var width = Bounds.Width;

        var night = new Rect(0, 4, width, 22);
        var twilightBrush = ThemeBrush.Get(this, "AsterlyTwilightBrush");
        foreach (var band in timeline.Twilight)
            using (context.PushOpacity(ThemeBrush.TwilightOpacity(band.Name)))
                context.DrawRectangle(twilightBrush, null, new Rect(band.From * width, 4, Math.Max(1, (band.To - band.From) * width), 22));
        context.DrawRectangle(null, outline, night);
        foreach (var band in timeline.Bands.Where(b => b.Kind == BandKind.Usable))
            context.DrawRectangle(usable, null, new Rect(band.From * width, 4, Math.Max(1, (band.To - band.From) * width), 22));

        // The Moon row sits below the Night bar: outlined with a dashed edge, so it differs by place and pattern, not hue.
        var moonRow = new Rect(0, 30, width, 8);
        context.DrawRectangle(null, new Pen(grid, 1), moonRow);
        var dashed = new Pen(blocked, 2, new DashStyle(new double[] { 3, 2 }, 0));
        foreach (var band in timeline.Bands.Where(b => b.Kind == BandKind.MoonBlocked))
            context.DrawRectangle(blocked, dashed, new Rect(band.From * width, 30, Math.Max(1, (band.To - band.From) * width), 8));

        var meridian = new Pen(line, 2, new DashStyle(new double[] { 2, 2 }, 0));
        foreach (var mark in timeline.Marks)
            context.DrawLine(meridian, new Point(mark.At * width, 0), new Point(mark.At * width, 42));
        // #261: the flip line is named under the strip, between sunset and sunrise, instead of in a caption.
        foreach (var mark in timeline.Marks.Where(m => m.Text != "Now"))
        {
            var name = ThemeBrush.Text(this, mark.Text, 11, line);
            context.DrawText(name, new Point(ChartMath.Clamp(mark.At * width - name.Width / 2, 50, width - name.Width - 50), 44));
        }

        var start = ThemeBrush.Text(this, timeline.StartLabel, 11, dim);
        var end = ThemeBrush.Text(this, timeline.EndLabel, 11, dim);
        context.DrawText(start, new Point(0, 44));
        context.DrawText(end, new Point(width - end.Width, 44));
    }
}

/// <summary>
/// The Pro chart: the target's altitude against time, with the Usable time shaded under the target's line only, the Moon as a
/// yellow line with a translucent shade below it, and the horizon (or the minimum altitude) as a grey translucent shade, each
/// labelled on the chart. Drawn from the <see cref="PickTimeline"/> only.
/// </summary>
public sealed class AltitudeChart : Control
{
    private const double MaxAltitude = 90.0;
    private const double CompassHeight = 16, CompassGap = 4;
    private const double Left = 36, Right = 8, Top = 8 + CompassHeight + CompassGap, Bottom = 22;
    private static readonly string[] Sectors = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };

    public static readonly StyledProperty<PickTimeline?> TimelineProperty =
        AvaloniaProperty.Register<AltitudeChart, PickTimeline?>(nameof(Timeline));

    public static readonly StyledProperty<bool> ShowMoonProperty = AvaloniaProperty.Register<AltitudeChart, bool>(nameof(ShowMoon), true);

    static AltitudeChart() => AffectsRender<AltitudeChart>(TimelineProperty, ShowMoonProperty);

    /// <summary>Whether the Moon line, its shade and its caption are drawn; hiding it keeps a crowded chart readable.</summary>
    public bool ShowMoon { get => GetValue(ShowMoonProperty); set => SetValue(ShowMoonProperty, value); }

    public AltitudeChart() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public PickTimeline? Timeline { get => GetValue(TimelineProperty); set => SetValue(TimelineProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width, 230 + CompassHeight + CompassGap);

    /// <summary>The rectangle of the plot inside a control of the given size, in the control's own coordinates.</summary>
    public static Rect PlotArea(Size size) =>
        new(Left, Top, Math.Max(10, size.Width - Left - Right), Math.Max(10, size.Height - Top - Bottom));

    /// <summary>The y position in the control for an altitude in degrees (clamped to 0 to 90).</summary>
    public static double YOf(Rect plot, double altitude) => plot.Bottom - Math.Clamp(altitude, 0, MaxAltitude) / MaxAltitude * plot.Height;

    /// <summary>The altitude of a series at a fraction of the Night, interpolated between its samples.</summary>
    public static double ValueAt(IReadOnlyList<ChartPoint> points, double fraction)
    {
        if (points.Count == 0)
            return 0;
        if (fraction <= points[0].X)
            return points[0].Y;
        for (var i = 1; i < points.Count; i++)
            if (fraction <= points[i].X)
            {
                var span = points[i].X - points[i - 1].X;
                var t = span <= 0 ? 1 : (fraction - points[i - 1].X) / span;
                return points[i - 1].Y + (points[i].Y - points[i - 1].Y) * t;
            }

        return points[^1].Y;
    }

    public override void Render(DrawingContext context)
    {
        if (Timeline is not { } timeline)
            return;

        // Grey-scale text: sub-pixel text over a translucent shade shows blue and green fringes, which night mode must not have.
        using var textMode = context.PushRenderOptions(new RenderOptions { TextRenderingMode = TextRenderingMode.Antialias });

        var chart = timeline.Chart;
        var grid = ThemeBrush.Get(this, "AsterlyGridBrush");
        var usable = ThemeBrush.Get(this, "AsterlyUsableBrush");
        var dim = ThemeBrush.Get(this, "AsterlyDimBrush");
        var line = ThemeBrush.Get(this, "AsterlyLineBrush");
        var moonBrush = ThemeBrush.Get(this, "AsterlyMoonBrush");
        var horizonBrush = ThemeBrush.Get(this, "AsterlyHorizonBrush");

        var plot = PlotArea(Bounds.Size);
        double X(double fraction) => plot.X + fraction * plot.Width;
        double Y(double altitude) => YOf(plot, altitude);

        // Shades first, so lines and text stay on top. Each is a translucent area from the bottom up to a line.
        var twilightBrush = ThemeBrush.Get(this, "AsterlyTwilightBrush");
        foreach (var band in timeline.Twilight)
            using (context.PushOpacity(ThemeBrush.TwilightOpacity(band.Name)))
                context.DrawRectangle(twilightBrush, null, new Rect(X(band.From), plot.Y, Math.Max(1, X(band.To) - X(band.From)), plot.Height));
        using (context.PushOpacity(0.30))
            context.DrawGeometry(horizonBrush, null, Area(chart.Horizon ?? chart.Limit, 0, 1, X, Y, plot));
        if (ShowMoon)
            using (context.PushOpacity(0.28))
                context.DrawGeometry(moonBrush, null, Area(chart.Moon, 0, 1, X, Y, plot));
        using (context.PushOpacity(0.38))
            foreach (var band in timeline.Bands.Where(b => b.Kind == BandKind.Usable))
                context.DrawGeometry(usable, null, Area(chart.Target, band.From, band.To, X, Y, plot));

        var gridPen = new Pen(grid, 1);
        foreach (var altitude in new[] { 0, 30, 60, 90 })
        {
            context.DrawLine(gridPen, new Point(plot.X, Y(altitude)), new Point(plot.Right, Y(altitude)));
            var label = ThemeBrush.Text(this, altitude.ToString(CultureInfo.InvariantCulture), 11, dim);
            context.DrawText(label, new Point(plot.X - label.Width - 4, Y(altitude) - label.Height / 2));
        }

        context.DrawRectangle(null, gridPen, plot);

        var markNames = new List<Rect>();
        foreach (var mark in timeline.Marks)
        {
            context.DrawLine(new Pen(line, mark.Text == "Now" ? 2 : 1, new DashStyle(new double[] { 2, 3 }, 0)), new Point(X(mark.At), plot.Y), new Point(X(mark.At), plot.Bottom));
            // "Now" and the flip (#261) are named at the top of their lines.
            var name = ThemeBrush.Text(this, mark.Text, 11, line);
            var at = new Point(Math.Min(X(mark.At) + 3, plot.Right - name.Width), plot.Y + 2);
            context.DrawText(name, at);
            markNames.Add(new Rect(at, new Size(name.Width, name.Height)));
        }

        // An hour tick under the plot at every local hour; the hour is written on every third.
        foreach (var tick in timeline.Ticks ?? Array.Empty<AxisTick>())
        {
            context.DrawLine(gridPen, new Point(X(tick.At), plot.Bottom), new Point(X(tick.At), plot.Bottom + (tick.Label is null ? 3 : 6)));
            if (tick.Label is { } hour && X(tick.At) - plot.X > 40 && plot.Right - X(tick.At) > 40)
            {
                var text = ThemeBrush.Text(this, hour, 11, dim);
                context.DrawText(text, new Point(X(tick.At) - text.Width / 2, plot.Bottom + 6));
            }
        }

        // The real horizon in the target's direction is the solid line; the limit in effect (#252), the Horizon raised to the floor
        // or the flat minimum altitude, is dotted above it.
        if (chart.Horizon is { Count: > 0 } realHorizon)
            Draw(context, realHorizon, new Pen(horizonBrush, 1.5), X, Y);
        Draw(context, chart.Limit, new Pen(horizonBrush, 1.5, new DashStyle(new double[] { 1, 3 }, 0), PenLineCap.Round), X, Y);

        if (ShowMoon)
            Draw(context, chart.Moon, new Pen(moonBrush, 2), X, Y);
        Draw(context, chart.Target, new Pen(line, 3), X, Y);

        // The highest point: a dot on the line with its altitude and the side of the sky, which answers north or south at once.
        if (chart.Transit is { } transit)
        {
            var spot = new Point(X(transit.At), Y(transit.AltitudeDeg));
            context.DrawEllipse(line, null, spot, 5, 5);
            // #261: the thick line is named by its target in the transit label, as the Moon and the limit are named on theirs.
            var text = ThemeBrush.Text(this, chart.TargetLabel is { } named ? $"{named} · {transit.Label}" : transit.Label, 11, line);
            // #282: a transit high in the sky puts its label beside the flip's name at the top; it then steps down until it is clear.
            var place = new Rect(ChartMath.Clamp(spot.X - text.Width / 2, plot.X + 2, plot.Right - text.Width - 2), spot.Y + 9, text.Width, text.Height);
            for (var step = 0; step < 4 && markNames.Any(r => r.Inflate(2).Intersects(place)); step++)
                place = place.Translate(new Vector(0, text.Height + 2));
            context.DrawText(text, place.TopLeft);
        }
        else if (chart.TargetLabel is { } targetName && chart.Target.Count > 0)
        {
            // Without a transit in the night, the name sits under the line's highest point.
            var peak = chart.Target.MaxBy(p => p.Y)!;
            var name = ThemeBrush.Text(this, targetName, 11, line);
            context.DrawText(name, new Point(ChartMath.Clamp(X(peak.X) - name.Width / 2, plot.X + 2, plot.Right - name.Width - 2),
                Math.Min(plot.Bottom - name.Height - 2, Y(peak.Y) + 9)));
        }

        // Captions on the chart, each in the colour of the thing it names, placed just above its line.
        Caption(context, chart.HorizonLabel, horizonBrush, chart.Limit, plot, X, Y, Placement.RightUnder);
        if (ShowMoon)
            Caption(context, chart.MoonLabel, moonBrush, chart.Moon, plot, X, Y, Placement.AbovePeak);

        DrawCompass(context, chart.Azimuth, plot, grid, dim, line, X);

        var start = ThemeBrush.Text(this, timeline.StartLabel, 11, dim);
        var end = ThemeBrush.Text(this, timeline.EndLabel, 11, dim);
        context.DrawText(start, new Point(plot.X, plot.Bottom + 4));
        context.DrawText(end, new Point(plot.Right - end.Width, plot.Bottom + 4));
    }

    /// <summary>The compass sector (0 north, 2 east, 4 south, 6 west) a bearing in degrees falls in.</summary>
    public static int SectorOf(double azimuthDeg) => (int)Math.Floor(((azimuthDeg % 360 + 360) % 360 + 22.5) / 45.0) % 8;

    /// <summary>
    /// A bar above the plot that names the direction the target is in over time: N, NE, E and so on, one block per stretch of
    /// the night spent in that direction, so east, south and west can be read straight off the time axis.
    /// </summary>
    private void DrawCompass(
        DrawingContext context, IReadOnlyList<ChartPoint> azimuth, Rect plot, IBrush grid, IBrush dim, IBrush line, Func<double, double> x)
    {
        if (azimuth.Count < 2)
            return;

        var bar = new Rect(plot.X, plot.Y - CompassGap - CompassHeight, plot.Width, CompassHeight);
        var edge = new Pen(grid, 1);
        // Each sample holds its direction up to the next one; neighbours in the same sector merge into one block.
        var from = azimuth[0].X;
        var sector = SectorOf(azimuth[0].Y);
        for (var i = 1; i <= azimuth.Count; i++)
        {
            var end = i == azimuth.Count ? azimuth[^1].X : azimuth[i].X;
            if (i < azimuth.Count && SectorOf(azimuth[i].Y) == sector)
                continue;

            var block = new Rect(x(from), bar.Y, Math.Max(1, x(end) - x(from)), bar.Height);
            using (context.PushOpacity(sector % 2 == 0 ? 0.28 : 0.14))
                context.DrawRectangle(grid, null, block);
            context.DrawLine(edge, new Point(block.X, bar.Y), new Point(block.X, bar.Bottom));
            var label = ThemeBrush.Text(this, Sectors[sector], 11, sector % 2 == 0 ? line : dim);
            if (block.Width >= label.Width + 6)
                context.DrawText(label, new Point(block.X + (block.Width - label.Width) / 2, bar.Y + (bar.Height - label.Height) / 2));

            if (i < azimuth.Count)
            {
                from = azimuth[i].X;
                sector = SectorOf(azimuth[i].Y);
            }
        }

        context.DrawRectangle(null, edge, bar);
    }

    /// <summary>The area between the bottom of the plot and a series, from one fraction of the Night to another.</summary>
    private static StreamGeometry Area(
        IReadOnlyList<ChartPoint> series, double from, double to, Func<double, double> x, Func<double, double> y, Rect plot)
    {
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        var inside = series.Where(p => p.X > from && p.X < to).ToList();
        context.BeginFigure(new Point(x(from), plot.Bottom), isFilled: true);
        context.LineTo(new Point(x(from), y(ValueAt(series, from))));
        foreach (var point in inside)
            context.LineTo(new Point(x(point.X), y(point.Y)));
        context.LineTo(new Point(x(to), y(ValueAt(series, to))));
        context.LineTo(new Point(x(to), plot.Bottom));
        context.EndFigure(isClosed: true);
        return geometry;
    }

    private enum Placement { AbovePeak, RightUnder }

    private static double Within(double value, double min, double max) => Math.Max(min, Math.Min(max, value));

    private void Caption(
        DrawingContext context, string text, IBrush brush, IReadOnlyList<ChartPoint> series, Rect plot,
        Func<double, double> x, Func<double, double> y, Placement placement)
    {
        if (series.Count == 0 || string.IsNullOrEmpty(text))
            return;

        var label = ThemeBrush.Text(this, text, 11, brush);
        double left, top;
        if (placement == Placement.AbovePeak)
        {
            // Just above the line at its highest point.
            var peak = series.MaxBy(p => p.Y)!;
            left = x(peak.X) - label.Width / 2;
            top = y(peak.Y) - label.Height - 3;
        }
        else
        {
            // Inside the shade, at the right end just under the line it belongs to.
            left = plot.Right - label.Width - 4;
            top = y(series[^1].Y) + 3;
        }

        context.DrawText(label, new Point(
            Within(left, plot.X + 2, plot.Right - label.Width - 2),
            Within(top, plot.Y + 1, plot.Bottom - label.Height - 1)));
    }
    private static void Draw(DrawingContext context, IReadOnlyList<ChartPoint> points, Pen pen, Func<double, double> x, Func<double, double> y)
    {
        for (var i = 1; i < points.Count; i++)
            context.DrawLine(pen, new Point(x(points[i - 1].X), y(points[i - 1].Y)), new Point(x(points[i].X), y(points[i].Y)));
    }
}

/// <summary>
/// The skyline panel (Pro): altitude against compass bearing. The target's track runs through the night from a hollow dot (the start
/// of the axis) to a square (the end) and is thicker where it is Usable; the grey mask is the horizon or minimum altitude at the
/// bearings the target passes. It shows what a horizon file does to the target: where the track dips into the mask, the target is lost.
/// The bearing axis is centred on where the target goes, so a track that crosses north or turns back on itself is drawn in one piece
/// instead of being cut at the edges.
/// </summary>
public sealed class SkylineChart : Control
{
    private const double Left = 36, Right = 8, Top = 8, Bottom = 22;
    private static readonly string[] Names = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };

    public static readonly StyledProperty<PickTimeline?> TimelineProperty =
        AvaloniaProperty.Register<SkylineChart, PickTimeline?>(nameof(Timeline));

    static SkylineChart() => AffectsRender<SkylineChart>(TimelineProperty);

    public SkylineChart() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public PickTimeline? Timeline { get => GetValue(TimelineProperty); set => SetValue(TimelineProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width, 230);

    /// <summary>The plot rectangle inside a control of the given size (the same left and right margins as the altitude chart, so the two line up).</summary>
    public static Rect PlotArea(Size size) => new(Left, Top, Math.Max(10, size.Width - Left - Right), Math.Max(10, size.Height - Top - Bottom));

    /// <summary>The bearing (0 to 360) in the middle of the axis: the circular mean of the track's bearings, so the track does not cross the axis edge.</summary>
    public static double CentreOf(IReadOnlyList<ChartPoint> azimuth)
    {
        if (azimuth.Count == 0)
            return 180.0;

        double sin = 0, cos = 0;
        foreach (var point in azimuth)
        {
            sin += Math.Sin(point.Y * Math.PI / 180.0);
            cos += Math.Cos(point.Y * Math.PI / 180.0);
        }

        var mean = Math.Atan2(sin, cos) * 180.0 / Math.PI;
        return (mean % 360 + 360) % 360;
    }

    /// <summary>Where a bearing falls on the axis as a fraction (0 to 1), with <paramref name="centre"/> in the middle.</summary>
    public static double FractionOf(double bearing, double centre) => (((bearing - centre + 180.0) % 360.0) + 360.0) % 360.0 / 360.0;

    public override void Render(DrawingContext context)
    {
        if (Timeline is not { } timeline || timeline.Chart.Azimuth.Count < 2)
            return;

        using var textMode = context.PushRenderOptions(new RenderOptions { TextRenderingMode = TextRenderingMode.Antialias });
        var chart = timeline.Chart;
        var grid = ThemeBrush.Get(this, "AsterlyGridBrush");
        var dim = ThemeBrush.Get(this, "AsterlyDimBrush");
        var line = ThemeBrush.Get(this, "AsterlyLineBrush");
        var usable = ThemeBrush.Get(this, "AsterlyUsableBrush");
        var horizonBrush = ThemeBrush.Get(this, "AsterlyHorizonBrush");

        var plot = PlotArea(Bounds.Size);
        var centre = CentreOf(chart.Azimuth);
        double X(double bearing) => plot.X + FractionOf(bearing, centre) * plot.Width;
        double Y(double altitude) => AltitudeChart.YOf(plot, altitude);

        var gridPen = new Pen(grid, 1);
        for (var i = 0; i < 8; i++)
        {
            var x = X(i * 45.0);
            context.DrawLine(gridPen, new Point(x, plot.Y), new Point(x, plot.Bottom));
            var label = ThemeBrush.Text(this, Names[i], 11, i % 2 == 0 ? line : dim);
            context.DrawText(label, new Point(ChartMath.Clamp(x - label.Width / 2, plot.X, plot.Right - label.Width), plot.Bottom + 4));
        }

        foreach (var altitude in new[] { 0, 30, 60, 90 })
        {
            context.DrawLine(gridPen, new Point(plot.X, Y(altitude)), new Point(plot.Right, Y(altitude)));
            var label = ThemeBrush.Text(this, altitude.ToString(CultureInfo.InvariantCulture), 11, dim);
            context.DrawText(label, new Point(plot.X - label.Width - 4, Y(altitude) - label.Height / 2));
        }

        context.DrawRectangle(null, gridPen, plot);

        var az = chart.Azimuth;
        var alt = chart.Target;
        var limit = chart.Horizon ?? chart.Limit;
        // With the axis centred on the track no step crosses the edge; a step that still jumps by more than half the axis is not drawn.
        bool Joined(int i) => Math.Abs(X(az[i].Y) - X(az[i - 1].Y)) < plot.Width / 2;

        using (context.PushOpacity(0.30))
            for (var i = 1; i < az.Count && i < limit.Count; i++)
                if (Joined(i))
                {
                    var mask = new StreamGeometry();
                    using (var g = mask.Open())
                    {
                        g.BeginFigure(new Point(X(az[i - 1].Y), plot.Bottom), true);
                        g.LineTo(new Point(X(az[i - 1].Y), Y(limit[i - 1].Y)));
                        g.LineTo(new Point(X(az[i].Y), Y(limit[i].Y)));
                        g.LineTo(new Point(X(az[i].Y), plot.Bottom));
                        g.EndFigure(true);
                    }

                    context.DrawGeometry(horizonBrush, null, mask);
                }

        // The horizon's edge as a solid line, the limit in effect dotted above it.
        var edge = new Pen(horizonBrush, 1.5);
        var dotted = new Pen(horizonBrush, 1.5, new DashStyle(new double[] { 1, 3 }, 0), PenLineCap.Round);
        for (var i = 1; i < az.Count && i < limit.Count && i < chart.Limit.Count; i++)
            if (Joined(i))
            {
                context.DrawLine(edge, new Point(X(az[i - 1].Y), Y(limit[i - 1].Y)), new Point(X(az[i].Y), Y(limit[i].Y)));
                context.DrawLine(dotted, new Point(X(az[i - 1].Y), Y(chart.Limit[i - 1].Y)), new Point(X(az[i].Y), Y(chart.Limit[i].Y)));
            }

        bool IsUsable(double at) => timeline.Bands.Any(b => b.Kind == BandKind.Usable && at >= b.From && at <= b.To);
        var thin = new Pen(line, 2);
        var thick = new Pen(usable, 7);
        for (var i = 1; i < az.Count && i < alt.Count; i++)
        {
            if (!Joined(i))
                continue;

            var from = new Point(X(az[i - 1].Y), Y(alt[i - 1].Y));
            var to = new Point(X(az[i].Y), Y(alt[i].Y));
            if (IsUsable(az[i].X))
                context.DrawLine(thick, from, to);
            context.DrawLine(thin, from, to);
        }

        // Where the track starts and ends, and its highest point.
        var first = new Point(X(az[0].Y), Y(alt[0].Y));
        var last = new Point(X(az[^1].Y), Y(alt[^1].Y));
        context.DrawEllipse(null, new Pen(line, 2), first, 5, 5);
        context.DrawRectangle(null, new Pen(line, 2), new Rect(last.X - 5, last.Y - 5, 10, 10));
        var startText = ThemeBrush.Text(this, timeline.StartLabel, 11, dim);
        var endText = ThemeBrush.Text(this, timeline.EndLabel, 11, dim);
        context.DrawText(startText, new Point(ChartMath.Clamp(first.X - startText.Width / 2, plot.X, plot.Right - startText.Width), Math.Min(first.Y + 8, plot.Bottom - 14)));
        context.DrawText(endText, new Point(ChartMath.Clamp(last.X - endText.Width / 2, plot.X, plot.Right - endText.Width), Math.Min(last.Y + 8, plot.Bottom - 14)));
        if (chart.Transit is { } transit)
        {
            var index = Enumerable.Range(0, alt.Count).MinBy(i => Math.Abs(alt[i].X - transit.At));
            var spot = new Point(X(az[index].Y), Y(transit.AltitudeDeg));
            context.DrawEllipse(line, null, spot, 5, 5);
            var text = ThemeBrush.Text(this, transit.Label, 11, line);
            context.DrawText(text, new Point(ChartMath.Clamp(spot.X - text.Width / 2, plot.X + 2, plot.Right - text.Width - 2), spot.Y - 20));
        }
    }
}