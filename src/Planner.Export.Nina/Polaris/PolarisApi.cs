using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Planner.Engine;

namespace Planner.Export.Polaris;

/// <summary>A Polaris (NINA on Linux) station: where it is. The password is kept elsewhere; the station serves https with its own certificate.</summary>
public sealed record PolarisInstance(string Name, string Host, int Port = 5000)
{
    public string BaseAddress => $"https://{(Host.Contains(':') && !Host.StartsWith('[') ? $"[{Host}]" : Host)}:{Port}";

    public string? Problem() =>
        string.IsNullOrWhiteSpace(Name) ? "The name is empty."
        : string.IsNullOrWhiteSpace(Host) || Host.Any(c => char.IsWhiteSpace(c) || c is '/' or '\\' or '@' or '?' or '#') ? "The host must be a name or an address."
        : Port is < 1 or > 65535 ? "The port must be between 1 and 65535."
        : null;
}

/// <summary>
/// Why a call to a station failed, one value per thing the owner can act on (#332). None when it did not fail.
/// Rejected is every other answer of the station (an unexpected status, a sequencer that is not idle, a refused document).
/// </summary>
public enum PolarisFailure
{
    None,
    TimedOut,
    PasswordRefused,
    LockedOut,
    CertificateChanged,
    CertificateNotPinned,
    Unreachable,
    Rejected,
}

/// <summary>The outcome of loading a document: Loaded, Validation (what the station's own check says; errors block a start there), Reason when not loaded.</summary>
public sealed record PolarisLoadResult(
    bool Loaded, IReadOnlyList<string> Validation, string? Reason, string? CertificateSha256 = null, PolarisFailure Failure = PolarisFailure.None);

/// <summary>
/// What a read of a Polaris station found (POL-003): whether it was reached and logged in, the sequencer's state and what is loaded.
/// AuthFailed means the password was refused or the login is locked out: do not retry on a timer, the station counts failed logins.
/// CertificateSha256 is the certificate the station presented; CertificateUntrusted that it is not the pinned one.
/// Failure says which of the known problems it was; <see cref="Report"/> is the same in the shared status vocabulary.
/// FilterWheelConnected and Filters come from the station's filter wheel; null when the station did not report it (an older Polaris).
/// </summary>
public sealed record PolarisStatus(
    bool Connected,
    string? State,
    string? DocumentName,
    int? Nodes,
    DateTime CheckedUtc,
    string? Reason,
    string? CertificateSha256 = null,
    bool AuthFailed = false,
    bool CertificateUntrusted = false,
    PolarisFailure Failure = PolarisFailure.None,
    bool? FilterWheelConnected = null,
    IReadOnlyList<string>? Filters = null)
{
    public bool Idle => string.Equals(State, "Idle", StringComparison.OrdinalIgnoreCase);

    /// <summary>Connected is Ok; a certificate not pinned yet is a Warning (the owner confirms it once); every other failure is Failed.</summary>
    public StatusReport Report =>
        Connected ? StatusReport.Ok()
        : Failure == PolarisFailure.CertificateNotPinned || (Failure == PolarisFailure.None && CertificateUntrusted && !AuthFailed) ? StatusReport.Warning(Reason ?? "certificate not pinned")
        : StatusReport.Failed(Reason ?? "not connected");
}

/// <summary>The plain sentences of each failure, in one place so the Stations status and Send say the same thing.</summary>
public static class PolarisMessages
{
    public static string TimedOut(string phase, TimeSpan waited) =>
        $"timed out {phase} after {Math.Ceiling(waited.TotalSeconds):0} s; the station may be starting up or the Wi-Fi is weak, try again";

    /// <summary>
    /// A 401 on login. Polaris answers a lockout (more than 5 failures a minute, 1 min doubling up to 1 h) with the same 401 as a wrong
    /// password, and refuses the right one while it lasts, so the sentence names both.
    /// </summary>
    public const string PasswordRefused =
        "password refused by the station, or locked after repeated failed logins; wait a few minutes, then check once; if it is still refused, check the stored password (it is not tried again on its own)";

    /// <summary>A 429 on login. Polaris itself answers a lockout with 401 (see <see cref="PasswordRefused"/>); kept for a station or proxy that sends 429.</summary>
    public const string LockedOut ="locked out: too many failed logins; wait a minute, then check again";

    public const string NoPassword = "no password is stored for this station";

    public static string Unreachable(PolarisInstance instance, string detail) =>
        $"unreachable: nothing answered at {instance.Host}:{instance.Port} ({detail}); the station may be off or its address may have changed";

    public static string CertificateChanged(bool pinned) => pinned
        ? "the station's certificate is not the pinned one (a firmware update renews it); check the fingerprint and confirm to trust the new one"
        : "the station's certificate is not pinned yet; check the fingerprint and pin it";
}

/// <summary>
/// Loads an exported document into a Polaris station's Advanced Sequencer. Only a fixed list of routes can be called, and it never
/// starts a sequence (docs/research/polaris-api.md). The station has a password; the session token lives for one call and the
/// client logs out at the end. The certificate is self-signed: pin its SHA-256, or trust it once and pin what is printed.
/// The first connect and login have their own, longer budget (a station that wakes slowly, a weak link); the reads and the load after it
/// have the shorter one. Nothing retries on its own.
/// </summary>
public sealed class PolarisApiClient(HttpClient http, TimeSpan? timeout = null, TimeSpan? connectTimeout = null)
{
    /// <summary>The budget of the document read and the load, once logged in.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    private const string SessionField = "token";

    /// <summary>The budget of the first connect and the login: the TLS handshake with a station that has just woken can take much longer than a read.</summary>
    public static readonly TimeSpan DefaultConnectTimeout = TimeSpan.FromSeconds(45);

    /// <summary>The routes that may be called. The one that changes the station is document/json.</summary>
    public static readonly IReadOnlyList<string> Allowed = new[]
    {
        "POST api/auth/login", "POST api/auth/logout", "GET api/sequencer/document", "POST api/sequencer/document/json",
        "GET api/filterwheel/status",
    };

    private readonly TimeSpan _timeout = timeout ?? DefaultTimeout;
    private readonly TimeSpan _connectTimeout = connectTimeout ?? DefaultConnectTimeout;

    /// <summary>An HttpClient for a station: trusts the certificate with the given SHA-256 (hex), or any certificate when trustAny, and reports what it saw.</summary>
    public static (HttpClient Client, Func<string?> SeenSha256) CreateHttp(string? pinnedSha256, bool trustAny)
    {
        string? seen = null;
        var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, certificate, chain, errors) =>
            {
                if (certificate is null)
                    return false;
                seen = Convert.ToHexString(certificate.GetCertHash(HashAlgorithmName.SHA256));
                if (errors == SslPolicyErrors.None)
                    return true;
                return trustAny || (pinnedSha256 is not null && SameFingerprint(pinnedSha256, seen));
            },
        };
        return (new HttpClient(handler), () => seen);
    }

    private static bool SameFingerprint(string? pinned, string? seen) =>
        pinned is not null && seen is not null
        && string.Equals(pinned.Replace(":", "").Replace(" ", ""), seen.Replace(":", "").Replace(" ", ""), StringComparison.OrdinalIgnoreCase);

    /// <summary>A failure as the one value and the sentence for it. Both Load and Read use it, so they cannot drift apart.</summary>
    private (PolarisFailure Failure, string Reason) Explain(
        Exception ex, PolarisInstance instance, Func<string?>? seenCertificate, string? pinnedSha256, string phase, TimeSpan budget)
    {
        if (ex is OperationCanceledException)
            return (PolarisFailure.TimedOut, PolarisMessages.TimedOut(phase, budget));

        // A certificate that was not accepted ends the handshake with an AuthenticationException somewhere in the chain.
        var certificateRefused = false;
        for (Exception? inner = ex; inner is not null; inner = inner.InnerException)
            certificateRefused |= inner is AuthenticationException;

        var seen = seenCertificate?.Invoke();
        if (certificateRefused && seen is not null && !SameFingerprint(pinnedSha256, seen))
        {
            return pinnedSha256 is null
                ? (PolarisFailure.CertificateNotPinned, PolarisMessages.CertificateChanged(pinned: false))
                : (PolarisFailure.CertificateChanged, PolarisMessages.CertificateChanged(pinned: true));
        }

        var detail = (ex.InnerException?.Message ?? ex.Message).Trim();
        return (PolarisFailure.Unreachable, PolarisMessages.Unreachable(instance, detail));
    }

    public async Task<PolarisLoadResult> LoadAsync(
        PolarisInstance instance, string password, string documentJson, Func<string?>? seenCertificate = null, string? pinnedSha256 = null,
        CancellationToken cancellationToken = default)
    {
        PolarisLoadResult Failed(PolarisFailure failure, string reason) =>
            new(false, Array.Empty<string>(), reason, seenCertificate?.Invoke(), failure);

        if (instance.Problem() is { } problem)
            return Failed(PolarisFailure.Rejected, problem);

        string? sessionToken = null;
        var phase = "signing in";
        var budget = _connectTimeout;
        try
        {
            using (var connect = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                connect.CancelAfter(_connectTimeout);
                var login = await SendAsync(instance, HttpMethod.Post, "api/auth/login", null, JsonSerializer.Serialize(new { password, remember = false }), connect.Token);
                if (login.Status == HttpStatusCode.Unauthorized)
                    return Failed(PolarisFailure.PasswordRefused, PolarisMessages.PasswordRefused);
                if (login.Status == HttpStatusCode.TooManyRequests)
                    return Failed(PolarisFailure.LockedOut, PolarisMessages.LockedOut);
                if (!login.Ok)
                    return Failed(PolarisFailure.Rejected, $"login answered {(int)login.Status}");
                sessionToken = TryGet(login.Body, SessionField);
                if (string.IsNullOrEmpty(sessionToken))
                    return Failed(PolarisFailure.Rejected, "the login answer had no token; this is not a Polaris station");
            }

            phase = "reading the station";
            budget = _timeout;
            using var work = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            work.CancelAfter(_timeout);

            var current = await SendAsync(instance, HttpMethod.Get, "api/sequencer/document", sessionToken, null, work.Token);
            if (!current.Ok)
                return Failed(PolarisFailure.Rejected, $"could not read the loaded sequence ({(int)current.Status})");
            var state = TryGet(current.Body, "state");
            if (!string.Equals(state, "Idle", StringComparison.OrdinalIgnoreCase))
                return Failed(PolarisFailure.Rejected, $"the station's sequencer is {state ?? "in an unknown state"}, not Idle; nothing was loaded");

            phase = "loading the sequence";
            var load = await SendAsync(instance, HttpMethod.Post, "api/sequencer/document/json", sessionToken, documentJson, work.Token);
            if (!load.Ok)
                return Failed(PolarisFailure.Rejected, $"the station refused the sequence ({(int)load.Status}): {Trim(TryGet(load.Body, "error") ?? load.Body)}");

            return new PolarisLoadResult(true, ReadValidation(load.Body), null, seenCertificate?.Invoke());
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            var (failure, reason) = Explain(ex, instance, seenCertificate, pinnedSha256, phase, budget);
            return Failed(failure, reason);
        }
        finally
        {
            await LogoutAsync(instance, sessionToken);
        }
    }

    /// <summary>
    /// Logs in, reads the loaded document and the sequencer's state, and logs out (POL-003). It is the station check and also what
    /// Send shows as "what will be replaced". Three routes only; nothing changes on the station.
    /// </summary>
    public async Task<PolarisStatus> ReadAsync(
        PolarisInstance instance, string password, DateTime nowUtc, Func<string?>? seenCertificate = null, string? pinnedSha256 = null,
        CancellationToken cancellationToken = default)
    {
        PolarisStatus Fail(PolarisFailure failure, string reason) =>
            new(false, null, null, null, nowUtc, reason, seenCertificate?.Invoke(),
                AuthFailed: failure is PolarisFailure.PasswordRefused or PolarisFailure.LockedOut,
                CertificateUntrusted: failure is PolarisFailure.CertificateChanged or PolarisFailure.CertificateNotPinned,
                Failure: failure);

        if (instance.Problem() is { } problem)
            return Fail(PolarisFailure.Rejected, problem);

        string? sessionToken = null;
        var phase = "signing in";
        var budget = _connectTimeout;
        try
        {
            using (var connect = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                connect.CancelAfter(_connectTimeout);
                var login = await SendAsync(instance, HttpMethod.Post, "api/auth/login", null, JsonSerializer.Serialize(new { password, remember = false }), connect.Token);
                if (login.Status == HttpStatusCode.Unauthorized)
                    return Fail(PolarisFailure.PasswordRefused, PolarisMessages.PasswordRefused);
                if (login.Status == HttpStatusCode.TooManyRequests)
                    return Fail(PolarisFailure.LockedOut, PolarisMessages.LockedOut);
                if (!login.Ok)
                    return Fail(PolarisFailure.Rejected, $"login answered {(int)login.Status}");
                sessionToken = TryGet(login.Body, SessionField);
                if (string.IsNullOrEmpty(sessionToken))
                    return Fail(PolarisFailure.Rejected, "the login answer had no token; this is not a Polaris station");
            }

            phase = "reading the station";
            budget = _timeout;
            using var work = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            work.CancelAfter(_timeout);

            var current = await SendAsync(instance, HttpMethod.Get, "api/sequencer/document", sessionToken, null, work.Token);
            if (!current.Ok)
                return Fail(PolarisFailure.Rejected, $"could not read the loaded sequence ({(int)current.Status})");

            var (name, nodes) = Describe(current.Body);
            // The filter wheel is extra: a station that does not answer it is still connected, its wheel is only not reported.
            var wheel = await SendAsync(instance, HttpMethod.Get, "api/filterwheel/status", sessionToken, null, work.Token);
            var (wheelConnected, filters) = wheel.Ok ? DescribeWheel(wheel.Body) : (null, null);
            return new PolarisStatus(true, TryGet(current.Body, "state"), name, nodes, nowUtc, null, seenCertificate?.Invoke(),
                FilterWheelConnected: wheelConnected, Filters: filters);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            var (failure, reason) = Explain(ex, instance, seenCertificate, pinnedSha256, phase, budget);
            return Fail(failure, reason);
        }
        finally
        {
            await LogoutAsync(instance, sessionToken);
        }
    }

    private async Task LogoutAsync(PolarisInstance instance, string? token)
    {
        if (token is null)
            return;

        try
        {
            using var logout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await SendAsync(instance, HttpMethod.Post, "api/auth/logout", token, null, logout.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            // the token dies with the session anyway
        }
    }

    /// <summary>The loaded document's name and how many nodes its tree holds; an empty "Untitled Sequence" has only its root.</summary>
    private static (string? Name, int? Nodes) Describe(string json)
    {
        try
        {
            var root = JsonDocument.Parse(json).RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return (null, null);
            var document = root.TryGetProperty("document", out var inner) && inner.ValueKind == JsonValueKind.Object ? inner : root;
            var name = document.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            static int Count(JsonElement node) =>
                1 + (node.ValueKind == JsonValueKind.Object && node.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array
                    ? items.EnumerateArray().Sum(Count) : 0);
            return (name, document.TryGetProperty("root", out var tree) && tree.ValueKind == JsonValueKind.Object ? Count(tree) : null);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    /// <summary>The filter wheel's answer: whether one is connected and its filter names in slot order; nulls when the answer is not readable.</summary>
    private static (bool? Connected, IReadOnlyList<string>? Filters) DescribeWheel(string json)
    {
        try
        {
            var root = JsonDocument.Parse(json).RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("connected", out var c) || c.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                return (null, null);
            if (!c.GetBoolean())
                return (false, Array.Empty<string>());
            var names = root.TryGetProperty("filters", out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).Where(n => n.Length > 0).ToList()
                : new List<string>();
            return (true, names);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    private sealed record Answer(HttpStatusCode Status, string Body)
    {
        public bool Ok => (int)Status is >= 200 and < 300;
    }

    private async Task<Answer> SendAsync(PolarisInstance instance, HttpMethod method, string route, string? token, string? body, CancellationToken cancellationToken)
    {
        if (!Allowed.Contains($"{method.Method} {route}"))
            throw new InvalidOperationException($"The route '{method.Method} {route}' is not on the list.");

        using var request = new HttpRequestMessage(method, $"{instance.BaseAddress}/{route}");
        if (body is not null)
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, cancellationToken);
        return new Answer(response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken));
    }

    private static string? TryGet(string json, string name)
    {
        try
        {
            var root = JsonDocument.Parse(json).RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                return value.GetString();
        }
        catch (JsonException)
        {
        }

        return null;
    }

    private static IReadOnlyList<string> ReadValidation(string json)
    {
        try
        {
            var root = JsonDocument.Parse(json).RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("validation", out var list) && list.ValueKind == JsonValueKind.Array)
                return list.EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString()! : e.GetRawText()).ToList();
        }
        catch (JsonException)
        {
        }

        return Array.Empty<string>();
    }

    private static string Trim(string text) => text.Length > 200 ? text[..200] : text;
}
