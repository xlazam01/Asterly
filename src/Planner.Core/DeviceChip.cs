using System.Globalization;

namespace Planner.Core;

/// <summary>Whether a device answered lately (#379). Reachability only: a switch's on or off is a separate thing beside it.</summary>
public enum DeviceLink
{
    /// <summary>Not asked yet, or the connection is off. No age to show.</summary>
    NotChecked,
    /// <summary>It answered within its check interval.</summary>
    Answering,
    /// <summary>Its last answer is older than its check interval; the next one is late.</summary>
    Stale,
    /// <summary>It did not answer, or refused the login, or its answer is far too old.</summary>
    NoAnswer,
}

/// <summary>
/// The one device chip used everywhere (#379, ADR 0005): a shape (● answering, ▲ stale, ✕ no answer, ○ not asked) and the age of the
/// last answer ("12 s", "4 min"). The shape carries the meaning, never the hue, so it reads the same in night mode.
/// </summary>
public sealed record DeviceChip(DeviceLink Link, TimeSpan? Age = null, string? Note = null)
{
    /// <summary>An answer older than this many check intervals is no answer any more.</summary>
    public const int DeadAfterIntervals = 3;

    public static readonly DeviceChip Unchecked = new(DeviceLink.NotChecked);

    /// <summary>
    /// The chip from the last answer. <paramref name="failed"/> is a refusal or a timeout that came after it: ✕ at once. Otherwise the age
    /// decides: ● within one interval, ▲ up to <see cref="DeadAfterIntervals"/> intervals, ✕ beyond that.
    /// </summary>
    public static DeviceChip Of(DateTime? answeredUtc, bool failed, TimeSpan interval, DateTime nowUtc)
    {
        if (failed)
            return new DeviceChip(DeviceLink.NoAnswer, answeredUtc is { } was ? Clamp(nowUtc - was) : null);
        if (answeredUtc is not { } at)
            return Unchecked;
        var age = Clamp(nowUtc - at);
        var link = age <= interval ? DeviceLink.Answering : age <= interval * DeadAfterIntervals ? DeviceLink.Stale : DeviceLink.NoAnswer;
        return new DeviceChip(link, age);
    }

    /// <summary>A stream that shows new frames now: answering, with the word instead of an age.</summary>
    public static DeviceChip Live() => new(DeviceLink.Answering, null, "live");

    private static TimeSpan Clamp(TimeSpan age) => age < TimeSpan.Zero ? TimeSpan.Zero : age;

    /// <summary>Stale or no answer: the places that show a reason show it only then.</summary>
    public bool IsProblem => Link is DeviceLink.Stale or DeviceLink.NoAnswer;

    public string Glyph => Link switch
    {
        DeviceLink.Answering => "●",   // ●
        DeviceLink.Stale => "▲",       // ▲
        DeviceLink.NoAnswer => "✕",    // ✕
        _ => "○",                      // ○
    };

    /// <summary>The state in words, for a screen reader and for places with room: "answering", "stale", "no answer", "not checked".</summary>
    public string Word => Link switch
    {
        DeviceLink.Answering => "answering",
        DeviceLink.Stale => "stale",
        DeviceLink.NoAnswer => "no answer",
        _ => "not checked",
    };

    /// <summary>"12 s", "4 min", "2 h"; the note ("live") when the chip has one; empty when there is nothing to age.</summary>
    public string AgeText => Note ?? (Age is { } age ? Format(age) : "");

    /// <summary>The shape and the age, "● 12 s", "▲ 4 min", "✕", "○".</summary>
    public string Text => AgeText.Length == 0 ? Glyph : $"{Glyph} {AgeText}";

    /// <summary>The chip said in full for a screen reader: "answering, 12 s ago".</summary>
    public string Spoken => Note is not null ? $"{Word}, {Note}" : Age is { } age ? $"{Word}, {Format(age)} ago" : Word;

    public static string Format(TimeSpan age)
    {
        if (age < TimeSpan.FromMinutes(1))
            return string.Create(CultureInfo.InvariantCulture, $"{(int)age.TotalSeconds} s");
        if (age < TimeSpan.FromHours(1))
            return string.Create(CultureInfo.InvariantCulture, $"{(int)age.TotalMinutes} min");
        if (age < TimeSpan.FromDays(1))
            return string.Create(CultureInfo.InvariantCulture, $"{(int)age.TotalHours} h");
        return string.Create(CultureInfo.InvariantCulture, $"{(int)age.TotalDays} d");
    }
}
