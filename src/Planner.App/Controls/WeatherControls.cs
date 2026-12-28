using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Planner.Core;

namespace Planner.App.Controls;

/// <summary>
/// A value as a bar along its scale (#98): filled up to <see cref="TileGauge.Fill"/> in the colour of its level (the line colour when
/// it has none, as for the Moon), with a tick where the verdict's limit sits. Horizontal for the night's tiles and the week's clear
/// hours, vertical for the hourly cloud strip. The number always sits beside it; the bar never carries the value alone (ADR 0005).
/// </summary>
public sealed class GaugeBar : Control
{
    public static readonly StyledProperty<TileGauge?> GaugeProperty = AvaloniaProperty.Register<GaugeBar, TileGauge?>(nameof(Gauge));
    public static readonly StyledProperty<bool> VerticalProperty = AvaloniaProperty.Register<GaugeBar, bool>(nameof(Vertical));

    static GaugeBar() => AffectsRender<GaugeBar>(GaugeProperty, VerticalProperty);

    public GaugeBar() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public TileGauge? Gauge { get => GetValue(GaugeProperty); set => SetValue(GaugeProperty, value); }

    public bool Vertical { get => GetValue(VerticalProperty); set => SetValue(VerticalProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => Vertical
        ? new Size(14, double.IsInfinity(availableSize.Height) ? 56 : availableSize.Height)
        : new Size(double.IsInfinity(availableSize.Width) ? 140 : availableSize.Width, 10);

    public override void Render(DrawingContext context)
    {
        var track = new Rect(Bounds.Size);
        context.DrawRectangle(ThemeBrush.Get(this, "AsterlyTrackBrush"), null, track, 3, 3);
        if (Gauge is not { } gauge)
            return;

        // No level (the Moon) is drawn in a neutral grey: the line colour read as a judgement, "94 % lit" as good (#104).
        var fill = gauge.Level is null ? ThemeBrush.Get(this, "AsterlyGaugeBrush") : SignalStyle.BrushFor(this, gauge.Level);
        var share = Math.Clamp(gauge.Fill, 0, 1);
        var filled = Vertical
            ? new Rect(0, track.Height * (1 - share), track.Width, track.Height * share)
            : new Rect(0, 0, track.Width * share, track.Height);
        if (share > 0)
            context.DrawRectangle(fill, null, filled, 3, 3);

        if (gauge.Limit is { } limit)
        {
            // A dark line under a bright one, so the tick stands out against any fill and the empty track alike (#104).
            var shadow = new Pen(ThemeBrush.Get(this, "AsterlyTickShadowBrush"), 4);
            var tick = new Pen(ThemeBrush.Get(this, "AsterlyTickBrush"), 2);
            var (from, to) = Vertical
                ? (new Point(-3, track.Height * (1 - limit)), new Point(track.Width + 3, track.Height * (1 - limit)))
                : (new Point(track.Width * limit, -4), new Point(track.Width * limit, track.Height + 4));
            context.DrawLine(shadow, from, to);
            context.DrawLine(tick, from, to);
        }

        // The present, or the hour pointed at on the dial (#388): a ring on the bar, a shape of its own beside the limit's line, so
        // it reads in night mode too; the bar itself stays the night's value.
        if (gauge.Now is { } now && !Vertical)
        {
            var radius = track.Height / 2 + 1.5;
            var centre = new Point(Math.Clamp(track.Width * Math.Clamp(now, 0, 1), radius, Math.Max(radius, track.Width - radius)), track.Height / 2);
            context.DrawEllipse(null, new Pen(ThemeBrush.Get(this, "AsterlyTickShadowBrush"), 4.5), centre, radius, radius);
            context.DrawEllipse(ThemeBrush.Get(this, "AsterlyTrackBrush"), new Pen(ThemeBrush.Get(this, "AsterlyTickBrush"), 2), centre, radius, radius);
        }
    }
}

/// <summary>The weather of a night in the week strip as an outline icon: a crescent for clear, crescent and cloud, cloud, or a dashed ring.</summary>
public sealed class SkyIcon : Control
{
    public static readonly StyledProperty<SkyKind> SkyProperty = AvaloniaProperty.Register<SkyIcon, SkyKind>(nameof(Sky));

    static SkyIcon() => AffectsRender<SkyIcon>(SkyProperty);

    public SkyIcon() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public SkyKind Sky { get => GetValue(SkyProperty); set => SetValue(SkyProperty, value); }

    private const string Crescent = "M15,4 A9,9 0 1 0 22,17 A10,10 0 0 1 15,4 Z";
    private const string SmallCrescent = "M11,3 A6,6 0 1 0 16,12 A7,7 0 0 1 11,3 Z";
    private const string Cloud = "M7,23 L20,23 A4.5,4.5 0 0 0 20,14 A7,7 0 0 0 7,15.5 A3.8,3.8 0 0 0 7,23 Z";

    protected override Size MeasureOverride(Size availableSize) => new(28, 28);

    public override void Render(DrawingContext context)
    {
        var line = ThemeBrush.Get(this, "AsterlyLineBrush");
        var pen = new Pen(line, 1.6) { LineJoin = PenLineJoin.Round };
        switch (Sky)
        {
            case SkyKind.Clear:
                context.DrawGeometry(null, pen, Geometry.Parse(Crescent));
                break;
            case SkyKind.Partly:
                context.DrawGeometry(null, pen, Geometry.Parse(SmallCrescent));
                context.DrawGeometry(ThemeBrush.Get(this, "AsterlyCardBrush"), pen, Geometry.Parse(Cloud));
                break;
            case SkyKind.Overcast:
                using (context.PushOpacity(0.35))
                    context.DrawGeometry(line, null, Geometry.Parse(Cloud));
                context.DrawGeometry(null, pen, Geometry.Parse(Cloud));
                break;
            default:
                context.DrawEllipse(null, new Pen(ThemeBrush.Get(this, "AsterlyDimBrush"), 1.5, new DashStyle(new double[] { 2, 2 }, 0)), new Point(14, 14), 9, 9);
                break;
        }
    }
}

/// <summary>A small outline icon for a row of "The night", chosen by the row's label.</summary>
public sealed class TileIcon : Control
{
    public static readonly StyledProperty<string?> LabelProperty = AvaloniaProperty.Register<TileIcon, string?>(nameof(Label));

    static TileIcon() => AffectsRender<TileIcon>(LabelProperty);

    public TileIcon() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public string? Label { get => GetValue(LabelProperty); set => SetValue(LabelProperty, value); }

    private static readonly Dictionary<string, string> Paths = new()
    {
        ["Seeing"] = "M3,9 C6,6 9,12 12,9 C15,6 18,12 21,9 M3,15 C6,12 9,18 12,15 C15,12 18,18 21,15",
        ["Cloud"] = "M6,18 L17,18 A4,4 0 0 0 17,10 A6,6 0 0 0 5.5,11.5 A3.3,3.3 0 0 0 6,18 Z",
        ["Rain"] = "M12,3 C12,3 18,10 18,14 A6,6 0 0 1 6,14 C6,10 12,3 12,3 Z",
        ["Wind / gust"] = "M3,8 L14,8 A3,3 0 1 0 11,5 M3,12 L18,12 A3,3 0 1 1 15,15 M3,16 L10,16",
        ["Wind"] = "M3,8 L14,8 A3,3 0 1 0 11,5 M3,12 L18,12 A3,3 0 1 1 15,15 M3,16 L10,16",
        ["Dew margin"] = "M10,4 L10,14.5 A4,4 0 1 0 14,14.5 L14,4 A2,2 0 0 0 10,4 Z",
        ["Moon"] = "M15,4 A8,8 0 1 0 20,16 A9,9 0 0 1 15,4 Z",
    };

    protected override Size MeasureOverride(Size availableSize) => new(22, 22);

    public override void Render(DrawingContext context)
    {
        if (Label is null || !Paths.TryGetValue(Label, out var path))
            return;
        var pen = new Pen(ThemeBrush.Get(this, "AsterlyDimBrush"), 1.6) { LineJoin = PenLineJoin.Round, LineCap = PenLineCap.Round };
        context.DrawGeometry(null, pen, Geometry.Parse(path));
    }
}
