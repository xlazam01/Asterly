using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Planner.Core;

namespace Planner.App.Controls;

/// <summary>
/// What the export images (#261): a lane for the target, one for the backup and one for the flats on the night's axis, each named at
/// its left, each stretch filled and named by its filter where it fits, with its first start and last end at its ends (#285), the
/// meridian flip as a dashed line named at its top, and sunset and sunrise under the lanes. An empty backup lane says why in the lane;
/// the flats lane carries its note beside its block (#275). Lanes grow with the width, so the drawing does not shrink to a band (#285).
/// </summary>
public sealed class ExportLanesView : Control
{
    public static readonly StyledProperty<ExportLanes?> LanesProperty = AvaloniaProperty.Register<ExportLanesView, ExportLanes?>(nameof(Lanes));

    static ExportLanesView()
    {
        AffectsRender<ExportLanesView>(LanesProperty);
        AffectsMeasure<ExportLanesView>(LanesProperty);
    }

    public ExportLanesView() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public ExportLanes? Lanes { get => GetValue(LanesProperty); set => SetValue(LanesProperty, value); }

    private const double Top = 16, Gap = 6, Labels = 18;

    private static double LaneFor(double width) => Math.Clamp(width / 30, 24, 48);

    private double Lane => LaneFor(Bounds.Width);

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 400 : availableSize.Width;
        return new(width, Lanes is { } lanes ? Top + lanes.Lanes.Count * (LaneFor(width) + Gap) + Labels : 0);
    }

    private static string Name(ExportLane lane) => $"{lane.Role} · {lane.Name}";

    public override void Render(DrawingContext context)
    {
        if (Lanes is not { } lanes)
            return;

        using var textMode = context.PushRenderOptions(new RenderOptions { TextRenderingMode = TextRenderingMode.Antialias });
        var line = ThemeBrush.Get(this, "AsterlyLineBrush");
        var dim = ThemeBrush.Get(this, "AsterlyDimBrush");
        var grid = new Pen(ThemeBrush.Get(this, "AsterlyGridBrush"), 1);
        var usable = ThemeBrush.Get(this, "AsterlyUsableBrush");
        var onUsable = ThemeBrush.Get(this, "AsterlyWindowBrush");

        var names = lanes.Lanes.Select(l => ThemeBrush.Text(this, Name(l), 12, line)).ToList();
        var left = names.Max(n => n.Width) + 12;
        var width = Math.Max(1, Bounds.Width - left);
        double X(double at) => left + at * width;

        for (var i = 0; i < lanes.Lanes.Count; i++)
        {
            var lane = lanes.Lanes[i];
            var y = Top + i * (Lane + Gap);
            context.DrawText(names[i], new Point(0, y + (Lane - names[i].Height) / 2));
            var box = new Rect(left, y, width, Lane);
            context.DrawRectangle(null, grid, box);
            foreach (var stretch in lane.Stretches)
            {
                var cell = new Rect(X(stretch.From), y, Math.Max(4, (stretch.To - stretch.From) * width), Lane);
                context.DrawRectangle(usable, null, cell);
                context.DrawLine(new Pen(onUsable, 1), cell.TopLeft, cell.BottomLeft);
                var label = ThemeBrush.Text(this, stretch.Label, 11, onUsable);
                if (stretch.Label.Length > 0 && label.Width + 8 <= cell.Width)
                    context.DrawText(label, new Point(cell.X + 4, y + (Lane - label.Height) / 2));
            }

            if (lane.Stretches.Count == 0 && lane.Note is { } note)
            {
                var text = ThemeBrush.Text(this, note, 11, dim);
                context.DrawText(text, new Point(left + 6, y + (Lane - text.Height) / 2));
            }

            if (lane.Stretches.Count == 0)
                continue;

            // #285: the clocks sit outside the first and last stretch, or inside them when the lane's edge leaves no room.
            var from = X(lane.Stretches.Min(s => s.From));
            var to = X(lane.Stretches.Max(s => s.To));
            var right = to;
            if (lane.StartClock is { } startClock)
            {
                var text = ThemeBrush.Text(this, startClock, 11, line);
                context.DrawText(text, new Point(from - text.Width - 4 >= left ? from - text.Width - 4 : from + 4, y + (Lane - text.Height) / 2));
            }

            if (lane.EndClock is { } endClock)
            {
                var text = ThemeBrush.Text(this, endClock, 11, line);
                var x = to + 4 + text.Width <= Bounds.Width ? to + 4 : to - text.Width - 4;
                context.DrawText(text, new Point(x, y + (Lane - text.Height) / 2));
                right = Math.Max(right, x + text.Width);
            }

            // #275: the flats lane's note beside its block, after it when there is room, before it otherwise.
            if (lane.Note is { } aside)
            {
                var text = ThemeBrush.Text(this, aside, 11, dim);
                var x = right + 8 + text.Width <= Bounds.Width ? right + 8 : from - text.Width - 60;
                if (x >= left)
                    context.DrawText(text, new Point(x, y + (Lane - text.Height) / 2));
            }
        }

        var bottom = Top + lanes.Lanes.Count * (Lane + Gap) - Gap;
        if (lanes.FlipAt is { } flip)
        {
            var x = X(flip);
            context.DrawLine(new Pen(line, 2, new DashStyle(new double[] { 2, 2 }, 0)), new Point(x, Top - 2), new Point(x, bottom + 2));
            if (lanes.FlipLabel is { } name)
            {
                var text = ThemeBrush.Text(this, name, 11, line);
                context.DrawText(text, new Point(Math.Clamp(x - text.Width / 2, left, Bounds.Width - text.Width), 0));
            }
        }

        var start = ThemeBrush.Text(this, lanes.StartLabel, 11, dim);
        var end = ThemeBrush.Text(this, lanes.EndLabel, 11, dim);
        context.DrawText(start, new Point(left, bottom + 4));
        context.DrawText(end, new Point(Bounds.Width - end.Width, bottom + 4));
    }
}
