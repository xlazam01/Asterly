using Avalonia.Styling;
using Planner.App.Theme;
using Planner.Core;
using Planner.Data;
using Planner.Engine;
using Planner.Export.Nina;

namespace Planner.App.ViewModels;

public sealed class StageViewModel
{
    public StageViewModel(string name, bool isAvailable, string? placeholder = null, string? displayName = null, bool isInRail = true,
        string? group = null, bool startsGroup = false)
    {
        IsInRail = isInRail;
        Group = group;
        GroupLabel = startsGroup ? group : null;
        Name = name;
        DisplayName = displayName ?? name;
        IsAvailable = isAvailable;
        Placeholder = placeholder;
    }

    public string Name { get; }

    /// <summary>What the rail shows: the name, marked when the stage is not built yet.</summary>
    public string Label => IsAvailable ? DisplayName : DisplayName + " (later)";

    /// <summary>What the owner calls the stage: the Conditions stage is Today.</summary>
    public string DisplayName { get; }

    /// <summary>False for a stage whose screen is not built yet; it stays on the rail so the flow is visible.</summary>
    public bool IsAvailable { get; }

    public string? Placeholder { get; }

    /// <summary>False for a stage that has no line in the rail: Frame is a tab of Pick now, and the stage stays only for the code that opens it.</summary>
    public bool IsInRail { get; }

    /// <summary>The rail's second level (ADR 0006): Targets and Projects sit under Pick, drawn indented.</summary>
    public string? Group { get; }

    /// <summary>The group's name, shown above the first page of the group only; it is a label, not a page of its own.</summary>
    public string? GroupLabel { get; }

    public Avalonia.Thickness Indent => Group is null ? default : new Avalonia.Thickness(12, 0, 0, 0);
}

/// <summary>A kind of sky darkness the owner can enter by hand.</summary>
public sealed record SkyDarknessChoice(SkyDarknessKind Kind, string Label);

/// <summary>
/// One filter of the Project card (#84): its hour goal and, once it has a goal, its progress hours, both as numbers. The card saves
/// every row at once with one Save; Reset puts a hand-set progress back to the file's at once (it is an action, like Archive).
/// </summary>
public sealed class ProjectFilterRowViewModel : ViewModelBase
{
    private decimal? _goal, _progress;
    private readonly decimal? _goalBase, _progressBase;

    public ProjectFilterRowViewModel(string filter, double? goal, ProjectProgressRow? progress, Func<string, Task>? reset, Action changed)
    {
        Filter = filter;
        _goal = _goalBase = goal is { } g ? (decimal)g : null;
        _progress = _progressBase = progress is { } p ? (decimal)p.Hours : null;
        ProgressText = progress?.Text;
        Done = progress?.Done ?? 0.0;
        IsOverridden = progress?.IsOverridden == true;
        ResetCommand = new AsyncRelayCommand(() => reset?.Invoke(Filter) ?? Task.CompletedTask);
        PropertyChanged += (_, e) => { if (e.PropertyName is nameof(Goal) or nameof(Progress)) changed(); };
    }

    public string Filter { get; }

    /// <summary>Hours wanted with this filter; empty or 0 is no goal.</summary>
    public decimal? Goal
    {
        get => _goal;
        set
        {
            if (Set(ref _goal, value))
                Raise(nameof(HasGoal));
        }
    }

    /// <summary>Hours captured so far; it can be set once the filter has a goal.</summary>
    public decimal? Progress { get => _progress; set => Set(ref _progress, value); }

    public bool HasGoal => _goal is > 0;

    /// <summary>What the progress is now and where it comes from, as the detail says it ("4 h of 10 h (manual)"); null before a goal is saved.</summary>
    public string? ProgressText { get; }

    /// <summary>The share of the goal done, drawn as the Projects page draws it (#288).</summary>
    public double Done { get; }

    public bool IsOverridden { get; }

    public AsyncRelayCommand ResetCommand { get; }

    public bool GoalChanged => _goal.GetValueOrDefault() != _goalBase.GetValueOrDefault();

    public bool ProgressChanged => HasGoal && _progress is not null && _progress != _progressBase;

    public bool IsChanged => GoalChanged || ProgressChanged;
}

/// <summary>An archived project on Projects (#392): the target it served and the Restore that brings it back as Planned.</summary>
public sealed class ArchivedProjectViewModel
{
    public ArchivedProjectViewModel(string target, Func<Task> restore)
    {
        Target = target;
        RestoreCommand = new AsyncRelayCommand(restore);
    }

    public string Target { get; }

    public AsyncRelayCommand RestoreCommand { get; }
}

/// <summary>A choice of where the flats go in the exported sequence.</summary>
public sealed record FlatsChoice(FlatsPlacement Placement, string Label);

/// <summary>What the export would produce for the selected target, or why it would be refused.</summary>
/// <summary>What the Export stage shows. The signal is 10 when the file can be written cleanly, 6 with warnings, 0 when something stops it.</summary>
public sealed record ExportPreview(IReadOnlyList<string> Summary, IReadOnlyList<string> Warnings, IReadOnlyList<string> Problems)
{
    // A refused export fills two segments in red, like a failed Preflight check, rather than an empty meter that says nothing (#86).
    public int SignalScore => Problems.Count > 0 ? 2 : Warnings.Count > 0 ? 6 : 10;

    public SignalLevel SignalLevel => Favourability.Level(SignalScore);

    public string SignalText => Problems.Count > 0 ? "Cannot export" : Warnings.Count > 0 ? $"Exports with {Warnings.Count} warning{(Warnings.Count == 1 ? "" : "s")}" : "Ready to export";

    /// <summary>The line the warnings fold into under the export row (#258), "2 warnings".</summary>
    public string WarningsHeader => $"{Warnings.Count} warning{(Warnings.Count == 1 ? "" : "s")}";
}

/// <summary>A panel that can be opened and closed on its own.</summary>
public sealed class PanelViewModel : ViewModelBase
{
    private readonly PanelStore _store;
    private readonly bool _defaultOpen;

    /// <summary>#380: the panel's open or closed state is kept per <paramref name="id"/> in the app settings.</summary>
    public PanelViewModel(string id, string title, PanelStore store, bool defaultOpen = true)
    {
        Id = id;
        Title = title;
        _store = store;
        _defaultOpen = defaultOpen;
    }

    public string Id { get; }

    public string Title { get; }

    public bool IsExpanded
    {
        get => _store.IsOpen(Id, _defaultOpen);
        set
        {
            if (value == IsExpanded)
                return;
            _store.SetOpen(Id, value);
            Raise();
        }
    }
}

/// <summary>
/// The state of the main window: what can be chosen, and the two screens the shared plan produces. It holds no planning
/// logic of its own; it asks <see cref="PlanService"/> and shows what the screen models say.
/// </summary>
public sealed class MainViewModel : ViewModelBase
{
    public const string NoRig = "(no rig)";

    private readonly PlanService _service;
    private readonly string _dataFolder;
    private readonly string? _catalogueFolder;
    private readonly Func<DateTimeOffset> _clock;
    private string? _templatePath;
    private readonly string? _localFolder;
    private readonly ICutoutSource? _cutouts;
    private CancellationTokenSource? _surveyCancel;
    private string? _surveyImagePath;
    private string _surveyStatus = "";
    private CutoutPlan? _surveyPlan;

    /// <summary>The plan the picture was fetched for; a mosaic being set (#303) is drawn on it without fetching again.</summary>
    private CutoutPlan? _surveyBase;

    /// <summary>The target the picture is of, for a picture fetched for a mosaic draft (#306).</summary>
    private Target? _surveyTarget;

    /// <summary>Waits out a draft being set before a picture that holds it is fetched (#306).</summary>
    private CancellationTokenSource? _draftCancel;

    /// <summary>True while the words above the picture are its caption, so they follow a draft (#306).</summary>
    private bool _statusShowsCaption;

    private bool _pictureLocked;

    private StageViewModel _selectedStage;
    private string? _selectedSite;
    private string? _selectedRig;
    private DateTimeOffset? _selectedDate;
    private bool _useWeather;
    private ConditionsScreen? _conditions;
    private PickScreen? _picks;
    private PickScreen? _allPicks;
    private PickRow? _selectedPick;
    private string? _errorMessage;
    private string _statusText = "";
    private bool _isBusy;
    private AppSettings _settings;
    private PlanResult? _result;

    /// <summary>The last plan made, for the startup screen's plan and forecast lines (#338); null before one or after a failed one.</summary>
    public PlanResult? LastPlan => _result;
    private bool _dateChosen;
    private FlatsPlacement? _userFlats;
    private bool _includeBackup = true;
    private ExportPreview? _exportPreview;
    private string? _exportStatus;
    private (ExportChoice Choice, ExportResult Result)? _lastExport;
    private SkyDarknessChoice _editKind;
    private decimal? _editValue;
    private IReadOnlyList<ProjectFilterRowViewModel> _projectFilters = Array.Empty<ProjectFilterRowViewModel>();
    private PreflightScreen? _preflight;

    public MainViewModel(
        PlanService service, string dataFolder, string? catalogueFolder, Func<DateTimeOffset> clock, string? templatePath = null,
        ICutoutSource? cutouts = null, StationsViewModel? stations = null, string? localFolder = null, IMapTileSource? mapTiles = null,
        SiteDeviceClients? devices = null, GitHubSignIn? signIn = null, IStationSender? sender = null, RegionPackStore? regionPacks = null,
        HttpClient? regionPackHttp = null, TimeSpan? regionPackDelay = null, ISatelliteSource? satellite = null)
    {
        Stations = stations;
        Send = new SendViewModel(async station => stations is null ? null : await stations.PasswordOfAsync(station), sender ?? new StationSender(new HttpClient()));
        SendCommand = new AsyncRelayCommand(SendAsync);
        if (stations is not null)
            stations.Changed += () =>
            {
                Raise(nameof(StationBarText));
                Raise(nameof(StationBarWords));
                Raise(nameof(StationBarTip));
                RaiseExportStations();
                UpdatePreflight();
                UpdateExportReadiness();
                // The format follows the station's type: a change of type is a new export (STN-004).
                if (ExportStation?.Kind != _exportKind)
                {
                    _exportKind = ExportStation?.Kind;
                    RefreshExport();
                }
            };
        _templatePath = templatePath;
        _localFolder = localFolder;
        _cutouts = cutouts;
        _service = service;
        _dataFolder = DataFolder.Resolve(dataFolder);
        _catalogueFolder = catalogueFolder;
        _clock = clock;
        _settings = AppSettings.Load(_dataFolder);
        Cards = new PanelStore(_settings, (open, levels) => _settings = _settings.WithPanels(open, levels));
        CardSettings = new CardSettingsViewModel(Cards);
        DetailPanel = new PanelViewModel("pick.detail", "Detail", Cards);
        TimelinePanel = new PanelViewModel("pick.timeline", "Timeline", Cards);
        ProPanel = new PanelViewModel("pick.pro", "Pro detail", Cards);
        // #326: region packs live in Asterly's own folder; without a store and a client (a test that does not set them up) none is
        // listed or downloaded.
        RegionPacks = new RegionPacksViewModel(regionPacks ?? new RegionPackStore(Path.Combine(Path.GetTempPath(), "asterly-no-region-packs")),
            regionPacks is null ? null : regionPackHttp, RegionPackDownload.UserAgent, () => IsSkyOnline, () => Survey,
            () => _ = RefreshSurveyAsync(), regionPackDelay);
        Season = new SeasonPanelViewModel(_dataFolder, clock, OpenFolder);
        // #259: each project card carries its own year, so the cards are remade when the year arrives.
        Season.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SeasonPanelViewModel.ProjectLines))
                RebuildProjects();
        };
        // #380: Pro mode gives only the first start's choice; once the owner opens or closes Season it stays as left.
        if (!_settings.Panels.ContainsKey(SeasonPanelId))
            Cards.SetOpen(SeasonPanelId, _settings.ProMode);
        Season.IsExpanded = Cards.IsOpen(SeasonPanelId);
        Cards.Changed += id =>
        {
            if (id == SeasonPanelId)
                Season.IsExpanded = Cards.IsOpen(SeasonPanelId);
            if (id is ProPanelId or PanelStore.AllCards)
                Raise(nameof(ShowProPanel));
        };
        Season.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SeasonPanelViewModel.IsExpanded))
                Cards.SetOpen(SeasonPanelId, Season.IsExpanded);
        };

        Stages = new[]
        {
            new StageViewModel("Conditions", true, displayName: "Today"),
            new StageViewModel("Pick", true, displayName: "Targets", group: "Pick", startsGroup: true),
            new StageViewModel("Frame", true, isInRail: false),
            new StageViewModel("Preflight", true),
            new StageViewModel("Export", true),
            new StageViewModel("Projects", true, group: "Pick"),
            new StageViewModel("Weather", true, group: "Today"),
            new StageViewModel("Sky", true, displayName: "Sky and Moon", group: "Today"),
            new StageViewModel("Site", true, group: "Today"),
        };
        // The rail in its order (ADR 0006): Today and its pages, Pick's two pages, then Preflight and Export. Stages keeps its order for the
        // code. The Week page went in #130: it repeated Today's week strip.
        Rail = new[] { Stages[0], Stages[6], Stages[7], Stages[8], Stages[1], Stages[5], Stages[2], Stages[3], Stages[4] };
        // The stage and tab of the last run (#69); a name that is no longer a page of the rail means Today and Situation.
        _selectedStage = Rail.FirstOrDefault(s => s.IsInRail && s.IsAvailable && s.Name == _settings.LastStage) ?? Stages[0];
        _pickTab = PickTabs.Contains(_settings.LastPickTab) ? _settings.LastPickTab! : PickTabs[0];

        Sites =DataLists.Names(_dataFolder, "sites");
        var rigs = DataLists.Names(_dataFolder, "rigs");
        _rigChoices = new[] { NoRig }.Concat(rigs).ToList();
        _selectedSite = _settings.DefaultSite is { } defaultSite && Sites.Contains(defaultSite) ? defaultSite : Sites.FirstOrDefault();
        _selectedDate = TonightFor(_selectedSite);
        _selectedRig = _settings.DefaultRig is { } defaultRig && rigs.Contains(defaultRig) ? defaultRig : rigs.FirstOrDefault() ?? NoRig;
        // The labelled NINA templates and the Rig's default among them (#139).
        try
        {
            _templates = NinaTemplateList.Load(_dataFolder);
        }
        catch (DataFileException ex)
        {
            _templateListProblem = ex.Message;
        }
        _exportTemplate = NinaTemplateList.DefaultFor(_templates, _selectedRig)?.Label ?? SettingsTemplateChoice;
        _useWeather = _settings.WeatherOnStart;
        _useSeeing = _settings.SeeingOnStart;
        _useModels = _settings.ModelsOnStart;
        // A thresholds file that cannot be read is reported by the plan; the Expert page then starts from the defaults.
        Thresholds thresholds;
        try
        {
            thresholds = ThresholdsFile.Load(_dataFolder);
        }
        catch (DataFileException)
        {
            thresholds = Thresholds.Default;
        }

        var rigEditor = new RigEditorViewModel(_dataFolder, OnRigSaved, () => Stations?.Filters, _selectedRig is null or NoRig ? null : _selectedRig);
        var partsEditor = new PartsViewModel(_dataFolder, rigEditor.RefreshParts);
        Settings = new SettingsViewModel(
            () => _settings, UpdateSettings, Sites, rigs, dataFolder, catalogueFolder, templatePath, localFolder, () => IsSettingsOpen = false,
            thresholds, ApplyThresholds, rigEditor,
            new SiteEditorViewModel(_dataFolder, OnSiteSaved, clock, _selectedSite, devices?.Credentials), partsEditor)
        {
            Stations = stations, Planner = this, ApplyTemplate = UseTemplate,
            NinaTemplates = new NinaTemplatesViewModel(_dataFolder, rigs, ReloadTemplates),
            Credentials = devices is null ? null : new CredentialsViewModel(devices.Credentials, dataFolder, stations, devices),
        };
        rigEditor.IsDefaultRig = Settings.IsDefaultRig;
        Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.HasChanges))
                Raise(nameof(HasUnsavedSettings));
        };
        rigEditor.Renamed = OnRigRenamed;
        if (signIn is not null)
        {
            Sync = new SyncViewModel(_dataFolder, signIn, () => _settings.Sync, account => UpdateSettings(s => s.WithSync(account)),
                Environment.MachineName, clock)
            {
                // Beside the other files of this machine (%LOCALAPPDATA%\Asterly), never in the data folder.
                BackupFolder = localFolder is null ? null : Path.Combine(localFolder, "backups"),
            };
            Settings.Sync = Sync;
            if (Settings.Credentials is { } credentials)
                credentials.AlsoExpected = () => _settings.Sync is { } account ? new[] { GitHubSignIn.KeyOf(account.Login) } : Array.Empty<string>();
            Sync.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(SyncViewModel.ShowMark) or nameof(SyncViewModel.MarkLevel) or nameof(SyncViewModel.MarkWord))
                    Raise(e.PropertyName switch
                    {
                        nameof(SyncViewModel.ShowMark) => nameof(ShowSyncMark),
                        nameof(SyncViewModel.MarkLevel) => nameof(SyncMarkLevel),
                        _ => nameof(SyncMarkWord),
                    });
            };
            // Files another machine changed are read again, like after Refresh (SYNC-007).
            Sync.Received += files =>
            {
                // An editor holding unsaved edits of a changed file asks on Save which version to keep (SYNC-025).
                Settings.RigEditor.FilesReceived(files, Sync.LastChange);
                Settings.SiteEditor.FilesReceived(files, Sync.LastChange);
                RefreshCommand!.Execute(null);
            };
        }
        PreviousNightCommand = new AsyncRelayCommand(() => ShiftNightAsync(-1));
        NextNightCommand = new AsyncRelayCommand(() => ShiftNightAsync(1));
        TonightCommand = new AsyncRelayCommand(GoToTonightAsync);
        ZoomCommand = new ParameterCommand(how => Zoom(how?.ToString()));
        OpenSettingsCommand = new ParameterCommand(_ => IsSettingsOpen = !IsSettingsOpen);
        CloseSettingsCommand = Settings.CloseCommand;
        Today = new TodayPagesViewModel(() =>
        {
            Settings.SelectedTab = "Sites";
            IsSettingsOpen = true;
        }, () => _settings.RecentTargets, site => StellariumLandscapes.Find(_dataFolder, site), () => Sites, LoadOtherSite, mapTiles, devices, () => IsSkyOnline);
        // Asterly may open on the Site page (the last page used): its devices and its map start then, not only when the page is chosen.
        Today.Devices.Active = ShowSite;
        Today.MapActive = ShowSite;
        // #457: the satellite loop and the cloud check behind the "Sky now" signal, both on Today.
        // It is weather data, so it follows the MET Norway switch, not Sky pictures (owner, 2026-11-28).
        Satellite = new SatelliteViewModel(satellite, () => UseWeather, clock);
        Satellite.CheckChanged += () =>
        {
            if (_result is not null)
                Signals = SignalsWithSky(Tonight.Scores(_result, _selectedPick));
        };
        Satellite.LoopActive = ShowConditions;
        Satellite.SpotActive = ShowConditions;
        if (mapTiles is not null)
            Settings.SiteEditor.ReloadMap = name => ReloadMapAsync(name, mapTiles);

        SkyDarknessChoices = new[]
        {
            new SkyDarknessChoice(SkyDarknessKind.MeasuredSqm, "Measured SQM"),
            new SkyDarknessChoice(SkyDarknessKind.ModelledSqm, "Modelled SQM"),
            new SkyDarknessChoice(SkyDarknessKind.ManualBortle, "Bortle class"),
        };
        _editKind = SkyDarknessChoices[2];

        FlatsChoices = new[]
        {
            new FlatsChoice(FlatsPlacement.StartOfNight, "Flats at the start of the night"),
            new FlatsChoice(FlatsPlacement.AfterCapture, "Flats after capture"),
            new FlatsChoice(FlatsPlacement.None, "No flats"),
        };
        ExportCommand = new AsyncRelayCommand(ExportAsync);
        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
        SelectStageCommand = new ParameterCommand(number =>
        {
            // Ctrl+1 to Ctrl+9: the rail's lines in order, Today, Weather, Sky and Moon, Week, Site, Targets, Projects, Preflight, Export (Frame is a tab of the detail).
            var inRail = Rail.Where(s => s.IsInRail).ToList();
            if (int.TryParse(number?.ToString(), out var n) && n >= 1 && n <= inRail.Count)
                SelectedStage = inRail[n - 1];
        });
        SetSkyDarknessCommand = new AsyncRelayCommand(SetSkyDarknessAsync);
        StartProjectCommand = new AsyncRelayCommand(StartProjectAsync);
        ToggleFavouriteCommand = new AsyncRelayCommand(ToggleFavouriteAsync);
        SaveProjectCommand = new AsyncRelayCommand(SaveProjectAsync);
        RevertProjectCommand = new ParameterCommand(_ => RebuildProjectCard());
        ArchiveCommand = new AsyncRelayCommand(ArchiveAsync);
        ExistingFrames = new ExistingFramesViewModel(
            () => new ProjectScan(_dataFolder, PlanService.Catalogue(_catalogueFolder, out _, out _)),
            () => _selectedRig is null or NoRig ? null : _selectedRig,
            async () => { RememberSelected(); await RefreshAsync(); RebuildProjectCard(); });
        SaveFramingCommand = new AsyncRelayCommand(SaveFramingEditsAsync);
        FramePlacement = new FramePlacementViewModel(SaveFramePlacementAsync, ResetFramePlacementAsync);
        FramePlacement.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(FramePlacementViewModel.IsChanged) or nameof(FramePlacementViewModel.IsAvailable))
                RaiseFramingEdits();
        };
        ResetMosaicCommand = new AsyncRelayCommand(ResetMosaicAsync);
        MosaicSettings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MosaicSettingsViewModel.IsChanged) or nameof(MosaicSettingsViewModel.IsAvailable))
                RaiseFramingEdits();
            if (e.PropertyName == nameof(MosaicSettingsViewModel.DraftPlan))
                ShowDraft();
        };
        MovePictureCommand = new ParameterCommand(
            p => { if (p is FramePoint point) MovePicture(point); },
            _ => !_pictureLocked && (ShowPlacementForm || ShowMosaicForm && _surveyBase?.Request is not null));
        ResetSkyDarknessCommand = new AsyncRelayCommand(ResetSkyDarknessAsync);
    }

    /// <summary>The Settings page: Basic (and Expert) settings with their defaults and sources.</summary>
    public SettingsViewModel Settings { get; }

    /// <summary>#447: the updater, set by the app before the window opens; its question lies over the page. Null in tests.</summary>
    public UpdaterViewModel? Updater
    {
        get => _updater;
        set
        {
            _updater = value;
            Settings.Updater = value;
            Raise();
        }
    }

    private UpdaterViewModel? _updater;

    /// <summary>#447: the app settings as they are now, for the updater.</summary>
    public AppSettings CurrentSettings => _settings;

    /// <summary>#447: applies a change to the app settings (the updater's choices).</summary>
    public void ChangeSettings(Func<AppSettings, AppSettings> change) => UpdateSettings(change);

    /// <summary>
    /// #447: why the update's restart must wait, or null. A running night is not cut short: unsaved framing, a sequence being sent to
    /// the station, or data sync at work.
    /// </summary>
    public string? UpdateHoldReason() =>
        FramingChanged ? "the framing has unsaved changes; save or undo them first"
        : Send.Phase is SendPhase.Checking or SendPhase.Sending ? "a sequence is being sent to the station"
        : Sync?.IsBusy == true ? "data sync is running"
        : null;

    /// <summary>Placing and turning the selected target's single frame on its picture (#58).</summary>
    public FramePlacementViewModel FramePlacement { get; }

    /// <summary>Setting the selected project's mosaic by hand: panels, overlap and angle (#303).</summary>
    public MosaicSettingsViewModel MosaicSettings { get; } = new();

    /// <summary>Back to the computed mosaic (#303).</summary>
    public AsyncRelayCommand ResetMosaicCommand { get; }

    /// <summary>Moves the single frame or the whole mosaic to a point of the picture (#58, #306): what dragging on it does.</summary>
    public ParameterCommand MovePictureCommand { get; }

    /// <summary>While ticked, a click or a drag on the picture moves nothing (#306); the fields still do. Not remembered.</summary>
    public bool PictureLocked { get => _pictureLocked; set => Set(ref _pictureLocked, value); }

    /// <summary>The Lock box shows where there is something to drag.</summary>
    public bool ShowPictureLock => ShowPlacementForm || ShowMosaicForm;

    /// <summary>How long the mosaic fields must rest before a picture that holds the draft is fetched (#306).</summary>
    public TimeSpan DraftPictureDelay { get; set; } = TimeSpan.FromMilliseconds(700);

    private void MovePicture(FramePoint point)
    {
        if (ShowPlacementForm)
            FramePlacement.MoveTo(point);
        else if (ShowMosaicForm && _surveyBase?.Request is { } request)
        {
            var (ra, dec) = CutoutPlan.SkyAt(request, point);
            MosaicSettings.MoveTo(ra, dec);
        }
    }

    /// <summary>
    /// #303, #306: the draft's panels drawn at once on the picture already there, with a caption that follows the fields. A draft
    /// that runs off that picture gets a new one that holds it, once the fields have rested.
    /// </summary>
    private void ShowDraft()
    {
        _draftCancel?.Cancel();
        _draftCancel = null;
        if (_surveyBase is not { Request: { } request } basePlan)
            return;

        var draft = MosaicSettings.DraftPlan;
        var shown = draft is null ? basePlan : basePlan with { Frames = CutoutPlan.Outlines(draft, request), Caption = CutoutPlan.MosaicCaption(draft, Survey) };
        SurveyPlan = shown;
        if (_statusShowsCaption)
            SurveyStatus = shown.Caption;
        if (draft is not null && _surveyTarget is { } target && !CutoutPlan.Holds(shown.Frames))
        {
            var cancel = _draftCancel = new CancellationTokenSource();
            SurveyTask = PictureForDraftAsync(draft, target, cancel);
        }
    }

    private async Task PictureForDraftAsync(MosaicPlan draft, Target target, CancellationTokenSource cancel)
    {
        try
        {
            await Task.Delay(DraftPictureDelay, cancel.Token);
            var plan = CutoutPlan.ForMosaic(draft, target, Survey);
            string? path = null, problem = null;
            PictureStatus? picture = null;
            var credit = SurveyCredit;
            if (WantsPicture && _cutouts is not null && plan.OutOfSurvey is null)
            {
                SurveyLoading = true;
                try
                {
                    var fetched = await FetchPictureAsync(_cutouts, plan.Request!, cancel);
                    (path, problem, credit, picture) = (fetched.Path, fetched.Problem, fetched.Credit ?? Survey.Credit, fetched.Status);
                }
                finally
                {
                    if (!cancel.IsCancellationRequested)
                        SurveyLoading = false;
                }
            }

            if (cancel.IsCancellationRequested)
                return;

            _surveyBase = plan;
            SurveyCredit = credit;
            SurveyImagePath = path;
            SurveyPlan = plan;
            if (picture is not null)
                SurveyPicture = picture;
            if (_statusShowsCaption || problem is not null)
            {
                SurveyStatus = problem ?? plan.Caption;
                _statusShowsCaption = problem is null;
            }
        }
        catch (OperationCanceledException)
        {
            // The fields moved again, or another target was chosen; that one decides the picture.
        }
    }

    private bool _isSettingsOpen;

    /// <summary>Settings holds changes that are not saved yet (#395): the gear shows a dot on every page, since Back leaves them kept, not saved.</summary>
    public bool HasUnsavedSettings => Settings.HasChanges;

    /// <summary>The Settings page is showing in place of the stage.</summary>
    public bool IsSettingsOpen
    {
        get => _isSettingsOpen;
        set
        {
            if (!Set(ref _isSettingsOpen, value))
                return;

            if (!value)
                Settings.ForgetPreviousThresholds();    // Restore previous is for the page just used (#74)
            else
                Settings.ShowRailChoices(_selectedSite, _selectedRig is null or NoRig ? null : _selectedRig);   // #391

            Raise(nameof(HeaderTitle));
            Raise(nameof(ShowConditions));
            RaiseTodayPages();
            Raise(nameof(ShowList));
            Raise(nameof(ShowPlaceholder));
            Raise(nameof(StageSelection));
        }
    }

    /// <summary>Writes the owner's thresholds and plans again with them; returns the reason when they could not be saved.</summary>
    private string? ApplyThresholds(Thresholds thresholds)
    {
        try
        {
            ThresholdsFile.Save(_dataFolder, thresholds);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }

        RefreshCommand.Execute(null);
        return null;
    }

    /// <summary>Said on Today while any threshold differs from the default, because recommendations then differ from the standard rules.</summary>
    public string? CustomThresholdsNote => _result is { Limits.IsDefault: false } ? "Custom thresholds in use (Settings, Expert)." : null;

    public AsyncRelayCommand PreviousNightCommand { get; }

    public AsyncRelayCommand NextNightCommand { get; }

    public AsyncRelayCommand TonightCommand { get; }

    private Task ShiftNightAsync(int days) =>
        _selectedDate is { } date ? PlanNightAsync(DateOnly.FromDateTime(date.Date).AddDays(days)) : Task.CompletedTask;

    private Task GoToTonightAsync() =>
        TonightFor(_selectedSite) is { } tonight ? PlanNightAsync(DateOnly.FromDateTime(tonight.Date)) : Task.CompletedTask;

    /// <summary>Where the window was at the end of the last run (#69), or null for the default size and place.</summary>
    public WindowPlacement? SavedWindow => _settings.Window;

    /// <summary>Keeps the window's place and the stage and tab showing, for the next start; called when the window closes (#69).</summary>
    public void RememberPlace(WindowPlacement? window) => _settings = _settings.WithPlace(window, _selectedStage.Name, _pickTab);

    /// <summary>How large the interface is drawn (Ctrl+Plus, Ctrl+Minus and Ctrl+0 change it; Settings has the choice too).</summary>
    public double UiScale => _settings.UiScale;

    /// <summary>
    /// The window may not be made smaller than the layout needs at the chosen size (1100 x 680 at 100 %; 680 since the station row
    /// sits under the name, owner 2026-11-16, so the whole rail still fits).
    /// </summary>
    public double MinWindowWidth => 1100 * UiScale;

    public double MinWindowHeight => 680 * UiScale;

    public ParameterCommand ZoomCommand { get; }

    private void Zoom(string? how)
    {
        var scales = AppSettings.UiScales;
        var index = scales.ToList().IndexOf(_settings.UiScale);
        var next = how switch
        {
            "in" => scales[Math.Min(scales.Count - 1, index + 1)],
            "out" => scales[Math.Max(0, index - 1)],
            _ => 1.0,
        };
        UpdateSettings(s => s.With(uiScale: next));
    }

    public ParameterCommand OpenSettingsCommand { get; }

    /// <summary>The status bar's station button: Settings, at the Stations section (#95).</summary>
    public ParameterCommand OpenStationsSettingsCommand => _openStations ??= new ParameterCommand(_ =>
    {
        Settings.SelectedTab = "Stations";
        IsSettingsOpen = true;
    });

    private ParameterCommand? _openStations;

    /// <summary>Data sync (docs/data-sync.md); null when the app was started without it.</summary>
    public SyncViewModel? Sync { get; }

    /// <summary>The rail's sync mark: hidden until sync is set up (SYNC-022).</summary>
    public bool ShowSyncMark => Sync?.ShowMark ?? false;

    public SignalLevel? SyncMarkLevel => Sync?.MarkLevel;

    public string SyncMarkWord => Sync is null ? "" : $"Data sync: {Sync.MarkWord.ToLowerInvariant()}";

    /// <summary>The sync mark: Settings, at the Sync tab.</summary>
    public ParameterCommand OpenSyncSettingsCommand => _openSync ??= new ParameterCommand(_ =>
    {
        Settings.SelectedTab = "Sync";
        IsSettingsOpen = true;
    });

    private ParameterCommand? _openSync;

    /// <summary>Opens a web page in the default browser; tests replace it.</summary>
    public Action<string> OpenUrl { get; set; } = url => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });

    /// <summary>The cup beside the gear (#428): the Ko-fi page, as the link in Settings, About. Donations only (docs/adr/0012).</summary>
    public ParameterCommand OpenSupportCommand => _openSupport ??= new ParameterCommand(_ => OpenUrl(About.SupportLink.AbsoluteUri));

    private ParameterCommand? _openSupport;

    public ParameterCommand CloseSettingsCommand { get; }

    public bool ShowConditions => IsConditionsStage && !IsSettingsOpen;

    /// <summary>The year of each project and favourite (#111): above the list on Pick, Projects, and in the detail of one of them.</summary>
    public SeasonPanelViewModel Season { get; }

    /// <summary>The sub-pages of Today (#109): Weather, Sky and Moon, and Site; Week shows <see cref="WeekNights"/>.</summary>
    public TodayPagesViewModel Today { get; }

    /// <summary>The satellite loop and the forecast check (#457).</summary>
    public SatelliteViewModel Satellite { get; }

    /// <summary>Today's signals with the satellite's "Sky now" last, when the check is fresh and the plan is tonight (display only).</summary>
    private IReadOnlyList<TrafficScore> SignalsWithSky(IReadOnlyList<TrafficScore> signals) =>
        Satellite.Signal(_result) is { } sky ? signals.Append(sky).ToList() : signals;

    public bool ShowWeather => _selectedStage.Name == "Weather" && !IsSettingsOpen;

    public bool ShowSky => _selectedStage.Name == "Sky" && !IsSettingsOpen;


    public bool ShowSite => _selectedStage.Name == "Site" && !IsSettingsOpen;

    /// <summary>The right panel: Today's favourability and night, or the Site panel on Site (owner, 2026-11-01).</summary>
    public bool ShowRightPanel => ShowConditions;

    private void RaiseTodayPages()
    {
        Raise(nameof(ShowWeather));
        Raise(nameof(ShowSky));
        Raise(nameof(ShowSite));
        Raise(nameof(ShowRightPanel));
        Today.Devices.Active = ShowSite;
        Today.MapActive = ShowSite;
        Satellite.LoopActive = ShowConditions;
        Satellite.SpotActive = ShowConditions;
    }

    /// <summary>
    /// Settings › Sites' Reload map (#218): the Site's tiles already kept are asked again with conditional requests, one at a time;
    /// Offline asks nothing. The Site page then draws from the cache again.
    /// </summary>
    private async Task<string> ReloadMapAsync(string name, IMapTileSource tiles)
    {
        if (!IsSkyOnline)
            return "Offline: the map was not reloaded. Choose Online or Cached under Sky pictures to reload it.";
        if (LoadOtherSite(name) is not { } site)
            return $"The Site {name} could not be read; the map was not reloaded.";

        var (asked, problem) = await SiteMapLoad.ReloadAsync(site, tiles);
        Today.RefreshMap();
        return problem is not null ? $"The map was not reloaded: {problem}"
            : asked == 0 ? "No map is kept for this Site yet; it loads when the Site page shows it online."
            : $"The map was reloaded: {asked} tiles asked from OpenStreetMap.";
    }

    public bool ShowList => IsListStage && !IsSettingsOpen;

    public bool ShowPlaceholder => IsPlaceholderStage && !IsSettingsOpen;

    /// <summary>Applies a change to the saved settings and tells every view that depends on one.</summary>
    private void UpdateSettings(Func<AppSettings, AppSettings> change)
    {
        var before = _settings;
        _settings = change(before);
        Raise(nameof(ThemeVariant));
        Raise(nameof(SidebarThemeVariant));
        Raise(nameof(BodyFontWeight));
        Raise(nameof(UiScale));
        Raise(nameof(MinWindowWidth));
        Raise(nameof(MinWindowHeight));
        if (_settings.Look != before.Look)
        {
            Raise(nameof(Look));
            Settings.SyncLook();
        }
        if (_settings.UiScale != before.UiScale)
            Settings.SyncScale();                     // only a changed size, so a size waiting for Save is not overwritten (#129)
        if (_settings.PickListLength != before.PickListLength && _result is not null)
        {
            _allPicks = PickScreen.From(_result, _settings.PickListLength);
            ApplyModeFilter();
        }

        if (_settings.RecentLimit != before.RecentLimit)
            RebuildSidebar();

        // The forecast sources live in Settings only: a switch there is in use at once, and plans again (#96).
        if (_settings.WeatherOnStart != before.WeatherOnStart)
            UseWeather = _settings.WeatherOnStart;
        if (_settings.SeeingOnStart != before.SeeingOnStart)
            UseSeeing = _settings.SeeingOnStart;
        if (_settings.ModelsOnStart != before.ModelsOnStart)
            UseModels = _settings.ModelsOnStart;
        // #334: Online / Cached / Offline chosen in Settings is in use at once, as on the picture toolbar.
        if (_settings.SkyMode != before.SkyMode)
            RaiseSkyMode();
        if (_settings.SkySurvey != before.SkySurvey)
            RaiseSurvey();
        else if (_settings.HipsFolder != before.HipsFolder || _settings.NinaSkyCacheFolder != before.NinaSkyCacheFolder)
            _ = RefreshSurveyAsync();
    }

    public IReadOnlyList<SkyDarknessChoice> SkyDarknessChoices { get; }

    /// <summary>The sky darkness the owner is typing; starts from the value in use.</summary>
    public SkyDarknessChoice EditKind { get => _editKind; set { if (Set(ref _editKind, value)) Settings?.RaiseChanges(); } }

    public decimal? EditValue { get => _editValue; set { if (Set(ref _editValue, value)) Settings?.RaiseChanges(); } }

    /// <summary>The sky darkness typed on Settings, Sites differs from the one in use: a change for the page's Save bar (#129).</summary>
    public bool SkyDarknessPending => _skyBase is { } clean && (clean.Kind != _editKind.Kind || clean.Value != _editValue);

    /// <summary>What the editor showed after the last plan: the sky darkness in use, or the editor's start values without one.</summary>
    private (SkyDarknessKind Kind, decimal? Value)? _skyBase;

    private void MarkSkyDarknessClean()
    {
        _skyBase = (_editKind.Kind, _editValue);
        Settings?.RaiseChanges();
    }

    /// <summary>Puts the editor back to what it showed after the last plan.</summary>
    public void RevertSkyDarkness()
    {
        if (_skyBase is not { } clean)
            return;
        EditKind = SkyDarknessChoices.First(k => k.Kind == clean.Kind);
        EditValue = clean.Value;
    }

    public AsyncRelayCommand SetSkyDarknessCommand { get; }

    public AsyncRelayCommand ResetSkyDarknessCommand { get; }

    /// <summary>The filters of the Project card (#84): the Rig's filters, then any goal filter the Rig lacks, each with goal and progress.</summary>
    public IReadOnlyList<ProjectFilterRowViewModel> ProjectFilters { get => _projectFilters; private set => Set(ref _projectFilters, value); }

    /// <summary>The Rig's filters with an hour goal each, for a project about to be started (#84).</summary>
    public IReadOnlyList<ProjectFilterRowViewModel> StartRows
    {
        get => _startRows;
        private set
        {
            if (Set(ref _startRows, value))
                Raise(nameof(HasStartRows));
        }
    }

    public bool HasStartRows => _startRows.Count > 0;

    private IReadOnlyList<ProjectFilterRowViewModel> _startRows = Array.Empty<ProjectFilterRowViewModel>();

    public string? ProjectName => _selectedPick?.Project?.Name;

    public IReadOnlyList<StageViewModel> Stages { get; }

    /// <summary>The stages in the rail's order, with Pick's two pages together (ADR 0006).</summary>
    public IReadOnlyList<StageViewModel> Rail { get; }

    public IReadOnlyList<string> Sites { get => _sites; private set { if (Set(ref _sites, value)) RaiseFirstRun(); } }

    private IReadOnlyList<string> _sites = Array.Empty<string>();

    /// <summary>
    /// What a first run lacks (#70): no Site file, or no Rig. Today shows it in place of an empty page, with the way to add each; it is
    /// gone as soon as both exist.
    /// </summary>
    public bool NeedsSite => Sites.Count == 0;

    public bool NeedsRig => RigChoices.All(r => r == NoRig);

    public bool ShowFirstRun => NeedsSite || NeedsRig;

    public string SitesFolder => Path.Combine(_dataFolder, "sites");

    public string FirstRunTitle => (NeedsSite, NeedsRig) switch
    {
        (true, true) => "Add a Site and a Rig to start planning",
        (true, false) => "Add a Site to start planning",
        _ => "Add a Rig for framing, Preflight and Export",
    };

    public string NeedsSiteText =>
        $"Site: none yet. A Site is a file in {SitesFolder} with its coordinates, elevation and time zone, in the format of data-samples/sites. "
        + "Asterly looks for it again on Refresh.";

    public string NeedsRigText => "Rig: none yet. Without one Asterly plans on the sky alone: no field of view, framing, Preflight or Export.";

    /// <summary>Opens the sites folder of the data folder in Explorer (made if missing), so a Site file can be put there.</summary>
    public ParameterCommand OpenSitesFolderCommand => _openSitesFolder ??= new ParameterCommand(_ => OpenFolder(SitesFolder));

    private ParameterCommand? _openSitesFolder;

    /// <summary>Settings at the Rigs tab, where a Rig is made.</summary>
    public ParameterCommand OpenRigSettingsCommand => _openRigSettings ??= new ParameterCommand(_ =>
    {
        Settings.SelectedTab = "Rigs";
        IsSettingsOpen = true;
    });

    private ParameterCommand? _openRigSettings;

    private void RaiseFirstRun()
    {
        Raise(nameof(NeedsSite));
        Raise(nameof(NeedsRig));
        Raise(nameof(ShowFirstRun));
        Raise(nameof(FirstRunTitle));
    }

    public IReadOnlyList<string> RigChoices { get => _rigChoices; private set { if (Set(ref _rigChoices, value)) RaiseFirstRun(); } }

    private IReadOnlyList<string> _rigChoices = Array.Empty<string>();

    /// <summary>A Rig was saved in the editor: the choice of Rigs lists it, and the plan is made again when it is the one in use.</summary>
    private void OnRigSaved(string name)
    {
        var names = DataLists.Names(_dataFolder, "rigs");
        RigChoices = new[] { NoRig }.Concat(names).ToList();
        Settings.SetRigs(names);
        Settings.Parts.Refresh();   // the "used by" line of a part
        // The first Rig made is the one in use (#70): planning without a Rig was only for want of one.
        var planning = RigChangePlanning;
        if (_selectedRig is null or NoRig && names.Count == 1)
            SelectedRig = name;
        if (_selectedRig == name && ReferenceEquals(planning, RigChangePlanning))   // a new choice plans by itself (#335)
            RefreshCommand.Execute(null);
    }

    /// <summary>A Rig was renamed in the editor (#330): the default Rig and the Rig in use follow it, and the lists show the new name.</summary>
    private void OnRigRenamed(string old, string name)
    {
        var wasSelected = _selectedRig == old;
        if (_settings.DefaultRig == old)
            UpdateSettings(s => s.With(defaultRig: name));
        Settings.RigRenamed(old, name);
        OnRigSaved(name);
        if (wasSelected)
            SelectedRig = name;
    }

    /// <summary>A Site was saved in the editor (#145): the Site choices list it, and the plan is made again when it is the one in use.</summary>
    private void OnSiteSaved(string name)
    {
        var names = DataLists.Names(_dataFolder, "sites");
        var current = _selectedSite;
        Sites = names;
        Settings.SetSites(names);
        // A new list in the Site dropdown may clear its selection; the Site in use stays the same.
        if (current is not null && _selectedSite != current)
            SelectedSite = current;
        if (string.IsNullOrEmpty(_selectedSite))
            SelectedSite = name;
        if (_selectedSite == name)
            RefreshCommand.Execute(null);
    }

    public AsyncRelayCommand RefreshCommand { get; }

    /// <summary>Chooses the stage whose number (1 to 9) on the rail is the parameter; bound to Ctrl+1 to Ctrl+9.</summary>
    public ParameterCommand SelectStageCommand { get; }

    /// <summary>
    /// What the stage rail shows as chosen: nothing while the Settings page is open, so that a click on any stage, the one that was
    /// showing too, is a change of selection and takes the owner back from Settings.
    /// </summary>
    public StageViewModel? StageSelection
    {
        get => IsSettingsOpen ? null : _selectedStage;
        set
        {
            if (value is null)
                return;

            if (ReferenceEquals(value, _selectedStage))
                IsSettingsOpen = false;
            else
                SelectedStage = value;
        }
    }

    public StageViewModel SelectedStage
    {
        get => _selectedStage;
        set
        {
            if (!Set(ref _selectedStage, value))
                return;

            IsSettingsOpen = false;
            Raise(nameof(StageSelection));
            Raise(nameof(ShowPickPane));
            Raise(nameof(ShowFramePane));

            Raise(nameof(IsConditionsStage));
            Raise(nameof(ShowConditions));
            RaiseTodayPages();
            Raise(nameof(ShowList));
            Raise(nameof(ShowPlaceholder));
            Raise(nameof(HeaderTitle));
            Raise(nameof(IsPickStage));
            Raise(nameof(IsTargetsStage));
            Raise(nameof(IsProjectsStage));
            RebuildProjects();
            Raise(nameof(IsFrameStage));
            Raise(nameof(IsPreflightStage));
            Raise(nameof(IsExportStage));
            Raise(nameof(IsListStage));
        Raise(nameof(ShowTargetList));
            RefreshExport();
            _ = RefreshSurveyAsync();
            Raise(nameof(IsPlaceholderStage));
            Raise(nameof(PlaceholderText));
        }
    }

    public bool IsConditionsStage => _selectedStage.Name == "Conditions";

    /// <summary>Either page of Pick (ADR 0006): both show the same detail beside their list.</summary>
    public bool IsPickStage => _selectedStage.Name is "Pick" or "Projects";

    /// <summary>Pick, Targets: night first, the catalogue ranked by Score.</summary>
    public bool IsTargetsStage => _selectedStage.Name == "Pick";

    /// <summary>Pick, Projects: goal first, the projects with their progress and next good nights (#110).</summary>
    public bool IsProjectsStage => _selectedStage.Name == "Projects";

    /// <summary>
    /// The rows of Pick, Projects. Built only while the page is open, as finding each project's next good nights plans up to a week
    /// of nights; empty otherwise.
    /// </summary>
    public IReadOnlyList<ProjectRowViewModel> ProjectRows
    {
        get => _projectRows;
        private set
        {
            if (!Set(ref _projectRows, value))
                return;
            Raise(nameof(NoProjectDetail));
            Raise(nameof(ShowPickPane));
            Raise(nameof(ShowFramePane));
        }
    }

    /// <summary>
    /// Projects with a current target that has no project card (#390): the page shows its cards and no detail, and never replaces the
    /// target by itself (before, it chose the first card, so the toolbar, Preflight and Export switched without the user choosing).
    /// </summary>
    public bool NoProjectDetail => IsProjectsStage && _projectRows.All(r => !r.IsSelected);

    private IReadOnlyList<ProjectRowViewModel> _projectRows = Array.Empty<ProjectRowViewModel>();

    public string? ProjectsEmpty { get => _projectsEmpty; private set => Set(ref _projectsEmpty, value); }

    private string? _projectsEmpty;

    private void RebuildProjects()
    {
        RebuildArchived();
        if (!IsProjectsStage || _result is null)
        {
            ProjectRows = Array.Empty<ProjectRowViewModel>();
            ProjectsEmpty = null;
            return;
        }

        // The screen plans the week for every project, so it is made once per plan; opening a card or a new year only remakes the cards.
        if (_projectsScreen is not { } made || !ReferenceEquals(made.Result, _result))
            _projectsScreen = made = (_result, ProjectsScreen.From(_result));
        var lines = Season.ProjectLines;
        // #390: the detail is a project's; the current target without a project card gets no detail, and stays the target.
        ProjectRows = made.Screen.Rows.Select(row => new ProjectRowViewModel(
            row, row.TargetId == _selectedPick?.Id, OpenProject, lines.FirstOrDefault(l => l.TargetId == row.TargetId), Season.Screen?.MarkerAt ?? 0, Season.Screen?.Months)).ToList();
        ProjectsEmpty = made.Screen.Empty;
    }

    private (PlanResult Result, ProjectsScreen Screen)? _projectsScreen;

    /// <summary>The project's target as a row of the list, or as its not-usable row (#189); null when the catalogue lacks it.</summary>
    private PickRow? ProjectPick(ProjectRow row) =>
        _allPicks?.Rows.FirstOrDefault(r => r.Id == row.TargetId) ?? (_result is null ? null : PickScreen.RowFor(_result, row.TargetId));

    /// <summary>A project opens its target's detail beside the list; Frame, Preflight and Export then follow that target (#110).</summary>
    private void OpenProject(ProjectRow row)
    {
        // A target not usable on the night opens too, as its not-usable row (#189), so the project can still be edited (#256).
        if (ProjectPick(row) is { } pick)
        {
            if (AsksBeforeSwitch(pick, () => OpenProject(row)))
                return;
            SelectedPick = pick;
            RebuildProjects();
        }
        else
        {
            StatusText = $"{row.TargetId} is not in the catalogue.";
        }
    }

    public bool IsFrameStage => _selectedStage.Name == "Frame";

    public bool IsPreflightStage => _selectedStage.Name == "Preflight";

    /// <summary>Pick, Frame and Preflight share one ranked list and one selection; each shows its own detail beside it.</summary>
    public bool IsExportStage => _selectedStage.Name == "Export";

    public bool IsListStage => IsPickStage || IsFrameStage || IsPreflightStage || IsExportStage;

    /// <summary>The target list beside the detail: on Pick and Frame only; Preflight and Export work on the current target (#130).</summary>
    public bool ShowTargetList => IsPickStage || IsFrameStage;

    // ---- the export (EXP-001 to EXP-006) ---------------------------------------------------------------------------

    public IReadOnlyList<FlatsChoice> FlatsChoices { get; }

    /// <summary>Where the flats go: the rule's choice for the selected target until the owner picks another.</summary>
    public FlatsChoice SelectedFlats
    {
        get => FlatsChoices.First(c => c.Placement == (_userFlats ?? DefaultFlats()));
        set
        {
            _userFlats = value.Placement;
            Raise();
            RefreshExport();
        }
    }

    public bool IncludeBackup
    {
        get => _includeBackup;
        set
        {
            if (Set(ref _includeBackup, value))
            {
                Raise(nameof(BackupChecked));
                RefreshExport();
            }
        }
    }

    /// <summary>
    /// The backup box as drawn (#379, S5): ticked only while a backup target qualifies. The choice itself is kept in
    /// <see cref="IncludeBackup"/>, so it comes back when one qualifies again, but a greyed box is never ticked beside "Backup · none".
    /// </summary>
    public bool BackupChecked
    {
        get => _includeBackup && HasBackupCandidate;
        set => IncludeBackup = value;
    }

    /// <summary>The target and backup lanes the sequence images, on the night's axis (#130, #261).</summary>
    public ExportLanes? ExportLanes { get => _exportLanes; private set => Set(ref _exportLanes, value); }

    private ExportLanes? _exportLanes;

    /// <summary>The file this export writes, in full (#126): one per night and target in the data folder's exports.</summary>
    public string? ExportFilePath => _result is not null && _selectedPick is not null
        && _result.Plan.Picks.FirstOrDefault(p => p.Target.Id == _selectedPick.Id) is { } pick
            ? Path.GetFullPath(ExportFlow.PathFor(_dataFolder, _result, new ExportChoice(pick, null, FlatsPlacement.None), null, StationExport.FileSuffix))
            : null;

    // ---- the station an export is made for (STN-004) and sent to (STN-005) ------------------------------------

    private StationKind? _exportKind;

    /// <summary>A station is set up: the selector lists them, and Export names the active one and offers Send.</summary>
    public bool HasExportStations => Stations?.HasStations == true;

    /// <summary>
    /// The station the export is for: always the active station of the selector in the top left corner (#340; the Export screen has
    /// no choice of its own any more). None means a NINA sequence from the template, as before.
    /// </summary>
    public Station? ExportStation => Stations?.ActiveStation;

    /// <summary>"Polaris: Home", the active station the export is for.</summary>
    public string? ExportStationText => ExportStation is { } station ? $"{station.KindLabel}: {station.Name}" : null;

    /// <summary>"Send to Polaris: Home…": the button names the station, as only one is active.</summary>
    public string SendButtonText => ExportStationText is { } name ? $"Send to {name}…" : "Send…";

    public bool ExportIsPolaris => ExportStation?.Kind == StationKind.Polaris;

    /// <summary>The Export screen's one primary button (#382): Send for a Polaris, Export file for NINA; the other stays beside it as a secondary.</summary>
    public bool SendIsPrimary => ExportIsPolaris && HasExportStations;

    public bool ExportFileIsPrimary => !SendIsPrimary;

    /// <summary>
    /// The camera angle field named for the active station (#340): the same number (the camera's up side, east of north) goes to either
    /// export, NINA as its camera angle and Polaris as its rotation.
    /// </summary>
    public string CameraAngleTitle => ExportIsPolaris ? "Polaris rotation (degrees)" : "NINA camera angle (degrees)";

    /// <summary>The mosaic grid's angle (#410): the exports write one frame, so this field is not the station's angle and has its own name.</summary>
    public string MosaicAngleTitle => "Mosaic camera angle (degrees)";

    /// <summary>What the file is: a NINA sequence filled into the owner's template, or a Polaris document built from the plan.</summary>
    public string ExportFormatText => StationExport.FormatText;

    /// <summary>The export of the active station's type (#340); without a station, the NINA sequence as before.</summary>
    private IStationExport StationExport => StationExports.For(ExportStation?.Info.Type);

    private void RaiseExportStations()
    {
        Raise(nameof(HasExportStations));
        Raise(nameof(ExportStation));
        Raise(nameof(ExportStationText));
        Raise(nameof(SendButtonText));
        Raise(nameof(SendBlockedReason));
        Raise(nameof(ExportIsPolaris));
        Raise(nameof(SendIsPrimary));
        Raise(nameof(ExportFileIsPrimary));
        Raise(nameof(CameraAngleTitle));
        Raise(nameof(ExportFormatText));
        Raise(nameof(CanSend));
        RaiseExportFile();
    }

    public SendViewModel Send { get; }

    public AsyncRelayCommand SendCommand { get; }

    /// <summary>Send is offered when the export can be made and a station is chosen to take it.</summary>
    public bool CanSend => CanExport && ExportStation is not null && SendBlockedReason is null;

    /// <summary>
    /// Why Send is off when the station did not answer its last check (#379, S4); null otherwise. A connection that is off, or a station
    /// not asked yet, does not block Send: it reads the station itself before it loads anything.
    /// </summary>
    public string? SendBlockedReason => ExportStation is not null && Stations is { Reach: StationReach.NoAnswer } stations
        ? $"No answer from {ExportStationText}{(stations.Status?.Reason is { Length: > 0 } reason ? $": {reason}" : "")}. Check it under Settings, Stations."
        : null;

    /// <summary>Writes the export, then reads the station and asks before anything is loaded into it.</summary>
    private async Task SendAsync()
    {
        if (ExportStation is not { } station)
            return;

        await ExportAsync();
        if (ExportStatus is not null || _lastExport is not { } last || _selectedPick is null || _result is null)
            return;

        var target = last.Choice.Primary.Target.Name ?? last.Choice.Primary.Target.Id;
        await Send.BeginAsync(station, last.Result.Json, $"{target}, night of {_result.Plan.Night.Night.LocalDate:yyyy-MM-dd} ({ExportFormatText.Split(',')[0]})");
    }

    /// <summary>A file for this night and target is there already; exporting replaces it, and the page says so first.</summary>
    public bool ExportWouldOverwrite => ExportFilePath is { } path && File.Exists(path);

    public string ExportButtonText => ExportWouldOverwrite && !JustWritten ? "Export and replace the file" : "Export file";

    /// <summary>The file this page writes, by its name (#285): Open folder shows where it is, so the folder path stays off the page.</summary>
    public string? ExportFileNote => ExportFilePath is not { } path ? null
        : JustWritten ? $"Written {_written!.Value.Time:HH:mm} ✓ {Path.GetFileName(path)}"
        : ExportWouldOverwrite ? $"Replaces {Path.GetFileName(path)}, written {File.GetLastWriteTime(path):yyyy-MM-dd HH:mm}." : $"Writes {Path.GetFileName(path)}.";

    /// <summary>
    /// The file this page has just written, from the plan, target and options it was written with (#257). Until one of them changes
    /// (or the file does), the page says it is written instead of offering to replace it; after that the overwrite prompt is back (#126).
    /// </summary>
    private (string Path, DateTime Time, PlanResult Result, string Target, FlatsPlacement? Flats, bool Backup, string? Template, PreflightCheck? Sequence)? _written;

    /// <summary>
    /// The NINA sequence check of the file just written (#254), read back from the disk; none until this page has written the file
    /// for the current plan, target and options.
    /// </summary>
    public PreflightCheck? SequenceCheck => JustWritten ? _written!.Value.Sequence : null;

    public SignalLevel? SequenceLevel => SequenceCheck?.Status switch { CheckStatus.Pass => SignalLevel.Green, CheckStatus.Fail => SignalLevel.Red, _ => null };

    private bool JustWritten => _written is { } w && ExportFilePath == w.Path && ReferenceEquals(_result, w.Result) && _selectedPick?.Id == w.Target
        && _userFlats == w.Flats && _includeBackup == w.Backup && EffectiveTemplatePath == w.Template && File.Exists(w.Path) && File.GetLastWriteTime(w.Path) == w.Time;

    private void RaiseExportFile()
    {
        Raise(nameof(ExportFilePath));
        Raise(nameof(ExportWouldOverwrite));
        Raise(nameof(ExportButtonText));
        Raise(nameof(ExportFileNote));
        Raise(nameof(CanOpenExportFolder));
        Raise(nameof(SequenceCheck));
        Raise(nameof(SequenceLevel));
        RefreshRecentExports();   // #397: a changed Flats or backup choice makes the file on the Outputs card older than the plan
    }

    public bool CanOpenExportFolder => ExportFilePath is { } path && Directory.Exists(Path.GetDirectoryName(path));

    /// <summary>Opens the exports folder in Explorer, with the file selected when it is there (#126).</summary>
    public ParameterCommand OpenExportFolderCommand => _openExportFolder ??= new ParameterCommand(_ =>
    {
        if (ExportFilePath is { } path)
            OpenFolder(Path.GetDirectoryName(path)!, path);
    });

    /// <summary>
    /// Opens a folder in Explorer, with <paramref name="select"/> selected when that file is there; a folder that is missing is made
    /// first, so the owner can put a file in it. Nothing is written into it.
    /// </summary>
    private void OpenFolder(string folder, string? select = null)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var arguments = select is not null && File.Exists(select) && Path.GetDirectoryName(select) == folder ? $"/select,\"{select}\"" : $"\"{folder}\"";
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", arguments) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            StatusText = $"Could not open {folder}: {ex.Message}";
        }
    }

    private ParameterCommand? _openExportFolder;

    /// <summary>Some target meets the backup rule for this export; without one the backup box is disabled.</summary>
    public bool HasBackupCandidate
    {
        get => _hasBackupCandidate;
        private set
        {
            if (Set(ref _hasBackupCandidate, value))
                Raise(nameof(BackupChecked));
        }
    }

    private bool _hasBackupCandidate;

    public ExportPreview? ExportPreview { get => _exportPreview; private set { if (Set(ref _exportPreview, value)) { Raise(nameof(CanExport)); Raise(nameof(CanSend)); } } }

    public bool CanExport => _exportPreview is { Problems.Count: 0 };

    public string? ExportStatus { get => _exportStatus; private set => Set(ref _exportStatus, value); }

    public AsyncRelayCommand ExportCommand { get; }

    private FlatsPlacement DefaultFlats() =>
        _result is { Rig: { } rig } result
        && _selectedPick is not null && result.Plan.Picks.FirstOrDefault(p => p.Target.Id == _selectedPick.Id) is { } pick
        && result.Plan.Night.DuskFor(pick) is { } dusk
            ? NinaExporter.DefaultFlatsPlacement(rig, pick, dusk)
            : FlatsPlacement.AfterCapture;

    /// <summary>
    /// The NINA template the export fills in, chosen in the app (#85): Preflight and Export use it at once, and it is kept in
    /// <c>paths.json</c> for the next start. Empty goes back to the data folder's nina/template.json.
    /// </summary>
    /// <summary>A Preflight row's fix button (#86): takes the owner to the place that puts the check right, or plans again.</summary>
    public ParameterCommand FixPreflightCommand => _fixPreflight ??= new ParameterCommand(parameter =>
    {
        void OpenSettings(string tab)
        {
            Settings.SelectedTab = tab;
            IsSettingsOpen = true;
        }

        switch (parameter)
        {
            case PreflightFix.ChooseTemplate:
                ChooseTemplateCommand.Execute(null);
                break;
            case PreflightFix.OpenStations:
                OpenSettings("Stations");
                break;
            case PreflightFix.OpenExport:
                SelectedStage = Stages.Single(s => s.Name == "Export");
                break;
            case PreflightFix.EditRig:
                OpenSettings("Rigs");
                break;
            case PreflightFix.EditLocation:
                OpenSettings("Sites");
                break;
            case PreflightFix.OpenHorizonFolder:
                OpenFolder(Path.Combine(_dataFolder, "horizons"), Path.Combine(_dataFolder, "sites", (_selectedSite ?? "") + ".json"));
                break;
            case PreflightFix.Refresh:
                RefreshCommand.Execute(null);
                break;
        }
    });

    private ParameterCommand? _fixPreflight;

    /// <summary>The system file picker for the template, given by the app at start (the view model has no window of its own).</summary>
    public Func<Task<string?>>? PickTemplateFile { get; set; }

    /// <summary>Export's Choose template: the picked file is used at once (#85).</summary>
    public AsyncRelayCommand ChooseTemplateCommand => _chooseTemplate ??= new AsyncRelayCommand(async () =>
    {
        if (PickTemplateFile is not null && await PickTemplateFile() is { } path)
            UseTemplate(path);
    });

    private AsyncRelayCommand? _chooseTemplate;

    /// <summary>
    /// Export is refused with the owner's template and would work with Asterly's simple one (#486), so the page offers it: the way
    /// back from an ordinary NINA sequence, a file that is gone or a template without one of the Rig's filters.
    /// </summary>
    public bool CanUseSimpleTemplate { get => _canUseSimpleTemplate; private set => Set(ref _canUseSimpleTemplate, value); }

    private bool _canUseSimpleTemplate;

    public ParameterCommand UseSimpleTemplateCommand => _useSimpleTemplate ??= new ParameterCommand(_ => UseTemplate(NinaTemplateFile.SimplePath()));

    private ParameterCommand? _useSimpleTemplate;

    private bool SimpleTemplateWorks()
    {
        var path = NinaTemplateFile.SimplePath();
        if (_selectedPick is null || !StationExport.NeedsTemplate || ExportPreview is not { Problems.Count: > 0 } || !File.Exists(path)
            || NinaTemplateFile.IsSimple(NinaTemplateFile.Inspect(_dataFolder, EffectiveTemplatePath).Path))
            return false;

        try
        {
            StationExport.Build(_result!, ExportFlow.Choose(_result!, _selectedPick.Id, null, !_includeBackup, _userFlats),
                new ExportInputs(_clock().UtcDateTime, File.ReadAllText(path)));
            return true;
        }
        catch (Exception ex) when (ex is ExportException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Puts a text on the clipboard; set by the app, which has the window.</summary>
    public Func<string, Task>? CopyText { get; set; }

    /// <summary>
    /// The current target's position, camera angle and, when no lanes draw them, its times (#486): what to type into another program
    /// or a smart telescope's own app. Null outside Export.
    /// </summary>
    public IReadOnlyList<TargetValue>? TargetValues { get => _targetValues; private set => Set(ref _targetValues, value); }

    private IReadOnlyList<TargetValue>? _targetValues;

    /// <summary>"Copied" after the values went to the clipboard, until the target or the plan changes.</summary>
    public string? TargetCopied { get => _targetCopied; private set => Set(ref _targetCopied, value); }

    private string? _targetCopied;

    public AsyncRelayCommand CopyTargetCommand => _copyTarget ??= new AsyncRelayCommand(async () =>
    {
        if (CopyText is not { } copy || _result is null || _result.Plan.Picks.FirstOrDefault(p => p.Target.Id == _selectedPick?.Id) is not { } pick)
            return;
        try
        {
            await copy(HandSetup.Text(_result, pick));
            TargetCopied = "Copied";
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or TimeoutException)
        {
            TargetCopied = "Not copied: the clipboard is in use";
        }
    });

    private AsyncRelayCommand? _copyTarget;

    /// <summary>The choice that means "the template file in Settings" (or template.asterly.json / template.json), not a labelled one.</summary>
    public const string SettingsTemplateChoice = "Template file in Settings";

    private IReadOnlyList<NinaTemplateEntry> _templates = Array.Empty<NinaTemplateEntry>();
    private string _exportTemplate = SettingsTemplateChoice;

    /// <summary>The labelled NINA templates (#139), then the Settings file; offered at Export only when there is a list.</summary>
    public IReadOnlyList<string> ExportTemplateChoices => _templates.Select(e => e.Label).Append(SettingsTemplateChoice).ToList();

    public bool HasTemplateChoices => _templates.Count > 0;

    /// <summary>The template this export fills in: the Rig's default when the Rig changes, any other for this export (#139).</summary>
    public string SelectedExportTemplate
    {
        get => _exportTemplate;
        set
        {
            if (value is null || !Set(ref _exportTemplate, value))
                return;
            RefreshExport();
            UpdatePreflight();
            UpdateExportReadiness();
        }
    }

    /// <summary>The path of the chosen labelled template, else the template file in Settings (null: the default places).</summary>
    private string? EffectiveTemplatePath =>
        _templates.FirstOrDefault(e => e.Label == _exportTemplate) is { } chosen ? chosen.PathIn(_dataFolder) : _templatePath;

    /// <summary>Reads nina/templates.json again (after a save in Settings) and goes back to the Rig's default.</summary>
    public void ReloadTemplates()
    {
        try
        {
            _templates = NinaTemplateList.Load(_dataFolder);
            TemplateListProblem = null;
        }
        catch (DataFileException ex)
        {
            _templates = Array.Empty<NinaTemplateEntry>();
            TemplateListProblem = ex.Message;
        }

        Raise(nameof(ExportTemplateChoices));
        Raise(nameof(HasTemplateChoices));
        ChooseRigTemplate();
    }

    /// <summary>Why the template list could not be read, shown at Export; null when it was fine or there is none.</summary>
    public string? TemplateListProblem { get => _templateListProblem; private set => Set(ref _templateListProblem, value); }

    private string? _templateListProblem;

    private void ChooseRigTemplate()
    {
        var chosen = NinaTemplateList.DefaultFor(_templates, _selectedRig)?.Label ?? SettingsTemplateChoice;
        if (chosen == _exportTemplate)
            return;
        _exportTemplate = chosen;
        Raise(nameof(SelectedExportTemplate));
        RefreshExport();
        UpdatePreflight();
        UpdateExportReadiness();
    }

    public void UseTemplate(string? path)
    {
        _templatePath = string.IsNullOrWhiteSpace(path) ? null : path;
        if (_exportTemplate != SettingsTemplateChoice)
        {
            _exportTemplate = SettingsTemplateChoice;
            Raise(nameof(SelectedExportTemplate));
        }
        if (_localFolder is not null)
            (LocalPaths.Load(_localFolder) with { TemplatePath = _templatePath }).Save(_localFolder);
        Settings.ShowTemplate(_templatePath);
        RefreshExport();
        UpdatePreflight();
        UpdateExportReadiness();
    }

    private void RefreshExport()
    {
        BuildExport();
        CanUseSimpleTemplate = SimpleTemplateWorks();
        TargetCopied = null;
        TargetValues = IsExportStage && _result is not null && _result.Plan.Picks.FirstOrDefault(p => p.Target.Id == _selectedPick?.Id) is { } pick
            ? HandSetup.Values(_result, pick, withTimes: ExportLanes is null)
            : null;
    }

    private void BuildExport()
    {
        ExportStatus = null;
        _lastExport = null;
        var none = Array.Empty<string>();
        if (!IsExportStage || _result is null || _selectedPick is null)
        {
            ExportLanes = null;
            HasBackupCandidate = false;
            // Without a target the page says why nothing can be exported, not an empty card with grey buttons.
            ExportPreview = IsExportStage && _result is not null
                ? new ExportPreview(none, none, new[] { Picks?.Empty ?? "No target is chosen. Choose one on Targets." })
                : null;
            Raise(nameof(ShowExportGoToNight));
            return;
        }

        Raise(nameof(ShowExportGoToNight));
        // What would be exported, said first and even without a template (#87).
        try
        {
            var shown = ExportFlow.Choose(_result, _selectedPick.Id, null, !_includeBackup, _userFlats);
            ExportLanes = ExportFlow.Lanes(_result, shown, _includeBackup);
            // The box is offered only when some target meets the backup rule (#116), so it never reads ticked next to "none".
            HasBackupCandidate = ExportFlow.Choose(_result, _selectedPick.Id, null, false, _userFlats).Backup is not null;
        }
        catch (ExportException)
        {
            ExportLanes = null;
            HasBackupCandidate = false;
        }
        RaiseExportFile();
        Send.Invalidate();   // a question about an earlier export is stale now

        // STN-004, #340: the active station's type decides the export; only the NINA sequence fills in the owner's template.
        var export = StationExport;
        var (state, path) = NinaTemplateFile.Inspect(_dataFolder, EffectiveTemplatePath);
        if (export.NeedsTemplate && state is TemplateState.NotProvided or TemplateState.NotFound)
        {
            ExportPreview = new ExportPreview(none, none, new[]
            {
                state == TemplateState.NotProvided
                    ? $"No NINA template is set up; Asterly looked for {Path.GetFullPath(path)} (and template.asterly.json beside it), and Asterly's simple template is missing from its folder. Use Choose template to pick one."
                    : $"The template file {Path.GetFullPath(path)} was not found. Use Choose template to pick another.",
            });
            return;
        }

        try
        {
            var choice = ExportFlow.Choose(_result, _selectedPick.Id, null, !_includeBackup, _userFlats);
            var exported = export.Build(_result, choice, new ExportInputs(_clock().UtcDateTime, export.NeedsTemplate ? File.ReadAllText(path) : null));
            _lastExport = (choice, exported);
            ExportPreview = new ExportPreview(exported.Summary, exported.Warnings, none);
        }
        catch (ExportException ex)
        {
            ExportPreview = new ExportPreview(none, none, ex.Problems);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DataFileException)
        {
            ExportPreview = new ExportPreview(none, none, new[] { ex.Message });
        }
    }

    private Task ExportAsync()
    {
        RefreshExport();
        if (_lastExport is not { } last || _result is null)
            return Task.CompletedTask;

        try
        {
            var path = Path.GetFullPath(ExportFlow.Save(ExportFlow.PathFor(_dataFolder, _result, last.Choice, null, StationExport.FileSuffix), last.Result));
            _written = (path, File.GetLastWriteTime(path), _result, _selectedPick!.Id, _userFlats, _includeBackup, EffectiveTemplatePath, StationExport.CheckWritten(path));
            ExportStatus = null;                      // the note above the button says it is written, with the path (#257)
            RememberSelected();
            RefreshRecentExports();
            RaiseExportFile();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ExportStatus = ex.Message;
        }

        return Task.CompletedTask;
    }

    public bool IsPlaceholderStage => !_selectedStage.IsAvailable;

    public string? PlaceholderText => _selectedStage.Placeholder;

    public string? SelectedSite
    {
        get => _selectedSite;
        set
        {
            if (!Set(ref _selectedSite, value))
                return;

            // A date the owner has not chosen follows the Site, whose time zone decides which Night is tonight.
            if (!_dateChosen && TonightFor(value) is { } tonight)
            {
                _selectedDate = tonight;
                Raise(nameof(SelectedDate));
            }

            // Choosing another Site plans for it (#221), so no page shows one Site's plan under another's name.
            if (!string.IsNullOrEmpty(value) && value != _plannedSite)
                SiteChangePlanning = PlanForChosenSiteAsync();
        }
    }

    /// <summary>The Site the last plan was made for.</summary>
    private string? _plannedSite;

    /// <summary>The Night that was tonight when the last plan was made (#454); the tick moves a plan of it on after dawn.</summary>
    private DateTimeOffset? _plannedTonight;

    /// <summary>The plan a Site choice started (#221); tests wait for it.</summary>
    public Task SiteChangePlanning { get; private set; } = Task.CompletedTask;

    /// <summary>Waits for a plan already running, then plans unless that plan was already for the chosen Site.</summary>
    private async Task PlanForChosenSiteAsync()
    {
        await RefreshCommand.WaitAsync();
        if (_selectedSite != _plannedSite && !string.IsNullOrEmpty(_selectedSite))
        {
            RefreshCommand.Execute(null);
            await RefreshCommand.WaitAsync();
        }
    }

    public string? SelectedRig
    {
        get => _selectedRig;
        set
        {
            if (!Set(ref _selectedRig, value))
                return;

            Raise(nameof(CanSaveFraming));
            ChooseRigTemplate();
            // Choosing another Rig plans with it (#335), so the frame, picks and checks follow its optics without F5.
            // Before the first plan there is nothing to redo; that plan uses the chosen Rig.
            if (_result is not null && value != _plannedRig)
                RigChangePlanning = PlanForChosenRigAsync();
        }
    }

    /// <summary>The Rig the last plan was made with.</summary>
    private string? _plannedRig;

    /// <summary>The plan a Rig choice started (#335); tests wait for it.</summary>
    public Task RigChangePlanning { get; private set; } = Task.CompletedTask;

    /// <summary>Waits for a plan already running, then plans unless that plan was already made with the chosen Rig.</summary>
    private async Task PlanForChosenRigAsync()
    {
        await RefreshCommand.WaitAsync();
        if (_selectedRig != _plannedRig)
        {
            RefreshCommand.Execute(null);
            await RefreshCommand.WaitAsync();
        }
    }

    /// <summary>The Night to plan; empty means tonight.</summary>
    public DateTimeOffset? SelectedDate
    {
        get => _selectedDate;
        set
        {
            _dateChosen = true;
            Set(ref _selectedDate, value);
        }
    }

    /// <summary>The date of the Night that is tonight for a Site, as the date field shows it; null when the Site cannot be read.</summary>
    private DateTimeOffset? TonightFor(string? siteName)
    {
        if (string.IsNullOrEmpty(siteName))
            return null;

        try
        {
            var night = NightClock.Tonight(SiteFile.Load(_dataFolder, siteName), _clock());
            return new DateTimeOffset(night.LocalDate.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        }
        catch (Exception ex) when (ex is DataFileException or TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return null;   // the refresh reports the problem with the file
        }
    }

    /// <summary>Dark red on black for use at the telescope; remembered between runs.</summary>
    public bool IsNightMode
    {
        get => _settings.NightMode;
        set
        {
            if (value == _settings.NightMode)
                return;

            _settings = _settings.With(nightMode: value);
            Raise();
            Raise(nameof(ThemeVariant));
            Raise(nameof(SidebarThemeVariant));
            Raise(nameof(BodyFontWeight));
            Raise(nameof(TextRendering));
        }
    }

    public IReadOnlyList<string> LookChoices { get; } = new[] { "Dark", "Light" };

    /// <summary>
    /// The look outside night mode, in the top bar beside Night mode (docs/adr/0008): Dark, the default, or Light. It takes effect at
    /// once and is remembered, as in Settings.
    /// </summary>
    public string Look
    {
        get => _settings.Look == "light" ? "Light" : "Dark";
        set
        {
            if (value is null || value == Look)
                return;
            UpdateSettings(s => s.With(look: value == "Light" ? "light" : "dark"));
        }
    }

    /// <summary>The two views of a target's night in Pro: its altitude over time, or its track across the sky (altitude against bearing).</summary>
    public IReadOnlyList<string> ChartViews { get; } = new[] { "Altitude over time", "Skyline" };

    /// <summary>The three tabs of the Pick detail: the situation of the target, its project, and its framing.</summary>
    public IReadOnlyList<string> PickTabs { get; } = new[] { "Situation", "Project", "Framing" };

    private string _pickTab = "Situation";

    public string PickTab
    {
        get => _pickTab;
        set
        {
            if (!Set(ref _pickTab, value))
                return;

            Raise(nameof(IsSituationTab));
            Raise(nameof(IsProjectTab));
            Raise(nameof(IsFramingTab));
            Raise(nameof(ShowPickPane));
            Raise(nameof(ShowFramePane));
            _ = RefreshSurveyAsync();
        }
    }

    public bool IsSituationTab => _pickTab == "Situation";

    public bool IsProjectTab => _pickTab == "Project";

    public bool IsFramingTab => _pickTab == "Framing";

    /// <summary>The Situation and Project tabs of Pick show; Framing shows the Frame pane in their place.</summary>
    public bool ShowPickPane => IsPickStage && !IsFramingTab && !NoProjectDetail && HasCurrentTarget;

    public bool ShowFramePane => (IsFrameStage || (IsPickStage && IsFramingTab && !NoProjectDetail)) && HasCurrentTarget;

    private string _chartView = "Altitude over time";

    public string ChartView
    {
        get => _chartView;
        set
        {
            if (!Set(ref _chartView, value))
                return;

            Raise(nameof(IsTimeChart));
            Raise(nameof(IsSkylineChart));
        }
    }

    public bool IsTimeChart => _chartView == "Altitude over time";

    public bool IsSkylineChart => _chartView == "Skyline";

    private bool _showMoonOnChart = true;

    /// <summary>Whether the Pro altitude chart draws the Moon (its line, shade and caption).</summary>
    public bool ShowMoonOnChart { get => _showMoonOnChart; set => Set(ref _showMoonOnChart, value); }

    /// <summary>
    /// The keogram's widest: 900 px for both shapes. Beside the cards Today also fits the dial to the height left over, so the week strip
    /// stays in view (#121, #184).
    /// </summary>
    public double KeogramMaxWidth => 900;

    /// <summary>More detail and the full chart; the recommendations are the same either way. Remembered between runs.</summary>
    public bool IsProMode
    {
        get => _settings.ProMode;
        set
        {
            if (value == _settings.ProMode)
                return;

            _settings = _settings.With(proMode: value);
            Cards.ProMode = value;
            Raise();
            Raise(nameof(ShowProPanel));
        }
    }

    /// <summary>
    /// The consent to ask the survey servers (CDS hips2fits, NASA SkyView); with offline off it is Online (#334). Off until the owner
    /// chooses Online; remembered.
    /// </summary>
    public bool SurveyImages
    {
        get => _settings.SurveyImages;
        set
        {
            if (value == _settings.SurveyImages)
                return;

            _settings = _settings.With(surveyImages: value);
            RaiseSkyMode();
        }
    }

    /// <summary>#334: the choices of the picture toolbar, in place of the "Load survey image" and "Offline" tick boxes.</summary>
    public IReadOnlyList<string> SkyModes => AppSettings.SkyModes;

    /// <summary>
    /// #334: Online downloads the picture from the survey servers (the NINA cache only if they fail), the chip filling as it comes.
    /// Cached shows what is on disk (saved pictures, the NINA cache) and downloads only what is missing. Offline asks no server and
    /// says whether the picture is available or missing. Starts Offline until the owner chooses otherwise; remembered.
    /// </summary>
    public string SkyMode
    {
        get => _settings.SkyMode;
        set
        {
            if (!AppSettings.SkyModes.Contains(value) || value == SkyMode)
                return;

            _settings = _settings.WithSkyMode(value);
            RaiseSkyMode();
        }
    }

    /// <summary>#326: the names of the surveys the picture can be drawn from, DSS2 colour first.</summary>
    public IReadOnlyList<string> SurveyNames { get; } = SkySurveys.All.Select(s => s.Name).ToList();

    /// <summary>#326: the survey the framing picture is drawn from (and the shortlist prefetch fetches); remembered.</summary>
    public SkySurvey Survey => SkySurveys.For(_settings.SkySurvey);

    /// <summary>#326: the picker's choice, by name; a change draws the picture again from the chosen survey.</summary>
    public string SurveyName
    {
        get => Survey.Name;
        set
        {
            if (!SurveyNames.Contains(value) || value == SurveyName)
                return;

            _settings = _settings.With(skySurvey: SkySurveys.For(value).Id);
            RaiseSurvey();
        }
    }

    private void RaiseSurvey()
    {
        Raise(nameof(Survey));
        Raise(nameof(SurveyName));
        RegionPacks.Refresh();
        _ = RefreshSurveyAsync();
        if (IsSkyOnline && _result is { } result)
            StartPrefetch(result);
    }

    /// <summary>True when sky pictures may be downloaded; the picture source asks no server otherwise.</summary>
    public bool IsSkyOnline => _settings.SkyOnline;

    /// <summary>True for Online: a download is preferred to a picture cut from the NINA cache.</summary>
    public bool PrefersSkyDownload => _settings.SkyMode == AppSettings.SkyOnlineMode;

    private void RaiseSkyMode()
    {
        RegionPacks.Refresh();
        Raise(nameof(SurveyImages));
        Raise(nameof(SkyOffline));
        Raise(nameof(SkyMode));
        Raise(nameof(IsSkyOnline));
        Today.LookAtMap();
        _ = RefreshSurveyAsync();
        if (IsSkyOnline && _result is { } result)
            StartPrefetch(result);
    }

    /// <summary>The folder of N.I.N.A.'s offline sky map cache, if the owner set one in Settings.</summary>
    public string? NinaSkyCacheFolder => _settings.NinaSkyCacheFolder;

    /// <summary>#326: the region packs on Framing: pick an area, see the size, download in the background, delete.</summary>
    public RegionPacksViewModel RegionPacks { get; }

    /// <summary>#326: every HiPS on disk the picture may be cut from: the folder set in Settings, then the region packs.</summary>
    public IEnumerable<string> LocalHipsFolders =>
        (_settings.HipsFolder is { } folder ? new[] { folder } : Array.Empty<string>()).Concat(RegionPacks.Folders);

    /// <summary>The stored offline switch; <see cref="SkyMode"/> is the choice the owner sees.</summary>
    public bool SkyOffline
    {
        get => _settings.SkyOffline;
        set
        {
            if (value == _settings.SkyOffline)
                return;

            _settings = _settings.With(skyOffline: value);
            RaiseSkyMode();
        }
    }

    /// <summary>#321: how opaque the survey picture is drawn, 20 to 100 percent; remembered.</summary>
    public double PictureOpacityPercent
    {
        get => Math.Round(_settings.PictureOpacity * 100);
        set
        {
            var fraction = Math.Clamp(value, 20, 100) / 100;
            if (Math.Abs(fraction - _settings.PictureOpacity) < 0.001)
                return;

            _settings = _settings.With(pictureOpacity: fraction);
            Raise();
            Raise(nameof(PictureOpacity));
        }
    }

    public double PictureOpacity => _settings.PictureOpacity;

    /// <summary>The cached picture for the selected target, once it is there.</summary>
    public string? SurveyImagePath { get => _surveyImagePath; private set => Set(ref _surveyImagePath, value); }

    /// <summary>Why there is no picture (off, not available, still loading, failed), or the credit once it is shown.</summary>
    public string SurveyStatus { get => _surveyStatus; private set { if (Set(ref _surveyStatus, value)) Raise(nameof(SurveyChipDetail)); } }

    /// <summary>The outlines and words for the picture of the selected target.</summary>
    public CutoutPlan? SurveyPlan { get => _surveyPlan; private set { if (Set(ref _surveyPlan, value)) Raise(nameof(ShowFrameDiagram)); } }

    /// <summary>#295: the schematic diagram only where there is no picture to draw on (the Moon, no Rig); the picture draws a plain sky otherwise.</summary>
    public bool ShowFrameDiagram => _surveyPlan?.Request is null;

    /// <summary>The credit of the service that drew the picture shown (#295: CDS hips2fits, or NASA SkyView as the fallback).</summary>
    public string SurveyCredit { get => _surveyCredit; private set => Set(ref _surveyCredit, value); }

    /// <summary>#333: the one status of the framing picture (source, level, score, reason, host, time), shown as the chip. Null while loading.</summary>
    public PictureStatus? SurveyPicture
    {
        get => _surveyPicture;
        private set
        {
            if (Set(ref _surveyPicture, value))
            {
                Raise(nameof(HasSurveyPicture));
                Raise(nameof(SurveyChipDetail));
                Raise(nameof(ShowLoadingBar));
            }
        }
    }

    private PictureStatus? _surveyPicture;

    public bool HasSurveyPicture => _surveyPicture is not null;

    /// <summary>The chip's detail: the reason, the server and time, then the caption of the field and the credit (the credit stays reachable).</summary>
    public string SurveyChipDetail => _surveyPicture is not { } status ? "" : string.Join(
        Environment.NewLine,
        new[]
        {
            status.Reason,
            status.Host is { } host ? $"Source: {host}" : null,
            status.Time is { } time ? $"Time: {time.LocalDateTime:yyyy-MM-dd HH:mm}" : null,
            SurveyStatus is { Length: > 0 } caption && _statusShowsCaption ? caption : null,
            SurveyImagePath is not null ? SurveyCredit : null,
        }.Where(line => !string.IsNullOrWhiteSpace(line)));

    /// <summary>Asks for the picture again after a failure.</summary>
    public System.Windows.Input.ICommand RetryPictureCommand => _retryPicture ??= new AsyncRelayCommand(RefreshSurveyAsync);

    private System.Windows.Input.ICommand? _retryPicture;

    private string _surveyCredit = SkySurveys.Dss2Colour.Credit;

    /// <summary>The picture being fetched for the current choice, so a caller can wait for it.</summary>
    public Task SurveyTask { get; private set; } = Task.CompletedTask;

    public const string SeasonPanelId = "pick.season";

    /// <summary>#380: which panels are open and which cards are hidden; kept in app-settings.json.</summary>
    public PanelStore Cards { get; }

    /// <summary>#430: the Cards tab of Settings, every card with its Basic / Pro / Off switch, on the same store as the page menus.</summary>
    public CardSettingsViewModel CardSettings { get; }

    public PanelViewModel DetailPanel { get; }

    public PanelViewModel TimelinePanel { get; }

    public PanelViewModel ProPanel { get; }

    public IReadOnlyList<PanelViewModel> Panels => new[] { DetailPanel, TimelinePanel, ProPanel };

    public bool ShowProPanel => Cards.IsShown(ProPanelId);

    /// <summary>The card id of Pro detail, the one card whose default level is Pro (#430).</summary>
    public const string ProPanelId = "pick.pro";

    public ThemeVariant ThemeVariant => _settings.NightMode ? NightPalette.Variant : _settings.Look == "light" ? ThemeVariant.Light : ThemeVariant.Dark;

    /// <summary>The sidebar's theme: the navy rail in the light and dark looks (docs/adr/0008); night mode keeps its own.</summary>
    public ThemeVariant SidebarThemeVariant => _settings.NightMode ? ThemeVariant : RailPalette.Variant;

    /// <summary>
    /// The body weight: SemiBold at night, Regular by day (#128, docs/adr/0008). In red on black the thin strokes of small text at 12 and
    /// 13 px stayed under half the text brightness; the heavier weight reaches it. By day Source Sans 3 Regular is sturdy enough.
    /// </summary>
    public Avalonia.Media.FontWeight BodyFontWeight => _settings.NightMode ? Avalonia.Media.FontWeight.SemiBold : Avalonia.Media.FontWeight.Normal;

    /// <summary>
    /// Sub-pixel (LCD) text draws coloured fringes around letters, which are blue and green even in red text; at night text
    /// is drawn in plain grey-scale anti-aliasing so nothing but red reaches the eye (UI-004).
    /// </summary>
    public Avalonia.Media.TextRenderingMode TextRendering =>
        _settings.NightMode ? Avalonia.Media.TextRenderingMode.Antialias : Avalonia.Media.TextRenderingMode.SubpixelAntialias;

    public bool UseWeather
    {
        get => _useWeather;
        set
        {
            if (!Set(ref _useWeather, value))
                return;
            Satellite.OnlineChanged();
            PlanAgain();
        }
    }

    /// <summary>Ask 7Timer! for seeing and transparency; this sends the Site's coordinates to that service.</summary>
    public bool UseSeeing
    {
        get => _useSeeing;
        set
        {
            if (Set(ref _useSeeing, value))
                PlanAgain();
        }
    }

    private bool _useSeeing;

    /// <summary>
    /// Ask Open-Meteo for the other models' cloud (#237), shown as their agreement with MET Norway; asked only while the MET Norway
    /// forecast is on. This sends the Site's coordinates to that service. The models never change a verdict (COND-010).
    /// </summary>
    public bool UseModels
    {
        get => _useModels;
        set
        {
            if (Set(ref _useModels, value) && _useWeather)
                PlanAgain();
        }
    }

    private bool _useModels;

    /// <summary>
    /// A ticked or unticked source plans again at once, so the box acts when it is clicked. Before the first plan there is nothing
    /// to redo. A plan already running finishes first: Refresh ignores a second start, and the next plan reads the boxes afresh.
    /// </summary>
    private async void PlanAgain()
    {
        if (_result is null)
            return;
        await RefreshCommand.WaitAsync();
        RefreshCommand.Execute(null);
    }

    /// <summary>The stage and the right panel are dimmed while a plan is made, so figures about to change do not pass for current.</summary>
    public static readonly Avalonia.Data.Converters.IValueConverter BusyOpacity =
        new Avalonia.Data.Converters.FuncValueConverter<bool, double>(busy => busy ? 0.5 : 1.0);

    public ConditionsScreen? Conditions
    {
        get => _conditions;
        private set
        {
            if (Set(ref _conditions, value))
            {
                Raise(nameof(NightKeogram));
                                Raise(nameof(SkyDarknessText));
                Raise(nameof(AttributionShort));
                Raise(nameof(FavourabilityTitle));
                Raise(nameof(BestTitle));
            }
        }
    }

    /// <summary>The planned night is tonight by the clock; only then do the panels say "tonight" (#88).</summary>
    private bool IsTonight => _result is { } r && NightClock.Tonight(r.Site, _clock()).LocalDate == r.Plan.Night.Night.LocalDate;

    /// <summary>The planned night in short, as the panels name it when it is not tonight: "Sun 25 Oct".</summary>
    private string NightShort => _result?.Plan.Night.Night.LocalDate.ToString("ddd d MMM", System.Globalization.CultureInfo.InvariantCulture) ?? "";

    public string FavourabilityTitle => IsTonight || _result is null ? "Tonight's favourability" : $"Favourability, {NightShort}";

    public string BestTitle => IsTonight || _result is null ? "Best for tonight" : $"Best for {NightShort}";

    /// <summary>
    /// The credit the forecast services require, short enough for the status bar: the sources in use, by name and licence. The full
    /// wording is the status bar's tooltip and stays in About.
    /// </summary>
    public string? AttributionShort
    {
        get
        {
            if (_conditions?.Attribution is not { } full)
                return null;
            var parts = new List<string>();
            if (full.Contains("MET Norway", StringComparison.Ordinal))
                parts.Add("MET Norway (CC BY 4.0, NLOD)");
            if (full.Contains("7Timer", StringComparison.Ordinal))
                parts.Add("7Timer!");
            return parts.Count == 0 ? null : "Forecast data: " + string.Join(", ", parts);
        }
    }

    /// <summary>The Location's sky darkness and where it comes from, for Settings, Sites (#107): "Bortle 6 (manual); the file has none".</summary>
    public string? SkyDarknessText => _conditions?.Lines.FirstOrDefault(l => l.Label == "Sky darkness")?.Value;

    /// <summary>The night graphic of the Conditions stage, with the selected target in it when there is one.</summary>
    public Keogram? NightKeogram => _result is null || _conditions is null ? null : Keogram.For(_result, _selectedPick);

    /// <summary>The week strip of the Conditions stage; choosing a night plans that night.</summary>
    public IReadOnlyList<WeekNightViewModel> WeekNights { get => _weekNights; private set { if (Set(ref _weekNights, value)) { Raise(nameof(HasWeekStrips)); Raise(nameof(HasWeekModels)); Raise(nameof(WeekGustNote)); } } }

    /// <summary>Weather's week ahead (#235) shows while at least one night has a forecast to draw.</summary>
    public bool HasWeekStrips => _weekNights.Any(n => n.Row.Strip is not null);

    /// <summary>"No gust data" said once for the week ahead (#398), not on every row; null when every night has gusts.</summary>
    public string? WeekGustNote
    {
        get
        {
            var strips = _weekNights.Select(n => n.Row.Strip).Where(s => s is not null).ToList();
            var without = strips.Count(s => s!.NoGusts);
            return without == 0 ? null : without == strips.Count ? "The forecast gives no gust data for these nights." : $"The forecast gives no gust data for {without} of {strips.Count} nights.";
        }
    }

    /// <summary>A week-ahead row shows the other models (#237), so the Open-Meteo credit goes under the rows.</summary>
    public bool HasWeekModels => _weekNights.Any(n => n.Row.Strip is { Models.Count: > 0 });

    /// <summary>The credit Open-Meteo's licence asks for beside its data, and where it links to.</summary>
    public static string ModelsCredit => Planner.Weather.OpenMeteoClient.Attribution;

    public static Uri ModelsLink { get; } = new(Planner.Weather.OpenMeteoClient.Link);

    public string? WeekNote { get => _weekNote; private set => Set(ref _weekNote, value); }

    /// <summary>The one line at the top of Conditions: rating, clear stretch, modes, warnings and the best target.</summary>
    public string? VerdictText { get => _verdictText; private set => Set(ref _verdictText, value); }

    private string? _verdictText;

    /// <summary>The headline of Today: the rating word, the sentence after it and one line of weather warnings.</summary>
    public string? VerdictWord { get => _verdictWord; private set => Set(ref _verdictWord, value); }

    public string? VerdictSentence { get => _verdictSentence; private set => Set(ref _verdictSentence, value); }

    public string? WarningsLine { get => _warningsLine; private set => Set(ref _warningsLine, value); }

    /// <summary>A quiet line under the headline when something is missing, such as the forecast.</summary>
    public string? VerdictNote { get => _verdictNote; private set => Set(ref _verdictNote, value); }

    private string? _verdictNote;

    public IReadOnlyList<TonightTile> Tiles { get => _tiles; private set => Set(ref _tiles, value); }

    private IReadOnlyList<TonightTile> _tilesBase = Array.Empty<TonightTile>();
    private DateTime? _tilesAt;

    /// <summary>
    /// Puts a "now" mark on The night's bars at the moment the dial shows (its present or the hour pointed at, #388); null takes the marks
    /// off. A change that moves no mark leaves the tiles as they are, so pointing along an hour does not rebuild the list.
    /// </summary>
    public void ShowTilesAt(DateTime? atUtc)
    {
        _tilesAt = atUtc;
        var next = atUtc is { } at && _result is not null ? Tonight.WithNow(_tilesBase, _result, at) : _tilesBase;
        if (!next.SequenceEqual(_tiles))
            Set(ref _tiles, next, nameof(Tiles));
    }

    public IReadOnlyList<BestPickViewModel> BestPicks { get => _bestPicks; private set => Set(ref _bestPicks, value); }

    private string? _verdictWord, _verdictSentence, _warningsLine;
    private IReadOnlyList<TonightTile> _tiles = Array.Empty<TonightTile>();    private IReadOnlyList<BestPickViewModel> _bestPicks = Array.Empty<BestPickViewModel>();

    /// <summary>The three traffic-light signals of Today and the picked target's availability through the night.</summary>
    public IReadOnlyList<TrafficScore> Signals
    {
        get => _signals;
        private set
        {
            if (!Set(ref _signals, value))
                return;
            Raise(nameof(PickTargetSignal));
            Raise(nameof(PickWeather));
        }
    }

    public AvailabilityStrip? Availability { get => _availability; private set => Set(ref _availability, value); }

    /// <summary>
    /// Pick's one signal (#261): the selected target's; Weather and Seeing are the same for every target and live on Today. Its value
    /// and colour are the target's Score, the same as its row and Today card (#276); the line under it keeps the usable hours.
    /// </summary>
    public TrafficScore? PickTargetSignal => _signals.FirstOrDefault(s => s.Label == "Target");

    /// <summary>The night's verdict and Weather score as a chip on Pick's Situation, the same as beside Preflight's heading (#261).</summary>
    public TrafficScore? PickWeather => _result is null ? null : PreflightScreen.NightChip(_result);

    private IReadOnlyList<TrafficScore> _signals = Array.Empty<TrafficScore>();
    private AvailabilityStrip? _availability;

    // ---- the Pick filter (PICK-010) ---------------------------------------------------------------------------------------------

    public IReadOnlyList<string> ModeFilterChoices { get; } = new[] { "All", "Narrowband", "Broadband", "Both modes" };

    /// <summary>Which rows the Pick list shows by mode tag; the rest of the app (Today, the sidebar) still sees every target.</summary>
    public string SelectedModeFilter
    {
        get => ModeFilters.Label(ModeFilters.FromLabel(_settings.ModeFilter));
        set
        {
            var filter = ModeFilters.FromLabel(value);
            var tag = filter switch { ModeFilter.Narrowband => "narrowband", ModeFilter.Broadband => "broadband", ModeFilter.Both => "both", _ => "all" };
            if (tag == _settings.ModeFilter)
                return;

            _settings = _settings.With(modeFilter: tag);
            Raise();
            ApplyModeFilter();
        }
    }

    private ModeFilter CurrentFilter => ModeFilters.FromLabel(_settings.ModeFilter);

    /// <summary>Re-lists the rows for the chosen filter without planning again; the selection stays if it is still listed, else the first row.</summary>
    private void ApplyModeFilter()
    {
        if (_result is null)
            return;

        // A filter hides rows; it never changes the current target (#124). A target it hides stays chosen, pinned at the top (#255).
        var keep = _selectedPick?.Id;
        Picks = CurrentFilter == ModeFilter.All && _allPicks is not null ? _allPicks : PickScreen.From(_result, _settings.PickListLength, CurrentFilter, keep);
        SelectedPick = Picks.Rows.FirstOrDefault(r => r.Id == keep) ?? _allPicks?.Rows.FirstOrDefault(r => r.Id == keep) ?? Picks.Rows.FirstOrDefault();
        Raise(nameof(ListSelection));
        RebuildSidebar();
    }

    // ---- the shell: sidebar, status bar and right panel -------------------------------------------------------------------------

    /// <summary>One line of the sidebar list: a recently opened target, or a project. Id is the target's identifier.</summary>
    public sealed record SidebarItem(string Id, string Title, string Detail, bool IsSelected, ParameterCommand Open)
    {
        /// <summary>What a screen reader announces for the row (#92).</summary>
        public string Spoken => $"{Title}, usable {Detail}";
    }

    /// <summary>
    /// The sidebar lists the targets worked on last: exported, made a favourite or given a project (#82). #127 asked for "Recent
    /// exports", but a favourite or a new project also adds a target, so the heading says what the list is.
    /// </summary>
    public string SidebarHeading => "Worked on recently";

    /// <summary>
    /// What the time beside each recent target is, as the heading of that column: the target's usable time on the planned night, the
    /// same hours the cards on Today show. "none" when the target is not usable that night.
    /// </summary>
    public string SidebarHoursHeading => IsTonight || _result is null ? "usable tonight" : $"usable {NightShort}";

    public IReadOnlyList<SidebarItem> SidebarItems { get => _sidebarItems; private set => Set(ref _sidebarItems, value); }

    /// <summary>
    /// Makes a target of the sidebar the current one and stays on the page in view (owner, 2026-10-31): on Today the keogram and the
    /// signals follow it, as when a Best card is chosen. A target not usable on the night is chosen too and marked so (#189). A line is
    /// a button, not a list selection: a list writes its old selection back when its lines are rebuilt, which undid the owner's choice.
    /// </summary>
    private void OpenSidebarItem(string id)
    {
        if (_allPicks?.Rows.FirstOrDefault(r => r.Id == id) is { } row)
            SelectedPick = row;
        else if (_result is not null && PickScreen.RowFor(_result, id) is { } unusable)
            SelectedPick = unusable;
        else
            StatusText = $"{id} is not in the catalogue.";
    }

    public string SidebarEmptyText => "Targets that are exported, made a favourite or worked on in a project are listed here.";

    public string WeatherStatus { get => _weatherStatus; private set => Set(ref _weatherStatus, value); }

    public string SeeingStatus { get => _seeingStatus; private set => Set(ref _seeingStatus, value); }

    /// <summary>The NINA connection (instances, on/off, last check); null when the app was started without one.</summary>
    public StationsViewModel? Stations { get; }

    /// <summary>What the status bar says about NINA: not set up, off, or the result of the last check.</summary>
    public string StationBarText => Stations?.StatusLine ?? "○ Station: not set up";

    /// <summary>The status bar's words after the device chip (#379): the station and what it said, without a leading mark.</summary>
    public string StationBarWords => Stations?.StatusWords ?? "Station: not set up";

    /// <summary>The NINA status's tooltip: the last check in full (#182).</summary>
    public string StationBarTip => Stations?.StatusTip is { Length: > 0 } tip ? tip : "Imaging stations: opens their section in Settings.";

    public string DataStatus => $"Folder: {Path.GetFileName(_dataFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))}";

    /// <summary>The NINA sequences exported into the data folder, newest first.</summary>
    public IReadOnlyList<string> RecentExports { get => _recentExports; private set => Set(ref _recentExports, value); }

    public string UserName { get; } = Environment.UserName;

    public string UserInitials => UserName.Length == 0 ? "?" : UserName[..Math.Min(2, UserName.Length)].ToUpperInvariant();

    /// <summary>The title of the top strip: the stage and the Night.</summary>
    public string HeaderTitle
    {
        get
        {
            // Short, so the current-target chip beside it fits (#124); Settings is a page of its own, not the stage under it (#132).
            if (IsSettingsOpen)
                return "Settings";
            if (Conditions is null || _result is null)
                return SelectedStage.Label;
            var night = LocalTime.Date(_result.Plan.Night.Night.LocalDate);
            return $"{SelectedStage.Label} · {night}";
        }
    }

    private string _weatherStatus = "○ MET Norway: off", _seeingStatus = "○ 7Timer seeing: off";
    private IReadOnlyList<SidebarItem> _sidebarItems = Array.Empty<SidebarItem>();
    private IReadOnlyList<string> _recentExports = Array.Empty<string>();
    private readonly Dictionary<string, string> _targetNames = new(StringComparer.Ordinal);
    private void RebuildSidebar()
    {
        SidebarItems = _settings.RecentTargets.Select(id =>
        {
            var row = _allPicks?.Rows.FirstOrDefault(r => r.Id == id);
            var name = row?.Name ?? (_targetNames.TryGetValue(id, out var known) ? known : _result is null ? "" : PickScreen.RowFor(_result, id)?.Name ?? "");
            var star = _result?.Favourites?.Contains(id) == true ? "★ " : "";
            return new SidebarItem(
                id, $"{star}{id} {name}".TrimEnd(), row is null ? "none" : row.Hours, _selectedPick?.Id == id, new ParameterCommand(_ => OpenSidebarItem(id)));
        }).ToList();
        Raise(nameof(SidebarHoursHeading));
    }

    /// <summary>
    /// Recent targets change only when the owner does something with a target (#82): exports it, makes it a favourite, or starts or
    /// changes its project. Browsing the list or the cards leaves them alone, so the sidebar does not reorder under the mouse.
    /// </summary>
    private void RememberSelected()
    {
        if (_selectedPick is { } row)
            RememberTarget(row);
    }

    private void RememberTarget(PickRow row)
    {
        _targetNames[row.Id] = row.Name;
        _settings = _settings.WithRecent(row.Id);
        RebuildSidebar();
    }

    private void RefreshStatusBar(PlanResult result)
    {
        var local = new LocalTime(result.Site.TimeZone);
        var asked = local.Clock(result.Now.UtcDateTime);

        // The forecast's issue time, and when Asterly last asked (#73): the forecast refreshes by itself every 30 minutes. A failed refresh
        // keeps the last good forecast in use and says so, until it is too old to rate a night (#485).
        string Line(string name, bool on, DateTime? updatedUtc, string? problem, bool got, bool kept, bool old = false)
        {
            if (!on)
                return $"○ {name}: off";
            var updated = updatedUtc is { } t ? $"updated {local.Issued(t, result.Now)}" : "in use";
            if (kept)
                return $"■ {name}: {updated}, refresh at {asked} failed ({problem}); " + (old ? "too old to rate a night" : "the last good forecast stays in use");
            if (got)
                return $"{(old ? "■" : "●")} {name}: {updated}, checked {asked}" + (old ? "; too old to rate a night" : "");
            return $"■ {name}: not available" + (problem is null ? "" : $" ({problem})");
        }

        WeatherStatus = Line("MET Norway", result.Forecast is not null, result.Forecast?.Snapshot?.IssuedAtUtc, result.Forecast?.Problem,
            result.Forecast?.Snapshot is not null, result.Forecast?.Kept == true, result.Forecast?.Snapshot?.IsOld == true);
        SeeingStatus = Line("7Timer seeing", result.Seeing is not null, result.Seeing?.Snapshot?.IssuedUtc, result.Seeing?.Problem,
            result.Seeing?.Snapshot is not null, result.Seeing?.Kept == true);

        RefreshDarkLeft();
        RefreshRecentExports();
        Raise(nameof(HeaderTitle));
    }

    /// <summary>
    /// The status bar's dark time left of the planned night (#142), from the engine at the app's clock. Worked out again on every
    /// minute's tick, so it counts down without a new plan; empty without a plan.
    /// </summary>
    public DarkLeftStatus? DarkLeft { get => _darkLeft; private set { if (Set(ref _darkLeft, value)) Raise(nameof(DarkLeftGauge)); } }

    /// <summary>The part of the dark still to come as a bar without a level: time left is not a judgement of the night.</summary>
    public TileGauge? DarkLeftGauge => DarkLeft is { } dark ? new TileGauge(dark.Fill, null, null) : null;

    private DarkLeftStatus? _darkLeft;

    private void RefreshDarkLeft()
    {
        var now = _clock().UtcDateTime;
        DarkLeft = _result is { } r ? DarkLeftLine.For(DarkTime.At(r.Plan.Night, now), r.Site.TimeZone, now) : null;
    }

    /// <summary>
    /// Today's Outputs: the exports for the shown night (the file name starts with its date), newest first. Read again after each
    /// export, so the list never says "No exports yet." next to a file just written (#119).
    /// </summary>
    private void RefreshRecentExports()
    {
        var exports = Path.Combine(_dataFolder, "exports");
        var night = _result?.Plan.Night.Night.LocalDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var files = Directory.Exists(exports) && night is not null
            ? new DirectoryInfo(exports).GetFiles($"{night}-*.json").OrderByDescending(f => f.LastWriteTimeUtc).Take(5).ToList()
            : new List<FileInfo>();
        RecentExports = files.Select(f => f.Name).ToList();
        RecentOutputs = files.Select(f => OutputOf(f, night!)).ToList();
    }

    /// <summary>
    /// One file of the Outputs card (#397): its name, the time it was written and whether it is older than the plan. It is older when
    /// the Flats or backup choice, or the template, changed in this session after it was written, or when the template, the target's
    /// project file, the Rig or the Site was saved after it.
    /// </summary>
    private OutputEntry OutputOf(FileInfo file, string night)
    {
        var rest = Path.GetFileNameWithoutExtension(file.Name)[(night.Length + 1)..];
        var pick = _result?.Plan.Picks.Where(p => rest.StartsWith(p.Target.Id, StringComparison.OrdinalIgnoreCase)).OrderByDescending(p => p.Target.Id.Length).FirstOrDefault();
        var changedInSession = _written is { } w && w.Path == file.FullName
            && (!Equals(w.Flats, _userFlats) || w.Backup != _includeBackup || w.Template != EffectiveTemplatePath);

        var inputs = new List<string>();
        if (NinaTemplateFile.Inspect(_dataFolder, EffectiveTemplatePath).Path is { Length: > 0 } template)
            inputs.Add(template);
        if (pick?.Project?.Name is { Length: > 0 } project)
            inputs.Add(Path.Combine(_dataFolder, "projects", project + ".json"));
        if (_selectedRig is { Length: > 0 } rig && rig != NoRig)
            inputs.Add(Path.Combine(_dataFolder, "rigs", rig + ".json"));
        if (_selectedSite is { Length: > 0 } site)
            inputs.Add(Path.Combine(_dataFolder, "sites", site + ".json"));
        var newer = inputs.Any(p => File.Exists(p) && File.GetLastWriteTime(p) > file.LastWriteTime);
        return new OutputEntry(file.Name, file.FullName, file.LastWriteTime.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            changedInSession || newer);
    }

    private IReadOnlyList<OutputEntry> _recentOutputs = Array.Empty<OutputEntry>();

    /// <summary>The same files with their time and the older-than-the-plan mark, for the Outputs card (#397).</summary>
    public IReadOnlyList<OutputEntry> RecentOutputs { get => _recentOutputs; private set => Set(ref _recentOutputs, value); }

    /// <summary>Opens the exports folder with the clicked file selected (#397).</summary>
    public ParameterCommand OpenOutputCommand => _openOutput ??= new ParameterCommand(p =>
    {
        if (p is string path)
            OpenFolder(Path.GetDirectoryName(path)!, path);
    });

    private ParameterCommand? _openOutput;

    // ---- project management on Pick and Frame (docs/project-management.md) ----------------------------------------------------

    public IReadOnlyList<string> StartStateChoices { get; } = new[] { "Planned", "Active" };

    public IReadOnlyList<string> StartModeChoices { get; } = new[] { "Automatic", "Narrowband", "Broadband", "Both" };

    public IReadOnlyList<string> FramingChoices { get; } = new[] { "Single frame", "Mosaic" };

    public string StartState { get => _startState; set => Set(ref _startState, value); }

    public string StartMode { get => _startMode; set => Set(ref _startMode, value); }

    public string StartFraming { get => _startFraming; set => Set(ref _startFraming, value); }

    public string? StartStatus { get => _startStatus; private set => Set(ref _startStatus, value); }

    /// <summary>The target selected on Pick has no project yet, so one can be started for it.</summary>
    public bool CanStartProject => _selectedPick is { ProjectName: null };

    public bool HasProjectForSelected => _selectedPick?.ProjectName is not null;

    public string? SelectedProjectName => _selectedPick?.ProjectName;

    /// <summary>Saving a framing needs a project to save it into and a rig to compute the mosaic from.</summary>
    public bool CanSaveFraming => HasProjectForSelected && _selectedRig is not null and not NoRig;

    public string SelectedFramingChoice
    {
        get => _framingChoice;
        set
        {
            if (Set(ref _framingChoice, value))
                RaiseFramingEdits();
        }
    }

    /// <summary>The mode the project keeps; the choice above differs from it until Save.</summary>
    private string? SavedFramingChoice => _selectedPick is { ProjectName: not null } chosen ? (chosen.ProjectIsMosaic ? "Mosaic" : "Single frame") : null;

    /// <summary>
    /// The Framing card (#260) has one set of changes: the mode and, for a single frame, its centre and angle. Save keeps them all,
    /// Undo puts them all back.
    /// </summary>
    public bool FramingChanged => CanSaveFraming
        && (SavedFramingChoice != _framingChoice || ShowPlacementForm && FramePlacement.IsChanged || ShowMosaicForm && MosaicSettings.IsChanged);

    /// <summary>Centre and angle are placed for a single frame only; a mosaic, chosen or kept, has its panels instead.</summary>
    public bool ShowPlacementForm => FramePlacement.IsAvailable && _framingChoice == "Single frame";

    /// <summary>The mosaic's panels, overlap and angle are set once the project keeps a mosaic (#303); choosing Mosaic is saved first.</summary>
    public bool ShowMosaicForm => MosaicSettings.IsAvailable && _framingChoice == "Mosaic" && SavedFramingChoice == "Mosaic";

    /// <summary>The Framing card's heading (#389, #383): unsaved while Save is enabled, "Saved ✓" right after saving, else what is kept.</summary>
    public string FramingHeading => FramingChanged
        ? "Unsaved framing changes"
        : _framingJustSaved ? "Saved ✓" : $"Framing saved with the project for {CurrentTargetText}";

    private bool _framingJustSaved;

    /// <summary>The Framing tab carries a dot while it holds unsaved changes, on any page it is seen from (#389).</summary>
    public bool FramingHasDot => FramingChanged;

    /// <summary>The question asked when another target would replace unsaved framing changes (#389).</summary>
    public bool HasFramingPrompt => _pendingPick is not null;

    public string? FramingPromptText => _pendingPick is { } next
        ? $"Save framing changes for {CurrentTargetText} before opening {PickLabel(next)}?"
        : null;

    private static string PickLabel(PickRow row) => $"{row.ShownId} {row.Name}".TrimEnd();

    private PickRow? _pendingPick;

    /// <summary>
    /// What the asked-for switch does once answered (#426): a Today card or Pick › also changes the filter or the page, and that waits
    /// for Save or Discard too, so Cancel leaves the page, the filter and the selection as they were. Null: just select the target.
    /// </summary>
    private Action? _pendingOpen;

    private void SetPending(PickRow? row, Action? open = null)
    {
        _pendingPick = row;
        _pendingOpen = row is null ? null : open;
        Raise(nameof(HasFramingPrompt));
        Raise(nameof(FramingPromptText));
        Raise(nameof(ListSelection));
    }

    /// <summary>Save, then open the target that was asked for (#389). A save that failed leaves the question closed and the edits in place.</summary>
    public AsyncRelayCommand SaveFramingAndOpenCommand => _saveFramingAndOpen ??= new AsyncRelayCommand(async () =>
    {
        var (next, open) = (_pendingPick, _pendingOpen);
        SetPending(null);
        await SaveFramingEditsAsync();
        if (next is not null && !FramingChanged)
            OpenPending(next, open);
    });

    private void OpenPending(PickRow next, Action? open)
    {
        if (open is not null)
            open();
        else
            SelectedPick = Picks?.Rows.FirstOrDefault(r => r.Id == next.Id) ?? next;
    }

    /// <summary>
    /// Asks before a switch from Today, the sidebar or Projects replaces unsaved framing changes (#426); true when it asked, and
    /// <paramref name="open"/> then runs on Save or Discard.
    /// </summary>
    private bool AsksBeforeSwitch(PickRow row, Action open)
    {
        if (!FramingChanged || row.Id == _selectedPick?.Id)
            return false;
        SetPending(row, open);
        return true;
    }

    private AsyncRelayCommand? _saveFramingAndOpen;

    /// <summary>Drop the edits and open the target that was asked for (#389).</summary>
    public ParameterCommand DiscardFramingCommand => _discardFraming ??= new ParameterCommand(_ =>
    {
        var (next, open) = (_pendingPick, _pendingOpen);
        SetPending(null);
        UndoFramingCommand.Execute(null);
        if (next is not null)
            OpenPending(next, open);
    });

    private ParameterCommand? _discardFraming;

    /// <summary>Cancel: close the question and keep the current target, its page and its edits (#389, #426).</summary>
    public ParameterCommand StayOnFramingCommand => _stayOnFraming ??= new ParameterCommand(_ => SetPending(null));

    private ParameterCommand? _stayOnFraming;

    public ParameterCommand UndoFramingCommand => _undoFraming ??= new ParameterCommand(_ =>
    {
        if (SavedFramingChoice is { } saved)
            SelectedFramingChoice = saved;
        FramePlacement.RevertCommand.Execute(null);
        MosaicSettings.RevertCommand.Execute(null);
        FramingStatus = null;
    });

    private ParameterCommand? _undoFraming;

    private void RaiseFramingEdits()
    {
        if (FramingChanged)
            _framingJustSaved = false;
        Raise(nameof(FramingChanged));
        Raise(nameof(FramingHeading));
        Raise(nameof(FramingHasDot));
        Raise(nameof(FrameDetailLines));
        Raise(nameof(ShowPlacementForm));
        Raise(nameof(ShowMosaicForm));
        Raise(nameof(ShowPictureLock));
    }

    /// <summary>
    /// The Framing tab's text (#260, #286): only what its cards and picture lack. The framing and mode lines are the Fit, Fill and Mode
    /// cards; the field of view and the target size are the picture's labels; the flip is Situation's named line.
    /// </summary>
    public IReadOnlyList<string> FrameDetailLines =>
        SelectedFrameDetail.Where(l => !new[] { "Framing: ", "Mode: ", "Frame centre: ", "Meridian: ", "Field of view: ", "Target size: ", "After the flip" }
            .Any(head => l.StartsWith(head, StringComparison.Ordinal))).Select(AngleLine).ToList();

    /// <summary>
    /// The angle line carries the field's own name (#389: "Polaris rotation" or "NINA camera angle", not "Camera angle") and, while the
    /// single frame's fields hold a draft, the draft's number marked unsaved, so the line and the field never disagree.
    /// </summary>
    private string AngleLine(string line)
    {
        const string mosaicHead = "Mosaic camera angle: ";
        if (line.StartsWith(mosaicHead, StringComparison.Ordinal))
            return ShowMosaicForm && MosaicSettings.IsChanged && MosaicSettings.CameraAngle is { } grid
                ? $"Mosaic camera angle: {grid.ToString("0", System.Globalization.CultureInfo.InvariantCulture)} degrees (unsaved; the panels are not exported)"
                : line;

        const string head = "Camera angle: ";
        if (!line.StartsWith(head, StringComparison.Ordinal))
            return line;

        var name = CameraAngleTitle.Replace(" (degrees)", "");
        return ShowPlacementForm && FramePlacement.IsChanged && FramePlacement.CameraAngle is { } angle
            ? $"{name}: {angle.ToString("0", System.Globalization.CultureInfo.InvariantCulture)} degrees (unsaved; computed {FramePlacement.ComputedAngle.ToString("0", System.Globalization.CultureInfo.InvariantCulture)})"
            : name + ": " + line[head.Length..];
    }

    /// <summary>The Mode card's large word (#286): "Single frame", "Mosaic, 4 panels".</summary>
    public string? FrameModeHead => SelectedFrame?.ModeText.Split("; ")[0];

    /// <summary>One square per panel of the Mode card's head, a single frame being one (#386): the mode drawn, not only said.</summary>
    public IReadOnlyList<int> FrameModePanels
    {
        get
        {
            var digits = new string((FrameModeHead ?? "").Where(char.IsDigit).ToArray());
            return Enumerable.Range(0, int.TryParse(digits, out var n) ? Math.Clamp(n, 1, 12) : 1).ToList();
        }
    }

    /// <summary>What the Mode card adds small under it, "a mosaic is suggested"; null when there is nothing to add.</summary>
    public string? FrameModeNote => SelectedFrame?.ModeText.Split("; ") is { Length: > 1 } parts ? parts[1] : null;

    public string? FramingStatus { get => _framingStatus; private set => Set(ref _framingStatus, value); }

    public AsyncRelayCommand StartProjectCommand { get; private set; } = null!;

    /// <summary>The selected target is one of the owner's favourites (a star on Pick; +6 on the Score).</summary>
    public bool SelectedIsFavourite => _selectedPick?.IsFavourite == true;

    public string FavouriteButtonText => SelectedIsFavourite ? "★ Remove from favourites" : "☆ Add to favourites";

    public AsyncRelayCommand ToggleFavouriteCommand { get; private set; } = null!;

    /// <summary>"↑ moved from 2 to 1" after a favourite moved the current target's row (#396); cleared when another target is chosen.</summary>
    public string? FavouriteMoveText { get => _favouriteMoveText; private set => Set(ref _favouriteMoveText, value); }

    private string? _favouriteMoveText, _lastSelectedId;

    private async Task ToggleFavouriteAsync()
    {
        if (_selectedPick is not { } row)
            return;

        try
        {
            RememberTarget(row);
            var placeBefore = row.Place;
            FavouritesFile.Set(_dataFolder, row.Id, !row.IsFavourite);
            await RefreshAsync();
            // #396: a favourite changes the Score, so the row can move under the cursor; say where it went, beside the button.
            FavouriteMoveText = _selectedPick is { Id: var movedId, Place: var placeAfter } && movedId == row.Id && placeAfter != placeBefore && placeBefore > 0 && placeAfter > 0
                ? $"{(placeAfter < placeBefore ? "↑" : "↓")} moved from {placeBefore} to {placeAfter}"
                : null;
            Raise(nameof(ListSelection));
        }
        catch (DataFileException ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    /// <summary>Optional name for a project about to be started; empty means the target's identifier.</summary>
    public string StartName { get => _startName; set => Set(ref _startName, value); }

    public IReadOnlyList<string> EditStateChoices { get; } = new[] { "Idea", "Planned", "Active", "Paused", "Complete", "Archived" };

    public string EditState
    {
        get => _editState;
        set
        {
            if (Set(ref _editState, value))
                RaiseProjectChanges();
        }
    }

    public string? ProjectStatus { get => _projectStatus; private set => Set(ref _projectStatus, value); }

    /// <summary>Every goal hour of an Active project is reached: the screen suggests Complete, it never sets it.</summary>
    public bool ProjectCompleteHint => _selectedPick?.ProjectCompleteSuggested == true;

    /// <summary>One Save for the whole card (#84): the state, the goals and the progress; nothing is written before it.</summary>
    public AsyncRelayCommand SaveProjectCommand { get; private set; } = null!;

    /// <summary>Existing frames from folders on the Project tab (#310).</summary>
    public ExistingFramesViewModel ExistingFrames { get; private set; } = null!;

    /// <summary>Puts the card back to what the project holds.</summary>
    public ParameterCommand RevertProjectCommand { get; private set; } = null!;

    public AsyncRelayCommand ArchiveCommand { get; private set; } = null!;

    /// <summary>Something on the card differs from the project: Save and Revert show, with what is unsaved.</summary>
    public bool ProjectHasChanges => ProjectChanges.Count > 0;

    public IReadOnlyList<string> ProjectChanges
    {
        get
        {
            var parts = new List<string>();
            if (HasProjectForSelected && _editState != _stateBase)
                parts.Add("state");
            if (_projectFilters.Any(r => r.GoalChanged))
                parts.Add("goals");
            if (_projectFilters.Any(r => r.ProgressChanged))
                parts.Add("progress");
            return parts;
        }
    }

    public string ProjectChangesText => $"Unsaved changes: {string.Join(", ", ProjectChanges)}.";

    /// <summary>The save bar says "Saved ✓" right after a save and nothing else changed since (#383), as the Framing card does.</summary>
    public bool ProjectSavedMark => _projectJustSaved && !ProjectHasChanges;

    private bool _projectJustSaved;

    private void RaiseProjectChanges()
    {
        if (ProjectHasChanges)
            _projectJustSaved = false;
        Raise(nameof(ProjectHasChanges));
        Raise(nameof(ProjectSavedMark));
        Raise(nameof(ProjectChangesText));
    }

    private string _startName = "", _editState = "Planned", _stateBase = "Planned";
    private string? _projectStatus;

    /// <summary>The Rig's filter names in its order; none without a Rig.</summary>
    private IReadOnlyList<string> RigFilterNames => _result?.Rig?.Filters.Select(f => f.Name).ToList() ?? (IReadOnlyList<string>)Array.Empty<string>();

    /// <summary>Fills the Project card from the selected target's project, and the start form from the Rig (#84).</summary>
    private void RebuildProjectCard()
    {
        StartRows = RigFilterNames.Select(f => new ProjectFilterRowViewModel(f, null, null, null, () => { })).ToList();
        ExistingFrames?.Load(_selectedPick?.ProjectName);
        if (_selectedPick is not { ProjectName: not null } edited)
        {
            ProjectFilters = Array.Empty<ProjectFilterRowViewModel>();
            RaiseProjectChanges();
            return;
        }

        _editState = _stateBase = char.ToUpperInvariant(edited.ProjectState![0]) + edited.ProjectState[1..];
        Raise(nameof(EditState));
        var goals = ProjectGoals.Parse(edited.ProjectGoals).Goals;
        var progress = edited.Project?.Rows ?? Array.Empty<ProjectProgressRow>();
        ProjectFilters = RigFilterNames.Concat(goals.Select(g => g.Filter)).Distinct(StringComparer.Ordinal)
            .Select(f => new ProjectFilterRowViewModel(
                f, goals.FirstOrDefault(g => g.Filter == f)?.Hours, progress.FirstOrDefault(p => p.Filter == f), ResetProgressAsync, RaiseProjectChanges))
            .ToList();
        RaiseProjectChanges();
    }

    /// <summary>
    /// Writes what changed on the card (#84): state and goals into the project file in one change, then hand-set progress as overrides
    /// (never into the file, DATA-003). A refused change writes nothing and says why.
    /// </summary>
    private async Task SaveProjectAsync()
    {
        if (_selectedPick is not { ProjectName: { } name } || !ProjectHasChanges)
            return;

        var changes = ProjectChanges;
        var stateChanged = changes.Contains("state");
        var goalsChanged = changes.Contains("goals");
        var progress = _projectFilters.Where(r => r.ProgressChanged).ToList();
        try
        {
            RememberSelected();
            var warnings = new List<string>();
            if (stateChanged || goalsChanged)
            {
                var goals = _projectFilters.Where(r => r.HasGoal).Select(r => new HourGoal(r.Filter, (double)r.Goal!.Value)).ToList();
                var rig = _selectedRig is null or NoRig ? null : _selectedRig;
                var outcome = ProjectsService().Change(name, new ProjectChange(
                    State: stateChanged ? Enum.Parse<ProjectState>(_editState) : null, Goals: goalsChanged ? goals : null), rig);
                warnings.AddRange(outcome.Warnings);
            }

            foreach (var row in progress)
                OverrideFile.SetProgress(_dataFolder, name, row.Filter, (double)row.Progress!.Value);

            var target = CurrentTargetText;
            await RefreshAsync();
            RebuildProjectCard();
            // The project goes by its target in the UI, never by its file name (#127).
            ProjectStatus = $"Saved the project for {target} ({string.Join(", ", changes)})." + string.Concat(warnings.Select(w => " Warning: " + w));
            _projectJustSaved = true;
            Raise(nameof(ProjectSavedMark));
        }
        catch (Exception ex) when (ex is DataFileException or IOException or UnauthorizedAccessException)
        {
            ProjectStatus = "Nothing was saved: " + ex.Message;
        }
    }

    private async Task ChangeProjectAsync(Func<ProjectService, string, ProjectOutcome> change, Func<ProjectOutcome, string> said)
    {
        if (_selectedPick is not { ProjectName: { } name })
            return;

        try
        {
            RememberSelected();
            var outcome = change(ProjectsService(), name);
            await RefreshAsync();
            ProjectStatus = said(outcome) + string.Concat(outcome.Warnings.Select(w => " Warning: " + w));
        }
        catch (DataFileException ex)
        {
            ProjectStatus = ex.Message;
        }
    }

    private async Task ArchiveAsync()
    {
        if (_selectedPick is not { ProjectName: { } name })
            return;

        ProjectState previous;
        try
        {
            previous = ProjectFile.Load(_dataFolder, name).State;
        }
        catch (DataFileException ex)
        {
            ProjectStatus = ex.Message;
            return;
        }

        var target = CurrentTargetText;
        await ChangeProjectAsync((service, n) => service.Archive(n), _ => $"Archived the project for {target}; its file stays in the projects folder.");
        // #392: the message offers Undo, which puts the state back that the project had.
        SetArchivedUndo(ProjectFile.Load(_dataFolder, name).State == ProjectState.Archived ? (name, previous, target) : null);
        RebuildProjects();
    }

    private (string Name, ProjectState Previous, string Target)? _archivedUndo;

    private void SetArchivedUndo((string Name, ProjectState Previous, string Target)? undo)
    {
        _archivedUndo = undo;
        Raise(nameof(CanUndoArchive));
    }

    /// <summary>The last Archive can be taken back from its message (#392).</summary>
    public bool CanUndoArchive => _archivedUndo is not null;

    public AsyncRelayCommand UndoArchiveCommand => _undoArchive ??= new AsyncRelayCommand(async () =>
    {
        if (_archivedUndo is not { } undo)
            return;

        SetArchivedUndo(null);
        await RestoreProjectAsync(undo.Name, undo.Previous, undo.Target);
    });

    private AsyncRelayCommand? _undoArchive;

    /// <summary>Puts an archived project back in a state (#392): Undo gives the state it had, Restore on the archived list gives Planned.</summary>
    private async Task RestoreProjectAsync(string name, ProjectState state, string targetText)
    {
        try
        {
            RememberSelected();
            ProjectsService().Change(name, new ProjectChange(State: state), _selectedRig is null or NoRig ? null : _selectedRig);
            await RefreshAsync();
            ProjectStatus = $"Restored the project for {targetText} as {state}.";
            ArchivedStatus = ProjectStatus;
        }
        catch (DataFileException ex)
        {
            ProjectStatus = ArchivedStatus = ex.Message;
        }

        RebuildProjects();
    }

    /// <summary>The archived projects, listed on Projects behind the Archived choice with a Restore each (#392).</summary>
    public IReadOnlyList<ArchivedProjectViewModel> ArchivedProjects { get => _archivedProjects; private set => Set(ref _archivedProjects, value); }

    private IReadOnlyList<ArchivedProjectViewModel> _archivedProjects = Array.Empty<ArchivedProjectViewModel>();

    public bool HasArchived => _archivedProjects.Count > 0;

    public string ArchivedLabel => $"Archived ({_archivedProjects.Count})";

    public string? ArchivedStatus { get => _archivedStatus; private set => Set(ref _archivedStatus, value); }

    private string? _archivedStatus;

    /// <summary>Projects shows the archived projects in place of the cards.</summary>
    public bool ShowArchived
    {
        get => _showArchived;
        set
        {
            if (Set(ref _showArchived, value && HasArchived))
                Raise(nameof(ShowProjectCards));
        }
    }

    private bool _showArchived;

    public bool ShowProjectCards => !_showArchived;

    private void RebuildArchived()
    {
        if (!IsProjectsStage)
            return;

        try
        {
            var archived = ProjectFile.LoadAll(_dataFolder).Where(p => p.State == ProjectState.Archived).ToList();
            var catalogue = archived.Count == 0 ? new List<Target>() : PlanService.Catalogue(_catalogueFolder, out _, out _);
            ArchivedProjects = archived.Select(p =>
            {
                var target = catalogue.FirstOrDefault(c => c.Id == p.TargetId);
                var label = target?.Name is { Length: > 0 } name ? $"{p.TargetId} {name}" : p.TargetId;
                return new ArchivedProjectViewModel(label, () => RestoreProjectAsync(p.Name, ProjectState.Planned, label));
            }).ToList();
        }
        catch (DataFileException)
        {
            ArchivedProjects = Array.Empty<ArchivedProjectViewModel>();
        }

        Raise(nameof(HasArchived));
        Raise(nameof(ArchivedLabel));
        if (_showArchived && !HasArchived)
            ShowArchived = false;
    }

    public AsyncRelayCommand SaveFramingCommand { get; private set; } = null!;

    private string _startState = "Planned", _startMode = "Automatic", _startFraming = "Single frame", _framingChoice = "Single frame";
    private string? _startStatus, _framingStatus;

    /// <summary>A Site file for Site's comparison (#219); null when it cannot be read.</summary>
    private Site? LoadOtherSite(string name)
    {
        try
        {
            return SiteFile.Load(_dataFolder, name);
        }
        catch (DataFileException)
        {
            return null;
        }
    }

    private ProjectService ProjectsService() => new(_dataFolder, PlanService.Catalogue(_catalogueFolder, out _, out _));

    private async Task StartProjectAsync()
    {
        if (_selectedPick is not { ProjectName: null } row)
            return;

        var goals = StartRows.Where(r => r.HasGoal).Select(r => new HourGoal(r.Filter, (double)r.Goal!.Value)).ToList();
        try
        {
            var state = StartState == "Active" ? ProjectState.Active : ProjectState.Planned;
            ImagingModeChoice? mode = StartMode switch
            {
                "Narrowband" => ImagingModeChoice.Narrowband, "Broadband" => ImagingModeChoice.Broadband, "Both" => ImagingModeChoice.Both, _ => null,
            };
            var framing = StartFraming == "Mosaic" ? FramingMode.Mosaic : FramingMode.SingleFrame;
            var rig = _selectedRig is null or NoRig ? null : _selectedRig;

            RememberTarget(row);
            var outcome = ProjectsService().Start(row.Id, string.IsNullOrWhiteSpace(StartName) ? null : StartName.Trim(), state, goals, mode, framing, rig);
            await RefreshAsync();
            StartStatus = $"Started the project for {PickLabel(row)}." + string.Concat(outcome.Warnings.Select(w => " Warning: " + w));
        }
        catch (DataFileException ex)
        {
            StartStatus = ex.Message;
        }
    }

    /// <summary>The Framing card's Save (#260): the placed frame first, as the mode's save plans again and reloads the frame.</summary>
    private async Task SaveFramingEditsAsync()
    {
        var modeChanged = SavedFramingChoice != _framingChoice;
        MosaicSettings.Forget();
        if (ShowPlacementForm && FramePlacement.IsChanged)
            await FramePlacement.SaveAsync();
        if (ShowMosaicForm && MosaicSettings.IsChanged && MosaicSettings.Draft is { } draft)
            await ChangeMosaicAsync(name => ProjectsService().SaveMosaic(
                name, _selectedRig!, draft, DateOnly.FromDateTime(_clock().UtcDateTime), MosaicSettings.IsMoved ? MosaicSettings.Centre : null));
        if (modeChanged)
            await SaveFramingAsync();
        _framingJustSaved = !FramingChanged;
        RaiseFramingEdits();
    }

    private Task ResetMosaicAsync()
    {
        MosaicSettings.Forget();
        return ChangeMosaicAsync(name => ProjectsService().ResetMosaic(name, _selectedRig!, DateOnly.FromDateTime(_clock().UtcDateTime)));
    }

    /// <summary>Keeps or resets the mosaic lock, plans again so the picture is fetched for the new extent, and says what it did.</summary>
    private async Task ChangeMosaicAsync(Func<string, ProjectOutcome> change)
    {
        if (_selectedPick is not { ProjectName: { } name } || _selectedRig is null or NoRig)
            return;

        try
        {
            RememberSelected();
            var outcome = change(name);
            await RefreshAsync();
            FramingStatus = string.Join(" ", (outcome.Notes ?? Array.Empty<string>()).Concat(outcome.Warnings.Select(w => "Warning: " + w)));
        }
        catch (DataFileException ex)
        {
            FramingStatus = ex.Message;
        }
    }

    private async Task SaveFramingAsync()
    {
        if (_selectedPick is not { ProjectName: { } name } || _selectedRig is null or NoRig)
            return;

        try
        {
            var mode = SelectedFramingChoice == "Mosaic" ? FramingMode.Mosaic : FramingMode.SingleFrame;
            RememberSelected();
            var outcome = ProjectsService().SaveFraming(name, mode, _selectedRig, DateOnly.FromDateTime(_clock().UtcDateTime));
            await RefreshAsync();
            FramingStatus = $"Saved the framing of project '{name}' ({SelectedFramingChoice.ToLowerInvariant()}). "
                + string.Join(" ", (outcome.Notes ?? Array.Empty<string>()).Concat(outcome.Warnings.Select(w => "Warning: " + w)));
        }
        catch (DataFileException ex)
        {
            FramingStatus = ex.Message;
        }
    }

    private void RebuildBestPicks()
    {
        if (_result is null || _allPicks is null)
            return;

        Signals = SignalsWithSky(Tonight.Scores(_result, _selectedPick));
        Availability = Tonight.Availability(_selectedPick);

        var selected = _selectedPick?.Id;
        BestPicks = Tonight.Best(_result, _allPicks)
            .Select(b => new BestPickViewModel(b, _allPicks.Rows.First(r => r.Id == b.Id), b.Id == selected, SelectOnToday, OpenPick,
                _readyForExport.Contains(b.Id), OpenExport))
            .ToList();
        // #381: with no target the dead end gets a way out, a button to the next good night of the week.
        _nextGoodNight = BestPicks.Count > 0 ? null : Tonight.NextGoodNightRow(WeekScreen.From(_result), _result.Plan.Night.Night.LocalDate);
        Raise(nameof(HasNextGoodNight));
        Raise(nameof(ShowExportGoToNight));
        Raise(nameof(NextGoodNightText));
        Raise(nameof(ShowTargetsGoToNight));
        NoTargetsNote = BestPicks.Count > 0
            ? null
            : (IsTonight ? "Nothing to image tonight" : $"Nothing to image on {NightShort}") 
              + (_allPicks.Rows.Count > 0 ? ": no target the Rig has a filter for has a clear window. " : ": no target has a clear window. ")
              + Tonight.NextGoodNight(WeekScreen.From(_result), _result.Plan.Night.Night.LocalDate);
    }

    /// <summary>The best targets whose Preflight passes every check that could run (#262); worked out when the plan, the template or NINA changes.</summary>
    private IReadOnlySet<string> _readyForExport = new HashSet<string>();

    private void UpdateExportReadiness()
    {
        var ready = new HashSet<string>();
        if (_result is { } result && _allPicks is not null)
        {
            var context = PreflightContext.Load(_dataFolder, EffectiveTemplatePath, _clock(), Stations?.Filters, Stations?.ActiveStation?.Info, Stations?.Reach ?? StationReach.Unknown);
            foreach (var best in Tonight.Best(result, _allPicks))
                if (result.Plan.Picks.FirstOrDefault(p => p.Target.Id == best.Id) is { } pick && PreflightScreen.For(result, pick, context).AllChecksPass)
                    ready.Add(best.Id);
        }

        _readyForExport = ready;
        RebuildBestPicks();
    }

    /// <summary>A Today card's Export (#262): the target becomes the current one and its Export opens.</summary>
    private void OpenExport(PickRow row)
    {
        if (AsksBeforeSwitch(row, () => OpenExport(row)))
            return;
        SelectOnToday(row);
        SelectedStage = Stages.First(s => s.Name == "Export");
    }

    /// <summary>Said in place of the best targets when none has usable time under the forecast (#77), with the next good night.</summary>
    private WeekNightRow? _nextGoodNight;

    public bool HasNextGoodNight => _nextGoodNight is not null;

    /// <summary>"Go to Sun 22 Nov ›" on Today and on the empty Targets page (#381).</summary>
    public string NextGoodNightText => _nextGoodNight is { } night ? $"Go to {night.DateLabel} ›" : "";

    /// <summary>The empty Targets page shows the same button; a filter that merely hides every row of a night with targets does not.</summary>
    public bool ShowTargetsGoToNight => HasNextGoodNight && Picks?.Empty is not null;

    /// <summary>The same way out on Export when the night has no target to export.</summary>
    public bool ShowExportGoToNight => HasNextGoodNight && _selectedPick is null;

    public AsyncRelayCommand GoToNextGoodNightCommand => _goToNextGoodNight ??= new AsyncRelayCommand(() =>
        _nextGoodNight is { } night ? PlanNightAsync(night.Date) : Task.CompletedTask);

    private AsyncRelayCommand? _goToNextGoodNight;

    public string? NoTargetsNote { get => _noTargetsNote; private set => Set(ref _noTargetsNote, value); }

    private string? _noTargetsNote;

    /// <summary>Chooses a target on Today (the keogram follows) and stays on the stage.</summary>
    private void SelectOnToday(PickRow row)
    {
        if (AsksBeforeSwitch(row, () => SelectOnToday(row)))
            return;
        if (Picks is not null && Picks.Rows.All(r => r.Id != row.Id))
            SelectedModeFilter = "All";

        SelectedPick = Picks?.Rows.FirstOrDefault(r => r.Id == row.Id) ?? row;
    }

    private void OpenPick(PickRow row)
    {
        if (AsksBeforeSwitch(row, () => OpenPick(row)))
            return;
        // A target the filter hides (pinned or not, #255) is shown by switching the filter back to All; the list then holds it.
        if (Picks is not null && (Picks.Rows.All(r => r.Id != row.Id) || Picks.PinnedId == row.Id))
            SelectedModeFilter = "All";

        SelectedPick = Picks?.Rows.FirstOrDefault(r => r.Id == row.Id) ?? row;
        SelectedStage = Stages[1];
    }

    private IReadOnlyList<WeekNightViewModel> _weekNights = Array.Empty<WeekNightViewModel>();
    private string? _weekNote;

    private async Task PlanNightAsync(DateOnly date)
    {
        SelectedDate = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        await RefreshAsync();
    }

    public PickScreen? Picks
    {
        get => _picks;
        private set
        {
            if (Set(ref _picks, value))
            {
                Raise(nameof(ListSelection));
                Raise(nameof(ShowTargetsGoToNight));
            }
        }
    }

    /// <summary>
    /// The list's selected row: the current target when the list holds it, else none (#124). Choosing a row makes it the current
    /// target; the list clearing its selection (a filter hid the row) does not clear the target.
    /// </summary>
    public PickRow? ListSelection
    {
        get => _selectedPick is { } chosen ? _picks?.Rows.FirstOrDefault(r => r.Id == chosen.Id) : null;
        set
        {
            if (value is not null)
                SelectedPick = value;
        }
    }

    /// <summary>The current target as the toolbar shows it on every stage (#124): the target Today, Pick, Frame, Preflight and Export use.</summary>
    public string CurrentTargetText => _selectedPick is { } p
        ? $"{p.ShownId} {p.Name}".TrimEnd() + (p.Rank == 0 ? " – not usable" : "")             // #189: kept on a night it is not usable
        : "No target chosen";

    public bool HasCurrentTarget => _selectedPick is not null;

    /// <summary>Opens the current target on Pick, from the toolbar chip.</summary>
    public ParameterCommand OpenCurrentTargetCommand => _openCurrentTarget ??= new ParameterCommand(_ =>
    {
        if (_selectedPick is { } chosen)
            OpenPick(chosen);
    });

    private ParameterCommand? _openCurrentTarget;

    /// <summary>The next step from a target's detail (#124): its Preflight.</summary>
    public ParameterCommand GoToPreflightCommand => _goToPreflight ??= new ParameterCommand(_ => SelectedStage = Stages.First(s => s.Name == "Preflight"));

    private ParameterCommand? _goToPreflight;

    /// <summary>The next step from Preflight (#124): the Export, at the top of the page instead of under the last check.</summary>
    public ParameterCommand GoToExportCommand => _goToExport ??= new ParameterCommand(_ => SelectedStage = Stages.First(s => s.Name == "Export"));

    private ParameterCommand? _goToExport;

    public PickRow? SelectedPick
    {
        get => _selectedPick;
        set
        {
            // #389: unsaved framing changes are asked about before another target replaces them; a null (nothing chosen) just clears.
            if (value is not null && FramingChanged && value.Id != _selectedPick?.Id)
            {
                SetPending(value);
                return;
            }

            if (!Set(ref _selectedPick, value))
                return;

            _framingJustSaved = false;

            // #255: a current target the filter hides is pinned at the top; choosing another target unpins it.
            if (_result is not null && _picks is not null && CurrentFilter != ModeFilter.All
                && (_picks.PinnedId is { } pinned ? pinned != value?.Id : value is not null && _picks.Rows.All(r => r.Id != value.Id)))
                Picks = PickScreen.From(_result, _settings.PickListLength, CurrentFilter, value?.Id);

            RebuildSidebar();                         // looking at a target is not working on it (#82): the list keeps its order
            Raise(nameof(ListSelection));
            Raise(nameof(CurrentTargetText));
            Raise(nameof(HasCurrentTarget));
            Raise(nameof(ShowPickPane));          // #381: no target, no detail with empty boxes
            Raise(nameof(ShowFramePane));
            Raise(nameof(SelectedPickDetail));
            Raise(nameof(HasPickDetail));
            Today.SelectTarget(_result, value);
            Season.Select(value?.Id);
            Raise(nameof(NightKeogram));
                        RebuildBestPicks();
            Raise(nameof(CanStartProject));
            Raise(nameof(SelectedIsFavourite));
            Raise(nameof(FavouriteButtonText));
            Raise(nameof(HasProjectForSelected));
            Raise(nameof(SelectedProjectName));
            Raise(nameof(CanSaveFraming));
            if (_selectedPick is { ProjectName: not null } chosen)
                SelectedFramingChoice = chosen.ProjectIsMosaic ? "Mosaic" : "Single frame";
            StartStatus = null;
            FramingStatus = null;
            ProjectStatus = null;
            if (value?.Id != _lastSelectedId)
                FavouriteMoveText = null;
            _lastSelectedId = value?.Id;
            SetArchivedUndo(null);
            _projectJustSaved = false;
            Raise(nameof(ProjectCompleteHint));
            RebuildProjectCard();
            Raise(nameof(SelectedTimeline));
            Raise(nameof(SelectedProDetail));
            Raise(nameof(SelectedFrameDetail));
            Raise(nameof(FrameDetailLines));
            Raise(nameof(SelectedFrame));
            Raise(nameof(FrameModeHead));
            Raise(nameof(FrameModePanels));
            Raise(nameof(FrameModeNote));
            RaiseFramingEdits();
            Raise(nameof(FillText));
            Raise(nameof(FillScore));
            Raise(nameof(FillFraction));
            Raise(nameof(FillLevel));
            Raise(nameof(SelectedFlats));
            RefreshExport();
            Raise(nameof(ProjectName));
            _ = RefreshSurveyAsync();
            UpdatePreflight();
        }
    }

    public IReadOnlyList<string> SelectedFrameDetail => _selectedPick?.FrameDetail ?? Array.Empty<string>();

    /// <summary>What Frame draws for the selected target: the diagram, the fit signal and the fill; null without a Rig.</summary>
    public FrameVisual? SelectedFrame => _selectedPick?.Frame;

    public string? FillText => SelectedFrame?.FillPercent is { } fill ? $"{fill.ToString("0", System.Globalization.CultureInfo.InvariantCulture)} %" : null;

    /// <summary>
    /// The share of the short side the target fills, 1 at the frame's edge (#279): the Fill card draws it as a size, in no traffic
    /// colour, with the frame's edge marked when the target runs past it. Fit alone judges the frame.
    /// </summary>
    public double FillFraction => SelectedFrame?.FillPercent is { } fill ? fill / 100.0 : 0.0;

    /// <summary>Ten segments for the share of the short side the target fills (100 % and more fills all ten), in the Fit's colour (#79).</summary>
    public int? FillScore => SelectedFrame?.Fill?.Value;

    public Planner.Engine.SignalLevel? FillLevel => SelectedFrame?.Fill?.Level;

    /// <summary>The Preflight checks and flats for the selected target; the checks show even when nothing can be imaged.</summary>
    public PreflightScreen? SelectedPreflight
    {
        get => _preflight;
        private set
        {
            if (!Set(ref _preflight, value))
                return;
            Raise(nameof(SelectedReadyForExport));
            Raise(nameof(PreflightFlatSets));
        }
    }

    /// <summary>Preflight's flats column (#284): one line per set and the plan's warnings, without the heading the check row already says.</summary>
    public IReadOnlyList<string> PreflightFlatSets => _preflight?.Flats.Skip(1).ToList() ?? (IReadOnlyList<string>)Array.Empty<string>();

    /// <summary>
    /// Every Preflight check that could run passes for the selected target (#292): the Pick tab row then offers Export beside
    /// Preflight, by the rule a Today card offers it (#262).
    /// </summary>
    public bool SelectedReadyForExport => _preflight?.AllChecksPass == true;


    /// <summary>
    /// The Detail expander (#261): the segments and why each filter, only; the Why is the Target signal, the framing the Framing tab,
    /// the project the Project tab.
    /// </summary>
    public IReadOnlyList<string> SelectedPickDetail =>
        _selectedPick?.Detail.Where(l => l.StartsWith("Segment ", StringComparison.Ordinal)).ToList() ?? (IReadOnlyList<string>)Array.Empty<string>();

    public bool HasPickDetail => SelectedPickDetail.Count > 0;

    public PickTimeline? SelectedTimeline => _selectedPick?.Timeline;

    /// <summary>The Pro lines; the peak and its time are the chart's transit dot and flip line (#261), so they are said once.</summary>
    public IReadOnlyList<string> SelectedProDetail =>
        _selectedPick?.ProDetail.Where(l => !l.StartsWith("Peak altitude: ", StringComparison.Ordinal)).ToList() ?? (IReadOnlyList<string>)Array.Empty<string>();

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (Set(ref _errorMessage, value) && value is not null)
                _recentErrors.Insert(0, $"{_clock().ToLocalTime():yyyy-MM-dd HH:mm} {value}");
            if (_recentErrors.Count > 5)
                _recentErrors.RemoveAt(5);
        }
    }

    /// <summary>Shows an unexpected error (<see cref="UnexpectedErrors"/>) on the error line; the plan stays as it is.</summary>
    public void ShowProblem(string text) => ErrorMessage = text;

    /// <summary>The last five errors the window showed, newest first, for the diagnostics text (#71).</summary>
    private readonly List<string> _recentErrors = new();

    /// <summary>The text Settings shows and copies for a bug report (#71); see <see cref="Diagnostics"/> for what it may hold.</summary>
    public string DiagnosticsText() => Diagnostics.Build(new Diagnostics.Facts(
        _dataFolder, _catalogueFolder, _recentErrors.ToList(), StationBarText, Stations?.Details ?? Array.Empty<string>(),
        Settings.Groups.SelectMany(g => g.Rows).Where(r => r.Baseline != r.DefaultText)
            .Select(r => $"{r.Label}: {r.Baseline}{(r.Unit.Length > 0 ? " " + r.Unit : "")} (default {r.DefaultText})").ToList(),
        _templatePath, Settings.Credentials?.Overview?.DiagnosticsLine, Sync?.DiagnosticsLine, AppLog.DisplayPath));

    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            Set(ref _isBusy, value);
        }
    }

    /// <summary>
    /// When the plan was made and how old its forecast is, beside Today's headline (#123): the status bar that held these is hidden
    /// in a small window, and a Refresh that reuses a cached forecast changes nothing else on the page.
    /// </summary>
    public string? PlanStamp { get => _planStamp; private set => Set(ref _planStamp, value); }

    private string? _planStamp;

    /// <summary>How often the forecast is asked again while the app is open (#73); MET Norway and 7Timer ask for no more often.</summary>
    public static readonly TimeSpan AutoRefreshEvery = TimeSpan.FromMinutes(30);

    /// <summary>When the last plan that asked a forecast source was made; null when none has.</summary>
    private DateTimeOffset? _lastAsked;

    /// <summary>
    /// Called every minute by the app (#73): plans again when a forecast source is on and the last plan that asked one is 30 minutes
    /// old. Nothing is asked when both sources are off, while a plan is running, or on a failed start with no Site.
    /// </summary>
    public async Task TickAsync()
    {
        RefreshDarkLeft();
        if (IsBusy || string.IsNullOrEmpty(_selectedSite))
            return;

        // #454: after dawn "tonight" is the coming Night. A plan of the Night that was tonight moves on to it, weather or not;
        // a Night chosen by hand stays.
        if (TonightFor(_selectedSite) is { } tonight && _plannedTonight is { } before && tonight != before)
        {
            _plannedTonight = tonight;
            if (_selectedDate == before)
            {
                _selectedDate = tonight;
                Raise(nameof(SelectedDate));
                await RefreshAsync();
                return;
            }
        }

        if (!(_useWeather || _useSeeing))
            return;
        if (_lastAsked is { } last && _clock() - last < AutoRefreshEvery)
            return;

        await RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        // A Site file put in the folder after the start is found here (#70), so the first-run panel goes without a restart.
        if (string.IsNullOrEmpty(_selectedSite) && DataLists.Names(_dataFolder, "sites") is { Count: > 0 } found)
        {
            Sites = found;
            _plannedSite = found[0];   // this refresh plans for it
            SelectedSite = found[0];
        }

        if (string.IsNullOrEmpty(_selectedSite))
        {
            Clear($"No Site files found in {SitesFolder}.");
            return;
        }

        IsBusy = true;
        StatusText = "Planning...";
        _plannedSite = _selectedSite;
        _plannedRig = _selectedRig;
        try
        {
            _plannedTonight = TonightFor(_selectedSite);
            var rig = _selectedRig is null or NoRig ? null : _selectedRig;
            var date = _selectedDate is { } chosen ? DateOnly.FromDateTime(chosen.DateTime) : (DateOnly?)null;
            var now = _clock();
            if (_useWeather || _useSeeing)
                _lastAsked = now;                  // also when the plan fails, so a failure is not retried every minute (#73)
            var result = await _service.RunAsync(
                new PlanRequest(_dataFolder, _selectedSite, now, date, rig, _catalogueFolder, _useWeather, _settings.UserAgent, _useSeeing,
                    UseModels: _useWeather && _useModels));

            _result = result;
            Raise(nameof(CustomThresholdsNote));
            Conditions = ConditionsScreen.From(result);
            var week = WeekScreen.From(result);
            WeekNote = week.Note;
            WeekNights = week.Rows
                .Select(row => new WeekNightViewModel(row, row.Date == result.Plan.Night.Night.LocalDate, PlanNightAsync))
                .ToList();
            var keep = _selectedPick?.Id;
            _allPicks = PickScreen.From(result, _settings.PickListLength);
            Picks = CurrentFilter == ModeFilter.All ? _allPicks : PickScreen.From(result, _settings.PickListLength, CurrentFilter, keep);
            // #189: the current target is kept on a night it is not usable on; only a night without it planned falls back to the top row.
            SelectedPick = Picks.Rows.FirstOrDefault(r => r.Id == keep) ?? (keep is null ? null : PickScreen.RowFor(result, keep))
                ?? Picks.Rows.FirstOrDefault(r => r.NeedsFilter is null);   // #487: never one the Rig has no filter for

            foreach (var known in _allPicks.Rows)
                _targetNames[known.Id] = known.Name;
            RefreshStatusBar(result);
            RebuildSidebar();
            // The strip starts tonight, so the planned night is not always its first row.
            var planned = week.Rows.FirstOrDefault(r => r.Date == result.Plan.Night.Night.LocalDate) ?? week.Rows[0];
            VerdictText = VerdictLine.For(result, planned, _allPicks.Rows.FirstOrDefault(r => r.NeedsFilter is null));
            var headline = VerdictLine.Headline(result, planned);
            VerdictWord = headline.Word;
            VerdictSentence = headline.Sentence;
            VerdictNote = headline.Note;
            WarningsLine = result.Plan.Conditions.Warnings.Count == 0
                ? null
                : string.Join("  ·  ", result.Plan.Conditions.Warnings.Select(w => w.Message));
            Tiles = _tilesBase = Tonight.Tiles(result);
            ShowTilesAt(_tilesAt);
            Today.Update(result, _selectedPick);
            Satellite.Update(result);
            _ = Season.LoadAsync(result);
            UpdateExportReadiness();
            // Without a sky darkness the value is empty, so typing one is a change for the Save bar (#129).
            if (result.Site.SkyDarkness is { } inUse)
            {
                EditKind = SkyDarknessChoices.First(k => k.Kind == inUse.Value.Kind);
                EditValue = (decimal)inUse.Value.Value;
            }
            else
                EditValue = null;
            MarkSkyDarknessClean();
            UpdatePreflight();
            RefreshExport();
            _ = RefreshSurveyAsync();
            StartPrefetch(result);
            ErrorMessage = null;
            StatusText = $"Planned at {_clock().ToLocalTime():HH:mm}";
            var issued = result.Forecast?.Snapshot?.IssuedAtUtc is { } at
                ? $"; forecast issued {new LocalTime(result.Site.TimeZone).Issued(at, result.Now)}"
                : result.Forecast is null ? "; no forecast" : "; forecast not available";
            PlanStamp = $"Planned at {_clock().ToLocalTime():HH:mm}{issued}";
        }
        catch (DataFileException ex)
        {
            Clear(ex.Message);
        }
        catch (Exception ex)
        {
            AppLog.Error("plan", ex);
            Clear($"The plan could not be made because of an unexpected error ({ex.GetType().Name}).{UnexpectedErrors.Details}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    // ---- manual values (DATA-003): written to override files, never to the owner's own files --------------------------

    private async Task SetSkyDarknessAsync()
    {
        if (_selectedSite is null || _editValue is not { } value)
        {
            ErrorMessage = "Sky darkness: enter a number first.";
            return;
        }

        await ChangeOverrideAsync(() => OverrideFile.SetSkyDarkness(_dataFolder, _selectedSite, _editKind.Kind, (double)value));
    }

    private Task ResetSkyDarknessAsync() =>
        _selectedSite is null ? Task.CompletedTask : ChangeOverrideAsync(() => OverrideFile.ResetSkyDarkness(_dataFolder, _selectedSite));

    private async Task ResetProgressAsync(string filter)
    {
        if (ProjectName is not { } project)
            return;

        RememberSelected();
        // #310: with a folder scan, Reset goes back to the files value, also from a manual value written in the project file.
        await ChangeOverrideAsync(() => ProjectsService().ResetProgress(project, filter));
    }

    private async Task SaveFramePlacementAsync(FramePlacement placement)
    {
        if (SelectedProjectName is not { } project)
            return;

        RememberSelected();
        await ChangeOverrideAsync(() => OverrideFile.SetFramePlacement(_dataFolder, project, placement));
    }

    private async Task ResetFramePlacementAsync()
    {
        if (SelectedProjectName is not { } project)
            return;

        RememberSelected();
        await ChangeOverrideAsync(() => OverrideFile.ResetFramePlacement(_dataFolder, project));
    }

    private async Task ChangeOverrideAsync(Action change)
    {
        try
        {
            change();
        }
        catch (Exception ex) when (ex is DataFileException or IOException or UnauthorizedAccessException)
        {
            ErrorMessage = ex.Message;
            return;
        }

        await RefreshAsync();
        RebuildProjectCard();
    }

    /// <summary>The picture is fetched while a screen that shows it is in view: Framing, and the Project tab of Pick.</summary>
    private bool WantsPicture => ShowFramePane || (IsPickStage && IsProjectTab);

    /// <summary>True while the picture of the selected target is being fetched, so the panel can say so.</summary>
    public bool SurveyLoading { get => _surveyLoading; private set { if (Set(ref _surveyLoading, value)) Raise(nameof(ShowLoadingBar)); } }

    /// <summary>#334: the thin running bar only while the size of what is loading is not known; a known size fills the chip's bar.</summary>
    public bool ShowLoadingBar => _surveyLoading && _surveyPicture?.KnowsProgress != true;

    private bool _surveyLoading;

    private Task RefreshSurveyAsync() => SurveyTask = LoadSurveyAsync();

    private CancellationTokenSource? _prefetchCancel;

    /// <summary>The last shortlist prefetch, for tests to wait on.</summary>
    public Task PrefetchTask { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// With the survey image on, fetches the pictures of the shortlist (favourites and Project targets) in the background so framing
    /// works offline. A newer plan replaces a run in progress; pictures already on disk are not asked for again.
    /// </summary>
    private void StartPrefetch(PlanResult result)
    {
        _prefetchCancel?.Cancel();
        if (!IsSkyOnline || _cutouts is null || result.Rig is null)
            return;

        var cancel = _prefetchCancel = new CancellationTokenSource();
        var catalogueFolder = _catalogueFolder;
        var cutouts = _cutouts;
        var survey = Survey;
        PrefetchTask = Task.Run(async () =>
        {
            try
            {
                var catalogue = PlanService.Catalogue(catalogueFolder, out _, out _);
                var requests = SurveyPrefetch.Requests(result.Rig, result.Favourites ?? new HashSet<string>(), result.Projects, catalogue, out var skipped, survey);
                await SurveyPrefetch.RunAsync(cutouts, requests, skipped, cancellationToken: cancel.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException)
            {
                // A background nicety: a newer plan or a full disk ends it quietly; the picture is fetched when it is opened.
            }
        });
    }

    private async Task LoadSurveyAsync()
    {
        _surveyCancel?.Cancel();
        _draftCancel?.Cancel();
        _draftCancel = null;
        var cancel = _surveyCancel = new CancellationTokenSource();
        SurveyImagePath = null;
        _statusShowsCaption = false;

        var pick = _result is { } result && _selectedPick is not null
            ? result.Plan.Picks.FirstOrDefault(p => p.Target.Id == _selectedPick.Id)
            : null;
        _surveyTarget = pick?.Target;
        SurveyPlan = _surveyBase = pick is null ? null : CutoutPlan.For(_result!, pick, Survey);
        RegionPacks.Load(pick is null || pick.Target.Kind == TargetKind.Moon ? null : (pick.Target.Name ?? pick.Target.Id, pick.Target.RaHours * 15.0, pick.Target.DecDeg),
            SurveyPlan?.Request is { } shown ? shown.FovDeg * 3600 / Math.Max(shown.WidthPx, shown.HeightPx) : null);
        FramePlacement.Load(pick, SurveyPlan?.Sky);
        MosaicSettings.Load(
            pick?.Mosaic, pick is not null && _result?.Rig is { } rig ? Mosaic.For(rig, pick.Target, _result.Limits) : null, _result?.Rig, pick?.Target.Id);

        SurveyLoading = false;
        SurveyPicture = null;
        if (!WantsPicture || SurveyPlan is null)
        {
            SurveyStatus = "";
            return;
        }

        if (SurveyPlan.Unavailable is { } unavailable)
        {
            SurveyStatus = unavailable;
            SurveyPicture = PictureStatus.Unavailable(unavailable);
            return;
        }

        // #326: Pan-STARRS south of -30 degrees: the frame stays on the plain sky and nothing is asked for.
        if (SurveyPlan.OutOfSurvey is { } outside)
        {
            SurveyStatus = outside;
            SurveyPicture = PictureStatus.Unavailable(outside);
            return;
        }

        if (_cutouts is null)
        {
            SurveyStatus = "Survey images are not set up in this run.";
            SurveyPicture = PictureStatus.Unavailable(SurveyStatus);
            return;
        }

        SurveyStatus = "Loading the survey image...";
        SurveyLoading = true;
        try
        {
            var fetched = await FetchPictureAsync(_cutouts, SurveyPlan.Request!, cancel);
            if (cancel.IsCancellationRequested)
                return;

            SurveyCredit = fetched.Credit ?? Survey.Credit;
            SurveyImagePath = fetched.Path;
            SurveyStatus = fetched.Problem ?? SurveyPlan.Caption;
            _statusShowsCaption = fetched.Problem is null;
            SurveyPicture = fetched.Status;
        }
        catch (OperationCanceledException)
        {
            // A newer choice replaced this one; its own load reports.
        }
        finally
        {
            if (!cancel.IsCancellationRequested)
                SurveyLoading = false;
        }
    }

    /// <summary>
    /// #334: one picture by the Online / Offline choice. Offline asks the source only for what is on disk and says Available or
    /// Missing, so no server is asked whatever the source does. Online takes what is on disk, else downloads it, the chip showing
    /// the download as it comes.
    /// </summary>
    private async Task<CutoutResult> FetchPictureAsync(ICutoutSource cutouts, CutoutRequest request, CancellationTokenSource cancel)
    {
        var cached = cutouts.IsCached(request);
        if (!IsSkyOnline)
        {
            if (!cached)
                return new CutoutResult(null, PictureStatus.Missing().Reason, null, PictureStatus.Missing());

            var found = await cutouts.GetAsync(request, cancel.Token);
            return found.Path is null
                ? found with { Given = PictureStatus.Missing() }
                : found with { Given = PictureStatus.Available(found.Status) };
        }

        if (cached)
            return await cutouts.GetAsync(request, cancel.Token);

        // Progress<T> posts to the UI thread it was made on; a report for a replaced choice is dropped.
        SurveyPicture = PictureStatus.Downloading();
        var progress = new Progress<double>(share =>
        {
            if (!cancel.IsCancellationRequested && _surveyPicture is { InProgress: true })
                SurveyPicture = PictureStatus.Downloading(share);
        });
        return await cutouts.GetAsync(request, progress, cancel.Token);
    }

    private void UpdatePreflight()
    {
        if (_result is not { } result)
        {
            SelectedPreflight = null;
            return;
        }

        var pick = _selectedPick is null ? null : result.Plan.Picks.FirstOrDefault(p => p.Target.Id == _selectedPick.Id);
        SelectedPreflight = PreflightScreen.For(result, pick, PreflightContext.Load(_dataFolder, EffectiveTemplatePath, _clock(), Stations?.Filters, Stations?.ActiveStation?.Info, Stations?.Reach ?? StationReach.Unknown));
    }

    private void Clear(string message)
    {
        _result = null;
        DarkLeft = null;
        Raise(nameof(CustomThresholdsNote));
        _ = RefreshSurveyAsync();
        SelectedPreflight = null;
        Conditions = null;
        VerdictText = null;
        VerdictWord = VerdictSentence = WarningsLine = VerdictNote = null;
        Tiles = _tilesBase = Array.Empty<TonightTile>();
        Today.Update(null, null);
        Satellite.Update(null);
        Season.Clear();
        BestPicks = Array.Empty<BestPickViewModel>();
        _allPicks = null;
        Signals = Array.Empty<TrafficScore>();
        Availability = null;
        Picks = null;
        SelectedPick = null;
        ErrorMessage = message;
        StatusText = "";
    }
}

