using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Planner.Core;

namespace Planner.App.Controls;

/// <summary>
/// Tonight's sky map on Sky and Moon (#203, #204): azimuth across (N, E, S, W, N) and altitude up to 90°, the Site's horizon as
/// opaque terrain over the paths, the Moon's path wide and translucent, the selected target's thin with an outline, the whole hours
/// as dots, a dotted line where the two come closest with its angle and time, and the Moon's rise, set and horizon crossings as marks
/// on the terrain's edge; without a horizon file the flat minimum is a dashed line. Width, outline and dots tell the paths apart, so hue is never the only carrier (ADR 0005).
/// The Site's Stellarium photo (#224), when it has one, fills the terrain under the horizon line, the same photo and mapping as on Site.
/// </summary>
public sealed class SkyMapChart : LandscapeControl
{
    public static readonly StyledProperty<SkyMap?> MapProperty = AvaloniaProperty.Register<SkyMapChart, SkyMap?>(nameof(Map));

    static SkyMapChart()
    {
        AffectsRender<SkyMapChart>(MapProperty);
        StripTopProperty.OverrideDefaultValue<SkyMapChart>(90);
    }

    public SkyMap? Map { get => GetValue(MapProperty); set => SetValue(MapProperty, value); }

    private const double Left = 30, Bottom = 18, Top = 6;

    // A degree of altitude as tall as a degree of azimuth is wide (owner, 2026-11-01), so the horizon photo keeps its shape.
    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 640 : availableSize.Width;
        return new(width, Math.Max(280, (width - Left) * StripTop / 360 + Top + Bottom));
    }

    public override void Render(DrawingContext context)
    {
        if (Map is not { } map)
            return;

        // Grey-scale text: sub-pixel labels over the photo show blue and green fringes, which night mode must not have.
        using var textMode = context.PushRenderOptions(new RenderOptions { TextRenderingMode = TextRenderingMode.Antialias });
        var width = Bounds.Width - Left;
        var height = Bounds.Height - Bottom - Top;
        Point At(ChartPoint p) => new(Left + width * p.X, Top + height * (1 - ChartMath.Clamp(p.Y, 0, 1)));
        Point AtMark(SkyMapMark m) => At(new ChartPoint(m.X, m.Y));

        var dim = ThemeBrush.Get(this, "AsterlyDimBrush");
        var grid = new Pen(ThemeBrush.Get(this, "AsterlyGridBrush"), 1);
        context.DrawRectangle(ThemeBrush.Get(this, "AsterlyTrackBrush"), null, new Rect(Left, Top, width, height), 3, 3);
        foreach (var altitude in new[] { 30, 60 })
        {
            var y = Top + height * (1 - altitude / 90.0);
            context.DrawLine(grid, new Point(Left, y), new Point(Left + width, y));
            context.DrawText(ThemeBrush.Text(this, $"{altitude}°", 10, dim), new Point(2, y - 7));
        }
        foreach (var (at, text) in new[] { (0.0, "N"), (0.25, "E"), (0.5, "S"), (0.75, "W"), (1.0, "N") })
        {
            var x = Left + width * at;
            context.DrawLine(grid, new Point(x, Top), new Point(x, Top + height));
            var label = ThemeBrush.Text(this, text, 11, dim);
            context.DrawText(label, new Point(ChartMath.Clamp(x - label.Width / 2, Left, Left + width - label.Width), Top + height + 2));
        }

        StreamGeometry Line(IReadOnlyList<ChartPoint> points)
        {
            var geometry = new StreamGeometry();
            using var g = geometry.Open();
            g.BeginFigure(At(points[0]), false);
            foreach (var p in points.Skip(1))
                g.LineTo(At(p));
            g.EndFigure(false);
            return geometry;
        }

        var tick = ThemeBrush.Get(this, "AsterlyTickBrush");
        var shadow = ThemeBrush.Get(this, "AsterlyTickShadowBrush");
        var line = ThemeBrush.Get(this, "AsterlyLineBrush");
        var card = ThemeBrush.Get(this, "AsterlyCardBrush");

        // Every label sits on a patch of the card's colour, kept inside the plot, so it reads over lines, paths and terrain.
        void Label(FormattedText text, Point topLeft)
        {
            var at = new Point(ChartMath.Clamp(topLeft.X, Left, Left + width - text.Width), ChartMath.Clamp(topLeft.Y, Top, Top + height - text.Height));
            using (context.PushOpacity(0.85))
                context.DrawRectangle(card, null, new Rect(at.X - 2, at.Y, text.Width + 4, text.Height), 2, 2);
            context.DrawText(text, at);
        }

        double Apex(IReadOnlyList<IReadOnlyList<ChartPoint>> paths) => paths.SelectMany(p => p).OrderByDescending(p => p.Y).FirstOrDefault()?.X ?? 0.5;

        // An hour behind the horizon file's terrain is hidden with its dot, so its number is not written either; nor is one right
        // at the closest approach, where that mark is.
        bool Shown(SkyMapMark hour)
        {
            var horizon = map.Horizon;
            for (var i = 0; i + 1 < horizon.Count; i++)
                if (hour.X >= horizon[i].X && hour.X <= horizon[i + 1].X)
                {
                    var f = (hour.X - horizon[i].X) / Math.Max(1e-9, horizon[i + 1].X - horizon[i].X);
                    if (hour.Y < horizon[i].Y + f * (horizon[i + 1].Y - horizon[i].Y))
                        return false;
                    break;
                }

            return map.ClosestTarget is not { } closest || Math.Abs(width * (closest.X - hour.X)) + Math.Abs(height * (closest.Y - hour.Y)) > 28;
        }

        // The Moon: a wide translucent band, its hours as hollow dots with their numbers above the band.
        using (context.PushOpacity(0.45))
            foreach (var path in map.MoonPath)
                context.DrawGeometry(null, new Pen(tick, 7, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Line(path));
        foreach (var hour in map.MoonHours)
        {
            var p = AtMark(hour);
            context.DrawEllipse(null, new Pen(tick, 1.2), p, 2.5, 2.5);
            if (!Shown(hour))
                continue;
            var text = ThemeBrush.Text(this, hour.Label, 10, dim);
            Label(text, new Point(p.X - text.Width / 2, p.Y - 7 - text.Height));
        }

        // The target: a thin line with a dark outline, its hours as filled dots with their numbers.
        foreach (var path in map.TargetPath)
        {
            var geometry = Line(path);
            context.DrawGeometry(null, new Pen(shadow, 4, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), geometry);
            context.DrawGeometry(null, new Pen(line, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), geometry);
        }
        // The target's hours inside its arch, away from the line: right of the rising stretch, left of the setting one.
        var targetApex = Apex(map.TargetPath);
        foreach (var hour in map.TargetHours)
        {
            var p = AtMark(hour);
            context.DrawEllipse(line, new Pen(shadow, 1), p, 3, 3);
            if (!Shown(hour))
                continue;
            var text = ThemeBrush.Text(this, hour.Label, 10, dim);
            Label(text, hour.X <= targetApex ? new Point(p.X + 7, p.Y) : new Point(p.X - 7 - text.Width, p.Y));
        }

        // The horizon over both paths: what is behind it is hidden, as it is in the sky.
        if (map.Horizon is { Count: > 1 } horizon)
        {
            var terrain = new StreamGeometry();
            using (var g = terrain.Open())
            {
                g.BeginFigure(At(new ChartPoint(0, 0)), true);
                foreach (var p in horizon)
                    g.LineTo(At(p));
                g.LineTo(At(new ChartPoint(1, 0)));
                g.EndFigure(true);
            }

            // The photo only inside the terrain, so the line stays what hides the paths; at night it is red and dimmer still.
            context.DrawGeometry(ThemeBrush.Get(this, "AsterlyTerrainBrush"), null, terrain);
            if (Photo is { } photo)
                using (context.PushGeometryClip(terrain))
                using (context.PushOpacity(Night ? 0.6 : 1))
                    context.DrawImage(photo.Strip, new Rect(photo.Strip.Size), new Rect(Left, Top, width, height));
            context.DrawGeometry(null, new Pen(ThemeBrush.Get(this, "AsterlyHorizonBrush"), 1.5), terrain);
        }

        // Without a horizon file the horizon is assumed flat at 0°: a solid line along the foot.
        if (map.Horizon.Count <= 1)
            context.DrawLine(new Pen(ThemeBrush.Get(this, "AsterlyHorizonBrush"), 1.5), new Point(Left, Top + height), new Point(Left + width, Top + height));

        // The limit targets must reach is a dotted line over the real horizon: the horizon raised to the floor, or the flat minimum
        // without a horizon file. It hides nothing.
        if (map.Limit is { Count: > 1 } limitLine)
        {
            var dotted = new Pen(ThemeBrush.Get(this, "AsterlyHorizonBrush"), 1.5, new DashStyle(new double[] { 1, 3 }, 0), PenLineCap.Round);
            for (var i = 1; i < limitLine.Count; i++)
                context.DrawLine(dotted, At(limitLine[i - 1]), At(limitLine[i]));
        }
        if (map.Minimum is { } minimum)
        {
            var y = Top + height * (1 - ChartMath.Clamp(minimum, 0, 1));
            context.DrawText(ThemeBrush.Text(this, $"{Math.Round(minimum * 90):0}° limit", 10, dim), new Point(Left + 4, y + 1));
        }

        // Where the two come closest: a dotted line between them, a ring on the target's end, and the angle and time beside that
        // ring, outside the target's arch where no hour is written.
        if (map is { ClosestMoon: { } moon, ClosestTarget: { } target })
        {
            var (a, b) = (AtMark(moon), AtMark(target));
            context.DrawLine(new Pen(tick, 1.5, new DashStyle(new double[] { 1, 3 }, 0), PenLineCap.Round), a, b);
            context.DrawEllipse(tick, new Pen(shadow, 1), a, 4, 4);
            context.DrawEllipse(null, new Pen(tick, 1.5), b, 6, 6);
            var text = ThemeBrush.Text(this, target.Label, 11, tick);
            Label(text, target.X > targetApex ? new Point(b.X + 10, b.Y - text.Height / 2) : new Point(b.X - 10 - text.Width, b.Y - text.Height / 2));
        }

        // The Moon's rise, set and horizon crossings: a short upright tick on the terrain's edge with its words in the terrain under
        // it, where no path is drawn, or beside it when the mark is at the chart's foot.
        foreach (var mark in map.MoonEvents)
        {
            var p = AtMark(mark);
            context.DrawLine(new Pen(tick, 2), new Point(p.X, p.Y + 4), new Point(p.X, p.Y - 8));
            var text = ThemeBrush.Text(this, mark.Label, 10, tick);
            Label(text, mark.Y > 0.06 ? new Point(p.X - text.Width / 2, p.Y + 6) : new Point(p.X + 6, p.Y - 4 - text.Height));
        }

        // Each path is named at its highest point, as the lanes on Weather name their lines.
        void Name(IReadOnlyList<IReadOnlyList<ChartPoint>> paths, string text, IBrush brush)
        {
            var top = paths.SelectMany(p => p).OrderByDescending(p => p.Y).FirstOrDefault();
            if (top is null)
                return;
            var label = ThemeBrush.Text(this, text, 11, brush);
            var p = At(top);
            // The Moon's name above its hour numbers; the target's just above its line.
            Label(label, new Point(p.X - label.Width / 2, p.Y - label.Height - (brush == tick ? 22 : 6)));
        }

        Name(map.MoonPath, "Moon", tick);
        if (map.TargetName is { } name)
            Name(map.TargetPath, name, line);
    }
}

/// <summary>
/// A night of the month ahead (#200), upright on a shared clock axis (top earlier, bottom later): the dark window as a hollow bar and
/// the Moon-free stretches in it filled. Fill against outline carries the meaning in every theme.
/// </summary>
public sealed class MonthNightBar : Control
{
    public static readonly StyledProperty<MonthNight?> NightProperty = AvaloniaProperty.Register<MonthNightBar, MonthNight?>(nameof(Night));

    static MonthNightBar() => AffectsRender<MonthNightBar>(NightProperty);

    public MonthNightBar() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public MonthNight? Night { get => GetValue(NightProperty); set => SetValue(NightProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(14, 140);

    public override void Render(DrawingContext context)
    {
        var (width, height) = (Bounds.Width, Bounds.Height);
        var bar = Math.Min(width, 12);
        var x = (width - bar) / 2;
        context.DrawRectangle(ThemeBrush.Get(this, "AsterlyTrackBrush"), null, new Rect(x, 0, bar, height), 2, 2);
        if (Night is not { } night || night.DarkTo <= night.DarkFrom)
            return;

        var line = ThemeBrush.Get(this, "AsterlyLineBrush");
        // Faint lines at the clock times written beside the month, so a bar can be read against them.
        var grid = new Pen(ThemeBrush.Get(this, "AsterlyGridBrush"), 1);
        foreach (var at in night.Clock)
            context.DrawLine(grid, new Point(0, height * at), new Point(width, height * at));
        context.DrawRectangle(null, new Pen(line, 1), new Rect(x + 0.5, height * night.DarkFrom + 0.5, bar - 1, Math.Max(1, height * (night.DarkTo - night.DarkFrom) - 1)));
        foreach (var free in night.Free)
            context.DrawRectangle(line, null, new Rect(x, height * free.From, bar, Math.Max(1, height * (free.To - free.From))));
    }
}

/// <summary>The clock times beside the month ahead (#200), placed where they fall on the bars' shared axis.</summary>
public sealed class ClockAxis : Control
{
    public static readonly StyledProperty<IReadOnlyList<AxisTick>?> TicksProperty =
        AvaloniaProperty.Register<ClockAxis, IReadOnlyList<AxisTick>?>(nameof(Ticks));

    static ClockAxis() => AffectsRender<ClockAxis>(TicksProperty);

    public ClockAxis() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public IReadOnlyList<AxisTick>? Ticks { get => GetValue(TicksProperty); set => SetValue(TicksProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(36, 140);

    public override void Render(DrawingContext context)
    {
        // Grey-scale text: sub-pixel text over translucent shades shows blue and green fringes, which night mode must not have.
        using var textMode = context.PushRenderOptions(new RenderOptions { TextRenderingMode = TextRenderingMode.Antialias });
        var dim = ThemeBrush.Get(this, "AsterlyDimBrush");
        foreach (var tick in Ticks ?? Array.Empty<AxisTick>())
        {
            var label = ThemeBrush.Text(this, tick.Label ?? "", 10, dim);
            // Centred on its time, at the ends too, so the spacing stays even; the axis does not clip.
            context.DrawText(label, new Point(Bounds.Width - label.Width - 4, Bounds.Height * tick.At - label.Height / 2));
        }
    }
}

/// <summary>
/// The coming weeks (#202): each night's dark hours as a pale column and its Moon-free hours as a solid one inside it, from 0 up to the
/// scale, the weeks marked under it from Monday, the hours at the side, and the chosen night a line at the left edge.
/// </summary>
public sealed class DarkHoursChart : Control
{
    public static readonly StyledProperty<MoonAhead?> AheadProperty = AvaloniaProperty.Register<DarkHoursChart, MoonAhead?>(nameof(Ahead));

    static DarkHoursChart() => AffectsRender<DarkHoursChart>(AheadProperty);

    public DarkHoursChart() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public MoonAhead? Ahead { get => GetValue(AheadProperty); set => SetValue(AheadProperty, value); }

    private const double Left = 30, Bottom = 14;

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 640 : availableSize.Width, 120);

    public override void Render(DrawingContext context)
    {
        if (Ahead is not { DarkHours.Count: > 0 } ahead)
            return;

        var width = Bounds.Width - Left;
        var height = Bounds.Height - Bottom;
        using var textMode = context.PushRenderOptions(new RenderOptions { TextRenderingMode = TextRenderingMode.Antialias });
        var dim = ThemeBrush.Get(this, "AsterlyDimBrush");
        var line = ThemeBrush.Get(this, "AsterlyLineBrush");
        var grid = new Pen(ThemeBrush.Get(this, "AsterlyGridBrush"), 1);
        context.DrawRectangle(ThemeBrush.Get(this, "AsterlyTrackBrush"), null, new Rect(Left, 0, width, height), 2, 2);

        for (var h = 4; h < ahead.ScaleHours; h += 4)
        {
            var y = height * (1 - h / ahead.ScaleHours);
            context.DrawLine(grid, new Point(Left, y), new Point(Left + width, y));
            context.DrawText(ThemeBrush.Text(this, $"{h} h", 10, dim), new Point(2, y - 7));
        }

        var count = ahead.DarkHours.Count;
        var step = width / count;
        for (var n = 0; n < count; n++)
        {
            var dark = height * ChartMath.Clamp(ahead.DarkHours[n] / ahead.ScaleHours, 0, 1);
            var free = height * ChartMath.Clamp(ahead.MoonFreeHours[n] / ahead.ScaleHours, 0, 1);
            var x = Left + n * step;
            var column = Math.Max(1, step - 1);
            using (context.PushOpacity(0.35))
                context.DrawRectangle(line, null, new Rect(x, height - dark, column, dark));
            context.DrawRectangle(line, null, new Rect(x, height - free, column, free));
        }

        foreach (var week in ahead.Weeks)
        {
            var x = Left + width * week.At;
            using (context.PushOpacity(0.5))
                context.DrawLine(new Pen(dim, 1), new Point(x, 0), new Point(x, height));
            if (week.Label is { } label)
                context.DrawText(ThemeBrush.Text(this, label, 10, dim), new Point(x + 2, height + 1));
        }

        context.DrawLine(new Pen(ThemeBrush.Get(this, "AsterlyTickShadowBrush"), 4), new Point(Left + 1, -2), new Point(Left + 1, height + 2));
        context.DrawLine(new Pen(ThemeBrush.Get(this, "AsterlyTickBrush"), 2), new Point(Left + 1, -2), new Point(Left + 1, height + 2));
    }
}

/// <summary>
/// Moonlight through the dark (#209): how much brighter the Moon makes the sky, as a filled line over the strip's axis from sunset to
/// sunrise, its plot lined up with the strip above (44 px for the level ticks). The dark window is the lighter band; outside it
/// nothing is drawn. The baseline is the bottom, named; the level ticks are the sky's mag/arcsec² or magnitudes brighter.
/// </summary>
public sealed class MoonlightChart : Control
{
    public static readonly StyledProperty<MoonlightCurve?> CurveProperty = AvaloniaProperty.Register<MoonlightChart, MoonlightCurve?>(nameof(Curve));

    static MoonlightChart() => AffectsRender<MoonlightChart>(CurveProperty);

    public MoonlightChart() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public MoonlightCurve? Curve { get => GetValue(CurveProperty); set => SetValue(CurveProperty, value); }

    private const double Left = 44, Bottom = 16, Top = 6;

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 640 : availableSize.Width, 110);

    public override void Render(DrawingContext context)
    {
        if (Curve is not { } curve)
            return;

        var width = Bounds.Width - Left;
        var height = Bounds.Height - Bottom - Top;
        if (width <= 0 || height <= 0)
            return;
        using var textMode = context.PushRenderOptions(new RenderOptions { TextRenderingMode = TextRenderingMode.Antialias });
        var dim = ThemeBrush.Get(this, "AsterlyDimBrush");
        var line = ThemeBrush.Get(this, "AsterlyLineBrush");
        var grid = new Pen(ThemeBrush.Get(this, "AsterlyGridBrush"), 1);
        Point At(double x, double y) => new(Left + width * ChartMath.Clamp(x, 0, 1), Top + height * (1 - ChartMath.Clamp(y, 0, 1)));

        context.DrawRectangle(ThemeBrush.Get(this, "AsterlyTrackBrush"), null, new Rect(At(curve.DarkFrom, 1), At(curve.DarkTo, 0)), 2, 2);
        foreach (var level in curve.Levels)
        {
            var y = At(0, level.At).Y;
            context.DrawLine(grid, new Point(Left, y), new Point(Left + width, y));
            if (level.Label is { } label)
                context.DrawText(ThemeBrush.Text(this, label, 10, dim), new Point(2, y - 7));
        }

        foreach (var hour in curve.Hours)
            if (hour.Label is { } label && hour.At is > 0.02 and < 0.98)
            {
                var text = ThemeBrush.Text(this, label, 10, dim);
                context.DrawText(text, new Point(At(hour.At, 0).X - text.Width / 2, Top + height + 2));
            }

        foreach (var segment in curve.Segments)
        {
            if (segment.Count < 2)
                continue;
            var area = new StreamGeometry();
            using (var g = area.Open())
            {
                g.BeginFigure(At(segment[0].X, 0), true);
                foreach (var p in segment)
                    g.LineTo(At(p.X, p.Y));
                g.LineTo(At(segment[^1].X, 0));
                g.EndFigure(true);
            }

            using (context.PushOpacity(0.3))
                context.DrawGeometry(line, null, area);
            var edge = new StreamGeometry();
            using (var g = edge.Open())
            {
                g.BeginFigure(At(segment[0].X, segment[0].Y), false);
                foreach (var p in segment.Skip(1))
                    g.LineTo(At(p.X, p.Y));
                g.EndFigure(false);
            }

            context.DrawGeometry(null, new Pen(line, 2, lineJoin: PenLineJoin.Round), edge);
        }

        // The baseline is the floor of the plot; its name sits just above it at the start of the dark.
        var name = ThemeBrush.Text(this, curve.BaselineLabel, 10, dim);
        context.DrawText(name, new Point(At(curve.DarkFrom, 0).X + 4, Top + height - name.Height - 1));
    }
}
