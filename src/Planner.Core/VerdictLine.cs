using System.Globalization;
using Planner.Engine;

namespace Planner.Core;

/// <summary>
/// The one line at the top of Conditions: the rating of the planned night, how long it is clear, which modes the Moon allows,
/// any warning and the best target. It only words what the engine already decided, in the same terms as the week strip.
/// </summary>
/// <summary>The headline of Today: a large word, the sentence after it and, when something is missing, a quiet note.</summary>
public sealed record Headline(string Word, string Sentence, string? Note);

/// <summary>The words for a forecast that is too old to rate a night (#485), the same on every page.</summary>
public static class OldForecast
{
    public const string Word = "Old forecast";

    /// <summary>"the forecast was issued Fri 25 Dec 16:00, 72 h ago; over 12 h it does not rate a night".</summary>
    public static string Text(PlanResult result)
    {
        var issued = result.Forecast!.Snapshot!.IssuedAtUtc!.Value;
        return $"the forecast was issued {new LocalTime(result.Site.TimeZone).Issued(issued, result.Now)}, {Age(result)} ago; "
            + $"over {result.Limits.ForecastUsableHours.ToString("0.#", CultureInfo.InvariantCulture)} h it does not rate a night";
    }

    /// <summary>"72 h", whole hours.</summary>
    public static string Age(PlanResult result) =>
        Math.Floor((result.Now.UtcDateTime - result.Forecast!.Snapshot!.IssuedAtUtc!.Value).TotalHours).ToString("0", CultureInfo.InvariantCulture) + " h";

    internal static string Sentence(PlanResult result) => Text(result) is var text ? char.ToUpperInvariant(text[0]) + text[1..] + "." : "";
}

public static class VerdictLine
{
    /// <summary>
    /// The headline of Today without warnings or targets (they have their own places). A rated night leads with its rating; a night
    /// without a forecast leads with its dark hours and says in a note that there is no forecast, so a missing forecast is not a
    /// loud headline.
    /// </summary>
    public static Headline Headline(PlanResult result, WeekNightRow night)
    {
        var local = new LocalTime(result.Site.TimeZone);
        if (result.Plan.Night.DuskUtc is null)
            return new Headline("No dark", "The Sun stays above -12°.", null);

        var modes = Modes(result, night) + ".";

        if (night.Rating is null)
            return new Headline(night.DarkText, modes, night.OldForecast ? OldForecast.Sentence(result) : "No forecast: the astronomy only.");

        var verdict = result.Plan.Conditions.Verdict!;
        var stretch = verdict.LongestClearStartUtc is { } from && verdict.LongestClearEndUtc is { } to
            ? $", {local.Clock(from)} to {local.Clock(to)}"
            : "";
        return new Headline(night.Rating, $"{night.ClearText}{stretch}. {modes}", null);
    }

    /// <summary>
    /// What the Moon allows, by the same per-target rule as the filter segments (#76): while it is up and lit enough, broadband
    /// needs a target far enough from it; otherwise both modes are open to every target.
    /// </summary>
    private static string Modes(PlanResult result, WeekNightRow night)
    {
        // A night whose astronomical dark is missing or too short (#243): broadband has no hours whatever the Moon does.
        if (result.Plan.Night.NarrowbandOnly)
            return "Narrowband only: no usable astronomical dark tonight, the nautical dark (Sun below -12°) is used";
        if (!night.MoonLimitsBroadband)
            return "Narrowband and broadband possible";

        var number = CultureInfo.InvariantCulture;
        // Tonight's Moon avoidance angle (#250), the one the engine blocked broadband with.
        var separation = (result.Plan.Night.Moon.AvoidanceDeg ?? result.Limits.MoonAvoidanceAtFullDeg).ToString("0", number);
        var lit = night.MoonIlluminationPercent.ToString("0", number);
        return night.MoonFreeHours > 0.05
            ? $"Broadband only for targets more than {separation}° from the Moon while it is up ({lit}% lit, Moon-free {night.MoonFreeHours.ToString("0.0", number)} h)"
            : $"Broadband only for targets more than {separation}° from the Moon ({lit}% lit)";
    }

    public static string For(PlanResult result, WeekNightRow night, PickRow? best)
    {
        var (word, sentence) = Parts(result, night, best);
        return $"{word}: {sentence}";
    }

    /// <summary>The line split into its headline word (the rating) and the sentence after it, for a layout that sets them apart.</summary>
    public static (string Word, string Sentence) Parts(PlanResult result, WeekNightRow night, PickRow? best, bool includeWarnings = true)
    {
        var number = CultureInfo.InvariantCulture;
        var local = new LocalTime(result.Site.TimeZone);
        var summary = result.Plan.Night;
        if (summary.DuskUtc is null)
            return ("No dark", "the Sun stays above -12°.");

        var parts = new List<string>();
        string word;
        var modes = Modes(result, night);

        if (night.Rating is null)
        {
            word = night.OldForecast ? OldForecast.Word : "No forecast";
            parts.Add($"{(night.OldForecast ? OldForecast.Text(result) : "the astronomy only")}. {night.DarkText}, {char.ToLowerInvariant(modes[0])}{modes[1..]}.");
        }
        else
        {
            var verdict = result.Plan.Conditions.Verdict!;
            var stretch = verdict.LongestClearStartUtc is { } from && verdict.LongestClearEndUtc is { } to
                ? $", {local.Clock(from)} to {local.Clock(to)}"
                : "";
            word = night.Rating;
            parts.Add($"{night.ClearText}{stretch}. {modes}.");
        }

        foreach (var warning in includeWarnings ? result.Plan.Conditions.Warnings : Array.Empty<WeatherWarning>())
            parts.Add($"Warning: {warning.Message}, from {local.DateTime(warning.FirstHourUtc)}.");

        if (best is not null)
            parts.Add($"Best target: {$"{best.Id} {best.Name}".TrimEnd()} ({best.Hours} usable).");

        return (word, string.Join(" ", parts));
    }
}
