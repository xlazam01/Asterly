using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Planner.App.Theme;
using Planner.App.ViewModels;
using Planner.App.Views;
using Planner.Core;
using Planner.Export.Nina;

namespace Planner.App;

public partial class App : Avalonia.Application
{
    private static bool _updateChecked;

    public override void Initialize()
    {
        // The interface is English (#88): the date picker otherwise writes the month in the system's language ("říjen").
        var english = System.Globalization.CultureInfo.GetCultureInfo("en-GB");
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = english;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.CurrentUICulture = english;
        AvaloniaXamlLoader.Load(this);
        NightPalette.Register(this);
        RailPalette.Register(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            UnexpectedErrors.InstallDispatcher(Avalonia.Threading.Dispatcher.UIThread);
            // The folders and the template saved from Settings (paths.json under %LOCALAPPDATA%\Asterly, docs/settings.md); an argument wins.
            var localFolder = StationsFile.DefaultFolder();
            var args = desktop.Args ?? Array.Empty<string>();
            // The startup screen comes first (#338, docs/startup.md): it checks the data, makes the first plan, then opens the main window.
            desktop.MainWindow = ShowStartup(desktop, args, localFolder, previous: null);
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>
    /// The startup screen: on a start, the checks (and the first start wizard on a fresh profile); from Settings (<paramref name="previous"/>
    /// set), the wizard on the data folder in use. Either way the window that opens after it replaces the previous main window.
    /// </summary>
    private static StartupWindow ShowStartup(IClassicDesktopStyleApplicationLifetime desktop, string[] args, string localFolder, MainWindow? previous)
    {
        StartupWindow? window = null;
        var startup = new StartupViewModel(
            over => StartupOptions.Parse(args, LocalPaths.Load(localFolder)) is var options && over is not null ? options with { DataFolder = over } : options,
            options => BuildModel(options, localFolder, args),
            localFolder,
            // #448: the Site devices are read once at start with their own 6 s cap, reads only (nothing switched, no stream opened).
            deviceReads: StartupDeviceReads.ForNetwork(CredentialStores.ForThisSystem(), StartupPace.Default.DeviceCap))
        {
            OpenPage = page => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true }),
            PickPath = (kind, typed) => PickPathAsync(window!, kind, typed),
            OpenFolder = folder =>
            {
                Directory.CreateDirectory(folder);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true });
            },
        };
        window = new StartupWindow { DataContext = startup };
        // An unexpected error is said in the window that is open; closing the wizard hands that back to the main window behind it.
        var shownBefore = UnexpectedErrors.Show;
        Action<string> show = startup.ShowProblem;
        UnexpectedErrors.Show = show;
        window.Closed += (_, _) =>
        {
            if (UnexpectedErrors.Show == show)
                UnexpectedErrors.Show = shownBefore;
        };
        startup.Quit = () =>
        {
            if (previous is null)
                desktop.Shutdown();
            else
                window.Close();
        };
        startup.Ready += (model, tab) =>
        {
            var main = OpenMain(desktop, args, localFolder, model);
            if (tab is not null)
            {
                model.Settings.SelectedTab = tab;
                model.IsSettingsOpen = true;
            }

            desktop.MainWindow = main;
            window.Close();
            previous?.Close();
        };
        if (previous is null)
            window.Opened += async (_, _) => await startup.RunAsync();
        else
        {
            startup.StartWizard(fromSettings: true);
            window.Show();
        }

        return window;
    }

    /// <summary>The main window's model with every service it uses; nothing is planned here.</summary>
    private static MainViewModel BuildModel(StartupOptions options, string localFolder, string[] args)
    {
        var ninaHttp = new HttpClient();
        var credentials = CredentialStores.ForThisSystem();
        // The Site's devices on the home network (#227): short timeouts, so a device that is off does not hold a card for long.
        var deviceHttp = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        var devices = new SiteDeviceClients(new ShellyClient(deviceHttp),
            new PictureFeedClient(deviceHttp, PictureFeedClient.Trusting(TimeSpan.FromSeconds(15))), new OnvifClient(deviceHttp), credentials,
            new Zigbee2MqttClient());
        // Pictures come from a HiPS on disk (#326: the folder set in Settings or a region pack), then N.I.N.A.'s offline cache when the
        // owner has set its folder in Settings, else from the network.
        MainViewModel? model = null;
        var cutouts = new LocalHipsCutoutSource(
            new NinaCacheCutoutSource(
                new HttpCutoutSource(new HttpClient(), HttpCutoutSource.DefaultCacheFolder(), RegionPackDownload.UserAgent),
                () => model?.NinaSkyCacheFolder, HttpCutoutSource.DefaultCacheFolder(), () => model?.IsSkyOnline != true,
                () => model?.PrefersSkyDownload == true),
            () => model?.LocalHipsFolders ?? Array.Empty<string>(), HttpCutoutSource.DefaultCacheFolder(), () => model?.IsSkyOnline != true,
            () => model?.PrefersSkyDownload == true);
        model = new MainViewModel(new PlanService(), options.DataFolder, options.CatalogueFolder, () => DateTimeOffset.UtcNow, options.TemplatePath,
            cutouts,
            new StationsViewModel(
                StationsFile.DefaultFolder(), credentials,
                (station, password, token) => StationClients.CheckAsync(station, password, DateTime.UtcNow, ninaHttp, token),
                () => DateTime.UtcNow, autoCheckEvery: TimeSpan.FromSeconds(60)),
            localFolder,
            new HttpMapTileSource(new HttpClient(), HttpMapTileSource.DefaultCacheFolder(), "Asterly/0.1 (+https://github.com/xlazam01/Asterly)"),
            devices,
            // Data sync (docs/data-sync.md): nothing is called until the user signs in on the Sync tab.
            new GitHubSignIn(new HttpClient { Timeout = TimeSpan.FromSeconds(30) }, credentials),
            regionPacks: new RegionPackStore(RegionPackStore.DefaultRoot()), regionPackHttp: new HttpClient(),
            // #457: EUMETView satellite pictures, kept in %LOCALAPPDATA%\Asterly\sat-frames; asked only while Weather or Today is shown online.
            satellite: new HttpSatelliteSource(new HttpClient { Timeout = TimeSpan.FromSeconds(30) }, HttpSatelliteSource.DefaultCacheFolder(), RegionPackDownload.UserAgent));
        // #447: the updater. Nothing is asked here: the check runs once the main window is open (OpenMain), never on the startup screen.
        var built = model;
        built.Updater = new UpdaterViewModel(
            new UpdateClient(new HttpClient { Timeout = TimeSpan.FromMinutes(30) }, Diagnostics.AppVersion,
                UpdateClient.TestApi(Environment.GetEnvironmentVariable("ASTERLY_UPDATE_API"))),
            Diagnostics.AppVersion, () => built.CurrentSettings, built.ChangeSettings, () => DateTimeOffset.UtcNow)
        {
            LocalFolder = localFolder,
            Arguments = args,
            HoldReason = built.UpdateHoldReason,
            Kept = () => new (string, string?)[]
            {
                ("data folder", options.DataFolder), ("catalogue folder", PlanService.KeptCatalogue(options.CatalogueFolder)), ("NINA template", options.TemplatePath),
                ("sky map cache folder", built.CurrentSettings.NinaSkyCacheFolder), ("HiPS folder", built.CurrentSettings.HipsFolder),
            },
        };
        return model;
    }

    /// <summary>Opens the main window on a model the startup screen made (its first plan is already there) and wires the window's services.</summary>
    private static MainWindow OpenMain(IClassicDesktopStyleApplicationLifetime desktop, string[] args, string localFolder, MainViewModel model)
    {
        var window = new MainWindow { DataContext = model };
        UnexpectedErrors.Show = model.ShowProblem;
        // Export's Choose template (#85) opens the system file picker of this window.
        model.PickTemplateFile = async () =>
        {
            var files = await window.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = "Choose the NINA template",
                AllowMultiple = false,
                FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("NINA sequence (JSON)") { Patterns = new[] { "*.json" } } },
            });
            return files.Count > 0 ? Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(files[0]) : null;
        };
        // The Sites editor's Import horizon file (#145) opens the same picker.
        model.Settings.SiteEditor.PickHorizonFile = async () =>
        {
            var files = await window.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = "Choose a horizon file",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new Avalonia.Platform.Storage.FilePickerFileType("NINA horizon or Theodolite log") { Patterns = new[] { "*.hrz", "*.txt", "*.csv" } },
                    new Avalonia.Platform.Storage.FilePickerFileType("All files") { Patterns = new[] { "*" } },
                },
            });
            return files.Count > 0 ? Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(files[0]) : null;
        };
        // Existing frames on the Project tab (#310): the folder to scan.
        model.ExistingFrames.PickFolder = async () =>
        {
            var folders = await window.StorageProvider.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions
            {
                Title = "Choose a folder of existing frames (only read)",
                AllowMultiple = false,
            });
            return folders.FirstOrDefault() is { } first ? Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(first) : null;
        };
        // Browse next to the path fields in Settings (#328).
        model.Settings.PickPath = (kind, typed) => PickPathAsync(window, kind, typed);
        // Copy diagnostics (#71) writes to this window's clipboard.
        model.Settings.CopyText = text => window.Clipboard?.SetTextAsync(text) ?? Task.CompletedTask;
        model.CopyText = text => window.Clipboard?.SetTextAsync(text) ?? Task.CompletedTask;
        if (model.Sync is { } sync)
        {
            sync.CopyText = text => window.Clipboard?.SetTextAsync(text) ?? Task.CompletedTask;
            sync.Post = action => Avalonia.Threading.Dispatcher.UIThread.Post(action);
            // Only two addresses are ever passed: GitHub's sign-in page and the Asterly Sync app's install page (SYNC-014, SYNC-015).
            sync.OpenPage = page => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true });
            _ = sync.StartAsync();
        }
        // Settings, Basic: the first start wizard again (#339); Asterly starts again on what it wrote.
        model.Settings.RunWizard = () => ShowStartup(desktop, args, localFolder, window);
        if (model.LastPlan is null)
            model.RefreshCommand.Execute(null);
        // The forecast is asked again every 30 minutes while the app is open (#73); the model decides when, this only wakes it.
        var ticker = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        ticker.Tick += async (_, _) =>
        {
            // Each on its own, so an error in one does not hold back the other.
            await UnexpectedErrors.GuardAsync("forecast tick", model.TickAsync);
            if (model.Sync is { } sync)
                await UnexpectedErrors.GuardAsync("sync tick", sync.TickAsync);
        };
        ticker.Start();
        window.Closed += (_, _) => ticker.Stop();
        if (model.Updater is { } updater)
        {
            updater.Exit = window.Close;
            // #447: once per run, after the main window is up; a window opened again from the wizard does not ask again.
            if (!_updateChecked)
            {
                _updateChecked = true;
                window.Opened += async (_, _) => await updater.StartAsync();
            }
        }

        window.Show();
        return window;
    }

    /// <summary>The system folder or file picker of a window, starting at what is typed (#328).</summary>
    private static async Task<string?> PickPathAsync(Avalonia.Controls.Window window, Planner.App.ViewModels.PathKind kind, string typed)
    {
        var storage = window.StorageProvider;
        typed = typed.Trim();
        var folder = kind == Planner.App.ViewModels.PathKind.File ? System.IO.Path.GetDirectoryName(typed) : typed;
        var start = !string.IsNullOrEmpty(folder) && System.IO.Directory.Exists(folder) ? await storage.TryGetFolderFromPathAsync(new Uri(System.IO.Path.GetFullPath(folder))) : null;
        if (kind == Planner.App.ViewModels.PathKind.Folder)
        {
            var folders = await storage.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions { AllowMultiple = false, SuggestedStartLocation = start });
            return folders.FirstOrDefault() is { } first ? Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(first) : null;
        }

        var files = await storage.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            AllowMultiple = false,
            SuggestedStartLocation = start,
            FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("JSON") { Patterns = new[] { "*.json" } } },
        });
        return files.Count > 0 ? Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(files[0]) : null;
    }
}
