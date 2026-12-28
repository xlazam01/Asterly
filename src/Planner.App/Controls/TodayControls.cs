using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Planner.Core;

namespace Planner.App.Controls;

/// <summary>
/// The night from sunset to sunrise as one strip (#109): each twilight stage a block with as much ink as its sky is dark, the dark
/// window solid, and under it a thinner bar where the Moon is up. Ink alone carries the stages, so both themes and night mode read
/// the same (ADR 0005). The stages are named above their bands, alternating between two rows so the narrow twilight bands never
/// collide, and each boundary's time sits under the Moon bar (#388); sunset and sunrise end the lowest row.
/// </summary>
public sealed class SkyStrip : Control
{
    public static readonly StyledProperty<IReadOnlyList<SkyPhase>?> PhasesProperty =
        AvaloniaProperty.Register<SkyStrip, IReadOnlyList<SkyPhase>?>(nameof(Phases));
    public static readonly StyledProperty<IReadOnlyList<MeteogramMoon>?> MoonProperty =
        AvaloniaProperty.Register<SkyStrip, IReadOnlyList<MeteogramMoon>?>(nameof(Moon));
    public static readonly StyledProperty<IReadOnlyList<AxisSpan>?> MoonFreeProperty =
        AvaloniaProperty.Register<SkyStrip, IReadOnlyList<AxisSpan>?>(nameof(MoonFree));
    public static readonly StyledProperty<string?> StartLabelProperty = AvaloniaProperty.Register<SkyStrip, string?>(nameof(StartLabel));
    public static readonly StyledProperty<string?> EndLabelProperty = AvaloniaProperty.Register<SkyStrip, string?>(nameof(EndLabel));

    static SkyStrip() => AffectsRender<SkyStrip>(PhasesProperty, MoonProperty, MoonFreeProperty, StartLabelProperty, EndLabelProperty);

    public SkyStrip() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public IReadOnlyList<SkyPhase>? Phases { get => GetValue(PhasesProperty); set => SetValue(PhasesProperty, value); }

    /// <summary>The Moon's stages through the night, drawn as on the keogram and Weather: empty while down, slashes while behind the horizon, silver while up.</summary>
    public IReadOnlyList<MeteogramMoon>? Moon { get => GetValue(MoonProperty); set => SetValue(MoonProperty, value); }

    /// <summary>The Moon-free dark time (#201), drawn between the lanes as a bracket: a bar with an upright end at each side.</summary>
    public IReadOnlyList<AxisSpan>? MoonFree { get => GetValue(MoonFreeProperty); set => SetValue(MoonFreeProperty, value); }

    /// <summary>Local sunset and sunrise, written at the two ends under the strip.</summary>
    public string? StartLabel { get => GetValue(StartLabelProperty); set => SetValue(StartLabelProperty, value); }

    public string? EndLabel { get => GetValue(EndLabelProperty); set => SetValue(EndLabelProperty, value); }

    private const double NameRows = 28, SkyHeight = 28, Gap = 12, MoonHeight = 10, TimeRows = 42;

    /// <summary>Where the strip's top sits and where the Moon bar does; the Sky and Moon labels at the left start from these.</summary>
    private const double StripTop = NameRows, MoonTop = NameRows + SkyHeight + Gap;

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 480 : availableSize.Width, MoonTop + MoonHeight + 4 + TimeRows);

    /// <summary>"Civil dusk" is "Civil" and "Astronomical dawn" is "Astro": the strip says dusk or dawn by its side of the Dark band.</summary>
    internal static string ShortName(string name) =>
        name.Replace(" dusk", "").Replace(" dawn", "").Replace("Astronomical", "Astro");

    public override void Render(DrawingContext context)
    {
        // Grey-scale text, as on the keogram: night mode must not show colour fringes.
        using var textMode = context.PushRenderOptions(new RenderOptions { TextRenderingMode = TextRenderingMode.Antialias });
        var width = Bounds.Width;
        var line = ThemeBrush.Get(this, "AsterlyLineBrush");
        var dim = ThemeBrush.Get(this, "AsterlyDimBrush");
        var phases = Phases ?? Array.Empty<SkyPhase>();
        // Over the page itself, not the grey track: a stage's ink is then its darkness alone, and an outline closes the strip.
        foreach (var phase in phases)
            using (context.PushOpacity(phase.Darkness))
                context.DrawRectangle(line, null, new Rect(width * phase.Start, StripTop, Math.Max(0, width * (phase.End - phase.Start)), SkyHeight));
        context.DrawRectangle(null, new Pen(ThemeBrush.Get(this, "AsterlyRuleBrush"), 1), new Rect(0.5, StripTop + 0.5, Math.Max(0, width - 1), SkyHeight - 1));

        // The stage names over their bands, alternating rows; a name that would run into the last one in its row is left out.
        var rowEnd = new double[2] { double.NegativeInfinity, double.NegativeInfinity };
        var leader = new Pen(ThemeBrush.Get(this, "AsterlyRuleBrush"), 1);
        for (var i = 0; i < phases.Count; i++)
        {
            var phase = phases[i];
            var name = ThemeBrush.Text(this, ShortName(phase.Name), 11, dim);
            var row = i % 2;
            var x = Math.Clamp(width * (phase.Start + phase.End) / 2 - name.Width / 2, 0, Math.Max(0, width - name.Width));
            if (x < rowEnd[row] + 6)
                continue;
            rowEnd[row] = x + name.Width;
            context.DrawText(name, new Point(x, row == 0 ? NameRows / 2 : 0));
            if (row == 1)
            {
                var centre = x + name.Width / 2;
                context.DrawLine(leader, new Point(centre, NameRows / 2), new Point(centre, StripTop));
            }
        }

        var bracket = new Pen(ThemeBrush.Get(this, "AsterlyTickBrush"), 2, lineCap: PenLineCap.Flat);
        foreach (var free in MoonFree ?? Array.Empty<AxisSpan>())
        {
            var (from, to, y) = (width * free.From, width * free.To, StripTop + SkyHeight + Gap / 2);
            context.DrawLine(bracket, new Point(from, y), new Point(to, y));
            context.DrawLine(bracket, new Point(from + 1, StripTop + SkyHeight + 1), new Point(from + 1, y + 1));
            context.DrawLine(bracket, new Point(to - 1, StripTop + SkyHeight + 1), new Point(to - 1, y + 1));
        }

        // The Moon's bar: a dim track for the whole axis, filled where the Moon is above the horizon.
        context.DrawRectangle(ThemeBrush.Get(this, "AsterlyTrackBrush"), null, new Rect(0, MoonTop, width, MoonHeight), 2, 2);
        var silver = ThemeBrush.Get(this, "AsterlyMoonBrush");
        var slash = new Pen(silver, 1);
        foreach (var span in Moon ?? Array.Empty<MeteogramMoon>())
            switch (span.Stage)
            {
                case KeogramMoonStage.Hidden:
                    for (var x = width * span.From + 2; x < width * span.To; x += 6)
                        context.DrawLine(slash, new Point(x, MoonTop + MoonHeight), new Point(x + 4, MoonTop));
                    break;
                case KeogramMoonStage.Up:
                    using (context.PushOpacity(0.85))
                        context.DrawRectangle(silver, null, new Rect(width * span.From, MoonTop, width * (span.To - span.From), MoonHeight), 2, 2);
                    break;
            }

        // The time of every boundary between two stages under the Moon bar, alternating rows, and sunset and sunrise on the third row.
        var timesTop = MoonTop + MoonHeight + 4;
        var tick = new Pen(dim, 1);
        for (var i = 1; i < phases.Count; i++)
        {
            var text = ThemeBrush.Text(this, phases[i - 1].To, 11, dim);
            var at = width * phases[i].Start;
            var x = Math.Clamp(at - text.Width / 2, 0, Math.Max(0, width - text.Width));
            var y = timesTop + (i % 2) * 14;
            context.DrawLine(tick, new Point(at, MoonTop + MoonHeight), new Point(at, y + 1));
            context.DrawText(text, new Point(x, y));
        }

        if (!string.IsNullOrEmpty(StartLabel))
            context.DrawText(ThemeBrush.Text(this, "Sunset " + StartLabel, 11, dim), new Point(0, timesTop + 28));
        if (!string.IsNullOrEmpty(EndLabel))
        {
            var end = ThemeBrush.Text(this, "Sunrise " + EndLabel, 11, dim);
            context.DrawText(end, new Point(Math.Max(0, width - end.Width), timesTop + 28));
        }
    }
}

/// <summary>
/// A year on the Season panel (#111): one upright bar per night, as high as the target's usable hours and in the colour of their
/// level (brightness steps at night, ADR 0005), or the Moon-free share of each night in grey; a line marks the chosen night, and the
/// months can be written under it. Height carries the hours, so colour is never the only carrier.
/// </summary>
public sealed class SeasonChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<SeasonCell>?> CellsProperty =
        AvaloniaProperty.Register<SeasonChart, IReadOnlyList<SeasonCell>?>(nameof(Cells));
    public static readonly StyledProperty<IReadOnlyList<double>?> MoonFreeProperty =
        AvaloniaProperty.Register<SeasonChart, IReadOnlyList<double>?>(nameof(MoonFree));
    public static readonly StyledProperty<double> MarkerAtProperty = AvaloniaProperty.Register<SeasonChart, double>(nameof(MarkerAt));
    public static readonly StyledProperty<IReadOnlyList<AxisTick>?> MonthsProperty =
        AvaloniaProperty.Register<SeasonChart, IReadOnlyList<AxisTick>?>(nameof(Months));

    public static readonly StyledProperty<string?> LaneProperty = AvaloniaProperty.Register<SeasonChart, string?>(nameof(Lane));
    public static readonly StyledProperty<string?> ScaleTopProperty = AvaloniaProperty.Register<SeasonChart, string?>(nameof(ScaleTop));

    static SeasonChart() => AffectsRender<SeasonChart>(CellsProperty, MoonFreeProperty, MarkerAtProperty, MonthsProperty, LaneProperty, ScaleTopProperty);

    public SeasonChart() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public IReadOnlyList<SeasonCell>? Cells { get => GetValue(CellsProperty); set => SetValue(CellsProperty, value); }

    public IReadOnlyList<double>? MoonFree { get => GetValue(MoonFreeProperty); set => SetValue(MoonFreeProperty, value); }

    public double MarkerAt { get => GetValue(MarkerAtProperty); set => SetValue(MarkerAtProperty, value); }

    /// <summary>When set, the month names are written under the bars and a faint line starts each month.</summary>
    public IReadOnlyList<AxisTick>? Months { get => GetValue(MonthsProperty); set => SetValue(MonthsProperty, value); }

    /// <summary>#295: what the bars are, written at the lane's left ("usable hours"), instead of a caption under the chart.</summary>
    public string? Lane { get => GetValue(LaneProperty); set => SetValue(LaneProperty, value); }

    /// <summary>#295: the value a full-height bar stands for ("6 h", "100 %"), written at the lane's right.</summary>
    public string? ScaleTop { get => GetValue(ScaleTopProperty); set => SetValue(ScaleTopProperty, value); }

    private const double Labels = 14;

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 480 : availableSize.Width, (Cells is null ? 16 : 32) + (Months is null ? 0 : Labels));

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        var height = Bounds.Height - (Months is null ? 0 : Labels);
        context.DrawRectangle(ThemeBrush.Get(this, "AsterlyTrackBrush"), null, new Rect(0, 0, width, height), 2, 2);

        var count = Cells?.Count ?? MoonFree?.Count ?? 0;
        if (count > 0)
        {
            var step = width / count;
            for (var n = 0; n < count; n++)
            {
                var (fill, brush) = Cells is { } cells
                    ? (cells[n].Fill, cells[n].Level is null ? null : SignalStyle.BrushFor(this, cells[n].Level))
                    : (MoonFree![n], ThemeBrush.Get(this, "AsterlyGaugeBrush"));
                if (brush is null || fill <= 0)
                    continue;

                var bar = height * Math.Clamp(fill, 0, 1);
                context.DrawRectangle(brush, null, new Rect(n * step, height - bar, Math.Max(step, 1), bar));
            }
        }

        var dim = ThemeBrush.Get(this, "AsterlyDimBrush");
        if (Months is { } months)
        {
            var typeface = ThemeBrush.Face(this);
            foreach (var month in months)
            {
                using (context.PushOpacity(0.5))
                    context.DrawLine(new Pen(dim, 1), new Point(width * month.At, 0), new Point(width * month.At, height));
                if (month.Label is { } label)
                    context.DrawText(new FormattedText(label, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 10, dim),
                        new Point(width * month.At + 2, height + 1));
            }
        }

        // The lane's name and its full-scale value inside the track, each on a backing so a bar under it does not hide it.
        void Tag(string? text, bool right)
        {
            if (text is null)
                return;
            var formatted = new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                ThemeBrush.Face(this), 10, ThemeBrush.Get(this, "AsterlyTickBrush"));
            var at = new Point(right ? width - formatted.Width - 6 : 4, 1);
            using (context.PushOpacity(0.7))
                context.DrawRectangle(ThemeBrush.Get(this, "AsterlyTickShadowBrush"), null,
                    new Rect(at.X - 2, at.Y, formatted.Width + 4, formatted.Height), 2, 2);
            context.DrawText(formatted, at);
        }

        Tag(Lane, right: false);
        Tag(ScaleTop, right: true);

        // The chosen night: a dark line under a bright one, so it shows on any bar and on the empty track alike.
        var x = width * MarkerAt;
        context.DrawLine(new Pen(ThemeBrush.Get(this, "AsterlyTickShadowBrush"), 4), new Point(x, -2), new Point(x, height + 2));
        context.DrawLine(new Pen(ThemeBrush.Get(this, "AsterlyTickBrush"), 2), new Point(x, -2), new Point(x, height + 2));
    }
}
