using CosineKitty;

namespace Planner.Engine;

public static class NightPlanner
{
    private const double AstronomicalTwilightDeg = -18.0;
    private const double SearchDays = 1.0;
    private const double SunriseSetAltitudeDeg = -0.8333;
    private const double CivilTwilightDeg = -6.0;
    private const double NauticalTwilightDeg = -12.0;

    /// <summary>The nautical dawn that ends a Night, found the same way as in <see cref="Plan"/>; null when the Sun stays above -12 degrees.</summary>
    public static DateTime? DawnUtc(Site site, Night night)
    {
        var observer = new Observer(site.LatitudeDeg, site.LongitudeDeg, site.ElevationM);
        return Dark(observer, new AstroTime(night.SearchStartUtc), Thresholds.Default.MinimumWindow)?.Dawn;
    }

    /// <summary>
    /// The dark of a Night (#243, option B): the nautical dark (Sun below -12 degrees), which narrowband and the Moon use whole, and
    /// the astronomical dark inside it (below -18), the only part broadband uses. NarrowbandOnly: the astronomical dark is missing
    /// or shorter than the smallest usable window, so broadband has no hours. Null when the Sun stays above -12.
    /// </summary>
    internal static DarkSpan? Dark(Observer observer, AstroTime start, TimeSpan minimumWindow)
    {
        var dusk = Astronomy.SearchAltitude(Body.Sun, observer, Direction.Set, start, SearchDays, NauticalTwilightDeg);
        var dawn = dusk is null
            ? null
            : Astronomy.SearchAltitude(Body.Sun, observer, Direction.Rise, dusk.AddDays(1.0 / 1440), SearchDays, NauticalTwilightDeg);
        if (dusk is null || dawn is null)
            return null;

        var astroDusk = Astronomy.SearchAltitude(Body.Sun, observer, Direction.Set, start, SearchDays, AstronomicalTwilightDeg);
        var astroDawn = astroDusk is null ? null : DawnAfter(observer, astroDusk);
        var hasAstro = astroDusk is not null && astroDawn is not null && astroDawn.ut < dawn.ut;
        var narrowbandOnly = !hasAstro || (astroDawn!.ut - astroDusk!.ut) * 1440.0 < minimumWindow.TotalMinutes;
        return new DarkSpan(
            dusk.ToUtcDateTime(), dawn.ToUtcDateTime(),
            hasAstro ? astroDusk!.ToUtcDateTime() : null, hasAstro ? astroDawn!.ToUtcDateTime() : null,
            narrowbandOnly);
    }

    internal sealed record DarkSpan(DateTime Dusk, DateTime Dawn, DateTime? AstroDusk, DateTime? AstroDawn, bool NarrowbandOnly)
    {
        /// <summary>The parts of the nautical dark outside the astronomical dark: the whole of it when there is none.</summary>
        public List<UsableWindow> Twilight() => TwilightRuns(Dusk, Dawn, AstroDusk, AstroDawn);
    }

    /// <summary>The stretches of a Night's dark that broadband may not use: nautical dusk to astronomical dusk and back after dawn.</summary>
    internal static List<UsableWindow> TwilightRuns(DateTime dusk, DateTime dawn, DateTime? astroDusk, DateTime? astroDawn)
    {
        if (astroDusk is not { } from || astroDawn is not { } to)
            return new List<UsableWindow> { new(dusk, dawn) };

        var runs = new List<UsableWindow>();
        if (from > dusk)
            runs.Add(new UsableWindow(dusk, from));
        if (dawn > to)
            runs.Add(new UsableWindow(to, dawn));
        return runs;
    }

    /// <summary>
    /// The astronomical dawn after a dusk. The search starts a minute after the dusk: started at the dusk itself, it returns that same
    /// instant on the short nights near midsummer when the Sun only just goes below -18 degrees, which made those nights look dark for no time.
    /// </summary>
    internal static AstroTime? DawnAfter(Observer observer, AstroTime dusk) =>
        Astronomy.SearchAltitude(Body.Sun, observer, Direction.Rise, dusk.AddDays(1.0 / 1440), SearchDays, AstronomicalTwilightDeg);

    public static Plan Plan(
        Site site,
        Night night,
        IReadOnlyList<Target>? candidates = null,
        ConditionsSnapshot? conditions = null,
        Rig? rig = null,
        IReadOnlyList<Project>? projects = null,
        IReadOnlySet<string>? favourites = null,
        Thresholds? thresholds = null)
    {
        var observer = new Observer(site.LatitudeDeg, site.LongitudeDeg, site.ElevationM);
        var start = new AstroTime(night.SearchStartUtc);

        var dark = Dark(observer, start, (thresholds ?? Thresholds.Default).MinimumWindow);

        var hasNight = dark is not null;
        var twilight = hasNight ? Twilight(observer, start, new AstroTime(dark!.Dusk)) : null;
        // The chart axis runs from sunset to sunrise so the twilight on either side of the night can be drawn.
        var horizon = site.HorizonFor(night.LocalDate);
        var chartSky = twilight is { } t ? new NightSky(site, t.SunsetUtc, t.SunriseUtc, horizon: horizon) : null;
        var moon = Moon(observer, start);
        // The Night's Moon avoidance angle (#250), the one Rank's dusk-to-dawn sky uses: taken at the middle of the dark.
        if (dark is not null)
            moon = moon with { AvoidanceDeg = MoonRules.AvoidanceAt(dark.Dusk + (dark.Dawn - dark.Dusk) / 2, thresholds ?? Thresholds.Default) };
        var summary = new NightSummary(
            night,
            dark?.Dusk,
            dark?.Dawn,
            LowestSunAltitude(observer, start),
            moon,
            twilight,
            hasNight ? new NightSky(site, night.SearchStartUtc, night.SearchStartUtc.AddHours(24)).MoonTrack(site.HorizonFor(night.LocalDate)) : null,
            NarrowbandOnly: dark?.NarrowbandOnly ?? false,
            AstronomicalDuskUtc: dark?.AstroDusk,
            AstronomicalDawnUtc: dark?.AstroDawn);

        return new Plan(
            summary,
            hasNight
                ? Rank(site, summary, chartSky, candidates ?? Array.Empty<Target>(), rig, projects ?? Array.Empty<Project>(), favourites, thresholds,
                    ConditionsAssessment.NotClear(conditions, thresholds ?? Thresholds.Default, summary.DuskUtc!.Value, summary.DawnUtc!.Value))
                : Array.Empty<Pick>(),
            ConditionsAssessment.Assess(conditions, summary.DuskUtc, summary.DawnUtc, thresholds, summary.NarrowbandOnly));
    }

    /// <summary>Score first, then usable hours, then catalogue identifier so the order is stable (PICK-009).</summary>
    private static List<Pick> Rank(
        Site site, NightSummary night, NightSky? axisSky, IReadOnlyList<Target> candidates, Rig? rig, IReadOnlyList<Project> projects,
        IReadOnlySet<string>? favourites, Thresholds? thresholds, List<UsableWindow> notClear)
    {
        var rules = thresholds ?? Thresholds.Default;
        var sky = new NightSky(site, night.DuskUtc!.Value, night.DawnUtc!.Value, horizon: site.HorizonFor(night.Night.LocalDate));
        // The Usable windows are worked out inside the nautical dark, broadband's inside the astronomical part of it (#243);
        // charts use the wider sunset-to-sunrise sky.
        var chartSky = axisSky ?? sky;
        var limit = UsableLimit.For(site, night.Night.LocalDate, rules);
        var twilightRuns = TwilightRuns(night.DuskUtc!.Value, night.DawnUtc!.Value, night.AstronomicalDuskUtc, night.AstronomicalDawnUtc);

        return candidates
            .Select(candidate =>
            {
                // A Project on the target may change its mode (PICK-004) and, when Active, boosts it (SCORE-003).
                var project = ProjectFor(candidate, projects);
                var both = project?.ModeOverride == ImagingModeChoice.Both;
                var target = WithProjectMode(candidate, project);

                // Broadband loses the time the Moon blocks it; narrowband, the Moon itself, and a Project that uses
                // both modes do not: its narrowband set covers the time the Moon blocks broadband (PICK-002).
                var moonBlocks = target.Mode == ImagingMode.Broadband && target.Kind == TargetKind.Fixed;
                var needsSegments = both && target.Kind == TargetKind.Fixed;
                var track = sky.Track(target, withAzimuth: !limit.IsFlat, withMoonBlocking: moonBlocks || needsSegments, thresholds);

                // The higher of the Horizon and the floor, or the flat minimum altitude without a Horizon (PICK-006).
                var limits = limit.Along(track.Altitudes.Length, track.AzimuthsDeg);

                // Broadband keeps the astronomical dark; narrowband and the Moon use the nautical dark as well (#243).
                var astronomicalOnly = NeedsAstronomicalDark(target);
                var raw = UsableWindows.Find(sky.TimesUtc, track.Altitudes, limits);
                if (astronomicalOnly)
                    raw = UsableWindows.Subtract(raw, twilightRuns);
                var unblockedHours = HoursOf(UsableWindows.KeepLong(raw, rules.MinimumWindow));
                var blockedRuns = track.MoonBlocked is { } mask ? UsableWindows.Runs(sky.TimesUtc, mask) : new List<UsableWindow>();
                if (moonBlocks)
                    raw = UsableWindows.Subtract(raw, blockedRuns);

                // The Moon's cost is counted before the cloud, so "Moon blocks broadband" keeps meaning the Moon alone.
                var beforeCloudHours = HoursOf(UsableWindows.KeepLong(raw, rules.MinimumWindow));
                var moonCost = Math.Max(0.0, unblockedHours - beforeCloudHours);
                // Forecast hours that are not clear are not usable (#77); hours beyond the forecast count by the astronomy alone.
                if (notClear.Count > 0)
                    raw = UsableWindows.Subtract(raw, notClear);

                var windows = UsableWindows.KeepLong(raw, rules.MinimumWindow);
                var hours = HoursOf(windows);
                var meanAltitude = MeanAltitude(sky.TimesUtc, track.Altitudes, windows);

                // Without a Rig a target scores on hours alone. With one, a target of unknown size gets a neutral fit.
                var framing = rig is null ? null : Framing.For(rig, target, thresholds);
                var sizeUnknown = rig is not null && framing is null;
                var fit = framing?.Fit ?? (sizeUnknown ? FramingRules.UnknownSizeFit : (double?)null);

                // Only an Active Project with hours to do is boosted; the others (and no Project) add nothing.
                var boosted = project is { State: ProjectState.Active, HasGoals: true };
                var remaining = boosted ? project!.RemainingFraction : 0.0;
                // Interest: a favourite, and a project (not Archived) the owner worked on recently (SCORE-007).
                var favourite = favourites?.Contains(candidate.Id) == true;
                var recent = project is { State: not ProjectState.Archived, LastActivity: { } last }
                    ? RecentFraction(night.Night.LocalDate, last)
                    : 0.0;
                var mosaicSized = framing is { Hint: FramingHint.MosaicAvailable };
                var breakdown = ScoreFormula.Compute(hours, fit, remaining, favourite, recent, mosaicSized, thresholds);
                var why = WhyText.For(new WhyInputs(
                    target.Mode, target.Kind, hours, moonCost, framing is null ? null : breakdown.FramingPart ?? framing.Fit, boosted ? remaining : null, sizeUnknown, both,
                    NoAstronomicalDark: astronomicalOnly && night.NarrowbandOnly));
                var pickProject = project is null
                    ? null
                    : new PickProject(project.Name, project.State, project.RemainingFraction, breakdown.ProgressBoost, project.HasGoals);

                // A Project using both modes shows the Night split into narrowband and broadband segments (PICK-005).
                // Broadband is blocked by the Moon and outside the astronomical dark, so the twilight is narrowband (#243).
                IReadOnlyList<FilterSegment> segments = needsSegments
                    ? FilterSegments.Build(windows, blockedRuns, target, site, rig, thresholds, (from, to) => sky.ClosestBlockingMoonDeg(target, from, to, rules), twilightRuns,
                        night.Moon.AvoidanceDeg)
                    : Array.Empty<FilterSegment>();

                // A Project in mosaic mode gets panels: its locked framing if it has one, else computed from the Rig.
                MosaicPlan? mosaic = project is { FramingMode: FramingMode.Mosaic }
                    ? project.FramingLock is { } framingLock ? Mosaic.FromLock(framingLock) : rig is null ? null : Mosaic.For(rig, target, thresholds)
                    : null;

                // When the target crosses the meridian during the Night (FRAME-006): where a German mount flips.
                var crossing = sky.MeridianCrossing(target, track.Altitudes, limits);

                // When the mount is on the far side of the pier the camera is turned half a revolution (the flats depend on it).
                var west = windows.Count > 0 ? sky.WestOfMeridian(target) : new List<UsableWindow>();

                return (Pick: new Pick(
                    target, target.Mode, windows, hours, breakdown.Total, why, moonCost, framing, both, pickProject, segments, mosaic,
                    crossing, west, breakdown,
                    // The chart's sky runs from sunset to sunrise; the Moon's closest approach is taken over the dark only.
                    chartSky.Profile(target, limit, moonBlocks ? blockedRuns : new List<UsableWindow>(), rules)
                        with
                        {
                            // Broadband's numbers: over the astronomical dark when the night has one (#243).
                            ClosestMoonDeg = sky.ClosestMoonDeg(target, night.AstronomicalDuskUtc, night.AstronomicalDawnUtc),
                            ClosestBlockingMoonDeg = sky.ClosestBlockingMoonDeg(
                                target, night.AstronomicalDuskUtc ?? DateTime.MinValue, night.AstronomicalDawnUtc ?? DateTime.MaxValue, rules),
                        },
                    meanAltitude,
                    // A single frame placed by hand (FRAME-007); a mosaic keeps its panels and ignores it.
                    Placement: project is { FramingMode: FramingMode.SingleFrame } ? project.Placement : null,
                    NeedsFilter: FilterSegments.Missing(rig, target, site, segments)),
                    BeforeCloudHours: beforeCloudHours);
            })
            .ToList()
            .Pipe(picks => Order(picks, site, night, rules));
    }

    private const int UrgencyCandidates = 60;

    /// <summary>
    /// Targets the Rig has a filter for before those it has none for (#487); inside each, Score (to 0.1), then mean altitude while usable (within three degrees counts as equal), then urgency (the usable hours the
    /// target loses over the next thirty nights, most first), then usable hours, then identifier (PICK-009). Urgency is worked out
    /// only for the first sixty, so ranking thousands of targets stays quick. It compares tonight's hours before the forecast's cloud
    /// with the later night, which has no forecast, so a cloudy night does not make every target look as if it gains hours (#238).
    /// </summary>
    private static List<Pick> Order(List<(Pick Pick, double BeforeCloudHours)> ranked, Site site, NightSummary night, Thresholds rules)
    {
        var picks = ranked.Select(r => r.Pick).ToList();
        var beforeCloud = ranked.ToDictionary(r => r.Pick, r => r.BeforeCloudHours, ReferenceEqualityComparer.Instance);
        static IOrderedEnumerable<Pick> First(IEnumerable<Pick> list) => list
            .OrderBy(p => p.NeedsFilter is null ? 0 : 1)
            .ThenByDescending(p => Math.Round(p.Score, 1))
            .ThenByDescending(p => ScoreRules.AltitudeBucket(p.MeanAltitudeDeg))
            .ThenByDescending(p => p.UsableHours)
            .ThenBy(p => p.Target.Id, StringComparer.Ordinal);

        var ordered = First(picks).ToList();
        var head = ordered.Take(UrgencyCandidates).ToList();
        var later = UrgencySky(site, night, rules);
        if (later is null)
            return ordered;

        var withUrgency = head.Select(p => p with { UrgencyHours = UrgencyOf(p, beforeCloud[p], later.Value.Sky, later.Value.Limit, later.Value.Twilight, rules) }).ToList();
        return withUrgency
            .OrderBy(p => p.NeedsFilter is null ? 0 : 1)
            .ThenByDescending(p => Math.Round(p.Score, 1))
            .ThenByDescending(p => ScoreRules.AltitudeBucket(p.MeanAltitudeDeg))
            .ThenByDescending(p => p.UrgencyHours ?? 0.0)
            .ThenByDescending(p => p.UsableHours)
            .ThenBy(p => p.Target.Id, StringComparer.Ordinal)
            .Concat(ordered.Skip(UrgencyCandidates))
            .ToList();
    }

    /// <summary>The sky of the night thirty nights on, built once for every target that needs it; null when that night has no astronomical night.</summary>
    private static (NightSky Sky, UsableLimit Limit, List<UsableWindow> Twilight)? UrgencySky(Site site, NightSummary night, Thresholds rules)
    {
        var lookAheadDays = rules.UrgencyLookAheadDays;
        var observer = new Observer(site.LatitudeDeg, site.LongitudeDeg, site.ElevationM);
        var start = new AstroTime(night.Night.SearchStartUtc.AddDays(lookAheadDays));
        if (Dark(observer, start, rules.MinimumWindow) is not { } dark)
            return null;

        return (new NightSky(site, dark.Dusk, dark.Dawn, horizon: site.HorizonFor(night.Night.LocalDate.AddDays(lookAheadDays))),
            UsableLimit.For(site, night.Night.LocalDate.AddDays(lookAheadDays), rules), dark.Twilight());
    }

    /// <summary>The usable hours a target loses by the later night: positive when the season is closing, zero or negative otherwise.</summary>
    private static double UrgencyOf(Pick pick, double tonightHours, NightSky later, UsableLimit limit, List<UsableWindow> twilight, Thresholds rules)
    {
        if (pick.Target.Kind == TargetKind.Moon)
            return 0.0;

        var moonBlocks = pick.Target.Mode == ImagingMode.Broadband;
        var track = later.Track(pick.Target, withAzimuth: !limit.IsFlat, withMoonBlocking: moonBlocks, rules);
        var limits = limit.Along(track.Altitudes.Length, track.AzimuthsDeg);

        var raw = UsableWindows.Find(later.TimesUtc, track.Altitudes, limits);
        if (NeedsAstronomicalDark(pick.Target))
            raw = UsableWindows.Subtract(raw, twilight);
        if (moonBlocks && track.MoonBlocked is { } mask)
            raw = UsableWindows.Subtract(raw, UsableWindows.Runs(later.TimesUtc, mask));

        return tonightHours - HoursOf(UsableWindows.KeepLong(raw, rules.MinimumWindow));
    }

    /// <summary>The average altitude over the usable windows, minute by minute; null without any usable time.</summary>
    private static double? MeanAltitude(DateTime[] times, double[] altitudes, IReadOnlyList<UsableWindow> windows)
    {
        double sum = 0;
        var count = 0;
        for (var i = 0; i < times.Length; i++)
        {
            if (!windows.Any(w => times[i] >= w.StartUtc && times[i] <= w.EndUtc))
                continue;

            sum += altitudes[i];
            count++;
        }

        return count == 0 ? null : sum / count;
    }

    /// <summary>1 for activity on the night itself, falling to 0 at <see cref="ScoreRules.RecentDays"/> days; 0 beyond.</summary>
    private static double RecentFraction(DateOnly night, DateOnly lastActivity)
    {
        var days = Math.Max(0, night.DayNumber - lastActivity.DayNumber);
        return days >= ScoreRules.RecentDays ? 0.0 : 1.0 - (double)days / ScoreRules.RecentDays;
    }

    /// <summary>Broadband needs the astronomical dark; narrowband and the Moon use the whole nautical dark (#243).</summary>
    internal static bool NeedsAstronomicalDark(Target target) =>
        target.Mode == ImagingMode.Broadband && target.Kind != TargetKind.Moon;

    internal static double HoursOf(IEnumerable<UsableWindow> windows) => windows.Sum(w => w.Duration.TotalHours);

    /// <summary>The target in the mode its Project asks for (PICK-004); both modes count as narrowband, whose set covers the time the Moon blocks broadband.</summary>
    internal static Target WithProjectMode(Target candidate, Project? project) => project?.ModeOverride switch
    {
        ImagingModeChoice.Narrowband or ImagingModeChoice.Both => candidate with { Mode = ImagingMode.Narrowband },
        ImagingModeChoice.Broadband => candidate with { Mode = ImagingMode.Broadband },
        _ => candidate,
    };

    /// <summary>The Project that speaks for a target: an Active one first, then by name so the choice is stable.</summary>
    internal static Project? ProjectFor(Target target, IReadOnlyList<Project> projects) =>
        projects
            .Where(p => string.Equals(p.TargetId, target.Id, StringComparison.Ordinal))
            .OrderBy(p => p.State == ProjectState.Active ? 0 : 1)
            .ThenBy(p => p.Name, StringComparer.Ordinal)
            .FirstOrDefault();

    /// <summary>
    /// Sunset and the two earlier twilight limits from the search start; the same limits rising after the dusk. The Night's
    /// dusk is the nautical one, so the rising nautical limit is searched from a minute after it, as for <see cref="DawnAfter"/>.
    /// </summary>
    private static TwilightTimes? Twilight(Observer observer, AstroTime start, AstroTime dusk)
    {
        AstroTime? Cross(Direction direction, AstroTime from, double altitude) =>
            Astronomy.SearchAltitude(Body.Sun, observer, direction, from, SearchDays, altitude);

        var afterDusk = dusk.AddDays(1.0 / 1440);
        var sunset = Cross(Direction.Set, start, SunriseSetAltitudeDeg);
        var civilDusk = Cross(Direction.Set, start, CivilTwilightDeg);
        var nauticalDusk = Cross(Direction.Set, start, NauticalTwilightDeg);
        var nauticalDawn = Cross(Direction.Rise, afterDusk, NauticalTwilightDeg);
        var civilDawn = Cross(Direction.Rise, afterDusk, CivilTwilightDeg);
        var sunrise = Cross(Direction.Rise, afterDusk, SunriseSetAltitudeDeg);
        if (sunset is null || civilDusk is null || nauticalDusk is null || nauticalDawn is null || civilDawn is null || sunrise is null)
            return null;

        return new TwilightTimes(
            sunset.ToUtcDateTime(), civilDusk.ToUtcDateTime(), nauticalDusk.ToUtcDateTime(),
            nauticalDawn.ToUtcDateTime(), civilDawn.ToUtcDateTime(), sunrise.ToUtcDateTime());
    }

    private static double LowestSunAltitude(Observer observer, AstroTime start)
    {
        var lowest = double.MaxValue;
        for (var minute = 0; minute <= 24 * 60; minute++)
        {
            var time = start.AddDays(minute / 1440.0);
            var equator = Astronomy.Equator(Body.Sun, time, observer, EquatorEpoch.OfDate, Aberration.Corrected);
            var horizon = Astronomy.Horizon(time, observer, equator.ra, equator.dec, Refraction.None);
            lowest = Math.Min(lowest, horizon.altitude);
        }

        return lowest;
    }

    private static MoonSummary Moon(Observer observer, AstroTime start)
    {
        var midnight = start.AddDays(0.5);
        return new MoonSummary(
            Astronomy.Illumination(Body.Moon, midnight).phase_fraction * 100.0,
            MoonPhaseName.For(Astronomy.MoonPhase(midnight)),
            RiseSetEvents(observer, Direction.Rise, start),
            RiseSetEvents(observer, Direction.Set, start));
    }

    private static List<DateTime> RiseSetEvents(Observer observer, Direction direction, AstroTime start)
    {
        var end = start.AddDays(SearchDays);
        var events = new List<DateTime>();
        var from = start;
        while (true)
        {
            var next = Astronomy.SearchRiseSet(Body.Moon, observer, direction, from, SearchDays);
            if (next is null || next.tt >= end.tt)
                return events;

            events.Add(next.ToUtcDateTime());
            from = next.AddDays(1.0 / 1440.0);
        }
    }
}




internal static class PipeExtensions
{
    /// <summary>Hands a value to a function, so a chain of calls can end with a step that needs the whole list.</summary>
    public static TResult Pipe<T, TResult>(this T value, Func<T, TResult> next) => next(value);
}
