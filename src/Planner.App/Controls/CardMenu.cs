using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace Planner.App.Controls;

/// <summary>
/// #380: the "Show cards" button of a page. Its menu lists every <see cref="CollapsibleCard"/> on the page with a ✓ when it is shown;
/// choosing one sets it Off or gives back its level (#430), kept in <see cref="PanelStore"/> across restarts, the same store as the
/// Cards tab of Settings.
/// </summary>
public sealed class CardMenu : Button
{
    public static readonly StyledProperty<Visual?> PageProperty = AvaloniaProperty.Register<CardMenu, Visual?>(nameof(Page));

    private readonly CardFlyout _flyout = new();

    public CardMenu()
    {
        Content = "Show cards";
        HorizontalAlignment = HorizontalAlignment.Right;
        Flyout = _flyout;
        _flyout.Opening += (_, _) => Fill();
    }

    protected override Type StyleKeyOverride => typeof(Button);

    /// <summary>The part of the window whose cards are listed; the page this button is in when not set.</summary>
    public Visual? Page { get => GetValue(PageProperty); set => SetValue(PageProperty, value); }

    /// <summary>
    /// The cards the menu lists, in page order: those on the page shown (the window's right-hand panel included) that have something to
    /// show, whether or not the owner hid them. A card on a page that is not shown, or with no data, is not listed.
    /// </summary>
    public IReadOnlyList<CollapsibleCard> Cards()
    {
        Visual? root = Page ?? this.GetVisualRoot() as Visual;
        return root is null ? Array.Empty<CollapsibleCard>()
            : root.GetVisualDescendants().OfType<CollapsibleCard>()
                .Where(c => c.CardId.Length > 0 && c.Title.Length > 0 && c.When && c.GetVisualAncestors().OfType<Control>().All(a => a.IsVisible))
                .ToList();
    }

    /// <summary>Fills the menu from the page's cards; the flyout does this when it opens.</summary>
    public void Fill()
    {
        var items = new List<MenuItem>();
        var store = PanelStore.For(this);
        foreach (var card in Cards())
        {
            var id = card.CardId;
            // #430: a card set to Pro says so, as it is not on the page while Pro is off.
            var item = new MenuItem
            {
                Header = store?.Level(id) == CardLevel.Pro ? $"{card.Title} (Pro)" : card.Title,
                ToggleType = MenuItemToggleType.CheckBox, IsChecked = !(store?.IsHidden(id) ?? false), StaysOpenOnClick = true,
            };
            item.Click += (_, _) => store?.SetHidden(id, !item.IsChecked);
            items.Add(item);
        }
        _flyout.Show(items);
    }

    /// <summary>
    /// #439: a <see cref="MenuFlyout"/> that hands its items to its presenter itself. Items put into <c>MenuFlyout.Items</c> (or a new
    /// <c>ItemsSource</c>) while it opens never reached the presenter in Avalonia 11.3: the menu opened as a thin empty line.
    /// </summary>
    private sealed class CardFlyout : MenuFlyout
    {
        private MenuFlyoutPresenter? _presenter;
        private IReadOnlyList<MenuItem> _items = Array.Empty<MenuItem>();

        public void Show(IReadOnlyList<MenuItem> items)
        {
            _items = items;
            ItemsSource = items;
            if (_presenter is not null)
                _presenter.ItemsSource = items;
        }

        protected override Control CreatePresenter()
        {
            _presenter = (MenuFlyoutPresenter)base.CreatePresenter();
            _presenter.ItemsSource = _items;
            return _presenter;
        }
    }
}
