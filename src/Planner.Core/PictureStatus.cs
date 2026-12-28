using Planner.Engine;

namespace Planner.Core;

/// <summary>Where a framing picture came from (#333).</summary>
public enum PictureSource { None, NinaCache, Survey, Saved, LocalHips }

/// <summary>Why a picture is missing or partial (#333).</summary>
public enum PictureFailure { None, Timeout, Refused, NoNetwork, NoCachePlate, Other }

/// <summary>
/// The one status of a framing picture (#333, docs/adr/0005): its source, a traffic-light level with a 0 to 10 score behind it
/// (0 to 4 red, 5 to 7 yellow, 8 to 10 green), the word for the chip, and the detail (reason, server host, time). A grey status has
/// no level and no score: the picture is off or not asked for, which is not a guess. The sources build it, so Basic, Pro and tests
/// read the same value.
/// </summary>
public sealed record PictureStatus(
    PictureSource Source, SignalLevel? Level, int? Score, string Label, PictureFailure Failure = PictureFailure.None,
    string? Reason = null, string? Host = null, DateTimeOffset? Time = null)
{
    /// <summary>True when the chip offers Retry: the fetch failed and asking again may work.</summary>
    public bool CanRetry => Failure is PictureFailure.Timeout or PictureFailure.Refused or PictureFailure.NoNetwork or PictureFailure.Other;

    /// <summary>#334: a download under way; the ten steps of the bar are its progress, not a score, so no "n/10" is shown.</summary>
    public bool InProgress { get; init; }

    /// <summary>The "n/10" beside the bar: only for a score, never for download progress.</summary>
    public bool ShowsScore => Score is not null && !InProgress;

    /// <summary>
    /// #334: Online, a picture being downloaded. With a known size the bar fills one step per tenth received; without one it stays
    /// empty and the word says it. Grey: progress is not a judgement.
    /// </summary>
    public static PictureStatus Downloading(double? fraction = null, string? host = null) =>
        fraction is { } f
            ? new(PictureSource.Survey, null, (int)Math.Floor(Math.Clamp(f, 0, 1) * 10), $"Downloading {Math.Round(Math.Clamp(f, 0, 1) * 100):0} %", Host: host) { InProgress = true }
            : new(PictureSource.Survey, null, null, "Downloading", Host: host) { InProgress = true };

    /// <summary>A download whose size is known, so the bar shows how much has come.</summary>
    public bool KnowsProgress => InProgress && Score is not null;

    /// <summary>
    /// #334: Offline, the chip says only whether the picture is on disk. A found picture keeps its level and score (a part of the field
    /// stays yellow) and its source in the detail.
    /// </summary>
    public static PictureStatus Available(PictureStatus found) =>
        found with { Label = found.Failure == PictureFailure.NoCachePlate ? "Available, part of the field" : "Available" };

    /// <summary>#334: Offline and nothing on disk for this field; no server is asked.</summary>
    public static PictureStatus Missing() =>
        new(PictureSource.None, SignalLevel.Yellow, 5, "Missing", PictureFailure.NoCachePlate,
            "No saved picture or NINA cache plate covers this field. Choose Online to download it.");

    public static PictureStatus NinaCache(DateTimeOffset? time = null) =>
        new(PictureSource.NinaCache, SignalLevel.Green, 10, "NINA cache", Host: "NINA sky map cache (local)", Time: time);

    /// <summary>The offline NINA cache holds only part of the field; the rest of the picture is black.</summary>
    public static PictureStatus NinaCachePartial(double coveredFraction, DateTimeOffset? time = null) =>
        new(PictureSource.NinaCache, SignalLevel.Yellow, 6, "NINA cache, part of the field", PictureFailure.NoCachePlate,
            $"The cache plates cover {Math.Round(coveredFraction * 100):0}% of this field.", "NINA sky map cache (local)", time);

    /// <summary>#326: cut from a HiPS on disk (a region pack or the owner's own copy) that holds the whole field.</summary>
    public static PictureStatus LocalHips(string survey, DateTimeOffset? time = null) =>
        new(PictureSource.LocalHips, SignalLevel.Green, 10, "Local HiPS", Reason: $"{survey}, cut from a HiPS on disk.", Host: "local HiPS", Time: time);

    public static PictureStatus Online(string survey, string host, DateTimeOffset? time = null) =>
        new(PictureSource.Survey, SignalLevel.Green, 10, $"Online: {survey}", Host: host, Time: time);

    /// <summary>A picture kept from an earlier fetch: green for the exact same field, otherwise yellow.</summary>
    public static PictureStatus Saved(bool sameField = true, string? host = null, DateTimeOffset? time = null) =>
        sameField
            ? new(PictureSource.Saved, SignalLevel.Green, 8, "Saved", Host: host, Time: time)
            : new(PictureSource.Saved, SignalLevel.Yellow, 6, "Saved, another field", Reason: "The saved picture was fetched for a different field.", Host: host, Time: time);

    public static PictureStatus OfflineNoPicture() =>
        new(PictureSource.None, SignalLevel.Yellow, 5, "Offline, no picture", PictureFailure.NoCachePlate,
            "Offline is on and no saved picture or NINA cache plate covers this field.");

    public static PictureStatus Failed(PictureFailure failure, string? host = null, DateTimeOffset? time = null, string? detail = null) =>
        new(PictureSource.None, SignalLevel.Red, 2, $"Failed: {FailureWord(failure)}", failure, detail ?? FailureWord(failure), host, time);

    /// <summary>Pictures turned off.</summary>
    public static PictureStatus Off() =>
        new(PictureSource.None, null, null, "Off", Reason: "Survey images are off. Only the target's position is sent when they are on.");

    /// <summary>No picture is asked for, with the reason (no Rig, the Moon, not set up). Grey, as Off.</summary>
    public static PictureStatus Unavailable(string reason) => new(PictureSource.None, null, null, "No picture", Reason: reason);

    public static string FailureWord(PictureFailure failure) => failure switch
    {
        PictureFailure.Timeout => "timeout",
        PictureFailure.Refused => "refused",
        PictureFailure.NoNetwork => "no network",
        PictureFailure.NoCachePlate => "no cache plate",
        _ => "not available",
    };
}
