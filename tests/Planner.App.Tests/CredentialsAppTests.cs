using System.Net;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Data;
using Planner.Engine;
using Planner.Export.Nina;
using Xunit;

namespace Planner.App.Tests;

/// <summary>The Credentials tab of Settings (#234) against a store in memory, a fake NINA check and a fake network.</summary>
public sealed class CredentialsAppTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 11, 14, 20, 0, 0, DateTimeKind.Utc);
    private readonly TestData _data = new();
    private readonly string _ninaFolder = Directory.CreateTempSubdirectory("asterly-cred-").FullName;
    private readonly MemoryCredentialStore _store = new();
    private readonly List<string?> _ninaPasswords = new();
    private readonly Shelly _shelly = new();

    private sealed class Shelly : HttpMessageHandler
    {
        public int Requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            var text = request.RequestUri!.PathAndQuery == "/shelly" ? """{"gen":3}""" : """{"output":true}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text) });
        }
    }

    public CredentialsAppTests()
    {
        File.WriteAllText(Path.Combine(_ninaFolder, StationsFile.FileName), """
            { "stations": [ { "name": "AstroPC", "host": "astropc", "port": 1888, "apiVersion": "v2", "user": "martin" },
                             { "name": "This PC", "host": "localhost", "port": 1888, "apiVersion": "v2" } ] }
            """);
        var home = SiteFile.Load(_data.Folder, "home");
        SiteFile.Write(_data.Folder, home with
        {
            Devices = new[]
            {
                new SiteDevice(SiteDeviceRole.Power, "Pier power", "Shelly", "192.0.2.131", null, Source.Manual, User: "admin"),
                new SiteDevice(SiteDeviceRole.Camera, "Cam", "Reolink", "192.0.2.51", null, Source.Manual, User: "viewer"),
                new SiteDevice(SiteDeviceRole.AllSky, "All-sky", "indi-allsky", "192.0.2.158", null, Source.Manual),
            },
        }, create: false);
    }

    public void Dispose()
    {
        _data.Dispose();
        Directory.Delete(_ninaFolder, recursive: true);
    }

    private CredentialsViewModel Create(ICredentialStore? store = null)
    {
        store ??= _store;
        var nina = new StationsViewModel(_ninaFolder, store, (_, password, _) =>
        {
            _ninaPasswords.Add(password);
            return Task.FromResult(StationStatus.Of(new NinaStatus(true, "2.2.15.2", "3.2.0.9001", true, Array.Empty<string>(), Now, null)));
        }, () => Now);
        var http = new HttpClient(_shelly);
        return new CredentialsViewModel(store, _data.Folder, nina,
            new SiteDeviceClients(new ShellyClient(http), new PictureFeedClient(http, http), new OnvifClient(http), store));
    }

    [AvaloniaFact]
    [Trait("Requirement", "CRED-006")]
    public async Task The_Credentials_tab_of_Settings_shows_the_store_the_logins_and_the_orphans()
    {
        _store.Secrets[NinaKey] = "s3cret";
        _store.Secrets["Asterly device old-site Camera"] = "left behind";
        _data.WriteCatalogue();
        var nina = new StationsViewModel(_ninaFolder, _store, (_, _, _) => Task.FromResult(StationStatus.Failed("off", Now)), () => Now);
        var http = new HttpClient(_shelly);
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now, stations: nina,
            devices: new SiteDeviceClients(new ShellyClient(http), new PictureFeedClient(http, http), new OnvifClient(http), _store));
        var window = new Views.MainWindow { DataContext = model, Width = 1440, Height = 900 };
        window.Show();
        await model.RefreshAsync();

        Assert.Contains("Credentials", model.Settings.Tabs);
        model.Settings.SelectedTab = "Credentials";
        model.IsSettingsOpen = true;
        Dispatcher.UIThread.RunJobs();

        var tab = window.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Name == "CredentialsSettings");
        Assert.True(tab.IsEffectivelyVisible);
        var texts = tab.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Contains("memory", texts);
        Assert.Contains("available", texts);
        Assert.Contains("NINA: AstroPC", texts);
        Assert.Contains("home: Pier power", texts);
        Assert.Contains("stored", texts);
        Assert.Contains("missing", texts);
        Assert.Contains("Asterly device old-site Camera", texts);
        Assert.DoesNotContain(texts, t => t is not null && (t.Contains("s3cret") || t.Contains("left behind")));
        Assert.False(model.Settings.HasSaveAndReset);                  // each action saves itself

        window.CaptureRenderedFrame();
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame was rendered");
        var folder = Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots");
        Directory.CreateDirectory(folder);
        frame.Save(Path.Combine(folder, "settings-credentials.png"));
        window.Close();
    }

    private const string Pier = "pier-pass";

    private static string NinaKey => StationsFile.CredentialKey(new Station(StationKind.Nina, "AstroPC", "", 0));

    private static string PowerKey => DeviceLogin.Key("home", SiteDeviceRole.Power);

    [Fact]
    [Trait("Requirement", "CRED-006")]
    public void Every_login_that_names_a_user_is_listed_with_its_state_and_entries_nothing_expects_as_orphans()
    {
        _store.Secrets[NinaKey] = "s3cret";
        _store.Secrets["Asterly device old-site Camera"] = "left behind";

        var credentials = Create();

        Assert.Equal(("memory", "available", SignalLevel.Green), (credentials.StoreName, credentials.StoreState, credentials.StoreLevel));
        Assert.Equal(new[] { "NINA: AstroPC", "home: Pier power", "home: Cam" }, credentials.Logins.Select(l => l.Owner));   // no user, no row
        Assert.Equal(new[] { "martin", "admin", "viewer" }, credentials.Logins.Select(l => l.User));
        Assert.Equal(new[] { "stored", "missing", "missing" }, credentials.Logins.Select(l => l.StateText));
        Assert.Equal(new[] { SignalLevel.Green, SignalLevel.Red, SignalLevel.Red }, credentials.Logins.Select(l => l.Level));
        Assert.Equal("Asterly device old-site Camera", Assert.Single(credentials.Orphans).Key);
    }

    [Fact]
    [Trait("Requirement", "CRED-006")]
    public async Task A_password_typed_in_a_row_is_stored_and_never_shown_and_Remove_takes_it_away()
    {
        var credentials = Create();
        var power = credentials.Logins[1];
        Assert.Equal("password", power.PasswordHint);
        Assert.False(power.CanRemove);

        power.Password = Pier;
        power.StoreCommand.Execute(null);
        await power.StoreCommand.WaitAsync();

        Assert.Equal(Pier, _store.Secrets[PowerKey]);
        power = credentials.Logins[1];                                 // the list was read again
        Assert.Equal(("stored", "", "stored, type to replace"), (power.StateText, power.Password, power.PasswordHint));

        power.RemoveCommand.Execute(null);
        await power.RemoveCommand.WaitAsync();

        Assert.False(_store.Secrets.ContainsKey(PowerKey));
        Assert.Equal("missing", credentials.Logins[1].StateText);
    }

    [Fact]
    [Trait("Requirement", "CRED-006")]
    public async Task Test_runs_the_owners_own_check_with_the_stored_password_and_shows_its_answer()
    {
        _store.Secrets[NinaKey] = "s3cret";
        _store.Secrets[PowerKey] = "pier-pass";
        _store.Secrets[DeviceLogin.Key("home", SiteDeviceRole.Camera)] = "cam-pass";
        var credentials = Create();
        var (nina, power, camera) = (credentials.Logins[0], credentials.Logins[1], credentials.Logins[2]);

        nina.TestCommand.Execute(null);
        await nina.TestCommand.WaitAsync();
        power.TestCommand.Execute(null);
        await power.TestCommand.WaitAsync();

        Assert.Equal(("NINA 3.2.0.9001", SignalLevel.Green), (nina.Result, nina.ResultLevel));
        Assert.Equal("s3cret", Assert.Single(_ninaPasswords));
        Assert.Equal(("on", SignalLevel.Green), (power.Result, power.ResultLevel));
        Assert.True(_shelly.Requests > 0);
        Assert.False(camera.CanTest);                                  // an RTSP camera is only played: there is no check to run
    }

    [Fact]
    [Trait("Requirement", "CRED-006")]
    public async Task An_orphan_can_be_removed_and_nothing_else_is_touched()
    {
        _store.Secrets[NinaKey] = "s3cret";
        _store.Secrets["Asterly device old-site Camera"] = "left behind";
        var credentials = Create();

        var orphan = Assert.Single(credentials.Orphans);
        orphan.RemoveCommand.Execute(null);
        await orphan.RemoveCommand.WaitAsync();

        Assert.Empty(credentials.Orphans);
        Assert.Equal(new[] { NinaKey }, _store.Secrets.Keys);
    }

    [Fact]
    [Trait("Requirement", "CRED-006")]
    public async Task An_unavailable_store_is_shown_on_its_own_row_and_on_every_login()
    {
        var credentials = Create(new UnavailableCredentialStore("none on this system"));

        Assert.Equal(("none on this system", "unavailable", SignalLevel.Red), (credentials.StoreName, credentials.StoreState, credentials.StoreLevel));
        Assert.All(credentials.Logins, l => Assert.Equal("store unavailable", l.StateText));
        Assert.Empty(credentials.Orphans);

        var power = credentials.Logins[1];
        power.Password = Pier;
        power.StoreCommand.Execute(null);
        await power.StoreCommand.WaitAsync();

        Assert.Equal(("not kept: store unavailable", SignalLevel.Red, ""), (power.Result, power.ResultLevel, power.Password));
    }

    [Fact]
    [Trait("Requirement", "CRED-008")]
    public void Diagnostics_carry_the_store_and_counts_and_no_key_or_name()
    {
        _store.Secrets[NinaKey] = "s3cret";
        _store.Secrets["Asterly device old-site Camera"] = "left behind";

        var line = Create().Overview!.DiagnosticsLine;
        var text = Diagnostics.Build(new Diagnostics.Facts(null, null, Array.Empty<string>(), "", Array.Empty<string>(), Array.Empty<string>(), CredentialStore: line));

        Assert.Equal("Credential store: memory, available; 1 stored, 2 missing, 1 not expected", line);
        Assert.Contains(line, text);
        Assert.DoesNotContain("AstroPC", text);
        Assert.DoesNotContain("old-site", text);
        Assert.DoesNotContain("s3cret", text);
    }
}
