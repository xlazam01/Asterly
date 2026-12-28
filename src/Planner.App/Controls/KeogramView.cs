using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.Core;

namespace Planner.App.Controls;

/// <summary>
/// The Conditions night graphic as a dial of the night (#131): dusk minus an hour at the bottom left, the hours running clockwise over
/// the top, dawn plus an hour at the bottom right, and a gap at the bottom between the two ends, where the rings are named.
/// The observer is the centre (#168): the go windows are written there, and the rings go outward by distance, the gust and dew
/// warnings, cloud, seeing, the Moon and the target band with its altitude as a curve over the real horizon. The sky (day, twilight,
/// night) is the background. Every cell is coloured by its level and filled by how favourable it is (#169), so it reads without hue;
/// the hours outside the go windows are dimmed (#170) and a spoke marks the present (#172). No grid and no ring borders: only the clock
/// keeps its hour marks. Pointing at an hour draws a spoke there and puts what the rings hold then in <see cref="Readout"/>, which
/// the readout table beside the dial shows. Drawn from the <see cref="Keogram"/> only.
/// </summary>
public sealed class KeogramView : Control
{
    private new const double Margin = 32;
    private const double Diameter = 340, StripeWidth = 4, Dimmed = 0.55, Faint = 0.2;

    /// <summary>
    /// The rings, from the centre out: the free centre, warnings, cloud, seeing when asked for, then the target band, the widest (its
    /// altitude), which starts where the last ring ends, and a thin Moon ring on its outer edge, next to the target it may block.
    /// </summary>
    private const double Centre = 66;
    private static readonly (double Inner, double Outer) WarningRing = (69, 77);
    private bool _withSeeing;

    private (double Inner, double Outer) RingOf(KeogramRowKind kind) => kind switch
    {
        KeogramRowKind.Cloud => (80, 100),
        KeogramRowKind.Seeing => (103, 116),
        KeogramRowKind.Moon => (Diameter / 2 - 7, Diameter / 2),
        _ => (_withSeeing ? 119 : 103, Diameter / 2 - 10),
    };

    public static readonly StyledProperty<Keogram?> KeogramProperty =
        AvaloniaProperty.Register<KeogramView, Keogram?>(nameof(Keogram));

    /// <summary>The present, for the now spoke and the readout when nothing is pointed at; null is the clock. Tests set it.</summary>
    public static readonly StyledProperty<DateTime?> NowUtcProperty =
        AvaloniaProperty.Register<KeogramView, DateTime?>(nameof(NowUtc));

    /// <summary>What the rings hold at the hour pointed at, or at the present while it is on the dial; null otherwise.</summary>
    public static readonly DirectProperty<KeogramView, KeogramInsight?> ReadoutProperty =
        AvaloniaProperty.RegisterDirect<KeogramView, KeogramInsight?>(nameof(Readout), v => v.Readout);

    static KeogramView()
    {
        AffectsRender<KeogramView>(KeogramProperty, NowUtcProperty);
    }

    private readonly DispatcherTimer _minute = new() { Interval = TimeSpan.FromMinutes(1) };
    private double? _pointed;
    private KeogramInsight? _readout;

    public KeogramView()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        _minute.Tick += (_, _) => Refresh();
        AttachedToVisualTree += (_, _) =>
        {
            _minute.Start();
            _box = this.FindAncestorOfType<Viewbox>();
            if (_box is not null)
                _box.SizeChanged += OnBoxResized;
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _minute.Stop();
            if (_box is not null)
                _box.SizeChanged -= OnBoxResized;
            _box = null;
        };
    }

    private Viewbox? _box;

    private void OnBoxResized(object? sender, SizeChangedEventArgs e) => InvalidateVisual();

    /// <summary>
    /// How much the Viewbox around the dial enlarges it. Text and line widths are divided by it, so a larger dial gets larger rings but
    /// the same text and lines as at its natural size; a dial shrunk below that size shrinks them with it.
    /// </summary>
    private double Scale => _box is { Bounds.Width: > 0, Bounds.Height: > 0 } box && Bounds.Width > 0 && Bounds.Height > 0
        ? Math.Max(1.0, Math.Min(box.Bounds.Width / Bounds.Width, box.Bounds.Height / Bounds.Height))
        : 1.0;

    private FormattedText Text(string text, double size, IBrush brush) => ThemeBrush.Text(this, text, size / Scale, brush);

    private Pen Stroke(IBrush brush, double width, PenLineCap cap = PenLineCap.Flat) => new(brush, width / Scale, lineCap: cap);

    public Keogram? Keogram { get => GetValue(KeogramProperty); set => SetValue(KeogramProperty, value); }

    public DateTime? NowUtc { get => GetValue(NowUtcProperty); set => SetValue(NowUtcProperty, value); }

    public KeogramInsight? Readout { get => _readout; private set => SetAndRaise(ReadoutProperty, ref _readout, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == KeogramProperty || change.Property == NowUtcProperty)
            Refresh();
    }

    /// <summary>The readout follows the pointer, or the present when nothing is pointed at.</summary>
    private void Refresh()
    {
        var at = _pointed ?? (Keogram?.FractionAt(NowUtc ?? DateTime.UtcNow));
        Readout = Keogram is { } keogram && at is { } fraction ? keogram.InsightAt(fraction) : null;
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) => new(Diameter + 2 * Margin, Diameter + 2 * Margin);

    /// <summary>Where the axis starts (degrees clockwise from the top) and how far it runs. The circle runs from bottom left over the
    /// top to bottom right with a gap at the bottom (#131); the arch from the left over the top to the right.</summary>
    private const double StartAngle = 210.0, Sweep = 300.0;

    /// <summary>The angle, in degrees clockwise from the top, of a fraction of the keogram's axis (the night with an hour either side).</summary>
    public double AngleOf(double fraction) => (StartAngle + Math.Clamp(fraction, 0.0, 1.0) * Sweep) % 360.0;

    /// <summary>The inverse of <see cref="AngleOf"/>; null in the gap at the bottom, which is no time of the night.</summary>
    public double? FractionOf(double angleDeg)
    {
        var along = ((angleDeg - StartAngle) % 360.0 + 360.0) % 360.0;
        return along <= Sweep ? along / Sweep : null;
    }

    /// <summary>
    /// Pointing at the rings picks that hour (#99): a spoke is drawn there and the readout shows what every ring holds then. Outside
    /// the rings, over the centre or in the gap, the readout goes back to the present.
    /// </summary>
    protected override void OnPointerMoved(Avalonia.Input.PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);
        var dx = point.X - (Margin + Diameter / 2);
        var dy = point.Y - (Margin + Diameter / 2);
        var radius = Math.Sqrt(dx * dx + dy * dy);
        // The rings, the go stripe and the hour numbers all answer, out to the clock's labels.
        var fraction = radius > Diameter / 2 + 2 + StripeWidth + 24 || radius < WarningRing.Inner ? null : FractionOf((Math.Atan2(dx, -dy) * 180.0 / Math.PI + 360.0) % 360.0);
        if (fraction != _pointed)
        {
            _pointed = fraction;
            Refresh();
        }
    }

    protected override void OnPointerExited(Avalonia.Input.PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _pointed = null;
        Refresh();
    }

    /// <summary>Points at a fraction of the axis as the pointer would, or lets go with null (tests).</summary>
    public void Point(double? fraction)
    {
        _pointed = fraction;
        Refresh();
    }

    /// <summary>A point on a circle: radius from the centre, angle clockwise from the top.</summary>
    public static Point PointAt(Point centre, double radius, double angleDeg)
    {
        var a = angleDeg * Math.PI / 180.0;
        return new Point(centre.X + radius * Math.Sin(a), centre.Y - radius * Math.Cos(a));
    }

    /// <summary>The ring segment between two fractions of the axis, between an inner and an outer radius.</summary>
    public StreamGeometry Segment(Point centre, double inner, double outer, double from, double to)
    {
        var a0 = AngleOf(from);
        var span = Math.Max(0.0, (Math.Clamp(to, 0.0, 1.0) - Math.Clamp(from, 0.0, 1.0)) * Sweep);
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        context.BeginFigure(PointAt(centre, outer, a0), true);
        context.ArcTo(PointAt(centre, outer, a0 + span), new Size(outer, outer), 0, span > 180, SweepDirection.Clockwise);
        context.LineTo(PointAt(centre, inner, a0 + span));
        context.ArcTo(PointAt(centre, inner, a0), new Size(inner, inner), 0, span > 180, SweepDirection.CounterClockwise);
        context.EndFigure(true);
        return geometry;
    }

    /// <summary>Neighbouring cells of one level joined into one stretch each.</summary>
    private static List<(double From, double To, Planner.Engine.SignalLevel? Level)> Runs(IReadOnlyList<KeogramCell> cells)
    {
        var runs = new List<(double From, double To, Planner.Engine.SignalLevel? Level)>();
        foreach (var cell in cells)
        {
            if (runs.Count > 0 && runs[^1].Level == cell.Level && Math.Abs(runs[^1].To - cell.From) < 1e-6)
                runs[^1] = (runs[^1].From, cell.To, cell.Level);
            else
                runs.Add((cell.From, cell.To, cell.Level));
        }

        return runs;
    }

    /// <summary>A height above the horizon as a radius in the target band: the horizon at its inner edge, 90 degrees at its outer.</summary>
    private double AltitudeRadius(double value) => RingOf(KeogramRowKind.Target).Inner + value * (RingOf(KeogramRowKind.Target).Outer - RingOf(KeogramRowKind.Target).Inner);

    public override void Render(DrawingContext context)
    {
        if (Keogram is not { } keogram)
            return;
        // A ring only where there is something to show: the seeing forecast reaches three days, so later nights have no seeing ring.
        _withSeeing = keogram.Rows.Any(r => r.Kind == KeogramRowKind.Seeing && r.Cells.Count > 0);

        // A clear backdrop over the whole control: the pointer only reaches what is drawn, so without it the gaps between the rings and
        // the band of hour numbers sent no pointer moves and the readout stayed on the last hour.
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));

        // Grey-scale text: sub-pixel text over translucent shades shows blue and green fringes, which night mode must not have.
        using var textMode = context.PushRenderOptions(new RenderOptions { TextRenderingMode = TextRenderingMode.Antialias });

        var grid = ThemeBrush.Get(this, "AsterlyGridBrush");
        var dim = ThemeBrush.Get(this, "AsterlyDimBrush");
        var line = ThemeBrush.Get(this, "AsterlyLineBrush");
        var usable = ThemeBrush.Get(this, "AsterlyUsableBrush");
        var twilight = ThemeBrush.Get(this, "AsterlyTwilightBrush");
        var warning = ThemeBrush.Get(this, "AsterlyWarningBrush");

        var centre = new Point(Margin + Diameter / 2, Margin + Diameter / 2);
        var outer = Diameter / 2;

        // The sky is the background of the rings (#173). Daytime is grey, not blue: only the twilight stages carry the sky colour.
        foreach (var band in keogram.Sky)
            using (context.PushOpacity(band.Name == "Day" ? 0.30 : ThemeBrush.TwilightOpacity(band.Name)))
                context.DrawGeometry(band.Name == "Day" ? dim : twilight, null, Segment(centre, WarningRing.Inner, outer, band.From, band.To));

        // Gust and dew warnings: the ring next to the observer, an arc on its outer half for gusts and on its inner half for dew. They
        // are named in the gap at the bottom, under the ring's name, so the ring cannot be read as a scale or a compass.
        using (context.PushOpacity(Faint))
            context.DrawGeometry(grid, null, Segment(centre, WarningRing.Inner, WarningRing.Outer, 0, 1));
        var middle = (WarningRing.Inner + WarningRing.Outer) / 2;
        foreach (var alert in keogram.Alerts)
        {
            var dew = alert.Kind == "Dew";
            context.DrawGeometry(warning, null, Segment(centre, dew ? WarningRing.Inner : middle, dew ? middle : WarningRing.Outer, alert.From, alert.To));
        }

        foreach (var row in keogram.Rows.Where(r => r.Kind != KeogramRowKind.Seeing || _withSeeing))
        {
            var (inner, ringOuter) = RingOf(row.Kind);
            if (row.Kind == KeogramRowKind.Target)
            {
                DrawTarget(context, row, centre, dim);
                continue;
            }

            if (row.Kind == KeogramRowKind.Moon)
            {
                DrawMoon(context, row, centre, grid);
                continue;
            }

            // Each cell in its level's colour, faint across the ring and solid up to its fill, so a fuller ring is a better one. The faint
            // part is drawn once per run of one level, so neighbouring cells leave no seams.
            foreach (var (from, to, level) in Runs(row.Cells))
                using (context.PushOpacity(Faint))
                    context.DrawGeometry(SignalStyle.BrushFor(this, level), null, Segment(centre, inner, ringOuter, from, to));
            foreach (var cell in row.Cells)
                context.DrawGeometry(SignalStyle.BrushFor(this, cell.Level), null,
                    Segment(centre, inner, inner + Math.Max(0.12, cell.Fill) * (ringOuter - inner), cell.From, Math.Min(1.0, cell.To + 0.0015)));

            // Rain over the cloud ring: a thin ring along its inner edge, stronger for heavier rain.
            foreach (var rain in row.Rain)
                using (context.PushOpacity(0.25 + 0.75 * rain.Value))
                    context.DrawGeometry(line, null, Segment(centre, inner, inner + 3, rain.From, rain.To));
        }

        // Everything outside the go windows is dimmed (toward black, or toward white in the light look), and each window has a stripe
        // outside the rings (#170).
        var go = keogram.Go;
        var previous = 0.0;
        foreach (var window in go.Append(new KeogramSpan(1.0, 1.0)))
        {
            if (window.From > previous)
                using (context.PushOpacity(Dimmed))
                    context.DrawGeometry(ThemeBrush.Get(this, "AsterlyShadeBrush"), null, Segment(centre, WarningRing.Inner, outer, previous, window.From));
            previous = Math.Max(previous, window.To);
        }

        foreach (var window in go)
            context.DrawGeometry(usable, null, Segment(centre, outer + 2, outer + 2 + StripeWidth, window.From, window.To));

        // The times of the night on the clock, where the hour numbers are: the ends of each go window in bold and the edges of the
        // dark, so the centre's times can be read off the clock. Times that fall together are written once.
        var labelRadius = outer + 2 + StripeWidth + 14;
        var events = new List<(double Angle, string Text, bool Go)>();
        void Event(double fraction, bool isGo)
        {
            var angle = AngleOf(fraction);
            if (keogram.TimeZoneId is null || events.Any(e => Math.Abs(e.Angle - angle) < 3))
                return;
            events.Add((angle, keogram.InsightAt(fraction).Time, isGo));
        }

        foreach (var window in go)
        {
            Event(window.From, true);
            Event(window.To, true);
        }

        if (keogram.DarkFrom > 0 && keogram.DarkFrom < 1)
            Event(keogram.DarkFrom, false);
        if (keogram.DarkTo > 0 && keogram.DarkTo < 1)
            Event(keogram.DarkTo, false);

        foreach (var (angle, text, isGo) in events)
        {
            var label = Text(text, 12, isGo ? line : dim);
            if (isGo)
                label.SetFontWeight(FontWeight.Bold);
            var at = PointAt(centre, labelRadius, angle);
            context.DrawText(label, new Point(at.X - label.Width / 2, at.Y - label.Height / 2));
        }

        // The clock: a mark on the rim every hour and the hour numbers every second hour, left out next to a time of the night.
        var edge = Stroke(grid, 1);
        foreach (var tick in keogram.Ticks)
        {
            var angle = AngleOf(tick.At);
            var hour = int.Parse(tick.Text[..2], System.Globalization.CultureInfo.InvariantCulture);
            context.DrawLine(edge, PointAt(centre, outer + 2 + StripeWidth, angle), PointAt(centre, outer + 2 + StripeWidth + 4, angle));
            if (hour % 2 != 0 || events.Any(e => Math.Abs(e.Angle - angle) < 14))   // every second hour: the night has room for them (#131)
                continue;

            var text = Text(tick.Text[..2] + (tick.Text.EndsWith('′') ? "′" : ""), 13, hour == 0 ? line : dim);
            var at = PointAt(centre, labelRadius, angle);
            context.DrawText(text, new Point(at.X - text.Width / 2, at.Y - text.Height / 2));
        }

        // The present as a solid spoke (#172), and the hour pointed at as a thin one.
        if (keogram.FractionAt(NowUtc ?? DateTime.UtcNow) is { } present)
            context.DrawLine(Stroke(line, 2.5), PointAt(centre, WarningRing.Inner, AngleOf(present)), PointAt(centre, outer + 8, AngleOf(present)));
        if (_pointed is { } pointed)
            context.DrawLine(Stroke(line, 1), PointAt(centre, WarningRing.Inner, AngleOf(pointed)), PointAt(centre, outer + 8, AngleOf(pointed)));

        DrawCentre(context, keogram, centre, line);

        // Each ring is named in the empty gap at the bottom, level with its ring, so no name covers the night; what a ring marks besides
        // its level (gusts, dew, rain) is named under it in the colour it is drawn in. Names that would touch move outward.
        var names = new List<(double At, FormattedText Text)>();
        void Name(double at, string text, double size, IBrush brush) => names.Add((at, Text(text, size, brush)));
        Name(middle, "Warnings", 12, dim);
        if (keogram.Alerts.Any(a => a.Kind == "Dew"))
            Name(middle, "dew", 10, warning);
        if (keogram.Alerts.Any(a => a.Kind != "Dew"))
            Name(middle, "gust", 10, warning);
        foreach (var row in keogram.Rows.Where(r => r.Kind != KeogramRowKind.Seeing || _withSeeing))
        {
            var (inner, ringOuter) = RingOf(row.Kind);
            var target = row.Kind == KeogramRowKind.Target;
            Name((inner + ringOuter) / 2, target ? "Target" : row.Kind.ToString(), 12, target ? line : dim);
            if (row.Rain.Count > 0)
                Name((inner + ringOuter) / 2, "rain", 10, line);
        }

        var reached = 0.0;
        foreach (var (at, label) in names.OrderBy(n => n.At))
        {
            var place = Math.Max(at, reached + label.Height / 2);
            reached = place + label.Height / 2;
            context.DrawText(label, new Point(centre.X - label.Width / 2, centre.Y + place - label.Height / 2));
        }
    }

    /// <summary>
    /// A row's values as continuous lines: a point in the middle of each cell, each line starting and ending at the outer edges of its
    /// first and last cells. A gap between cells, or a value at or under <paramref name="floor"/>, breaks the line.
    /// </summary>
    public static List<List<(double At, double Value, KeogramCell Cell)>> Curves(IReadOnlyList<KeogramCell> cells, double floor)
    {
        var curves = new List<List<(double At, double Value, KeogramCell Cell)>>();
        List<(double At, double Value, KeogramCell Cell)>? current = null;
        KeogramCell? previous = null;
        foreach (var cell in cells)
        {
            if (cell.Value <= floor || previous is null || Math.Abs(previous.To - cell.From) > 1e-6)
                current = null;
            if (cell.Value > floor)
            {
                if (current is null)
                {
                    current = new() { (cell.From, cell.Value, cell) };
                    curves.Add(current);
                }

                current.Add(((cell.From + cell.To) / 2, cell.Value, cell));
            }

            previous = cell;
        }

        foreach (var curve in curves)
            curve.Add((curve[^1].Cell.To, curve[^1].Value, curve[^1].Cell));
        return curves;
    }

    /// <summary>An open line through heights in the target band.</summary>
    private StreamGeometry Polyline(Point centre, IEnumerable<(double At, double Value)> points)
    {
        var geometry = new StreamGeometry();
        using var g = geometry.Open();
        var first = true;
        foreach (var (at, value) in points)
        {
            var point = PointAt(centre, AltitudeRadius(value), AngleOf(at));
            if (first)
                g.BeginFigure(point, false);
            else
                g.LineTo(point);
            first = false;
        }

        if (!first)
            g.EndFigure(false);
        return geometry;
    }

    /// <summary>
    /// The thin Moon ring on the target band's outer edge (owner, 2026-10-31), one look per stage so it reads without colour: nothing
    /// while the Moon is below the horizon, thin slashes while it is up but behind the Site's horizon in its direction, the inner half
    /// filled in silver while it is up, and the whole ring in the bad signal's colour while it blocks the picked broadband target.
    /// </summary>
    private void DrawMoon(DrawingContext context, KeogramRow moon, Point centre, IBrush grid)
    {
        var (inner, outer) = RingOf(KeogramRowKind.Moon);
        using (context.PushOpacity(Faint))
            context.DrawGeometry(grid, null, Segment(centre, inner, outer, 0, 1));

        var silver = ThemeBrush.Get(this, "AsterlyMoonBrush");
        var runs = new List<(double From, double To, KeogramMoonStage Stage)>();
        foreach (var cell in moon.Cells)
        {
            var stage = cell.MoonStage ?? KeogramMoonStage.Below;
            if (runs.Count > 0 && runs[^1].Stage == stage && Math.Abs(runs[^1].To - cell.From) < 1e-6)
                runs[^1] = (runs[^1].From, cell.To, stage);
            else
                runs.Add((cell.From, cell.To, stage));
        }

        var slash = Stroke(silver, 1);
        foreach (var (from, to, stage) in runs)
            switch (stage)
            {
                case KeogramMoonStage.Hidden:
                    for (var angle = AngleOf(from) + 1; angle < AngleOf(from) + (to - from) * Sweep; angle += 2.5)
                        context.DrawLine(slash, PointAt(centre, inner, angle - 0.6), PointAt(centre, outer, angle + 0.6));
                    break;
                case KeogramMoonStage.Up:
                    using (context.PushOpacity(0.85))
                        context.DrawGeometry(silver, null, Segment(centre, inner, (inner + outer) / 2, from, to));
                    break;
                case KeogramMoonStage.Blocks:
                    context.DrawGeometry(SignalStyle.BrushFor(this, Planner.Engine.SignalLevel.Red), null, Segment(centre, inner, outer, from, to));
                    break;
            }
    }

    /// <summary>
    /// The target band, over the sky with no tint of its own: the real horizon in the target's direction (horizon profile or minimum
    /// altitude) as opaque terrain, and the target's height as a thin outlined curve coloured by level, the only colour in the band
    /// (the horizon at the inner edge of the band, 90 degrees at the outer).
    /// </summary>
    private void DrawTarget(DrawingContext context, KeogramRow target, Point centre, IBrush dim)
    {
        var (inner, outer) = RingOf(KeogramRowKind.Target);

        // One shape for the whole horizon, a line through the middle of its samples, so the translucent fill has no seams or steps.
        // The terrain is the real horizon (0 without a horizon file); the limit in effect is dotted over it.
        static List<(double At, double Value)> Samples(IReadOnlyList<KeogramCell> cells)
        {
            var list = new List<(double At, double Value)> { (cells[0].From, cells[0].Value) };
            list.AddRange(cells.Select(l => ((l.From + l.To) / 2, l.Value)));
            list.Add((cells[^1].To, cells[^1].Value));
            return list;
        }

        var terrainCells = target.Horizon.Count > 0 ? target.Horizon : target.Limit;
        if (terrainCells.Count > 0)
        {
            var points = Samples(terrainCells);

            var horizon = new StreamGeometry();
            using (var g = horizon.Open())
            {
                g.BeginFigure(PointAt(centre, inner, AngleOf(points[0].At)), true);
                foreach (var (at, value) in points)
                    g.LineTo(PointAt(centre, AltitudeRadius(Math.Max(0, value)), AngleOf(at)));

                var end = AngleOf(points[^1].At);
                var start = AngleOf(points[0].At);
                var span = ((end - start) % 360 + 360) % 360;
                g.LineTo(PointAt(centre, inner, end));
                g.ArcTo(PointAt(centre, inner, start), new Size(inner, inner), 0, span > 180, SweepDirection.CounterClockwise);
                g.EndFigure(true);
            }

            context.DrawGeometry(ThemeBrush.Get(this, "AsterlyTerrainBrush"), null, horizon);
            var horizonBrush = ThemeBrush.Get(this, "AsterlyHorizonBrush");
            context.DrawGeometry(null, Stroke(horizonBrush, 1.5, PenLineCap.Round), Polyline(centre, points.Select(p => (p.At, Math.Max(0, p.Value)))));
            if (target.Limit.Count > 0)
                context.DrawGeometry(null, new Pen(horizonBrush, 1.5 / Scale, new DashStyle(new[] { 0.01, 1.8 }, 0), PenLineCap.Round),
                    Polyline(centre, Samples(target.Limit).Select(p => (p.At, Math.Max(0, p.Value)))));
        }

        // The target's height as one continuous line over a dark outline (light by day), so it stays clear over the terrain; each cell
        // draws from halfway to its neighbours. Green while usable; red while not (owner, 2026-10-31): solid where something stops
        // imaging (cloud, the Moon, too low or behind the horizon), dotted where the sky would allow it but a rule does not count it
        // (still twilight, or a stretch shorter than the window that counts).
        var outline = Stroke(ThemeBrush.Get(this, "AsterlyTickShadowBrush"), 5, PenLineCap.Round);
        foreach (var curve in Curves(target.Cells, 0))
            context.DrawGeometry(null, outline, Polyline(centre, curve.Select(p => (p.At, p.Value))));
        foreach (var curve in Curves(target.Cells, 0))
            for (var i = 1; i < curve.Count - 1; i++)
            {
                var p = curve[i];
                (double, double) Half((double At, double Value, KeogramCell Cell) n) => ((n.At + p.At) / 2, (n.Value + p.Value) / 2);
                var stretch = new[]
                {
                    i == 1 ? (curve[0].At, curve[0].Value) : Half(curve[i - 1]),
                    (p.At, p.Value),
                    i == curve.Count - 2 ? (curve[^1].At, curve[^1].Value) : Half(curve[i + 1]),
                };
                var brush = SignalStyle.BrushFor(this, p.Cell.Level);
                var pen = p.Cell.Cause is AvailabilityCause.Twilight or AvailabilityCause.ShortWindow
                    ? new Pen(brush, 2.5 / Scale, new DashStyle(new[] { 0.01, 1.8 }, 0), PenLineCap.Round)
                    : Stroke(brush, 2.5, PenLineCap.Round);
                context.DrawGeometry(null, pen, Polyline(centre, stretch));
            }
    }

    /// <summary>
    /// The centre (#168): the night's word in its level's colour, then the go windows, one line each. Under the arch they stand below
    /// the horizon line, between the feet of the rings.
    /// </summary>
    private void DrawCentre(DrawingContext context, Keogram keogram, Point centre, IBrush line)
    {
        if (keogram.Summary is not { } summary)
            return;

        // One short word on top, as in the prototype: GO, MARGINAL, NO-GO, DARK. Two words too wide for the centre (OLD FORECAST) stand
        // one above the other, each centred.
        FormattedText Heading(string text)
        {
            var heading = Text(text, 24, summary.Level is null ? line : SignalStyle.BrushFor(this, summary.Level));
            heading.SetFontWeight(FontWeight.Bold);
            return heading;
        }

        var word = summary.Word.ToUpperInvariant();
        var lines = Heading(word) is var whole && whole.Width <= 2 * Centre - 8 ? new List<FormattedText> { whole } : word.Split(' ').Select(Heading).ToList();
        lines.AddRange(summary.Windows.Select(w => Text(w, 14, line)));
        lines.Add(Text(summary.Detail, 12, ThemeBrush.Get(this, "AsterlyDimBrush")));
        if (keogram.NowLine(NowUtc ?? DateTime.UtcNow) is { } now)
            lines.Add(Text(now, 12, line));
        foreach (var text in lines)
            text.MaxTextWidth = 2 * Centre - 8;
        var y = centre.Y - lines.Sum(t => t.Height) / 2;
        foreach (var text in lines)
        {
            context.DrawText(text, new Point(centre.X - text.Width / 2, y));
            y += text.Height;
        }
    }
}
