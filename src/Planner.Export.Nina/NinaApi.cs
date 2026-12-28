using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace Planner.Export.Nina;

/// <summary>A NINA with the Advanced API plugin: where it is and which API it speaks. The password is kept elsewhere.</summary>
public sealed record NinaInstance(string Name, string Host, int Port = 1888, string ApiVersion = "v2", string? User = null)
{
    public const int DefaultPort = 1888;

    public static readonly IReadOnlyList<string> ApiVersions = new[] { "v2", "v3" };

    /// <summary>A host on this PC; anything else is on the network, where the API has no login unless it was turned on in NINA.</summary>
    public bool IsLocal => Host is "localhost" or "127.0.0.1" or "::1" or "[::1]";

    public string BaseAddress => $"http://{(Host.Contains(':') && !Host.StartsWith('[') ? $"[{Host}]" : Host)}:{Port}/{ApiVersion}/api";

    /// <summary>The first problem with the fields, in plain words, or null when they are usable.</summary>
    public string? Problem() =>
        string.IsNullOrWhiteSpace(Name) ? "The name is empty."
        : string.IsNullOrWhiteSpace(Host) || Host.Any(c => char.IsWhiteSpace(c) || c is '/' or '\\' or '@' or '?' or '#') ? "The host must be a name or an address, such as localhost or 192.168.1.20."
        : Port is < 1 or > 65535 ? "The port must be between 1 and 65535."
        : !ApiVersions.Contains(ApiVersion) ? "The API version must be v2 or v3."
        : null;
}

/// <summary>The outcome of loading a sequence into NINA: Reason is plain text when it was refused or not reached.</summary>
public sealed record NinaUploadResult(bool Loaded, string? Reason);

/// <summary>
/// What a NINA's Advanced Sequencer holds right now (NINA-005): whether it could be read, whether anything in it is running, and the
/// names of the targets in its Targets area. Running is null when the answer had no status to read.
/// </summary>
public sealed record NinaSequenceInfo(bool Reached, bool? Running, IReadOnlyList<string> Targets, string? Reason);

/// <summary>What the last check of a NINA found. Reason is plain text when it could not be reached or understood.</summary>
public sealed record NinaStatus(
    bool Connected,
    string? PluginVersion,
    string? NinaVersion,
    bool? FilterWheelConnected,
    IReadOnlyList<string> Filters,
    DateTime CheckedUtc,
    string? Reason)
{
    public static NinaStatus Failed(string reason, DateTime nowUtc) => new(false, null, null, null, Array.Empty<string>(), nowUtc, reason);
}

/// <summary>
/// Reads from NINA's Advanced API, and only from a fixed list of read-only routes: on the v2 API every route is a GET, so the
/// verb says nothing about safety (docs/research/nina-advanced-api.md). Routes that return secrets, change state or do work in
/// NINA (profile settings, sequence control, plate solving, mount control) are not on the list and cannot be requested.
/// </summary>
public sealed class NinaApiClient(HttpClient http, TimeSpan? timeout = null)
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    private readonly TimeSpan _timeout = timeout ?? DefaultTimeout;

    /// <summary>The routes that may be called, after the version prefix.</summary>
    public static readonly IReadOnlyList<string> Allowed = new[] { "version", "version/nina", "equipment/filterwheel/info", "equipment/filterwheel" };

    /// <summary>The sequence routes that may be read, besides <see cref="Allowed"/>: v2 sequence/state, v3 sequence. Reads only.</summary>
    public static readonly IReadOnlyList<string> SequenceReadRoutes = new[] { "sequence/state", "sequence" };

    /// <summary>
    /// Reads what is loaded in the Advanced Sequencer and whether it is running (NINA-005), so Send can show what an upload replaces
    /// and refuse while a sequence runs. v2 reads sequence/state, v3 reads sequence; both are reads.
    /// </summary>
    public async Task<NinaSequenceInfo> ReadSequenceAsync(NinaInstance instance, string? password, CancellationToken cancellationToken = default)
    {
        if (instance.Problem() is { } problem)
            return new NinaSequenceInfo(false, null, Array.Empty<string>(), problem);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        try
        {
            var root = Payload(await GetAsync(instance, password, instance.ApiVersion == "v2" ? "sequence/state" : "sequence", timeout.Token));
            var statuses = new List<string>();
            var targets = new List<string>();
            void Walk(JsonElement node)
            {
                if (node.ValueKind == JsonValueKind.Array)
                {
                    foreach (var child in node.EnumerateArray())
                        Walk(child);
                }
                else if (node.ValueKind == JsonValueKind.Object)
                {
                    if (node.TryGetProperty("Status", out var status) && status.ValueKind == JsonValueKind.String)
                        statuses.Add(status.GetString()!);
                    if (node.TryGetProperty("Name", out var name) && name.GetString() == "Targets" && node.TryGetProperty("Items", out var items) && items.ValueKind == JsonValueKind.Array)
                        targets.AddRange(items.EnumerateArray()
                            .Select(i => i.ValueKind == JsonValueKind.Object && i.TryGetProperty("Name", out var n) ? n.GetString() : null)
                            .Where(n => !string.IsNullOrWhiteSpace(n))!);
                    foreach (var property in node.EnumerateObject())
                        Walk(property.Value);
                }
            }

            Walk(root);
            return new NinaSequenceInfo(true, statuses.Count == 0 ? null : statuses.Any(s => string.Equals(s, "RUNNING", StringComparison.OrdinalIgnoreCase)), targets, null);
        }
        catch (NinaCallException ex)
        {
            return new NinaSequenceInfo(false, null, Array.Empty<string>(), ex.Message);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new NinaSequenceInfo(false, null, Array.Empty<string>(), "timed out");
        }
    }

    public async Task<NinaStatus> CheckAsync(NinaInstance instance, string? password, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        if (instance.Problem() is { } problem)
            return NinaStatus.Failed(problem, nowUtc);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        try
        {
            var plugin = await GetAsync(instance, password, "version", timeout.Token);
            var nina = await GetAsync(instance, password, "version/nina", timeout.Token);
            // v2 lists the wheel's filters under .../info, v3 under .../filterwheel.
            var wheel = await GetAsync(instance, password, instance.ApiVersion == "v2" ? "equipment/filterwheel/info" : "equipment/filterwheel", timeout.Token);

            var (wheelConnected, filters) = ReadWheel(Payload(wheel));
            return new NinaStatus(true, Text(Payload(plugin)), Text(Payload(nina)), wheelConnected, filters, nowUtc, null);
        }
        catch (NinaCallException ex)
        {
            return NinaStatus.Failed(ex.Message, nowUtc);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return NinaStatus.Failed($"timed out after {_timeout.TotalSeconds.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} s", nowUtc);
        }
    }

    /// <summary>
    /// Loads an exported sequence into NINA's Advanced Sequencer (#308). The one write Asterly makes: it replaces the sequence that is
    /// loaded, and never starts it. v2 takes the saved-sequence JSON by POST on sequence/load, v3 by PUT on sequence. The caller asks
    /// the user first.
    /// </summary>
    public async Task<NinaUploadResult> UploadSequenceAsync(NinaInstance instance, string? password, string sequenceJson, CancellationToken cancellationToken = default)
    {
        if (instance.Problem() is { } problem)
            return new NinaUploadResult(false, problem);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);
        var v2 = instance.ApiVersion == "v2";
        using var request = new HttpRequestMessage(v2 ? HttpMethod.Post : HttpMethod.Put, $"{instance.BaseAddress}/sequence{(v2 ? "/load" : "")}")
        {
            Content = new StringContent(sequenceJson, Encoding.UTF8, "application/json"),
        };
        if (!string.IsNullOrEmpty(instance.User))
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{instance.User}:{password}")));

        try
        {
            using var response = await http.SendAsync(request, timeout.Token);
            var body = await response.Content.ReadAsStringAsync(timeout.Token);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return new NinaUploadResult(false, "wrong credentials");
            if (!response.IsSuccessStatusCode)
                return new NinaUploadResult(false, $"NINA answered {(int)response.StatusCode} {response.ReasonPhrase}{Detail(body)}");

            // v2 answers 200 even for a refusal: Success is false and Error says why.
            if (v2)
            {
                try
                {
                    var root = JsonDocument.Parse(body).RootElement;
                    if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("Success", out var ok) && ok.ValueKind == JsonValueKind.False)
                        return new NinaUploadResult(false, root.TryGetProperty("Error", out var e) && e.GetString() is { Length: > 0 } text ? text : "NINA refused the sequence");
                }
                catch (JsonException)
                {
                    return new NinaUploadResult(false, "the answer was not JSON; this is not the Advanced API");
                }
            }

            return new NinaUploadResult(true, null);
        }
        catch (HttpRequestException ex)
        {
            return new NinaUploadResult(false, $"could not connect ({ex.InnerException?.Message ?? ex.Message})");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new NinaUploadResult(false, "timed out");
        }
    }

    private static string Detail(string body) =>
        string.IsNullOrWhiteSpace(body) ? "" : ": " + (body.Length > 200 ? body[..200] : body).ReplaceLineEndings(" ");

    private sealed class NinaCallException(string message) : Exception(message);

    private async Task<JsonElement> GetAsync(NinaInstance instance, string? password, string route, CancellationToken cancellationToken)
    {
        if (!Allowed.Contains(route) && !SequenceReadRoutes.Contains(route))
            throw new InvalidOperationException($"The route '{route}' is not on the read-only list.");

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{instance.BaseAddress}/{route}");
        if (!string.IsNullOrEmpty(instance.User))
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{instance.User}:{password}")));

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new NinaCallException(ex.InnerException is System.Net.Sockets.SocketException { SocketErrorCode: System.Net.Sockets.SocketError.ConnectionRefused }
                ? "connection refused (is NINA running with the Advanced API plugin, and is the port right?)"
                : $"could not connect ({ex.InnerException?.Message ?? ex.Message})");
        }

        using (response)
        {
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new NinaCallException("wrong credentials");
            if (response.StatusCode == HttpStatusCode.NotFound)
                throw new NinaCallException($"API version {instance.ApiVersion} is not supported here (route /{route} not found)");
            if (!response.IsSuccessStatusCode)
                throw new NinaCallException($"NINA answered {(int)response.StatusCode} {response.ReasonPhrase}");

            try
            {
                return JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken)).RootElement.Clone();
            }
            catch (JsonException)
            {
                throw new NinaCallException("the answer was not JSON; this is not the Advanced API");
            }
        }
    }

    /// <summary>The useful part of an answer: v2 wraps it in Response, v3 does not.</summary>
    private static JsonElement Payload(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty("Response", out var inner) ? inner : root;

    private static string? Text(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Object when value.TryGetProperty("Version", out var version) && version.ValueKind == JsonValueKind.String => version.GetString(),
        _ => null,
    };

    private static (bool? Connected, IReadOnlyList<string> Filters) ReadWheel(JsonElement wheel)
    {
        if (wheel.ValueKind != JsonValueKind.Object)
            return (null, Array.Empty<string>());

        bool? connected = wheel.TryGetProperty("Connected", out var c) && c.ValueKind is JsonValueKind.True or JsonValueKind.False ? c.GetBoolean() : null;
        var filters = new List<string>();
        if (wheel.TryGetProperty("AvailableFilters", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var item in list.EnumerateArray())
                if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("Name", out var name) && name.GetString() is { Length: > 0 } text)
                    filters.Add(text);

        return (connected, filters);
    }
}
