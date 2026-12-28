using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Engine;
using Planner.Export.Nina;

namespace Planner.App.Tests;

public sealed class StationsAppTests : IDisposable
{
    private readonly TestData _data = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("asterly-nina-").FullName;
    private static readonly DateTime Now = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);

    // Most tests start from an instance list the owner emptied; a first start without the file is tested on its own below.
    public StationsAppTests() => File.WriteAllText(Path.Combine(_folder, StationsFile.FileName), """{ "stations": [] }""");

    public void Dispose()
    {
        _data.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private sealed class Calls
    {
        public List<(Station Instance, string? Password)> Made { get; } = new();
        public Func<Station, StationStatus> Answer { get; set; } = _ => Ok("L-Pro");
        public TaskCompletionSource? Hold { get; set; }
    }

    private static StationStatus Ok(params string[] filters) => StationStatus.Of(new NinaStatus(true, "2.2.15.2", "3.2.0.9001", true, filters, Now, null));

    private StationsViewModel Create(Calls calls, ICredentialStore? credentials = null) => new(
        _folder, credentials ?? new MemoryCredentialStore(),
        async (instance, password, _) =>
        {
            calls.Made.Add((instance, password));
            if (calls.Hold is { } hold)
                await hold.Task;
            return calls.Answer(instance);
        },
        () => Now);

    private static void Fill(StationsViewModel nina, string name = "AstroPC", string host = "astropc", string port = "1888", string user = "", string password = "")
    {
        nina.FormName = name;
        nina.FormHost = host;
        nina.FormPort = port;
        nina.FormUser = user;
        nina.FormPassword = password;
        nina.AddCommand.Execute(null);
    }

    [Fact]
    [Trait("Requirement", "NINA-002")]
    public void A_first_start_has_this_PC_ready_on_localhost_and_switched_off()
    {
        File.Delete(Path.Combine(_folder, StationsFile.FileName));
        var calls = new Calls();

        var settings = StationsFile.Load(_folder);
        var nina = Create(calls);

        var instance = Assert.Single(settings.Stations);
        Assert.Equal(("This PC", "localhost", 1888, "v2"), (instance.Name, instance.Host, instance.Port, instance.ApiVersion));
        Assert.False(settings.Enabled);
        Assert.Equal("○ NINA: This PC off", nina.StatusLine);
        Assert.Empty(calls.Made);                                      // ready, but nothing is asked until it is switched on
    }

    [Fact]
    [Trait("Requirement", "NINA-002")]
    public void Nothing_is_called_until_an_instance_is_added_and_the_connection_is_switched_on()
    {
        var calls = new Calls();
        var nina = Create(calls);
        Assert.Equal("○ Station: not set up", nina.StatusLine);
        Assert.False(nina.HasStations);
        Assert.Null(nina.Filters);

        nina.Enabled = true;                                           // nothing to switch on yet
        Assert.False(nina.Enabled);

        Fill(nina);
        Assert.Equal("○ NINA: AstroPC off", nina.StatusLine);
        Assert.Empty(calls.Made);
    }

    [Fact]
    [Trait("Requirement", "NINA-002")]
    public async Task Switching_on_checks_once_and_the_status_says_what_was_found()
    {
        var calls = new Calls();
        var nina = Create(calls);
        var changed = 0;
        nina.Changed += () => changed++;
        Fill(nina);

        nina.Enabled = true;
        await nina.CheckCommand.WaitAsync();

        Assert.Single(calls.Made);
        Assert.Equal("● NINA: AstroPC, NINA 3.2.0.9001", nina.StatusLine);
        Assert.Equal(new[] { "L-Pro" }, nina.Filters);
        Assert.Contains(nina.Details, l => l.StartsWith("Advanced API 2.2.15.2, NINA 3.2.0.9001"));
        Assert.Contains(nina.Details, l => l.StartsWith("Filter wheel connected, 1 filter: L-Pro"));
        Assert.True(changed > 0);

        nina.Enabled = false;
        Assert.Equal("○ NINA: AstroPC off", nina.StatusLine);
        Assert.Null(nina.Filters);                                     // an old answer is not kept once it is off
    }

    [Fact]
    [Trait("Requirement", "NINA-002")]
    public async Task A_failed_check_shows_the_reason_and_no_filters()
    {
        var calls = new Calls { Answer = _ => StationStatus.Of(NinaStatus.Failed("connection refused (is NINA running?)", Now)) };
        var nina = Create(calls);
        Fill(nina);

        nina.Enabled = true;
        await nina.CheckCommand.WaitAsync();

        // #182: the status bar keeps the short form, so a long reason never pushes the forecast credit off it; the reason is the tooltip.
        Assert.Equal("○ NINA: AstroPC not reachable", nina.StatusLine);
        Assert.StartsWith("Not connected: connection refused (is NINA running?)", nina.StatusTip);
        Assert.Null(nina.Filters);
        Assert.Contains(nina.Details, l => l.StartsWith("Not connected: connection refused"));
    }

    [Fact]
    [Trait("Requirement", "NINA-002")]
    public async Task An_answer_that_arrives_after_the_connection_was_switched_off_is_dropped()
    {
        var hold = new TaskCompletionSource();
        var calls = new Calls { Hold = hold };
        var nina = Create(calls);
        Fill(nina);

        nina.Enabled = true;
        nina.Enabled = false;
        hold.SetResult();
        await nina.CheckCommand.WaitAsync();

        Assert.Equal("○ NINA: AstroPC off", nina.StatusLine);
        Assert.Null(nina.Status);
    }

    [Fact]
    [Trait("Requirement", "NINA-002")]
    public void Instances_are_saved_without_the_password_which_goes_to_the_credential_store_and_come_back_after_a_restart()
    {
        var credentials = new MemoryCredentialStore();
        var nina = Create(new Calls(), credentials);

        Fill(nina, "AstroPC", "astropc", "1889", "martin", "s3cret");

        var text = File.ReadAllText(Path.Combine(_folder, StationsFile.FileName));
        Assert.DoesNotContain("s3cret", text);
        Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("s3cret", credentials.Secrets[StationsFile.CredentialKey(new Station(StationKind.Nina, "AstroPC", "", 0))]);
        Assert.Equal("", nina.FormPassword);                           // the form forgets it

        var again = Create(new Calls(), credentials);
        var instance = Assert.Single(again.StationNames);
        Assert.Equal("AstroPC", instance);
        Assert.Equal(new Station(StationKind.Nina, "AstroPC", "astropc", 1889, "v2", "martin"), again.ActiveStation);
        Assert.False(again.Enabled);                                   // still off until the owner switches it on
    }

    [Fact]
    [Trait("Requirement", "NINA-002")]
    public async Task The_password_is_read_from_the_store_only_for_the_check_and_only_when_a_user_is_set()
    {
        var credentials = new MemoryCredentialStore();
        var calls = new Calls();
        var nina = Create(calls, credentials);
        Fill(nina, "A", "localhost", "1888", "martin", "s3cret");
        nina.Enabled = true;
        await nina.CheckCommand.WaitAsync();
        Assert.Equal("s3cret", calls.Made[^1].Password);

        Fill(nina, "B", "localhost");                                  // no user: no password is stored or sent
        Assert.False(credentials.Secrets.ContainsKey(StationsFile.CredentialKey(new Station(StationKind.Nina, "B", "", 0))));
        Assert.Equal("B", nina.SelectedName);                          // adding selects the new instance
        await RecheckAsync(nina);
        Assert.Equal("B", calls.Made[^1].Instance.Name);
        Assert.Null(calls.Made[^1].Password);
    }

    [Fact]
    [Trait("Requirement", "CRED-005")]
    public async Task A_NINA_whose_password_is_missing_is_not_called_and_says_why()
    {
        var credentials = new MemoryCredentialStore();
        var calls = new Calls();
        var nina = Create(calls, credentials);
        Fill(nina, "A", "astropc", "1888", "martin", "s3cret");
        credentials.Secrets.Clear();                                   // as on a second machine: the instance is known, the password is not

        nina.Enabled = true;
        await nina.CheckCommand.WaitAsync();

        Assert.Empty(calls.Made);
        Assert.StartsWith("Not connected: password missing", nina.StatusTip);
    }

    [Fact]
    [Trait("Requirement", "CRED-005")]
    public void An_instance_with_a_login_is_not_added_when_the_store_cannot_keep_the_password()
    {
        var nina = Create(new Calls(), new UnavailableCredentialStore("none on this system"));

        Fill(nina, "A", "astropc", "1888", "martin", "s3cret");

        Assert.Equal("The credential store (none on this system) is unavailable, so the password cannot be kept.", nina.FormMessage);
        Assert.False(nina.HasStations);

        Fill(nina, "A", "astropc");                                    // without a login there is nothing to keep
        Assert.True(nina.HasStations);
    }

    [Theory]
    [Trait("Requirement", "NINA-002")]
    [InlineData("", "localhost", "1888", "name")]
    [InlineData("A", "bad host", "1888", "host")]
    [InlineData("A", "localhost", "abc", "port")]
    [InlineData("A", "localhost", "99999", "port")]
    public void A_bad_form_is_refused_with_a_reason_and_nothing_is_saved(string name, string host, string port, string expected)
    {
        var nina = Create(new Calls());

        Fill(nina, name, host, port);

        Assert.Contains(expected, nina.FormMessage);
        Assert.False(nina.HasStations);
        Assert.Empty(StationsFile.Load(_folder).Stations);       // the saved list is still the empty one
    }

    [Fact]
    [Trait("Requirement", "NINA-002")]
    public void A_name_can_be_used_once_and_removing_an_instance_removes_its_password()
    {
        var credentials = new MemoryCredentialStore();
        var nina = Create(new Calls(), credentials);
        Fill(nina, "A", "localhost", user: "u", password: "p");

        Fill(nina, "A", "other");
        Assert.Contains("already a station named A", nina.FormMessage);

        nina.RemoveCommand.Execute(null);
        Assert.False(nina.HasStations);
        Assert.Empty(credentials.Secrets);
        Assert.Equal("○ Station: not set up", nina.StatusLine);
        Assert.Empty(StationsFile.Load(_folder).Stations);
    }

    [Fact]
    [Trait("Requirement", "NINA-002")]
    public void An_instance_on_the_network_without_a_login_gets_a_warning_and_a_local_one_does_not()
    {
        var nina = Create(new Calls());
        Fill(nina, "Local", "localhost");
        Assert.Null(nina.RemoteWarning);

        Fill(nina, "Remote", "astropc");
        nina.SelectedName = "Remote";
        Assert.Contains("astropc is on the network", nina.RemoteWarning);
        Assert.Contains("no login", nina.RemoteWarning);

        Fill(nina, "Safe", "astropc2", user: "u", password: "p");
        nina.SelectedName = "Safe";
        Assert.Null(nina.RemoteWarning);                               // a login is set, so the warning does not apply
    }

    [Fact]
    [Trait("Requirement", "NINA-002")]
    public void The_instance_file_ignores_bad_entries_and_a_damaged_file_means_no_instances()
    {
        File.WriteAllText(Path.Combine(_folder, StationsFile.FileName), """
            { "enabled": true, "active": "B", "instances": [ { "name": "A", "host": "a b", "port": 1888 }, { "name": "B", "host": "b", "port": 1888, "apiVersion": "v3" }, { "name": "B", "host": "dup" } ] }
            """);
        var settings = StationsFile.Load(_folder);
        Assert.Equal(new[] { new Station(StationKind.Nina, "B", "b", 1888, "v3") }, settings.Stations);
        Assert.True(settings.Enabled);

        File.WriteAllText(Path.Combine(_folder, StationsFile.FileName), "{ not json");
        Assert.Empty(StationsFile.Load(_folder).Stations);
    }

    // ---- Preflight and the status bar ----------------------------------------------------------------------------

    private MainViewModel CreateMain(StationsViewModel nina)
    {
        _data.WriteCatalogue();
        return new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now, stations: nina)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
            SelectedRig = "main",
        };
    }

    [Fact]
    [Trait("Requirement", "NINA-003")]
    public async Task Preflight_compares_the_rigs_filters_with_the_wheel_when_a_NINA_is_connected_and_says_not_checked_otherwise()
    {
        var calls = new Calls();
        var nina = Create(calls);
        var model = CreateMain(nina);
        await model.RefreshAsync();

        PreflightRow Row() => model.SelectedPreflight!.Rows.Single(r => r.Title is "NINA filters" or "Station filters");
        Assert.Null(Row().Signal.Value);                               // no station: not checked
        Assert.Equal("Station filters", Row().Title);
        Assert.Contains("No station is set up", Row().Detail);

        Fill(nina);
        nina.Enabled = true;
        await nina.CheckCommand.WaitAsync();
        Assert.Equal(10, Row().Signal.Value);                          // the test Rig has L-Pro and the wheel reports L-Pro
        Assert.Equal("NINA filters", Row().Title);                     // #340: named after the active station's type
        Assert.Contains("NINA: AstroPC", Row().Detail);
        Assert.Equal("● NINA: AstroPC, NINA 3.2.0.9001", model.StationBarText);

        calls.Answer = _ => Ok("Ha", "OIII");
        await RecheckAsync(nina);
        Assert.Equal(6, Row().Signal.Value);
        Assert.Contains("no filter named L-Pro", Row().Detail);

        nina.Enabled = false;
        Assert.Null(Row().Signal.Value);                               // off again: back to not checked
        Assert.Equal("○ NINA: AstroPC off", model.StationBarText);
    }

    private static async Task RecheckAsync(StationsViewModel nina)
    {
        nina.CheckCommand.Execute(null);
        await nina.CheckCommand.WaitAsync();
    }

    [AvaloniaFact]
    [Trait("Requirement", "NINA-002")]
    public async Task The_status_bar_button_opens_the_NINA_section_of_Settings_to_add_and_check_an_instance()
    {
        var calls = new Calls();
        var nina = Create(calls);
        var model = CreateMain(nina);
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        Dispatcher.UIThread.RunJobs();

        var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "NinaStatusButton");
        // #379: the status bar draws the device chip, then the station and what it said.
        string BarText() => string.Join(" ", button.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
        Assert.Equal("○ Station: not set up", BarText());
        button.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.True(model.IsSettingsOpen);
        Assert.Equal("Stations", model.Settings.SelectedTab);
        var panel = window.GetVisualDescendants().OfType<Views.StationsView>().Single(v => v.IsEffectivelyVisible);
        Fill(nina, "AstroPC", "astropc");
        nina.Enabled = true;
        await nina.CheckCommand.WaitAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("● 0 s NINA: AstroPC, NINA 3.2.0.9001", BarText());
        var texts = panel!.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains(texts, t => t != null && t.StartsWith("astropc is on the network"));
        Assert.Contains(texts, t => t != null && t.StartsWith("Filter wheel connected"));
        Assert.Contains(panel.GetVisualDescendants().OfType<Button>(), b => b.Name == "NinaCheckButton" && b.IsEffectivelyVisible);
    }

    // ---- Polaris stations and the list (#309) ---------------------------------------------------------------------

    private static void FillPolaris(StationsViewModel stations, string name = "Polaris", string host = "192.0.2.45", string password = "pw", string certificate = "")
    {
        stations.FormKind = "Polaris";
        stations.FormName = name;
        stations.FormHost = host;
        stations.FormPassword = password;
        stations.FormCertificate = certificate;
        stations.AddCommand.Execute(null);
    }

    private static StationStatus PolarisOk(string state = "Idle", string? document = "Untitled Sequence", int nodes = 1) =>
        StationStatus.Of(new Planner.Export.Polaris.PolarisStatus(true, state, document, nodes, Now, null, "AB12"));

    [Fact]
    [Trait("Requirement", "STN-001")]
    public void A_Polaris_station_takes_its_port_from_its_type_keeps_its_password_only_in_the_store_and_needs_one()
    {
        var credentials = new MemoryCredentialStore();
        var stations = Create(new Calls(), credentials);
        stations.FormKind = "Polaris";
        Assert.Equal("5000", stations.FormPort);                       // the port follows the type
        stations.FormKind = "NINA";
        Assert.Equal("1888", stations.FormPort);

        FillPolaris(stations, password: "");
        Assert.Contains("needs its password", stations.FormMessage);
        Assert.False(stations.HasStations);

        FillPolaris(stations, password: "pw", certificate: "ab:cd");
        Assert.Contains("64 hexadecimal digits", stations.FormMessage);

        var pin = new string('a', 64);
        FillPolaris(stations, password: "pw", certificate: pin);

        var station = stations.ActiveStation!;
        Assert.Equal((StationKind.Polaris, 5000, pin.ToUpperInvariant()), (station.Kind, station.Port, station.PinnedFingerprint));
        Assert.Equal("pw", credentials.Secrets["Asterly Polaris Polaris"]);
        var text = File.ReadAllText(Path.Combine(_folder, StationsFile.FileName));
        Assert.DoesNotContain("\"pw\"", text);
        Assert.Contains("\"type\": \"polaris\"", text);
        Assert.Equal(station, Create(new Calls(), credentials).ActiveStation);     // back after a restart
    }

    [Fact]
    [Trait("Requirement", "STN-001")]
    public void The_older_NINA_instance_file_becomes_NINA_stations_once_and_is_then_left_alone()
    {
        File.Delete(Path.Combine(_folder, StationsFile.FileName));
        File.WriteAllText(Path.Combine(_folder, StationsFile.LegacyFileName), """
            { "enabled": true, "active": "AstroPC", "instances": [ { "name": "AstroPC", "host": "astropc", "port": 1889, "apiVersion": "v3", "user": "martin" } ] }
            """);

        var settings = StationsFile.Load(_folder);

        Assert.Equal(new[] { new Station(StationKind.Nina, "AstroPC", "astropc", 1889, "v3", "martin") }, settings.Stations);
        Assert.True(settings.Enabled);
        Assert.True(File.Exists(Path.Combine(_folder, StationsFile.FileName)));   // migrated
        Assert.Equal("Asterly NINA AstroPC", StationsFile.CredentialKey(settings.Stations[0]));   // the same credential key as before

        File.WriteAllText(Path.Combine(_folder, StationsFile.LegacyFileName), """{ "instances": [] }""");
        Assert.Single(StationsFile.Load(_folder).Stations);            // stations.json wins from now on
    }

    [Fact]
    [Trait("Requirement", "STN-002")]
    public async Task A_Polaris_station_shows_the_sequencer_state_and_what_is_loaded_in_the_status_bar_and_panel()
    {
        var calls = new Calls { Answer = _ => PolarisOk("Running", "Asterly 2026-11-20 M81", 12) };
        var stations = Create(calls);
        FillPolaris(stations);
        Assert.Equal("○ Polaris: Polaris off", stations.StatusLine);

        stations.Enabled = true;
        await stations.CheckCommand.WaitAsync();

        Assert.Equal("● Polaris: Polaris, sequencer Running", stations.StatusLine);
        Assert.Contains("Sequencer Running", stations.Details);
        Assert.Contains("Loaded: Asterly 2026-11-20 M81, 12 nodes", stations.Details);
        Assert.Contains("Certificate SHA-256 AB12", stations.Details);
        Assert.Null(stations.Filters);                                 // only a NINA reports a filter wheel
        Assert.Equal("pw", calls.Made[^1].Password);                   // read from the store for the check
    }

    [Fact]
    [Trait("Requirement", "STN-002")]
    public async Task A_refused_Polaris_password_is_not_tried_again_by_the_timer_and_an_unpinned_certificate_is_pinned_on_request()
    {
        var calls = new Calls { Answer = _ => StationStatus.Of(new Planner.Export.Polaris.PolarisStatus(false, null, null, null, Now, "wrong password", null, AuthFailed: true)) };
        var stations = Create(calls);
        FillPolaris(stations);
        stations.Enabled = true;
        await stations.CheckCommand.WaitAsync();

        Assert.Equal("○ Polaris: Polaris login refused", stations.StatusLine);
        Assert.False(stations.AutoCheckDue);                           // failed logins count toward the station's lockout
        Assert.Contains(stations.Details, l => l.StartsWith("Not tried again on its own"));

        var sha = new string('c', 64);
        calls.Answer = _ => StationStatus.Of(new Planner.Export.Polaris.PolarisStatus(false, null, null, null, Now, "not pinned yet", sha, CertificateUntrusted: true));
        await RecheckAsync(stations);
        Assert.Equal("○ Polaris: Polaris certificate not pinned", stations.StatusLine);
        Assert.Equal(sha, stations.PendingCertificate);
        Assert.False(stations.AutoCheckDue);

        calls.Answer = _ => PolarisOk();
        stations.PinCertificateCommand.Execute(null);
        await stations.CheckCommand.WaitAsync();
        Assert.Equal(sha.ToUpperInvariant(), stations.ActiveStation!.PinnedFingerprint);
        Assert.Equal(sha.ToUpperInvariant(), StationsFile.Load(_folder).Stations[0].PinnedFingerprint);
        Assert.Null(stations.PendingCertificate);
    }

    [Fact]
    [Trait("Requirement", "STN-002")]
    public async Task A_Polaris_station_is_checked_on_its_own_only_after_ten_minutes_and_a_NINA_every_time()
    {
        var clock = Now;
        var calls = new Calls { Answer = _ => PolarisOk() };
        var stations = new StationsViewModel(_folder, new MemoryCredentialStore(), (s, _, _) => Task.FromResult(calls.Answer(s)), () => clock);
        FillPolaris(stations);
        Assert.False(stations.AutoCheckDue);                           // off
        stations.Enabled = true;
        await stations.CheckCommand.WaitAsync();

        clock = Now.AddMinutes(5);
        Assert.False(stations.AutoCheckDue);
        clock = Now.AddMinutes(11);
        Assert.True(stations.AutoCheckDue);

        Fill(stations, "N", "localhost");
        stations.Enabled = true;
        Assert.True(stations.AutoCheckDue);                            // a NINA is asked at every tick
    }

    [AvaloniaFact]
    [Trait("Requirement", "STN-002")]
    public void A_station_added_later_can_be_chosen_in_the_selector()
    {
        var stations = Create(new Calls());
        Fill(stations, "AstroPC", "astropc");
        Fill(stations, "Polaris2", "polaris2");
        var combo = new ComboBox { DataContext = stations };
        combo.Bind(ItemsControl.ItemsSourceProperty, new Avalonia.Data.Binding(nameof(StationsViewModel.Choices)));
        combo.Bind(Avalonia.Controls.Primitives.SelectingItemsControl.SelectedItemProperty,
            new Avalonia.Data.Binding(nameof(StationsViewModel.ActiveChoice)) { Mode = Avalonia.Data.BindingMode.TwoWay });
        var host = new Window { Content = combo };
        host.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Polaris2", ((StationChoice)combo.SelectedItem!).Name);

        combo.SelectedItem = stations.Choices.Single(c => c.Name == "AstroPC");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("AstroPC", stations.SelectedName);
        Assert.Equal("AstroPC", ((StationChoice)combo.SelectedItem!).Name);

        combo.SelectedItem = stations.Choices.Single(c => c.Name == "Polaris2");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Polaris2", stations.SelectedName);
        Assert.Equal("Polaris2", ((StationChoice)combo.SelectedItem!).Name);

        // Settings, Stations no longer chooses: it names the active station it edits.
        var settings = new Window { Content = new Views.StationsView { DataContext = stations } };
        settings.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(settings.GetVisualDescendants().OfType<ComboBox>(), c => c.Name == "NinaInstanceChoice");
        Assert.Equal("NINA: Polaris2", settings.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "StationActiveName").Text);
    }

    [AvaloniaFact]
    [Trait("Requirement", "STN-006")]
    public async Task The_selector_lists_every_station_with_its_last_known_state_and_marks_the_active_one()
    {
        var calls = new Calls { Answer = s => s.Name == "Spare" ? StationStatus.Failed("not reachable", Now) : Ok("L-Pro") };
        var stations = Create(calls);
        Fill(stations, "AstroPC", "astropc");
        Fill(stations, "Spare", "spare");
        Assert.All(stations.Choices, c => Assert.Equal("off", c.State));
        Assert.All(stations.Choices, c => Assert.Null(c.Level));

        stations.Enabled = true;                                        // checks the active one: Spare, which is not reachable
        await stations.CheckCommand.WaitAsync();
        var spare = stations.Choices.Single(c => c.Name == "Spare");
        Assert.True(spare.IsActive);
        Assert.Equal(SignalLevel.Red, spare.Level);
        Assert.Equal("not reachable", spare.State);
        Assert.Equal("not checked yet", stations.Choices.Single(c => c.Name == "AstroPC").State);

        stations.SelectedName = "AstroPC";
        await stations.CheckCommand.WaitAsync();
        Assert.False(spare.IsActive);
        Assert.Equal("not reachable", spare.State);                     // the other station keeps what its last check found
        Assert.True(stations.Choices.Single(c => c.Name == "AstroPC").IsActive);
        Assert.Equal(SignalLevel.Green, stations.ActiveLevel);
        Assert.Equal("NINA: AstroPC, NINA 3.2.0.9001, answering, 0 s ago, active", stations.ActiveChoice!.AccessibleName);   // #379: the chip is said too
    }

    // ---- the Polaris status says which failure it was (#332) -------------------------------------------------------------------

    private static StationStatus PolarisFailed(Planner.Export.Polaris.PolarisFailure failure, string reason, string? sha = null) =>
        StationStatus.Of(new Planner.Export.Polaris.PolarisStatus(
            false, null, null, null, Now, reason, sha,
            AuthFailed: failure is Planner.Export.Polaris.PolarisFailure.PasswordRefused or Planner.Export.Polaris.PolarisFailure.LockedOut,
            CertificateUntrusted: failure is Planner.Export.Polaris.PolarisFailure.CertificateChanged or Planner.Export.Polaris.PolarisFailure.CertificateNotPinned,
            Failure: failure));

    [Fact]
    [Trait("Requirement", "STN-002")]
    public async Task Each_Polaris_failure_has_its_own_status_line_and_reports_in_the_shared_vocabulary()
    {
        var calls = new Calls();
        var stations = Create(calls);
        FillPolaris(stations);
        stations.Enabled = true;
        await stations.CheckCommand.WaitAsync();
        Assert.Equal(StatusState.Ok, stations.Report!.State);

        foreach (var (failure, line, state) in new[]
        {
            (Planner.Export.Polaris.PolarisFailure.TimedOut, "○ Polaris: Polaris timed out", StatusState.Failed),
            (Planner.Export.Polaris.PolarisFailure.PasswordRefused, "○ Polaris: Polaris login refused or locked", StatusState.Failed),
            (Planner.Export.Polaris.PolarisFailure.LockedOut, "○ Polaris: Polaris locked out, wait a minute", StatusState.Failed),
            (Planner.Export.Polaris.PolarisFailure.CertificateChanged, "○ Polaris: Polaris certificate changed", StatusState.Failed),
            (Planner.Export.Polaris.PolarisFailure.CertificateNotPinned, "○ Polaris: Polaris certificate not pinned", StatusState.Warning),
            (Planner.Export.Polaris.PolarisFailure.Unreachable, "○ Polaris: Polaris not reachable", StatusState.Failed),
        })
        {
            calls.Answer = _ => PolarisFailed(failure, $"reason of {failure}", new string('c', 64));
            await RecheckAsync(stations);
            Assert.Equal(line, stations.StatusLine);
            Assert.Equal((state, $"reason of {failure}"), (stations.Report!.State, stations.Report.Reason));
            Assert.Contains($"Not connected: reason of {failure}", stations.Details);
        }
    }

    [Fact]
    [Trait("Requirement", "STN-002")]
    public async Task A_Polaris_station_without_a_stored_password_says_so_and_asks_nothing()
    {
        var credentials = new MemoryCredentialStore();
        var calls = new Calls();
        var stations = Create(calls, credentials);
        FillPolaris(stations);
        credentials.Secrets.Clear();
        stations.Enabled = true;
        await stations.CheckCommand.WaitAsync();

        Assert.Empty(calls.Made);
        Assert.Equal("○ Polaris: Polaris no password stored", stations.StatusLine);
        Assert.Equal((StatusState.Failed, Planner.Export.Polaris.PolarisMessages.NoPassword), (stations.Report!.State, stations.Report.Reason));
    }

    [Fact]
    [Trait("Requirement", "STN-002")]
    public async Task A_changed_certificate_replaces_the_pinned_one_only_after_a_second_explicit_press()
    {
        var oldPin = new string('a', 64);
        var fresh = new string('c', 64);
        var calls = new Calls();
        var stations = Create(calls);
        FillPolaris(stations, certificate: oldPin);
        stations.Enabled = true;
        calls.Answer = _ => PolarisFailed(Planner.Export.Polaris.PolarisFailure.CertificateChanged, "changed", fresh);
        await RecheckAsync(stations);
        Assert.Equal("Trust the new certificate…", stations.PinButtonLabel);

        stations.PinCertificateCommand.Execute(null);              // the first press only asks
        Assert.Equal(oldPin.ToUpperInvariant(), stations.ActiveStation!.PinnedFingerprint);
        Assert.Equal("Yes, trust the new certificate", stations.PinButtonLabel);
        Assert.Contains(stations.Details, l => l.StartsWith("Press the button once more"));

        calls.Answer = _ => PolarisOk();
        stations.PinCertificateCommand.Execute(null);              // the second one trusts it
        await stations.CheckCommand.WaitAsync();
        Assert.Equal(fresh.ToUpperInvariant(), stations.ActiveStation!.PinnedFingerprint);
        Assert.Equal(fresh.ToUpperInvariant(), StationsFile.Load(_folder).Stations[0].PinnedFingerprint);
    }
}
