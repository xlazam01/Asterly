using System.Net;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LibGit2Sharp;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Data;
using Planner.Sync;
using Xunit;

namespace Planner.App.Tests;

/// <summary>
/// The Sync tab, the rail's mark and the sync rhythm (docs/data-sync.md) against a fake GitHub, the store in memory and a bare repo
/// in a temp folder as the remote. Nothing here reaches the network.
/// </summary>
public sealed partial class SyncAppTests : IDisposable
{
    private const string Key = "Asterly GitHub octo";
    private readonly TestData _data = new();
    private readonly string _root = Directory.CreateTempSubdirectory("asterly-sync-app-").FullName;
    private readonly string _remote;
    private readonly MemoryCredentialStore _store = new();
    private readonly FakeGitHub _github = new();
    private readonly List<Uri> _opened = new();
    private readonly List<string> _copied = new();
    private DateTimeOffset _now = TestData.Now;
    private bool _repoIsPrivate = true;
    private bool _granted = true;
    private TaskCompletionSource? _approval;

    private sealed class FakeGitHub : HttpMessageHandler
    {
        public readonly List<string> Requests = new();
        public Func<string, Task<HttpResponseMessage>> Answer = _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!.AbsoluteUri);
            return Answer(request.RequestUri.AbsoluteUri);
        }
    }

    public SyncAppTests()
    {
        _remote = Path.Combine(_root, "AsterlyData.git");
        Repository.Init(_remote, isBare: true);
        _data.WriteCatalogue();
        _github.Answer = async address =>
        {
            switch (address)
            {
                case "https://github.com/login/device/code":
                    return Json("""{"device_code":"device-1","user_code":"WDJB-MJHT","verification_uri":"https://github.com/login/device","expires_in":900,"interval":5}""");
                case "https://github.com/login/oauth/access_token":
                    if (_approval is { } approval)
                        await approval.Task;
                    return Json("""{"access_token":"access-1","expires_in":28800,"refresh_token":"refresh-1","refresh_token_expires_in":15897600}""");
                case "https://api.github.com/user":
                    return Json("""{"login":"octo","id":583231,"name":"The Octocat"}""");
                case "https://api.github.com/user/installations?per_page=100":
                    return Json(_granted ? """{"installations":[{"id":11}]}""" : """{"installations":[]}""");
                case "https://api.github.com/user/installations/11/repositories?per_page=100":
                    return Json($$"""{"repositories":[{"full_name":"octo/AsterlyData","private":true,"clone_url":{{System.Text.Json.JsonSerializer.Serialize(new Uri(_remote).AbsoluteUri)}}}]}""");
                case "https://api.github.com/repos/octo/AsterlyData":
                    return Json($$"""{"private":{{(_repoIsPrivate ? "true" : "false")}}}""");
                default:
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        };
    }

    public void Dispose()
    {
        // Git marks its object files read-only, which stops a plain delete on Windows.
        foreach (var folder in new[] { _root, _data.Folder })
            foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
        _data.Dispose();
    }

    private static HttpResponseMessage Json(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "application/json") };

    private MainViewModel Create()
    {
        var http = new HttpClient(_github);
        var signIn = new GitHubSignIn(http, _store, new GitHubApp("client-1", "asterly-sync"), () => _now, (_, _) => Task.CompletedTask);
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => _now,
            devices: new SiteDeviceClients(new ShellyClient(http), new PictureFeedClient(http, http), new OnvifClient(http), _store), signIn: signIn);
        model.Sync!.OpenPage = _opened.Add;
        model.Sync.CopyText = text =>
        {
            _copied.Add(text);
            return Task.CompletedTask;
        };
        model.Sync.Delay = _ => Task.CompletedTask;
        return model;
    }

    private static async Task SignInAndConnectAsync(MainViewModel model)
    {
        var sync = model.Sync!;
        sync.SignInCommand.Execute(null);
        await sync.SignInCommand.WaitAsync();
        if (sync.IsPickRepo)
        {
            sync.Repos.Single().UseCommand.Execute(null);
            await sync.Repos.Single().UseCommand.WaitAsync();
        }
    }

    private static Views.MainWindow Show(MainViewModel model, string tab = "Sync")
    {
        var window = new Views.MainWindow { DataContext = model, Width = 1440, Height = 900 };
        window.Show();
        model.Settings.SelectedTab = tab;
        model.IsSettingsOpen = true;
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private List<string> RemoteMessages()
    {
        using var remote = new Repository(_remote);
        return remote.Branches["main"]?.Commits.Select(c => c.MessageShort).ToList() ?? new List<string>();
    }

    [AvaloniaFact]
    [Trait("Requirement", "SYNC-001")]
    public async Task Until_sync_is_set_up_nothing_is_called_and_nothing_is_shown()
    {
        var model = Create();
        var window = Show(model, "Basic");
        await model.RefreshAsync();
        await model.Sync!.StartAsync();
        _now += TimeSpan.FromHours(1);
        await model.Sync.TickAsync();
        SiteFile.Write(_data.Folder, SiteFile.Load(_data.Folder, "home") with { ElevationM = 300 }, create: false);
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(_github.Requests);
        Assert.False(Directory.Exists(Path.Combine(_data.Folder, ".git")));
        Assert.False(model.ShowSyncMark);
        Assert.False(Named<Button>(window, "SyncMarkButton").IsVisible);
        Assert.Contains("Data sync: off", model.DiagnosticsText());
    }

    [AvaloniaFact]
    [Trait("Requirement", "SYNC-014")]
    [Trait("Requirement", "SYNC-015")]
    [Trait("Requirement", "SYNC-022")]
    public async Task Signing_in_shows_the_code_then_the_granted_repos_and_using_one_syncs_the_folder()
    {
        var model = Create();
        var sync = model.Sync!;
        var window = Show(model);
        Assert.True(Named<StackPanel>(window, "SyncSignedOut").IsEffectivelyVisible);

        _approval = new TaskCompletionSource();
        sync.SignInCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.True(Named<StackPanel>(window, "SyncCode").IsEffectivelyVisible);
        Assert.Equal("WDJB-MJHT", Named<SelectableTextBlock>(window, "SyncUserCode").Text);
        Assert.Equal(new[] { new Uri("https://github.com/login/device") }, _opened);
        sync.CopyCodeCommand.Execute(null);
        Assert.Equal(new[] { "WDJB-MJHT" }, _copied);

        _approval.SetResult();
        await sync.SignInCommand.WaitAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.True(Named<StackPanel>(window, "SyncPickRepo").IsEffectivelyVisible);
        Assert.Equal("octo/AsterlyData", sync.Repos.Single().Name);
        Assert.Equal(new Dictionary<string, string> { [Key] = "refresh-1" }, _store.Secrets);

        sync.Repos.Single().UseCommand.Execute(null);
        await sync.Repos.Single().UseCommand.WaitAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.True(Named<StackPanel>(window, "SyncConnected").IsEffectivelyVisible);
        Assert.Equal("Synced", Named<TextBlock>(window, "SyncStateWord").Text);
        Assert.Equal("octo", Named<TextBlock>(window, "SyncAccountText").Text);
        Assert.Equal("octo/AsterlyData", Named<TextBlock>(window, "SyncRepoText").Text);
        var mark = Named<Button>(window, "SyncMarkButton");
        Assert.True(mark.IsEffectivelyVisible);
        Assert.Equal("Data sync: synced", Avalonia.Automation.AutomationProperties.GetName(mark));
        Assert.Equal(Engine.SignalLevel.Green, model.SyncMarkLevel);
        using (var remote = new Repository(_remote))
        {
            var tip = remote.Branches["main"].Tip;
            Assert.NotNull(tip["sites/home.json"]);
            Assert.Null(tip["app-settings.json"]);
            Assert.Equal("The Octocat", tip.Author.Name);
            Assert.Equal("583231+octo@users.noreply.github.com", tip.Author.Email);
            Assert.Equal($"First sync on {Environment.MachineName}", tip.MessageShort);
        }

        // The account is remembered in the settings file of this machine, which is not synced; no token is in it.
        var settings = File.ReadAllText(Path.Combine(_data.Folder, AppSettings.FileName));
        Assert.Contains("octo/AsterlyData", settings);
        Assert.DoesNotContain("refresh-1", settings);
        Assert.DoesNotContain("access-1", settings);
    }

    [AvaloniaFact]
    [Trait("Requirement", "SYNC-015")]
    public async Task With_no_repo_granted_the_card_points_to_GitHubs_page_and_looks_again()
    {
        _granted = false;
        var model = Create();
        var sync = model.Sync!;
        var window = Show(model);
        sync.SignInCommand.Execute(null);
        await sync.SignInCommand.WaitAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.True(Named<TextBlock>(window, "SyncNoRepos").IsEffectivelyVisible);
        _opened.Clear();
        sync.OpenInstallPageCommand.Execute(null);
        Assert.Equal(new[] { GitHubApp.AsterlySync.InstallPage }, _opened);

        _granted = true;
        sync.LookAgainCommand.Execute(null);
        await sync.LookAgainCommand.WaitAsync();

        Assert.Equal("octo/AsterlyData", sync.Repos.Single().Name);
    }

    [AvaloniaFact]
    [Trait("Requirement", "SYNC-016")]
    public async Task A_public_repo_is_refused_and_one_that_became_public_pauses_the_sync()
    {
        _repoIsPrivate = false;
        var model = Create();
        var sync = model.Sync!;
        await SignInAndConnectAsync(model);

        Assert.True(sync.IsPickRepo);
        Assert.Contains("is public", sync.Message);
        Assert.False(Directory.Exists(Path.Combine(_data.Folder, ".git")));

        _repoIsPrivate = true;
        sync.Repos.Single().UseCommand.Execute(null);
        await sync.Repos.Single().UseCommand.WaitAsync();
        Assert.Equal(SyncMark.Synced, sync.Mark);

        // The next start finds the repo public.
        _repoIsPrivate = false;
        var before = RemoteMessages().Count;
        sync.Dispose();
        var restarted = Create();
        SiteFile.Write(_data.Folder, SiteFile.Load(_data.Folder, "home") with { ElevationM = 300 }, create: false);
        await restarted.Sync!.StartAsync();
        await restarted.Sync.SyncAsync();
        _now += TimeSpan.FromHours(1);
        await restarted.Sync.TickAsync();

        Assert.Equal(SyncMark.Attention, restarted.Sync.Mark);
        Assert.Contains("is public now", restarted.Sync.Message);
        Assert.Equal(before, RemoteMessages().Count);
    }

    [AvaloniaFact]
    [Trait("Requirement", "SYNC-007")]
    public async Task A_save_is_pushed_and_the_remote_is_asked_again_after_five_minutes()
    {
        var model = Create();
        var sync = model.Sync!;
        await SignInAndConnectAsync(model);
        var received = new List<string>();
        sync.Received += received.AddRange;

        // The Settings page also saves the thresholds, which reports a write although nothing is there to change.
        SiteFile.Write(_data.Folder, SiteFile.Load(_data.Folder, "home") with { ElevationM = 300 }, create: false);
        ThresholdsFile.Save(_data.Folder, Engine.Thresholds.Default);
        Dispatcher.UIThread.RunJobs();
        await sync.SyncAsync();

        Assert.Equal($"Site home: edited on {Environment.MachineName}", RemoteMessages().First());
        Assert.Equal(SyncMark.Synced, sync.Mark);

        // Another machine changes the Rig.
        var other = Path.Combine(_root, "other");
        var machine = new DataSync(other, "MACBOOK");
        machine.Connect(_remote);
        var author = new SyncAuthor("The Octocat", "583231+octo@users.noreply.github.com");
        machine.Sync(author);
        var rig = Path.Combine(other, "rigs", "main.json");
        File.WriteAllText(rig, File.ReadAllText(rig).Replace("Refractor", "Newtonian"));
        machine.Save("Rig main: edited", author);
        machine.Sync(author);

        _now += TimeSpan.FromMinutes(4);
        await sync.TickAsync();
        Assert.Empty(received);

        _now += TimeSpan.FromMinutes(1);
        await sync.TickAsync();

        Assert.Equal(new[] { "rigs/main.json" }, received);
        Assert.Contains("Newtonian", File.ReadAllText(Path.Combine(_data.Folder, "rigs", "main.json")));
    }

    [AvaloniaFact]
    [Trait("Requirement", "SYNC-019")]
    public async Task Sign_out_keeps_the_folder_and_signing_in_again_carries_on_with_the_same_repo()
    {
        var model = Create();
        var sync = model.Sync!;
        await SignInAndConnectAsync(model);
        var before = RemoteMessages().Count;

        sync.SignOutCommand.Execute(null);
        await sync.SignOutCommand.WaitAsync();

        Assert.Empty(_store.Secrets);
        Assert.True(sync.IsSignedOut);
        Assert.Equal(SyncMark.SignedOut, sync.Mark);
        Assert.True(model.ShowSyncMark);
        Assert.Null(model.SyncMarkLevel);
        Assert.True(File.Exists(Path.Combine(_data.Folder, "sites", "home.json")));
        Assert.True(DataSync.IsSetUp(_data.Folder));

        // Signed out, a Save is not synced.
        SiteFile.Write(_data.Folder, SiteFile.Load(_data.Folder, "home") with { ElevationM = 300 }, create: false);
        Dispatcher.UIThread.RunJobs();
        await sync.SyncAsync();
        _now += TimeSpan.FromHours(1);
        await sync.TickAsync();
        Assert.Equal(before, RemoteMessages().Count);

        sync.SignInCommand.Execute(null);
        await sync.SignInCommand.WaitAsync();

        Assert.True(sync.IsConnected);
        Assert.Equal("octo/AsterlyData", sync.RepoText);
        Assert.Equal(SyncMark.Synced, sync.Mark);
        Assert.Equal(before + 1, RemoteMessages().Count);
    }

    [AvaloniaFact]
    [Trait("Requirement", "SYNC-023")]
    public async Task The_diagnostics_line_gives_the_state_and_the_last_error_without_repo_account_or_address()
    {
        var model = Create();
        var sync = model.Sync!;
        await SignInAndConnectAsync(model);
        Assert.Contains("Data sync: synced", model.DiagnosticsText());

        Directory.Move(_remote, _remote + ".away");
        await sync.SyncAsync();
        var text = model.DiagnosticsText();
        Directory.Move(_remote + ".away", _remote);

        Assert.Equal(SyncMark.Offline, sync.Mark);
        var line = text.Split(Environment.NewLine).Single(l => l.StartsWith("Data sync:", StringComparison.Ordinal));
        Assert.StartsWith("Data sync: offline; last error: ", line);
        Assert.DoesNotContain("octo", line, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("AsterlyData", line, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(_root, line, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("access-1", text);
        Assert.DoesNotContain("refresh-1", text);
    }

    [AvaloniaFact]
    [Trait("Requirement", "SYNC-018")]
    public async Task A_login_that_no_longer_works_asks_for_a_new_sign_in_and_saving_goes_on()
    {
        var model = Create();
        var sync = model.Sync!;
        await SignInAndConnectAsync(model);
        var answer = _github.Answer;
        _github.Answer = address => address == "https://github.com/login/oauth/access_token"
            ? Task.FromResult(Json("""{"error":"bad_refresh_token"}"""))
            : answer(address);
        _now += TimeSpan.FromHours(9);

        SiteFile.Write(_data.Folder, SiteFile.Load(_data.Folder, "home") with { ElevationM = 300 }, create: false);
        Dispatcher.UIThread.RunJobs();
        await sync.SyncAsync();

        Assert.True(sync.IsSignedOut);
        Assert.Equal(SyncMark.SignedOut, sync.Mark);
        Assert.Contains("Sign in again", sync.Message);
        Assert.Equal(300, SiteFile.Load(_data.Folder, "home").ElevationM);
        // The Save was still committed in the folder; it waits for the next sign-in.
        using var repo = new Repository(_data.Folder);
        Assert.Equal($"Site home: edited on {Environment.MachineName}", repo.Head.Tip.MessageShort);
    }

    [AvaloniaTheory]
    [InlineData("timeout")]
    [InlineData("html")]
    [Trait("Requirement", "SYNC-018")]
    public async Task A_GitHub_that_does_not_answer_properly_at_a_tick_is_offline_and_the_login_stays(string how)
    {
        var model = Create();
        var sync = model.Sync!;
        await SignInAndConnectAsync(model);
        var answer = _github.Answer;
        _github.Answer = _ => how == "timeout" ? throw new TaskCanceledException("HttpClient.Timeout") : Task.FromResult(Json("<html>Log in to this Wi-Fi</html>"));
        _now += TimeSpan.FromHours(9);   // past the access token's life

        await sync.TickAsync();

        Assert.Equal(SyncMark.Offline, sync.Mark);
        Assert.True(sync.IsConnected);
        Assert.False(sync.IsBusy);
        Assert.Equal("refresh-1", _store.Secrets[Key]);

        _github.Answer = answer;
        _now += TimeSpan.FromMinutes(6);
        await sync.TickAsync();
        Assert.Equal(SyncMark.Synced, sync.Mark);
    }

    [AvaloniaFact]
    [Trait("Requirement", "SYNC-014")]
    public async Task A_timeout_during_the_sign_in_says_so()
    {
        var model = Create();
        _github.Answer = _ => throw new TaskCanceledException("HttpClient.Timeout");

        model.Sync!.SignInCommand.Execute(null);
        await model.Sync.SignInCommand.WaitAsync();

        Assert.True(model.Sync.IsSignedOut);
        Assert.Equal("GitHub could not be reached: GitHub did not answer in time.", model.Sync.Message);
    }

    [AvaloniaFact]
    public async Task A_read_only_gitignore_is_a_problem_of_sync_and_not_of_the_app()
    {
        var ignore = Path.Combine(_data.Folder, ".gitignore");
        File.WriteAllText(ignore, "mine");
        File.SetAttributes(ignore, FileAttributes.ReadOnly);
        var model = Create();

        await SignInAndConnectAsync(model);

        Assert.True(model.Sync!.IsPickRepo);
        Assert.False(model.Sync.IsBusy);
        Assert.StartsWith("The repo could not be connected: ", model.Sync.Message);
        Assert.Equal("mine", File.ReadAllText(ignore));
    }

    [AvaloniaFact]
    [Trait("Requirement", "SYNC-008")]
    public async Task A_Save_that_could_not_be_committed_is_committed_at_the_next_try()
    {
        var model = Create();
        var sync = model.Sync!;
        await SignInAndConnectAsync(model);
        var gitLock = Path.Combine(_data.Folder, ".git", "index.lock");
        File.WriteAllText(gitLock, "");
        SiteFile.Write(_data.Folder, SiteFile.Load(_data.Folder, "home") with { ElevationM = 300 }, create: false);
        Dispatcher.UIThread.RunJobs();
        await sync.SyncAsync();
        Assert.Equal(SyncMark.Attention, sync.Mark);

        File.Delete(gitLock);
        await sync.SyncAsync();

        Assert.Equal(SyncMark.Synced, sync.Mark);
        Assert.Contains($"Site home: edited on {Environment.MachineName}", RemoteMessages());
    }

    [AvaloniaFact]
    public async Task The_Credentials_tab_does_not_list_the_sync_login_as_not_expected()
    {
        _store.Secrets["Asterly device old-site Camera"] = "left behind";
        var model = Create();
        await SignInAndConnectAsync(model);

        await model.Settings.Credentials!.RefreshAsync();

        Assert.Equal(new[] { "Asterly device old-site Camera" }, model.Settings.Credentials.Orphans.Select(o => o.Key));
    }

    [Theory]
    [InlineData("rigs/Esprit100.json", true, "Rig Esprit100: edited")]
    [InlineData("sites/Home.json", false, "Site Home: removed")]
    [InlineData("overrides/sites/Home.json", true, "Override Home: edited")]
    [InlineData("favourites.json", true, "Favourites: edited")]
    public void A_save_is_named_after_what_was_saved(string path, bool exists, string expected)
    {
        if (exists)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(_root, path))!);
            File.WriteAllText(Path.Combine(_root, path), "{}");
        }

        Assert.Equal(expected, SyncViewModel.Describe(new[] { path }, _root));
        Assert.Equal(expected + ", and 2 more", SyncViewModel.Describe(new[] { path, "zz/a.json", "zz/b.json" }, _root));
    }
}
