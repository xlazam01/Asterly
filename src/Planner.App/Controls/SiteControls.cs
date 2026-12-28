using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Planner.App.Theme;
using Planner.Core;
using Planner.Data;
using Planner.Engine;
using SkiaSharp;

namespace Planner.App.Controls;

/// <summary>
/// The Site's Stellarium photo landscape made ready to draw: the strip (azimuth 0 to 360 left to right, altitude 0 to the strip's top)
/// and the dome (the sky seen from below, zenith in the middle, north up and east left). Made once per photo, strip top and mode on a
/// background thread; at night the photo becomes its brightness in red alone (ADR 0005).
/// </summary>
internal static class LandscapePhoto
{
    public const int DomeSize = 900;
    private const int StripWidth = 1440;
    private const int StripPixelsPerDegree = 8;

    private static readonly Dictionary<string, Task<(Bitmap Strip, Bitmap Dome)?>> Made = new();

    public static Task<(Bitmap Strip, Bitmap Dome)?> For(StellariumLandscape landscape, double stripTopDeg, bool night)
    {
        var stamp = File.Exists(landscape.ImagePath) ? File.GetLastWriteTimeUtc(landscape.ImagePath).Ticks : 0;
        var key = $"{landscape.ImagePath}|{stamp}|{stripTopDeg}|{night}";
        lock (Made)
        {
            if (!Made.TryGetValue(key, out var task))
                Made[key] = task = Task.Run(() => Make(landscape, stripTopDeg, night));
            return task;
        }
    }

    private static (Bitmap Strip, Bitmap Dome)? Make(StellariumLandscape landscape, double stripTopDeg, bool night)
    {
        using var decoded = SKBitmap.Decode(landscape.ImagePath);
        if (decoded is null)
            return null;
        using var source = decoded.Copy(SKColorType.Bgra8888);
        var width = source.Width;
        var height = source.Height;
        var pixels = new byte[width * height * 4];
        Marshal.Copy(source.GetPixels(), pixels, 0, pixels.Length);

        // The source pixel at an azimuth and altitude, nearest, transparent outside the photo.
        uint At(double azimuth, double altitude)
        {
            if (altitude > landscape.TopDeg || altitude < landscape.BottomDeg)
                return 0;
            var x = (int)landscape.ColumnAt(azimuth, width) % width;
            var y = Math.Clamp((int)((landscape.TopDeg - altitude) / (landscape.TopDeg - landscape.BottomDeg) * height), 0, height - 1);
            var i = (y * width + x) * 4;
            return Pixel(pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3], night);
        }

        var stripHeight = (int)(stripTopDeg * StripPixelsPerDegree);
        var strip = new uint[StripWidth * stripHeight];
        for (var y = 0; y < stripHeight; y++)
            for (var x = 0; x < StripWidth; x++)
                strip[y * StripWidth + x] = At(x * 360.0 / StripWidth, stripTopDeg - (y + 0.5) / StripPixelsPerDegree);

        var dome = new uint[DomeSize * DomeSize];
        const double radius = DomeSize / 2.0;
        for (var y = 0; y < DomeSize; y++)
            for (var x = 0; x < DomeSize; x++)
            {
                var dx = x + 0.5 - radius;
                var dy = y + 0.5 - radius;
                var r = Math.Sqrt(dx * dx + dy * dy) / radius;
                if (r > 1)
                    continue;
                var azimuth = Math.Atan2(-dx, -dy) * 180 / Math.PI;
                dome[y * DomeSize + x] = At((azimuth + 360) % 360, 90 * (1 - r));
            }

        return (ToBitmap(strip, StripWidth, stripHeight), ToBitmap(dome, DomeSize, DomeSize));
    }

    private static readonly Dictionary<string, Task<IReadOnlyList<HorizonPoint>?>> Skylines = new();

    /// <summary>The photo's skyline (#296), read once per photo on a background thread; null when the photo cannot be decoded.</summary>
    public static Task<IReadOnlyList<HorizonPoint>?> SkylineFor(StellariumLandscape landscape)
    {
        var stamp = File.Exists(landscape.ImagePath) ? File.GetLastWriteTimeUtc(landscape.ImagePath).Ticks : 0;
        var key = $"{landscape.ImagePath}|{stamp}";
        lock (Skylines)
        {
            if (!Skylines.TryGetValue(key, out var task))
                Skylines[key] = task = Task.Run(() => Skyline(landscape));
            return task;
        }
    }

    private static IReadOnlyList<HorizonPoint>? Skyline(StellariumLandscape landscape)
    {
        using var decoded = SKBitmap.Decode(landscape.ImagePath);
        if (decoded is null)
            return null;
        using var source = decoded.Copy(SKColorType.Alpha8);
        var alpha = new byte[source.RowBytes * source.Height];
        Marshal.Copy(source.GetPixels(), alpha, 0, alpha.Length);
        if (source.RowBytes != source.Width)
            alpha = Enumerable.Range(0, source.Height).SelectMany(y => alpha.Skip(y * source.RowBytes).Take(source.Width)).ToArray();
        return landscape.Skyline(alpha, source.Width, source.Height);
    }

    /// <summary>Night keeps the photo well under the text's brightness, so it does not light up the screen at the telescope.</summary>
    private const double NightBrightness = 0.45;

    /// <summary>Premultiplied BGRA; at night the brightness alone, in red, dimmed.</summary>
    internal static uint Pixel(byte b, byte g, byte r, byte a, bool night)
    {
        if (night)
        {
            var luminance = (byte)ChartMath.Clamp(NightBrightness * (0.2126 * r + 0.7152 * g + 0.0722 * b), 0, 255);
            (r, g, b) = (luminance, 0, 0);
        }

        uint Pre(byte c) => (uint)(c * a / 255);
        return Pre(b) | Pre(g) << 8 | Pre(r) << 16 | (uint)a << 24;
    }

    internal static Bitmap ToBitmap(uint[] pixels, int width, int height)
    {
        var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var buffer = bitmap.Lock();
        for (var y = 0; y < height; y++)
            Marshal.Copy((int[])(object)pixels, y * width, buffer.Address + y * buffer.RowBytes, width);
        return bitmap;
    }
}

/// <summary>Shared by the strip and the dome: the photo for the current mode, loaded in the background and drawn when ready.</summary>
public abstract class LandscapeControl : Control
{
    public static readonly StyledProperty<StellariumLandscape?> LandscapeProperty =
        AvaloniaProperty.Register<LandscapeControl, StellariumLandscape?>(nameof(Landscape));
    public static readonly StyledProperty<double> StripTopProperty = AvaloniaProperty.Register<LandscapeControl, double>(nameof(StripTop), 45);

    static LandscapeControl()
    {
        LandscapeProperty.Changed.AddClassHandler<LandscapeControl>((c, _) => c.LoadPhoto());
        StripTopProperty.Changed.AddClassHandler<LandscapeControl>((c, _) => c.LoadPhoto());
    }

    protected LandscapeControl() => ActualThemeVariantChanged += (_, _) => { LoadPhoto(); InvalidateVisual(); };

    /// <summary>The Site's Stellarium landscape; none draws the limit alone.</summary>
    public StellariumLandscape? Landscape { get => GetValue(LandscapeProperty); set => SetValue(LandscapeProperty, value); }

    /// <summary>The altitude at the strip's top edge in degrees.</summary>
    public double StripTop { get => GetValue(StripTopProperty); set => SetValue(StripTopProperty, value); }

    public static readonly StyledProperty<IReadOnlyList<HorizonOutline>?> HistoryProperty =
        AvaloniaProperty.Register<LandscapeControl, IReadOnlyList<HorizonOutline>?>(nameof(History));
    public static readonly StyledProperty<IReadOnlyList<LightDome>?> LightDomesProperty =
        AvaloniaProperty.Register<LandscapeControl, IReadOnlyList<LightDome>?>(nameof(LightDomes));

    /// <summary>The Site's other dated horizons (#213), drawn as dashed outlines under the limit in effect.</summary>
    public IReadOnlyList<HorizonOutline>? History { get => GetValue(HistoryProperty); set => SetValue(HistoryProperty, value); }

    /// <summary>Where light pollution glows over the horizon (#215).</summary>
    public IReadOnlyList<LightDome>? LightDomes { get => GetValue(LightDomesProperty); set => SetValue(LightDomesProperty, value); }

    protected (Bitmap Strip, Bitmap Dome)? Photo { get; private set; }

    /// <summary>Whether the photo for the current mode is loaded and drawn.</summary>
    public bool HasPhoto => Photo is not null;

    /// <summary>An open line through the points, placed by <paramref name="at"/> (azimuth, altitude).</summary>
    protected static StreamGeometry Line(IReadOnlyList<HorizonPoint> points, Func<double, double, Point> at)
    {
        var line = new StreamGeometry();
        using var g = line.Open();
        g.BeginFigure(at(points[0].AzimuthDeg, points[0].AltitudeDeg), false);
        foreach (var p in points.Skip(1))
            g.LineTo(at(p.AzimuthDeg, p.AltitudeDeg));
        g.EndFigure(false);
        return line;
    }

    /// <summary>A light dome's azimuth range, from its start clockwise, in degrees.</summary>
    protected static (double From, double To) Span(LightDome dome) => (dome.AzimuthDeg - dome.WidthDeg / 2, dome.AzimuthDeg + dome.WidthDeg / 2);

    /// <summary>A label with a dark outline behind it, so it reads over the photo and the ground.</summary>
    protected void Label(DrawingContext context, FormattedText text, Point at)
    {
        var halo = text.BuildGeometry(at);
        if (halo is not null)
            context.DrawGeometry(null, new Pen(ThemeBrush.Get(this, "AsterlyTickShadowBrush"), 3, lineJoin: PenLineJoin.Round), halo);
        context.DrawText(text, at);
    }

    protected Pen HistoryPen() => new(ThemeBrush.Get(this, "AsterlyDimBrush"), 1.2, new DashStyle(new double[] { 5, 3 }, 0));

    protected Pen MeridianPen() => new(ThemeBrush.Get(this, "AsterlyGridBrush"), 1, new DashStyle(new double[] { 8, 4 }, 0));

    protected bool Night => ActualThemeVariant == NightPalette.Variant;

    private int _photoRequest;

    /// <summary>The strip's top the shown photo was made for; it always equals <see cref="StripTop"/> once the photo is drawn.</summary>
    public double? PhotoStripTop { get; private set; }

    private async void LoadPhoto()
    {
        Photo = null;
        PhotoStripTop = null;
        var request = ++_photoRequest;
        if (Landscape is not { } landscape)
            return;
        var top = StripTop;
        var made = await LandscapePhoto.For(landscape, top, Night);
        // Only the latest request is drawn: an earlier one that finishes later (the default top, before the binding gives the real one)
        // would stretch a strip made for another top over this chart's altitudes (#226).
        if (request == _photoRequest)
        {
            Photo = made;
            PhotoStripTop = top;
            InvalidateVisual();
        }
    }
}

/// <summary>
/// The limit round the compass (#109), N to N: the photo behind it when the Site has one, the ground below the limit filled, the limit
/// line on top (the Horizon raised to the floor), altitude lines every 15 degrees, and the flat minimum altitude dashed only where it
/// applies (no Horizon, PICK-006), so one limit is drawn (#252).
/// </summary>
public sealed class HorizonChart : LandscapeControl
{
    public static readonly StyledProperty<IReadOnlyList<HorizonPoint>?> ProfileProperty =
        AvaloniaProperty.Register<HorizonChart, IReadOnlyList<HorizonPoint>?>(nameof(Profile));
    public static readonly StyledProperty<double?> MinimumProperty = AvaloniaProperty.Register<HorizonChart, double?>(nameof(Minimum));

    public static readonly StyledProperty<SiteComparison?> ComparisonProperty = AvaloniaProperty.Register<HorizonChart, SiteComparison?>(nameof(Comparison));

    static HorizonChart() => AffectsRender<HorizonChart>(ProfileProperty, MinimumProperty, StripTopProperty, HistoryProperty, LightDomesProperty, ComparisonProperty);

    /// <summary>Another Site's limit drawn over this one (#219), with its name.</summary>
    public SiteComparison? Comparison { get => GetValue(ComparisonProperty); set => SetValue(ComparisonProperty, value); }

    public IReadOnlyList<HorizonPoint>? Profile { get => GetValue(ProfileProperty); set => SetValue(ProfileProperty, value); }

    /// <summary>The flat minimum altitude in degrees while it applies; null when a Horizon replaces it.</summary>
    public double? Minimum { get => GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }

    private const double Labels = 16;
    private const double Axis = 28;

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 720 : availableSize.Width, 220);

    public override void Render(DrawingContext context)
    {
        var plot = new Rect(Axis, 0, Math.Max(1, Bounds.Width - Axis), Math.Max(1, Bounds.Height - Labels));
        var top = Math.Max(1, StripTop);
        var dim = ThemeBrush.Get(this, "AsterlyDimBrush");
        Point P(double azimuth, double altitude) =>
            new(plot.X + plot.Width * azimuth / 360, plot.Y + plot.Height * (1 - ChartMath.Clamp(altitude, 0, top) / top));

        context.DrawRectangle(ThemeBrush.Get(this, "AsterlyTrackBrush"), null, plot, 3, 3);
        if (Photo is { } photo)
            context.DrawImage(photo.Strip, new Rect(photo.Strip.Size), plot);

        // Light domes (#215): a band over the whole height where the glow is, its name at the top; split where it crosses north.
        var warning = ThemeBrush.Get(this, "AsterlyWarningBrush");
        foreach (var dome in LightDomes ?? Array.Empty<LightDome>())
        {
            var (from, to) = Span(dome);
            foreach (var (a, b) in new[] { (from, to), (from - 360, to - 360), (from + 360, to + 360) })
            {
                var left = Math.Max(0, a);
                var right = Math.Min(360, b);
                if (right <= left)
                    continue;
                var band = new Rect(P(left, top).X, plot.Y, P(right, top).X - P(left, top).X, plot.Height);
                using (context.PushOpacity(0.18))
                    context.DrawRectangle(warning, null, band);
                context.DrawLine(new Pen(warning, 1), band.TopLeft, band.BottomLeft);
                context.DrawLine(new Pen(warning, 1), band.TopRight, band.BottomRight);
            }

            var label = ThemeBrush.Text(this, dome.Name, 11, warning);
            var x = P(((dome.AzimuthDeg % 360) + 360) % 360, top).X - label.Width / 2;
            Label(context, label, new Point(ChartMath.Clamp(x, plot.X, plot.Right - label.Width), plot.Y + 2));
        }

        // The meridian (#217): where targets cross it and a German mount flips.
        foreach (var azimuth in new[] { 0.0, 180.0, 360.0 })
            context.DrawLine(MeridianPen(), P(azimuth, top), P(azimuth, 0));

        if (Profile is { Count: > 1 } profile)
        {
            var ground = new StreamGeometry();
            using (var g = ground.Open())
            {
                g.BeginFigure(P(0, 0), true);
                foreach (var p in profile)
                    g.LineTo(P(p.AzimuthDeg, p.AltitudeDeg));
                g.LineTo(P(360, 0));
                g.EndFigure(true);
            }

            // Over the photo the ground stays visible: a light veil and the line; without it the ground is filled as terrain.
            using (context.PushOpacity(Photo is null ? 0.85 : 0.25))
                context.DrawGeometry(ThemeBrush.Get(this, "AsterlyTerrainBrush"), null, ground);
            var line = new StreamGeometry();
            using (var g = line.Open())
            {
                g.BeginFigure(P(profile[0].AzimuthDeg, profile[0].AltitudeDeg), false);
                foreach (var p in profile.Skip(1))
                    g.LineTo(P(p.AzimuthDeg, p.AltitudeDeg));
                g.EndFigure(false);
            }

            context.DrawGeometry(null, new Pen(ThemeBrush.Get(this, "AsterlyTickShadowBrush"), 4), line);
            context.DrawGeometry(null, new Pen(ThemeBrush.Get(this, "AsterlyHorizonBrush"), 2), line);
        }

        // Older horizons (#213) as dashed outlines with their dates; the other Site of a comparison (#219) as a line in its own colour.
        foreach (var outline in History ?? Array.Empty<HorizonOutline>())
        {
            context.DrawGeometry(null, HistoryPen(), Line(outline.Points, P));
            var high = outline.Points.MaxBy(p => p.AltitudeDeg)!;
            Label(context, ThemeBrush.Text(this, outline.Label, 10, dim), P(high.AzimuthDeg, high.AltitudeDeg) + new Point(4, -14));
        }

        if (Comparison is { } other)
        {
            var brush = ThemeBrush.Get(this, "AsterlyLineBrush");
            context.DrawGeometry(null, new Pen(brush, 2, new DashStyle(new double[] { 2, 2 }, 0)), Line(other.Limit, P));
            var high = other.Limit.MaxBy(p => p.AltitudeDeg)!;
            Label(context, ThemeBrush.Text(this, other.Name, 11, brush), P(high.AzimuthDeg, high.AltitudeDeg) + new Point(4, -16));
        }

        var grid = new Pen(ThemeBrush.Get(this, "AsterlyGridBrush"), 1);
        for (var altitude = 15.0; altitude < top; altitude += 15)
            context.DrawLine(grid, P(0, altitude), P(360, altitude));
        for (var altitude = 0.0; altitude <= top; altitude += 15)
        {
            var label = ThemeBrush.Text(this, $"{altitude:0}°", 11, dim);
            context.DrawText(label, new Point(Axis - label.Width - 4, ChartMath.Clamp(P(0, altitude).Y - label.Height / 2, 0, plot.Bottom - label.Height)));
        }

        if (Minimum is { } minimum)
        {
            context.DrawLine(new Pen(dim, 1, new DashStyle(new double[] { 4, 3 }, 0)), P(0, minimum), P(360, minimum));
            var label = ThemeBrush.Text(this, $"minimum {minimum:0}°", 11, dim);
            context.DrawText(label, new Point(plot.X + 4, Math.Max(0, P(0, minimum).Y - label.Height - 2)));
        }

        var meridian = ThemeBrush.Text(this, "meridian", 10, dim);
        context.DrawText(meridian, new Point(P(180, 0).X + 4, plot.Bottom - meridian.Height - 2));

        var names = new[] { "N", "NE", "E", "SE", "S", "SW", "W", "NW", "N" };
        for (var i = 0; i < names.Length; i++)
        {
            var label = ThemeBrush.Text(this, names[i], 11, dim);
            var x = ChartMath.Clamp(P(i * 45, 0).X - label.Width / 2, plot.X, plot.Right - label.Width);
            context.DrawText(label, new Point(x, plot.Bottom + 2));
        }
    }
}

/// <summary>
/// The whole sky over the Site as seen lying on your back with your head to the north: the zenith in the middle, the horizon at the
/// edge, north up and east left. The photo (when there is one) at the edge, the ground under the limit, rings at 30 and 60 degrees,
/// the celestial pole and equator, and the current target's daily circle: solid where it clears the limit, dotted where it is behind.
/// </summary>
public sealed class SkyDome : LandscapeControl
{
    public static readonly StyledProperty<IReadOnlyList<HorizonPoint>?> ProfileProperty =
        AvaloniaProperty.Register<SkyDome, IReadOnlyList<HorizonPoint>?>(nameof(Profile));
    public static readonly StyledProperty<HorizonPoint?> PoleProperty = AvaloniaProperty.Register<SkyDome, HorizonPoint?>(nameof(Pole));
    public static readonly StyledProperty<IReadOnlyList<HorizonPoint>?> EquatorProperty =
        AvaloniaProperty.Register<SkyDome, IReadOnlyList<HorizonPoint>?>(nameof(Equator));
    public static readonly StyledProperty<ReachMarker?> MarkerProperty = AvaloniaProperty.Register<SkyDome, ReachMarker?>(nameof(Marker));

    public static readonly StyledProperty<NightPath?> TargetPathProperty = AvaloniaProperty.Register<SkyDome, NightPath?>(nameof(TargetPath));
    public static readonly StyledProperty<NightPath?> MoonPathProperty = AvaloniaProperty.Register<SkyDome, NightPath?>(nameof(MoonPath));

    static SkyDome() => AffectsRender<SkyDome>(
        ProfileProperty, PoleProperty, EquatorProperty, MarkerProperty, TargetPathProperty, MoonPathProperty, HistoryProperty, LightDomesProperty);

    /// <summary>Tonight's path of the current target (#212), dusk to dawn, with its hours.</summary>
    public NightPath? TargetPath { get => GetValue(TargetPathProperty); set => SetValue(TargetPathProperty, value); }

    /// <summary>Tonight's path of the Moon (#212), dusk to dawn.</summary>
    public NightPath? MoonPath { get => GetValue(MoonPathProperty); set => SetValue(MoonPathProperty, value); }

    public IReadOnlyList<HorizonPoint>? Profile { get => GetValue(ProfileProperty); set => SetValue(ProfileProperty, value); }

    public HorizonPoint? Pole { get => GetValue(PoleProperty); set => SetValue(PoleProperty, value); }

    public IReadOnlyList<HorizonPoint>? Equator { get => GetValue(EquatorProperty); set => SetValue(EquatorProperty, value); }

    public ReachMarker? Marker { get => GetValue(MarkerProperty); set => SetValue(MarkerProperty, value); }

    private const double Edge = 20;

    protected override Size MeasureOverride(Size availableSize)
    {
        var side = double.IsInfinity(availableSize.Width) ? 480 : Math.Min(availableSize.Width, 620);
        return new Size(side, side);
    }

    public override void Render(DrawingContext context)
    {
        var side = Math.Min(Bounds.Width, Bounds.Height);
        var radius = side / 2 - Edge;
        if (radius <= 0)
            return;
        var centre = new Point(Bounds.Width / 2, side / 2);
        Point P(double azimuth, double altitude)
        {
            var r = radius * (90 - altitude) / 90;
            var a = azimuth * Math.PI / 180;
            return new Point(centre.X - r * Math.Sin(a), centre.Y - r * Math.Cos(a));
        }

        var dim = ThemeBrush.Get(this, "AsterlyDimBrush");
        var sky = new EllipseGeometry(new Rect(centre.X - radius, centre.Y - radius, 2 * radius, 2 * radius));
        context.DrawGeometry(ThemeBrush.Get(this, "AsterlyTrackBrush"), null, sky);
        if (Photo is { } photo)
            using (context.PushGeometryClip(sky))
                context.DrawImage(photo.Dome, new Rect(photo.Dome.Size), new Rect(centre.X - radius, centre.Y - radius, 2 * radius, 2 * radius));

        if (Profile is { Count: > 1 } profile)
        {
            // The ground: the ring between the horizon's edge and the limit, drawn as one shape with the sky cut out.
            var limit = new StreamGeometry();
            using (var g = limit.Open())
            {
                g.BeginFigure(P(profile[0].AzimuthDeg, profile[0].AltitudeDeg), true);
                foreach (var p in profile.Skip(1))
                    g.LineTo(P(p.AzimuthDeg, p.AltitudeDeg));
                g.EndFigure(true);
            }

            var ground = new CombinedGeometry(GeometryCombineMode.Exclude, sky, limit);
            using (context.PushOpacity(Photo is null ? 0.85 : 0.25))
                context.DrawGeometry(ThemeBrush.Get(this, "AsterlyTerrainBrush"), null, ground);
            context.DrawGeometry(null, new Pen(ThemeBrush.Get(this, "AsterlyTickShadowBrush"), 4), limit);
            context.DrawGeometry(null, new Pen(ThemeBrush.Get(this, "AsterlyHorizonBrush"), 2), limit);
        }

        // Light domes (#215): a band round the edge of the sky where the glow is, its name just inside.
        var warning = ThemeBrush.Get(this, "AsterlyWarningBrush");
        foreach (var dome in LightDomes ?? Array.Empty<LightDome>())
        {
            var (from, to) = Span(dome);
            var band = new StreamGeometry();
            using (var g = band.Open())
            {
                g.BeginFigure(P(from, 0), true);
                for (var az = from; az <= to; az += 2)
                    g.LineTo(P(az, 0));
                g.LineTo(P(to, 0));
                for (var az = to; az >= from; az -= 2)
                    g.LineTo(P(az, 20));
                g.LineTo(P(from, 20));
                g.EndFigure(true);
            }

            using (context.PushOpacity(0.35))
                context.DrawGeometry(warning, null, band);
            context.DrawGeometry(null, new Pen(warning, 1), band);
            var label = ThemeBrush.Text(this, dome.Name, 11, warning);
            var at = P(dome.AzimuthDeg, 26);
            Label(context, label, new Point(at.X - label.Width / 2, at.Y - label.Height / 2));
        }

        var grid = new Pen(ThemeBrush.Get(this, "AsterlyGridBrush"), 1, new DashStyle(new double[] { 2, 4 }, 0));
        foreach (var altitude in new[] { 30.0, 60.0 })
        {
            var r = radius * (90 - altitude) / 90;
            context.DrawEllipse(null, grid, centre, r, r);
            var label = ThemeBrush.Text(this, $"{altitude:0}°", 10, dim);
            context.DrawText(label, new Point(centre.X + 3, centre.Y - r + 1));
        }

        context.DrawEllipse(dim, null, centre, 1.5, 1.5);
        context.DrawLine(MeridianPen(), P(0, 0), P(180, 0));

        foreach (var outline in History ?? Array.Empty<HorizonOutline>())
            context.DrawGeometry(null, new Pen(dim, 1.2, new DashStyle(new double[] { 1, 3 }, 0)), Line(outline.Points, P));

        if (Equator is { Count: > 1 } equator)
        {
            DrawPath(context, equator, P, new Pen(dim, 1, new DashStyle(new double[] { 6, 4 }, 0)), null);
            var crossing = equator.MaxBy(p => p.AltitudeDeg)!;
            if (crossing.AltitudeDeg > 0)
                Label(context, ThemeBrush.Text(this, "equator", 10, dim), P(crossing.AzimuthDeg, crossing.AltitudeDeg) + new Point(4, 2));
        }

        if (Pole is { } pole && pole.AltitudeDeg > 0)
        {
            var at = P(pole.AzimuthDeg, pole.AltitudeDeg);
            var pen = new Pen(dim, 1.2);
            context.DrawLine(pen, at + new Point(-5, 0), at + new Point(5, 0));
            context.DrawLine(pen, at + new Point(0, -5), at + new Point(0, 5));
            context.DrawText(ThemeBrush.Text(this, "pole", 10, dim), at + new Point(6, -2));
        }

        // The target's whole daily circle, faint: tonight's stretch of it (#212) is drawn over it, bold, with its hours.
        var target = ThemeBrush.Get(this, "AsterlyUsableBrush");
        if (Marker is { } marker)
            using (context.PushOpacity(0.45))
                DrawPath(context, marker.Circle, P, new Pen(target, 1), null);

        if (MoonPath is { } moon)
            DrawNightPath(context, moon, P, ThemeBrush.Get(this, "AsterlyMoonBrush"), labels: false, centre);
        if (TargetPath is { } path)
            DrawNightPath(context, path, P, target, labels: true, Pole is { } p ? P(p.AzimuthDeg, p.AltitudeDeg) : centre);
        else if (Marker is { } named)
        {
            var highest = named.Circle.MaxBy(p => p.AltitudeDeg)!;
            if (highest.AltitudeDeg > 0)
                context.DrawText(ThemeBrush.Text(this, named.Name, 11, target), P(highest.AzimuthDeg, highest.AltitudeDeg) + new Point(4, -14));
        }

        context.DrawEllipse(null, new Pen(ThemeBrush.Get(this, "AsterlyGridBrush"), 1), centre, radius, radius);
        foreach (var (azimuth, name) in new[] { (0.0, "N"), (90.0, "E"), (180.0, "S"), (270.0, "W") })
        {
            var label = ThemeBrush.Text(this, name, 12, dim);
            var a = azimuth * Math.PI / 180;
            var r = radius + Edge / 2;
            context.DrawText(label, new Point(centre.X - r * Math.Sin(a) - label.Width / 2, centre.Y - r * Math.Cos(a) - label.Height / 2));
        }
    }

    /// <summary>
    /// A path of tonight: solid where clear, dotted where up but behind the limit, a dot at each whole hour (with its label when asked),
    /// and its name at its highest point.
    /// </summary>
    private void DrawNightPath(DrawingContext context, NightPath path, Func<double, double, Point> at, IBrush brush, bool labels, Point awayFrom)
    {
        var points = path.Points.Select(p => new HorizonPoint(p.AzimuthDeg, p.AltitudeDeg)).ToList();
        var shadow = new Pen(ThemeBrush.Get(this, "AsterlyTickShadowBrush"), 6);
        DrawPath(context, points, at, shadow, i => path.Points[i].Clear);
        DrawPath(context, points, at, new Pen(brush, 3), i => path.Points[i].Clear);
        DrawPath(context, points, at, new Pen(brush, 2, new DashStyle(new double[] { 1, 3 }, 0)), i => !path.Points[i].Clear);
        Point? lastLabel = null;
        foreach (var tick in path.Hours)
        {
            var spot = at(tick.AzimuthDeg, tick.AltitudeDeg);
            context.DrawEllipse(brush, new Pen(ThemeBrush.Get(this, "AsterlyTickShadowBrush"), 1), spot, 3, 3);
            // Near the pole a path is a small circle and its hours crowd together: an hour too close to the last label goes unlabelled.
            if (!labels || lastLabel is { } last && Math.Abs(last.X - spot.X) + Math.Abs(last.Y - spot.Y) < 22)
                continue;
            lastLabel = spot;
            var text = ThemeBrush.Text(this, tick.Label, 10, brush);
            var outward = spot - awayFrom;
            var length = Math.Max(1, Math.Sqrt(outward.X * outward.X + outward.Y * outward.Y));
            var centreOfLabel = spot + new Point(outward.X / length * 12, outward.Y / length * 12);
            Label(context, text, new Point(centreOfLabel.X - text.Width / 2, centreOfLabel.Y - text.Height / 2));
        }

        var high = path.Points.MaxBy(p => p.AltitudeDeg)!;
        if (high.AltitudeDeg > 0)
        {
            // The name goes on the other side of the path from the hours, so the two never overlap.
            var name = ThemeBrush.Text(this, path.Name, 11, brush);
            var spot = at(high.AzimuthDeg, high.AltitudeDeg);
            var inward = awayFrom - spot;
            var length = Math.Max(1, Math.Sqrt(inward.X * inward.X + inward.Y * inward.Y));
            var middle = spot + new Point(inward.X / length * 14, inward.Y / length * 14);
            Label(context, name, new Point(middle.X - name.Width / 2, middle.Y - name.Height / 2));
        }
    }

    /// <summary>The path above the ground, broken where it goes under the horizon or where <paramref name="keep"/> says no.</summary>
    private static void DrawPath(DrawingContext context, IReadOnlyList<HorizonPoint> path, Func<double, double, Point> at, Pen pen, Func<int, bool>? keep)
    {
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            var open = false;
            for (var i = 0; i < path.Count; i++)
            {
                var p = path[i];
                if (p.AltitudeDeg < 0 || keep?.Invoke(i) == false)
                {
                    if (open)
                        g.EndFigure(false);
                    open = false;
                    continue;
                }

                if (!open)
                    g.BeginFigure(at(p.AzimuthDeg, p.AltitudeDeg), false);
                else
                    g.LineTo(at(p.AzimuthDeg, p.AltitudeDeg));
                open = true;
            }

            if (open)
                g.EndFigure(false);
        }

        context.DrawGeometry(null, pen, geometry);
    }

}

/// <summary>
/// How long each declination stays above the limit in one turn of the sky: declination up the side (+90 at the top), hours along the
/// bottom, each row in the level of its hours (the Target signal's scale, ADR 0005), so the bar's length carries the number. The
/// current target's declination is a line across with its name.
/// </summary>
public sealed class ReachChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<ReachRow>?> RowsProperty = AvaloniaProperty.Register<ReachChart, IReadOnlyList<ReachRow>?>(nameof(Rows));
    public static readonly StyledProperty<ReachMarker?> MarkerProperty = AvaloniaProperty.Register<ReachChart, ReachMarker?>(nameof(Marker));

    public static readonly StyledProperty<IReadOnlyList<ReachTick>?> TicksProperty = AvaloniaProperty.Register<ReachChart, IReadOnlyList<ReachTick>?>(nameof(Ticks));

    static ReachChart() => AffectsRender<ReachChart>(RowsProperty, MarkerProperty, TicksProperty);

    public ReachChart() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public IReadOnlyList<ReachRow>? Rows { get => GetValue(RowsProperty); set => SetValue(RowsProperty, value); }

    public ReachMarker? Marker { get => GetValue(MarkerProperty); set => SetValue(MarkerProperty, value); }

    /// <summary>The declinations named by a line across the chart (#388): where the reach starts, where it is 6 hours, where it never sets.</summary>
    public IReadOnlyList<ReachTick>? Ticks { get => GetValue(TicksProperty); set => SetValue(TicksProperty, value); }

    private const double Axis = 34;
    private const double Labels = 16;

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 420 : availableSize.Width, 300);

    public override void Render(DrawingContext context)
    {
        if (Rows is not { Count: > 0 } rows)
            return;

        // From the first declination that clears the limit, less a little, rounded down to 10 degrees.
        var first = rows.FirstOrDefault(r => r.Hours > 0)?.DeclinationDeg ?? 0;
        var bottom = Math.Max(-90, Math.Floor((first - 5) / 10) * 10);
        var plot = new Rect(Axis, 4, Math.Max(1, Bounds.Width - Axis - 8), Math.Max(1, Bounds.Height - Labels - 4));
        var full = 24 * 0.99726957;
        double Y(double dec) => plot.Y + plot.Height * (90 - dec) / (90 - bottom);
        double X(double hours) => plot.X + plot.Width * hours / full;
        var dim = ThemeBrush.Get(this, "AsterlyDimBrush");

        context.DrawRectangle(ThemeBrush.Get(this, "AsterlyTrackBrush"), null, plot, 3, 3);
        var shown = rows.Where(r => r.DeclinationDeg >= bottom).ToList();
        var step = shown.Count > 1 ? Math.Abs(shown[1].DeclinationDeg - shown[0].DeclinationDeg) : 1;
        // At night the chart is a large lit area, so it is drawn at half brightness there; the lengths still carry the hours.
        using var dimmed = context.PushOpacity(ActualThemeVariant == NightPalette.Variant ? 0.5 : 1);
        foreach (var row in shown.Where(r => r.Hours > 0))
        {
            var y0 = Y(row.DeclinationDeg + step / 2);
            var y1 = Y(row.DeclinationDeg - step / 2);
            context.DrawRectangle(SignalStyle.BrushFor(this, row.Level), null, new Rect(plot.X, Math.Max(plot.Y, y0), X(row.Hours) - plot.X, Math.Max(1, y1 - y0)));
        }

        var grid = new Pen(ThemeBrush.Get(this, "AsterlyGridBrush"), 1);
        foreach (var hours in new[] { 6.0, 12.0, 18.0 })
            context.DrawLine(grid, new Point(X(hours), plot.Y), new Point(X(hours), plot.Bottom));
        foreach (var hours in new[] { 0.0, 6.0, 12.0, 18.0, 24.0 })
        {
            var label = ThemeBrush.Text(this, $"{hours:0} h", 11, dim);
            context.DrawText(label, new Point(ChartMath.Clamp(X(Math.Min(hours, full)) - label.Width / 2, plot.X, plot.Right - label.Width), plot.Bottom + 2));
        }

        for (var dec = Math.Ceiling(bottom / 30) * 30; dec <= 90; dec += 30)
        {
            var label = ThemeBrush.Text(this, (dec > 0 ? "+" : dec < 0 ? "−" : "") + $"{Math.Abs(dec):0}°", 11, dim);
            context.DrawText(label, new Point(Axis - label.Width - 4, ChartMath.Clamp(Y(dec) - label.Height / 2, 0, plot.Bottom - label.Height)));
        }

        // The three named lines: each kind has its own dash, so they differ without hue (ADR 0005); the name sits at the right end, above
        // the line or, when the one above is too close, below it.
        var lastLabelY = double.PositiveInfinity;   // the lowest labels first: each next one must clear the top of the last
        var tickLine = ThemeBrush.Get(this, "AsterlyTickBrush");
        foreach (var tick in (Ticks ?? Array.Empty<ReachTick>()).Where(t => t.DeclinationDeg >= bottom))
        {
            var y = Y(tick.DeclinationDeg);
            var dash = tick.Kind switch
            {
                ReachTickKind.Clears => new DashStyle(new double[] { 1, 3 }, 0),
                ReachTickKind.Full => new DashStyle(new double[] { 6, 3 }, 0),
                _ => DashStyle.Dash,
            };
            context.DrawLine(new Pen(ThemeBrush.Get(this, "AsterlyTickShadowBrush"), 3, dash), new Point(plot.X, y), new Point(plot.Right, y));
            context.DrawLine(new Pen(tickLine, 1.5, dash), new Point(plot.X, y), new Point(plot.Right, y));
            var name = ThemeBrush.Text(this, tick.Label, 11, ThemeBrush.Get(this, "AsterlyLineBrush"));
            var ny = y - 2 > lastLabelY - 1 || y - name.Height - 2 + name.Height > lastLabelY ? y + 2 : y - name.Height - 2;
            context.DrawRectangle(ThemeBrush.Get(this, "AsterlyTrackBrush"), null, new Rect(plot.Right - name.Width - 8, ny, name.Width + 6, name.Height), 2, 2);
            context.DrawText(name, new Point(plot.Right - name.Width - 5, ny));
            lastLabelY = ny;
        }

        if (Marker is { } marker && marker.DeclinationDeg >= bottom)
        {
            var y = Y(marker.DeclinationDeg);
            var brush = ThemeBrush.Get(this, "AsterlyUsableBrush");
            context.DrawLine(new Pen(ThemeBrush.Get(this, "AsterlyTickShadowBrush"), 4), new Point(plot.X, y), new Point(plot.Right, y));
            context.DrawLine(new Pen(brush, 2), new Point(plot.X, y), new Point(plot.Right, y));
            var label = ThemeBrush.Text(this, marker.Label, 11, brush);
            context.DrawText(label, new Point(plot.Right - label.Width - 4, Math.Max(plot.Y, y - label.Height - 2)));
        }
    }
}

/// <summary>
/// A target's dark hours tonight as one bar the length of the dark: the part that clears the limit in its level's colour, the part
/// that is up but behind the limit hatched, and the rest (under the ground) left empty.
/// </summary>
public sealed class HorizonCostBar : Control
{
    public static readonly StyledProperty<HorizonCostRow?> RowProperty = AvaloniaProperty.Register<HorizonCostBar, HorizonCostRow?>(nameof(Row));

    static HorizonCostBar() => AffectsRender<HorizonCostBar>(RowProperty);

    public HorizonCostBar() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public HorizonCostRow? Row { get => GetValue(RowProperty); set => SetValue(RowProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 240 : availableSize.Width, 14);

    public override void Render(DrawingContext context)
    {
        var bar = new Rect(0, 1, Bounds.Width, 12);
        context.DrawRectangle(ThemeBrush.Get(this, "AsterlyTrackBrush"), null, bar, 2, 2);
        if (Row is not { } row)
            return;

        var clear = new Rect(bar.X, bar.Y, bar.Width * ChartMath.Clamp(row.ClearShare, 0, 1), bar.Height);
        context.DrawRectangle(SignalStyle.BrushFor(this, row.Level), null, clear, 2, 2);
        var behind = new Rect(clear.Right, bar.Y, bar.Width * ChartMath.Clamp(row.BehindShare, 0, 1 - row.ClearShare), bar.Height);
        if (behind.Width <= 0)
            return;

        var hatch = ThemeBrush.Get(this, "AsterlyDimBrush");
        context.DrawRectangle(null, new Pen(hatch, 1), behind.Deflate(0.5));
        using (context.PushClip(behind))
        {
            var pen = new Pen(hatch, 1.5);
            for (var x = behind.X - bar.Height; x < behind.Right; x += 5)
                context.DrawLine(pen, new Point(x, behind.Bottom), new Point(x + bar.Height, behind.Y));
        }
    }
}

/// <summary>
/// The sky darkness on the Bortle scale (#214): nine cells from 1 (darkest) to 9, each faint in its band's level (1 to 4 dark, 5 and 6,
/// 7 to 9), the Site's class filled solid in its level with a mark above it, so the position carries the value and not the hue.
/// </summary>
public sealed class DarknessScaleBar : Control
{
    public static readonly StyledProperty<DarknessScale?> ScaleProperty = AvaloniaProperty.Register<DarknessScaleBar, DarknessScale?>(nameof(Scale));

    static DarknessScaleBar() => AffectsRender<DarknessScaleBar>(ScaleProperty);

    public DarknessScaleBar() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public DarknessScale? Scale { get => GetValue(ScaleProperty); set => SetValue(ScaleProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 300 : availableSize.Width, 44);

    public override void Render(DrawingContext context)
    {
        const double gap = 3, top = 12, height = 14;
        var width = (Bounds.Width - 8 * gap) / 9;
        var dim = ThemeBrush.Get(this, "AsterlyDimBrush");
        var at = Scale is { } scale ? (int)Math.Round(scale.Bortle) : 0;
        for (var i = 1; i <= 9; i++)
        {
            var level = i <= 4 ? SignalLevel.Green : i <= 6 ? SignalLevel.Yellow : SignalLevel.Red;
            var box = new Rect((i - 1) * (width + gap), top, Math.Max(2, width), height);
            var brush = SignalStyle.BrushFor(this, i == at ? Scale!.Level : level);
            using (context.PushOpacity(i == at ? 1 : 0.3))
                context.DrawRectangle(brush, null, box, 2, 2);
            var label = ThemeBrush.Text(this, i.ToString(System.Globalization.CultureInfo.InvariantCulture), 11, dim);
            context.DrawText(label, new Point(box.Center.X - label.Width / 2, box.Bottom + 2));
        }

        if (Scale is { } shown)
        {
            var x = (shown.Bortle - 1) * (width + gap) + width / 2;
            var mark = new StreamGeometry();
            using (var g = mark.Open())
            {
                g.BeginFigure(new Point(x - 6, 0), true);
                g.LineTo(new Point(x + 6, 0));
                g.LineTo(new Point(x, top - 2));
                g.EndFigure(true);
            }

            context.DrawGeometry(SignalStyle.BrushFor(this, shown.Level), null, mark);
        }
    }
}

/// <summary>
/// The astronomical dark of every night of the year at the Site (#216): one bar per night as tall as its dark hours, the months along
/// the bottom, hour lines every 4 hours, and tonight marked with a line.
/// </summary>
public sealed class DarkYearChart : Control
{
    public static readonly StyledProperty<DarkYear?> YearProperty = AvaloniaProperty.Register<DarkYearChart, DarkYear?>(nameof(Year));

    static DarkYearChart() => AffectsRender<DarkYearChart>(YearProperty);

    public DarkYearChart() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public DarkYear? Year { get => GetValue(YearProperty); set => SetValue(YearProperty, value); }

    private const double Axis = 34;
    private const double Labels = 16;

    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 600 : availableSize.Width, 160);

    public override void Render(DrawingContext context)
    {
        if (Year is not { Hours.Count: > 0 } year)
            return;

        var plot = new Rect(Axis, 4, Math.Max(1, Bounds.Width - Axis), Math.Max(1, Bounds.Height - Labels - 4));
        var top = Math.Max(4, Math.Ceiling(year.Hours.Max() / 4) * 4);
        var dim = ThemeBrush.Get(this, "AsterlyDimBrush");
        context.DrawRectangle(ThemeBrush.Get(this, "AsterlyTrackBrush"), null, plot, 3, 3);

        var step = plot.Width / year.Hours.Count;
        var area = new StreamGeometry();
        using (var g = area.Open())
        {
            g.BeginFigure(new Point(plot.X, plot.Bottom), true);
            for (var i = 0; i < year.Hours.Count; i++)
            {
                var y = plot.Bottom - plot.Height * year.Hours[i] / top;
                g.LineTo(new Point(plot.X + i * step, y));
                g.LineTo(new Point(plot.X + (i + 1) * step, y));
            }

            g.LineTo(new Point(plot.Right, plot.Bottom));
            g.EndFigure(true);
        }

        context.DrawGeometry(ThemeBrush.Get(this, "AsterlyLineBrush"), null, area);

        var grid = new Pen(ThemeBrush.Get(this, "AsterlyGridBrush"), 1);
        for (var hours = 0.0; hours <= top; hours += 4)
        {
            var y = plot.Bottom - plot.Height * hours / top;
            if (hours > 0)
                context.DrawLine(grid, new Point(plot.X, y), new Point(plot.Right, y));
            var label = ThemeBrush.Text(this, $"{hours:0} h", 11, dim);
            context.DrawText(label, new Point(Axis - label.Width - 4, ChartMath.Clamp(y - label.Height / 2, 0, plot.Bottom - label.Height)));
        }

        foreach (var month in year.Months)
        {
            var x = plot.X + plot.Width * month.At;
            context.DrawLine(grid, new Point(x, plot.Bottom), new Point(x, plot.Bottom + 4));
            if (month.Label is { } name)
                context.DrawText(ThemeBrush.Text(this, name, 11, dim), new Point(x + 3, plot.Bottom + 2));
        }

        var tonight = plot.X + plot.Width * year.TonightAt;
        var mark = ThemeBrush.Get(this, "AsterlyUsableBrush");
        context.DrawLine(new Pen(ThemeBrush.Get(this, "AsterlyTickShadowBrush"), 4), new Point(tonight, plot.Y), new Point(tonight, plot.Bottom));
        context.DrawLine(new Pen(mark, 2), new Point(tonight, plot.Y), new Point(tonight, plot.Bottom));
        var label2 = ThemeBrush.Text(this, "tonight", 11, mark);
        context.DrawText(label2, new Point(Math.Min(tonight + 4, plot.Right - label2.Width), plot.Y + 2));
    }
}

/// <summary>
/// The Site's map (#218): the 3 x 3 OpenStreetMap tiles from the local cache with the Site in the middle, a ring and cross on the Site,
/// and the attribution the tile usage policy requires whenever a tile is drawn. With no tile kept it is a plain placeholder with the
/// Site's mark. In the dark theme the tiles are dimmed; at night they become their brightness in red, dimmed (ADR 0005).
/// </summary>
public sealed class SiteMapView : Control
{
    public static readonly StyledProperty<SiteMap?> MapProperty = AvaloniaProperty.Register<SiteMapView, SiteMap?>(nameof(Map));
    public static readonly StyledProperty<IReadOnlyList<string?>?> PathsProperty = AvaloniaProperty.Register<SiteMapView, IReadOnlyList<string?>?>(nameof(Paths));

    private IReadOnlyList<Bitmap?> _tiles = Array.Empty<Bitmap?>();

    static SiteMapView()
    {
        MapProperty.Changed.AddClassHandler<SiteMapView>((c, _) => c.Load());
        PathsProperty.Changed.AddClassHandler<SiteMapView>((c, _) => c.Load());
    }

    public SiteMapView() => ActualThemeVariantChanged += (_, _) => Load();

    public SiteMap? Map { get => GetValue(MapProperty); set => SetValue(MapProperty, value); }

    public IReadOnlyList<string?>? Paths { get => GetValue(PathsProperty); set => SetValue(PathsProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 520 : availableSize.Width, 320);

    private void Load()
    {
        var night = ActualThemeVariant == NightPalette.Variant;
        _tiles = (Paths ?? Array.Empty<string?>()).Select(path =>
        {
            if (path is null || !File.Exists(path))
                return null;
            using var decoded = SKBitmap.Decode(path);
            if (decoded is null)
                return null;
            using var source = decoded.Copy(SKColorType.Bgra8888);
            var bytes = new byte[source.Width * source.Height * 4];
            Marshal.Copy(source.GetPixels(), bytes, 0, bytes.Length);
            var pixels = new uint[source.Width * source.Height];
            for (var i = 0; i < pixels.Length; i++)
                pixels[i] = LandscapePhoto.Pixel(bytes[4 * i], bytes[4 * i + 1], bytes[4 * i + 2], bytes[4 * i + 3], night);
            return (Bitmap?)LandscapePhoto.ToBitmap(pixels, source.Width, source.Height);
        }).ToList();
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        context.DrawRectangle(ThemeBrush.Get(this, "AsterlyTrackBrush"), null, bounds, 3, 3);
        if (Map is not { } map)
            return;

        // The Site in the middle of the control; the tiles placed round it and clipped to the bounds.
        var drawn = _tiles.Any(t => t is not null);
        var origin = new Point(bounds.Width / 2 - map.SiteX, bounds.Height / 2 - map.SiteY);
        if (drawn)
            using (context.PushClip(bounds))
            using (context.PushOpacity(ActualThemeVariant == ThemeVariant.Light ? 1 : 0.75))
                foreach (var (tile, image) in map.Tiles.Zip(_tiles))
                    if (image is not null)
                        context.DrawImage(image, new Rect(origin.X + tile.Column * SiteMap.TileSize, origin.Y + tile.Row * SiteMap.TileSize, SiteMap.TileSize, SiteMap.TileSize));

        var mark = ThemeBrush.Get(this, "AsterlyUsableBrush");
        var shadow = new Pen(ThemeBrush.Get(this, "AsterlyTickShadowBrush"), 5);
        var centre = bounds.Center;
        context.DrawEllipse(null, shadow, centre, 9, 9);
        context.DrawEllipse(null, new Pen(mark, 2.5), centre, 9, 9);
        context.DrawLine(new Pen(mark, 2), centre + new Point(-15, 0), centre + new Point(15, 0));
        context.DrawLine(new Pen(mark, 2), centre + new Point(0, -15), centre + new Point(0, 15));
        if (!drawn)
            return;

        var credit = ThemeBrush.Text(this, SiteMap.Attribution, 11, ThemeBrush.Get(this, "AsterlyDimBrush"));
        var at = new Point(bounds.Right - credit.Width - 6, bounds.Bottom - credit.Height - 4);
        context.DrawRectangle(ThemeBrush.Get(this, "AsterlyCardBrush"), null, new Rect(at.X - 4, at.Y - 1, credit.Width + 8, credit.Height + 2), 2, 2);
        context.DrawText(credit, at);
    }
}
