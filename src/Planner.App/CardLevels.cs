namespace Planner.App;

/// <summary>
/// #430: where a card is shown. Basic shows it in Basic and in Pro, Pro only with Pro on, Off never. Display only: a card that is not
/// shown changes no score, no verdict and no recommendation (the engine decides, ADR 0001).
/// </summary>
public enum CardLevel
{
    Basic,
    Pro,
    Off,
}

/// <summary>A card of the app: its id (the <c>CardId</c> in the view), the page it is on, its name in Settings and its level by default.</summary>
public sealed record CardInfo(string Id, string Page, string Name, CardLevel Default = CardLevel.Basic);

/// <summary>
/// #430: every card the owner can set to Basic, Pro or Off, in page order. The defaults give what the app showed before levels existed:
/// every card in both views except Pro detail, which only Pro shows.
/// </summary>
public static class CardCatalog
{
    public static IReadOnlyList<CardInfo> All { get; } = new CardInfo[]
    {
        new("today.night", "Today", "The night"),
        new("today.outputs", "Today", "Outputs"),
        new("today.satellite", "Today", "Satellite"),
        new("weather.meteogram", "Weather", "Night meteogram"),
        new("weather.sources", "Weather", "Forecast sources"),
        new("sky.night", "Sky and Moon", "Tonight's dark window"),
        new("sky.moonlight", "Sky and Moon", "Moonlight"),
        new("sky.moon", "Sky and Moon", "Moon"),
        new("sky.map", "Sky and Moon", "Tonight over your horizon"),
        new("sky.ahead", "Sky and Moon", "Weeks ahead"),
        new("sky.darkhours", "Sky and Moon", "Dark hours"),
        new("site.allsky", "Site", "All-sky camera"),
        new("site.dome", "Site", "Sky dome"),
        new("site.reach", "Site", "Declination reach"),
        new("site.horizon", "Site", "Horizon"),
        new("site.year", "Site", "Dark through the year"),
        new("site.power", "Site", "Site power"),
        new("site.light", "Site", "Site light"),
        new("site.camera", "Site", "Site camera"),
        new("site.opensky", "Site", "Open sky"),
        new("site.darkness", "Site", "Sky darkness"),
        new("site.facts", "Site", "Site facts and map"),
        new("pick.detail", "Targets", "Detail"),
        new("pick.pro", "Targets", "Pro detail", CardLevel.Pro),
        new("pick.timeline", "Targets", "Timeline"),
        new("pick.season", "Targets", "Season"),
        new("pick.projectseason", "Projects", "Season"),
        new("pick.regionpack", "Framing", "Region pack"),
        new("export.options", "Export", "Options"),
        new("export.target", "Export", "Target values"),
    };

    private static readonly Dictionary<string, CardInfo> ById = All.ToDictionary(c => c.Id);

    public static CardInfo? Find(string id) => ById.GetValueOrDefault(id);

    /// <summary>The level a card has until the owner chooses one; Basic for an id the catalogue does not know.</summary>
    public static CardLevel DefaultLevel(string id) => Find(id)?.Default ?? CardLevel.Basic;

    /// <summary>The visibility rule: Basic is shown in both views, Pro only with Pro on, Off in neither.</summary>
    public static bool IsShown(CardLevel level, bool proMode) => level == CardLevel.Basic || (level == CardLevel.Pro && proMode);

    /// <summary>The word saved in `app-settings.json` and shown in Settings.</summary>
    public static string Word(CardLevel level) => level switch { CardLevel.Pro => "Pro", CardLevel.Off => "Off", _ => "Basic" };

    public static CardLevel? Parse(string? word) => word?.ToLowerInvariant() switch
    {
        "basic" => CardLevel.Basic,
        "pro" => CardLevel.Pro,
        "off" => CardLevel.Off,
        _ => null,
    };
}
