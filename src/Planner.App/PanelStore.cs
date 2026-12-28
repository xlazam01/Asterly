using Avalonia.VisualTree;

namespace Planner.App;

/// <summary>
/// #380, #430: which collapsible panels are open and each card's level (Basic, Pro, Off), by id. Loaded from <see cref="AppSettings"/>,
/// and every change is handed to <c>save</c> at once so a restart finds the page as it was left. A panel the owner has not touched takes
/// the default its screen gives (Season: Pro mode's, once); after that the owner's choice wins. A card the owner has not set has the
/// level <see cref="CardCatalog"/> gives it. Whether a card is shown follows its level and <see cref="ProMode"/>; display only.
/// </summary>
public sealed class PanelStore
{
    /// <summary>The id <see cref="Changed"/> carries when every card may have changed (Pro switched, the levels reset).</summary>
    public const string AllCards = "*";

    private readonly Dictionary<string, bool> _open;
    private readonly Dictionary<string, CardLevel> _levels;
    private readonly Dictionary<string, CardLevel> _beforeOff = new();
    private readonly Action<IReadOnlyDictionary<string, bool>, IReadOnlyDictionary<string, CardLevel>> _save;
    private bool _proMode;

    public PanelStore(AppSettings settings, Action<IReadOnlyDictionary<string, bool>, IReadOnlyDictionary<string, CardLevel>> save)
    {
        _open = new Dictionary<string, bool>(settings.Panels);
        _levels = new Dictionary<string, CardLevel>(settings.CardLevels);
        _proMode = settings.ProMode;
        _save = save;
    }

    /// <summary>
    /// The store of the window a control is in: its main view model's. Found through the window rather than kept in a static, so two
    /// windows (or two tests running at once) never share one. Null for a control shown outside the main window.
    /// </summary>
    public static PanelStore? For(Avalonia.Visual control) =>
        (control.GetVisualRoot() as Avalonia.StyledElement)?.DataContext is ViewModels.MainViewModel model ? model.Cards : null;

    /// <summary>Raised with the panel or card id after it was opened, closed or given a level; <see cref="AllCards"/> for all of them.</summary>
    public event Action<string>? Changed;

    /// <summary>Whether Pro is on; a Pro card is shown only then. Not saved here (Pro mode is its own setting).</summary>
    public bool ProMode
    {
        get => _proMode;
        set
        {
            if (_proMode == value)
                return;
            _proMode = value;
            Changed?.Invoke(AllCards);
        }
    }

    public bool IsOpen(string id, bool defaultOpen = true) => _open.TryGetValue(id, out var open) ? open : defaultOpen;

    public void SetOpen(string id, bool open)
    {
        if (_open.TryGetValue(id, out var current) && current == open)
            return;
        _open[id] = open;
        Persist(id);
    }

    public CardLevel Level(string id) => _levels.TryGetValue(id, out var level) ? level : CardCatalog.DefaultLevel(id);

    /// <summary>Sets a card's level. A card set back to its default keeps no entry, so a later change of the default reaches it.</summary>
    public void SetLevel(string id, CardLevel level)
    {
        if (Level(id) == level)
            return;
        if (level == CardCatalog.DefaultLevel(id))
            _levels.Remove(id);
        else
            _levels[id] = level;
        Persist(id);
    }

    /// <summary>The visibility rule (<see cref="CardCatalog.IsShown"/>) for this card with Pro as it is now.</summary>
    public bool IsShown(string id) => CardCatalog.IsShown(Level(id), _proMode);

    /// <summary>Whether the card is Off: what a page's "Show cards" menu shows without its ✓.</summary>
    public bool IsHidden(string id) => Level(id) == CardLevel.Off;

    /// <summary>
    /// The page menu's switch: hiding sets Off, showing gives back the level the card had before it was hidden in this run (its default
    /// after a restart, or when it was hidden in Settings).
    /// </summary>
    public void SetHidden(string id, bool hidden)
    {
        if (hidden == IsHidden(id))
            return;
        if (hidden)
        {
            _beforeOff[id] = Level(id);
            SetLevel(id, CardLevel.Off);
        }
        else
        {
            var back = _beforeOff.Remove(id, out var before) && before != CardLevel.Off ? before : CardCatalog.DefaultLevel(id);
            SetLevel(id, back == CardLevel.Off ? CardLevel.Basic : back);
        }
    }

    /// <summary>Whether any card has a level other than its default.</summary>
    public bool HasCardChoices => _levels.Count > 0;

    /// <summary>Every card back to its default level. Open and closed panels are left as they are.</summary>
    public void ResetLevels()
    {
        if (_levels.Count == 0)
            return;
        _levels.Clear();
        _beforeOff.Clear();
        Persist(AllCards);
    }

    private void Persist(string id)
    {
        _save(new Dictionary<string, bool>(_open), new Dictionary<string, CardLevel>(_levels));
        Changed?.Invoke(id);
    }
}
