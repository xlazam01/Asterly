using Planner.Data;
using Planner.Engine;

namespace Planner.Core;

/// <summary>What a startup check found (docs/startup.md): ready, partly ready, missing, failed, or switched off.</summary>
public enum StartupState { Ready, Partial, Missing, Failed, Off }

/// <summary>The way out the startup screen offers for a line that stops the start.</summary>
public enum StartupFix { None, ChooseDataFolder, OpenFolder, Wizard, Settings }

/// <summary>One line of the startup screen: a data source, whether the app needs it, what was found and how to fix it.</summary>
/// <remarks>A Site device's line (#448) carries the one device chip (#379) and says its state in the chip's words.</remarks>
public sealed record StartupLine(string Name, bool Required, StartupState State, string Detail, StartupFix Fix = StartupFix.None, string? Folder = null,
    DeviceChip? Chip = null, string? Said = null)
{
    /// <summary>The traffic-light level (docs/adr/0005); null for a source that is off (a hollow ring). A required source that is missing is red.</summary>
    public SignalLevel? Level => State switch
    {
        StartupState.Ready => SignalLevel.Green,
        StartupState.Partial => SignalLevel.Yellow,
        StartupState.Missing => Required ? SignalLevel.Red : SignalLevel.Yellow,
        StartupState.Failed => SignalLevel.Red,
        _ => null,
    };

    /// <summary>The word beside the mark, so the state never rests on the mark's colour or shape alone.</summary>
    public string Word => Said ?? State switch
    {
        StartupState.Ready => "ready",
        StartupState.Partial => "partly",
        StartupState.Missing => "missing",
        StartupState.Failed => "failed",
        _ => "off",
    };

    /// <summary>A required source that is not ready stops the start: the main window is not opened on it.</summary>
    public bool Blocks => Required && State is StartupState.Missing or StartupState.Failed;
}

/// <summary>What the file checks are given: the folders and files of this start and the settings that switch sources on.</summary>
public sealed record StartupInputs(
    string DataFolder,
    string? CatalogueFolder,
    string? TemplatePath = null,
    string? DefaultSite = null,
    string? DefaultRig = null,
    string? NinaSkyCacheFolder = null,
    bool SurveyImages = false,
    bool SkyOffline = false,
    StationInfo? Station = null);

/// <summary>
/// The startup screen's checks (#338, docs/startup.md), without any interface: first the files (data folder, Site, star catalogue,
/// Rig, NINA template, NINA sky cache, survey images), then tonight's first plan and the forecast sources it asked, then the station.
/// </summary>
public static class StartupCheck
{
    public const string DataFolderName = "Data folder", SiteName = "Site", CatalogueName = "Star catalogue", RigName = "Rig",
        TemplateName = "NINA template", SkyCacheName = "NINA sky cache", SurveyName = "Survey images", PlanName = "Tonight's plan",
        WeatherName = "MET Norway forecast", SeeingName = "7Timer seeing", StationName = "Station";

    /// <summary>
    /// A fresh profile: the data folder is not there, or it holds no Site and no Rig. The startup screen then opens the first start
    /// wizard (#339) instead of a list of red lines.
    /// </summary>
    public static bool NeedsWizard(string dataFolder) =>
        !Directory.Exists(dataFolder) || (DataLists.Names(dataFolder, "sites").Count == 0 && DataLists.Names(dataFolder, "rigs").Count == 0);

    /// <summary>The checks on files, in the screen's order. Reads only; the one write is a probe file that is deleted as it closes.</summary>
    public static IReadOnlyList<StartupLine> Files(StartupInputs inputs) => EachFile(inputs).ToList();

    /// <summary>The same checks one at a time, each run as it is asked for, so the screen shows each line as its check finishes (#448).</summary>
    public static IEnumerable<StartupLine> EachFile(StartupInputs inputs)
    {
        var folder = DataFolderLine(inputs.DataFolder);
        yield return folder;
        var folderOk = folder.State == StartupState.Ready;
        yield return folderOk ? SiteLine(inputs.DataFolder, inputs.DefaultSite) : new StartupLine(SiteName, true, StartupState.Missing, "No data folder to read it from.", StartupFix.Wizard);
        yield return CatalogueLine(inputs.CatalogueFolder);
        yield return folderOk ? RigLine(inputs.DataFolder, inputs.DefaultRig) : new StartupLine(RigName, false, StartupState.Missing, "No data folder to read it from.");
        // #340: the NINA template is checked only when the export fills it in: a NINA station, or no station (the NINA sequence as before).
        if (inputs.Station is not { UsesNinaTemplate: false })
            yield return TemplateLine(inputs.DataFolder, inputs.TemplatePath);
        yield return SkyCacheLine(inputs.NinaSkyCacheFolder);
        yield return SurveyLine(inputs.SurveyImages, inputs.SkyOffline);
    }

    /// <summary>The Site the plan uses (the default Site, else the first), or null when there is none or it cannot be read.</summary>
    public static Site? ChosenSite(string dataFolder, string? defaultSite)
    {
        var names = DataLists.Names(dataFolder, "sites");
        if (names.Count == 0)
            return null;
        try
        {
            return SiteFile.Load(dataFolder, defaultSite is { } d && names.Contains(d) ? d : names[0]);
        }
        catch (DataFileException)
        {
            return null;
        }
    }

    public static StartupLine DataFolderLine(string folder)
    {
        var full = Path.GetFullPath(folder);
        if (!Directory.Exists(full))
            return new StartupLine(DataFolderName, true, StartupState.Missing, $"Not found: {full}", StartupFix.ChooseDataFolder);

        try
        {
            // The app saves its settings and the profile here, so the folder must take a file. The probe is gone when it is closed.
            using (new FileStream(Path.Combine(full, $".asterly-write-check-{Guid.NewGuid():N}"), FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new StartupLine(DataFolderName, true, StartupState.Failed, $"Cannot be written: {full} ({ex.Message})", StartupFix.ChooseDataFolder, full);
        }

        return new StartupLine(DataFolderName, true, StartupState.Ready, full, Folder: full);
    }

    public static StartupLine SiteLine(string dataFolder, string? defaultSite)
    {
        var sitesFolder = Path.GetFullPath(Path.Combine(dataFolder, "sites"));
        var names = DataLists.Names(dataFolder, "sites");
        if (names.Count == 0)
            return new StartupLine(SiteName, true, StartupState.Missing, $"No Site file in {sitesFolder}.", StartupFix.Wizard, sitesFolder);

        var chosen = defaultSite is { } d && names.Contains(d) ? d : names[0];
        Site site;
        try
        {
            site = SiteFile.Load(dataFolder, chosen);
        }
        catch (DataFileException ex)
        {
            return new StartupLine(SiteName, true, StartupState.Failed, $"{chosen}: {ex.Message}", StartupFix.OpenFolder, sitesFolder);
        }

        // The other Sites are read too: one that fails does not stop the start, as the default plans, but it is named.
        var broken = new List<string>();
        foreach (var name in names.Where(n => n != chosen))
        {
            try
            {
                SiteFile.Load(dataFolder, name);
            }
            catch (DataFileException ex)
            {
                broken.Add($"{name}: {ex.Message}");
            }
        }

        var horizon = site.Horizons is { Count: > 0 } horizons
            ? $"horizon from {horizons.Max(h => h.EffectiveFrom):yyyy-MM-dd}"
            : $"flat horizon, {site.MinAltitudeDeg:0}° minimum";
        var detail = $"{site.Name}: {Coordinates(site)}, {site.ElevationM:0} m, {site.TimeZone}, {horizon}"
            + (names.Count > 1 ? $"; {names.Count} Sites" : "");
        return broken.Count == 0
            ? new StartupLine(SiteName, true, StartupState.Ready, detail, Folder: sitesFolder)
            : new StartupLine(SiteName, true, StartupState.Partial, detail + ". Cannot be read: " + string.Join("; ", broken), StartupFix.OpenFolder, sitesFolder);
    }

    private static string Coordinates(Site site) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{Math.Abs(site.LatitudeDeg):0.00}° {(site.LatitudeDeg >= 0 ? "N" : "S")}, {Math.Abs(site.LongitudeDeg):0.00}° {(site.LongitudeDeg >= 0 ? "E" : "W")}");

    public static StartupLine CatalogueLine(string? catalogueSetting)
    {
        var folder = Path.GetFullPath(catalogueSetting ?? PlanService.DefaultCatalogue());
        if (!Directory.Exists(folder))
            return new StartupLine(CatalogueName, true, StartupState.Failed, $"Not found: {folder}", StartupFix.Settings);

        try
        {
            var count = OpenNgcCatalogue.Load(folder).Count;
            return count == 0
                ? new StartupLine(CatalogueName, true, StartupState.Failed, $"No objects in {folder} (OpenNGC NGC.csv expected).", StartupFix.Settings, folder)
                : new StartupLine(CatalogueName, true, StartupState.Ready, $"OpenNGC, {count:N0} objects", Folder: folder);
        }
        catch (Exception ex) when (ex is DataFileException or IOException or UnauthorizedAccessException or FormatException)
        {
            return new StartupLine(CatalogueName, true, StartupState.Failed, $"{folder}: {ex.Message}", StartupFix.Settings, folder);
        }
    }

    public static StartupLine RigLine(string dataFolder, string? defaultRig)
    {
        var rigsFolder = Path.GetFullPath(Path.Combine(dataFolder, "rigs"));
        var names = DataLists.Names(dataFolder, "rigs");
        if (names.Count == 0)
            return new StartupLine(RigName, false, StartupState.Missing, "None: the plan uses the sky alone, without framing, Preflight or Export.", StartupFix.Settings, rigsFolder);

        var chosen = defaultRig is { } d && names.Contains(d) ? d : names[0];
        try
        {
            var rig = RigFile.Load(dataFolder, chosen);
            var fov = $"{rig.Scope.FocalLengthMm * (rig.Scope.ReducerFactor ?? 1):0} mm, {rig.Camera.Name}";
            return new StartupLine(RigName, false, StartupState.Ready, $"{rig.Name}: {fov}" + (names.Count > 1 ? $"; {names.Count} Rigs" : ""), Folder: rigsFolder);
        }
        catch (DataFileException ex)
        {
            return new StartupLine(RigName, false, StartupState.Failed, $"{chosen}: {ex.Message}", StartupFix.OpenFolder, rigsFolder);
        }
    }

    public static StartupLine TemplateLine(string dataFolder, string? explicitPath)
    {
        var (state, path) = NinaTemplateFile.Inspect(dataFolder, explicitPath);
        var full = Path.GetFullPath(path);
        return state switch
        {
            TemplateState.Valid => new StartupLine(TemplateName, false, StartupState.Ready,
                NinaTemplateFile.IsSimple(path) ? "Asterly's simple template; there is none of yours in the data folder." : full),
            TemplateState.NotProvided => new StartupLine(TemplateName, false, StartupState.Missing, $"None in {Path.GetDirectoryName(full)}: Export needs one.", StartupFix.Settings),
            TemplateState.NotFound => new StartupLine(TemplateName, false, StartupState.Failed, $"Not found: {full}", StartupFix.Settings),
            _ => new StartupLine(TemplateName, false, StartupState.Failed, $"Not a NINA sequence (JSON): {full}", StartupFix.Settings),
        };
    }

    public static StartupLine SkyCacheLine(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
            return new StartupLine(SkyCacheName, false, StartupState.Off, "Not set; pictures come from the survey servers.");

        var cache = NinaSkyCache.Open(folder);
        return cache is null
            ? new StartupLine(SkyCacheName, false, StartupState.Failed, $"No readable {NinaSkyCache.IndexFile} with plates in {folder}", StartupFix.Settings)
            : new StartupLine(SkyCacheName, false, StartupState.Ready, $"{cache.Plates.Count:N0} plates in {folder}");
    }

    /// <summary>The one Online / Offline choice of sky pictures (#334): online needs the survey consent and offline off.</summary>
    public static StartupLine SurveyLine(bool surveyImages, bool skyOffline) =>
        surveyImages && !skyOffline
            ? new StartupLine(SurveyName, false, StartupState.Ready, "Online: CDS hips2fits when a picture is not on disk.")
            : new StartupLine(SurveyName, false, StartupState.Ready, "Offline: the NINA sky cache and pictures already saved only.");

    /// <summary>
    /// The lines from tonight's first plan: the plan itself (required: the main window is not opened empty) and the two forecast
    /// sources it asked. No request is made for these lines alone.
    /// </summary>
    public static IReadOnlyList<StartupLine> FromPlan(PlanResult? result, string? problem, bool weatherOn, bool seeingOn)
    {
        if (result is null)
            return new[]
            {
                new StartupLine(PlanName, true, StartupState.Failed, problem ?? "No plan was made.", StartupFix.Settings),
                Source(WeatherName, weatherOn, null, null, false, false),
                Source(SeeingName, seeingOn, null, null, false, false),
            };

        string Issued(DateTime? utc) => utc is { } t ? $"issued {new LocalTime(result.Site.TimeZone).Issued(t, result.Now)}" : "in use";
        return new[]
        {
            new StartupLine(PlanName, true, StartupState.Ready, $"{result.Site.Name}, night of {result.Plan.Night.Night.LocalDate:d MMM yyyy}"),
            Source(WeatherName, weatherOn, Issued(result.Forecast?.Snapshot?.IssuedAtUtc), result.Forecast?.Problem, result.Forecast?.Snapshot is not null, result.Forecast?.Kept == true),
            Source(SeeingName, seeingOn, Issued(result.Seeing?.Snapshot?.IssuedUtc), result.Seeing?.Problem, result.Seeing?.Snapshot is not null, result.Seeing?.Kept == true),
        };
    }

    private static StartupLine Source(string name, bool on, string? issued, string? problem, bool got, bool kept)
    {
        if (!on)
            return new StartupLine(name, false, StartupState.Off, "Off in Settings; nothing is sent.");
        if (issued is null)
            return new StartupLine(name, false, StartupState.Missing, "Not asked: there is no plan.");
        if (kept)
            return new StartupLine(name, false, StartupState.Partial, $"The last good forecast ({issued}); the new request failed: {problem}");
        return got
            ? new StartupLine(name, false, StartupState.Ready, issued)
            : new StartupLine(name, false, StartupState.Failed, "Not available" + (problem is null ? "." : $": {problem}"));
    }

    /// <summary>
    /// The station line from the existing station check (STN-002): off or not set up, connected, or why not. Optional: a station that
    /// does not answer never stops the start.
    /// </summary>
    public static StartupLine Station(bool hasStations, bool enabled, bool? connected, string statusLine)
    {
        var detail = statusLine.TrimStart('●', '○', '■', ' ');
        if (!hasStations)
            return new StartupLine(StationName, false, StartupState.Off, "None set up.");
        if (!enabled)
            return new StartupLine(StationName, false, StartupState.Off, detail);
        return connected switch
        {
            true => new StartupLine(StationName, false, StartupState.Ready, detail),
            false => new StartupLine(StationName, false, StartupState.Failed, detail, StartupFix.Settings),
            _ => new StartupLine(StationName, false, StartupState.Missing, "No answer within 6 s; checked again from the status bar."),
        };
    }
}
