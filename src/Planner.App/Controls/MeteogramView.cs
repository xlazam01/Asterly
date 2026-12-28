using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Planner.App.Theme;
using Planner.Core;

namespace Planner.App.Controls;

/// <summary>
/// The night meteogram of Today, Weather (#112): one axis from sunset to sunrise, the dark window shaded, and a lane per value: the
/// three cloud layers as rows that darken as they thicken, total cloud as bars against the clear limit, rain, air temperature and dew
/// point as two lines with the gap between them shaded, wind as arrows with their speed, the seeing blocks and the Moon in the
/// keogram's stages. With the other models on (#237), a lane under total cloud shows their range of total cloud each hour as a bar in
/// the level of their agreement with MET Norway, and MET Norway's own cloud as a tick across it: a short bar around the tick is
/// agreement, a long one or a tick outside it is not. Pointing at an hour sets <see cref="Readout"/> to every value of that hour; nothing is said otherwise. Lines
/// differ by dash as well as colour, and levels by height and brightness, so night mode reads the same (ADR 0005). What a line or a
/// rule means is said in its lane's name, so the chart needs no legend under it (owner, 2026-10-31).
/// </summary>
public sealed class MeteogramView : Control
{
    public static readonly StyledProperty<Meteogram?> MeteogramProperty = AvaloniaProperty.Register<MeteogramView, Meteogram?>(nameof(Meteogram));
    public static readonly StyledProperty<string?> ReadoutProperty = AvaloniaProperty.Register<MeteogramView, string?>(nameof(Readout));

    private int? _hovered;

    static MeteogramView()
    {
        AffectsRender<MeteogramView>(MeteogramProperty);
        AffectsMeasure<MeteogramView>(MeteogramProperty);
    }

    public MeteogramView()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        PointerMoved += (_, e) => Hover(e.GetPosition(this).X);
        PointerExited += (_, _) => Hover(null);
    }

    public Meteogram? Meteogram { get => GetValue(MeteogramProperty); set => SetValue(MeteogramProperty, value); }

    /// <summary>What the hovered hour holds, in words; null when no hour is hovered.</summary>
    public string? Readout { get => GetValue(ReadoutProperty); set => SetValue(ReadoutProperty, value); }

    private const double Labels = 132, Top = 34;
    private const double LayerH = 16, LayerGap = 3, CloudH = 48, ModelsH = 32, RainH = 24, TempH = 96, WindH = 40, SeeingH = 16, MoonH = 12, MoonNames = 16, Axis = 18, Gap = 12;

    private static double LayersTop => Top;
    private static double CloudTop => LayersTop + 3 * (LayerH + LayerGap) + Gap;
    private static double ModelsTop => CloudTop + CloudH + Gap;
    // The models' lane is always there (#398): with no other models it says so, instead of leaving a gap in the chart.
    private bool HasModels => Meteogram is { Models.Count: > 0 };
    private static double RainTop => ModelsTop + ModelsH + Gap;
    private static double TempTop => RainTop + RainH + Gap;
    private static double WindTop => TempTop + TempH + Gap;
    private static double SeeingTop => WindTop + WindH + Gap;
    private static double MoonTop => SeeingTop + SeeingH + Gap + MoonNames;
    private static double ChartHeight => MoonTop + MoonH + Axis;

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 720 : availableSize.Width, ChartHeight);

    private double X(double at) => Labels + Math.Clamp(at, 0, 1) * (Bounds.Width - Labels - 8);

    private void Hover(double? x)
    {
        int? index = null;
        if (x is { } px && Meteogram is { } m && px >= Labels)
        {
            var at = (px - Labels) / (Bounds.Width - Labels - 8);
            var found = m.Hours.Select((h, i) => (h, i)).FirstOrDefault(p => at >= p.h.From && at < p.h.To);
            if (found.h is not null)
                index = found.i;
        }

        if (index == _hovered)
            return;
        _hovered = index;
        Readout = index is { } i && Meteogram is { } meteogram ? meteogram.Hours[i].Readout : null;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (Meteogram is not { } m || m.Hours.Count == 0)
            return;

        var line = ThemeBrush.Get(this, "AsterlyLineBrush");
        var dim = ThemeBrush.Get(this, "AsterlyDimBrush");
        var grid = ThemeBrush.Get(this, "AsterlyGridBrush");
        var warm = ThemeBrush.Get(this, "AsterlyBlockedBrush");
        var text = ThemeBrush.Get(this, "TextFillColorPrimaryBrush");
        var night = ActualThemeVariant == NightPalette.Variant;
        // Lane names and the words that explain a mark are body-size text in the page's text colour, not the dim grey of the axis (#398).
        void Label(string s, double y) => context.DrawText(ThemeBrush.Text(this, s, 13, text), new Point(0, y));
        void Note(string s, double x, double y) => context.DrawText(ThemeBrush.Text(this, s, 12, text), new Point(x, y));
        double Reach(string s, double size) => ThemeBrush.Text(this, s, size, text).Width;

        // The hour axis at the top and the bottom, whole local hours from sunset to sunrise as on the week rows.
        foreach (var tick in m.Ticks)
        {
            var label = ThemeBrush.Text(this, tick.Label, 12, text);
            var x = Math.Clamp(X(tick.At) - label.Width / 2, Labels - label.Width / 2, Bounds.Width - label.Width);
            context.DrawText(label, new Point(x, 0));
            context.DrawText(label, new Point(x, MoonTop + MoonH + 3));
        }

        // The dark window, faintly shaded behind every lane.
        using (context.PushOpacity(0.06))
            context.DrawRectangle(line, null, new Rect(X(m.DarkFrom), Top - 4, X(m.DarkTo) - X(m.DarkFrom), MoonTop + MoonH - Top + 4));
        Note("dark", X(m.DarkFrom) + 2, 15);

        double Left(MeteogramHour h) => X(h.From) + 1;
        double Width(MeteogramHour h) => Math.Max(1, X(h.To) - X(h.From) - 2);

        // Cloud layers: high on top, as in the sky. An hour the forecast gives no layer for is a dashed outline, not the grey cell of a
        // clear layer, and a layer missing all night says so (owner, 2026-10-31).
        var layers = new (string Name, Func<MeteogramHour, double?> Value)[] { ("high cloud", h => h.High), ("mid cloud", h => h.Mid), ("low cloud", h => h.Low) };
        var missing = new Pen(grid, 1, new DashStyle(new double[] { 2, 2 }, 0));
        // At night the layers stay below the brightest step, which belongs to cloud over the limit (#398).
        var layerMax = night ? 0.6 : 0.85;
        for (var l = 0; l < layers.Length; l++)
        {
            var y = LayersTop + l * (LayerH + LayerGap);
            Label(layers[l].Name, y - 1);
            if (m.Hours.All(h => layers[l].Value(h) is null))
            {
                context.DrawRectangle(null, missing, new Rect(Labels + 1, y, Bounds.Width - Labels - 10, LayerH), 2, 2);
                Note("no data in the forecast", Labels + 6, y);
                continue;
            }

            foreach (var h in m.Hours)
            {
                if (layers[l].Value(h) is not { } v)
                {
                    context.DrawRectangle(null, missing, new Rect(Left(h), y, Width(h), LayerH), 2, 2);
                    continue;
                }

                context.DrawRectangle(grid, null, new Rect(Left(h), y, Width(h), LayerH), 2, 2);
                using (context.PushOpacity(0.1 + layerMax * Math.Clamp(v / 100, 0, 1)))
                    context.DrawRectangle(line, null, new Rect(Left(h), y, Width(h), LayerH), 2, 2);
            }
        }

        // Total cloud against the clear limit, each hour's percentage above its bar. At night the bar over the limit is the brightest
        // step and the one under it the dimmest, so the worst news is the most visible (#398).
        Label("cloud total %", CloudTop);
        var plot = CloudH - 16;
        foreach (var h in m.Hours)
        {
            var bar = Math.Max(1, plot * Math.Clamp(h.Cloud / 100, 0, 1));
            var level = h.Cloud <= m.ClearLimit ? Engine.SignalLevel.Green : h.Cloud <= 2 * m.ClearLimit ? Engine.SignalLevel.Yellow : Engine.SignalLevel.Red;
            context.DrawRectangle(SignalStyle.CloudBrush(this, level), null, new Rect(Left(h) + Width(h) * 0.2, CloudTop + CloudH - bar, Width(h) * 0.6, bar), 2, 2);
            var value = ThemeBrush.Text(this, h.Cloud.ToString("0"), 12, text);
            context.DrawText(value, new Point(Mid(h) - value.Width / 2, CloudTop + CloudH - bar - 15));
        }
        var limitY = CloudTop + CloudH - plot * m.ClearLimit / 100;
        context.DrawLine(new Pen(text, 1, new DashStyle(new double[] { 3, 3 }, 0)), new Point(Labels - 4, limitY), new Point(Bounds.Width - 8, limitY));
        var limitText = $"limit {m.ClearLimit:0} %";
        context.DrawText(ThemeBrush.Text(this, limitText, 12, text), new Point(Labels - 8 - Reach(limitText, 12), limitY - 7));

        // The other models (#237): one shape per hour for how many agree with MET Norway's cloud level. Agreement only: the verdict and
        // the bars above are MET Norway's.
        Label("models agree", ModelsTop - 1);
        var key = 0.0;
        foreach (var (level, word) in new[] { (Engine.SignalLevel.Green, "all"), (Engine.SignalLevel.Yellow, "some"), (Engine.SignalLevel.Red, "none") })
        {
            AgreementShape.Draw(context, level, text, new Point(key + 5, ModelsTop + 23), 4);
            Note(word, key + 12, ModelsTop + 15);
            key += 14 + Reach(word, 12) + 4;
        }
        using (context.PushOpacity(0.2))
            context.DrawRectangle(grid, null, new Rect(Labels + 1, ModelsTop, Bounds.Width - Labels - 10, ModelsH), 2, 2);
        if (!HasModels)
            Note("no other models for this night (off in Settings, or not covering it)", Labels + 6, ModelsTop + 8);
        foreach (var a in m.Models)
            AgreementShape.Draw(context, a.Level, SignalStyle.BrushFor(this, a.Level), new Point((X(a.From) + X(a.To)) / 2, ModelsTop + ModelsH / 2), 7);

        // Rain, on a scale that fills at 2 mm an hour.
        Label("rain mm", RainTop + 2);
        if (m.Hours.All(h => h.RainMm <= 0))
            Note("no rain in the forecast", Labels + 4, RainTop + 4);
        foreach (var h in m.Hours.Where(h => h.RainMm > 0))
        {
            var bar = RainH * Math.Clamp(h.RainMm / 2, 0.08, 1);
            context.DrawRectangle(line, null, new Rect(Left(h) + Width(h) * 0.3, RainTop + RainH - bar, Width(h) * 0.4, bar), 2, 2);
        }

        // Air and dew point on one scale, the gap between them shaded: dew risk is the two lines closing in. The key in the lane name
        // draws each line's own stroke; the values sit at the start, the peak and the end, and the smallest gap is marked.
        Label("air / dew °C", TempTop - 2);
        var airPen = new Pen(warm, 2);
        var dewPen = new Pen(line, 2, new DashStyle(new double[] { 5, 3 }, 0));
        context.DrawLine(airPen, new Point(0, TempTop + 28), new Point(22, TempTop + 28));
        Note("air", 28, TempTop + 20);
        context.DrawLine(dewPen, new Point(0, TempTop + 48), new Point(22, TempTop + 48));
        Note("dew point", 28, TempTop + 40);
        var temps = m.Hours.Select(h => h.TempC).Concat(m.Hours.Where(h => h.DewC is not null).Select(h => h.DewC!.Value)).ToList();
        double lo = Math.Floor(temps.Min() - 1), hi = Math.Ceiling(temps.Max() + 1);
        double Y(double c) => TempTop + 14 + (TempH - 28) * (1 - (c - lo) / (hi - lo));
        var air = m.Hours.Select(h => new Point(Mid(h), Y(h.TempC))).ToList();
        var dews = m.Hours.Where(h => h.DewC is not null).Select(h => new Point(Mid(h), Y(h.DewC!.Value))).ToList();
        if (dews.Count == air.Count && dews.Count > 1)
        {
            var band = new StreamGeometry();
            using (var g = band.Open())
            {
                g.BeginFigure(air[0], true);
                foreach (var p in air.Skip(1))
                    g.LineTo(p);
                foreach (var p in Enumerable.Reverse(dews))
                    g.LineTo(p);
                g.EndFigure(true);
            }
            using (context.PushOpacity(0.15))
                context.DrawGeometry(warm, null, band);
        }
        Polyline(context, air, airPen);
        Polyline(context, dews, dewPen);

        void Value(double value, Point at, bool above)
        {
            var s = ThemeBrush.Text(this, $"{value:0.#}°", 12, text);
            context.DrawText(s, new Point(Math.Clamp(at.X - s.Width / 2, Labels, Bounds.Width - s.Width), above ? at.Y - 17 : at.Y + 3));
        }
        var peak = m.Hours.Select((h, i) => (h, i)).MaxBy(p => p.h.TempC).i;
        foreach (var k in new[] { 0, peak, m.Hours.Count - 1 }.Distinct())
            Value(m.Hours[k].TempC, air[k], true);
        if (dews.Count == air.Count)
        {
            foreach (var k in new[] { 0, m.Hours.Count - 1 }.Distinct())
                Value(m.Hours[k].DewC!.Value, dews[k], false);
            // The smallest gap is the dew risk: a rule between the two lines with its size.
            var tight = m.Hours.Select((h, i) => (h, i)).MinBy(p => p.h.TempC - p.h.DewC!.Value).i;
            var gapPen = new Pen(text, 1.5);
            context.DrawLine(gapPen, new Point(air[tight].X, air[tight].Y + 2), new Point(dews[tight].X, dews[tight].Y - 2));
            var gapText = $"gap {m.Hours[tight].TempC - m.Hours[tight].DewC!.Value:0.0}°";
            var gapLabel = ThemeBrush.Text(this, gapText, 12, text);
            var gapX = air[tight].X + gapLabel.Width + 10 > Bounds.Width ? air[tight].X - gapLabel.Width - 6 : air[tight].X + 6;
            context.DrawText(gapLabel, new Point(gapX, (air[tight].Y + dews[tight].Y) / 2 - 7));
        }

        // Wind: an arrow pointing the way the wind blows, its speed under it.
        Label("wind m/s", WindTop);
        Note("arrow = blows to", 0, WindTop + 18);
        foreach (var h in m.Hours.Where(h => h.From >= -0.01 && h.To <= 1.01))
        {
            var centre = new Point(Mid(h), WindTop + 10);
            var to = ((h.WindFromDeg ?? 180) + 180) * Math.PI / 180;
            var (dx, dy) = (Math.Sin(to) * 9, -Math.Cos(to) * 9);
            var pen = new Pen(h.WindFromDeg is null ? dim : line, 1.6) { LineCap = PenLineCap.Round };
            context.DrawLine(pen, new Point(centre.X - dx, centre.Y - dy), new Point(centre.X + dx, centre.Y + dy));
            var (ax, ay) = (Math.Sin(to + 2.6) * 5, -Math.Cos(to + 2.6) * 5);
            var (bx, by) = (Math.Sin(to - 2.6) * 5, -Math.Cos(to - 2.6) * 5);
            context.DrawLine(pen, new Point(centre.X + dx, centre.Y + dy), new Point(centre.X + dx + ax, centre.Y + dy + ay));
            context.DrawLine(pen, new Point(centre.X + dx, centre.Y + dy), new Point(centre.X + dx + bx, centre.Y + dy + by));
            var speed = ThemeBrush.Text(this, h.GustMs is { } g ? $"{h.WindMs:0}/{g:0}" : $"{h.WindMs:0}", 12, text);
            context.DrawText(speed, new Point(centre.X - speed.Width / 2, WindTop + 22));
        }

        Label("seeing", SeeingTop - 1);
        if (m.Seeing.Count == 0)
            Note("no seeing forecast for this night (7Timer does not cover it)", Labels + 4, SeeingTop);
        foreach (var s in m.Seeing)
            context.DrawRectangle(SignalStyle.BrushFor(this, s.Level), null, new Rect(X(s.From) + 1, SeeingTop, Math.Max(1, X(s.To) - X(s.From) - 2), SeeingH), 3, 3);

        // The Moon as on the keogram's ring: nothing while it is down, slashes while it is behind the horizon in its direction, a silver
        // bar while it is up, each stage named above its stretch (the Moon rule's names). The meteogram has no target, so it never
        // shows the Moon blocking one.
        Label("Moon", MoonTop - 3);
        using (context.PushOpacity(0.2))
            context.DrawRectangle(grid, null, new Rect(Labels + 1, MoonTop, Bounds.Width - Labels - 10, MoonH), 2, 2);
        var silver = ThemeBrush.Get(this, "AsterlyMoonBrush");
        var slash = new Pen(silver, 1);
        foreach (var span in m.Moon)
        {
            switch (span.Stage)
            {
                case KeogramMoonStage.Hidden:
                    for (var x = X(span.From) + 2; x < X(span.To); x += 6)
                        context.DrawLine(slash, new Point(x, MoonTop + MoonH), new Point(x + 4, MoonTop));
                    break;
                case KeogramMoonStage.Up:
                    using (context.PushOpacity(0.85))
                        context.DrawRectangle(silver, null, new Rect(X(span.From) + 1, MoonTop, Math.Max(1, X(span.To) - X(span.From) - 2), MoonH), 2, 2);
                    break;
            }

            var name = span.Stage switch { KeogramMoonStage.Below => "below the horizon", KeogramMoonStage.Hidden => "behind the horizon", _ => "up" };
            if (Reach(name, 12) + 6 <= X(span.To) - X(span.From))
                Note(name, X(span.From) + 3, MoonTop - MoonNames + 1);
        }

        if (_hovered is { } i && i < m.Hours.Count)
        {
            var x = Mid(m.Hours[i]);
            context.DrawLine(new Pen(ThemeBrush.Get(this, "AsterlyTickShadowBrush"), 3), new Point(x, Top - 4), new Point(x, MoonTop + MoonH));
            context.DrawLine(new Pen(ThemeBrush.Get(this, "AsterlyTickBrush"), 1), new Point(x, Top - 4), new Point(x, MoonTop + MoonH));
        }
    }

    private double Mid(MeteogramHour h) => (X(h.From) + X(h.To)) / 2;

    private static void Polyline(DrawingContext context, IReadOnlyList<Point> points, Pen pen)
    {
        for (var i = 0; i + 1 < points.Count; i++)
            context.DrawLine(pen, points[i], points[i + 1]);
    }
}

/// <summary>A level's mark on its own (circle, triangle, square), for a line of text such as a Weather chapter (#112).</summary>
public sealed class SignalMark : Control
{
    public static readonly StyledProperty<Engine.SignalLevel?> LevelProperty = AvaloniaProperty.Register<SignalMark, Engine.SignalLevel?>(nameof(Level));

    static SignalMark() => AffectsRender<SignalMark>(LevelProperty);

    public SignalMark() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public Engine.SignalLevel? Level { get => GetValue(LevelProperty); set => SetValue(LevelProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(12, 12);

    public override void Render(DrawingContext context)
    {
        var brush = SignalStyle.BrushFor(this, Level);
        SignalStyle.DrawMark(context, Level, brush, new Rect(0, 0, 12, 12));
    }
}


/// <summary>
/// One hour of the other models' agreement as a shape (#398): a circle when they all agree with MET Norway, a triangle when some differ,
/// a cross when none agree. The shape carries it, so the colour (or, at night, the brightness) is never the only cue (ADR 0005).
/// </summary>
internal static class AgreementShape
{
    public static void Draw(DrawingContext context, Engine.SignalLevel? level, IBrush brush, Point centre, double radius)
    {
        switch (level)
        {
            case Engine.SignalLevel.Green:
                context.DrawEllipse(brush, null, centre, radius, radius);
                break;
            case Engine.SignalLevel.Yellow:
                var triangle = new StreamGeometry();
                using (var g = triangle.Open())
                {
                    g.BeginFigure(new Point(centre.X, centre.Y - radius), true);
                    g.LineTo(new Point(centre.X + radius, centre.Y + radius * 0.8));
                    g.LineTo(new Point(centre.X - radius, centre.Y + radius * 0.8));
                    g.EndFigure(true);
                }

                context.DrawGeometry(brush, null, triangle);
                break;
            default:
                var pen = new Pen(brush, 2.2) { LineCap = PenLineCap.Round };
                context.DrawLine(pen, new Point(centre.X - radius * 0.8, centre.Y - radius * 0.8), new Point(centre.X + radius * 0.8, centre.Y + radius * 0.8));
                context.DrawLine(pen, new Point(centre.X - radius * 0.8, centre.Y + radius * 0.8), new Point(centre.X + radius * 0.8, centre.Y - radius * 0.8));
                break;
        }
    }
}
