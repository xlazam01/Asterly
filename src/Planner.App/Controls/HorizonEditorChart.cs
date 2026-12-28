using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Planner.App.ViewModels;
using Planner.Data;
using Planner.Engine;

namespace Planner.App.Controls;

/// <summary>
/// The part of the sky the horizon chart shows (#296): an azimuth and an altitude range inside 0 to 360 and 0 to 90 degrees. The wheel
/// zooms it about the pointer and a drag pans it; <see cref="Full"/> is the whole chart.
/// </summary>
public readonly record struct HorizonChartView(double AzimuthFrom, double AzimuthTo, double AltitudeFrom, double AltitudeTo)
{
    public const double MinAzimuthSpan = 10, MinAltitudeSpan = 2;

    public static readonly HorizonChartView Full = new(0, 360, 0, 90);

    public double AzimuthSpan => AzimuthTo - AzimuthFrom;

    public double AltitudeSpan => AltitudeTo - AltitudeFrom;

    public bool IsFull => this == Full;

    /// <summary>The view scaled by <paramref name="factor"/> (under 1 zooms in) about a point that stays where it is on the chart.</summary>
    public HorizonChartView Zoom(double azimuthDeg, double altitudeDeg, double factor)
    {
        var azSpan = Math.Clamp(AzimuthSpan * factor, MinAzimuthSpan, 360);
        var altSpan = Math.Clamp(AltitudeSpan * factor, MinAltitudeSpan, 90);
        var azFrom = azimuthDeg - (azimuthDeg - AzimuthFrom) / AzimuthSpan * azSpan;
        var altFrom = altitudeDeg - (altitudeDeg - AltitudeFrom) / AltitudeSpan * altSpan;
        return Held(azFrom, azSpan, altFrom, altSpan);
    }

    /// <summary>The view moved by the given degrees, kept inside the chart.</summary>
    public HorizonChartView Pan(double azimuthDeg, double altitudeDeg) =>
        Held(AzimuthFrom + azimuthDeg, AzimuthSpan, AltitudeFrom + altitudeDeg, AltitudeSpan);

    private static HorizonChartView Held(double azFrom, double azSpan, double altFrom, double altSpan)
    {
        azFrom = Math.Clamp(azFrom, 0, 360 - azSpan);
        altFrom = Math.Clamp(altFrom, 0, 90 - altSpan);
        return new HorizonChartView(azFrom, azFrom + azSpan, altFrom, altFrom + altSpan);
    }
}

/// <summary>
/// A dated horizon as altitude against azimuth, north to north (#140). A click on empty chart adds a point, dragging a point moves it,
/// a right click on a point removes it; the fields beside the chart hold the same points. The wheel zooms about the pointer and a drag
/// with the middle button (or Shift and the left button) pans, so points near the ground can be placed precisely (#296); Full view
/// goes back. The obstructed sky below the profile is a shaded area, so it reads without hue; the Site's flat minimum altitude is a
/// dashed line, and the skyline of the Site's photo landscape a dotted line under the edited one, named "photo". The edits go to the
/// <see cref="HorizonEditItem"/>, which keeps the logic; this control only maps pixels to degrees and back.
/// </summary>
public sealed class HorizonEditorChart : Control
{
    public const double Left = 34, Right = 10, Top = 10, Bottom = 22, HitRadius = 9;

    /// <summary>How much one wheel notch zooms.</summary>
    public const double ZoomStep = 1.25;

    public static readonly StyledProperty<HorizonEditItem?> HorizonProperty =
        AvaloniaProperty.Register<HorizonEditorChart, HorizonEditItem?>(nameof(Horizon));

    public static readonly StyledProperty<string?> MinAltitudeProperty =
        AvaloniaProperty.Register<HorizonEditorChart, string?>(nameof(MinAltitude));

    public static readonly StyledProperty<StellariumLandscape?> LandscapeProperty =
        AvaloniaProperty.Register<HorizonEditorChart, StellariumLandscape?>(nameof(Landscape));

    public static readonly DirectProperty<HorizonEditorChart, HorizonChartView> ViewProperty =
        AvaloniaProperty.RegisterDirect<HorizonEditorChart, HorizonChartView>(nameof(View), c => c.View, (c, v) => c.View = v);

    public static readonly DirectProperty<HorizonEditorChart, bool> IsZoomedProperty =
        AvaloniaProperty.RegisterDirect<HorizonEditorChart, bool>(nameof(IsZoomed), c => c.IsZoomed);

    private HorizonPointRow? _dragging;
    private Point? _panFrom;
    private HorizonChartView _view = HorizonChartView.Full;
    private IReadOnlyList<HorizonPoint>? _skyline;

    static HorizonEditorChart() => AffectsRender<HorizonEditorChart>(HorizonProperty, MinAltitudeProperty, ViewProperty);

    public HorizonEditorChart()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        Cursor = new Cursor(StandardCursorType.Cross);
    }

    public HorizonEditItem? Horizon { get => GetValue(HorizonProperty); set => SetValue(HorizonProperty, value); }

    /// <summary>The Site's flat minimum altitude as typed in the form; drawn as a dashed line when it is a number.</summary>
    public string? MinAltitude { get => GetValue(MinAltitudeProperty); set => SetValue(MinAltitudeProperty, value); }

    /// <summary>The Site's photo landscape; its skyline is drawn under the edited line. None draws no photo line.</summary>
    public StellariumLandscape? Landscape { get => GetValue(LandscapeProperty); set => SetValue(LandscapeProperty, value); }

    /// <summary>The part of the sky shown; it stays when another horizon of the Site is chosen, so two can be compared at one zoom.</summary>
    public HorizonChartView View
    {
        get => _view;
        set
        {
            var wasZoomed = IsZoomed;
            if (SetAndRaise(ViewProperty, ref _view, value))
                RaisePropertyChanged(IsZoomedProperty, wasZoomed, IsZoomed);
        }
    }

    public bool IsZoomed => !_view.IsFull;

    /// <summary>The photo's skyline once it is read; null while it is read or when the Site has no photo.</summary>
    public IReadOnlyList<HorizonPoint>? Skyline => _skyline;

    /// <summary>Back to the whole chart; the Full view button beside the chart runs it.</summary>
    public ParameterCommand FullViewCommand => _fullView ??= new ParameterCommand(_ => View = HorizonChartView.Full);

    private ParameterCommand? _fullView;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LandscapeProperty)
            LoadSkyline();
        if (change.Property != HorizonProperty)
            return;

        if (change.OldValue is HorizonEditItem old)
            old.PropertyChanged -= Redraw;
        if (change.NewValue is HorizonEditItem now)
            now.PropertyChanged += Redraw;
    }

    private async void LoadSkyline()
    {
        _skyline = null;
        InvalidateVisual();
        if (Landscape is not { } landscape)
            return;

        IReadOnlyList<HorizonPoint>? skyline;
        try
        {
            skyline = await LandscapePhoto.SkylineFor(landscape);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            skyline = null;   // a photo that cannot be read leaves the chart as it was
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (!ReferenceEquals(Landscape, landscape))
                return;   // only the latest Site's photo is drawn
            _skyline = skyline;
            InvalidateVisual();
        });
    }

    private void Redraw(object? sender, PropertyChangedEventArgs e) => InvalidateVisual();

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 720 : availableSize.Width, 260);

    /// <summary>Where an azimuth and altitude are drawn in a chart of the given size: north at both ends, altitude 0 at the bottom.</summary>
    public static Point ToScreen(double azimuthDeg, double altitudeDeg, Size size) => ToScreen(azimuthDeg, altitudeDeg, size, HorizonChartView.Full);

    /// <summary>Where an azimuth and altitude are drawn when the chart shows <paramref name="view"/>.</summary>
    public static Point ToScreen(double azimuthDeg, double altitudeDeg, Size size, HorizonChartView view)
    {
        var width = size.Width - Left - Right;
        var height = size.Height - Top - Bottom;
        return new Point(
            Left + (azimuthDeg - view.AzimuthFrom) / view.AzimuthSpan * width,
            Top + (1 - (altitudeDeg - view.AltitudeFrom) / view.AltitudeSpan) * height);
    }

    /// <summary>The azimuth and altitude under a point of the chart; the inverse of <see cref="ToScreen(double, double, Size)"/>, not held to the chart.</summary>
    public static (double AzimuthDeg, double AltitudeDeg) ToSky(Point point, Size size) => ToSky(point, size, HorizonChartView.Full);

    public static (double AzimuthDeg, double AltitudeDeg) ToSky(Point point, Size size, HorizonChartView view)
    {
        var width = size.Width - Left - Right;
        var height = size.Height - Top - Bottom;
        return (view.AzimuthFrom + (point.X - Left) / width * view.AzimuthSpan,
            view.AltitudeFrom + (1 - (point.Y - Top) / height) * view.AltitudeSpan);
    }

    private Point Screen(double azimuthDeg, double altitudeDeg) => ToScreen(azimuthDeg, altitudeDeg, Bounds.Size, _view);

    private (double AzimuthDeg, double AltitudeDeg) Sky(Point point) => ToSky(point, Bounds.Size, _view);

    private Rect Plot => new(Left, Top, Math.Max(0, Bounds.Width - Left - Right), Math.Max(0, Bounds.Height - Top - Bottom));

    private HorizonPointRow? Hit(Point at)
    {
        if (Horizon is not { } horizon)
            return null;

        var plot = Plot.Inflate(HitRadius);
        return horizon.Points
            .Select(row => (row, ok: SettingRow.TryNumber(row.Azimuth, out var az) & SettingRow.TryNumber(row.Altitude, out var alt), az, alt))
            .Where(p => p.ok)
            .Select(p => (p.row, screen: Screen(p.az, p.alt)))
            .Where(p => plot.Contains(p.screen))
            .Select(p => (p.row, distance: Distance(p.screen, at)))
            .Where(p => p.distance <= HitRadius)
            .OrderBy(p => p.distance)
            .Select(p => p.row)
            .FirstOrDefault();
    }

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (e.Delta.Y == 0)
            return;

        var (az, alt) = Sky(e.GetPosition(this));
        var zoomed = _view.Zoom(Math.Clamp(az, 0, 360), Math.Clamp(alt, 0, 90), Math.Pow(ZoomStep, -e.Delta.Y));
        if (zoomed == _view)
            return;   // fully out (or in): the wheel scrolls the page as usual
        View = zoomed;
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var at = e.GetPosition(this);
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsMiddleButtonPressed || point.Properties.IsLeftButtonPressed && e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            _panFrom = at;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        if (Horizon is not { } horizon)
            return;

        var hit = Hit(at);
        if (point.Properties.IsRightButtonPressed)
        {
            if (hit is not null)
                horizon.RemovePoint(hit);
            e.Handled = true;
            return;
        }

        if (!point.Properties.IsLeftButtonPressed)
            return;

        var (az, alt) = Sky(at);
        _dragging = hit ?? horizon.AddPointAt(az, alt);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        if (_panFrom is { } from)
        {
            var (fromAz, fromAlt) = Sky(from);
            var (toAz, toAlt) = Sky(at);
            View = _view.Pan(fromAz - toAz, fromAlt - toAlt);
            _panFrom = at;
            return;
        }

        if (_dragging is { } row && Horizon is { } horizon)
        {
            var (az, alt) = Sky(at);
            horizon.MovePoint(row, az, alt);
            return;
        }

        var (pointAz, pointAlt) = Sky(at);
        ToolTip.SetTip(this, pointAz is >= 0 and <= 360 && pointAlt is >= 0 and <= 90
            ? $"Azimuth {HorizonEditItem.Degrees(pointAz)}°, altitude {HorizonEditItem.Degrees(pointAlt)}°"
            : null);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragging = null;
        _panFrom = null;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragging = null;
        _panFrom = null;
    }

    /// <summary>The grid step in degrees: the smallest of <paramref name="steps"/> that leaves at least <paramref name="minPixels"/> between lines.</summary>
    internal static double Step(double spanDeg, double pixels, double minPixels, IReadOnlyList<double> steps) =>
        steps.FirstOrDefault(step => pixels / (spanDeg / step) >= minPixels, steps[^1]);

    private static readonly double[] AzimuthSteps = { 1, 2, 5, 10, 15, 30, 45, 90 };
    private static readonly double[] AltitudeSteps = { 0.5, 1, 2, 5, 10, 15, 30 };

    private static string AzimuthLabel(double az) => az switch
    {
        0 or 360 => "N",
        90 => "E",
        180 => "S",
        270 => "W",
        _ => $"{az:0.#}°",
    };

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        var plot = Plot;
        var view = _view;
        var grid = ThemeBrush.Get(this, "AsterlyGridBrush");
        var dim = ThemeBrush.Get(this, "AsterlyDimBrush");
        var line = ThemeBrush.Get(this, "AsterlyLineBrush");
        var obstructed = ThemeBrush.Get(this, "AsterlyHorizonBrush");
        var gridPen = new Pen(grid, 1);

        context.FillRectangle(Brushes.Transparent, new Rect(size));   // the whole chart takes clicks
        // Grey-scale text: sub-pixel fringes would put blue and green into night mode.
        using var text = context.PushRenderOptions(new RenderOptions { TextRenderingMode = TextRenderingMode.Antialias });
        var azStep = Step(view.AzimuthSpan, plot.Width, 120, AzimuthSteps);
        for (var az = Math.Ceiling(view.AzimuthFrom / azStep - 1e-9) * azStep; az <= view.AzimuthTo + 1e-9; az += azStep)
        {
            var x = Screen(az, 0).X;
            context.DrawLine(gridPen, new Point(x, Top), new Point(x, size.Height - Bottom));
            var name = ThemeBrush.Text(this, AzimuthLabel(Math.Round(az, 1)), 11, dim);
            context.DrawText(name, new Point(Math.Min(x - name.Width / 2, size.Width - name.Width), size.Height - Bottom + 4));
        }

        var altStep = Step(view.AltitudeSpan, plot.Height, 50, AltitudeSteps);
        for (var alt = Math.Ceiling(view.AltitudeFrom / altStep - 1e-9) * altStep; alt <= view.AltitudeTo + 1e-9; alt += altStep)
        {
            var y = Screen(0, alt).Y;
            context.DrawLine(gridPen, new Point(Left, y), new Point(size.Width - Right, y));
            var degrees = ThemeBrush.Text(this, $"{Math.Round(alt, 1) + 0.0:0.#}°", 11, dim);   // + 0.0: never "-0°"
            context.DrawText(degrees, new Point(Left - degrees.Width - 4, y - degrees.Height / 2));
        }

        using var clip = context.PushClip(plot);
        if (SettingRow.TryNumber(MinAltitude ?? "", out var min) && min is >= 0 and <= 90)
        {
            var y = Screen(0, min).Y;
            context.DrawLine(new Pen(dim, 1, new DashStyle(new double[] { 4, 4 }, 0)), new Point(Left, y), new Point(size.Width - Right, y));
        }

        // Profiles are linear between points, wrapping around north, as the engine reads them; sampled every two pixels of the view.
        var samples = Math.Max(2, (int)(plot.Width / 2));
        IEnumerable<Point> Trace(Horizon profile) => Enumerable.Range(0, samples + 1)
            .Select(i => view.AzimuthFrom + view.AzimuthSpan * i / samples)
            .Select(az => Screen(az, profile.AltitudeAt(az)));

        if (_skyline is { Count: > 0 } skyline)
        {
            var photoPen = new Pen(dim, 1.5, new DashStyle(new double[] { 1, 2 }, 0));
            var traced = Trace(new Horizon(DateOnly.MinValue, skyline)).ToList();
            for (var i = 0; i + 1 < traced.Count; i++)
                context.DrawLine(photoPen, traced[i], traced[i + 1]);
            var label = ThemeBrush.Text(this, "photo", 11, dim);
            var highest = traced.Take(Math.Max(1, traced.Count / 8)).MinBy(p => p.Y);
            context.DrawText(label, new Point(Left + 4, Math.Max(Top, highest.Y - label.Height - 2)));
        }

        if (Horizon?.ChartPoints is not { Count: > 0 } points)
            return;

        var edited = Trace(new Horizon(DateOnly.MinValue, points)).ToList();
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(new Point(edited[0].X, plot.Bottom), true);
            foreach (var p in edited)
                g.LineTo(p);
            g.LineTo(new Point(edited[^1].X, plot.Bottom));
            g.EndFigure(true);
        }

        using (context.PushOpacity(0.35))
            context.DrawGeometry(obstructed, null, geometry);
        var linePen = new Pen(line, 1.5);
        for (var i = 0; i + 1 < edited.Count; i++)
            context.DrawLine(linePen, edited[i], edited[i + 1]);
        foreach (var point in points)
            context.DrawEllipse(line, null, Screen(point.AzimuthDeg, point.AltitudeDeg), 4, 4);
    }
}
