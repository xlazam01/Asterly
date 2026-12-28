using System.Collections.ObjectModel;
using Planner.Core;
using Planner.Data;
using Planner.Engine;

namespace Planner.App.ViewModels;

/// <summary>One line of the startup screen or the wizard's summary: the check's line, and where Settings fixes it.</summary>
public sealed class StartupLineViewModel
{
    public StartupLineViewModel(StartupLine line, string? settingsTab = null, Action<string>? openSettings = null)
    {
        Line = line;
        SettingsTab = settingsTab;
        OpenSettingsCommand = new ParameterCommand(_ => { if (settingsTab is not null) openSettings?.Invoke(settingsTab); });
    }

    public StartupLine Line { get; }

    public string Name => Line.Name;

    public SignalLevel? Level => Line.Level;

    public string Word => Line.Word;

    /// <summary>The word with the device chip's shape before it for a Site device line (#448, #379): "● answering", "✕ no answer".</summary>
    public string WordText => Line.Chip is { } chip ? $"{chip.Glyph} {Line.Word}" : Line.Word;

    public string Detail => Line.Detail;

    /// <summary>"required" beside the name of a source the app needs; empty for an optional one.</summary>
    public string RequiredText => Line.Required ? "required" : "";

    public string? SettingsTab { get; }

    public bool HasSettingsLink => SettingsTab is not null;

    public ParameterCommand OpenSettingsCommand { get; }
}

/// <summary>A filter the wizard offers to tick (L, R, G, B, Ha, OIII, SII).</summary>
public sealed class FilterChoice : ViewModelBase
{
    private bool _isChosen;

    public FilterChoice(string name) => Name = name;

    public string Name { get; }

    public bool IsChosen { get => _isChosen; set => Set(ref _isChosen, value); }
}

/// <summary>
/// The first start wizard (#339, docs/startup.md): data folder, Site, Rig, online or offline, sky pictures, NINA on this PC, then a
/// summary. Site and Rig are required while the data folder has none; every other step can be skipped. Nothing is written before
/// Finish, and then only with the writers the Settings editors use.
/// </summary>
public sealed class WizardViewModel : ViewModelBase
{
    public static readonly IReadOnlyList<string> StepNames = new[] { "Data folder", "Site", "Rig", "Online or offline", "Sky pictures", "NINA", "Summary" };

    public const int DataStep = 0, SiteStep = 1, RigStep = 2, OnlineStep = 3, SkyStep = 4, NinaStep = 5, SummaryStep = 6;

    private readonly string _localFolder;
    private readonly string? _givenCatalogue;
    private int _step;
    private string _dataFolder;
    private string? _problem;
    private bool _siteSkipped, _rigSkipped;
    private IReadOnlyList<string> _existingSites = Array.Empty<string>(), _existingRigs = Array.Empty<string>();
    private IReadOnlyList<StartupLineViewModel> _summary = Array.Empty<StartupLineViewModel>();

    public WizardViewModel(string dataFolder, string localFolder, string? catalogueFolder, Func<PathKind, string, Task<string?>>? pickPath = null)
    {
        _dataFolder = Path.GetFullPath(dataFolder);
        _localFolder = localFolder;
        _givenCatalogue = catalogueFolder;
        CatalogueFolder = Path.GetFullPath(catalogueFolder ?? PlanService.DefaultCatalogue());
        PickPath = pickPath;
        TimeZones = FirstStart.TimeZones();
        SiteTimeZone = FirstStart.LocalTimeZone();
        Filters = FirstStart.CommonFilters.Select(f => new FilterChoice(f.Name)).ToList();
        var stations = StationsFile.Load(localFolder);
        UseNinaHere = stations.Enabled && stations.ActiveStation is { Kind: StationKind.Nina, Host: "localhost" or "127.0.0.1" };

        NextCommand = new ParameterCommand(_ => Next());
        BackCommand = new ParameterCommand(_ => GoTo(Math.Max(DataStep, _step - 1)));
        SkipCommand = new ParameterCommand(_ => Skip());
        FinishCommand = new ParameterCommand(_ => Finish(null));
        CancelCommand = new ParameterCommand(_ => Cancelled?.Invoke());
        BrowseDataCommand = new AsyncRelayCommand(async () => DataFolder = await Pick(PathKind.Folder, DataFolder) ?? DataFolder);
        BrowseSkyCacheCommand = new AsyncRelayCommand(async () => NinaSkyCacheFolder = await Pick(PathKind.Folder, NinaSkyCacheFolder) ?? NinaSkyCacheFolder);
        BrowseCatalogueCommand = new AsyncRelayCommand(async () => CatalogueFolder = await Pick(PathKind.Folder, CatalogueFolder) ?? CatalogueFolder);
        ReadExisting();
    }

    /// <summary>Finish was pressed and everything was written: the data folder, and the Settings tab to open (null for none).</summary>
    public event Action<string, string?>? Finished;

    public event Action? Cancelled;

    public Func<PathKind, string, Task<string?>>? PickPath { get; set; }

    private Task<string?> Pick(PathKind kind, string start) => PickPath?.Invoke(kind, start) ?? Task.FromResult<string?>(null);

    // ---- steps -------------------------------------------------------------------------------------------------------------

    public int Step => _step;

    public string StepTitle => $"Step {_step + 1} of {StepNames.Count}: {StepNames[_step]}";

    public IReadOnlyList<string> Steps => StepNames;

    public bool IsDataStep => _step == DataStep;
    public bool IsSiteStep => _step == SiteStep;
    public bool IsRigStep => _step == RigStep;
    public bool IsOnlineStep => _step == OnlineStep;
    public bool IsSkyStep => _step == SkyStep;
    public bool IsNinaStep => _step == NinaStep;
    public bool IsSummaryStep => _step == SummaryStep;

    public bool CanGoBack => _step > DataStep;

    /// <summary>The data folder cannot be skipped; Site and Rig only when the folder already has one; the rest always.</summary>
    public bool CanSkip => _step switch
    {
        DataStep or SummaryStep => false,
        SiteStep => _existingSites.Count > 0,
        RigStep => _existingRigs.Count > 0,
        _ => true,
    };

    public bool CanGoNext => _step < SummaryStep;

    public string? Problem { get => _problem; private set => Set(ref _problem, value); }

    public ParameterCommand NextCommand { get; }
    public ParameterCommand BackCommand { get; }
    public ParameterCommand SkipCommand { get; }
    public ParameterCommand FinishCommand { get; }
    public ParameterCommand CancelCommand { get; }
    public AsyncRelayCommand BrowseDataCommand { get; }
    public AsyncRelayCommand BrowseSkyCacheCommand { get; }
    public AsyncRelayCommand BrowseCatalogueCommand { get; }

    /// <summary>Whether Cancel is offered: from Settings it is, on a first start the startup screen offers Quit instead.</summary>
    public bool CanCancel { get; init; }

    private void GoTo(int step)
    {
        Problem = null;
        _step = step;
        if (step == SummaryStep)
            Summary = BuildSummary();
        foreach (var name in new[]
                 {
                     nameof(Step), nameof(StepTitle), nameof(IsDataStep), nameof(IsSiteStep), nameof(IsRigStep), nameof(IsOnlineStep), nameof(IsSkyStep),
                     nameof(IsNinaStep), nameof(IsSummaryStep), nameof(CanGoBack), nameof(CanSkip), nameof(CanGoNext),
                 })
            Raise(name);
    }

    public void Next()
    {
        var problem = _step switch
        {
            DataStep => CheckDataFolder(),
            SiteStep => FirstStart.ReadSite(SiteEntry).Problem,
            RigStep => FirstStart.ReadRig(RigEntry).Problem,
            SkyStep => CheckSky(),
            _ => null,
        };
        if (problem is not null)
        {
            Problem = problem;
            return;
        }

        if (_step == SiteStep)
            _siteSkipped = false;
        if (_step == RigStep)
            _rigSkipped = false;
        GoTo(_step + 1);
    }

    public void Skip()
    {
        if (!CanSkip)
            return;
        if (_step == SiteStep)
            _siteSkipped = true;
        if (_step == RigStep)
            _rigSkipped = true;
        if (_step == NinaStep)
            UseNinaHere = false;
        GoTo(_step + 1);
    }

    // ---- 1. data folder ----------------------------------------------------------------------------------------------------

    public string DataFolder
    {
        get => _dataFolder;
        set
        {
            if (Set(ref _dataFolder, value ?? ""))
                Raise(nameof(DataFolderNote));
        }
    }

    /// <summary>What the folder holds already, so a synced data repo is recognised before anything is typed.</summary>
    public string DataFolderNote
    {
        get
        {
            var folder = _dataFolder.Trim();
            if (folder.Length == 0)
                return "";
            if (!Directory.Exists(folder))
                return "Not there yet: it is made when you finish.";
            var sites = DataLists.Names(folder, "sites");
            var rigs = DataLists.Names(folder, "rigs");
            return sites.Count + rigs.Count == 0
                ? "An empty folder: the Site and the Rig are written here."
                : $"Already holds {Count(sites.Count, "Site")} and {Count(rigs.Count, "Rig")}.";
        }
    }

    private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";

    private string? CheckDataFolder()
    {
        var folder = _dataFolder.Trim();
        if (folder.Length == 0)
            return "Data folder: enter a folder.";
        try
        {
            folder = Path.GetFullPath(folder);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return $"Data folder: {ex.Message}";
        }

        if (Directory.Exists(folder) && StartupCheck.DataFolderLine(folder) is { State: not StartupState.Ready } line)
            return line.Detail;
        _dataFolder = folder;
        Raise(nameof(DataFolder));
        ReadExisting();
        return null;
    }

    /// <summary>The Sites, Rigs and app settings the chosen folder already has; the later steps start from them.</summary>
    private void ReadExisting()
    {
        _existingSites = Directory.Exists(_dataFolder) ? DataLists.Names(_dataFolder, "sites") : Array.Empty<string>();
        _existingRigs = Directory.Exists(_dataFolder) ? DataLists.Names(_dataFolder, "rigs") : Array.Empty<string>();
        var settings = AppSettings.Load(_dataFolder);
        UseForecast = settings.WeatherOnStart;
        UseSeeing = settings.SeeingOnStart;
        UseModels = settings.ModelsOnStart;
        SurveyChoice = settings.SkyOnline ? SurveyOnline : SurveyOffline;
        NinaSkyCacheFolder = settings.NinaSkyCacheFolder ?? "";
        if (_existingSites.Contains(SiteName))
            SiteName = Unused(_existingSites, "home");
        if (_existingRigs.Contains(RigName))
            RigName = Unused(_existingRigs, "main");
        Raise(nameof(ExistingSitesNote));
        Raise(nameof(ExistingRigsNote));
        Raise(nameof(CanSkip));
    }

    private static string Unused(IReadOnlyList<string> taken, string stem)
    {
        if (!taken.Contains(stem))
            return stem;
        for (var i = 2; ; i++)
            if (!taken.Contains($"{stem}{i}"))
                return $"{stem}{i}";
    }

    // ---- 2. Site -----------------------------------------------------------------------------------------------------------

    public string SiteName { get; set; } = "home";
    public string SiteLatitude { get; set; } = "";
    public string SiteLongitude { get; set; } = "";
    public string SiteElevation { get; set; } = "";
    public string SiteTimeZone { get; set; }
    public IReadOnlyList<string> TimeZones { get; }

    public string? ExistingSitesNote => _existingSites.Count == 0 ? null : $"This folder already has {string.Join(", ", _existingSites)}. Skip, or add another Site.";

    public SiteEntry SiteEntry => new(SiteName, SiteLatitude, SiteLongitude, SiteElevation, SiteTimeZone);

    // ---- 3. Rig ------------------------------------------------------------------------------------------------------------

    public string RigName { get; set; } = "main";
    public string ScopeName { get; set; } = "";
    public string FocalLength { get; set; } = "";
    public string Reducer { get; set; } = "";
    public string CameraName { get; set; } = "";
    public string SensorWidth { get; set; } = "";
    public string SensorHeight { get; set; } = "";
    public string PixelSize { get; set; } = "";
    public bool Cooled { get; set; } = true;
    public IReadOnlyList<FilterChoice> Filters { get; }

    public string? ExistingRigsNote => _existingRigs.Count == 0 ? null : $"This folder already has {string.Join(", ", _existingRigs)}. Skip, or add another Rig.";

    public RigEntry RigEntry => new(RigName, ScopeName, FocalLength, Reducer, CameraName, SensorWidth, SensorHeight, PixelSize, Cooled,
        Filters.Where(f => f.IsChosen).Select(f => f.Name).ToList());

    // The parts catalogue in the Rig step (#342, CAT-007): a telescope, a reducer, a camera (or sensor), or one smart telescope fills the
    // fields; the picked telescope, camera or smart telescope is written as a part that remembers its catalogue entry.

    private static readonly PartKind[] CatalogueKinds = { PartKind.Scope, PartKind.Reducer, PartKind.Camera, PartKind.SmartTelescope };
    private string _catalogueSearch = "";
    private IReadOnlyList<CatalogueRow> _catalogueResults = Array.Empty<CatalogueRow>();
    private CatalogueEntry? _pickedScope, _pickedCamera, _pickedSmart;

    public string CatalogueSearch
    {
        get => _catalogueSearch;
        set
        {
            if (!Set(ref _catalogueSearch, value ?? ""))
                return;
            var catalogue = PartsCatalogue.Shipped;
            CatalogueResults = _catalogueSearch.Trim().Length == 0
                ? Array.Empty<CatalogueRow>()
                : CatalogueKinds.SelectMany(k => catalogue.Search(k, _catalogueSearch)).DistinctBy(e => e.Id).Take(40)
                    .Select(e => new CatalogueRow(e, e.Title, catalogue.KeyValues(e), PartsCatalogue.CategoryTitle(e.Category))).ToList();
        }
    }

    public IReadOnlyList<CatalogueRow> CatalogueResults { get => _catalogueResults; private set => Set(ref _catalogueResults, value); }

    public ParameterCommand PickCatalogueCommand => _pickCatalogue ??= new ParameterCommand(row => { if (row is CatalogueRow chosen) PickCatalogue(chosen.Entry); });

    private ParameterCommand? _pickCatalogue;

    public ParameterCommand RequestCatalogueCommand => _requestCatalogue ??= new ParameterCommand(_ =>
        OpenUrl(PartsCatalogue.RequestUrl(_catalogueSearch, PartKind.Scope)));

    private ParameterCommand? _requestCatalogue;

    /// <summary>Opens a web page; the request form (CAT-008). Tests replace it.</summary>
    public Action<string> OpenUrl { get; set; } = url => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });

    /// <summary>What was taken from the catalogue so far, for the line under the search.</summary>
    public string? CataloguePicked
    {
        get
        {
            var parts = new[] { _pickedSmart is { } s ? $"{s.Title} (smart telescope)" : null, _pickedScope?.Title, _pickedCamera?.Title }.OfType<string>().ToList();
            return parts.Count == 0 ? null : "From the catalogue: " + string.Join(", ", parts) + ". Check the values below; a value you change is kept as yours.";
        }
    }

    public bool IsSmartTelescope => _pickedSmart is not null;

    public void PickCatalogue(CatalogueEntry entry)
    {
        var catalogue = PartsCatalogue.Shipped;
        string Value(string key) => catalogue.Value(entry, key) is { } v ? v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture) : "";
        void Camera(string name)
        {
            CameraName = name;
            SensorWidth = Value("sensorWidthMm");
            SensorHeight = Value("sensorHeightMm");
            PixelSize = Value("pixelSizeUm");
        }

        switch (entry.Category)
        {
            case "telescope":
                _pickedSmart = null;
                _pickedScope = entry;
                ScopeName = entry.Title;
                FocalLength = Value("focalLengthMm");
                break;
            case "reducer":
                Reducer = Value("factor");
                break;
            case "camera":
            case "sensor":
                _pickedSmart = null;
                _pickedCamera = entry;
                Camera(entry.Category == "sensor" ? CameraName : entry.Title);
                if (entry.Flag("cooled") is { } cooled)
                    Cooled = cooled;
                break;
            case "smartTelescope":
                _pickedSmart = entry;
                _pickedScope = _pickedCamera = null;
                ScopeName = entry.Title;
                FocalLength = Value("focalLengthMm");
                Reducer = "";
                Camera(entry.Title);
                Cooled = false;
                break;
        }

        foreach (var name in new[] { nameof(ScopeName), nameof(FocalLength), nameof(Reducer), nameof(CameraName), nameof(SensorWidth), nameof(SensorHeight), nameof(PixelSize), nameof(Cooled), nameof(CataloguePicked), nameof(IsSmartTelescope) })
            Raise(name);
        CatalogueSearch = "";
    }

    // ---- 4. online or offline ----------------------------------------------------------------------------------------------

    /// <summary>The one Online / Offline choice of sky pictures (#334).</summary>
    public const string SurveyOnline = "Online", SurveyOffline = "Offline";

    public IReadOnlyList<string> SurveyChoices { get; } = new[] { SurveyOnline, SurveyOffline };

    private bool _useForecast, _useSeeing, _useModels, _useNinaHere;
    private string _surveyChoice = SurveyOffline, _skyCache = "", _catalogue = "";

    public bool UseForecast { get => _useForecast; set => Set(ref _useForecast, value); }
    public bool UseSeeing { get => _useSeeing; set => Set(ref _useSeeing, value); }

    /// <summary>The other models from Open-Meteo, for their agreement with MET Norway only (#237).</summary>
    public bool UseModels { get => _useModels; set => Set(ref _useModels, value); }
    public string SurveyChoice { get => _surveyChoice; set => Set(ref _surveyChoice, value ?? SurveyOffline); }

    // ---- 5. sky pictures and the catalogue ---------------------------------------------------------------------------------

    public string NinaSkyCacheFolder { get => _skyCache; set { if (Set(ref _skyCache, value ?? "")) Raise(nameof(SkyCacheLine)); } }

    public string CatalogueFolder { get => _catalogue; set { if (Set(ref _catalogue, value ?? "")) Raise(nameof(CatalogueLine)); } }

    public StartupLineViewModel SkyCacheLine => new(StartupCheck.SkyCacheLine(NinaSkyCacheFolder));

    public StartupLineViewModel CatalogueLine => new(StartupCheck.CatalogueLine(CatalogueFolder));

    private string? CheckSky()
    {
        if (CatalogueLine.Line.State != StartupState.Ready)
            return "Star catalogue: " + CatalogueLine.Detail;
        return null;
    }

    // ---- 6. NINA -----------------------------------------------------------------------------------------------------------

    public bool UseNinaHere { get => _useNinaHere; set => Set(ref _useNinaHere, value); }

    // ---- 7. summary --------------------------------------------------------------------------------------------------------

    public IReadOnlyList<StartupLineViewModel> Summary { get => _summary; private set => Set(ref _summary, value); }

    private IReadOnlyList<StartupLineViewModel> BuildSummary()
    {
        var open = new Action<string>(tab => Finish(tab));
        StartupLine Set(string name, bool required, bool done, string detail) =>
            new(name, required, done ? StartupState.Ready : required ? StartupState.Missing : StartupState.Off, detail);

        var site = FirstStart.ReadSite(SiteEntry);
        var rig = FirstStart.ReadRig(RigEntry);
        var siteLine = !_siteSkipped && site.Site is { } s
            ? Set(StartupCheck.SiteName, true, true, $"{s.Name} (new): {s.LatitudeDeg:0.00}, {s.LongitudeDeg:0.00}, {s.ElevationM:0} m, {s.TimeZone}, flat horizon")
            : Set(StartupCheck.SiteName, true, _existingSites.Count > 0, _existingSites.Count > 0 ? $"Kept: {string.Join(", ", _existingSites)}" : "None");
        var rigLine = !_rigSkipped && rig.Rig is { } r
            ? Set(StartupCheck.RigName, true, true, $"{r.Name} (new): {r.Scope.FocalLengthMm * (r.Scope.ReducerFactor ?? 1):0} mm, {r.Camera.Name}, "
                + (r.Filters.Count == 0 ? "no filters" : string.Join(" ", r.Filters.Select(f => f.Name))))
            : Set(StartupCheck.RigName, true, _existingRigs.Count > 0, _existingRigs.Count > 0 ? $"Kept: {string.Join(", ", _existingRigs)}" : "None");
        var online = string.Join(", ", new[]
        {
            UseForecast ? "forecast on" : "forecast off", UseSeeing ? "seeing on" : "seeing off",
            UseForecast && UseModels ? "other models on" : "other models off", $"sky pictures {SurveyChoice.ToLowerInvariant()}",
        });
        return new[]
        {
            new StartupLineViewModel(Set(StartupCheck.DataFolderName, true, true, _dataFolder), "Basic", open),
            new StartupLineViewModel(siteLine, "Sites", open),
            new StartupLineViewModel(rigLine, "Rigs", open),
            new StartupLineViewModel(new StartupLine("Online or offline", false, StartupState.Ready, online), "Basic", open),
            new StartupLineViewModel(StartupCheck.SkyCacheLine(NinaSkyCacheFolder), "Basic", open),
            new StartupLineViewModel(CatalogueLine.Line, "Basic", open),
            new StartupLineViewModel(Set("NINA on this PC", false, UseNinaHere, UseNinaHere ? "localhost:1888, checked from the status bar" : "Not set up"), "Stations", open),
        };
    }

    /// <summary>Whether Finish can write a working profile: a Site and a Rig, new or already in the folder.</summary>
    public bool CanFinish => Summary.All(l => !l.Line.Blocks);

    /// <summary>
    /// Writes what the wizard holds: the data folder, its paths in paths.json, the app settings, the new Site and Rig (values the owner
    /// typed, written as the Settings editors write them), and NINA on this PC. Then raises <see cref="Finished"/>.
    /// </summary>
    public void Finish(string? settingsTab)
    {
        Summary = BuildSummary();
        if (!CanFinish)
        {
            Problem = "A Site and a Rig are needed: go back to their steps.";
            return;
        }

        try
        {
            Directory.CreateDirectory(_dataFolder);
            var site = _siteSkipped ? null : FirstStart.ReadSite(SiteEntry).Site;
            var rig = _rigSkipped ? null : FirstStart.ReadRig(RigEntry).Rig;
            if (site is not null)
                FirstStart.WriteSite(_dataFolder, site);
            if (rig is not null)
                FirstStart.WriteRig(_dataFolder, rig, _pickedScope, _pickedCamera, _pickedSmart);

            AppSettings.Load(_dataFolder).With(
                weatherOnStart: UseForecast, seeingOnStart: UseSeeing, modelsOnStart: UseModels,
                // As AppSettings.WithSkyOnline (#334): Online records the consent too, Offline only turns the servers off.
                surveyImages: SurveyChoice == SurveyOnline ? true : null, skyOffline: SurveyChoice == SurveyOffline,
                ninaSkyCacheFolder: NinaSkyCacheFolder.Trim(),
                defaultSite: site?.Name, defaultRig: rig?.Name);

            var catalogue = Path.GetFullPath(CatalogueFolder);
            var keepCatalogue = _givenCatalogue is null && catalogue == Path.GetFullPath(PlanService.DefaultCatalogue()) ? null : catalogue;
            if (!(LocalPaths.Load(_localFolder) with { DataFolder = _dataFolder, CatalogueFolder = keepCatalogue }).Save(_localFolder))
            {
                Problem = $"Could not write {Path.Combine(_localFolder, LocalPaths.FileName)}.";
                return;
            }

            if (UseNinaHere)
                SwitchOnNinaHere();
        }
        catch (Exception ex) when (ex is DataFileException or IOException or UnauthorizedAccessException)
        {
            Problem = ex.Message;
            return;
        }

        Finished?.Invoke(_dataFolder, settingsTab);
    }

    /// <summary>NINA on this PC (localhost:1888): the first-start entry, switched on and made the active station.</summary>
    private void SwitchOnNinaHere()
    {
        var stations = StationsFile.Load(_localFolder);
        var here = stations.Stations.FirstOrDefault(s => s.Kind == StationKind.Nina && s.Host is "localhost" or "127.0.0.1")
            ?? StationsFile.FirstStart.Stations[0];
        var list = stations.Stations.Contains(here) ? stations.Stations : stations.Stations.Append(here).ToList();
        StationsFile.Save(_localFolder, new StationSettings(list, here.Name, true));
    }
}
