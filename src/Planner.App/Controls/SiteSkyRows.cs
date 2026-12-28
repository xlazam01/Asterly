using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Planner.App.Controls;

/// <summary>
/// The Site page's sky rows (#449): an <see cref="AdaptiveSplit"/> and a row under it, holding the all-sky card, the Sky dome
/// (<c>site.dome</c>) and Declination reach (<c>site.reach</c>). With an all-sky camera the split holds its picture with the dome to the
/// right and Declination reach goes into the row below; without one the dome stands on the left beside Declination reach, as before.
/// </summary>
public sealed class SiteSkyRows : StackPanel
{
    public static readonly StyledProperty<bool> HasAllSkyProperty = AvaloniaProperty.Register<SiteSkyRows, bool>(nameof(HasAllSky));

    private bool? _placed;

    /// <summary>The Sky dome's card: the 520 px dome and the card's padding.</summary>
    private const double DomeCardWidth = 552;

    static SiteSkyRows()
    {
        // Not while Avalonia is still handing the DataContext down the tree: moving children there breaks its walk.
        HasAllSkyProperty.Changed.AddClassHandler<SiteSkyRows>((rows, _) => Dispatcher.UIThread.Post(rows.Place));
    }

    public bool HasAllSky { get => GetValue(HasAllSkyProperty); set => SetValue(HasAllSkyProperty, value); }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Place();
    }

    private void Place()
    {
        if (Children.Count < 2 || Children[0] is not AdaptiveSplit split || Children[1] is not Panel below || HasAllSky == _placed)
            return;
        var cards = split.Children.Concat(below.Children).ToList();
        var dome = cards.OfType<CollapsibleCard>().FirstOrDefault(c => c.CardId == "site.dome");
        var reach = cards.OfType<CollapsibleCard>().FirstOrDefault(c => c.CardId == "site.reach");
        var allSky = cards.FirstOrDefault(c => c is not CollapsibleCard);
        if (dome is null || reach is null || allSky is null)
            return;
        _placed = HasAllSky;

        split.Children.Clear();
        below.Children.Clear();
        if (HasAllSky)
        {
            // Owner, 2026-11-30: the all-sky camera and the Sky dome share the row half and half. Side by side only while each half
            // still holds the dome's card (520 px dome and its padding), under each other below that.
            split.SideFirst = false;
            split.SideMin = 0;
            split.SideMax = double.PositiveInfinity;
            split.StackBelow = 2 * DomeCardWidth + split.Gap;
            split.Children.Add(allSky);
            split.Children.Add(dome);
            below.Children.Add(reach);
        }
        else
        {
            split.SideFirst = true;
            split.SideMin = DomeCardWidth;
            split.SideMax = DomeCardWidth;
            split.StackBelow = 1100;
            split.Children.Add(dome);
            split.Children.Add(reach);
            split.Children.Add(allSky);   // a third child is never measured or shown; it keeps the card's binding alive
        }

        below.IsVisible = HasAllSky;
    }
}
