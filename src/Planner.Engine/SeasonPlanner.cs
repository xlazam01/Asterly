using CosineKitty;

namespace Planner.Engine;

/// <summary>One night of a Season: its hours of astronomical darkness and the part of them the Moon cannot spoil. No astronomical night gives zeros.</summary>
public sealed record SeasonNight(DateOnly LocalDate, double DarkHours, double MoonFreeHours);

/// <summary>A target's usable hours on each night of the Season, in the order of its nights, and the windows they come from (#143).</summary>
public sealed record SeasonRow(string TargetId, ImagingMode Mode, IReadOnlyList<double> UsableHours, IReadOnlyList<IReadOnlyList<UsableWindow>> Windows);

public sealed record Season(IReadOnlyList<SeasonNight> Nights, IReadOnlyList<SeasonRow> Rows);

/// <summary>
/// The year ahead for a few targets (#111, ADR 0006): their usable hours on each night by the astronomy alone (no forecast that far),
/// with the same rules as a night's plan: the minimum altitude or the Horizon in effect that night, the Moon for broadband, a
/// Project's mode, and the minimum window. The sky is sampled every five minutes, so a year of nights stays quick; it is meant for
/// projects and favourites, not the whole catalogue.
/// </summary>
public static class SeasonPlanner
{
    public static readonly TimeSpan Step = TimeSpan.FromMinutes(5);

    private const double AstronomicalTwilightDeg = -18.0;

    public static Season Plan(
        Site site, IReadOnlyList<Night> nights, IReadOnlyList<Target> targets, IReadOnlyList<Project>? projects = null, Thresholds? thresholds = null)
    {
        var rules = thresholds ?? Thresholds.Default;
        var observer = new Observer(site.LatitudeDeg, site.LongitudeDeg, site.ElevationM);
        var modes = targets.Select(t => NightPlanner.WithProjectMode(t, NightPlanner.ProjectFor(t, projects ?? Array.Empty<Project>()))).ToList();
        var hours = modes.Select(_ => new double[nights.Count]).ToList();
        var windows = modes.Select(_ => Enumerable.Repeat<IReadOnlyList<UsableWindow>>(Array.Empty<UsableWindow>(), nights.Count).ToArray()).ToList();
        var seasonNights = new List<SeasonNight>(nights.Count);

        for (var n = 0; n < nights.Count; n++)
        {
            var night = nights[n];
            var dusk = Astronomy.SearchAltitude(Body.Sun, observer, Direction.Set, new AstroTime(night.SearchStartUtc), 1.0, AstronomicalTwilightDeg);
            var dawn = dusk is null ? null : NightPlanner.DawnAfter(observer, dusk);
            if (dusk is null || dawn is null)
            {
                seasonNights.Add(new SeasonNight(night.LocalDate, 0.0, 0.0));
                continue;
            }

            var sky = new NightSky(site, dusk.ToUtcDateTime(), dawn.ToUtcDateTime(), Step, site.HorizonFor(night.LocalDate));
            seasonNights.Add(new SeasonNight(night.LocalDate, (dawn.ToUtcDateTime() - dusk.ToUtcDateTime()).TotalHours, sky.MoonFreeHours(rules)));

            var limit = UsableLimit.For(site, night.LocalDate, rules);
            for (var i = 0; i < modes.Count; i++)
            {
                var target = modes[i];
                var moonBlocks = target.Mode == ImagingMode.Broadband && target.Kind == TargetKind.Fixed;
                var track = sky.Track(target, withAzimuth: !limit.IsFlat, withMoonBlocking: moonBlocks, rules);
                var limits = limit.Along(track.Altitudes.Length, track.AzimuthsDeg);

                var raw = UsableWindows.Find(sky.TimesUtc, track.Altitudes, limits);
                if (moonBlocks && track.MoonBlocked is { } mask)
                    raw = UsableWindows.Subtract(raw, UsableWindows.Runs(sky.TimesUtc, mask));
                windows[i][n] = UsableWindows.KeepLong(raw, rules.MinimumWindow);
                hours[i][n] = NightPlanner.HoursOf(windows[i][n]);
            }
        }

        return new Season(seasonNights, modes.Select((t, i) => new SeasonRow(t.Id, t.Mode, hours[i], windows[i])).ToList());
    }
}
