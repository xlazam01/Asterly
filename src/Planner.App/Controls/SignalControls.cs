using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Planner.Core;
using Planner.Engine;

namespace Planner.App.Controls;

/// <summary>Brushes and marks of the traffic-light signals (docs/adr/0005): colour in the day theme, brightness steps at night.</summary>
internal static class SignalStyle
{
    public static IBrush BrushFor(Control control, SignalLevel? level) => ThemeBrush.Get(control, level switch
    {
        SignalLevel.Green => "AsterlySignalGoodBrush",
        SignalLevel.Yellow => "AsterlySignalMidBrush",
        SignalLevel.Red => "AsterlySignalBadBrush",
        _ => "AsterlySignalNoneBrush",
    });

    /// <summary>
    /// The fill of a total-cloud bar (#398). By day it is the level's colour. At night the order of brightness is reversed for this one
    /// signal: cloud over the limit is the brightest step and cloud under it the dimmest, so the worst news is the most visible.
    /// </summary>
    public static IBrush CloudBrush(Control control, SignalLevel level) =>
        control.ActualThemeVariant != Planner.App.Theme.NightPalette.Variant ? BrushFor(control, level)
        : ThemeBrush.Get(control, level switch { SignalLevel.Red => "AsterlyLineBrush", SignalLevel.Yellow => "AsterlyUsableBrush", _ => "AsterlyDimBrush" });

    /// <summary>The mark that goes with a level, so colour is never the only carrier: circle, triangle, square, or an empty ring.</summary>
    public static void DrawMark(DrawingContext context, SignalLevel? level, IBrush brush, Rect box)
    {
        var pen = new Pen(brush, 2);
        switch (level)
        {
            case SignalLevel.Green:
                context.DrawEllipse(brush, null, box.Center, box.Width / 2, box.Height / 2);
                break;
            case SignalLevel.Yellow:
                var triangle = new StreamGeometry();
                using (var g = triangle.Open())
                {
                    g.BeginFigure(new Point(box.Center.X, box.Top), true);
                    g.LineTo(new Point(box.Right, box.Bottom));
                    g.LineTo(new Point(box.Left, box.Bottom));
                    g.EndFigure(true);
                }

                context.DrawGeometry(brush, null, triangle);
                break;
            case SignalLevel.Red:
                context.DrawRectangle(brush, null, box.Deflate(1));
                break;
            default:
                context.DrawEllipse(null, pen, box.Center, box.Width / 2 - 1, box.Height / 2 - 1);
                break;
        }
    }
}

/// <summary>A 0 to 10 score as a mark and ten segments filled up to the score, in the colour of its level (none: empty ring, empty segments).</summary>
public sealed class SignalBar : Control
{
    public static readonly StyledProperty<int?> ScoreProperty = AvaloniaProperty.Register<SignalBar, int?>(nameof(Score));
    public static readonly StyledProperty<SignalLevel?> LevelProperty = AvaloniaProperty.Register<SignalBar, SignalLevel?>(nameof(Level));

    static SignalBar() => AffectsRender<SignalBar>(ScoreProperty, LevelProperty);

    public SignalBar() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public int? Score { get => GetValue(ScoreProperty); set => SetValue(ScoreProperty, value); }

    public SignalLevel? Level { get => GetValue(LevelProperty); set => SetValue(LevelProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 160 : availableSize.Width, 20);

    public override void Render(DrawingContext context)
    {
        var brush = SignalStyle.BrushFor(this, Level);
        var empty = new Pen(ThemeBrush.Get(this, "AsterlyGridBrush"), 1);
        SignalStyle.DrawMark(context, Level, brush, new Rect(0, 2, 16, 16));

        const double gap = 3;
        var left = 24.0;
        var width = (Bounds.Width - left - 9 * gap) / 10;
        for (var i = 0; i < 10; i++)
        {
            var box = new Rect(left + i * (width + gap), 2, Math.Max(2, width), 16);
            if (Score is { } score && i < score)
                context.DrawRectangle(brush, null, box, 2, 2);
            else
                context.DrawRectangle(null, empty, box, 2, 2);
        }
    }
}

/// <summary>
/// The thin strip under a favourability chip in the top bar (2026-11-29): ten cells 4 px tall, as many filled in the level's colour as the
/// score, so the fill carries the value with the number beside it and night mode does not rest on hue (docs/adr/0005).
/// </summary>
public sealed class SignalStrip : Control
{
    public static readonly StyledProperty<int?> ScoreProperty = AvaloniaProperty.Register<SignalStrip, int?>(nameof(Score));
    public static readonly StyledProperty<SignalLevel?> LevelProperty = AvaloniaProperty.Register<SignalStrip, SignalLevel?>(nameof(Level));

    static SignalStrip() => AffectsRender<SignalStrip>(ScoreProperty, LevelProperty);

    public SignalStrip() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public int? Score { get => GetValue(ScoreProperty); set => SetValue(ScoreProperty, value); }

    public SignalLevel? Level { get => GetValue(LevelProperty); set => SetValue(LevelProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 60 : Math.Min(availableSize.Width, 60), 4);

    public override void Render(DrawingContext context)
    {
        var brush = SignalStyle.BrushFor(this, Level);
        var empty = ThemeBrush.Get(this, "AsterlyGridBrush");
        const double gap = 1.5;
        var width = (Bounds.Width - 9 * gap) / 10;
        for (var i = 0; i < 10; i++)
            context.DrawRectangle(Score is { } score && i < score ? brush : empty, null, new Rect(i * (width + gap), 0, Math.Max(1, width), 4), 1, 1);
    }
}

/// <summary>
/// The Preflight tally (#254): one bar split by outcome, each part as wide as its count, filled in its level's colour, a check not
/// run as an empty part; under it each outcome's mark, count and name, so the bar never rests on colour alone (docs/adr/0005).
/// </summary>
public sealed class TallyBar : Control
{
    public static readonly StyledProperty<IReadOnlyList<TallyPart>?> PartsProperty = AvaloniaProperty.Register<TallyBar, IReadOnlyList<TallyPart>?>(nameof(Parts));

    static TallyBar() => AffectsRender<TallyBar>(PartsProperty);

    public TallyBar() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public IReadOnlyList<TallyPart>? Parts { get => GetValue(PartsProperty); set => SetValue(PartsProperty, value); }

    private const double BarHeight = 16, Gap = 3;

    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 320 : availableSize.Width, BarHeight + 22);

    public override void Render(DrawingContext context)
    {
        if (Parts?.Where(p => p.Count > 0).ToList() is not { Count: > 0 } parts)
            return;

        using var textMode = context.PushRenderOptions(new RenderOptions { TextRenderingMode = TextRenderingMode.Antialias });
        var empty = new Pen(ThemeBrush.Get(this, "AsterlyGridBrush"), 1);
        var total = parts.Sum(p => p.Count);
        var width = Bounds.Width - Gap * (parts.Count - 1);
        var x = 0.0;
        foreach (var part in parts)
        {
            var box = new Rect(x, 0, Math.Max(2, width * part.Count / total), BarHeight);
            if (part.Level is null)
                context.DrawRectangle(null, empty, box.Deflate(0.5), 2, 2);
            else
                context.DrawRectangle(SignalStyle.BrushFor(this, part.Level), null, box, 2, 2);
            x = box.Right + Gap;
        }

        var dim = ThemeBrush.Get(this, "AsterlyDimBrush");
        x = 0;
        foreach (var part in parts)
        {
            SignalStyle.DrawMark(context, part.Level, SignalStyle.BrushFor(this, part.Level), new Rect(x, BarHeight + 7, 12, 12));
            var label = ThemeBrush.Text(this, $"{part.Count} {part.Label}", 12, dim);
            context.DrawText(label, new Point(x + 17, BarHeight + 13 - label.Height / 2));
            x += 17 + label.Width + 16;
        }
    }
}

/// <summary>A project filter's progress (#259): a bar filled to the hours done out of the goal; the numbers stand beside it.</summary>
public sealed class FillBar : Control
{
    public static readonly StyledProperty<double> FractionProperty = AvaloniaProperty.Register<FillBar, double>(nameof(Fraction));

    static FillBar() => AffectsRender<FillBar>(FractionProperty);

    public FillBar() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public double Fraction { get => GetValue(FractionProperty); set => SetValue(FractionProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 160 : availableSize.Width, 10);

    public override void Render(DrawingContext context)
    {
        var box = new Rect(0, 0, Bounds.Width, 10);
        var fill = Math.Clamp(Fraction, 0.0, 1.0) * box.Width;
        var line = ThemeBrush.Get(this, "AsterlyLineBrush");
        if (fill > 0)
            context.DrawRectangle(line, null, new Rect(0, 0, Math.Max(2, fill), box.Height), 2, 2);
        context.DrawRectangle(null, new Pen(ThemeBrush.Get(this, "AsterlyGridBrush"), 1), box.Deflate(0.5), 2, 2);

        // #279: past 1 (a target larger than the frame) the bar is full and a gap marks where the frame's edge falls, so the overflow
        // reads by position and in night mode too, without a colour.
        if (Fraction > 1.0)
        {
            var edge = box.Width / Fraction;
            context.DrawLine(new Pen(ThemeBrush.Get(this, "AsterlyWindowBrush"), 3), new Point(edge, -1), new Point(edge, box.Height + 1));
        }
    }
}

/// <summary>
/// A project's week (#259): one small cell per night of the week strip, filled from the bottom to the usable share of the night's dark
/// in the night's level, the day above and the hours under it, so the level never rests on colour alone; the planned night is ringed.
/// </summary>
public sealed class NightCells : Control
{
    public static readonly StyledProperty<IReadOnlyList<ProjectNight>?> NightsProperty =
        AvaloniaProperty.Register<NightCells, IReadOnlyList<ProjectNight>?>(nameof(Nights));

    static NightCells() => AffectsRender<NightCells>(NightsProperty);

    public NightCells() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public IReadOnlyList<ProjectNight>? Nights { get => GetValue(NightsProperty); set => SetValue(NightsProperty, value); }

    private const double Gap = 4, LabelHeight = 14, BoxHeight = 18;

    // #295: the week takes the card's full width, like the progress bars and the season strip above and below it.
    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 280 : availableSize.Width, LabelHeight * 2 + BoxHeight + 2);

    public override void Render(DrawingContext context)
    {
        if (Nights is not { Count: > 0 } nights)
            return;

        using var textMode = context.PushRenderOptions(new RenderOptions { TextRenderingMode = TextRenderingMode.Antialias });
        var dim = ThemeBrush.Get(this, "AsterlyDimBrush");
        var grid = new Pen(ThemeBrush.Get(this, "AsterlyGridBrush"), 1);
        var planned = new Pen(ThemeBrush.Get(this, "AsterlyLineBrush"), 2);
        var width = (Bounds.Width - Gap * (nights.Count - 1)) / nights.Count;
        for (var i = 0; i < nights.Count; i++)
        {
            var night = nights[i];
            var x = i * (width + Gap);
            var day = ThemeBrush.Text(this, night.Day, 11, dim);
            context.DrawText(day, new Point(x + (width - day.Width) / 2, 0));

            var box = new Rect(x, LabelHeight, width, BoxHeight);
            // A night with nothing usable keeps its red as a thin line along the bottom, empty above it.
            if (night.Hours > 0 || night.Level is not null)
            {
                var height = night.Hours > 0 ? Math.Max(3, night.Fill * box.Height) : 2;
                context.DrawRectangle(SignalStyle.BrushFor(this, night.Level), null, new Rect(box.Left, box.Bottom - height, box.Width, height), 1, 1);
            }

            context.DrawRectangle(null, night.IsPlanned ? planned : grid, box.Deflate(night.IsPlanned ? 1 : 0.5), 2, 2);
            var hours = ThemeBrush.Text(this, night.HoursText, 11, dim);
            context.DrawText(hours, new Point(x + (width - hours.Width) / 2, box.Bottom + 1));
        }
    }
}

/// <summary>A mosaic's panels as a small grid, columns by rows, from the row's "2×1" (#248), so the count reads before its number.</summary>
public sealed class PanelGrid : Control
{
    public static readonly StyledProperty<string?> PanelsProperty = AvaloniaProperty.Register<PanelGrid, string?>(nameof(Panels));

    static PanelGrid() => AffectsMeasure<PanelGrid>(PanelsProperty);

    public PanelGrid() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public string? Panels { get => GetValue(PanelsProperty); set => SetValue(PanelsProperty, value); }

    private const double Cell = 5, Gap = 1;

    private (int Columns, int Rows) Size() =>
        Panels?.Split('×') is [var c, var r] && int.TryParse(c, out var columns) && int.TryParse(r, out var rows)
            ? (Math.Clamp(columns, 1, 6), Math.Clamp(rows, 1, 6))
            : (0, 0);

    protected override Size MeasureOverride(Size availableSize)
    {
        var (columns, rows) = Size();
        return new(columns * (Cell + Gap), rows * (Cell + Gap));
    }

    public override void Render(DrawingContext context)
    {
        var (columns, rows) = Size();
        var pen = new Pen(ThemeBrush.Get(this, "AsterlyLineBrush"), 1);
        for (var c = 0; c < columns; c++)
            for (var r = 0; r < rows; r++)
                context.DrawRectangle(null, pen, new Rect(c * (Cell + Gap) + 0.5, r * (Cell + Gap) + 0.5, Cell, Cell));
    }
}

/// <summary>The picked target through the night: one coloured cell per stretch, green usable, yellow up but not usable, red below the horizon.</summary>
public sealed class AvailabilityBar : Control
{
    public static readonly StyledProperty<double?> MarkerAtProperty = AvaloniaProperty.Register<AvailabilityBar, double?>(nameof(MarkerAt));

    /// <summary>A vertical mark at this fraction of the axis (the meridian on Frame), drawn over the strip; null for none.</summary>
    public double? MarkerAt { get => GetValue(MarkerAtProperty); set => SetValue(MarkerAtProperty, value); }

    public static readonly StyledProperty<AvailabilityStrip?> StripProperty = AvaloniaProperty.Register<AvailabilityBar, AvailabilityStrip?>(nameof(Strip));

    public static readonly StyledProperty<bool> ShowLabelsProperty = AvaloniaProperty.Register<AvailabilityBar, bool>(nameof(ShowLabels), true);

    static AvailabilityBar()
    {
        AffectsRender<AvailabilityBar>(StripProperty, ShowLabelsProperty, MarkerAtProperty);
        AffectsMeasure<AvailabilityBar>(StripProperty, ShowLabelsProperty);
    }

    /// <summary>Without labels the bar is a slim strip for a list row.</summary>
    public bool ShowLabels { get => GetValue(ShowLabelsProperty); set => SetValue(ShowLabelsProperty, value); }

    public AvailabilityBar() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public AvailabilityStrip? Strip { get => GetValue(StripProperty); set => SetValue(StripProperty, value); }

    /// <summary>Neighbouring cells with the same cause, as one stretch each (#135); none for a strip without causes.</summary>
    public static IReadOnlyList<(double From, double To, AvailabilityCause Cause)> Runs(AvailabilityStrip strip)
    {
        var runs = new List<(double From, double To, AvailabilityCause Cause)>();
        foreach (var cell in strip.Cells)
        {
            if (cell.Cause is not { } cause)
                continue;
            if (runs.Count > 0 && runs[^1].Cause == cause && Math.Abs(runs[^1].To - cell.From) < 1e-9)
                runs[^1] = (runs[^1].From, cell.To, cause);
            else
                runs.Add((cell.From, cell.To, cause));
        }

        return runs;
    }

    /// <summary>The cause under the pointer, as the tooltip (#135): what blocks the target at that time of the night.</summary>
    protected override void OnPointerMoved(Avalonia.Input.PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (Strip is not { } strip || Bounds.Width <= 0)
            return;

        var at = e.GetPosition(this).X / Bounds.Width;
        var cell = strip.Cells.FirstOrDefault(c => at >= c.From && at <= c.To);
        if (cell?.CauseText(strip.LimitLabel) is { } text)
            ToolTip.SetTip(this, char.ToUpperInvariant(text[0]) + text[1..]);
    }

    /// <summary>The name of each mark, written under its stretch (#261).</summary>
    private static readonly (AvailabilityCause Cause, string Name)[] KeyNames =
    {
        (AvailabilityCause.Twilight, "twilight"), (AvailabilityCause.BelowLimit, "under the limit"),
        (AvailabilityCause.Moon, "the Moon"), (AvailabilityCause.ShortWindow, "window too short"), (AvailabilityCause.Cloud, "cloud"),
    };

    private const double LabelsHeight = 40, KeyHeight = 20;

    private bool HasKey => ShowLabels && Strip is { } strip && Runs(strip).Count > 0;

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width, ShowLabels ? LabelsHeight + (HasKey ? KeyHeight : 0) : 10);

    /// <summary>A cause's pattern over a stretch from left to right, between top and top + height.</summary>
    private static void DrawCause(DrawingContext context, Pen mark, AvailabilityCause cause, double left, double right, double top, double height)
    {
        switch (cause)
        {
            case AvailabilityCause.Twilight:
                for (var x = left + 2; x < right - 1; x += 4)
                    context.DrawRectangle(mark.Brush, null, new Rect(x, top + height / 2 - 0.75, 1.5, 1.5));
                break;
            case AvailabilityCause.BelowLimit:
                context.DrawLine(mark, new Point(left + 1, top + height / 2), new Point(right - 1, top + height / 2));
                break;
            case AvailabilityCause.Moon:
                for (var x = left; x < right; x += 5)
                    context.DrawLine(mark, new Point(x, top + height), new Point(Math.Min(right, x + height / 2), top));
                break;
            case AvailabilityCause.ShortWindow:
                for (var x = left + 2; x < right - 1; x += 6)
                    context.DrawLine(mark, new Point(x, top + height * 0.25), new Point(x, top + height * 0.75));
                break;
            case AvailabilityCause.Cloud:
                var wave = new StreamGeometry();
                using (var path = wave.Open())
                {
                    path.BeginFigure(new Point(left + 1, top + height / 2), false);
                    for (var x = left + 1; x <= right - 1; x += 1)
                        path.LineTo(new Point(x, top + height / 2 + Math.Sin((x - left) * Math.PI / 4) * height * 0.2));
                    path.EndFigure(false);
                }

                context.DrawGeometry(null, mark, wave);
                break;
        }
    }

    public override void Render(DrawingContext context)
    {
        if (Strip is not { } strip)
            return;

        using var textMode = context.PushRenderOptions(new RenderOptions { TextRenderingMode = TextRenderingMode.Antialias });
        var width = Bounds.Width;
        var height = ShowLabels ? 20.0 : 10.0;
        foreach (var cell in strip.Cells)
            context.DrawRectangle(SignalStyle.BrushFor(this, cell.Level), null, new Rect(cell.From * width, 0, Math.Max(1, (cell.To - cell.From) * width + 0.5), height));

        // What blocks each stretch (#135) is drawn as a pattern as well as said in the tooltip, so it does not rest on colour (ADR 0005):
        // dots for twilight, a line along the middle for under the limit, slashes for the Moon, ticks for a window too short, a wave for
        // cloud (#251).
        var mark = new Pen(ThemeBrush.Get(this, "AsterlyLineBrush"), 1);
        var runs = Runs(strip);
        foreach (var (from, to, cause) in runs)
            DrawCause(context, mark, cause, from * width, to * width, 0, height);

        context.DrawRectangle(null, new Pen(ThemeBrush.Get(this, "AsterlyGridBrush"), 1), new Rect(0, 0, width, height));
        if (MarkerAt is { } at)
            context.DrawLine(new Pen(ThemeBrush.Get(this, "AsterlyLineBrush"), 2, new DashStyle(new double[] { 2, 2 }, 0)), new Point(at * width, -2), new Point(at * width, height + 2));
        if (!ShowLabels)
            return;

        var dim = ThemeBrush.Get(this, "AsterlyDimBrush");
        var start = ThemeBrush.Text(this, strip.StartLabel, 11, dim);
        var end = ThemeBrush.Text(this, strip.EndLabel, 11, dim);
        context.DrawText(start, new Point(0, 22));
        context.DrawText(end, new Point(width - end.Width, 22));

        // #261: no key line; each stretch is named under itself where the name fits, so the marks need no legend.
        var after = 0.0;
        foreach (var (from, to, cause) in runs)
        {
            if (KeyNames.FirstOrDefault(k => k.Cause == cause).Name is not { } name)
                continue;
            var label = ThemeBrush.Text(this, name, 11, dim);
            var x = Math.Clamp((from + to) / 2 * width - label.Width / 2, 0, Math.Max(0, width - label.Width));
            if (label.Width > (to - from) * width + 24 || x < after)
                continue;
            context.DrawText(label, new Point(x, LabelsHeight + 2));
            after = x + label.Width + 8;
        }
    }
}

/// <summary>
/// The sensor's field of view and the target's size to one scale: a rectangle for the sensor with its long side along the target's
/// major axis (the framing the export writes), and an ellipse for the target. A target larger than the sensor spills out of the
/// rectangle, which is what "mosaic available" looks like. Without a size only the sensor is drawn.
/// </summary>
public sealed class FramingDiagram : Control
{
    public static readonly StyledProperty<FrameVisual?> VisualProperty = AvaloniaProperty.Register<FramingDiagram, FrameVisual?>(nameof(Visual));

    static FramingDiagram() => AffectsRender<FramingDiagram>(VisualProperty);

    public FramingDiagram() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public FrameVisual? Visual { get => GetValue(VisualProperty); set => SetValue(VisualProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(double.IsInfinity(availableSize.Width) ? 380 : availableSize.Width, 230);

    /// <summary>Pixels per degree that fits the larger of the sensor and the target in the given box with a margin.</summary>
    public static double ScaleFor(FrameVisual visual, Size box)
    {
        var objectWidth = (visual.ObjectMajorArcmin ?? 0) / 60.0;
        var objectHeight = (visual.ObjectMinorArcmin ?? visual.ObjectMajorArcmin ?? 0) / 60.0;
        var needWidth = Math.Max(visual.FovWidthDeg, objectWidth);
        var needHeight = Math.Max(visual.FovHeightDeg, objectHeight);
        return Math.Min(box.Width / needWidth, box.Height / needHeight) * 0.86;
    }

    public override void Render(DrawingContext context)
    {
        if (Visual is not { } visual)
            return;

        using var textMode = context.PushRenderOptions(new RenderOptions { TextRenderingMode = TextRenderingMode.Antialias });
        var line = ThemeBrush.Get(this, "AsterlyLineBrush");
        var dim = ThemeBrush.Get(this, "AsterlyDimBrush");
        var grid = ThemeBrush.Get(this, "AsterlyGridBrush");
        var centre = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var scale = ScaleFor(visual, new Size(Bounds.Width, Bounds.Height - 40));

        if (visual.ObjectMajorArcmin is { } major)
        {
            var rx = major / 60.0 * scale / 2;
            var ry = (visual.ObjectMinorArcmin ?? major) / 60.0 * scale / 2;
            using (context.PushOpacity(0.30))
                context.DrawEllipse(line, null, centre, rx, ry);
            context.DrawEllipse(null, new Pen(line, 1.5, new DashStyle(new double[] { 3, 2 }, 0)), centre, rx, ry);
        }

        var fov = new Rect(centre.X - visual.FovWidthDeg * scale / 2, centre.Y - visual.FovHeightDeg * scale / 2, visual.FovWidthDeg * scale, visual.FovHeightDeg * scale);
        context.DrawRectangle(null, new Pen(line, 3), fov);
        context.DrawRectangle(null, new Pen(grid, 1), new Rect(0, 0, Bounds.Width, Bounds.Height));

        // #261: no legend line; the sensor and the target are named at their own outlines.
        var number = System.Globalization.CultureInfo.InvariantCulture;
        var sensor = ThemeBrush.Text(this, $"sensor {visual.FovWidthDeg.ToString("0.00", number)} x {visual.FovHeightDeg.ToString("0.00", number)}°", 11, line);
        // Left of the rectangle's top corner, clear of a target that spills out above it; above it when there is no room.
        context.DrawText(sensor, fov.X - sensor.Width - 8 >= 2
            ? new Point(fov.X - sensor.Width - 8, fov.Y)
            : new Point(Math.Max(2, fov.X), Math.Max(2, fov.Y - sensor.Height - 2)));
        if (visual.ObjectMajorArcmin is { } m)
        {
            var target = ThemeBrush.Text(this, $"target {m.ToString("0", number)} x {(visual.ObjectMinorArcmin ?? m).ToString("0", number)}′", 11, dim);
            var ry = (visual.ObjectMinorArcmin ?? m) / 60.0 * scale / 2;
            context.DrawText(target, new Point(Math.Clamp(centre.X - target.Width / 2, 2, Math.Max(2, Bounds.Width - target.Width - 2)),
                Math.Min(Bounds.Height - target.Height - 2, Math.Max(fov.Bottom, centre.Y + ry) + 2)));
        }
    }
}
