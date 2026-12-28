using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;

namespace Planner.App.Controls;

/// <summary>
/// #380: a card whose header (a chevron and the title) folds the body away. The open state and the card's level (Basic, Pro, Off; #430)
/// are kept per <see cref="CardId"/> in <see cref="PanelStore"/>, so a restart finds the page as it was left. A page's
/// <see cref="CardMenu"/> lists its cards and hides or shows them. Draws like <c>Border.card</c>.
/// </summary>
public sealed class CollapsibleCard : ContentControl
{
    public static readonly StyledProperty<string> CardIdProperty = AvaloniaProperty.Register<CollapsibleCard, string>(nameof(CardId), "");
    public static readonly StyledProperty<string> TitleProperty = AvaloniaProperty.Register<CollapsibleCard, string>(nameof(Title), "");
    public static readonly StyledProperty<bool> OpenByDefaultProperty = AvaloniaProperty.Register<CollapsibleCard, bool>(nameof(OpenByDefault), true);

    /// <summary>
    /// Whether the card has anything to show. Bind this where a plain card would bind <c>IsVisible</c>: the card is shown only when this is
    /// true and the owner has not hidden it.
    /// </summary>
    public static readonly StyledProperty<bool> WhenProperty = AvaloniaProperty.Register<CollapsibleCard, bool>(nameof(When), true);

    /// <summary>A control shown on the header's right, beside the title (a status, a mark); it stays when the body is folded.</summary>
    public static readonly StyledProperty<Control?> HeaderExtraProperty = AvaloniaProperty.Register<CollapsibleCard, Control?>(nameof(HeaderExtra));

    private readonly Button _header = new();
    // #427: the same chevron as the Expander header (App.axaml, Path.chevron): its geometry points down, a turn points it right when folded.
    private readonly Avalonia.Controls.Shapes.Path _chevron = new() { Data = Geometry.Parse("M 0 0 L 7 7 L 14 0"), RenderTransform = new RotateTransform() };
    private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly ContentControl _extra = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly ContentPresenter _body = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private PanelStore? _store;
    private bool _openLocal = true;

    static CollapsibleCard()
    {
        CardIdProperty.Changed.AddClassHandler<CollapsibleCard>((c, _) => c.Refresh());
        TitleProperty.Changed.AddClassHandler<CollapsibleCard>((c, _) => c.Refresh());
        WhenProperty.Changed.AddClassHandler<CollapsibleCard>((c, _) => c.Refresh());
        OpenByDefaultProperty.Changed.AddClassHandler<CollapsibleCard>((c, _) => c.Refresh());
        HeaderExtraProperty.Changed.AddClassHandler<CollapsibleCard>((c, e) => c._extra.Content = e.NewValue);
    }

    public CollapsibleCard()
    {
        // #427: the header is the card's whole top row, so its hover fill (Button.cardHeader in App.axaml, the same brush as the Expander
        // header's) runs edge to edge and follows the card's corners. The card has no padding of its own; the header and body carry it.
        // A header that sat inside the card padding (3bf3480) could only draw a pill that stopped short of the edges.
        _header.Classes.Add("cardHeader");
        _header.HorizontalAlignment = HorizontalAlignment.Stretch;
        _header.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        _header.VerticalContentAlignment = VerticalAlignment.Center;
        _chevron.Classes.Add("chevron");
        var chevronBox = new Border { Child = _chevron };
        chevronBox.Classes.Add("chevronBox");
        _title.Margin = new Thickness(4, 0, 0, 0);
        _extra.Margin = new Thickness(12, 0, 14, 0);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        row.Children.Add(chevronBox);
        Grid.SetColumn(_title, 1);
        row.Children.Add(_title);
        Grid.SetColumn(_extra, 2);
        row.Children.Add(_extra);
        _header.Content = row;
        _header.Click += (_, _) => Toggle();

        _body.Bind(ContentPresenter.ContentProperty, this.GetObservable(ContentProperty));
        var card = new Border { Padding = new Thickness(0), Child = new StackPanel { Children = { _header, _body } } };
        card.Classes.Add("card");
        Template = new FuncControlTemplate((_, _) => card);
        Refresh();
    }

    protected override Type StyleKeyOverride => typeof(ContentControl);

    /// <summary>The id the state is kept under, for example <c>site.dome</c>; unique across the app.</summary>
    public string CardId { get => GetValue(CardIdProperty); set => SetValue(CardIdProperty, value); }

    /// <summary>The header text, also the card's name in the page's "Show cards" menu.</summary>
    public string Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }

    /// <summary>Whether the card is open until the owner chooses otherwise.</summary>
    public bool OpenByDefault { get => GetValue(OpenByDefaultProperty); set => SetValue(OpenByDefaultProperty, value); }

    public bool When { get => GetValue(WhenProperty); set => SetValue(WhenProperty, value); }

    public Control? HeaderExtra { get => GetValue(HeaderExtraProperty); set => SetValue(HeaderExtraProperty, value); }

    public bool IsOpen => _store is not null && CardId.Length > 0 ? _store.IsOpen(CardId, OpenByDefault) : _openLocal;

    /// <summary>Whether the card's level keeps it away (#430): Off, or Pro with Pro off. Set in Settings or the page's menu.</summary>
    public bool IsHiddenByOwner => _store is not null && CardId.Length > 0 && !_store.IsShown(CardId);

    public void Toggle()
    {
        if (_store is not null && CardId.Length > 0)
            _store.SetOpen(CardId, !IsOpen);
        else
        {
            _openLocal = !_openLocal;
            Refresh();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _store = PanelStore.For(this);
        if (_store is not null)
            _store.Changed += OnChanged;
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_store is not null)
            _store.Changed -= OnChanged;
        _store = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnChanged(string id)
    {
        if (id == CardId || id == PanelStore.AllCards)
            Refresh();
    }

    private void Refresh()
    {
        var open = IsOpen;
        ((RotateTransform)_chevron.RenderTransform!).Angle = open ? 0 : -90;
        _title.Text = Title;
        _body.IsVisible = open;
        _header.IsVisible = Title.Length > 0;
        // The card's inner corners (its 12 px radius less the 1 px border): all four when folded, the top two when the body shows.
        _header.CornerRadius = open ? new CornerRadius(11, 11, 0, 0) : new CornerRadius(11);
        _body.Margin = new Thickness(14, _header.IsVisible ? 4 : 12, 14, 12);
        AutomationProperties.SetName(_header, (open ? "Collapse " : "Expand ") + Title);
        IsVisible = When && !IsHiddenByOwner;
    }
}
