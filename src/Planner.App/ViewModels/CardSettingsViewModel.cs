namespace Planner.App.ViewModels;

/// <summary>
/// #430: the Cards tab of Settings. Every card of <see cref="CardCatalog"/>, grouped by page, with a Basic / Pro / Off switch that
/// writes the same <see cref="PanelStore"/> as the pages' "Show cards" menus, at once (like those menus; no Save). Display only.
/// </summary>
public sealed class CardSettingsViewModel : ViewModelBase
{
    private readonly PanelStore _store;

    public CardSettingsViewModel(PanelStore store)
    {
        _store = store;
        Pages = CardCatalog.All.GroupBy(c => c.Page)
            .Select(g => new CardPageGroup(g.Key, g.Select(c => new CardLevelRow(c, store)).ToList()))
            .ToList();
        ResetCommand = new ParameterCommand(_ => _store.ResetLevels());
        _store.Changed += id =>
        {
            foreach (var row in Pages.SelectMany(p => p.Cards))
                if (id == row.Id || id == PanelStore.AllCards)
                    row.Refresh();
            Raise(nameof(HasChoices));
        };
    }

    public IReadOnlyList<CardPageGroup> Pages { get; }

    /// <summary>Whether any card differs from its default; the reset button is enabled only then.</summary>
    public bool HasChoices => _store.HasCardChoices;

    public ParameterCommand ResetCommand { get; }
}

public sealed record CardPageGroup(string Page, IReadOnlyList<CardLevelRow> Cards);

/// <summary>One card in the Cards tab: its name and the three-way switch.</summary>
public sealed class CardLevelRow : ViewModelBase
{
    private readonly PanelStore _store;

    public CardLevelRow(CardInfo card, PanelStore store)
    {
        Card = card;
        _store = store;
    }

    public CardInfo Card { get; }

    public string Id => Card.Id;

    public string Name => Card.Name;

    public static IReadOnlyList<string> Levels { get; } = new[] { CardLevel.Basic, CardLevel.Pro, CardLevel.Off }.Select(CardCatalog.Word).ToList();

    /// <summary>The switch's position, Basic, Pro or Off; setting it saves at once.</summary>
    public string Level
    {
        get => CardCatalog.Word(_store.Level(Id));
        set
        {
            if (CardCatalog.Parse(value) is { } level)
                _store.SetLevel(Id, level);
        }
    }

    public void Refresh() => Raise(nameof(Level));
}
