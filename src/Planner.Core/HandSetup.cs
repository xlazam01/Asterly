using System.Globalization;
using Planner.Engine;

namespace Planner.Core;

/// <summary>One value of the target and what it is, "RA (J2000)" and "00h 42m 44.3s".</summary>
public sealed record TargetValue(string Name, string Value);

/// <summary>
/// The target for setting up by hand (#486), for a program or a smart telescope Asterly writes no file for: the position, camera angle
/// and times are the ones the export writes.
/// </summary>
public static class HandSetup
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static IReadOnlyList<TargetValue> Values(PlanResult result, Pick pick, bool withTimes)
    {
        var values = new List<TargetValue>();
        // The Moon moves half a degree an hour, so it has no position to type in.
        if (pick.Target.Kind != TargetKind.Moon)
        {
            var (ra, dec) = FrameAim.Centre(pick);
            values.Add(new("RA (J2000)", Ra(ra)));
            values.Add(new("Dec (J2000)", Dec(dec)));
            // A smart telescope's camera cannot be turned to an angle.
            if (result.Rig?.Device is null)
                values.Add(new("Camera angle", FrameAim.CameraAngleDeg(pick).ToString("0.#", Invariant) + "\u00b0"));
        }

        if (withTimes && Times(result, pick) is { Length: > 0 } times)
            values.Add(new("Times", times));
        return values;
    }

    /// <summary>The same as text to paste: the target and the night, then a line for each value.</summary>
    public static string Text(PlanResult result, Pick pick) => string.Join(Environment.NewLine,
        Values(result, pick, withTimes: true).Select(v => $"{v.Name}: {v.Value}")
            .Prepend($"{pick.Target.Name ?? pick.Target.Id}, night of {LocalTime.Date(result.Plan.Night.Night.LocalDate)}, {result.Site.Name}"));

    private static string Times(PlanResult result, Pick pick)
    {
        var local = new LocalTime(result.Site.TimeZone);
        var oneFilter = result.Rig is { Filters.Count: 1 };
        return string.Join(", ", ExportSegments.For(pick, result.Site, result.Rig).Select(s =>
            (oneFilter ? "" : (s.FilterName ?? FilterRoles.DisplayName(s.Role)) + " ") + $"{local.Clock(s.StartUtc)}\u2013{local.Clock(s.EndUtc)}"));
    }

    /// <summary>"00h 42m 44.3s"; rounded as a whole, so there is never a 60 in it.</summary>
    public static string Ra(double hours)
    {
        var tenths = (long)Math.Round(hours * 36000.0, MidpointRounding.AwayFromZero) % 864000;
        return string.Create(Invariant, $"{tenths / 36000:00}h {tenths / 600 % 60:00}m {tenths % 600 / 10.0:00.0}s");
    }

    /// <summary>"+41° 16' 09"", with the plain quote marks other programs read.</summary>
    public static string Dec(double degrees)
    {
        var seconds = (long)Math.Round(Math.Abs(degrees) * 3600.0, MidpointRounding.AwayFromZero);
        return string.Create(Invariant, $"{(degrees < 0 && seconds > 0 ? '-' : '+')}{seconds / 3600:00}\u00b0 {seconds / 60 % 60:00}' {seconds % 60:00}\"");
    }
}
