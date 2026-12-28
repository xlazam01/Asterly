using System.Text.Json;
using System.Text.Json.Nodes;
using Planner.Core;
using Planner.Engine;
using Planner.Export.Nina;
using Planner.Export.Polaris;

namespace Planner.App;

public enum StationKind { Nina, Polaris }

/// <summary>
/// An imaging station of the list (STN-001): a NINA with the Advanced API (v2 or v3, optional Basic-auth user) or a Polaris station
/// (https, a password, a pinned certificate). The file never holds a password; passwords live in the credential store.
/// </summary>
public sealed record Station(
    StationKind Kind, string Name, string Host, int Port, string ApiVersion = "v2", string? User = null, string? CertificateSha256 = null)
{
    public const int PolarisPort = 5000;

    public static int DefaultPort(StationKind kind) => kind == StationKind.Polaris ? PolarisPort : NinaInstance.DefaultPort;

    public static string KindName(StationKind kind) => kind == StationKind.Polaris ? "Polaris" : "NINA";

    public string KindLabel => KindName(Kind);

    /// <summary>The station as the engine sees it: its type and name (#340).</summary>
    public StationInfo Info => new(Kind == StationKind.Polaris ? StationType.Polaris : StationType.Nina, Name);

    public NinaInstance ToNina() => new(Name, Host, Port, ApiVersion, User);

    public PolarisInstance ToPolaris() => new(Name, Host, Port);

    /// <summary>The pinned fingerprint without separators, upper case; null when none is pinned.</summary>
    public string? PinnedFingerprint => CertificateSha256 is { Length: > 0 } pin ? pin.Replace(":", "").Replace(" ", "").ToUpperInvariant() : null;

    /// <summary>The first problem with the fields, in plain words, or null when they are usable.</summary>
    public string? Problem()
    {
        if (Kind == StationKind.Nina)
            return ToNina().Problem();
        if (ToPolaris().Problem() is { } problem)
            return problem;
        return PinnedFingerprint is { } pin && (pin.Length != 64 || !pin.All(Uri.IsHexDigit))
            ? "The certificate fingerprint must be 64 hexadecimal digits (SHA-256)."
            : null;
    }
}

/// <summary>What the last check of the active station found, for either type. Reason is plain text when it was not reached.</summary>
public sealed record StationStatus(bool Connected, DateTime CheckedUtc, string? Reason, NinaStatus? Nina = null, PolarisStatus? Polaris = null)
{
    public static StationStatus Failed(string reason, DateTime nowUtc) => new(false, nowUtc, reason);

    public static StationStatus Of(NinaStatus status) => new(status.Connected, status.CheckedUtc, status.Reason, status);

    public static StationStatus Of(PolarisStatus status) => new(status.Connected, status.CheckedUtc, status.Reason, null, status);

    /// <summary>The shared status vocabulary (state plus reason), the same for either type and for the Frame status chip (#333).</summary>
    public StatusReport Report =>
        Polaris is { } polaris ? polaris.Report
        : Connected ? StatusReport.Ok()
        : StatusReport.Failed(Reason ?? "not connected");
}

/// <summary>The stations the owner added, which one is active, and whether the connection is switched on.</summary>
public sealed record StationSettings(IReadOnlyList<Station> Stations, string? Active, bool Enabled)
{
    public static readonly StationSettings None = new(Array.Empty<Station>(), null, false);

    public Station? ActiveStation => Stations.FirstOrDefault(i => i.Name == Active) ?? Stations.FirstOrDefault();
}

/// <summary>
/// The station list in <c>stations.json</c> under the user's local application data, never in the data folder: the data repo holds
/// metadata only. The file holds no password; passwords live in the <see cref="ICredentialStore"/> (<c>Asterly NINA &lt;name&gt;</c>,
/// <c>Asterly Polaris &lt;name&gt;</c>). Nothing is called until a station exists and the connection is switched on.
/// An older <c>nina-instances.json</c> is read once, when there is no <c>stations.json</c> yet, and its instances become NINA stations.
/// </summary>
public static class StationsFile
{
    public const string FileName = "stations.json";
    public const string LegacyFileName = "nina-instances.json";

    public static string DefaultFolder() =>
        AppFolders.LocalData();

    public static string CredentialKey(Station station) => CredentialKeys.Of(Station.KindName(station.Kind), station.Name);

    /// <summary>NINA on the same PC, ready from the first start; switched off, so nothing is asked until the owner turns it on (#95).</summary>
    public static readonly StationSettings FirstStart = new(
        new[] { new Station(StationKind.Nina, "This PC", "localhost", NinaInstance.DefaultPort) }, "This PC", false);

    /// <summary>The saved stations; without a file (a first start), <see cref="FirstStart"/>. A file the owner emptied stays empty.</summary>
    public static StationSettings Load(string folder)
    {
        var path = Path.Combine(folder, FileName);
        if (File.Exists(path))
            return Read(path);

        var legacy = Path.Combine(folder, LegacyFileName);
        if (!File.Exists(legacy))
            return FirstStart;

        var migrated = Read(legacy);
        if (migrated.Stations.Count > 0)
            Save(folder, migrated);   // the migration happens once; the old file stays where it is and is no longer read
        return migrated;
    }

    private static StationSettings Read(string path)
    {
        try
        {
            var root = JsonNode.Parse(File.ReadAllText(path));
            var stations = ((root?["stations"] ?? root?["instances"]) as JsonArray ?? new JsonArray())
                .OfType<JsonObject>()
                .Select(o =>
                {
                    var kind = string.Equals(o["type"]?.GetValue<string>(), "polaris", StringComparison.OrdinalIgnoreCase) ? StationKind.Polaris : StationKind.Nina;
                    return new Station(
                        kind,
                        o["name"]?.GetValue<string>() ?? "",
                        o["host"]?.GetValue<string>() ?? "",
                        o["port"]?.GetValue<int>() ?? Station.DefaultPort(kind),
                        o["apiVersion"]?.GetValue<string>() ?? "v2",
                        o["user"]?.GetValue<string>() is { Length: > 0 } user ? user : null,
                        o["certSha256"]?.GetValue<string>() is { Length: > 0 } pin ? pin : null);
                })
                .Where(i => i.Problem() is null)
                .GroupBy(i => i.Name).Select(g => g.First())
                .ToList();
            return new StationSettings(stations, root?["active"]?.GetValue<string>(), root?["enabled"]?.GetValue<bool>() ?? false);
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or UnauthorizedAccessException or FormatException)
        {
            return StationSettings.None;
        }
    }

    public static void Save(string folder, StationSettings settings)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var root = new JsonObject
            {
                ["enabled"] = settings.Enabled,
                ["active"] = settings.Active,
                ["stations"] = new JsonArray(settings.Stations.Select(i =>
                {
                    var o = new JsonObject
                    {
                        ["type"] = i.Kind == StationKind.Polaris ? "polaris" : "nina", ["name"] = i.Name, ["host"] = i.Host, ["port"] = i.Port,
                    };
                    if (i.Kind == StationKind.Nina)
                    {
                        o["apiVersion"] = i.ApiVersion;
                        if (i.User is { Length: > 0 })
                            o["user"] = i.User;
                    }
                    else if (i.PinnedFingerprint is { } pin)
                        o["certSha256"] = pin;
                    return (JsonNode?)o;
                }).ToArray()),
            };
            File.WriteAllText(Path.Combine(folder, FileName), root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A setting that cannot be saved is lost on exit; it must not stop the planner.
        }
    }
}

/// <summary>The real calls to a station, for the app: a check that asks only what that type's allowed routes permit.</summary>
public static class StationClients
{
    /// <summary>Checks a station: NINA with its read-only routes, Polaris with login, read the loaded document, logout.</summary>
    public static async Task<StationStatus> CheckAsync(Station station, string? password, DateTime nowUtc, HttpClient ninaHttp, CancellationToken cancellationToken)
    {
        if (station.Kind == StationKind.Nina)
            return StationStatus.Of(await new NinaApiClient(ninaHttp).CheckAsync(station.ToNina(), password, nowUtc, cancellationToken));

        if (string.IsNullOrEmpty(password))
            return StationStatus.Failed(PolarisMessages.NoPassword, nowUtc);
        var (http, seen) = PolarisApiClient.CreateHttp(station.PinnedFingerprint, trustAny: false);
        using (http)
            return StationStatus.Of(await new PolarisApiClient(http).ReadAsync(station.ToPolaris(), password, nowUtc, seen, station.PinnedFingerprint, cancellationToken));
    }
}
