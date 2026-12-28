using Avalonia;
using Avalonia.Controls;

namespace Planner.App.Controls;

/// <summary>
/// Two children side by side, the side one taking a share of the width kept between a minimum and a maximum, so neither a narrow
/// nor a maximised window leaves one of them clipped or stretched (#121). Children are in reading order: main then side, or with
/// <see cref="SideFirst"/> side (on the left) then main. Below <see cref="StackBelow"/> the side child goes under the main one at full
/// width instead. A hidden side child gives the main one the whole width.
/// </summary>
public sealed class AdaptiveSplit : Panel
{
    public static readonly StyledProperty<double> SideShareProperty = AvaloniaProperty.Register<AdaptiveSplit, double>(nameof(SideShare), 0.4);
    public static readonly StyledProperty<double> SideMinProperty = AvaloniaProperty.Register<AdaptiveSplit, double>(nameof(SideMin), 300);
    public static readonly StyledProperty<double> SideMaxProperty = AvaloniaProperty.Register<AdaptiveSplit, double>(nameof(SideMax), 460);
    public static readonly StyledProperty<double> GapProperty = AvaloniaProperty.Register<AdaptiveSplit, double>(nameof(Gap), 16);
    public static readonly StyledProperty<double> StackBelowProperty = AvaloniaProperty.Register<AdaptiveSplit, double>(nameof(StackBelow), 0);
    public static readonly StyledProperty<bool> SideFirstProperty = AvaloniaProperty.Register<AdaptiveSplit, bool>(nameof(SideFirst));

    static AdaptiveSplit() =>
        AffectsMeasure<AdaptiveSplit>(SideShareProperty, SideMinProperty, SideMaxProperty, GapProperty, StackBelowProperty, SideFirstProperty);

    /// <summary>The side child's share of the width, before the minimum and maximum.</summary>
    public double SideShare { get => GetValue(SideShareProperty); set => SetValue(SideShareProperty, value); }

    public double SideMin { get => GetValue(SideMinProperty); set => SetValue(SideMinProperty, value); }

    public double SideMax { get => GetValue(SideMaxProperty); set => SetValue(SideMaxProperty, value); }

    public double Gap { get => GetValue(GapProperty); set => SetValue(GapProperty, value); }

    /// <summary>Below this width the side child goes under the main one; 0 keeps them side by side always.</summary>
    public double StackBelow { get => GetValue(StackBelowProperty); set => SetValue(StackBelowProperty, value); }

    /// <summary>The side child is on the left (a list beside its detail) instead of the right, and on top when stacked.</summary>
    public bool SideFirst { get => GetValue(SideFirstProperty); set => SetValue(SideFirstProperty, value); }

    private Control? Main => Children.Count > (SideFirst ? 1 : 0) ? Children[SideFirst ? 1 : 0] : null;

    private Control? Side => Children.Count > 1 && Children[SideFirst ? 0 : 1] is { IsVisible: true } side ? side : null;

    /// <summary>The side child as last measured, when it is shown.</summary>
    public Control? SideChild => Side;

    private bool Stacked(double width) => Side is not null && width < StackBelow;

    /// <summary>Whether the side child sits under the main one at the current width.</summary>
    public bool IsStacked => Stacked(Bounds.Width);

    /// <summary>The side child's width for a total width: its share, kept between the minimum and the maximum, and never over half.</summary>
    public double SideWidth(double total) =>
        Side is null ? 0 : Math.Min(Math.Clamp(total * SideShare, SideMin, SideMax), Math.Max(0, (total - Gap) / 2));

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 1200 : availableSize.Width;
        if (Stacked(width))
        {
            Main?.Measure(new Size(width, double.PositiveInfinity));
            Side!.Measure(new Size(width, double.PositiveInfinity));
            var height = (Main?.DesiredSize.Height ?? 0) + Gap + Side.DesiredSize.Height;
            return new Size(width, double.IsInfinity(availableSize.Height) ? height : Math.Min(height, availableSize.Height));
        }

        var side = SideWidth(width);
        var main = Side is null ? width : Math.Max(0, width - side - Gap);
        Main?.Measure(new Size(main, availableSize.Height));
        Side?.Measure(new Size(side, availableSize.Height));
        var tallest = Math.Max(Main?.DesiredSize.Height ?? 0, Side?.DesiredSize.Height ?? 0);
        return new Size(width, double.IsInfinity(availableSize.Height) ? tallest : Math.Min(tallest, availableSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var hidden in Children.Skip(2))
            hidden.Arrange(default);

        if (Stacked(finalSize.Width))
        {
            var (upper, lower) = SideFirst ? (Side, Main) : (Main, Side);
            var top = upper?.DesiredSize.Height ?? 0;
            upper?.Arrange(new Rect(0, 0, finalSize.Width, top));
            lower?.Arrange(new Rect(0, top + Gap, finalSize.Width, Math.Max(0, finalSize.Height - top - Gap)));
            return finalSize;
        }

        var side = SideWidth(finalSize.Width);
        var main = Side is null ? finalSize.Width : Math.Max(0, finalSize.Width - side - Gap);
        if (SideFirst)
        {
            Side?.Arrange(new Rect(0, 0, side, finalSize.Height));
            Main?.Arrange(new Rect(Side is null ? 0 : side + Gap, 0, main, finalSize.Height));
        }
        else
        {
            Main?.Arrange(new Rect(0, 0, main, finalSize.Height));
            Side?.Arrange(new Rect(main + Gap, 0, side, finalSize.Height));
        }

        return finalSize;
    }
}
