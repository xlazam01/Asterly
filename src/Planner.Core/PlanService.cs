using Planner.Data;
using Planner.Engine;
using Planner.Weather;

namespace Planner.Core;

/// <summary>What to plan. Date null means tonight for the Site; RigName null means no Rig (hours-only scoring).</summary>
public sealed record PlanRequest(
    string DataFolder,
    string SiteName,
    DateTimeOffset Now,
    DateOnly? Date = null,
    string? RigName = null,
    string? CatalogueFolder = null,
    bool UseWeather = false,
    string UserAgent = PlanService.DefaultUserAgent,
    bool UseSeeing = false,
    Thresholds? Thresholds = null,
    bool UseModels = false);

public sealed record PlanResult(
    Site Site,
    Rig? Rig,
    Plan Plan,
    IReadOnlyList<Project> Projects,
    IReadOnlyList<string> ProjectWarnings,
    bool HaveCatalogue,
    string CatalogueFolder,
    WeatherResult? Forecast,
    Site SiteAsFiled,
    IReadOnlyList<Project> ProjectsAsFiled,
    DateTimeOffset Now,
    SeeingResult? Seeing = null,
    IReadOnlySet<string>? Favourites = null,
    Thresholds? Thresholds = null,
    string? SiteFileName = null,
    ModelsResult? Models = null)
{
    /// <summary>The thresholds this plan was made with (the owner's changes over the defaults).</summary>
    public Thresholds Limits => Thresholds ?? Engine.Thresholds.Default;
}

/// <summary>
/// The one call that turns files into a Plan: it loads the Site, Rig, Projects and catalogue, asks for the forecast when
/// told to, and runs the engine. The command line and the app both go through it, so they cannot disagree.
/// </summary>
public sealed class PlanService
{
    public const string DefaultCatalogueFolder = "catalogue/openngc";

    /// <summary>Where the published zip has the catalogue: beside the exe (tools/publish.ps1), whatever folder Asterly is started from.</summary>
    public static string ShippedCatalogueFolder(string? appFolder = null) =>
        Path.GetFullPath(Path.Combine(appFolder ?? AppContext.BaseDirectory, DefaultCatalogueFolder));

    /// <summary>The catalogue used when none is set: the shipped one, or catalogue/openngc in the working folder (a run from the repository).</summary>
    public static string DefaultCatalogue(string? appFolder = null) =>
        ShippedCatalogueFolder(appFolder) is var shipped && Directory.Exists(shipped) ? shipped : DefaultCatalogueFolder;

    /// <summary>
    /// The catalogue folder an update must not replace (#447): the one in use, or null when it is the shipped one, which every
    /// release brings again.
    /// </summary>
    public static string? KeptCatalogue(string? catalogueSetting, string? appFolder = null)
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(catalogueSetting ?? DefaultCatalogue(appFolder)));
        return string.Equals(folder, ShippedCatalogueFolder(appFolder), StringComparison.OrdinalIgnoreCase) ? null : folder;
    }

    // MET Norway asks for a contact it can reach; set one with --user-agent, for example "Asterly/0.1" followed by an e-mail address.
    public const string DefaultUserAgent = "Asterly/0.1 github.com/xlazam01/Asterly";

    private readonly IWeatherSource? _weather;
    private readonly ISeeingSource? _seeing;
    private readonly IModelsSource? _models;
    private readonly string _weatherCache;

    /// <param name="weather">Where forecasts come from; MET Norway (with an on-disk cache) when null.</param>
    public PlanService(IWeatherSource? weather = null, string? weatherCacheFolder = null, ISeeingSource? seeing = null, IModelsSource? models = null)
    {
        _weather = weather;
        _seeing = seeing;
        _models = models;
        _weatherCache = weatherCacheFolder ?? DefaultWeatherCache();
    }

    // The last good answer per place in this session (#73): a refresh that fails keeps it in use, marked Kept, instead of planning blind.
    private readonly Dictionary<(double, double), WeatherResult> _lastWeather = new();
    private readonly Dictionary<(double, double), SeeingResult> _lastSeeing = new();
    private readonly Dictionary<(double, double), ModelsResult> _lastModels = new();

    private static T KeepLastGood<T>(Dictionary<(double, double), T> last, Site site, T fresh, Func<T, bool> good, Func<T, T, T> kept)
    {
        var key = (site.LatitudeDeg, site.LongitudeDeg);
        lock (last)
        {
            if (good(fresh))
            {
                last[key] = fresh;
                return fresh;
            }

            return last.TryGetValue(key, out var previous) ? kept(previous, fresh) : fresh;
        }
    }

    /// <summary>
    /// Asks one source. Whatever goes wrong in it makes that source "not available" and nothing else, so an answer nobody foresaw
    /// cannot stop the plan (#484). A cancel by the caller stays a cancel.
    /// </summary>
    private static async Task<T> AskAsync<T>(string name, Func<Site, CancellationToken, Task<T>> ask, Site site, Func<string, T> failed, CancellationToken cancellationToken)
    {
        try
        {
            return await ask(site, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            AppLog.Error(name, ex);
            return failed($"unexpected error, {ex.GetType().Name}");
        }
    }

    public static string DefaultWeatherCache() =>
        Path.Combine(AppFolders.LocalData(), "weather");

    /// <summary>
    /// The whole catalogue (when there is one) plus the Moon, which moves and so is not in the catalogue. Projects look their target
    /// up here, so a Project can be about any catalogue object; the plan uses <see cref="Candidates"/>.
    /// </summary>
    public static List<Target> Catalogue(string? catalogueSetting, out bool haveCatalogue, out string catalogueFolder) =>
        Load(catalogueSetting, OpenNgcCatalogue.Load, out haveCatalogue, out catalogueFolder);

    /// <summary>
    /// The Pick candidates (DATA-012, #246): the catalogue narrowed by <see cref="CandidateFilter"/>, with every identifier in
    /// <paramref name="keep"/> (favourites and Project targets) kept, plus the Moon.
    /// </summary>
    public static List<Target> Candidates(string? catalogueSetting, IReadOnlySet<string> keep, out bool haveCatalogue, out string catalogueFolder) =>
        Load(catalogueSetting, folder => OpenNgcCatalogue.LoadCandidates(folder, keep), out haveCatalogue, out catalogueFolder);

    private static List<Target> Load(string? catalogueSetting, Func<string, IReadOnlyList<Target>> load, out bool haveCatalogue, out string catalogueFolder)
    {
        catalogueFolder = catalogueSetting ?? DefaultCatalogue();
        haveCatalogue = catalogueSetting is not null || Directory.Exists(catalogueFolder);
        return (haveCatalogue ? load(catalogueFolder) : Array.Empty<Target>()).Append(Target.Moon).ToList();
    }

    public async Task<PlanResult> RunAsync(PlanRequest request, CancellationToken cancellationToken = default)
    {
        if (request.UseWeather && string.IsNullOrWhiteSpace(request.UserAgent))
            throw new ArgumentException("MET Norway requires an identifying User-Agent.", nameof(request));

        var data = DataFolder.Resolve(request.DataFolder);
        // The owner's files are read as they are; manual values from the app are put over them (DATA-003).
        var siteAsFiled = SiteFile.Load(data, request.SiteName);
        var site = OverrideFile.ApplyToSite(data, request.SiteName, siteAsFiled);
        var night = request.Date is { } date ? NightClock.ForLocalDate(site, date) : NightClock.Tonight(site, request.Now);

        var rig = request.RigName is { } rigName ? RigFile.Load(data, rigName) : null;
        site = site.For(rig);   // a smart telescope's minimum altitude (CAT-006)
        // A folder scan's hours (#310) sit under the manual values, so they count as filed.
        var projectsAsFiled = ProjectFile.LoadAll(data).Select(p => FrameListFile.ApplyToProject(data, p)).ToList();
        var projects = projectsAsFiled.Select(p => OverrideFile.ApplyToProject(data, p)).ToList();
        var favourites = FavouritesFile.Load(data);
        var keep = favourites.Concat(projects.Select(p => p.TargetId)).ToHashSet(StringComparer.Ordinal);
        var candidates = Candidates(request.CatalogueFolder, keep, out var haveCatalogue, out var catalogueFolder);
        var candidateIds = candidates.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        var warnings = projects
            .Where(p => !candidateIds.Contains(p.TargetId))
            .Select(p => $"Warning: project '{p.Name}' is about {p.TargetId}, which is not a candidate (check the identifier)")
            .ToList();

        WeatherResult? forecast = null;
        if (request.UseWeather)
        {
            using var http = new HttpClient();
            var source = _weather ?? new MetNorwayClient(http, request.UserAgent, _weatherCache);
            forecast = await AskAsync("MET Norway", source.GetAsync, site, problem => new WeatherResult(null, problem, MetNorwayClient.Attribution, false), cancellationToken);
            forecast = KeepLastGood(_lastWeather, site, forecast, r => r.Snapshot is not null, (r, fresh) => r with { Problem = fresh.Problem, Kept = true });
        }

        // Seeing is shown beside the forecast and never changes the rating or the ranking.
        SeeingResult? seeing = null;
        if (request.UseSeeing)
        {
            using var http = new HttpClient();
            var source = _seeing ?? new SevenTimerClient(http, request.UserAgent, _weatherCache);
            seeing = await AskAsync("7Timer", source.GetAsync, site, problem => new SeeingResult(null, problem, SevenTimerClient.Attribution, false), cancellationToken);
            seeing = KeepLastGood(_lastSeeing, site, seeing, r => r.Snapshot is not null, (r, fresh) => r with { Problem = fresh.Problem, Kept = true });
        }

        // The other models (#237) are shown beside MET Norway's cloud only: they are not passed to the engine, so they never change
        // the verdict, the score or a level (COND-010).
        ModelsResult? models = null;
        if (request.UseModels)
        {
            using var http = new HttpClient();
            var source = _models ?? new OpenMeteoClient(http, request.UserAgent, _weatherCache);
            models = await AskAsync("Open-Meteo", source.GetAsync, site, problem => new ModelsResult(null, problem, OpenMeteoClient.Attribution, false), cancellationToken);
            models = KeepLastGood(_lastModels, site, models, r => r.Snapshot is not null && !r.Kept, (r, fresh) => r with { Problem = fresh.Problem, Kept = true });
        }

        var thresholds = request.Thresholds ?? ThresholdsFile.Load(data);
        // Judged at every plan, so a forecast that is kept while refreshes fail grows old (#485).
        if (forecast is { Snapshot: { } snapshot })
            forecast = forecast with { Snapshot = snapshot.JudgedAt(request.Now.UtcDateTime, thresholds) };
        var plan = NightPlanner.Plan(site, night, candidates, forecast?.Snapshot, rig, projects, favourites, thresholds);
        return new PlanResult(site, rig, plan, projects, warnings, haveCatalogue, catalogueFolder, forecast, siteAsFiled, projectsAsFiled, request.Now, seeing, favourites, thresholds, request.SiteName, models);
    }
}

/// <summary>The names of the data files of one kind, for the choices a window offers.</summary>
public static class DataLists
{
    public static IReadOnlyList<string> Names(string dataFolder, string subfolder)
    {
        var folder = Path.Combine(DataFolder.Resolve(dataFolder), subfolder);
        return !Directory.Exists(folder)
            ? Array.Empty<string>()
            : Directory.EnumerateFiles(folder, "*.json")
                .Select(path => Path.GetFileNameWithoutExtension(path)!)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToList();
    }
}

