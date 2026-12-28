using System.Net;
using System.Text;

namespace Planner.Core.Tests;

/// <summary>The GitHub sign-in against a fake network and the store in memory. Nothing here reaches GitHub.</summary>
public class GitHubSignInTests
{
    private sealed class FakeGitHub : HttpMessageHandler
    {
        public readonly List<(string Address, string Body, string? Login)> Requests = new();
        public Func<string, string, Task<HttpResponseMessage>> Answer = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            var address = request.RequestUri!.AbsoluteUri;
            Requests.Add((address, body, request.Headers.Authorization?.Parameter));
            return await Answer(address, body);
        }
    }

    private const string DeviceCodeAddress = "https://github.com/login/device/code";
    private const string TokenAddress = "https://github.com/login/oauth/access_token";
    private const string Key = "Asterly GitHub octo";

    private static Task<HttpResponseMessage> Json(string text) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "application/json") });

    private static Task<HttpResponseMessage> NotFound() => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));

    private static string Tokens(int number) =>
        $$"""{"access_token":"access-{{number}}","expires_in":28800,"refresh_token":"refresh-{{number}}","refresh_token_expires_in":15897600,"token_type":"bearer","scope":""}""";

    private const string DeviceCode =
        """{"device_code":"device-1","user_code":"WDJB-MJHT","verification_uri":"https://github.com/login/device","expires_in":900,"interval":5}""";

    private const string User = """{"login":"octo","id":583231,"name":"The Octocat"}""";

    private sealed class World
    {
        public readonly FakeGitHub Network = new();
        public readonly MemoryCredentialStore Store = new();
        public readonly List<TimeSpan> Waits = new();
        public DateTimeOffset Now = new(2026, 11, 14, 20, 0, 0, TimeSpan.Zero);
        public readonly GitHubSignIn SignIn;

        public World(ICredentialStore? store = null)
        {
            SignIn = new GitHubSignIn(
                new HttpClient(Network), store ?? Store, new GitHubApp("client-1", "asterly-sync"), () => Now,
                (wait, _) =>
                {
                    Waits.Add(wait);
                    Now += wait;
                    return Task.CompletedTask;
                });
        }

        /// <summary>Signs in with the first poll approved, so a test can start from a signed-in state.</summary>
        public async Task<SignInResult> SignedInAsync()
        {
            Network.Answer = (address, _) => address switch
            {
                DeviceCodeAddress => Json(DeviceCode),
                TokenAddress => Json(Tokens(1)),
                "https://api.github.com/user" => Json(User),
                _ => NotFound(),
            };
            return await SignIn.FinishAsync(await SignIn.StartAsync());
        }
    }

    [Fact]
    [Trait("Requirement", "SYNC-014")]
    public async Task The_sign_in_gives_a_code_and_only_ever_the_one_GitHub_page()
    {
        var world = new World();
        world.Network.Answer = (_, _) => Json(DeviceCode.Replace("https://github.com/login/device", "https://example.invalid/steal"));

        var signIn = await world.SignIn.StartAsync();

        Assert.Equal("WDJB-MJHT", signIn.UserCode);
        Assert.Equal("https://github.com/login/device", DeviceSignIn.Page.ToString());
        Assert.Equal(world.Now + TimeSpan.FromMinutes(15), signIn.ExpiresAt);
        var request = Assert.Single(world.Network.Requests);
        Assert.Equal(DeviceCodeAddress, request.Address);
        Assert.Equal("client_id=client-1", request.Body);
    }

    [Fact]
    [Trait("Requirement", "SYNC-014")]
    public async Task The_sign_in_waits_for_the_approval_and_slows_down_when_told()
    {
        var world = new World();
        var polls = 0;
        world.Network.Answer = (address, _) => address switch
        {
            DeviceCodeAddress => Json(DeviceCode),
            TokenAddress => ++polls switch
            {
                1 => Json("""{"error":"authorization_pending"}"""),
                2 => Json("""{"error":"slow_down","interval":10}"""),
                _ => Json(Tokens(1)),
            },
            "https://api.github.com/user" => Json(User),
            _ => NotFound(),
        };

        var result = await world.SignIn.FinishAsync(await world.SignIn.StartAsync());

        Assert.Equal(SignInState.SignedIn, result.State);
        Assert.Null(result.Message);
        Assert.Equal(new GitHubAccount(583231, "octo", "The Octocat"), result.Account);
        Assert.Equal("583231+octo@users.noreply.github.com", result.Account!.AuthorEmail);
        Assert.Equal("The Octocat", result.Account.AuthorName);
        Assert.Equal(new[] { 5.0, 5.0, 10.0 }, world.Waits.Select(w => w.TotalSeconds));
        var poll = world.Network.Requests.First(r => r.Address == TokenAddress);
        Assert.Equal("client_id=client-1&device_code=device-1&grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Adevice_code", poll.Body);
    }

    [Fact]
    [Trait("Requirement", "SYNC-014")]
    public async Task A_code_that_runs_out_ends_the_sign_in_as_expired()
    {
        var world = new World();
        world.Network.Answer = (address, _) => address == DeviceCodeAddress ? Json(DeviceCode) : Json("""{"error":"authorization_pending"}""");

        var result = await world.SignIn.FinishAsync(await world.SignIn.StartAsync());

        Assert.Equal(SignInState.Expired, result.State);
        Assert.Equal(900, world.Waits.Sum(w => w.TotalSeconds));
        Assert.Empty(world.Store.Secrets);
    }

    [Theory]
    [Trait("Requirement", "SYNC-014")]
    [InlineData("expired_token", SignInState.Expired)]
    [InlineData("access_denied", SignInState.Denied)]
    [InlineData("device_flow_disabled", SignInState.Refused)]
    public async Task A_refusal_from_GitHub_ends_the_sign_in_with_its_reason(string error, SignInState expected)
    {
        var world = new World();
        world.Network.Answer = (address, _) => address == DeviceCodeAddress ? Json(DeviceCode) : Json($$"""{"error":"{{error}}"}""");

        var result = await world.SignIn.FinishAsync(await world.SignIn.StartAsync());

        Assert.Equal(expected, result.State);
        Assert.NotNull(result.Message);
        Assert.Empty(world.Store.Secrets);
    }

    [Fact]
    [Trait("Requirement", "SYNC-018")]
    public async Task After_sign_in_only_the_refresh_token_is_in_the_store_and_the_access_token_is_in_memory()
    {
        var world = new World();

        var result = await world.SignedInAsync();
        var requests = world.Network.Requests.Count;
        var token = await world.SignIn.AccessTokenAsync("octo");

        Assert.Equal(SignInState.SignedIn, result.State);
        Assert.Equal(new Dictionary<string, string> { [Key] = "refresh-1" }, world.Store.Secrets);
        Assert.Equal(TokenState.Ready, token.State);
        Assert.Equal("access-1", token.Value);
        Assert.Equal(requests, world.Network.Requests.Count);
        Assert.DoesNotContain("access-1", token.ToString());
        Assert.DoesNotContain("access-1", result.ToString());
    }

    [Fact]
    [Trait("Requirement", "SYNC-018")]
    public async Task An_access_token_that_ran_out_is_replaced_and_the_new_refresh_token_is_stored_first()
    {
        var world = new World();
        await world.SignedInAsync();
        world.Now += TimeSpan.FromHours(8);
        string? storedWhenAnswered = null;
        world.Network.Answer = (address, body) =>
        {
            Assert.Equal(TokenAddress, address);
            Assert.Equal("client_id=client-1&grant_type=refresh_token&refresh_token=refresh-1", body);
            storedWhenAnswered = world.Store.Secrets[Key];
            return Json(Tokens(2));
        };

        var token = await world.SignIn.AccessTokenAsync("octo");

        Assert.Equal("access-2", token.Value);
        Assert.Equal("refresh-1", storedWhenAnswered);
        Assert.Equal("refresh-2", world.Store.Secrets[Key]);
    }

    [Fact]
    [Trait("Requirement", "SYNC-018")]
    public async Task A_new_start_of_Asterly_gets_a_token_from_the_stored_login_without_a_sign_in()
    {
        var world = new World();
        world.Store.Secrets[Key] = "refresh-1";
        world.Network.Answer = (_, _) => Json(Tokens(2));

        var token = await world.SignIn.AccessTokenAsync("octo");

        Assert.Equal(TokenState.Ready, token.State);
        Assert.Equal("access-2", token.Value);
        Assert.Equal("refresh-2", world.Store.Secrets[Key]);
    }

    [Fact]
    [Trait("Requirement", "SYNC-018")]
    public async Task Two_callers_at_once_spend_the_refresh_token_once()
    {
        var world = new World();
        world.Store.Secrets[Key] = "refresh-1";
        var gate = new TaskCompletionSource();
        world.Network.Answer = async (_, _) =>
        {
            await gate.Task;
            return await Json(Tokens(2));
        };

        var first = world.SignIn.AccessTokenAsync("octo");
        var second = world.SignIn.AccessTokenAsync("octo");
        gate.SetResult();
        var tokens = await Task.WhenAll(first, second);

        Assert.Single(world.Network.Requests);
        Assert.All(tokens, t => Assert.Equal("access-2", t.Value));
    }

    [Fact]
    [Trait("Requirement", "SYNC-018")]
    public async Task A_refused_refresh_asks_for_a_new_sign_in_and_drops_the_dead_login()
    {
        var world = new World();
        world.Store.Secrets[Key] = "refresh-1";
        world.Network.Answer = (_, _) => Json("""{"error":"bad_refresh_token","error_description":"The refresh token passed is incorrect or expired."}""");

        var token = await world.SignIn.AccessTokenAsync("octo");

        Assert.Equal(TokenState.SignInAgain, token.State);
        Assert.Null(token.Value);
        Assert.Empty(world.Store.Secrets);
    }

    [Fact]
    [Trait("Requirement", "SYNC-018")]
    public async Task With_GitHub_out_of_reach_the_login_is_kept()
    {
        var world = new World();
        world.Store.Secrets[Key] = "refresh-1";
        world.Network.Answer = (_, _) => throw new HttpRequestException("no network");

        var token = await world.SignIn.AccessTokenAsync("octo");

        Assert.Equal(TokenState.Unreachable, token.State);
        Assert.Equal("refresh-1", world.Store.Secrets[Key]);
    }

    [Theory]
    [InlineData("<html>Log in to this Wi-Fi</html>")]
    [InlineData("[]")]
    [InlineData("null")]
    [Trait("Requirement", "SYNC-018")]
    public async Task An_answer_that_is_not_GitHubs_keeps_the_login(string answer)
    {
        var world = new World();
        world.Store.Secrets[Key] = "refresh-1";
        world.Network.Answer = (_, _) => Json(answer);

        Assert.Equal(TokenState.Unreachable, (await world.SignIn.AccessTokenAsync("octo")).State);
        Assert.Equal("refresh-1", world.Store.Secrets[Key]);
    }

    [Fact]
    [Trait("Requirement", "SYNC-018")]
    public async Task A_timeout_is_out_of_reach_and_a_cancel_by_the_caller_stays_a_cancel()
    {
        var world = new World();
        world.Store.Secrets[Key] = "refresh-1";
        world.Network.Answer = (_, _) => throw new TaskCanceledException("HttpClient.Timeout");

        Assert.Equal(TokenState.Unreachable, (await world.SignIn.AccessTokenAsync("octo")).State);
        Assert.Equal("refresh-1", world.Store.Secrets[Key]);
        await Assert.ThrowsAsync<HttpRequestException>(() => world.SignIn.ReposAsync("access-1"));
        await Assert.ThrowsAsync<HttpRequestException>(() => world.SignIn.CheckRepoAsync("octo/data", "access-1"));

        using var cancel = new CancellationTokenSource();
        world.Network.Answer = (_, _) =>
        {
            cancel.Cancel();
            throw new TaskCanceledException();
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => world.SignIn.ReposAsync("access-1", cancel.Token));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("{\"installations\":null}")]
    [Trait("Requirement", "SYNC-015")]
    public async Task A_repo_list_of_another_shape_is_reported_as_no_usable_answer(string answer)
    {
        var world = new World();
        world.Network.Answer = (_, _) => Json(answer);

        await Assert.ThrowsAsync<HttpRequestException>(() => world.SignIn.ReposAsync("access-1"));
    }

    [Fact]
    [Trait("Requirement", "SYNC-018")]
    public async Task Without_a_stored_login_there_is_no_token_and_no_call()
    {
        var world = new World();

        var token = await world.SignIn.AccessTokenAsync("octo");

        Assert.Equal(TokenState.SignInAgain, token.State);
        Assert.Empty(world.Network.Requests);
    }

    [Fact]
    [Trait("Requirement", "SYNC-018")]
    public async Task A_store_that_cannot_keep_the_login_is_said_and_the_login_lasts_for_this_run()
    {
        var world = new World(new UnavailableCredentialStore("none"));

        var result = await world.SignedInAsync();
        var now = await world.SignIn.AccessTokenAsync("octo");
        world.Now += TimeSpan.FromHours(8);
        world.Network.Answer = (_, body) =>
        {
            Assert.Contains("refresh_token=refresh-1", body);
            return Json(Tokens(2));
        };
        var later = await world.SignIn.AccessTokenAsync("octo");

        Assert.Equal(SignInState.SignedIn, result.State);
        Assert.NotNull(result.Message);
        Assert.Equal("access-1", now.Value);
        Assert.Equal("access-2", later.Value);
    }

    [Fact]
    [Trait("Requirement", "SYNC-019")]
    public async Task Sign_out_removes_the_login_from_the_store_and_from_memory()
    {
        var world = new World();
        await world.SignedInAsync();
        var requests = world.Network.Requests.Count;

        await world.SignIn.SignOutAsync("octo");
        var token = await world.SignIn.AccessTokenAsync("octo");

        Assert.Empty(world.Store.Secrets);
        Assert.Equal(TokenState.SignInAgain, token.State);
        Assert.Equal(requests, world.Network.Requests.Count);
    }

    [Fact]
    [Trait("Requirement", "SYNC-015")]
    public async Task The_repo_list_is_what_the_user_granted_to_the_app()
    {
        var world = new World();
        world.Network.Answer = (address, _) => address switch
        {
            "https://api.github.com/user/installations?per_page=100" => Json("""{"total_count":2,"installations":[{"id":11},{"id":22}]}"""),
            "https://api.github.com/user/installations/11/repositories?per_page=100" => Json(
                """{"repositories":[{"full_name":"octo/AsterlyData","private":true,"clone_url":"https://github.com/octo/AsterlyData.git"}]}"""),
            "https://api.github.com/user/installations/22/repositories?per_page=100" => Json(
                """{"repositories":[{"full_name":"club/astro","private":false,"clone_url":"https://github.com/club/astro.git"}]}"""),
            _ => NotFound(),
        };

        var repos = await world.SignIn.ReposAsync("access-1");

        Assert.Equal(
            new[]
            {
                new GitHubRepo("club/astro", "https://github.com/club/astro.git", false),
                new GitHubRepo("octo/AsterlyData", "https://github.com/octo/AsterlyData.git", true),
            },
            repos);
        Assert.All(world.Network.Requests, r => Assert.Equal("access-1", r.Login));
        Assert.Equal("https://github.com/apps/asterly-sync/installations/new", new GitHubApp("client-1", "asterly-sync").InstallPage.ToString());
    }

    [Fact]
    [Trait("Requirement", "SYNC-015")]
    public async Task With_the_app_installed_nowhere_the_list_is_empty()
    {
        var world = new World();
        world.Network.Answer = (_, _) => Json("""{"total_count":0,"installations":[]}""");

        Assert.Empty(await world.SignIn.ReposAsync("access-1"));
    }

    private static Func<string, string, Task<HttpResponseMessage>> Repo(bool isPrivate, Dictionary<string, string> contents) =>
        (address, _) =>
        {
            const string root = "https://api.github.com/repos/octo/AsterlyData";
            if (address == root)
                return Json($$"""{"full_name":"octo/AsterlyData","private":{{(isPrivate ? "true" : "false")}}}""");
            return address.StartsWith(root + "/contents/", StringComparison.Ordinal) && contents.TryGetValue(address[(root + "/contents/").Length..], out var text)
                ? Json(text)
                : NotFound();
        };

    [Fact]
    [Trait("Requirement", "SYNC-016")]
    public async Task A_public_repo_is_refused_before_anything_in_it_is_read()
    {
        var world = new World();
        world.Network.Answer = Repo(isPrivate: false, new());

        Assert.Equal(RepoVerdict.Public, await world.SignIn.CheckRepoAsync("octo/AsterlyData", "access-1"));
        Assert.Single(world.Network.Requests);
    }

    [Fact]
    [Trait("Requirement", "SYNC-017")]
    public async Task An_empty_private_repo_is_accepted()
    {
        var world = new World();
        world.Network.Answer = Repo(isPrivate: true, new());

        Assert.Equal(RepoVerdict.Accepted, await world.SignIn.CheckRepoAsync("octo/AsterlyData", "access-1"));
    }

    [Fact]
    [Trait("Requirement", "SYNC-017")]
    public async Task A_private_repo_with_a_Asterly_file_is_accepted()
    {
        var world = new World();
        world.Network.Answer = Repo(isPrivate: true, new()
        {
            [""] = """[{"name":"README.md","type":"file"},{"name":"rigs","type":"dir"}]""",
            ["rigs"] = """[{"name":"notes.txt","type":"file"},{"name":"Esprit 100.json","type":"file"}]""",
            ["rigs/Esprit%20100.json"] = """{"schemaVersion":1,"name":"Esprit 100"}""",
        });

        Assert.Equal(RepoVerdict.Accepted, await world.SignIn.CheckRepoAsync("octo/AsterlyData", "access-1"));
    }

    [Theory]
    [Trait("Requirement", "SYNC-017")]
    [InlineData("""[{"name":"src","type":"dir"},{"name":"README.md","type":"file"}]""", "[]", "{}")]
    [InlineData("""[{"name":"sites","type":"file"}]""", "[]", "{}")]
    [InlineData("""[{"name":"sites","type":"dir"}]""", """[{"name":"Home.json","type":"file"}]""", """{"name":"no version"}""")]
    [InlineData("""[{"name":"sites","type":"dir"}]""", """[{"name":"Home.json","type":"file"}]""", "not json")]
    public async Task A_private_repo_with_files_that_are_not_Asterly_data_is_refused(string top, string sites, string file)
    {
        var world = new World();
        world.Network.Answer = Repo(isPrivate: true, new() { [""] = top, ["sites"] = sites, ["sites/Home.json"] = file });

        Assert.Equal(RepoVerdict.NotAsterlyData, await world.SignIn.CheckRepoAsync("octo/AsterlyData", "access-1"));
    }
}
