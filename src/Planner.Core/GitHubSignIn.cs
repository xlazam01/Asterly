using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Planner.Core;

/// <summary>The GitHub App users sign in through (docs/data-sync.md). Neither value is a secret; the app has no client secret.</summary>
public sealed record GitHubApp(string ClientId, string Slug)
{
    public static GitHubApp AsterlySync { get; } = new("Iv23liDI8z3gbhFojBke", "asterly-sync");

    /// <summary>Where the user grants the app a repo, on GitHub's own page (SYNC-015).</summary>
    public Uri InstallPage => new($"https://github.com/apps/{Slug}/installations/new");
}

/// <summary>A sign-in that waits for the user: the code to type and the one page to type it on (SYNC-014).</summary>
public sealed class DeviceSignIn
{
    /// <summary>The only address Asterly opens for a sign-in, whatever the answer from the network says.</summary>
    public static readonly Uri Page = new("https://github.com/login/device");

    internal DeviceSignIn(string userCode, string deviceCode, DateTimeOffset expiresAt, TimeSpan interval)
    {
        UserCode = userCode;
        DeviceCode = deviceCode;
        ExpiresAt = expiresAt;
        Interval = interval;
    }

    public string UserCode { get; }

    public DateTimeOffset ExpiresAt { get; }

    internal string DeviceCode { get; }

    internal TimeSpan Interval { get; }
}

public enum SignInState
{
    SignedIn,

    /// <summary>The code ran out before the user approved. The card offers "Try again".</summary>
    Expired,

    /// <summary>The user said no on GitHub's page.</summary>
    Denied,

    /// <summary>GitHub refused for a reason the user cannot fix by trying again, such as Device Flow being off for the app.</summary>
    Refused,
}

/// <param name="Message">Why it did not work, or a note on a sign-in that did (the store could not keep the login).</param>
public sealed record SignInResult(SignInState State, GitHubAccount? Account, string? Message);

public sealed record GitHubAccount(long Id, string Login, string? Name)
{
    /// <summary>The name commits are written under.</summary>
    public string AuthorName => string.IsNullOrWhiteSpace(Name) ? Login : Name;

    /// <summary>GitHub's no-reply address of the account, so no real address enters the history (SYNC-004).</summary>
    public string AuthorEmail => $"{Id}+{Login}@users.noreply.github.com";
}

public enum TokenState
{
    Ready,

    /// <summary>There is no login that still works. The card says "Sign in again"; saving goes on.</summary>
    SignInAgain,

    /// <summary>GitHub could not be reached. The login is kept and the next try may work.</summary>
    Unreachable,
}

/// <summary>An access token, or why there is none. Not a record, so the token is never printed with it.</summary>
public sealed class TokenRead
{
    internal TokenRead(TokenState state, string? value)
    {
        State = state;
        Value = value;
    }

    public TokenState State { get; }

    public string? Value { get; }

    public override string ToString() => State.ToString();
}

public sealed record GitHubRepo(string FullName, string CloneUrl, bool Private);

public enum RepoVerdict
{
    Accepted,

    /// <summary>Refused: a Site's coordinates are a home address (SYNC-016).</summary>
    Public,

    /// <summary>Refused: the repo has files and none of them is Asterly data (SYNC-017).</summary>
    NotAsterlyData,
}

/// <summary>
/// The GitHub part of data sync (docs/data-sync.md): sign in with the device flow, keep the login, list the repos the user granted
/// and check one. It does no git. The refresh token is kept only in the credential store and the access token only in memory
/// (SYNC-018); neither is logged, returned in a record or written to a file. One account at a time.
/// </summary>
public sealed class GitHubSignIn
{
    private const string DeviceGrant = "urn:ietf:params:oauth:grant-type:device_code";
    private static readonly Uri DeviceCodeAddress = new("https://github.com/login/device/code");
    private static readonly Uri TokenAddress = new("https://github.com/login/oauth/access_token");
    private static readonly Uri Api = new("https://api.github.com/");

    // An access token this close to its end is replaced before use.
    private static readonly TimeSpan Margin = TimeSpan.FromMinutes(5);

    private readonly HttpClient _http;
    private readonly ICredentialStore _store;
    private readonly GitHubApp _app;
    private readonly Func<DateTimeOffset> _now;
    private readonly Func<TimeSpan, CancellationToken, Task> _wait;
    private readonly SemaphoreSlim _oneRefresh = new(1, 1);

    private string? _access;
    private DateTimeOffset _accessEnds;

    // Only when the store could not keep it: the login then lasts until Asterly closes.
    private string? _refreshInMemory;

    public GitHubSignIn(
        HttpClient http,
        ICredentialStore store,
        GitHubApp? app = null,
        Func<DateTimeOffset>? now = null,
        Func<TimeSpan, CancellationToken, Task>? wait = null)
    {
        _http = http;
        _store = store;
        _app = app ?? GitHubApp.AsterlySync;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _wait = wait ?? Task.Delay;
    }

    /// <summary>The credential store key of an account's login.</summary>
    public static string KeyOf(string login) => CredentialKeys.Of("GitHub", login);

    /// <summary>Asks GitHub for a code the user types on <see cref="DeviceSignIn.Page"/>.</summary>
    public async Task<DeviceSignIn> StartAsync(CancellationToken cancellationToken = default)
    {
        using var answer = await PostFormAsync(DeviceCodeAddress, new() { ["client_id"] = _app.ClientId }, cancellationToken);
        var root = answer.RootElement;
        if (Text(root, "error") is { } error)
            throw new HttpRequestException($"GitHub did not start the sign-in: {Text(root, "error_description") ?? error}");

        return new DeviceSignIn(
            Text(root, "user_code") ?? throw new HttpRequestException("GitHub answered without a code."),
            Text(root, "device_code") ?? throw new HttpRequestException("GitHub answered without a code."),
            _now() + TimeSpan.FromSeconds(Number(root, "expires_in") ?? 900),
            TimeSpan.FromSeconds(Number(root, "interval") ?? 5));
    }

    /// <summary>Waits until the user approved, refused, or the code ran out, asking GitHub no faster than it allows.</summary>
    public async Task<SignInResult> FinishAsync(DeviceSignIn signIn, CancellationToken cancellationToken = default)
    {
        var interval = signIn.Interval;
        while (true)
        {
            await _wait(interval, cancellationToken);
            if (_now() >= signIn.ExpiresAt)
                return new SignInResult(SignInState.Expired, null, "The code ran out.");

            using var answer = await PostFormAsync(
                TokenAddress,
                new() { ["client_id"] = _app.ClientId, ["device_code"] = signIn.DeviceCode, ["grant_type"] = DeviceGrant },
                cancellationToken);
            var root = answer.RootElement;
            switch (Text(root, "error"))
            {
                case null:
                    return await SignedInAsync(root, cancellationToken);
                case "authorization_pending":
                    continue;
                case "slow_down":
                    interval = TimeSpan.FromSeconds(Number(root, "interval") ?? interval.TotalSeconds + 5);
                    continue;
                case "expired_token":
                    return new SignInResult(SignInState.Expired, null, "The code ran out.");
                case "access_denied":
                    return new SignInResult(SignInState.Denied, null, "The sign-in was cancelled on GitHub.");
                case var other:
                    return new SignInResult(SignInState.Refused, null, Text(root, "error_description") ?? other);
            }
        }
    }

    /// <summary>
    /// The access token of the signed-in account, replaced through the refresh token when it has run out. One refresh runs at a
    /// time, and the new refresh token is stored before the new access token is handed out (SYNC-018).
    /// </summary>
    public async Task<TokenRead> AccessTokenAsync(string login, CancellationToken cancellationToken = default)
    {
        await _oneRefresh.WaitAsync(cancellationToken);
        try
        {
            if (_access is not null && _now() < _accessEnds - Margin)
                return new TokenRead(TokenState.Ready, _access);

            var refresh = _refreshInMemory;
            if (refresh is null)
            {
                var stored = await _store.GetAsync(KeyOf(login), cancellationToken);
                if (stored.State != SecretState.Stored)
                    return new TokenRead(TokenState.SignInAgain, null);
                refresh = stored.Value!;
            }

            JsonDocument answer;
            try
            {
                answer = await PostFormAsync(
                    TokenAddress,
                    new() { ["client_id"] = _app.ClientId, ["grant_type"] = "refresh_token", ["refresh_token"] = refresh },
                    cancellationToken);
            }
            catch (HttpRequestException)
            {
                return new TokenRead(TokenState.Unreachable, null);
            }

            using (answer)
            {
                var root = answer.RootElement;
                // Not an answer about the login, so the login is kept.
                if (root.ValueKind != JsonValueKind.Object)
                    return new TokenRead(TokenState.Unreachable, null);
                if (Text(root, "error") is not null || Text(root, "access_token") is null)
                {
                    // The refresh token is spent or revoked. It is of no use any more, so it does not stay in the store.
                    _access = null;
                    _refreshInMemory = null;
                    await _store.RemoveAsync(KeyOf(login), cancellationToken);
                    return new TokenRead(TokenState.SignInAgain, null);
                }

                await KeepAsync(login, root, cancellationToken);
                return new TokenRead(TokenState.Ready, _access);
            }
        }
        finally
        {
            _oneRefresh.Release();
        }
    }

    /// <summary>The repos the user granted to the app, and only those (SYNC-015). Empty when the app is installed nowhere.</summary>
    public Task<IReadOnlyList<GitHubRepo>> ReposAsync(string token, CancellationToken cancellationToken = default) =>
        AnsweredAsync(() => ReadReposAsync(token, cancellationToken), cancellationToken);

    private async Task<IReadOnlyList<GitHubRepo>> ReadReposAsync(string token, CancellationToken cancellationToken)
    {
        var repos = new List<GitHubRepo>();
        using var installations = await GetJsonAsync("user/installations?per_page=100", token, cancellationToken);
        foreach (var installation in installations!.RootElement.GetProperty("installations").EnumerateArray())
        {
            var id = installation.GetProperty("id").GetInt64();
            using var granted = await GetJsonAsync($"user/installations/{id}/repositories?per_page=100", token, cancellationToken);
            foreach (var repo in granted!.RootElement.GetProperty("repositories").EnumerateArray())
                repos.Add(new GitHubRepo(repo.GetProperty("full_name").GetString()!, repo.GetProperty("clone_url").GetString()!, repo.GetProperty("private").GetBoolean()));
        }

        return repos.OrderBy(r => r.FullName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Whether the repo may hold the data folder: private (asked anew each time, SYNC-016), and either empty or already Asterly data
    /// (a file in <c>sites/</c> or <c>rigs/</c> with a <c>schemaVersion</c>, SYNC-017).
    /// </summary>
    public Task<RepoVerdict> CheckRepoAsync(string fullName, string token, CancellationToken cancellationToken = default) =>
        AnsweredAsync(() => ReadRepoAsync(fullName, token, cancellationToken), cancellationToken);

    private async Task<RepoVerdict> ReadRepoAsync(string fullName, string token, CancellationToken cancellationToken)
    {
        using var repo = await GetJsonAsync($"repos/{fullName}", token, cancellationToken);
        if (repo is null || !repo.RootElement.GetProperty("private").GetBoolean())
            return RepoVerdict.Public;

        // GitHub answers 404 for the contents of a repo without commits.
        using var top = await GetJsonAsync($"repos/{fullName}/contents/", token, cancellationToken);
        if (top is null)
            return RepoVerdict.Accepted;

        foreach (var folder in new[] { "sites", "rigs" })
        {
            if (!top.RootElement.EnumerateArray().Any(e => Text(e, "name") == folder && Text(e, "type") == "dir"))
                continue;

            using var files = await GetJsonAsync($"repos/{fullName}/contents/{folder}", token, cancellationToken);
            var file = files?.RootElement.EnumerateArray()
                .Select(e => Text(e, "name"))
                .FirstOrDefault(name => name is not null && name.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
            if (file is null)
                continue;

            using var content = await GetJsonAsync($"repos/{fullName}/contents/{folder}/{Uri.EscapeDataString(file)}", token, cancellationToken, raw: true);
            if (content is { RootElement.ValueKind: JsonValueKind.Object } && content.RootElement.TryGetProperty("schemaVersion", out _))
                return RepoVerdict.Accepted;
        }

        return RepoVerdict.NotAsterlyData;
    }

    /// <summary>Removes the login from the store and from memory (SYNC-019). The data folder and its history are not touched.</summary>
    public async Task SignOutAsync(string login, CancellationToken cancellationToken = default)
    {
        await _oneRefresh.WaitAsync(cancellationToken);
        try
        {
            _access = null;
            _refreshInMemory = null;
            await _store.RemoveAsync(KeyOf(login), cancellationToken);
        }
        finally
        {
            _oneRefresh.Release();
        }
    }

    private async Task<SignInResult> SignedInAsync(JsonElement tokens, CancellationToken cancellationToken)
    {
        var access = Text(tokens, "access_token");
        if (access is null)
            return new SignInResult(SignInState.Refused, null, "GitHub answered without a login.");

        var account = await AnsweredAsync(async () =>
        {
            using var user = await GetJsonAsync("user", access, cancellationToken) ?? throw new HttpRequestException("GitHub does not know the account.");
            return new GitHubAccount(
                user.RootElement.GetProperty("id").GetInt64(), user.RootElement.GetProperty("login").GetString()!, Text(user.RootElement, "name"));
        }, cancellationToken);

        if (Text(tokens, "refresh_token") is null)
        {
            // Without a refresh token the login cannot be kept. The app is registered with expiring tokens, so this is a setup fault.
            return new SignInResult(SignInState.Refused, null, "GitHub gave a login that cannot be kept (the app's token expiry is off).");
        }

        var kept = await KeepAsync(account.Login, tokens, cancellationToken);
        return new SignInResult(SignInState.SignedIn, account, kept ? null : "The credential store could not keep the login. It lasts until Asterly closes.");
    }

    /// <summary>Stores the new refresh token, then takes the new access token into memory. False when the store could not keep it.</summary>
    private async Task<bool> KeepAsync(string login, JsonElement tokens, CancellationToken cancellationToken)
    {
        var refresh = Text(tokens, "refresh_token");
        var kept = false;
        if (refresh is not null)
        {
            kept = await _store.SetAsync(KeyOf(login), refresh, cancellationToken) == SecretWrite.Done;
            _refreshInMemory = kept ? null : refresh;
        }

        _access = Text(tokens, "access_token");
        _accessEnds = _now() + TimeSpan.FromSeconds(Number(tokens, "expires_in") ?? 28800);
        return kept;
    }

    /// <summary>
    /// Gives every way of not getting a usable answer one exception, <see cref="HttpRequestException"/>: HttpClient reports its own
    /// timeout as a cancelled task, and a network's sign-in page answers 200 with HTML (#483). A cancel by the caller stays a cancel.
    /// </summary>
    private static async Task<T> AnsweredAsync<T>(Func<Task<T>> call, CancellationToken cancellationToken)
    {
        try
        {
            return await call();
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new HttpRequestException("GitHub did not answer in time.", ex);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new HttpRequestException("GitHub's answer could not be read.", ex);
        }
    }

    private Task<JsonDocument> PostFormAsync(Uri address, Dictionary<string, string> form, CancellationToken cancellationToken) =>
        AnsweredAsync(() => SendFormAsync(address, form, cancellationToken), cancellationToken);

    private async Task<JsonDocument> SendFormAsync(Uri address, Dictionary<string, string> form, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, address) { Content = new FormUrlEncodedContent(form) };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.TryAddWithoutValidation("User-Agent", PlanService.DefaultUserAgent);
        using var response = await _http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
    }

    /// <summary>A read of the GitHub API with the user's token. Null for 404.</summary>
    private async Task<JsonDocument?> GetJsonAsync(string path, string token, CancellationToken cancellationToken, bool raw = false)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(Api, path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(raw ? "application/vnd.github.raw+json" : "application/vnd.github+json"));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        request.Headers.TryAddWithoutValidation("User-Agent", PlanService.DefaultUserAgent);
        using var response = await _http.SendAsync(request, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        response.EnsureSuccessStatusCode();

        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        try
        {
            return JsonDocument.Parse(text);
        }
        catch (JsonException) when (raw)
        {
            // A file that is not JSON is not Asterly data.
            return null;
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static double? Number(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetDouble()
            : null;
}
