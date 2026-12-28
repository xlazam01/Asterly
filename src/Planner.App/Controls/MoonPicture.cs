using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Planner.App.Theme;
using Planner.Engine;

namespace Planner.App.Controls;

/// <summary>
/// The Moon as seen tonight (owner, 2026-10-31): an illustration of the near side, not a photograph and not a plain circle, lit to the
/// night's fraction on the waxing or waning side. Every feature sits at its selenographic longitude and latitude, projected as seen
/// from Earth with north up: the maria in two tones, about thirty named craters (rim, floor, the dark flooded ones), ray systems,
/// the main mountain ranges and highland craters. The unlit part keeps a faint earthshine copy, so the whole disc always reads as the
/// Moon. Physical colours by day and dark theme alike; in night mode only steps of red (ADR 0005). Drawn from shapes, so it is
/// sharp at any size.
/// With a <see cref="View"/> (Sky and Moon's large picture, #207, #208) the disc is drawn as seen from the Site at that instant: the
/// libration turns the sphere, the lit side comes from the sub-solar point, an arrow at the rim points to the edge turned toward
/// the Site with its amount, and the <see cref="Terminator"/> features are ringed and named.
/// </summary>
public sealed class MoonPicture : Control
{
    public static readonly StyledProperty<double> FractionProperty = AvaloniaProperty.Register<MoonPicture, double>(nameof(Fraction), 1.0);
    public static readonly StyledProperty<bool> WaningProperty = AvaloniaProperty.Register<MoonPicture, bool>(nameof(Waning));

    public static readonly StyledProperty<MoonView?> ViewProperty = AvaloniaProperty.Register<MoonPicture, MoonView?>(nameof(View));
    public static readonly StyledProperty<IReadOnlyList<TerminatorFeature>?> TerminatorProperty =
        AvaloniaProperty.Register<MoonPicture, IReadOnlyList<TerminatorFeature>?>(nameof(Terminator));

    static MoonPicture() => AffectsRender<MoonPicture>(FractionProperty, WaningProperty, ViewProperty, TerminatorProperty);

    public MoonPicture() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    /// <summary>The lit fraction of the disc, 0 (new) to 1 (full).</summary>
    public double Fraction { get => GetValue(FractionProperty); set => SetValue(FractionProperty, value); }

    /// <summary>Waning: the lit side is the left one (seen from the northern hemisphere); waxing lights the right.</summary>
    public bool Waning { get => GetValue(WaningProperty); set => SetValue(WaningProperty, value); }

    /// <summary>The Moon's frame seen from the Site; null draws the mean near side lit by <see cref="Fraction"/> and <see cref="Waning"/>.</summary>
    public MoonView? View { get => GetValue(ViewProperty); set => SetValue(ViewProperty, value); }

    /// <summary>The features on the shadow line to ring and name (#208).</summary>
    public IReadOnlyList<TerminatorFeature>? Terminator { get => GetValue(TerminatorProperty); set => SetValue(TerminatorProperty, value); }

    private enum Ink { Highland, Mottle, Mare, DarkMare, Rim, Shadow, Floor }

    private sealed record Part(Geometry Shape, Ink? Fill, Ink? Stroke = null, double Width = 0, double Opacity = 1, bool Round = false);

    /// <summary>The mean near side in a 200 by 200 box centred on 0, built once; the last libration drawn is kept too.</summary>
    private static readonly Lazy<IReadOnlyList<Part>> Parts = new(() => Build(Viewer.Mean));

    private static (double Lon, double Lat, IReadOnlyList<Part> Parts)? turned;

    private static IReadOnlyList<Part> PartsFor(Viewer viewer)
    {
        if (viewer.LonDeg == 0 && viewer.LatDeg == 0)
            return Parts.Value;
        // Rebuilt only when the libration moves by a twentieth of a degree, far less than a pixel.
        if (turned is { } t && Math.Abs(t.Lon - viewer.LonDeg) < 0.05 && Math.Abs(t.Lat - viewer.LatDeg) < 0.05)
            return t.Parts;
        var parts = Build(viewer);
        turned = (viewer.LonDeg, viewer.LatDeg, parts);
        return parts;
    }

    private const double Rad = Math.PI / 180;

    /// <summary>
    /// Where the observer looks from: the selenographic point at the centre of the disc. A place on the Moon is projected onto the
    /// picture's right (east at that point) and up (north at that point) axes, and its depth toward the observer.
    /// </summary>
    private sealed class Viewer
    {
        public static readonly Viewer Mean = new(0, 0);

        private readonly (double X, double Y, double Z) east, north, toward;

        public Viewer(double lonDeg, double latDeg)
        {
            (LonDeg, LatDeg) = (lonDeg, latDeg);
            double l = lonDeg * Rad, b = latDeg * Rad;
            east = (-Math.Sin(l), Math.Cos(l), 0);
            north = (-Math.Sin(b) * Math.Cos(l), -Math.Sin(b) * Math.Sin(l), Math.Cos(b));
            toward = (Math.Cos(b) * Math.Cos(l), Math.Cos(b) * Math.Sin(l), Math.Sin(b));
        }

        public double LonDeg { get; }

        public double LatDeg { get; }

        /// <summary>Right, up and toward the observer, each -1 to 1, of a selenographic direction.</summary>
        public (double Right, double Up, double Toward) Axes(double lon, double lat)
        {
            double lo = lon * Rad, la = lat * Rad;
            var v = (X: Math.Cos(la) * Math.Cos(lo), Y: Math.Cos(la) * Math.Sin(lo), Z: Math.Sin(la));
            static double Dot((double X, double Y, double Z) a, (double X, double Y, double Z) b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
            return (Dot(v, east), Dot(v, north), Dot(v, toward));
        }

        /// <summary>The picture's point (Y down) and depth of a place on the Moon.</summary>
        public (double X, double Y, double Z) Project(double lon, double lat)
        {
            var (right, up, depth) = Axes(lon, lat);
            return (99 * right, -99 * up, depth);
        }
    }

    private static readonly IReadOnlyDictionary<Ink, Color> Day = new Dictionary<Ink, Color>
    {
        [Ink.Highland] = Color.Parse("#CFCCC1"), [Ink.Mottle] = Color.Parse("#BDBAAF"), [Ink.Mare] = Color.Parse("#8C8981"),
        [Ink.DarkMare] = Color.Parse("#7C7A73"), [Ink.Rim] = Color.Parse("#F3F1EA"), [Ink.Shadow] = Color.Parse("#A8A59B"),
        [Ink.Floor] = Color.Parse("#6E6B64"),
    };

    // Pure red steps: night mode carries no green or blue at all.
    private static readonly IReadOnlyDictionary<Ink, Color> Night = new Dictionary<Ink, Color>
    {
        [Ink.Highland] = Color.FromRgb(0x7A, 0, 0), [Ink.Mottle] = Color.FromRgb(0x68, 0, 0), [Ink.Mare] = Color.FromRgb(0x3E, 0, 0),
        [Ink.DarkMare] = Color.FromRgb(0x30, 0, 0), [Ink.Rim] = Color.FromRgb(0xC8, 0, 0), [Ink.Shadow] = Color.FromRgb(0x5A, 0, 0),
        [Ink.Floor] = Color.FromRgb(0x24, 0, 0),
    };

    protected override Size MeasureOverride(Size availableSize)
    {
        var side = Math.Min(double.IsInfinity(availableSize.Width) ? 260 : availableSize.Width, double.IsInfinity(availableSize.Height) ? 260 : availableSize.Height);
        return new Size(side, side);
    }

    public override void Render(DrawingContext context)
    {
        var side = Math.Min(Bounds.Width, Bounds.Height);
        if (side <= 0)
            return;

        var night = ActualThemeVariant == NightPalette.Variant;
        var inks = night ? Night : Day;
        // With a view the disc leaves a margin round it for the libration arrow, which points out from the rim.
        var fit = View is null ? 1.0 : 0.8;
        var scale = side / 200.0 * fit;
        using var place = context.PushTransform(Matrix.CreateTranslation(100 / fit, 100 / fit) * Matrix.CreateScale(scale, scale)
            * Matrix.CreateTranslation((Bounds.Width - side) / 2, (Bounds.Height - side) / 2));

        var view = View;
        var viewer = view is null ? Viewer.Mean : new Viewer(view.LibrationLonDeg, view.LibrationLatDeg);
        var parts = PartsFor(viewer);

        // The lit side: with a view, the Sun's direction on the disc turns the half lit by the fraction toward the sub-solar point.
        var fraction = Math.Clamp(Fraction, 0, 1);
        var waning = Waning;
        var turn = 0.0;
        if (view is not null)
        {
            var (right, up, depth) = viewer.Axes(view.SubSolarLonDeg, view.SubSolarLatDeg);
            fraction = (1 + depth) / 2;
            waning = false;
            turn = Math.Atan2(-up, right) / Rad;
        }

        var dark = night ? Color.FromRgb(0x12, 0, 0) : Color.Parse("#1C1C1B");
        context.DrawEllipse(new SolidColorBrush(dark), null, new Point(0, 0), 99, 99);
        if (fraction >= 0.995)
            Draw(context, inks, parts);
        else
        {
            // Earthshine: the unlit part keeps a faint copy, so the disc always reads as the Moon.
            using (context.PushOpacity(0.06))
                Draw(context, inks, parts);
            if (fraction > 0.005)
                using (context.PushGeometryClip(Lit(fraction, waning, turn)))
                    Draw(context, inks, parts);
        }

        if (view is not null)
            Marks(context, inks, viewer, view, dark, scale);
    }

    /// <summary>
    /// The arrow at the rim toward the edge turned to the Site, with the libration's amount (#207), and a ring and the name of each
    /// feature on the shadow line (#208), each on a dark patch so it reads over the lit and the unlit Moon alike.
    /// </summary>
    private void Marks(DrawingContext context, IReadOnlyDictionary<Ink, Color> inks, Viewer viewer, MoonView view, Color patch, double scale)
    {
        var ink = new SolidColorBrush(inks[Ink.Rim]);
        var under = new SolidColorBrush(patch, 0.78);
        var size = 11 / scale;      // 11 px on screen, whatever the picture's size

        // The mean centre sits opposite the edge turned toward us; the arrow points from the disc's centre to that edge.
        var (cx, cy, _) = viewer.Project(0, 0);
        var length = Math.Sqrt(cx * cx + cy * cy);
        if (view.LibrationDeg >= 0.05 && length > 1e-6)
        {
            var (dx, dy) = (-cx / length, -cy / length);
            Point At(double r, double side = 0) => new(dx * r - dy * side, dy * r + dx * side);
            // Outside the disc, so in the page's own text colour.
            var text = GetValue(Avalonia.Controls.Documents.TextElement.ForegroundProperty) ?? ink;
            var pen = new Pen(text, 2.2 / scale, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            var head = new StreamGeometry();
            using (var g = head.Open())
            {
                g.BeginFigure(At(113, -5), false);
                g.LineTo(At(120));
                g.LineTo(At(113, 5));
                g.EndFigure(false);
            }

            context.DrawLine(pen, At(103), At(120));
            context.DrawGeometry(null, pen, head);

            var amount = ThemeBrush.Text(this, view.LibrationDeg.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "°", size, text);
            // The amount beside the shaft, clear of the rim.
            var half = Math.Abs(-dy) * amount.Width / 2 + Math.Abs(dx) * amount.Height / 2;
            var centre = At(110, -(half + 4));
            context.DrawText(amount, new Point(centre.X - amount.Width / 2, centre.Y - amount.Height / 2));
        }

        // Each name goes to the unlit side of its ring, held apart from the one above so two near each other do not overlap.
        var features = (Terminator ?? Array.Empty<TerminatorFeature>())
            .Select(f => (f.Feature.Name, Point: viewer.Project(f.Feature.LonDeg, f.Feature.LatDeg)))
            .Where(f => f.Point.Z > 0).OrderBy(f => f.Point.Y).ToList();
        var leftOf = viewer.Axes(view.SubSolarLonDeg, view.SubSolarLatDeg).Right >= 0;
        var ring = new Pen(ink, 1.8 / scale);
        var ringHalo = new Pen(under, 4 / scale);
        var lastY = double.NegativeInfinity;
        foreach (var (name, (x, y, _)) in features)
        {
            context.DrawEllipse(null, ringHalo, new Point(x, y), 3.2, 3.2);
            context.DrawEllipse(null, ring, new Point(x, y), 3.2, 3.2);
            var text = ThemeBrush.Text(this, name, size, ink);
            var labelY = Math.Max(y, lastY + text.Height + 1 / scale);
            lastY = labelY;
            var anchor = new Point(leftOf ? x - 5 : x + 5, labelY);
            if (Math.Abs(labelY - y) > 0.5)
                context.DrawLine(new Pen(ink, 1 / scale), new Point(leftOf ? x - 3 : x + 3, y), anchor);
            var at = new Point(leftOf ? anchor.X - text.Width : anchor.X, anchor.Y - text.Height / 2);
            context.DrawRectangle(under, null, new Rect(at.X - 1.5, at.Y, text.Width + 3, text.Height), 1.5, 1.5);
            context.DrawText(text, at);
        }
    }

    /// <summary>
    /// The lit part: a half disc on the Sun's side and the terminator, an ellipse whose width follows the fraction, turned by
    /// <paramref name="turnDeg"/> (0 lights the right side, as a waxing Moon; positive turns clockwise on screen).
    /// </summary>
    public static Geometry Lit(double fraction, bool waning, double turnDeg = 0)
    {
        var rx = Math.Abs(1 - 2 * fraction) * 99;
        var (c, s) = (Math.Cos(turnDeg * Rad), Math.Sin(turnDeg * Rad));
        Point Turn(double x, double y) => new(x * c - y * s, x * s + y * c);
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(Turn(0, -99), true);
            g.ArcTo(Turn(0, 99), new Size(99, 99), 0, false, waning ? SweepDirection.CounterClockwise : SweepDirection.Clockwise);
            var gibbous = fraction > 0.5;
            g.ArcTo(Turn(0, -99), new Size(Math.Max(0.01, rx), 99), turnDeg, false,
                gibbous ^ waning ? SweepDirection.Clockwise : SweepDirection.CounterClockwise);
            g.EndFigure(true);
        }

        return geometry;
    }

    private static void Draw(DrawingContext context, IReadOnlyDictionary<Ink, Color> inks, IReadOnlyList<Part> parts)
    {
        foreach (var part in parts)
        {
            using var _ = context.PushOpacity(part.Opacity);
            var fill = part.Fill is { } f ? new SolidColorBrush(inks[f]) : null;
            var pen = part.Stroke is { } s
                ? new Pen(new SolidColorBrush(inks[s]), part.Width, lineCap: part.Round ? PenLineCap.Round : PenLineCap.Flat, lineJoin: PenLineJoin.Round)
                : null;
            context.DrawGeometry(fill, pen, part.Shape);
        }
    }

    // --- The near side, from selenographic coordinates (longitude east positive, latitude north positive).

    /// <summary>The point <paramref name="distance"/> degrees from a place along a bearing (from north, clockwise toward east).</summary>
    private static (double Lon, double Lat) Toward(double lon, double lat, double bearing, double distance)
    {
        double la1 = lat * Math.PI / 180, lo1 = lon * Math.PI / 180, b = bearing * Math.PI / 180, d = distance * Math.PI / 180;
        var la2 = Math.Asin(Math.Sin(la1) * Math.Cos(d) + Math.Cos(la1) * Math.Sin(d) * Math.Cos(b));
        var lo2 = lo1 + Math.Atan2(Math.Sin(b) * Math.Sin(d) * Math.Cos(la1), Math.Cos(d) - Math.Sin(la1) * Math.Sin(la2));
        return (lo2 * 180 / Math.PI, la2 * 180 / Math.PI);
    }

    private static Geometry? Patch(Viewer viewer, double lon, double lat, double radius, int sides = 28)
    {
        var points = Enumerable.Range(0, sides).Select(i => Toward(lon, lat, 360.0 * i / sides, radius))
            .Select(p => viewer.Project(p.Lon, p.Lat)).Where(p => p.Z > -0.02).ToList();
        return points.Count < 3 ? null : Line(points.Select(p => new Point(p.X, p.Y)), closed: true);
    }

    private static StreamGeometry Line(IEnumerable<Point> points, bool closed)
    {
        var geometry = new StreamGeometry();
        using var g = geometry.Open();
        var first = true;
        foreach (var p in points)
        {
            if (first)
                g.BeginFigure(p, closed);
            else
                g.LineTo(p);
            first = false;
        }

        if (!first)
            g.EndFigure(closed);
        return geometry;
    }

    // Maria as overlapping patches (centre longitude, latitude, radius in degrees); the darker group second.
    private static readonly (double Lon, double Lat, double R)[] Maria =
    {
        (-16, 33, 17), (-24, 38, 9), (-8, 28, 8), (17, 28, 10), (59, 17, 7), (51, -8, 8), (47, -2, 6), (34, -15, 5),
        (-17, -21, 10), (-12, -15, 7), (-39, -24, 6), (-30, 8, 7), (-23, -10, 5), (4, 13, 4), (1, 2, 3), (-9, 11, 3),
        (0, 26, 3), (29, 38, 4), (-32, 44, 4), (87, -1, 5), (86, 13, 4), (84, -47, 5), (81, 57, 4), (65, 1, 2), (68, 7, 2.5), (67, 22, 2),
    };

    private static readonly (double Lon, double Lat, double R)[] DarkMaria =
    {
        (31, 8, 10), (24, 4, 7), (38, 12, 6), (-57, 18, 12), (-50, 5, 12), (-45, -5, 10), (-60, 30, 8), (-40, 15, 9), (-68, -5, 2.6),
    };

    // Named craters: Tycho, Copernicus, Kepler, Aristarchus, Plato, Archimedes, Aristoteles, Eudoxus, Posidonius, Proclus, Langrenus,
    // Petavius, Theophilus, Cyrillus, Catharina, Ptolemaeus, Alphonsus, Arzachel, Clavius, Maginus, Longomontanus, Gassendi, Schickard,
    // Grimaldi, Bullialdus, Eratosthenes and four smaller ones. Kind: r rimmed, f dark flooded floor, b bright.
    private static readonly (double Lon, double Lat, double R, char Kind)[] Craters =
    {
        (-11, -43, 1.4, 'r'), (-20, 10, 1.6, 'r'), (-38, 8, 0.6, 'b'), (-47, 24, 0.7, 'b'), (-9, 51, 1.7, 'f'), (-4, 30, 1.4, 'f'),
        (17, 50, 1.5, 'r'), (16, 44, 1.1, 'r'), (30, 32, 1.5, 'f'), (47, 16, 0.5, 'b'), (61, -9, 2.2, 'r'), (60, -25, 3.0, 'r'),
        (26, -11, 1.7, 'r'), (24, -13, 1.6, 'r'), (23, -18, 1.7, 'r'), (-2, -9, 2.6, 'f'), (-3, -13, 1.9, 'r'), (-2, -18, 1.6, 'r'),
        (-14, -58, 3.8, 'r'), (-6, -50, 2.7, 'r'), (-21, -50, 2.4, 'r'), (-40, -17, 1.9, 'f'), (-55, -44, 3.8, 'f'), (-68, -5, 2.9, 'f'),
        (-22, -21, 1.0, 'r'), (-11, 15, 1.0, 'r'), (9, -2, 0.9, 'r'), (39, -4, 0.8, 'r'), (-31, -2, 0.7, 'r'), (12, 6, 0.6, 'b'),
    };

    // Ray systems: centre, ray count, shortest and longest ray in degrees (Tycho, Copernicus, Kepler, Proclus, Aristarchus).
    private static readonly ((double Lon, double Lat) At, int Count, double Min, double Max)[] Rays =
    {
        ((-11, -43), 14, 25, 70), ((-20, 10), 10, 10, 26), ((-38, 8), 7, 6, 15), ((47, 16), 5, 6, 14), ((-47, 24), 5, 4, 10),
    };

    // Mountain ranges: Apennines, Alps, Caucasus and two short ones on Imbrium's rim.
    private static readonly (double Lon, double Lat)[][] Ranges =
    {
        new[] { (-8.0, 20.0), (-4.0, 23.0), (-1.0, 26.0), (1.0, 29.0), (3.0, 32.0) }, new[] { (-4.0, 46.0), (0.0, 48.0), (4.0, 49.0) },
        new[] { (8.0, 36.0), (9.0, 39.0), (10.0, 42.0) }, new[] { (-22.0, 49.0), (-17.0, 47.0) }, new[] { (-36.0, 44.0), (-30.0, 47.0) },
    };

    private static bool InMare(double lon, double lat) =>
        Maria.Concat(DarkMaria).Any(m => Math.Sqrt((lon - m.Lon) * (lon - m.Lon) + (lat - m.Lat) * (lat - m.Lat)) < m.R + 1);

    private static IReadOnlyList<Part> Build(Viewer viewer)
    {
        var Project = viewer.Project;
        var parts = new List<Part> { new(new EllipseGeometry(new Rect(-99, -99, 198, 198)), Ink.Highland) };
        var random = new Random(7);     // fixed, so the Moon looks the same every time

        for (var i = 0; i < 70; i++)    // highland mottling
        {
            double lon = random.NextDouble() * 180 - 90, lat = random.NextDouble() * 150 - 75, r = 3 + random.NextDouble() * 6;
            if (!InMare(lon, lat) && Patch(viewer, lon, lat, r, 14) is { } p)
                parts.Add(new Part(p, Ink.Mottle, Opacity: 0.5));
        }

        foreach (var (group, ink) in new[] { (Maria, Ink.Mare), (DarkMaria, Ink.DarkMare) })
            foreach (var (lon, lat, r) in group)
                if (Patch(viewer, lon, lat, r) is { } p)
                    parts.Add(new Part(p, ink, ink, 5));    // a round stroke of the same ink closes the notches between patches

        // Mare Frigoris: one band along latitude 56 in the north.
        var band = Enumerable.Range(0, 20).Select(i => -50 + 5 * i).Select(lon => Project(lon, 56 + 2 * Math.Sin(lon / 25.0))).Select(p => new Point(p.X, p.Y));
        parts.Add(new Part(Line(band, closed: false), null, Ink.Mare, 5.5, 0.9, Round: true));

        foreach (var ((lon, lat), count, min, max) in Rays)
            for (var i = 0; i < count; i++)
            {
                double bearing = 360.0 * i / count + random.NextDouble() * 20 - 10, length = min + random.NextDouble() * (max - min);
                var points = Enumerable.Range(0, 7).Select(t => Toward(lon, lat, bearing, length * t / 6)).Select(q => Project(q.Lon, q.Lat))
                    .Where(q => q.Z > 0).Select(q => new Point(q.X, q.Y)).ToList();
                if (points.Count > 1)
                    parts.Add(new Part(Line(points, closed: false), null, Ink.Rim, 1.1, 0.42, Round: true));
            }

        foreach (var range in Ranges)
        {
            var ridge = range.Select(r => Project(r.Item1, r.Item2)).Select(p => new Point(p.X, p.Y)).ToList();
            parts.Add(new Part(Line(ridge.Select(p => new Point(p.X + 1.1, p.Y + 0.5)), closed: false), null, Ink.Shadow, 2.2, 0.8, Round: true));
            parts.Add(new Part(Line(ridge, closed: false), null, Ink.Rim, 0.9, 0.85, Round: true));
        }

        for (var i = 0; i < 120; i++)   // small highland craters, lit from the right: the rim's light on the left inside
        {
            double lon = random.NextDouble() * 180 - 90, lat = random.NextDouble() * 160 - 80, size = 0.6 + random.NextDouble() * 1.6;
            var (x, y, z) = Project(lon, lat);
            if (InMare(lon, lat) || z < 0.15)
                continue;
            var r = size * (0.5 + 0.5 * z);
            parts.Add(new Part(new EllipseGeometry(new Rect(x - r, y - r, 2 * r, 2 * r)), Ink.Shadow, Opacity: 0.7));
            parts.Add(new Part(new EllipseGeometry(new Rect(x - r * 0.35 - r * 0.6, y - r * 0.6, r * 1.2, r * 1.2)), Ink.Rim, Opacity: 0.55));
        }

        foreach (var (lon, lat, size, kind) in Craters)
        {
            var (x, y, z) = Project(lon, lat);
            if (z < 0.05)
                continue;
            // Foreshortened toward the limb as seen: across by the cosine of the seen longitude, up by that of the seen latitude.
            var (right, up, depth) = viewer.Axes(lon, lat);
            double rx = size * 1.73 * Math.Max(0.25, depth / Math.Sqrt(depth * depth + right * right)), ry = size * 1.73 * Math.Max(0.25, Math.Sqrt(1 - up * up));
            var outline = new EllipseGeometry(new Rect(x - rx, y - ry, 2 * rx, 2 * ry));
            if (kind == 'b')
            {
                parts.Add(new Part(outline, Ink.Rim));
                continue;
            }

            parts.Add(new Part(outline, kind == 'f' ? Ink.Floor : Ink.Shadow, Ink.Rim, 0.9));
            if (kind == 'r')
                parts.Add(new Part(new EllipseGeometry(new Rect(x - rx * 0.25 - rx * 0.7, y - ry * 0.85, rx * 1.4, ry * 1.7)), Ink.Highland, Opacity: 0.85));
        }

        parts.Add(new Part(new EllipseGeometry(new Rect(-99, -99, 198, 198)), null, Ink.Rim, 0.8, 0.5));
        return parts;
    }
}
