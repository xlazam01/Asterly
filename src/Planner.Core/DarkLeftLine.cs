using System.Globalization;
using Planner.Engine;

namespace Planner.Core;

/// <summary>The status bar's dark time left (#142): a short text, the part of the dark still to come for its bar, and a tooltip.</summary>
public sealed record DarkLeftStatus(string Text, double Fill, string Tip);

/// <summary>
/// Words the engine's <see cref="DarkTimeLeft"/> in the Site's local time: "Dark from 19:47" before dusk (with the date when dusk is
/// not today), "Dark left 7 h 21 min, to 05:47" in the dark, "Dark over at 05:47" after dawn.
/// </summary>
public static class DarkLeftLine
{
    public static DarkLeftStatus For(DarkTimeLeft dark, string timeZoneId, DateTime nowUtc)
    {
        var source = dark.Source.ToString();
        if (dark is not { StartsUtc: { } dusk, EndsUtc: { } dawn })
            return new DarkLeftStatus("No dark", 0.0, $"The Sun stays above -12° this night. {source}.");

        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        string Clock(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc, zone).ToString("HH:mm", CultureInfo.InvariantCulture);
        var tip = $"Dark {Clock(dusk)} to {Clock(dawn)} ({Duration(dawn - dusk)}), Sun below -12°; broadband needs -18°. {source}.";

        var text = dark.Phase switch
        {
            DarkPhase.Before when TimeZoneInfo.ConvertTimeFromUtc(dusk, zone).Date != TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone).Date =>
                $"Dark from {TimeZoneInfo.ConvertTimeFromUtc(dusk, zone).ToString("ddd d MMM", CultureInfo.InvariantCulture)} {Clock(dusk)}",
            DarkPhase.Before => $"Dark from {Clock(dusk)}",
            DarkPhase.During => $"Dark left {Duration(dark.Left)}, to {Clock(dawn)}",
            _ => $"Dark over at {Clock(dawn)}",
        };
        return new DarkLeftStatus(text, dark.FractionLeft, tip);
    }

    private static string Duration(TimeSpan span) =>
        span.TotalMinutes < 60 ? $"{Math.Floor(span.TotalMinutes):0} min"
        : span.Minutes == 0 ? $"{(int)span.TotalHours} h"
        : $"{(int)span.TotalHours} h {span.Minutes} min";
}
