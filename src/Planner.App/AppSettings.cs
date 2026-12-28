using System.Text.Json;
using System.Text.Json.Nodes;
using Planner.Core;

namespace Planner.App;

/// <summary>
/// Preferences of the app itself, kept in a small file in the data folder. A file that cannot be read means the
/// defaults; fields written by someone else are left alone when a choice is saved. Every field here has a default
/// (the "Basic" settings page shows them), and a value outside its range is read as the default.
/// </summary>
public sealed record AppSettings
{
    public const string FileName = "app-settings.json";

    /// <summary>Pro is on until the owner turns it off; the choice is then kept in the file.</summary>
    public const bool DefaultProMode = true;

    /// <summary>How many recently opened targets the sidebar keeps, unless the owner says otherwise.</summary>
    public const int DefaultRecentLimit = 8;

    public const int MinRecentLimit = 1, MaxRecentLimit = 30;
    public const int MinPickListLength = 5, MaxPickListLength = 100;

    /// <summary>The sizes the interface can be shown at (1.0 is the design size); a high-resolution monitor wants a larger one.</summary>
    public static readonly IReadOnlyList<double> UiScales = new[] { 0.8, 0.9, 1.0, 1.1, 1.25, 1.5, 1.75, 2.0 };

    private static readonly string[] ModeFilters = { "all", "narrowband", "broadband", "both" };

    private string _path = "";

    /// <summary>How many recently opened targets the sidebar keeps.</summary>
    public int RecentLimit { get; init; } = DefaultRecentLimit;

    /// <summary>How large the interface is drawn: one of <see cref="UiScales"/>.</summary>
    public double UiScale { get; init; } = 1.0;

    /// <summary>How many targets Pick lists besides the project targets.</summary>
    public int PickListLength { get; init; } = PickScreen.DefaultTop;

    /// <summary>The contact MET Norway and 7Timer! see in the User-Agent. They ask for an identifying one.</summary>
    public string UserAgent { get; init; } = PlanService.DefaultUserAgent;

    /// <summary>The Site and Rig chosen at start; empty means the first one found.</summary>
    public string? DefaultSite { get; init; }

    public string? DefaultRig { get; init; }

    /// <summary>
    /// Whether the forecast and the seeing are used, from the start and whenever the app plans (each sends the Site's coordinates).
    /// On unless the owner switches them off in Settings (#96).
    /// </summary>
    public bool WeatherOnStart { get; init; } = true;

    public bool SeeingOnStart { get; init; } = true;

    /// <summary>
    /// Whether the other forecast models (Open-Meteo: ECMWF IFS, ICON-D2, ICON-EU, Aladin CZ) are asked, for their agreement with
    /// MET Norway's cloud (#237). Used only while the MET Norway forecast is on, as there is nothing to agree with otherwise.
    /// </summary>
    public bool ModelsOnStart { get; init; } = true;

    /// <summary>The look of the app: dark or light. Night mode is a separate switch on top of either.</summary>
    public string Look { get; init; } = "dark";

    /// <summary>Which rows the Pick list shows: all, narrowband, broadband or both. Remembered between runs.</summary>
    public string ModeFilter { get; init; } = "all";

    /// <summary>The identifiers of the targets the owner opened last, most recent first.</summary>
    public IReadOnlyList<string> RecentTargets { get; init; } = Array.Empty<string>();

    public bool NightMode { get; init; }

    /// <summary>Pro shows more detail and the full chart; it never changes a recommendation. On for a first run.</summary>
    public bool ProMode { get; init; } = DefaultProMode;

    /// <summary>Whether the Frame screen may fetch a survey image from CDS hips2fits. Off until the owner ticks it.</summary>
    public bool SurveyImages { get; init; }

    /// <summary>
    /// The folder where the owner unpacked N.I.N.A.'s offline sky map cache; pictures are cut from it before the network is asked. A picture
    /// source, not a feature of the active station. Saved as `skyMapCacheFolder`; the older `ninaSkyCacheFolder` is still read (#340).
    /// </summary>
    public string? NinaSkyCacheFolder { get; init; }

    /// <summary>Sky pictures only from disk (the NINA cache and pictures already saved); no request to the survey servers.</summary>
    public bool SkyOffline { get; init; }

    /// <summary>
    /// #334: the one Online / Offline choice of sky pictures. Online needs both the old "load survey image" consent and offline off, so
    /// a settings file from before the choice, with survey images never ticked, starts Offline and asks no server.
    /// </summary>
    public bool SkyOnline => SurveyImages && !SkyOffline;

    /// <summary>Online also records the consent to ask the survey servers; Offline only turns the servers off. Online here is Cached.</summary>
    public AppSettings WithSkyOnline(bool online) => WithSkyMode(online ? SkyCached : SkyOfflineMode);

    /// <summary>
    /// With the servers allowed, a picture is downloaded even when the NINA cache could cut one: the survey servers draw it finer.
    /// Off (Cached) takes what is on disk first and downloads only what is missing.
    /// </summary>
    public bool SkyPreferDownload { get; init; }

    public const string SkyOnlineMode = "Online", SkyCached = "Cached", SkyOfflineMode = "Offline";

    /// <summary>
    /// The three choices of sky pictures: Online downloads from the survey servers (the NINA cache only when they fail), Cached uses
    /// what is on disk and downloads what is missing, Offline asks no server.
    /// </summary>
    public static readonly IReadOnlyList<string> SkyModes = new[] { SkyOnlineMode, SkyCached, SkyOfflineMode };

    public string SkyMode => !SkyOnline ? SkyOfflineMode : SkyPreferDownload ? SkyOnlineMode : SkyCached;

    public AppSettings WithSkyMode(string mode) => mode switch
    {
        SkyOnlineMode => With(surveyImages: true, skyOffline: false, skyPreferDownload: true),
        SkyCached => With(surveyImages: true, skyOffline: false, skyPreferDownload: false),
        _ => With(skyOffline: true),
    };

    /// <summary>#326: a HiPS folder on disk (one the owner already has) the picture is cut from before the network is asked; null when not set.</summary>
    public string? HipsFolder { get; init; }

    /// <summary>#326: the CDS HiPS ID of the survey the framing picture is drawn from; DSS2 colour unless another was chosen.</summary>
    public string SkySurvey { get; init; } = SkySurveys.Dss2Colour.Id;

    /// <summary>How opaque the survey picture is drawn in the framing view, 0.2 to 1 (#321). Remembered between runs.</summary>
    public double PictureOpacity { get; init; } = 1.0;


    /// <summary>Where the window was when the app was closed (#69); null for the default size and place.</summary>
    public WindowPlacement? Window { get; init; }

    /// <summary>The stage and the Pick detail tab showing when the app was closed (#69); null for Today and Situation.</summary>
    public string? LastStage { get; init; }

    public string? LastPickTab { get; init; }

    /// <summary>
    /// #380: whether each collapsible panel is open, by panel id. A panel with no entry has not been chosen yet and takes its own default
    /// (Season takes Pro mode's, once). Saved as `panels`.
    /// </summary>
    public IReadOnlyDictionary<string, bool> Panels { get; init; } = new Dictionary<string, bool>();

    /// <summary>
    /// #430: the level (Basic, Pro, Off) the owner gave each card, by card id; a card with no entry has its default
    /// (<see cref="CardCatalog"/>). Saved as `cardLevels`. The `hiddenCards` list of #380 is read once as Off and not written again.
    /// </summary>
    public IReadOnlyDictionary<string, CardLevel> CardLevels { get; init; } = new Dictionary<string, CardLevel>();

    /// <summary>2 since the forecast sources became on by default (#96); a file without it was written when they were off by default.</summary>
    public const int SettingsVersion = 2;

    /// <summary>
    /// The account data sync is signed in with and the repo it syncs to (docs/data-sync.md); null when sync is signed out or was
    /// never set up. It lives here because this file is not synced: each machine signs in for itself. No token is kept here.
    /// </summary>
    public SyncAccount? Sync { get; init; }

    /// <summary>#447: whether Asterly asks GitHub for a newer release after the main window opens. On unless the owner turns it off.</summary>
    public bool CheckUpdatesAtStart { get; init; } = true;

    /// <summary>#447: pre-releases are offered too. Off: only full releases.</summary>
    public bool UpdatePreReleases { get; init; }

    /// <summary>#447: the version Skip this version was pressed for; nothing up to it is offered again.</summary>
    public string? SkippedVersion { get; init; }

    /// <summary>#447: when GitHub last answered a check, and the newest version it named then (About shows it).</summary>
    public DateTimeOffset? LastUpdateCheck { get; init; }

    public string? LatestKnownVersion { get; init; }

    public static AppSettings Load(string dataFolder)
    {
        var path = Path.Combine(dataFolder, FileName);
        try
        {
            var node = JsonNode.Parse(File.ReadAllText(path));
            int Number(string name, int fallback, int min, int max) =>
                node?[name]?.GetValue<int>() is { } value && value >= min && value <= max ? value : fallback;
            string? Text(string name) => node?[name]?.GetValue<string>() is { Length: > 0 } text ? text : null;

            var recentLimit = Number("recentLimit", DefaultRecentLimit, MinRecentLimit, MaxRecentLimit);
            var current = Number("settingsVersion", 1, 1, int.MaxValue) >= SettingsVersion;
            return new AppSettings
            {
                _path = path,
                NightMode = node?["nightMode"]?.GetValue<bool>() ?? false,
                ProMode = node?["proMode"]?.GetValue<bool>() ?? DefaultProMode,
                SurveyImages = node?["surveyImages"]?.GetValue<bool>() ?? false,
                NinaSkyCacheFolder = Text("skyMapCacheFolder") ?? Text("ninaSkyCacheFolder"),   // #340: the older key is still read
                SkyOffline = node?["skyOffline"]?.GetValue<bool>() ?? false,
                SkyPreferDownload = node?["skyPreferDownload"]?.GetValue<bool>() ?? false,
                SkySurvey = SkySurveys.For(Text("skySurvey")).Id,
                HipsFolder = Text("hipsFolder"),
                PictureOpacity = node?["pictureOpacity"]?.GetValue<double>() is { } opacity && opacity is >= 0.2 and <= 1 ? opacity : 1.0,
                RecentLimit = recentLimit,
                RecentTargets = node?["recentTargets"] is JsonArray recent
                    ? recent.Select(n => n?.GetValue<string>()).OfType<string>().Take(recentLimit).ToList()
                    : Array.Empty<string>(),
                ModeFilter = node?["modeFilter"]?.GetValue<string>() is { } mode && ModeFilters.Contains(mode) ? mode : "all",
                Look = node?["look"]?.GetValue<string>() is { } look && new[] { "dark", "light" }.Contains(look) ? look : "dark",
                UiScale = node?["uiScale"]?.GetValue<double>() is { } scale && UiScales.Contains(scale) ? scale : 1.0,
                PickListLength = Number("pickListLength", PickScreen.DefaultTop, MinPickListLength, MaxPickListLength),
                UserAgent = Text("userAgent") ?? PlanService.DefaultUserAgent,
                DefaultSite = Text("defaultSite"),
                DefaultRig = Text("defaultRig"),
                // Before version 2 every save wrote the old default (off) for both sources; such a file gets the new default once (#96).
                WeatherOnStart = current ? node?["weatherOnStart"]?.GetValue<bool>() ?? true : true,
                SeeingOnStart = current ? node?["seeingOnStart"]?.GetValue<bool>() ?? true : true,
                ModelsOnStart = node?["modelsOnStart"]?.GetValue<bool>() ?? true,
                Window = WindowPlacement.Read(node?["window"]),
                LastStage = Text("lastStage"),
                LastPickTab = Text("lastPickTab"),
                Sync = SyncAccount.Read(node?["sync"]),
                Panels = ReadPanels(node?["panels"]),
                CardLevels = ReadCardLevels(node?["cardLevels"], node?["hiddenCards"]),
                CheckUpdatesAtStart = node?["checkUpdatesAtStart"]?.GetValue<bool>() ?? true,
                UpdatePreReleases = node?["updatePreReleases"]?.GetValue<bool>() ?? false,
                SkippedVersion = Text("skippedVersion"),
                LastUpdateCheck = DateTimeOffset.TryParse(Text("lastUpdateCheck"), System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var checkedAt) ? checkedAt : null,
                LatestKnownVersion = Text("latestKnownVersion"),
            };
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or UnauthorizedAccessException or FormatException)
        {
            return new AppSettings { _path = path };
        }
    }

    private static Dictionary<string, bool> ReadPanels(JsonNode? node)
    {
        var panels = new Dictionary<string, bool>();
        if (node is JsonObject obj)
            foreach (var (id, value) in obj)
                if (value is JsonValue v && v.TryGetValue<bool>(out var open))
                    panels[id] = open;
        return panels;
    }

    /// <summary>
    /// #430: the card levels, from `cardLevels` (id to "basic", "pro" or "off"). A card in the #380 `hiddenCards` list with no level of
    /// its own reads as Off, so a card hidden before levels existed stays hidden.
    /// </summary>
    private static Dictionary<string, CardLevel> ReadCardLevels(JsonNode? levels, JsonNode? hiddenCards)
    {
        var result = new Dictionary<string, CardLevel>();
        if (levels is JsonObject obj)
            foreach (var (id, value) in obj)
                if (id.Length > 0 && value is JsonValue v && v.TryGetValue<string>(out var word) && CardCatalog.Parse(word) is { } level)
                    result[id] = level;
        if (hiddenCards is JsonArray hidden)
            foreach (var n in hidden)
                if (n is JsonValue v && v.TryGetValue<string>(out var id) && id.Length > 0)
                    result.TryAdd(id, CardLevel.Off);
        return result;
    }

    /// <summary>#380, #430: keeps which panels are open and each card's level, for the next start.</summary>
    public AppSettings WithPanels(IReadOnlyDictionary<string, bool> panels, IReadOnlyDictionary<string, CardLevel> cardLevels)
    {
        var updated = this with { Panels = new Dictionary<string, bool>(panels), CardLevels = new Dictionary<string, CardLevel>(cardLevels) };
        updated.Save();
        return updated;
    }

    /// <summary>Changes the given choices (those left out stay as they are) and saves. An empty text clears a default Site or Rig.</summary>
    public AppSettings With(
        bool? nightMode = null, bool? proMode = null, bool? surveyImages = null, string? modeFilter = null, string? look = null,
        int? recentLimit = null, int? pickListLength = null, string? userAgent = null,
        string? defaultSite = null, string? defaultRig = null, bool? weatherOnStart = null, bool? seeingOnStart = null, bool? modelsOnStart = null, double? uiScale = null, double? pictureOpacity = null,
        string? ninaSkyCacheFolder = null, bool? skyOffline = null, bool? skyPreferDownload = null, string? skySurvey = null,
        string? hipsFolder = null)
    {
        var limit = recentLimit ?? RecentLimit;
        var updated = this with
        {
            NightMode = nightMode ?? NightMode,
            ProMode = proMode ?? ProMode,
            SurveyImages = surveyImages ?? SurveyImages,
            SkyOffline = skyOffline ?? SkyOffline,
            SkyPreferDownload = skyPreferDownload ?? SkyPreferDownload,
            SkySurvey = skySurvey is null ? SkySurvey : SkySurveys.For(skySurvey).Id,
            HipsFolder = hipsFolder is null ? HipsFolder : hipsFolder.Length == 0 ? null : hipsFolder,
            NinaSkyCacheFolder = ninaSkyCacheFolder is null ? NinaSkyCacheFolder : ninaSkyCacheFolder.Length == 0 ? null : ninaSkyCacheFolder,
            PictureOpacity = pictureOpacity is { } picture ? Math.Clamp(picture, 0.2, 1.0) : PictureOpacity,
            ModeFilter = modeFilter ?? ModeFilter,
            Look = look ?? Look,
            RecentLimit = limit,
            RecentTargets = RecentTargets.Take(limit).ToList(),
            PickListLength = pickListLength ?? PickListLength,
            UserAgent = userAgent ?? UserAgent,
            DefaultSite = defaultSite is null ? DefaultSite : defaultSite.Length == 0 ? null : defaultSite,
            DefaultRig = defaultRig is null ? DefaultRig : defaultRig.Length == 0 ? null : defaultRig,
            WeatherOnStart = weatherOnStart ?? WeatherOnStart,
            SeeingOnStart = seeingOnStart ?? SeeingOnStart,
            ModelsOnStart = modelsOnStart ?? ModelsOnStart,
            UiScale = uiScale ?? UiScale,
        };
        updated.Save();
        return updated;
    }

    /// <summary>Puts a target at the front of the recent list (once), keeping the last <see cref="RecentLimit"/>.</summary>
    public AppSettings WithRecent(string targetId)
    {
        var updated = this with { RecentTargets = RecentTargets.Where(id => id != targetId).Prepend(targetId).Take(RecentLimit).ToList() };
        updated.Save();
        return updated;
    }

    /// <summary>Keeps or forgets the account data sync is signed in with.</summary>
    public AppSettings WithSync(SyncAccount? sync)
    {
        var updated = this with { Sync = sync };
        updated.Save();
        return updated;
    }

    /// <summary>#447: changes the update choices given (those left out stay) and saves. An empty skipped version clears it.</summary>
    public AppSettings WithUpdates(
        bool? checkAtStart = null, bool? preReleases = null, string? skippedVersion = null, DateTimeOffset? lastCheck = null, string? latestKnown = null)
    {
        var updated = this with
        {
            CheckUpdatesAtStart = checkAtStart ?? CheckUpdatesAtStart,
            UpdatePreReleases = preReleases ?? UpdatePreReleases,
            SkippedVersion = skippedVersion is null ? SkippedVersion : skippedVersion.Length == 0 ? null : skippedVersion,
            LastUpdateCheck = lastCheck ?? LastUpdateCheck,
            LatestKnownVersion = latestKnown ?? LatestKnownVersion,
        };
        updated.Save();
        return updated;
    }

    /// <summary>Keeps where the window is and what it shows, for the next start (#69).</summary>
    public AppSettings WithPlace(WindowPlacement? window, string stage, string pickTab)
    {
        var updated = this with { Window = window ?? Window, LastStage = stage, LastPickTab = pickTab };
        updated.Save();
        return updated;
    }

    private void Save()
    {
        try
        {
            JsonNode root;
            try
            {
                root = JsonNode.Parse(File.ReadAllText(_path)) ?? new JsonObject();
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                root = new JsonObject();
            }

            if (root is not JsonObject obj)
                obj = new JsonObject();
            obj["settingsVersion"] = SettingsVersion;
            obj["nightMode"] = NightMode;
            obj["proMode"] = ProMode;
            obj["surveyImages"] = SurveyImages;
            obj["pictureOpacity"] = PictureOpacity;
            obj["skyMapCacheFolder"] = NinaSkyCacheFolder;
            obj.Remove("ninaSkyCacheFolder");   // #340: renamed to skyMapCacheFolder
            obj["skyOffline"] = SkyOffline;
            obj["skyPreferDownload"] = SkyPreferDownload;
            obj["skySurvey"] = SkySurvey;
            obj["hipsFolder"] = HipsFolder;
            obj["modeFilter"] = ModeFilter;
            obj["look"] = Look;
            obj["uiScale"] = UiScale;
            obj["recentLimit"] = RecentLimit;
            obj["pickListLength"] = PickListLength;
            obj["userAgent"] = UserAgent;
            obj["defaultSite"] = DefaultSite;
            obj["defaultRig"] = DefaultRig;
            obj["weatherOnStart"] = WeatherOnStart;
            obj["seeingOnStart"] = SeeingOnStart;
            obj["modelsOnStart"] = ModelsOnStart;
            obj["recentTargets"] = new JsonArray(RecentTargets.Select(id => (JsonNode?)JsonValue.Create(id)).ToArray());
            obj["window"] = Window?.ToJson();
            obj["lastStage"] = LastStage;
            obj["lastPickTab"] = LastPickTab;
            obj["sync"] = Sync?.ToJson();
            obj["panels"] = new JsonObject(Panels.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => KeyValuePair.Create(p.Key, (JsonNode?)JsonValue.Create(p.Value))));
            obj["cardLevels"] = new JsonObject(CardLevels.OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => KeyValuePair.Create(p.Key, (JsonNode?)JsonValue.Create(CardCatalog.Word(p.Value).ToLowerInvariant()))));
            obj.Remove("hiddenCards");                                 // #430: read once as Off, now kept in cardLevels
            obj["checkUpdatesAtStart"] = CheckUpdatesAtStart;
            obj["updatePreReleases"] = UpdatePreReleases;
            obj["skippedVersion"] = SkippedVersion;
            obj["lastUpdateCheck"] = LastUpdateCheck?.ToString("o", System.Globalization.CultureInfo.InvariantCulture);
            obj["latestKnownVersion"] = LatestKnownVersion;
            File.WriteAllText(_path, obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A preference that cannot be saved is lost on exit; it must not stop the planner.
        }
    }
}

/// <summary>
/// The window's size in layout units, its top-left corner in screen pixels, and whether it was maximised (#69). The size is the
/// normal one, kept while maximised, so un-maximising after a start goes back to it.
/// </summary>
/// <summary>The signed-in GitHub account (its number, login and shown name) and the repo the data folder syncs to, when one is chosen.</summary>
public sealed record SyncAccount(long Id, string Login, string? Name, string? Repo)
{
    public static SyncAccount? Read(JsonNode? node)
    {
        try
        {
            if (node is not JsonObject obj || obj["login"]?.GetValue<string>() is not { Length: > 0 } login)
                return null;
            return new SyncAccount(obj["id"]!.GetValue<long>(), login, obj["name"]?.GetValue<string>(), obj["repo"]?.GetValue<string>());
        }
        catch (Exception ex) when (ex is InvalidOperationException or FormatException or NullReferenceException)
        {
            return null;
        }
    }

    public JsonObject ToJson() => new() { ["id"] = Id, ["login"] = Login, ["name"] = Name, ["repo"] = Repo };
}

public sealed record WindowPlacement(double Width, double Height, int X, int Y, bool Maximised)
{
    public const double MinSize = 200, MaxSize = 20000;

    /// <summary>The saved placement, or null when it is missing or a size is out of range.</summary>
    public static WindowPlacement? Read(JsonNode? node)
    {
        try
        {
            if (node is not JsonObject obj)
                return null;
            var width = obj["width"]!.GetValue<double>();
            var height = obj["height"]!.GetValue<double>();
            if (width is < MinSize or > MaxSize || height is < MinSize or > MaxSize)
                return null;
            return new WindowPlacement(width, height, obj["x"]!.GetValue<int>(), obj["y"]!.GetValue<int>(), obj["maximised"]?.GetValue<bool>() ?? false);
        }
        catch (Exception ex) when (ex is NullReferenceException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }

    public JsonObject ToJson() => new() { ["width"] = Width, ["height"] = Height, ["x"] = X, ["y"] = Y, ["maximised"] = Maximised };

    /// <summary>
    /// True when the window's title strip would be on one of the screens' working areas (given in pixels, with each screen's scaling):
    /// a place on a monitor that is no longer there is not used.
    /// </summary>
    public bool IsOnScreen(IEnumerable<(int X, int Y, int Width, int Height, double Scaling)> areas) =>
        areas.Any(a =>
        {
            // At least 100 pixels of the top strip, where the window is moved from, must be inside the area.
            var stripWidth = (int)(Width * a.Scaling);
            var visible = Math.Min(X + stripWidth, a.X + a.Width) - Math.Max(X, a.X);
            return visible >= Math.Min(100, stripWidth) && Y >= a.Y && Y < a.Y + a.Height - 32;
        });
}
