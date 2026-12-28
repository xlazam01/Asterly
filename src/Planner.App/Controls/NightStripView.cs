using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Planner.Core;

namespace Planner.App.Controls;

/// <summary>
/// A night of Weather's week ahead (#235) on the meteogram's axis from sunset to sunrise: the dark window shaded, the cloud as bars
/// whose height is the cloud and whose level is the clear / broken / overcast rule, a thin lane for each risk the night has (rain,
/// wind, gusts, dew: none on a quiet night, so its row stays short), the Moon in the keogram's stages, and the whole hours under it. A bar spans a held forecast step, so later nights look as coarse as they are; an outlook night is hatched on top.
/// With the other models on (#237), a "models" lane under the cloud shows per dark hour how many of them agree with MET Norway's cloud
/// level: the bar's height is the share that agrees, its level the same share's. Levels differ by height as well as colour, so night mode reads the same (ADR 0005). The lanes are named on the left, as on the meteogram.
/// </summary>
public sealed class NightStripView : Control
{
    public static readonly StyledProperty<NightStrip?> StripProperty = AvaloniaProperty.Register<NightStripView, NightStrip?>(nameof(Strip));
    public static readonly StyledProperty<bool> OutlookProperty = AvaloniaProperty.Register<NightStripView, bool>(nameof(Outlook));

    static NightStripView()
    {
        AffectsRender<NightStripView>(StripProperty, OutlookProperty);
        AffectsMeasure<NightStripView>(StripProperty);
    }

    public NightStripView() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public NightStrip? Strip { get => GetValue(StripProperty); set => SetValue(StripProperty, value); }

    /// <summary>Too far past the forecast's issue to be trusted (#138): the bars are hatched.</summary>
    public bool Outlook { get => GetValue(OutlookProperty); set => SetValue(OutlookProperty, value); }

    private const double Labels = 92, AxisH = 14, CloudH = 28, LaneH = 10, LanePitch = 15, MoonH = 8;

    // The same lanes on every row, in a fixed order, so the rows are one height and a lane sits at the same place on each (#384, #398).
    // Gusts share the wind lane: both are the yellow wind warning.
    private static readonly (string Name, string Empty)[] Lanes =
        { ("models agree", "no other models"), ("rain", "no rain"), ("wind", "no wind warning"), ("dew", "no dew risk") };

    private const double CloudTop = AxisH + 2;
    private static double LanesTop => CloudTop + CloudH + 5;
    private static double MoonTop => LanesTop + Lanes.Length * LanePitch + 2;

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 480 : availableSize.Width, MoonTop + MoonH + AxisH + 2);

    private double X(double at) => Labels + Math.Clamp(at, 0, 1) * (Bounds.Width - Labels);

    public override void Render(DrawingContext context)
    {
        if (Strip is not { } s)
            return;

        var line = ThemeBrush.Get(this, "AsterlyLineBrush");
        var dim = ThemeBrush.Get(this, "AsterlyDimBrush");
        var grid = ThemeBrush.Get(this, "AsterlyGridBrush");
        var text = ThemeBrush.Get(this, "TextFillColorPrimaryBrush");
        // Lane names are 12 px text in the page's text colour (#398); the dim grey is for what is not a name.
        void Name(string name, double y) => context.DrawText(ThemeBrush.Text(this, name, 12, text), new Point(0, y));

        using (context.PushOpacity(0.06))
            context.DrawRectangle(line, null, new Rect(X(s.DarkFrom), CloudTop, X(s.DarkTo) - X(s.DarkFrom), MoonTop + MoonH - CloudTop));

        // The hour axis above and below, every other whole hour, so the labels never touch at the narrowest width.
        foreach (var tick in s.Ticks.Where((_, i) => i % 2 == 0))
        {
            var label = ThemeBrush.Text(this, tick.Label, 11, text);
            var x = Math.Clamp(X(tick.At) - label.Width / 2, Labels, Math.Max(Labels, Bounds.Width - label.Width));
            context.DrawText(label, new Point(x, 0));
            context.DrawText(label, new Point(x, MoonTop + MoonH + 1));
        }

        Name("cloud", CloudTop + CloudH - 16);
        foreach (var b in s.Bars)
        {
            var width = Math.Max(1, X(b.To) - X(b.From) - 2);
            var bar = Math.Max(2, CloudH * Math.Clamp(b.Cloud / 100, 0, 1));
            context.DrawRectangle(SignalStyle.CloudBrush(this, b.Level), null, new Rect(X(b.From) + 1 + width * 0.1, CloudTop + CloudH - bar, width * 0.8, bar), 2, 2);
        }

        if (Outlook)
        {
            var hatch = new Pen(dim, 1);
            using (context.PushClip(new Rect(Labels, CloudTop, Bounds.Width - Labels, CloudH)))
                for (var x = Labels - CloudH; x < Bounds.Width; x += 6)
                    context.DrawLine(hatch, new Point(x, CloudTop + CloudH), new Point(x + CloudH, CloudTop));
        }

        // Every lane is drawn on every row: a lane with nothing in it says why (#384, #398).
        for (var l = 0; l < Lanes.Length; l++)
        {
            var y = LanesTop + l * LanePitch;
            Name(Lanes[l].Name, y - 3);
            using (context.PushOpacity(0.2))
                context.DrawRectangle(grid, null, new Rect(X(s.DarkFrom), y, Math.Max(2, X(s.DarkTo) - X(s.DarkFrom)), LaneH), 2, 2);
            var empty = true;
            if (l == 0)
            {
                // The other models' agreement with MET Norway's cloud level over the dark hours: one shape per hour.
                foreach (var a in s.Models)
                {
                    empty = false;
                    AgreementShape.Draw(context, a.Level, SignalStyle.BrushFor(this, a.Level), new Point((X(a.From) + X(a.To)) / 2, y + LaneH / 2), 4);
                }
            }
            else
            {
                var risk = l switch { 1 => NightRisk.Rain, 2 => NightRisk.Wind, _ => NightRisk.Dew };
                foreach (var r in s.Risks.Where(r => r.Risk == risk || (risk == NightRisk.Wind && r.Risk == NightRisk.Gust)))
                {
                    empty = false;
                    context.DrawRectangle(SignalStyle.BrushFor(this, r.Level), null, new Rect(X(r.From) + 1, y, Math.Max(3, X(r.To) - X(r.From) - 2), LaneH), 2, 2);
                }
            }

            if (empty)
                context.DrawText(ThemeBrush.Text(this, Lanes[l].Empty, 11, text), new Point(X(s.DarkFrom) + 6, y - 2));
        }

        // The Moon as on the meteogram: nothing while down, slashes while behind the Site's horizon, a silver bar while up.
        Name("Moon", MoonTop - 5);
        using (context.PushOpacity(0.2))
            context.DrawRectangle(grid, null, new Rect(Labels, MoonTop, Bounds.Width - Labels, MoonH), 2, 2);
        var silver = ThemeBrush.Get(this, "AsterlyMoonBrush");
        var slash = new Pen(silver, 1);
        foreach (var span in s.Moon)
            switch (span.Stage)
            {
                case KeogramMoonStage.Hidden:
                    for (var x = X(span.From) + 2; x < X(span.To); x += 5)
                        context.DrawLine(slash, new Point(x, MoonTop + MoonH), new Point(x + 3, MoonTop));
                    break;
                case KeogramMoonStage.Up:
                    using (context.PushOpacity(0.85))
                        context.DrawRectangle(silver, null, new Rect(X(span.From) + 1, MoonTop, Math.Max(1, X(span.To) - X(span.From) - 2), MoonH), 2, 2);
                    break;
            }
    }
}
