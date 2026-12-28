using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Planner.App.ViewModels;
using Planner.App.Views;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

/// <summary>
/// #447: the updater as the app uses it, against a fake GitHub on loopback: the question at start, Later / Skip / the setting, offline,
/// Check now, the checksum, the hold for a running night and the hand-over to the swap script (which is not run here).
/// </summary>
public sealed class UpdaterAppTests : IDisposable
{
    private const string Latest = "/repos/xlazam01/Asterly/releases/latest";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "asterly-updater-app-" + Guid.NewGuid().ToString("N"));
    private readonly FakeReleaseServer _server = new();
    private AppSettings _settings;
    private readonly List<string> _scripts = new();
    private int _exits;

    public UpdaterAppTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "data"));
        Directory.CreateDirectory(Path.Combine(_root, "Asterly"));
        Directory.CreateDirectory(Path.Combine(_root, "local"));
        File.WriteAllText(Path.Combine(_root, "Asterly", "Asterly.exe"), "old");
        File.WriteAllText(Path.Combine(_root, "Asterly", AppFiles.ListName), "Asterly.exe\n");
        _settings = AppSettings.Load(Path.Combine(_root, "data"));
    }

    public void Dispose()
    {
        _server.Dispose();
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }

    private string AppFolder => Path.Combine(_root, "Asterly");

    private UpdaterViewModel Updater(string running = "0.1.0", Func<string?>? hold = null, bool network = true, string? dataFolder = null) =>
        new(new UpdateClient(new HttpClient(), running, _server.BaseUri), running, () => _settings, change => _settings = change(_settings),
            () => new DateTimeOffset(2026, 11, 21, 20, 0, 0, TimeSpan.Zero))
        {
            AppFolder = AppFolder,
            ExeName = "Asterly.exe",
            WorkFolder = Path.Combine(_root, "work"),
            LocalFolder = Path.Combine(_root, "local"),
            Kept = () => new (string, string?)[] { ("data folder", dataFolder ?? Path.Combine(_root, "data")) },
            HoldReason = hold ?? (() => null),
            NetworkAvailable = () => network,
            Arguments = new[] { "--data", Path.Combine(_root, "data") },
            RunScript = path => { _scripts.Add(path); return true; },
            Exit = () => _exits++,
        };

    private void Publish(string tag, byte[]? zip = null, string? checksum = null)
    {
        var version = tag.TrimStart('v');
        var name = $"Asterly-{version}-win-x64.zip";
        zip ??= Zip(("Asterly.exe", "new"), ("Planner.App.exe", "new"), (AppFiles.ListName, "Asterly.exe\nPlanner.App.exe\n"));
        _server.Answer("/dl/" + name, zip);
        _server.Answer("/dl/" + name + ".sha256", 200, (checksum ?? Convert.ToHexString(SHA256.HashData(zip)).ToLowerInvariant()) + "  " + name, "text/plain");
        _server.Answer(Latest, 200, new JsonObject
        {
            ["tag_name"] = tag,
            ["draft"] = false,
            ["prerelease"] = false,
            ["published_at"] = "2026-11-20T18:00:00Z",
            ["html_url"] = $"https://github.com/xlazam01/Asterly/releases/tag/{tag}",
            ["body"] = "- The updater\n- Faster Pick",
            ["assets"] = new JsonArray(
                new JsonObject { ["name"] = name, ["browser_download_url"] = _server.Url("dl/" + name).AbsoluteUri },
                new JsonObject { ["name"] = name + ".sha256", ["browser_download_url"] = _server.Url("dl/" + name + ".sha256").AbsoluteUri }),
        }.ToJsonString());
    }

    private static byte[] Zip(params (string Name, string Text)[] entries)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in entries)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(text);
            }

        return memory.ToArray();
    }

    [Fact]
    public async Task A_newer_release_is_offered_at_start_with_its_notes()
    {
        Publish("v0.2.0");
        var updater = Updater();

        await updater.StartAsync();

        Assert.Equal(UpdatePhase.Offer, updater.Phase);
        Assert.Equal("Asterly 0.2.0 is available", updater.Title);
        Assert.Contains("You run 0.1.0.", updater.Subtitle);
        Assert.Contains("The updater", updater.Notes);
        Assert.True(updater.CanUpdateHere);
        Assert.Equal("Asterly/0.1.0", Assert.Single(_server.Requests).Headers["User-Agent"]);
        Assert.Equal("Latest release: 0.2.0 (checked 2026-11-21)", updater.AboutLatest);
    }

    [Fact]
    public async Task The_same_version_is_not_offered()
    {
        Publish("v0.1.0");
        var updater = Updater();

        await updater.StartAsync();

        Assert.Equal(UpdatePhase.None, updater.Phase);
        Assert.Equal("0.1.0", _settings.LatestKnownVersion);
    }

    [Fact]
    public async Task Later_asks_again_at_the_next_start()
    {
        Publish("v0.2.0");
        var first = Updater();
        await first.StartAsync();
        first.LaterCommand.Execute(null);
        Assert.False(first.IsOpen);

        var next = Updater();
        await next.StartAsync();

        Assert.Equal(UpdatePhase.Offer, next.Phase);
    }

    [Fact]
    public async Task Skip_stays_quiet_until_a_newer_version()
    {
        Publish("v0.2.0");
        var first = Updater();
        await first.StartAsync();
        first.SkipCommand.Execute(null);
        Assert.Equal("0.2.0", AppSettings.Load(Path.Combine(_root, "data")).SkippedVersion);

        var again = Updater();
        await again.StartAsync();
        Assert.Equal(UpdatePhase.None, again.Phase);

        Publish("v0.2.1");
        var newer = Updater();
        await newer.StartAsync();
        Assert.Equal(UpdatePhase.Offer, newer.Phase);
        Assert.Equal("0.2.1", newer.Release!.Version.ToString());
    }

    [Fact]
    public async Task Check_now_shows_even_a_skipped_version()
    {
        Publish("v0.2.0");
        _settings = _settings.WithUpdates(skippedVersion: "0.2.0");
        var updater = Updater();

        updater.CheckNowCommand.Execute(null);
        await updater.CheckNowCommand.WaitAsync();

        Assert.Equal("Asterly 0.2.0 is available.", updater.CheckText);
        Assert.Equal(UpdatePhase.Offer, updater.Phase);
        Assert.Equal("Last checked 2026-11-21 " + new DateTimeOffset(2026, 11, 21, 20, 0, 0, TimeSpan.Zero).ToLocalTime().ToString("HH:mm") + ".", updater.LastCheckText);
    }

    [Fact]
    public async Task With_the_setting_off_nothing_is_asked()
    {
        Publish("v0.2.0");
        var updater = Updater();
        updater.CheckAtStart = false;
        Assert.False(AppSettings.Load(Path.Combine(_root, "data")).CheckUpdatesAtStart);

        await updater.StartAsync();

        Assert.Empty(_server.Requests);
        Assert.False(updater.IsOpen);
    }

    [Fact]
    public async Task Offline_or_without_a_network_nothing_is_asked()
    {
        Publish("v0.2.0");
        _settings = _settings.WithSkyMode(AppSettings.SkyOfflineMode);
        await Updater().StartAsync();
        _settings = _settings.WithSkyMode(AppSettings.SkyCached);
        await Updater(network: false).StartAsync();

        Assert.Empty(_server.Requests);

        _settings = _settings.WithSkyMode(AppSettings.SkyOfflineMode);
        var updater = Updater();
        updater.CheckNowCommand.Execute(null);
        await updater.CheckNowCommand.WaitAsync();
        Assert.StartsWith("Offline:", updater.CheckText);
        Assert.Empty(_server.Requests);
    }

    [Fact]
    public async Task A_check_that_fails_at_start_says_nothing()
    {
        _server.Answer(Latest, 403, "{\"message\":\"API rate limit exceeded\"}");
        var updater = Updater();

        await updater.StartAsync();

        Assert.False(updater.IsOpen);
        Assert.Null(_settings.LastUpdateCheck);
    }

    [Fact]
    public async Task Update_now_downloads_verifies_stages_and_hands_over_to_the_script()
    {
        Publish("v0.2.0");
        var updater = Updater();
        await updater.StartAsync();

        updater.UpdateNowCommand.Execute(null);
        await updater.UpdateNowCommand.WaitAsync();

        var staging = UpdateSwap.StagingFolder(AppFolder);
        Assert.Equal("new", File.ReadAllText(Path.Combine(staging, "Asterly.exe")));
        Assert.Equal("old", File.ReadAllText(Path.Combine(AppFolder, "Asterly.exe")));   // swapped only by the script, after exit
        var script = File.ReadAllText(Assert.Single(_scripts));
        Assert.Contains($"$asterly = {Environment.ProcessId}", script);
        Assert.Contains("$version = '0.2.0'", script);
        Assert.Contains("--data", script);
        Assert.Equal(1, _exits);
        Assert.Equal(100, updater.Progress);
    }

    [Fact]
    public async Task A_wrong_checksum_leaves_the_installed_version_and_says_why()
    {
        Publish("v0.2.0", checksum: new string('a', 64));
        var updater = Updater();
        await updater.StartAsync();

        updater.UpdateNowCommand.Execute(null);
        await updater.UpdateNowCommand.WaitAsync();

        Assert.Equal(UpdatePhase.Failed, updater.Phase);
        Assert.Equal("Asterly 0.2.0 was not installed", updater.Title);
        Assert.Contains("does not match its checksum", updater.Message);
        Assert.False(Directory.Exists(UpdateSwap.StagingFolder(AppFolder)));
        Assert.Equal("old", File.ReadAllText(Path.Combine(AppFolder, "Asterly.exe")));
        Assert.Empty(_scripts);
        Assert.Equal(0, _exits);
    }

    [Fact]
    public async Task A_running_night_holds_the_restart()
    {
        Publish("v0.2.0");
        string? hold = "the framing has unsaved changes; save or undo them first";
        var updater = Updater(hold: () => hold);
        await updater.StartAsync();

        updater.UpdateNowCommand.Execute(null);
        await updater.UpdateNowCommand.WaitAsync();

        Assert.Equal(UpdatePhase.Ready, updater.Phase);
        Assert.Contains("The restart waits: the framing has unsaved changes", updater.Message);
        Assert.Empty(_scripts);
        Assert.Equal(0, _exits);

        hold = null;
        updater.RestartCommand.Execute(null);

        Assert.Single(_scripts);
        Assert.Equal(1, _exits);
    }

    [Fact]
    public async Task A_data_folder_inside_the_app_folder_stops_before_the_download()
    {
        Publish("v0.2.0");
        var inside = Path.Combine(AppFolder, "astro-data");
        Directory.CreateDirectory(inside);
        var updater = Updater(dataFolder: inside);
        await updater.StartAsync();
        var asked = _server.Requests.Count;

        updater.UpdateNowCommand.Execute(null);
        await updater.UpdateNowCommand.WaitAsync();

        Assert.Equal(UpdatePhase.Failed, updater.Phase);
        Assert.Contains("data folder is inside Asterly's folder", updater.Message);
        Assert.Equal(asked, _server.Requests.Count);
        Assert.Empty(_scripts);
    }

    [Fact]
    public async Task A_file_of_the_users_in_the_app_folder_stops_before_the_download()
    {
        Publish("v0.2.0");
        var mine = Path.Combine(AppFolder, "holiday.jpg");
        File.WriteAllText(mine, "mine");
        var updater = Updater();
        await updater.StartAsync();
        var asked = _server.Requests.Count;

        updater.UpdateNowCommand.Execute(null);
        await updater.UpdateNowCommand.WaitAsync();

        Assert.Equal(UpdatePhase.Failed, updater.Phase);
        Assert.Contains("holiday.jpg", updater.Message);
        Assert.Equal(asked, _server.Requests.Count);
        Assert.Empty(_scripts);
        Assert.Equal("mine", File.ReadAllText(mine));
    }

    [Fact]
    public async Task A_build_without_Asterly_exe_opens_the_release_page_instead()
    {
        Publish("v0.2.0");
        File.Delete(Path.Combine(AppFolder, "Asterly.exe"));
        var opened = new List<Uri>();
        var updater = Updater();
        updater.OpenPage = opened.Add;
        await updater.StartAsync();

        Assert.False(updater.CanUpdateHere);
        Assert.True(updater.ShowOpenPage);
        updater.OpenPageCommand.Execute(null);
        Assert.Equal("https://github.com/xlazam01/Asterly/releases/tag/v0.2.0", Assert.Single(opened).AbsoluteUri);
    }

    [Fact]
    public async Task The_next_start_says_how_the_swap_went()
    {
        File.WriteAllText(Path.Combine(_root, "local", UpdateSwap.ResultFileName), "ok 0.2.0");
        _settings = _settings.WithUpdates(checkAtStart: false);
        var updater = Updater(running: "0.2.0");

        await updater.StartAsync();

        Assert.Equal(UpdatePhase.Notice, updater.Phase);
        Assert.Equal("Asterly is updated to 0.2.0", updater.Title);
        Assert.Contains("Asterly.previous", updater.Message);
        Assert.False(File.Exists(Path.Combine(_root, "local", UpdateSwap.ResultFileName)));
    }

    [Fact]
    public void The_update_choices_are_kept_in_the_settings_file()
    {
        _settings = _settings.WithUpdates(checkAtStart: false, preReleases: true, skippedVersion: "0.3.0",
            lastCheck: new DateTimeOffset(2026, 11, 21, 20, 0, 0, TimeSpan.Zero), latestKnown: "0.3.0");

        var read = AppSettings.Load(Path.Combine(_root, "data"));

        Assert.False(read.CheckUpdatesAtStart);
        Assert.True(read.UpdatePreReleases);
        Assert.Equal("0.3.0", read.SkippedVersion);
        Assert.Equal(new DateTimeOffset(2026, 11, 21, 20, 0, 0, TimeSpan.Zero), read.LastUpdateCheck);
        Assert.Equal("0.3.0", read.LatestKnownVersion);
        Assert.True(AppSettings.Load(Path.Combine(_root, "elsewhere")).CheckUpdatesAtStart);   // on by default
    }

    /// <summary>The question lies over the page, as the framing question does (#440): the page does not move when it appears.</summary>
    [AvaloniaFact]
    public async Task The_question_lies_over_the_page()
    {
        Publish("v0.2.0");
        using var data = new TestData();
        var vm = new MainViewModel(new PlanService(), data.Folder, null, () => TestData.Now) { SelectedRig = "main" };
        var updater = Updater();
        vm.Updater = updater;
        var window = new MainWindow { DataContext = vm, Width = 1400, Height = 1000 };
        window.Show();
        await vm.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        var stage = window.FindControl<Control>("StageArea")!;
        var prompt = window.FindControl<Border>("UpdatePrompt")!;
        var before = stage.TranslatePoint(default, window);
        Assert.False(prompt.IsVisible);

        await updater.StartAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.True(prompt.IsEffectivelyVisible);
        Assert.Equal(before, stage.TranslatePoint(default, window));
        Assert.True(prompt.ZIndex > window.FindControl<Control>("StageSplit")!.ZIndex);
        Assert.True(window.FindControl<Button>("UpdateNowButton")!.IsEffectivelyVisible);
        Assert.True(window.FindControl<Button>("UpdateSkipButton")!.IsEffectivelyVisible);

        updater.LaterCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(prompt.IsVisible);
        window.Close();
    }
}
