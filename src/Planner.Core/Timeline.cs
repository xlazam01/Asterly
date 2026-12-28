using System.Globalization;
using Planner.Engine;

namespace Planner.Core;

public enum BandKind { Usable, MoonBlocked }

/// <summary>A stretch of the Night, as fractions (0 to 1) from dusk to dawn.</summary>
public sealed record TimelineBand(BandKind Kind, double From, double To, string Text);

/// <summary>A twilight stage at either end of the chart axis (sunset to sunrise), as fractions (0 to 1) of that axis.</summary>
public sealed record TwilightBand(string Name, double From, double To);

/// <summary>A moment in the Night, as a fraction from dusk to dawn.</summary>
public sealed record TimelineMark(double At, string Text);

/// <summary>A tick on the time axis: every local hour, with a label (the hour) on every third one.</summary>
public sealed record AxisTick(double At, string? Label);

/// <summary>The highest point of the target in the chart: where it is, how high, and on which side of the zenith (south or north).</summary>
public sealed record ChartTransit(double At, double AltitudeDeg, string Side)
{
    public string Label => $"{AltitudeDeg.ToString("0", CultureInfo.InvariantCulture)}° Transit {Side}";
}

public sealed record ChartPoint(double X, double Y);

/// <summary>
/// Altitude against time for one pick: x is the fraction of the Night, y is degrees above the horizon. Azimuth holds the same
/// x with y as the target's compass bearing in degrees (0 north, 90 east, 180 south, 270 west).
/// </summary>
public sealed record PickChart(
    IReadOnlyList<ChartPoint> Target,
    IReadOnlyList<ChartPoint> Limit,
    IReadOnlyList<ChartPoint> Moon,
    string LimitLabel,
    string MoonLabel,
    string HorizonLabel,
    IReadOnlyList<ChartPoint> Azimuth,
    ChartTransit? Transit = null,
    string? TargetLabel = null,
    IReadOnlyList<ChartPoint>? Horizon = null);

/// <summary>
/// The Night for one pick as shapes a view can draw (a strip, and in Pro a chart) plus the same facts in words, so the
/// picture is never the only carrier of the meaning.
/// </summary>
public sealed record PickTimeline(
    string StartLabel,
    string EndLabel,
    IReadOnlyList<TimelineBand> Bands,
    IReadOnlyList<TimelineMark> Marks,
    string Caption,
    PickChart Chart,
    IReadOnlyList<TwilightBand> Twilight,
    IReadOnlyList<AxisTick>? Ticks = null)
{
    /// <summary>The target at its highest point inside the axis; null when it only rises or only falls over the Night.</summary>
    public static ChartTransit? TransitOf(IReadOnlyList<ChartPoint> target, IReadOnlyList<ChartPoint> azimuth)
    {
        if (target.Count < 3 || azimuth.Count != target.Count)
            return null;

        var peak = Enumerable.Range(0, target.Count).MaxBy(i => target[i].Y);
        if (peak == 0 || peak == target.Count - 1 || target[peak].Y <= 0)
            return null;

        var bearing = (azimuth[peak].Y % 360 + 360) % 360;
        return new ChartTransit(target[peak].X, target[peak].Y, bearing is > 90 and < 270 ? "south" : "north");
    }

    /// <summary>
    /// The axis runs from sunset to sunrise when the Night carries twilight times, else over the sky samples. The chart draws one
    /// limit line (#252): the limit in effect, with <paramref name="floorDeg"/> given when a Horizon applies and is raised to it.
    /// </summary>
    public static PickTimeline? For(Pick pick, LocalTime local, string limitLabel, string moonLabel, NightSummary? night = null, DateTime? nowUtc = null, double? floorDeg = null, Horizon? horizon = null)
    {
        if (pick.Sky is not { } sky || sky.TimesUtc.Count < 2)
            return null;

        var start = sky.TimesUtc[0];
        var end = sky.TimesUtc[^1];
        var span = (end - start).TotalMinutes;
        double At(DateTime utc) => Math.Clamp((utc - start).TotalMinutes / span, 0.0, 1.0);
        string Range(UsableWindow w) => $"{local.Clock(w.StartUtc)}-{local.Clock(w.EndUtc)}";

        var bands = pick.Windows
            .Select(w => new TimelineBand(BandKind.Usable, At(w.StartUtc), At(w.EndUtc), "Usable " + Range(w)))
            .Concat(sky.MoonBlocked.Select(w => new TimelineBand(BandKind.MoonBlocked, At(w.StartUtc), At(w.EndUtc), "Moon blocks " + Range(w))))
            .ToList();

        var marks = new List<TimelineMark>();
        var caption = new List<string>
        {
            night is { DuskUtc: { } dusk, DawnUtc: { } dawn } ? $"Dark {local.Clock(dusk)}-{local.Clock(dawn)}." : $"Night {local.Clock(start)}-{local.Clock(end)}.",
            pick.Windows.Count == 0 ? "Usable none." : "Usable " + string.Join(", ", pick.Windows.Select(Range)) + ".",
        };
        if (pick.MeridianCrossingUtc is { } crossing)
        {
            marks.Add(new TimelineMark(At(crossing), $"Flip {local.Clock(crossing)}"));      // named on the chart as the flip (#261)
            caption.Add($"Meridian {local.Clock(crossing)}.");
        }

        if (nowUtc is { } now && now > start && now < end)
            marks.Add(new TimelineMark(At(now), "Now"));

        if (sky.MoonBlocked.Count > 0)
            caption.Add("Moon blocks " + string.Join(", ", sky.MoonBlocked.Select(Range)) + " (broadband).");

        List<ChartPoint> Series(IReadOnlyList<double> values) =>
            sky.TimesUtc.Select((t, i) => new ChartPoint(At(t), values[i])).ToList();

        return new PickTimeline(
            local.Clock(start),
            local.Clock(end),
            bands,
            marks,
            string.Join(" ", caption),
            new PickChart(
                Series(sky.TargetAltitudeDeg), Series(sky.LimitDeg), Series(sky.MoonAltitudeDeg), limitLabel, moonLabel,
                floorDeg is { } floor ? $"Horizon, at least {floor.ToString("0", CultureInfo.InvariantCulture)}°" : $"Minimum {limitLabel}",
                Series(sky.TargetAzimuthDeg),
                TransitOf(Series(sky.TargetAltitudeDeg), Series(sky.TargetAzimuthDeg)),
                pick.Target.Id,
                // The real horizon in the target's direction (0° without a horizon file); the limit stays the dotted line above it.
                Series(sky.TargetAzimuthDeg.Select(a => horizon?.AltitudeAt(a) ?? 0.0).ToList())),
            night is null ? Array.Empty<TwilightBand>() : TwilightBands(night, At),
            local.WholeHours(start, end).Select(h => new AxisTick(At(h.Utc), h.Hour % 3 == 0 ? local.HourLabel(h.Utc) : null)).ToList());
    }

    /// <summary>
    /// The twilight stages around the astronomical night, placed by <paramref name="at"/>; none without a night. The astronomical
    /// twilight runs from nautical dusk to astronomical dusk and back; without an astronomical dark it fills the nautical dark (#243).
    /// </summary>
    public static IReadOnlyList<TwilightBand> TwilightBands(NightSummary night, Func<DateTime, double> at)
    {
        if (night is not { Twilight: { } t, DuskUtc: { } dusk, DawnUtc: { } dawn })
            return Array.Empty<TwilightBand>();

        var astronomical = night is { AstronomicalDuskUtc: { } astroDusk, AstronomicalDawnUtc: { } astroDawn }
            ? new[] { new TwilightBand("Astronomical twilight", at(dusk), at(astroDusk)), new TwilightBand("Astronomical twilight", at(astroDawn), at(dawn)) }
            : new[] { new TwilightBand("Astronomical twilight", at(dusk), at(dawn)) };
        return new[]
            {
                new TwilightBand("Civil twilight", at(t.SunsetUtc), at(t.CivilDuskUtc)),
                new TwilightBand("Nautical twilight", at(t.CivilDuskUtc), at(t.NauticalDuskUtc)),
            }
            .Concat(astronomical)
            .Concat(new[]
            {
                new TwilightBand("Nautical twilight", at(t.NauticalDawnUtc), at(t.CivilDawnUtc)),
                new TwilightBand("Civil twilight", at(t.CivilDawnUtc), at(t.SunriseUtc)),
            })
            .ToList();
    }
}

/// <summary>The extra lines Pro shows for a pick. They explain the Score; they never change it or the order.</summary>
public static class ProText
{
    public static List<string> Lines(Pick pick, LocalTime local, Thresholds? thresholds = null)
    {
        var lines = new List<string>();
        var number = CultureInfo.InvariantCulture;
        var limits = thresholds ?? Thresholds.Default;

        if (pick.Breakdown is { } score)
        {
            var mosaic = pick.Framing is { Hint: FramingHint.MosaicAvailable };
            var framing = score.FramingPart is { } part
                ? $"framing {PickText.Percent(part)}%" + (mosaic ? $" (a mosaic counts {PickText.Percent(limits.MosaicFramingFactor)}% of the fit)" : "")
                : "no framing (no Rig)";
            lines.Add(
                $"Score inputs: hours {PickText.Percent(score.HoursPart)}% ({pick.UsableHours.ToString("0.0", number)} h, "
                + $"{PickText.Percent(ScoreRules.HoursPartAtSaturation)}% at {limits.SaturationHours.ToString("0", number)} h, "
                + $"full at {limits.FullHours.ToString("0", number)} h), {framing}, "
                + $"progress +{ScoreSignal.Tenths(score.ProgressBoost)}, favourite +{ScoreSignal.Tenths(score.FavouritePoints)}, "
                + $"recent project +{ScoreSignal.Tenths(score.RecentPoints)}, score {ScoreSignal.Tenths(score.Total)} of 10");
        }

        if (pick.Target.Kind == TargetKind.Moon)
            lines.Add("Moon: this is the Moon");
        else if (pick.Mode == ImagingMode.Narrowband && !pick.Both)
            lines.Add("Moon: not a factor (narrowband)");
        else if (pick.Both && pick.MoonCostHours < 0.05)
            lines.Add("Moon: no usable time lost; narrowband covers the time it blocks broadband");   // as the segments show (#89)
        else if (pick.MoonCostHours >= 0.05)
            lines.Add($"Moon: costs {pick.MoonCostHours.ToString("0.0", number)} h of usable time");
        else
            lines.Add("Moon: no usable time lost");

        if (pick.MeanAltitudeDeg is { } meanAltitude)
            lines.Add($"Mean altitude: {meanAltitude.ToString("0", number)} degrees while usable");
        if (pick.UrgencyHours is { } urgency)
            lines.Add($"Urgency: {(urgency >= 0 ? "loses" : "gains")} {Math.Abs(urgency).ToString("0.0", number)} h of usable time over the next 30 nights");

        if (pick.Sky is { } sky && sky.TargetAltitudeDeg.Count > 0)
        {
            // The profile is thinned to ten-minute samples, so its highest sample can sit minutes off the meridian; a target that
            // culminates in the night peaks at its crossing, and the line says that time (#130).
            var peak = Enumerable.Range(0, sky.TargetAltitudeDeg.Count).MaxBy(i => sky.TargetAltitudeDeg[i]);
            var at = pick.MeridianCrossingUtc is { } crossing && Math.Abs((crossing - sky.TimesUtc[peak]).TotalMinutes) <= 15
                ? $"{local.Clock(crossing)}, on the meridian"
                : local.Clock(sky.TimesUtc[peak]);
            lines.Add($"Peak altitude: {sky.TargetAltitudeDeg[peak].ToString("0", number)} degrees at {at}");
        }

        lines.Add(
            "Sources: Score computed, Usable windows computed, field of view computed from the Rig (files), "
            + "target size files (OpenNGC catalogue)");

        return lines;
    }
}
