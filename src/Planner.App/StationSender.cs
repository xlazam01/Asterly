using Planner.Export.Nina;
using Planner.Export.Polaris;

namespace Planner.App;

/// <summary>What a station holds now, read before Send asks the owner: whether its sequencer is idle and what an upload would replace.</summary>
public sealed record SendInspection(bool Reached, bool Idle, string State, IReadOnlyList<string> Replaces, string? Reason);

/// <summary>What the station said to an upload: loaded or not, its own validation messages (Polaris), and why not.</summary>
public sealed record SendOutcome(bool Loaded, IReadOnlyList<string> Validation, string? Reason);

/// <summary>The two calls Send makes to a station (STN-005). Tests replace it with a fake; <see cref="StationSender"/> is the real one.</summary>
public interface IStationSender
{
    /// <summary>Reads the station: reads only, nothing changes on it.</summary>
    Task<SendInspection> InspectAsync(Station station, string? password, CancellationToken cancellationToken);

    /// <summary>Loads the sequence into the station. It replaces the loaded one and never starts it.</summary>
    Task<SendOutcome> SendAsync(Station station, string? password, string sequenceJson, CancellationToken cancellationToken);
}

public sealed class StationSender(HttpClient ninaHttp) : IStationSender
{
    public async Task<SendInspection> InspectAsync(Station station, string? password, CancellationToken cancellationToken)
    {
        if (station.Kind == StationKind.Nina)
        {
            var info = await new NinaApiClient(ninaHttp).ReadSequenceAsync(station.ToNina(), password, cancellationToken);
            if (!info.Reached)
                return new SendInspection(false, false, "unknown", Array.Empty<string>(), info.Reason);

            var replaces = info.Targets.Count > 0 ? info.Targets.Select(t => $"target {t}").ToList() : new List<string> { "an empty sequence" };
            return new SendInspection(true, info.Running == false, info.Running switch { true => "Running", false => "Idle", _ => "unknown" }, replaces, null);
        }

        if (string.IsNullOrEmpty(password))
            return new SendInspection(false, false, "unknown", Array.Empty<string>(), PolarisMessages.NoPassword);
        var (http, seen) = PolarisApiClient.CreateHttp(station.PinnedFingerprint, trustAny: false);
        using (http)
        {
            var status = await new PolarisApiClient(http).ReadAsync(station.ToPolaris(), password, DateTime.UtcNow, seen, station.PinnedFingerprint, cancellationToken);
            if (!status.Connected)
                return new SendInspection(false, false, "unknown", Array.Empty<string>(), status.Reason);

            var replaces = new List<string>
            {
                status.Nodes is null or <= 1 ? "an empty sequence" : $"{status.DocumentName ?? "the loaded sequence"} ({status.Nodes} nodes)",
            };
            return new SendInspection(true, status.Idle, status.State ?? "unknown", replaces, null);
        }
    }

    public async Task<SendOutcome> SendAsync(Station station, string? password, string sequenceJson, CancellationToken cancellationToken)
    {
        if (station.Kind == StationKind.Nina)
        {
            var result = await new NinaApiClient(ninaHttp).UploadSequenceAsync(station.ToNina(), password, sequenceJson, cancellationToken);
            return new SendOutcome(result.Loaded, Array.Empty<string>(), result.Reason);
        }

        if (string.IsNullOrEmpty(password))
            return new SendOutcome(false, Array.Empty<string>(), PolarisMessages.NoPassword);
        var (http, seen) = PolarisApiClient.CreateHttp(station.PinnedFingerprint, trustAny: false);
        using (http)
        {
            var loaded = await new PolarisApiClient(http).LoadAsync(station.ToPolaris(), password, sequenceJson, seen, station.PinnedFingerprint, cancellationToken);
            return new SendOutcome(loaded.Loaded, loaded.Validation, loaded.Reason);
        }
    }
}
