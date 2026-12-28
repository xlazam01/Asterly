using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Styling;
using Planner.App.Theme;
using Planner.Core;

namespace Planner.App.ViewModels;

/// <summary>
/// The startup screen (#338, docs/startup.md): checks each data source, makes tonight's first plan, and hands the ready model to the
/// main window. A required source that is missing or failed keeps the screen open with what is wrong and the ways to fix it. A fresh
/// profile opens the first start wizard (#339) instead.
/// </summary>
public sealed class StartupViewModel : ViewModelBase
{
    private readonly Func<string?, StartupOptions> _options;
    private readonly Func<StartupOptions, MainViewModel> _buildModel;
    private readonly string _localFolder;
    private readonly TimeSpan _stationWait;
    private readonly StartupPace _pace;
    private readonly StartupDeviceReads? _deviceReads;
    private int _run;
    private string? _dataFolderOverride;
    private bool _isChecking, _isStopped;
    private string _headline = "Checking the data";
    private WizardViewModel? _wizard;
    private MainViewModel? _model;
    private ThemeVariant _theme = ThemeVariant.Dark;

    /// <param name="options">The start options (arguments, then paths.json); given a data folder that wins over both, or null.</param>
    /// <param name="buildModel">Makes the main window's model for the options; its first plan is made here.</param>
    /// <param name="pace">How long the screen stays at least, and the cap on the device reads (#448); <see cref="StartupPace.Default"/>.</param>
    /// <param name="deviceReads">How the Site devices are read; null reads none (the device lines are left out).</param>
    public StartupViewModel(Func<string?, StartupOptions> options, Func<StartupOptions, MainViewModel> buildModel, string localFolder, TimeSpan? stationWait = null,
        StartupPace? pace = null, StartupDeviceReads? deviceReads = null)
    {
        _options = options;
        _buildModel = buildModel;
        _localFolder = localFolder;
        _stationWait = stationWait ?? TimeSpan.FromSeconds(6);
        _pace = pace ?? StartupPace.Default;
        _deviceReads = deviceReads;
        OpenSupportCommand = new ParameterCommand(_ => OpenPage?.Invoke(About.SupportLink));
        CheckAgainCommand = new AsyncRelayCommand(RunAsync);
        ChooseDataFolderCommand = new AsyncRelayCommand(ChooseDataFolderAsync);
        OpenFolderCommand = new ParameterCommand(_ => { if (BlockingFolder is { } f) OpenFolder?.Invoke(f); });
        StartWizardCommand = new ParameterCommand(_ => StartWizard());
        OpenSettingsCommand = new ParameterCommand(_ => OpenWithSettings("Basic"));
        QuitCommand = new ParameterCommand(_ => Quit?.Invoke());
    }

    /// <summary>The checks passed (or the owner chose Settings): the model with its first plan, and the Settings tab to open or null.</summary>
    public event Action<MainViewModel, string?>? Ready;

    public Func<PathKind, string, Task<string?>>? PickPath { get; set; }

    public Action<string>? OpenFolder { get; set; }

    public Action? Quit { get; set; }

    /// <summary>Opens a page in the default browser; only <see cref="About.SupportLink"/> is ever passed.</summary>
    public Action<Uri>? OpenPage { get; set; }

    public ObservableCollection<StartupLineViewModel> Lines { get; } = new();

    /// <summary>The active Site's devices (#448), each line added as its read finishes, in the order power, light, camera, all-sky.</summary>
    public ObservableCollection<StartupLineViewModel> DeviceLines { get; } = new();

    /// <summary>The donations motto (docs/adr/0012), shown with the Ko-fi button once per start; the planning pages carry none.</summary>
    public const string Motto = "Asterly is free. A coffee keeps the skies clear.";

    public string MottoText => Motto;

    public string SupportText => About.SupportText;

    /// <summary>Opens the Ko-fi page; clickable also while a problem stops the start, as it only opens the browser.</summary>
    public ParameterCommand OpenSupportCommand { get; }

    /// <summary>Ko-fi's dark button by day; at night its coloured cup is left out for the plain link (docs/adr/0012).</summary>
    public bool ShowSupportButton => !Night;

    public bool ShowSupportLink => Night;

    public string Headline { get => _headline; private set => Set(ref _headline, value); }

    public bool IsChecking { get => _isChecking; private set => Set(ref _isChecking, value); }

    /// <summary>A required source is not ready: the screen stays, with the ways out.</summary>
    public bool IsStopped
    {
        get => _isStopped;
        private set
        {
            if (!Set(ref _isStopped, value))
                return;
            Raise(nameof(CanChooseDataFolder));
            Raise(nameof(CanOpenFolder));
            Raise(nameof(CanStartWizard));
        }
    }

    public WizardViewModel? Wizard
    {
        get => _wizard;
        private set
        {
            if (Set(ref _wizard, value))
                Raise(nameof(IsWizard));
        }
    }

    public bool IsWizard => _wizard is not null;

    /// <summary>The look of the last data folder read: dark or light, or night mode (red brightness steps only).</summary>
    public ThemeVariant Theme
    {
        get => _theme;
        private set
        {
            if (!Set(ref _theme, value))
                return;
            Raise(nameof(BodyFontWeight));
            Raise(nameof(TextRendering));
            Raise(nameof(ShowSupportButton));
            Raise(nameof(ShowSupportLink));
        }
    }

    private bool Night => _theme == NightPalette.Variant;

    /// <summary>As in the main window: heavier body text at night, and no sub-pixel text (its fringes are blue and green).</summary>
    public Avalonia.Media.FontWeight BodyFontWeight => Night ? Avalonia.Media.FontWeight.SemiBold : Avalonia.Media.FontWeight.Normal;

    public Avalonia.Media.TextRenderingMode TextRendering => Night ? Avalonia.Media.TextRenderingMode.Antialias : Avalonia.Media.TextRenderingMode.SubpixelAntialias;

    private IEnumerable<StartupLine> Blocking => Lines.Select(l => l.Line).Where(l => l.Blocks);

    public bool CanChooseDataFolder => IsStopped && Blocking.Any(l => l.Fix is StartupFix.ChooseDataFolder or StartupFix.Wizard);

    public bool CanOpenFolder => IsStopped && BlockingFolder is not null;

    public bool CanStartWizard => IsStopped && Blocking.Any(l => l.Fix == StartupFix.Wizard);

    private string? BlockingFolder => Blocking.FirstOrDefault(l => l.Fix == StartupFix.OpenFolder)?.Folder;

    public AsyncRelayCommand CheckAgainCommand { get; }
    public AsyncRelayCommand ChooseDataFolderCommand { get; }
    public ParameterCommand OpenFolderCommand { get; }
    public ParameterCommand StartWizardCommand { get; }
    public ParameterCommand OpenSettingsCommand { get; }
    public ParameterCommand QuitCommand { get; }

    /// <summary>The model made by the last run that got as far as planning; null before.</summary>
    public MainViewModel? Model => _model;

    private StartupOptions Options() => _options(_dataFolderOverride);

    /// <summary>Runs every check in order; opens the wizard on a fresh profile and raises <see cref="Ready"/> when nothing stops the start.</summary>
    public async Task RunAsync()
    {
        IsChecking = true;
        IsStopped = false;
        Lines.Clear();
        DeviceLines.Clear();
        Headline = "Checking the data";
        var run = ++_run;
        var started = Stopwatch.StartNew();
        try
        {
            var options = Options();
            var dataFolder = Path.GetFullPath(options.DataFolder);
            if (StartupCheck.NeedsWizard(dataFolder))
            {
                StartWizard();
                return;
            }

            var settings = AppSettings.Load(dataFolder);
            Theme = ThemeOf(settings);
            var inputs = new StartupInputs(dataFolder, options.CatalogueFolder, options.TemplatePath, settings.DefaultSite, settings.DefaultRig,
                settings.NinaSkyCacheFolder, settings.SurveyImages, settings.SkyOffline, StationsFile.Load(_localFolder).ActiveStation?.Info);
            // #448: the Site devices are read in parallel with everything below, each with its own cap; none of them can stop the start.
            var devices = DevicesAsync(dataFolder, settings.DefaultSite, run);
            using (var files = StartupCheck.EachFile(inputs).GetEnumerator())
            {
                while (await Task.Run(files.MoveNext))
                    Lines.Add(new StartupLineViewModel(files.Current));
            }

            if (Stop())
                return;

            Headline = "Planning tonight";
            var model = _model = _buildModel(options);
            await model.RefreshAsync();
            foreach (var line in StartupCheck.FromPlan(model.LastPlan, model.ErrorMessage, settings.WeatherOnStart, settings.SeeingOnStart))
                Lines.Add(new StartupLineViewModel(line));
            if (Stop())
                return;

            Headline = "Checking the station";
            Lines.Add(new StartupLineViewModel(await StationLineAsync(model)));
            if (!devices.IsCompleted)
                Headline = "Checking the Site devices";
            // #448: at least the minimum, so the lines can be read; the devices are waited for only up to their cap.
            await Task.WhenAll(devices, Task.Delay(_pace.Hold(started.Elapsed)));
            if (run != _run)
                return;
            Headline = "Ready";
            Ready?.Invoke(model, TakePendingTab());
        }
        catch (Exception ex)
        {
            // Without this the window would stay at "Checking the data" with no way on.
            AppLog.Error("startup", ex);
            Lines.Add(new StartupLineViewModel(new StartupLine("Startup", true, StartupState.Failed,
                $"An unexpected error stopped the checks ({ex.GetType().Name}).{UnexpectedErrors.Details}")));
            Stop();
        }
        finally
        {
            IsChecking = false;
        }
    }

    /// <summary>An unexpected error elsewhere in this window: a line under the checks, or the headline above the wizard. It stops nothing.</summary>
    public void ShowProblem(string text)
    {
        if (IsWizard)
            Headline = text;
        else
            Lines.Add(new StartupLineViewModel(new StartupLine("Unexpected error", false, StartupState.Failed, text)));
    }

    /// <summary>Reads the Site's devices and adds each line as it comes; ends when all have answered or the cap has passed.</summary>
    private async Task DevicesAsync(string dataFolder, string? defaultSite, int run)
    {
        if (_deviceReads is not { } reads || await Task.Run(() => StartupCheck.ChosenSite(dataFolder, defaultSite)) is not { } site)
            return;

        var since = Stopwatch.StartNew();
        var pending = StartupDevices.Start(site, reads, _pace.DeviceCap).ToList<Task<StartupLine>>();
        // Each read ends at its cap by itself; this is the screen's own guard on top of it.
        var deadline = Task.Delay(_pace.DeviceWait(since.Elapsed) + TimeSpan.FromSeconds(2));
        while (pending.Count > 0)
        {
            var next = await Task.WhenAny(pending.Cast<Task>().Append(deadline));
            if (next == deadline || run != _run)
                return;
            var done = (Task<StartupLine>)next;
            pending.Remove(done);
            AddDevice(done.Result);
        }
    }

    private void AddDevice(StartupLine line)
    {
        var rank = DeviceRank(line.Name);
        var index = DeviceLines.TakeWhile(l => DeviceRank(l.Name) <= rank).Count();
        DeviceLines.Insert(index, new StartupLineViewModel(line));
    }

    private static int DeviceRank(string name) => Array.FindIndex(StartupDevices.Order, r => StartupDevices.NameOf(r) == name);

    private bool Stop()
    {
        if (Blocking.FirstOrDefault() is not { } first)
            return false;

        Headline = $"Asterly cannot start: {first.Name} {first.Word}";
        IsStopped = true;
        Raise(nameof(CanChooseDataFolder));
        Raise(nameof(CanOpenFolder));
        Raise(nameof(CanStartWizard));
        return true;
    }

    /// <summary>One check of the active station, waited for at most a few seconds; it finishes in the background otherwise.</summary>
    private async Task<StartupLine> StationLineAsync(MainViewModel model)
    {
        if (model.Stations is not { } stations)
            return StartupCheck.Station(false, false, null, "");
        if (!stations.Enabled || stations.ActiveStation is null)
            return StartupCheck.Station(stations.HasStations, false, null, stations.StatusLine);

        stations.CheckCommand.Execute(null);
        var check = stations.CheckCommand.WaitAsync();
        var answered = await Task.WhenAny(check, Task.Delay(_stationWait)) == check;
        return StartupCheck.Station(true, true, answered ? stations.Status?.Connected : null, stations.StatusLine);
    }

    private async Task ChooseDataFolderAsync()
    {
        if (await (PickPath?.Invoke(PathKind.Folder, Options().DataFolder) ?? Task.FromResult<string?>(null)) is not { } folder)
            return;

        _dataFolderOverride = folder;
        (LocalPaths.Load(_localFolder) with { DataFolder = folder }).Save(_localFolder);
        await RunAsync();
    }

    /// <summary>Opens the first start wizard in this window; also from Settings, on the data folder in use.</summary>
    public void StartWizard(bool fromSettings = false)
    {
        var options = Options();
        Theme = ThemeOf(AppSettings.Load(Path.GetFullPath(options.DataFolder)));
        var wizard = new WizardViewModel(options.DataFolder, _localFolder, options.CatalogueFolder, PickPath) { CanCancel = fromSettings };
        wizard.Finished += async (dataFolder, tab) =>
        {
            _dataFolderOverride = dataFolder;
            Wizard = null;
            _pendingTab = tab;
            await RunAsync();
        };
        wizard.Cancelled += () =>
        {
            Wizard = null;
            if (fromSettings)
                Quit?.Invoke();
        };
        Headline = "First start";
        Wizard = wizard;
    }

    private string? _pendingTab;

    /// <summary>Opens the main window at a Settings tab, also when a required source is missing: the owner chose to fix it there.</summary>
    private void OpenWithSettings(string tab)
    {
        _model ??= _buildModel(Options());
        Ready?.Invoke(_model, tab);
    }

    /// <summary>The tab the wizard's summary asked for, used once by the window that opens after it.</summary>
    public string? TakePendingTab()
    {
        var tab = _pendingTab;
        _pendingTab = null;
        return tab;
    }

    public static ThemeVariant ThemeOf(AppSettings settings) =>
        settings.NightMode ? NightPalette.Variant : settings.Look == "light" ? ThemeVariant.Light : ThemeVariant.Dark;
}
