using System.Net;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Engine;
using Planner.Export.Nina;
using Xunit;

namespace Planner.App.Tests;

/// <summary>
/// The one device chip (#379) on the station and on the Site devices, Preflight's reading of the same station (#378), Send with no answer,
/// the backup box and the Sync message (#397). Everything runs against fakes: no real station, switch or camera is called.
/// </summary>
public sealed class DeviceChipAppTests : IDisposable
{
    private readonly TestData _data = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("asterly-chip-").FullName;
    private DateTime _now = new(2026, 11, 16, 22, 30, 0, DateTimeKind.Utc);

    public void Dispose()
    {
        _data.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private StationStatus PolarisConnected() =>
        StationStatus.Of(new Planner.Export.Polaris.PolarisStatus(true, "Idle", "Asterly 2026-11-20 M81", 18, _now, null, "AB12"));

    private StationsViewModel Stations(Func<Station, StationStatus> answer)
    {
        File.WriteAllText(Path.Combine(_folder, StationsFile.FileName), """{ "stations": [] }""");
        var stations = new StationsViewModel(_folder, new MemoryCredentialStore(), (s, _, _) => Task.FromResult(answer(s)), () => _now);
        stations.FormKind = "Polaris";
        stations.FormName = "Test Polaris";
        stations.FormHost = "192.0.2.10";
        stations.FormPassword = "pw";
        stations.AddCommand.Execute(null);
        return stations;
    }

    [Fact]
    [Trait("Requirement", "DEV-003")]
    public async Task The_station_chip_is_answering_then_stale_then_no_answer_as_the_check_ages()
    {
        var stations = Stations(_ => PolarisConnected());
        Assert.Equal(DeviceLink.NotChecked, stations.ActiveChip.Link);          // the connection is off

        stations.Enabled = true;
        await stations.CheckCommand.WaitAsync();
        Assert.Equal(DeviceLink.Answering, stations.ActiveChip.Link);
        Assert.Equal("\u25CF 0 s", stations.ActiveChipText);
        Assert.Equal(StationReach.Answering, stations.Reach);

        _now += TimeSpan.FromMinutes(9);
        Assert.Equal("\u25CF 9 min", stations.ActiveChipText);                  // a Polaris station is checked every 10 minutes
        _now += TimeSpan.FromMinutes(2);
        Assert.Equal("\u25B2 11 min", stations.ActiveChipText);                 // late: stale
        _now += TimeSpan.FromMinutes(30);
        Assert.Equal("\u2715 41 min", stations.ActiveChipText);                 // far too old: no answer

        stations.Enabled = false;
        Assert.Equal(DeviceChip.Unchecked, stations.ActiveChip);
        Assert.Equal(StationReach.Unknown, stations.Reach);
    }

    [Fact]
    [Trait("Requirement", "DEV-003")]
    public async Task A_station_that_did_not_answer_is_no_answer_in_the_chip_in_the_list_and_for_preflight()
    {
        var stations = Stations(s => StationStatus.Failed("timed out", _now));

        stations.Enabled = true;
        await stations.CheckCommand.WaitAsync();

        Assert.Equal(DeviceLink.NoAnswer, stations.ActiveChip.Link);
        Assert.Equal(StationReach.NoAnswer, stations.Reach);
        var choice = Assert.Single(stations.Choices);
        Assert.StartsWith("\u2715", choice.ChipText);
        Assert.Contains("no answer", choice.AccessibleName);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public async Task A_connected_Polaris_station_without_a_filter_list_is_connected_for_the_rail_and_for_preflight()
    {
        var stations = Stations(_ => PolarisConnected());
        stations.Enabled = true;
        await stations.CheckCommand.WaitAsync();

        // One source: the rail's chip, the status bar's words and the reach Preflight reads all say the station answered.
        Assert.Null(stations.Filters);                                          // a Polaris station lists no filter wheel
        Assert.Equal(StationReach.Answering, stations.Reach);
        Assert.StartsWith("\u25CF", stations.ActiveChipText);
        Assert.Equal("Polaris: Test Polaris, sequencer Idle", stations.StatusWords);
    }

    // ---- Send with no answer --------------------------------------------------------------------------------------

    private sealed class NoSender : IStationSender
    {
        public int Calls;
        public Task<SendInspection> InspectAsync(Station station, string? password, CancellationToken cancellationToken) { Calls++; throw new InvalidOperationException(); }
        public Task<SendOutcome> SendAsync(Station station, string? password, string sequenceJson, CancellationToken cancellationToken) { Calls++; throw new InvalidOperationException(); }
    }

    private async Task<MainViewModel> ExportPageAsync(StationsViewModel stations)
    {
        File.WriteAllText(Path.Combine(_data.Folder, "rigs", "full.json"), """
            { "schemaVersion": 1, "name": "full",
              "scope": { "name": "Refractor", "focalLengthMm": 900 },
              "camera": { "name": "Colour camera", "sensorWidthMm": 23.5, "sensorHeightMm": 15.7, "pixelSizeUm": 3.76 },
              "filters": [ { "name": "L-Pro", "kind": "broadband", "flatExposureSec": 1.5 } ],
              "flatsMethod": "panel" }
            """);
        _data.WriteCatalogue();
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now, null, stations: stations, sender: new NoSender())
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
            SelectedRig = "full",
        };
        await model.RefreshAsync();
        model.SelectedPick = model.Picks!.Rows.Single(r => r.Id == "NGC0224");
        model.SelectedStage = model.Stages[4];
        return model;
    }

    [Fact]
    [Trait("Requirement", "DEV-003")]
    public async Task Send_is_off_with_the_reason_when_the_station_did_not_answer_and_on_when_it_did()
    {
        var down = Stations(_ => StationStatus.Failed("timed out", _now));
        var model = await ExportPageAsync(down);
        Assert.Null(model.SendBlockedReason);                                   // not asked yet: Send reads the station itself

        down.Enabled = true;
        await down.CheckCommand.WaitAsync();

        Assert.False(model.CanSend);
        Assert.StartsWith("No answer from Polaris: Test Polaris: timed out", model.SendBlockedReason);

        var up = Stations(_ => PolarisConnected());
        var live = await ExportPageAsync(up);
        up.Enabled = true;
        await up.CheckCommand.WaitAsync();
        Assert.Null(live.SendBlockedReason);
        Assert.True(live.CanSend);
    }

    [Fact]
    [Trait("Requirement", "DEV-003")]
    public async Task The_backup_box_is_never_ticked_while_no_backup_qualifies()
    {
        var model = await ExportPageAsync(Stations(_ => PolarisConnected()));

        Assert.True(model.IncludeBackup);                                       // the choice itself is kept
        Assert.Equal(model.HasBackupCandidate, model.BackupChecked);
        if (!model.HasBackupCandidate)
            Assert.False(model.BackupChecked);                                  // a greyed box beside "Backup · none" is unticked

        model.IncludeBackup = false;
        Assert.False(model.BackupChecked);
    }

    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    [AvaloniaFact]
    [Trait("Requirement", "PREF-001")]
    public async Task Preflight_on_screen_says_connected_without_a_filter_wheel_and_offers_no_connect_button()
    {
        var stations = Stations(_ => PolarisConnected());
        var model = await ExportPageAsync(stations);
        stations.Enabled = true;
        await stations.CheckCommand.WaitAsync();
        model.SelectedStage = model.Stages[3];
        var window = new Views.MainWindow { DataContext = model, Width = 1440, Height = 900 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        // #388: a check's detail sits behind its tile's "i"; open them all to read the station's own words.
        foreach (var toggle in window.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().Where(b => b.Name == "DetailToggle" && b.IsEffectivelyVisible))
            toggle.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        var texts = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();
        Assert.Contains(texts, t => t.Contains("is connected but has not listed a filter wheel"));
        Assert.DoesNotContain(texts, t => t.Contains("is not connected"));
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible), b => Equals(b.Content, "Connect the station"));
        Assert.Matches(@"^\d+ checked · \d+ not checked$", Named<TextBlock>(window, "PreflightChecked").Text ?? "");
        Assert.Contains("not checked", Named<TextBlock>(window, "PreflightHeading").Text ?? "");

        // The status bar and the rail show the same station with the same chip.
        Assert.Contains(texts, t => t.StartsWith("●"));
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Requirement", "PREF-001")]
    public async Task Preflight_on_screen_offers_connect_when_the_station_did_not_answer()
    {
        var stations = Stations(_ => StationStatus.Failed("timed out", _now));
        var model = await ExportPageAsync(stations);
        stations.Enabled = true;
        await stations.CheckCommand.WaitAsync();
        model.SelectedStage = model.Stages[3];
        var window = new Views.MainWindow { DataContext = model, Width = 1440, Height = 900 };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        Assert.Contains(window.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible), b => Equals(b.Content, "Connect the station"));
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible), t => t.Text == "no answer");
        window.Close();
    }

    // ---- Site devices ---------------------------------------------------------------------------------------------

    private sealed class FakeShelly : HttpMessageHandler
    {
        public bool Down;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Down)
                throw new HttpRequestException("no route");
            var text = request.RequestUri!.PathAndQuery == "/shelly" ? """{"gen":3}""" : """{"output":true}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text) });
        }
    }

    [Fact]
    [Trait("Requirement", "DEV-003")]
    public async Task A_switch_has_a_chip_for_reachability_and_a_separate_word_for_its_state()
    {
        var shelly = new FakeShelly();
        var http = new HttpClient(shelly);
        var clients = new SiteDeviceClients(new ShellyClient(http), new PictureFeedClient(http, http), new OnvifClient(http), new MemoryCredentialStore());
        var power = new PowerDeviceViewModel("home", new SiteDevice(SiteDeviceRole.Power, "Pier power", "Shelly", "192.0.2.131", null, Source.Manual), clients)
        {
            UtcNow = () => _now,
        };
        Assert.Equal("\u25CB", power.ChipText);
        Assert.Equal("unknown", power.SwitchWord);

        power.SetActiveForTests(true);
        await Task.Delay(150);

        Assert.Equal("on", power.SwitchWord);
        Assert.Equal(DeviceLink.Answering, power.Chip.Link);
        Assert.StartsWith("\u25CF", power.ChipText);

        _now += TimeSpan.FromSeconds(20);                                       // the device is read every 10 s; 20 s without a read is late
        Assert.Equal("\u25B2 20 s", power.ChipText);
        Assert.Equal("on", power.SwitchWord);                                   // the switch word does not turn into reachability
        _now += TimeSpan.FromSeconds(40);
        Assert.Equal(DeviceLink.NoAnswer, power.Chip.Link);

        power.SetActiveForTests(false);
        Assert.Equal("\u25CB", power.ChipText);
    }

    [Fact]
    [Trait("Requirement", "DEV-003")]
    public async Task A_device_that_refuses_is_no_answer_at_once()
    {
        var shelly = new FakeShelly { Down = true };
        var http = new HttpClient(shelly);
        var clients = new SiteDeviceClients(new ShellyClient(http), new PictureFeedClient(http, http), new OnvifClient(http), new MemoryCredentialStore());
        var power = new PowerDeviceViewModel("home", new SiteDevice(SiteDeviceRole.Power, "Pier power", "Shelly", "192.0.2.131", null, Source.Manual), clients)
        {
            UtcNow = () => _now,
        };

        power.SetActiveForTests(true);
        await Task.Delay(150);

        Assert.Equal(DeviceLink.NoAnswer, power.Chip.Link);
        Assert.StartsWith("\u2715", power.ChipText);
        power.SetActiveForTests(false);
    }

    // ---- Sync ------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "SYNC-022")]
    public void A_data_folder_that_is_not_a_git_folder_gets_plain_words_not_the_git_error()
    {
        const string raw = "Path 'ux-run2' doesn't point at a valid Git repository or workdir.";

        Assert.Equal(SyncViewModel.NotSyncedFolder, SyncViewModel.PlainWords(raw));
        Assert.Equal("This data folder is not your synced copy; Sync is off for it.", SyncViewModel.NotSyncedFolder);
        Assert.Equal("The repo could not be reached.", SyncViewModel.PlainWords("The repo could not be reached."));
        Assert.Null(SyncViewModel.PlainWords(null));
    }
}
