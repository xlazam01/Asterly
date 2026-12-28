using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace Planner.App.Controls;

/// <summary>
/// Holds Today's keogram and sizes it to the window after each layout pass (#184). Beside the cards it takes the smaller of
/// <see cref="WidthCap"/> and the height the row may have with the rest of the page in view, so the week strip never needs the page
/// scrolled; the row is as tall as the taller of the dial and the cards, so the dial may always be as tall as the cards.
/// When its <see cref="AdaptiveSplit"/> puts the cards below it, it keeps at most the width it had just above that breakpoint, so
/// narrowing the window never makes it grow; the page scrolls there instead.
/// </summary>
public sealed class KeogramFit : Decorator
{
    public static readonly StyledProperty<double> WidthCapProperty = AvaloniaProperty.Register<KeogramFit, double>(nameof(WidthCap), 900);

    /// <summary>Under this the dial is too small to read; the page scrolls rather than shrinking it further.</summary>
    public const double MinHeightFit = 240;

    public KeogramFit() => LayoutUpdated += (_, _) => Fit();

    public double WidthCap { get => GetValue(WidthCapProperty); set => SetValue(WidthCapProperty, value); }

    private void Fit()
    {
        if (Child is not { } child || this.FindAncestorOfType<ScrollViewer>() is not { Viewport.Height: > 0 } page)
            return;

        var split = this.FindAncestorOfType<AdaptiveSplit>();
        var stacked = split is { IsStacked: true };
        var width = stacked ? Math.Min(WidthCap, split!.StackBelow - split.SideMin - split.Gap) : WidthCap;
        var height = double.PositiveInfinity;
        if (!stacked && split is not null)
        {
            // The rest of the page from its measured content, not the scroller's extent: a page shorter than the window has its extent
            // padded to the viewport, which left the dial no room to grow beyond the height it already had.
            var content = (page.Content as Layoutable)?.DesiredSize.Height ?? page.Extent.Height;
            var row = page.Viewport.Height - (content - split.DesiredSize.Height) - 4;
            height = Math.Max(MinHeightFit, Math.Max(row, split.SideChild?.DesiredSize.Height ?? 0));
        }

        if (Math.Abs(child.MaxWidth - width) > 1)
            child.MaxWidth = width;
        if (double.IsInfinity(height) ? !double.IsInfinity(child.MaxHeight) : double.IsInfinity(child.MaxHeight) || Math.Abs(child.MaxHeight - height) > 1)
            child.MaxHeight = height;
    }
}

/// <summary>Gives a control the class "compact" while it is narrower than <c>Compact.Below</c>, for styles to shorten what it shows (#183).</summary>
public static class Compact
{
    public static readonly AttachedProperty<double> BelowProperty = AvaloniaProperty.RegisterAttached<Control, double>("Below", typeof(Compact));

    static Compact() => BelowProperty.Changed.AddClassHandler<Control>((control, _) =>
    {
        control.SizeChanged -= OnSizeChanged;
        control.SizeChanged += OnSizeChanged;
    });

    public static double GetBelow(Control control) => control.GetValue(BelowProperty);

    public static void SetBelow(Control control, double value) => control.SetValue(BelowProperty, value);

    private static void OnSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (sender is Control control)
            control.Classes.Set("compact", e.NewSize.Width > 0 && e.NewSize.Width < GetBelow(control));
    }
}
