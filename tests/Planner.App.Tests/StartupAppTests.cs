using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

/// <summary>#338 and #339: the startup screen and the first start wizard in the window (docs/startup.md).</summary>
public sealed class StartupAppTests : IDisposable
{
    private readonly TestData _data = new();
    private readonly string _local = Path.Combine(Path.GetTempPath(), "asterly-local-" + Guid.NewGuid().ToString("N"));
    private int _built;
    private (MainViewModel Model, string? Tab)? _ready;
    private readonly List<Uri> _opened = new();

    public StartupAppTests() => Directory.CreateDirectory(_local);

    public void Dispose()
    {
        _data.Dispose();
        try
        {
            Directory.Delete(_local, true);
        }
        catch (IOException)
        {
        }
    }

    private StartupViewModel Startup(string? dataFolder = null, string? catalogue = "", StartupPace? pace = null, StartupDeviceReads? devices = null)
    {
        var cat = catalogue == "" ? _data.WriteCatalogue() : catalogue;
        var startup = new StartupViewModel(
            over => new StartupOptions(over ?? dataFolder ?? _data.Folder, cat),
            options =>
            {
                _built++;
                return new MainViewModel(new PlanService(), options.DataFolder, options.CatalogueFolder, () => TestData.Now);
            },
            _local, TimeSpan.FromMilliseconds(50), pace ?? new StartupPace(TimeSpan.Zero, TimeSpan.FromMilliseconds(300)), devices);
        startup.Ready += (model, tab) => _ready = (model, tab);
        startup.OpenPage = page => _opened.Add(page);
        return startup;
    }

    private static Views.StartupWindow Show(StartupViewModel startup)
    {
        var window = new Views.StartupWindow { DataContext = startup, Width = 900, Height = 660 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static bool Shows(Window window, string name) =>
        window.GetVisualDescendants().OfType<Control>().Any(c => c.Name == name && c.IsEffectivelyVisible);

    private async Task WaitForReadyAsync()
    {
        for (var i = 0; i < 200 && _ready is null; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(25);
        }
    }

    [AvaloniaFact]
    public async Task With_all_data_present_the_checks_pass_and_the_main_window_gets_a_planned_model()
    {
        var startup = Startup();
        var window = Show(startup);
        await startup.RunAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(_ready);
        Assert.NotNull(_ready!.Value.Model.LastPlan);
        Assert.Null(_ready.Value.Tab);
        Assert.False(startup.IsStopped);
        Assert.Equal(new[]
        {
            "Data folder", "Site", "Star catalogue", "Rig", "NINA template", "NINA sky cache", "Survey images",
            "Tonight's plan", "MET Norway forecast", "7Timer seeing", "Station",
        }, startup.Lines.Select(l => l.Name));
        Assert.DoesNotContain(startup.Lines, l => l.Line.Blocks);
        Assert.Equal(11, window.GetVisualDescendants().OfType<Controls.SignalMark>().Count());
        window.Close();
    }

    [AvaloniaFact]
    public async Task An_unexpected_error_in_the_checks_keeps_the_screen_with_a_way_on()
    {
        var catalogue = _data.WriteCatalogue();
        var broken = true;
        var startup = new StartupViewModel(
            over => new StartupOptions(over ?? _data.Folder, catalogue),
            options => broken
                ? throw new InvalidOperationException("odd")
                : new MainViewModel(new PlanService(), options.DataFolder, options.CatalogueFolder, () => TestData.Now),
            _local, TimeSpan.FromMilliseconds(50), new StartupPace(TimeSpan.Zero, TimeSpan.FromMilliseconds(300)), null);
        startup.Ready += (model, tab) => _ready = (model, tab);
        var window = Show(startup);
        await startup.RunAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.Null(_ready);
        Assert.Equal("Asterly cannot start: Startup failed", startup.Headline);
        Assert.Contains("InvalidOperationException", startup.Lines[^1].Line.Detail);
        Assert.False(startup.IsChecking);
        Assert.True(Shows(window, "CheckAgainButton"));
        Assert.True(Shows(window, "QuitButton"));

        broken = false;
        await startup.RunAsync();
        Assert.NotNull(_ready);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_required_source_that_fails_keeps_the_screen_and_opens_no_main_window()
    {
        var startup = Startup(catalogue: Path.Combine(_data.Folder, "no-catalogue"));
        var window = Show(startup);
        await startup.RunAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.Null(_ready);
        Assert.Equal(0, _built);
        Assert.True(startup.IsStopped);
        Assert.Equal("Asterly cannot start: Star catalogue failed", startup.Headline);
        Assert.True(Shows(window, "CheckAgainButton"));
        Assert.True(Shows(window, "QuitButton"));
        Assert.False(Shows(window, "StartWizardButton"));

        // Open Settings is the owner's choice: the main window opens at Settings, Basic, where the folders are set.
        startup.OpenSettingsCommand.Execute(null);
        Assert.Equal("Basic", _ready!.Value.Tab);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_broken_Site_file_offers_its_folder()
    {
        File.WriteAllText(Path.Combine(_data.Folder, "sites", "home.json"), "{ not json");
        var startup = Startup();
        var window = Show(startup);
        await startup.RunAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.Null(_ready);
        Assert.Equal("Asterly cannot start: Site failed", startup.Headline);
        Assert.True(Shows(window, "OpenFolderButton"));
        string? opened = null;
        startup.OpenFolder = folder => opened = folder;
        startup.OpenFolderCommand.Execute(null);
        Assert.Equal(Path.GetFullPath(Path.Combine(_data.Folder, "sites")), opened);
        window.Close();
    }

    [AvaloniaFact]
    public async Task An_empty_profile_opens_the_wizard_and_finishing_it_gives_a_plan_for_tonight()
    {
        File.Delete(Path.Combine(_data.Folder, "sites", "home.json"));
        File.Delete(Path.Combine(_data.Folder, "rigs", "main.json"));
        var startup = Startup();
        var window = Show(startup);
        await startup.RunAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.True(startup.IsWizard);
        Assert.True(Shows(window, "WizardDataStep"));
        var wizard = startup.Wizard!;
        Assert.Equal(Path.GetFullPath(_data.Folder), wizard.DataFolder);

        wizard.Next();
        Assert.True(wizard.IsSiteStep);
        Assert.False(wizard.CanSkip);                        // no Site in the folder: the step is required
        wizard.Next();
        Assert.Equal("Latitude: enter a number.", wizard.Problem);
        wizard.SiteLatitude = "50.0755";
        wizard.SiteLongitude = "14.4378";
        wizard.SiteElevation = "250";
        wizard.SiteTimeZone = "Europe/Prague";
        wizard.Next();

        Assert.True(wizard.IsRigStep);
        Assert.False(wizard.CanSkip);
        wizard.ScopeName = "Refractor";
        wizard.FocalLength = "900";
        wizard.CameraName = "Colour camera";
        wizard.SensorWidth = "23.5";
        wizard.SensorHeight = "15.7";
        wizard.PixelSize = "3.76";
        wizard.Next();

        Assert.True(wizard.IsOnlineStep);
        wizard.UseForecast = false;                          // the test stays off the network
        wizard.UseSeeing = false;
        wizard.Next();
        Assert.True(wizard.IsSkyStep);
        wizard.Next();
        Assert.True(wizard.IsNinaStep);
        wizard.Skip();
        Assert.True(wizard.IsSummaryStep);
        Dispatcher.UIThread.RunJobs();
        Assert.True(Shows(window, "WizardSummary"));
        Assert.DoesNotContain(wizard.Summary, l => l.Line.Blocks);

        wizard.Finish(null);
        await WaitForReadyAsync();

        Assert.NotNull(_ready);
        Assert.Equal("home", _ready!.Value.Model.LastPlan!.Site.Name);
        Assert.Equal("main", _ready.Value.Model.LastPlan!.Rig!.Name);
        Assert.True(File.Exists(Path.Combine(_data.Folder, "sites", "home.json")));
        Assert.Equal(Path.GetFullPath(_data.Folder), LocalPaths.Load(_local).DataFolder);
        var settings = AppSettings.Load(_data.Folder);
        Assert.False(settings.WeatherOnStart);
        Assert.Equal("home", settings.DefaultSite);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_missing_data_folder_opens_the_wizard_and_Open_in_Settings_finishes_at_that_tab()
    {
        var folder = Path.Combine(_data.Folder, "fresh");
        var startup = Startup(dataFolder: folder);
        var window = Show(startup);
        await startup.RunAsync();

        var wizard = startup.Wizard!;
        Assert.Equal("Not there yet: it is made when you finish.", wizard.DataFolderNote);
        wizard.Next();
        wizard.SiteLatitude = "50";
        wizard.SiteLongitude = "14";
        wizard.SiteElevation = "300";
        wizard.Next();
        wizard.ScopeName = "Scope";
        wizard.FocalLength = "400";
        wizard.CameraName = "Camera";
        wizard.SensorWidth = "10";
        wizard.SensorHeight = "8";
        wizard.PixelSize = "2.9";
        wizard.Filters.Single(f => f.Name == "Ha").IsChosen = true;
        wizard.Next();
        wizard.UseForecast = wizard.UseSeeing = false;
        wizard.Skip();
        wizard.Skip();
        wizard.Skip();

        wizard.Summary.Single(l => l.Name == "Rig").OpenSettingsCommand.Execute(null);
        await WaitForReadyAsync();

        Assert.Equal("Rigs", _ready!.Value.Tab);
        Assert.True(File.Exists(Path.Combine(folder, "rigs", "main.json")));
        window.Close();
    }

    [AvaloniaFact]
    public async Task With_a_profile_the_wizard_from_Settings_lets_Site_and_Rig_be_skipped()
    {
        var startup = Startup();
        startup.StartWizard(fromSettings: true);
        var wizard = startup.Wizard!;
        Assert.True(wizard.CanCancel);
        wizard.Next();
        Assert.True(wizard.CanSkip);
        Assert.Equal("home2", wizard.SiteName);              // a new Site never takes the name of one that exists
        wizard.Skip();
        Assert.True(wizard.CanSkip);
        wizard.Skip();
        wizard.UseForecast = wizard.UseSeeing = false;
        wizard.Skip();
        wizard.Skip();
        wizard.Skip();
        Assert.DoesNotContain(wizard.Summary, l => l.Line.Blocks);
        Assert.Equal("Kept: home", wizard.Summary.Single(l => l.Name == "Site").Detail);

        wizard.Finish(null);
        await WaitForReadyAsync();
        Assert.NotNull(_ready);
        Assert.Equal(new[] { "home" }, Planner.Core.DataLists.Names(_data.Folder, "sites"));
    }

    [AvaloniaFact]
    public async Task At_night_the_startup_screen_is_red_and_black_only()
    {
        File.WriteAllText(Path.Combine(_data.Folder, "app-settings.json"),
            """{ "settingsVersion": 2, "weatherOnStart": false, "seeingOnStart": false, "nightMode": true }""");
        var startup = Startup(catalogue: Path.Combine(_data.Folder, "no-catalogue"));
        var window = Show(startup);
        await startup.RunAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Theme.NightPalette.Variant, startup.Theme);

        window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame was rendered");
        var folder = Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "startup-night.png");
        frame.Save(path);
        NightModeTests.AssertOnlyRedAndBlack(path);
        window.Close();
    }

    /// <summary>#448: a Site whose pier switch never answers: the screen holds its minimum, says "no answer" and still opens within the cap.</summary>
    [AvaloniaFact]
    public async Task A_device_that_does_not_answer_shows_no_answer_and_the_start_goes_on_after_the_minimum()
    {
        File.WriteAllText(Path.Combine(_data.Folder, "sites", "home.json"), """
            { "schemaVersion": 1, "name": "home", "latitude": 50.0755, "longitude": 14.4378, "elevationM": 250, "timeZone": "Europe/Prague",
              "devices": [ { "role": "power", "name": "Pier switch", "kind": "Shelly", "address": "127.0.0.1:9", "source": "manual" } ] }
            """);
        var switched = 0;
        var reads = new StartupDeviceReads
        {
            Switch = (_, _, _) => { switched++; return new TaskCompletionSource<bool>().Task; },
            Picture = (_, _, _) => Task.CompletedTask,
            Credentials = new MemoryCredentialStore(),
        };
        var startup = Startup(pace: new StartupPace(TimeSpan.FromMilliseconds(800), TimeSpan.FromMilliseconds(300)), devices: reads);
        var window = Show(startup);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await startup.RunAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(_ready);
        Assert.InRange(clock.Elapsed, TimeSpan.FromMilliseconds(780), TimeSpan.FromSeconds(5));
        var line = Assert.Single(startup.DeviceLines);
        Assert.Equal("Site power", line.Name);
        Assert.Equal("✕ no answer", line.WordText);
        Assert.False(line.Line.Blocks);
        Assert.Equal(1, switched);
        Assert.Equal(12, window.GetVisualDescendants().OfType<Controls.SignalMark>().Count());
        window.Close();
    }

    /// <summary>#448, docs/adr/0012: the motto and Ko-fi's dark button by day, also while a problem stops the start; it opens the Ko-fi page.</summary>
    [AvaloniaFact]
    public async Task The_motto_and_the_Ko_fi_button_show_by_day_and_open_the_Ko_fi_page()
    {
        var startup = Startup(catalogue: Path.Combine(_data.Folder, "no-catalogue"));
        var window = Show(startup);
        await startup.RunAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.True(startup.IsStopped);
        Assert.True(Shows(window, "StartupMotto"));
        Assert.Equal("Asterly is free. A coffee keeps the skies clear.", startup.MottoText);
        Assert.True(Shows(window, "KofiButton"));
        Assert.False(Shows(window, "KofiLink"));
        var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "KofiButton");
        Assert.True(button.IsEffectivelyEnabled);
        button.Command!.Execute(null);
        Assert.Equal(new[] { new Uri("https://ko-fi.com/curlycz") }, _opened);
        window.Close();
    }

    [AvaloniaFact]
    public async Task At_night_the_Ko_fi_button_gives_way_to_the_plain_link()
    {
        File.WriteAllText(Path.Combine(_data.Folder, "app-settings.json"),
            """{ "settingsVersion": 2, "weatherOnStart": false, "seeingOnStart": false, "nightMode": true }""");
        var startup = Startup(catalogue: Path.Combine(_data.Folder, "no-catalogue"));
        var window = Show(startup);
        await startup.RunAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.False(Shows(window, "KofiButton"));
        Assert.True(Shows(window, "KofiLink"));
        Assert.True(Shows(window, "StartupMotto"));
        window.Close();
    }
}
