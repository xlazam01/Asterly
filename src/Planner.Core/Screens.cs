using System.Globalization;
using Planner.Engine;

namespace Planner.Core;

public sealed record ScreenLine(string Label, string Value);

/// <summary>Text lines about one pick, shared by the command line and the screens so they never disagree.</summary>
public static class PickText
{
    public static string Percent(double fraction) => (fraction * 100).ToString("0", CultureInfo.InvariantCulture);

    /// <param name="named">The command line names the project by its file name, which its commands take; the app does not (#127),
    /// since the target beside the line already names it.</param>
    public static string ProjectLine(PickProject project, bool named = false)
    {
        var state = project.State.ToString().ToLowerInvariant();
        var head = named ? $"{project.Name} ({state})" : state;
        if (project.State != ProjectState.Active)
            return head;
        if (!project.HasGoals)
            return $"{head}, no hour goals set";
        if (project.RemainingFraction <= 0)
            return $"{head}, all goal hours done";

        return $"{head}, {Percent(project.RemainingFraction)}% of the hours still needed, "
            + $"+{ScoreSignal.Tenths(project.Boost)} to the score";
    }

    public static string FramingLine(FramingInfo framing, double? scoredFit = null)
    {
        var hint = framing.Hint switch
        {
            FramingHint.TooSmall => " - too small",
            FramingHint.MosaicAvailable => " - mosaic available",
            _ => "",
        };

        return $"fills {Percent(framing.SizeRatio)}% of the short side (fit {Percent(scoredFit ?? framing.Fit)}%), "
            + $"position angle {framing.PositionAngleDeg.ToString("0", CultureInfo.InvariantCulture)} degrees{hint}";
    }

    public static string ModeLabel(Pick pick) => pick.Both ? "NB+BB" : pick.Mode == ImagingMode.Narrowband ? "NB" : "BB";

    /// <summary>
    /// One rule for Pick and Today (#249): only an Active Project that still needs hours, or has no hour goals, lifts its target to the
    /// top. Other projects rank with the other targets and keep their tag. A target the Rig has no filter for is never lifted (#487).
    /// </summary>
    public static bool IsLifted(Pick pick) =>
        pick.NeedsFilter is null && pick.Project is { State: ProjectState.Active } project && (!project.HasGoals || project.RemainingFraction > 0);

    /// <summary>
    /// The mosaic panels a target needs, columns by rows ("2×1"), for the Pick row (#248): the project's mosaic (locked or not) when
    /// it has one, else the panels a mosaic-sized target would take on the Rig. Null for a target that fits one frame or has no Rig,
    /// and for a project saved as a single frame (#293): the row follows the owner's framing, the Framing tab keeps the suggestion.
    /// </summary>
    public static string? Panels(PlanResult result, Pick pick)
    {
        if (pick.Project is { } summary && result.Projects.FirstOrDefault(p => p.Name == summary.Name) is { FramingMode: FramingMode.SingleFrame })
            return null;

        var mosaic = pick.Mosaic
            ?? (pick.Framing is { Hint: FramingHint.MosaicAvailable } && result.Rig is { } rig ? Mosaic.For(rig, pick.Target, result.Limits) : null);
        return mosaic is { Panels.Count: > 1 } ? $"{mosaic.Columns}×{mosaic.Rows}" : null;
    }
}

/// <summary>Times in a Site's own time zone: the engine works in UTC and this is the edge that turns it local.</summary>
public sealed class LocalTime(string timeZoneId)
{
    private readonly TimeZoneInfo _zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);

    public string DateTime(System.DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(utc, _zone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// The time a forecast was issued: "16:00", and with its date when that is not today at the Site, "Fri 25 Dec 16:00", so an old one
    /// never reads like today's (#485).
    /// </summary>
    public string Issued(System.DateTime utc, DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, _zone);
        return local.ToString(local.Date == TimeZoneInfo.ConvertTime(now, _zone).Date ? "HH:mm" : "ddd d MMM HH:mm", CultureInfo.InvariantCulture);
    }

    /// <summary>The one way a night's date is written in the app (#88): "Wed 21 Oct 2026".</summary>
    public static string Date(DateOnly date) => date.ToString("ddd d MMM yyyy", CultureInfo.InvariantCulture);

    public string Clock(System.DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(utc, _zone).ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// The whole local hours between two instants, as UTC instants with their local hour (0 to 23). Stepped in UTC, so the hour the
    /// clocks go back through comes twice and the one they skip does not come at all (#118).
    /// </summary>
    public IReadOnlyList<(System.DateTime Utc, int Hour)> WholeHours(System.DateTime startUtc, System.DateTime endUtc)
    {
        var result = new List<(System.DateTime, int)>();
        var utc = new System.DateTime(startUtc.Year, startUtc.Month, startUtc.Day, startUtc.Hour, 0, 0, DateTimeKind.Utc);
        for (; utc <= endUtc; utc = utc.AddMinutes(30))
        {
            var local = TimeZoneInfo.ConvertTimeFromUtc(utc, _zone);
            if (utc >= startUtc && local.Minute == 0)
                result.Add((utc, local.Hour));
        }

        return result;
    }

    /// <summary>
    /// A local hour as a chart label ("02"), with a prime on the second pass through an hour the clocks go back through ("02′"), so
    /// the repeated hour is marked (#118). <paramref name="format"/> is "HH" or "HH:mm".
    /// </summary>
    public string HourLabel(System.DateTime utc, string format = "HH")
    {
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, _zone);
        var text = local.ToString(format, CultureInfo.InvariantCulture);
        var second = _zone.IsAmbiguousTime(local) && _zone.GetUtcOffset(System.DateTime.SpecifyKind(utc, DateTimeKind.Utc)) == _zone.BaseUtcOffset;
        return second ? text + "′" : text;
    }

    /// <summary>
    /// The clock change inside a span, in words, or null when there is none (#118): "Clocks go back at 03:00: 02:00–03:00 comes twice,
    /// the second time marked 02′".
    /// </summary>
    public string? ClockChange(System.DateTime fromUtc, System.DateTime toUtc)
    {
        var before = _zone.GetUtcOffset(fromUtc);
        for (var utc = fromUtc; utc <= toUtc; utc = utc.AddMinutes(15))
        {
            var offset = _zone.GetUtcOffset(utc);
            if (offset == before)
                continue;

            // The change fell somewhere in the last step: find its minute.
            for (var minute = utc.AddMinutes(-15); minute <= utc; minute = minute.AddMinutes(1))
                if (_zone.GetUtcOffset(minute) == offset)
                {
                    utc = minute;
                    break;
                }

            // The wall clock just before the change: 03:00 when they go back to 02:00, 02:00 when they go forward to 03:00.
            var at = (utc + before).ToString("HH:mm", CultureInfo.InvariantCulture);
            if (offset < before)
            {
                var repeated = (utc + offset).ToString("HH", CultureInfo.InvariantCulture);
                return $"Clocks go back at {at}: {repeated}:00–{at} comes twice, the second time marked {repeated}′";
            }

            return $"Clocks go forward at {at}: the hour to {(utc + offset).ToString("HH:mm", CultureInfo.InvariantCulture)} is skipped";
        }

        return null;
    }

    public string Times(IReadOnlyList<System.DateTime> utc) =>
        utc.Count == 0 ? "none" : string.Join(", ", utc.Select(DateTime));
}

/// <summary>What the Conditions stage shows, as ready-made text. Views display it and add nothing of their own.</summary>
public sealed record ConditionsScreen(
    string Heading,
    IReadOnlyList<ScreenLine> Lines,
    string? Verdict,
    IReadOnlyList<string> Reasons,
    IReadOnlyList<string> Warnings,
    string? Attribution,
    bool SkyDarknessIsManual = false)
{
    /// <summary>The attribution of every external forecast in use, one per line; null when none is.</summary>
    private static string? Attributions(PlanResult result)
    {
        var lines = new[] { result.Forecast?.Attribution, result.Seeing?.Snapshot is null ? null : result.Seeing.Attribution }
            .Where(a => a is not null).ToList();
        return lines.Count == 0 ? null : string.Join("\n", lines);
    }

    public static ConditionsScreen From(PlanResult result)
    {
        var local = new LocalTime(result.Site.TimeZone);
        var night = result.Plan.Night;
        var lines = new List<ScreenLine>();

        if (night.DuskUtc is { } dusk && night.DawnUtc is { } dawn)
        {
            if (night.NarrowbandOnly)
                lines.Add(new ScreenLine("Night", "No usable astronomical night: narrowband only, from nautical dusk to nautical dawn (Sun below -12°)"));
            lines.Add(new ScreenLine("Dusk", local.DateTime(dusk)));
            if (night is { AstronomicalDuskUtc: { } astroDusk, AstronomicalDawnUtc: { } astroDawn })
            {
                lines.Add(new ScreenLine("Astronomical dusk", local.DateTime(astroDusk)));
                lines.Add(new ScreenLine("Astronomical dawn", local.DateTime(astroDawn)));
            }
            lines.Add(new ScreenLine("Dawn", local.DateTime(dawn)));
        }
        else
        {
            lines.Add(new ScreenLine(
                "Night",
                $"No dark: the Sun only gets down to {night.LowestSunAltitudeDeg.ToString("0.0", CultureInfo.InvariantCulture)} degrees"));
        }

        lines.Add(new ScreenLine(
            "Moon",
            $"{night.Moon.PhaseName}, {night.Moon.IlluminationPercent.ToString("0", CultureInfo.InvariantCulture)}% lit at local midnight"));
        lines.Add(new ScreenLine("Moonrise", local.Times(night.Moon.RiseUtc)));
        lines.Add(new ScreenLine("Moonset", local.Times(night.Moon.SetUtc)));

        var conditions = result.Plan.Conditions;
        lines.Add(new ScreenLine(
            "Weather",
            conditions.ForecastOld
                ? $"no verdict: {OldForecast.Text(result)}"
                : conditions.WeatherAvailable
                ? "forecast in use"
                : $"not available ({(result.Forecast is null ? "no forecast requested" : result.Forecast.Problem ?? "no forecast")}); "
                  + "the plan rests on astronomy alone"));

        lines.Add(new ScreenLine("Sky darkness", SkyDarknessText.Describe(result.Site.SkyDarkness, result.SiteAsFiled.SkyDarkness)));

        string? verdict = null;
        var reasons = new List<string>();
        if (conditions.Verdict is { } v)
        {
            verdict = v.Level switch { VerdictLevel.Go => "Go", VerdictLevel.Marginal => "Marginal", _ => "No-go" };
            reasons.AddRange(v.Reasons);
            if (v.LongestClearStartUtc is { } from && v.LongestClearEndUtc is { } to)
                reasons.Add($"Longest clear stretch: {local.DateTime(from)} to {local.DateTime(to)}");
        }

        return new ConditionsScreen(
            $"Night of {LocalTime.Date(night.Night.LocalDate)} at {result.Site.Name} ({result.Site.TimeZone})",
            lines,
            verdict,
            reasons,
            conditions.Warnings.Select(w => $"{w.Message}, from {local.DateTime(w.FirstHourUtc)}").ToList(),
            Attributions(result),
            result.Site.SkyDarkness?.Source == Source.Manual);
    }
}

public sealed record PickRow(
    int Rank, string Id, string Name, string Score, string Hours, string Mode, IReadOnlyList<string> Detail,
    PickTimeline? Timeline, IReadOnlyList<string> ProDetail, IReadOnlyList<string> FrameDetail,
    ProjectEdit? Project,
    TrafficScore? Signal = null,
    AvailabilityStrip? Strip = null,
    FrameVisual? Frame = null,
    string? ProjectState = null,
    string? GroupHeader = null,
    string? ProjectName = null,
    bool ProjectIsMosaic = false,
    string? ProjectGoals = null,
    bool ProjectCompleteSuggested = false,
    bool IsFavourite = false,
    string? TieNote = null,
    TrafficScore? Moon = null,
    string? Shown = null,
    AvailabilityStrip? MoonStrip = null,
    int Place = 0,
    TrafficScore? ScoreMeter = null,
    HourlyTable? Hourly = null,
    string? ScoreExtra = null,
    string? Panels = null,
    bool IsPinned = false,
    FilterKind? NeedsFilter = null)
{
    /// <summary>The chip of a target the Rig has no filter for (#487): "needs NB filter".</summary>
    public string? NeedsFilterLabel => NeedsFilter is { } kind ? $"needs {(kind == FilterKind.Narrowband ? "NB" : "BB")} filter" : null;

    /// <summary>The row's number in the list; empty for the pinned current target, which the filter hides (#255).</summary>
    public string PlaceText => IsPinned ? "" : Place.ToString(CultureInfo.InvariantCulture);

    /// <summary>The project's state as a badge: "Active", as the Project tab writes it (#127).</summary>
    public string? ProjectStateLabel => ProjectState is { Length: > 0 } s ? char.ToUpperInvariant(s[0]) + s[1..] : null;

    /// <summary>The goals in one line for the badge's tooltip: "Dual-band 6 of 12 h · L-Pro 0 of 4 h".</summary>
    public string? ProjectGoalSummary => Project is { Rows.Count: > 0 } edit
        ? string.Join(" · ", edit.Rows.Select(r => $"{r.Filter} {r.Hours.ToString("0.#", CultureInfo.InvariantCulture)} of {r.GoalHours.ToString("0.#", CultureInfo.InvariantCulture)} h"))
        : null;

    /// <summary>The row's identifier as shown: "Moon" for the Moon, whose catalogue id is MOON (#113).</summary>
    public string ShownId => Shown ?? Id;

    /// <summary>What a screen reader announces for the row (#92): the target, its hours, mode and score, not the record.</summary>
    public string Spoken => $"{ShownId} {Name}".TrimEnd() + $", {Hours}, {Mode}" + (ScoreMeter is { Value: { } value } ? $", score {value} of 10" + (ScoreExtra is { } extra ? $" {extra}" : "") : "")
        + (Panels is { } panels ? $", mosaic {panels}" : "")
        + (NeedsFilter is { } kind ? $", needs a {FilterRoles.KindName(kind)} filter the Rig does not have" : "")
        + (Moon is { } moon ? $", Moon {moon.Label[2..]} away" : "");
}

/// <summary>What the Pick stage shows: the ranked usable targets and, for each, the detail lines.</summary>
public sealed record PickScreen(string Heading, IReadOnlyList<PickRow> Rows, string? Empty, string? ProjectsNote = null)
{
    public const int DefaultTop = 25;

    /// <param name="current">The current target: when the filter hides it, it is pinned at the top of the list, so the list and the
    /// detail beside it never disagree (#255).</param>
    public static PickScreen From(PlanResult result, int top = DefaultTop, ModeFilter filter = ModeFilter.All, string? current = null)
    {
        var local = new LocalTime(result.Site.TimeZone);
        var limitLabel = LimitLabel(result);
        var altitude = limitLabel.StartsWith("horizon", StringComparison.Ordinal) ? $"above the {limitLabel}" : $"above {limitLabel}";
        var moonLabel = $"Moon {result.Plan.Night.Moon.IlluminationPercent.ToString("0", CultureInfo.InvariantCulture)}% lit";

        // The Score order of every usable target; the rank shown is the place in this order.
        var usable = result.Plan.Picks.Where(p => p.UsableHours > 0).ToList();

        // Targets of an Active Project with hours to do come first, then the others, each group in Score order (#78, #249). Every
        // project is listed (a paused or finished one in its Score place among the others); the other targets fill the list up to the top.
        static bool HasProject(Pick pick) => pick.Project is { State: not Engine.ProjectState.Archived };

        // The filter hides rows only; Rank stays the place in the full Score order, Place is the row's number.
        // #396: a Planned project is listed with the projects, after the Active ones, so a project just started does not seem to vanish
        // among the other targets. Only the order of the list changes: the Score, the rank and Today's cards (the Active ones) do not.
        static bool IsPlanned(Pick p) => p is { NeedsFilter: null, Project.State: Engine.ProjectState.Planned };
        var projects = usable.Where(p => PickText.IsLifted(p) && ModeFilters.Matches(filter, p))
            .Concat(usable.Where(p => !PickText.IsLifted(p) && IsPlanned(p) && ModeFilters.Matches(filter, p))).ToList();
        var others = usable.Where(p => p.NeedsFilter is null && !PickText.IsLifted(p) && !IsPlanned(p) && ModeFilters.Matches(filter, p))
            .Where((p, i) => i < top || HasProject(p)).ToList();
        // #487: the targets the Rig has no filter for stay listed, in a group of their own at the end, so none of them is the top pick.
        var needFilter = usable.Where(p => p.NeedsFilter is not null && ModeFilters.Matches(filter, p))
            .Where((p, i) => i < top || HasProject(p)).ToList();

        var listed = projects.Concat(others).Concat(needFilter).ToList();
        var pinned = current is null ? null : usable.FirstOrDefault(p => p.Target.Id == current && !ModeFilters.Matches(filter, p));
        var rows = listed.Select(pick => Row(result, pick, usable, listed,
            pick == projects.FirstOrDefault() ? "Projects"
            : pick == others.FirstOrDefault() && projects.Count > 0 ? "Other targets"
            : pick == others.FirstOrDefault() && pinned is not null ? "Targets"
            : pick == needFilter.FirstOrDefault() ? "Needs a filter the Rig does not have"
            : null)).ToList();
        var filtered = rows.Count;
        if (pinned is not null)
            rows.Insert(0, Row(result, pinned, usable, listed, "Current target, hidden by the filter") with { IsPinned = true });
        // Projects with no usable time are not rows; the list says which they are, so Pick and Pick, Projects tell one story (#120).
        var missing = result.Projects
            .Where(p => p.State != Engine.ProjectState.Archived && usable.All(u => u.Target.Id != p.TargetId))
            // #190: named as on the Projects page, by the target, never by the project file's name.
            .Select(p => result.Plan.Picks.FirstOrDefault(k => k.Target.Id == p.TargetId)?.Target.Name is { } name ? $"{p.TargetId} {name}" : p.TargetId)
            .ToList();
        var projectsNote = missing.Count == 0 ? null : $"Projects not usable on this night: {string.Join(", ", missing)}.";
        return new PickScreen(
            $"{(projects.Count > 0 ? "Projects first (Active with hours to do, then Planned), then the other targets, each by Score" : "Targets by Score")} ({altitude}, windows of 60 minutes or more; NB narrowband, BB broadband without Moon-blocked time)",
            rows,
            filtered == 0 ? ModeFilters.EmptyText(usable.Count == 0 ? ModeFilter.All : filter) : null,
            projectsNote);
    }

    /// <summary>The current target pinned at the top because the filter hides it (#255); null when there is none.</summary>
    public string? PinnedId => Rows.FirstOrDefault() is { IsPinned: true } row ? row.Id : null;

    /// <summary>The limit in effect on the night in words (PICK-006): "30 degrees", or "horizon profile, at least 20 degrees".</summary>
    public static string LimitLabel(PlanResult result)
    {
        static string Degrees(double value) => $"{value.ToString("0", CultureInfo.InvariantCulture)} degrees";
        return result.Site.HorizonFor(result.Plan.Night.Night.LocalDate) is null
            ? Degrees(result.Site.MinAltitudeDeg)
            : $"horizon profile, at least {Degrees(result.Limits.HorizonFloorDeg)}";
    }

    /// <summary>
    /// The row of one planned target, whether or not it has usable time on the night: the current target stays chosen when the night
    /// changes, and shows as not usable rather than being dropped (#189). Null when the target was not planned.
    /// </summary>
    public static PickRow? RowFor(PlanResult result, string id)
    {
        if (result.Plan.Picks.FirstOrDefault(p => p.Target.Id == id) is not { } pick)
            return null;
        var usable = result.Plan.Picks.Where(p => p.UsableHours > 0).ToList();
        return Row(result, pick, usable, new List<Pick> { pick }, null);
    }

    private static PickRow Row(PlanResult result, Pick pick, List<Pick> usable, List<Pick> listed, string? first)
    {
        var local = new LocalTime(result.Site.TimeZone);
        var limit = LimitLabel(result);
        var floor = result.Site.HorizonFor(result.Plan.Night.Night.LocalDate) is null ? (double?)null : result.Limits.HorizonFloorDeg;
        var moonLabel = $"Moon {result.Plan.Night.Moon.IlluminationPercent.ToString("0", CultureInfo.InvariantCulture)}% lit";
        static bool HasProject(Pick pick) => pick.Project is { State: not Engine.ProjectState.Archived };

        var timeline = PickTimeline.For(pick, local, limit, moonLabel, result.Plan.Night, result.Now.UtcDateTime, floor,
            result.Site.HorizonFor(result.Plan.Night.Night.LocalDate));
        var project = HasProject(pick) ? result.Projects.FirstOrDefault(p => p.Name == pick.Project!.Name) : null;
        return new PickRow(
            usable.IndexOf(pick) + 1,
            pick.Target.Id,
            pick.Target.Kind == TargetKind.Moon ? $"{result.Plan.Night.Moon.IlluminationPercent.ToString("0", CultureInfo.InvariantCulture)}% lit" : pick.Target.Name ?? "",
            pick.Score.ToString("0.0", CultureInfo.InvariantCulture),
            $"{pick.UsableHours.ToString("0.0", CultureInfo.InvariantCulture)} h",
            PickText.ModeLabel(pick),
            Detail(pick, local, ProjectText.For(result, pick.Target.Id)),
            timeline,
            ProText.Lines(pick, local, result.Limits).Concat(TieNote(pick, usable) is { } note ? new[] { note } : Array.Empty<string>()).ToList(),
            FrameText.Lines(result, pick, local),
            ProjectText.For(result, pick.Target.Id),
            Tonight.AvailabilityScore(pick),
            Tonight.Availability(timeline, result, pick),
            FrameVisual.For(result, pick),
            HasProject(pick) ? pick.Project!.State.ToString().ToLowerInvariant() : null,
            first,
            HasProject(pick) ? pick.Project!.Name : null,
            project?.FramingMode == FramingMode.Mosaic,
            project is null ? null : string.Join(",", project.Goals.Select(g => $"{g.Filter}={g.Hours.ToString("0.###", CultureInfo.InvariantCulture)}")),
            project is { State: Engine.ProjectState.Active, Goals.Count: > 0 } && project.RemainingFraction <= 0,
            result.Favourites?.Contains(pick.Target.Id) == true,
            TieNote(pick, usable),
            MoonDistance.For(pick, result.Limits, result.Plan.Night.Moon.AvoidanceDeg),
            pick.Target.Kind == TargetKind.Moon ? "Moon" : null,
            MoonDistance.Strip(pick, result.Limits, result.Plan.Night.Moon.AvoidanceDeg),
            listed.IndexOf(pick) + 1,
            ScoreSignal.For(pick, result.Limits),
            HourlyTable.For(pick, timeline, result.Plan.Night, local, result.Forecast?.Snapshot, result.Limits),
            ScoreSignal.Extra(pick),
            PickText.Panels(result, pick),
            NeedsFilter: pick.NeedsFilter);
    }

    /// <summary>Says when a pick has the same Score as others and what then decided its place (PICK-009); null when it is alone on its Score.</summary>
    private static string? TieNote(Pick pick, IReadOnlyList<Pick> all)
    {
        var tied = all.Count(p => Math.Round(p.Score, 1) == Math.Round(pick.Score, 1)) - 1;
        if (tied == 0)
            return null;

        var altitude = pick.MeanAltitudeDeg is { } mean ? $"mean altitude {mean.ToString("0", CultureInfo.InvariantCulture)} degrees while usable" : "no usable time";
        var urgency = pick.UrgencyHours is { } hours
            ? $", {(hours >= 0 ? "loses" : "gains")} {Math.Abs(hours).ToString("0.0", CultureInfo.InvariantCulture)} h over the next 30 nights"
            : "";
        return $"Same Score as {tied} other target{(tied == 1 ? "" : "s")}: ordered by mean altitude, then by urgency, then by usable hours. This one: {altitude}{urgency}.";
    }

    private static List<string> Detail(Pick pick, LocalTime local, ProjectEdit? projectEdit)
    {
        var lines = new List<string> { $"Why: {pick.Why}" };
        if (pick.NeedsFilter is { } kind)
            lines.Add($"Filter: needs a {FilterRoles.KindName(kind)} filter, and the Rig has none");
        // The usable windows and the meridian are the Timeline's, beside this list (#130); the Frame detail keeps the meridian for the flip.
        if (pick.Framing is { } framing)
            lines.Add($"Framing: {PickText.FramingLine(framing, pick.Breakdown?.FramingPart)}");
        if (pick.Project is { } project)
            lines.Add($"Project: {PickText.ProjectLine(project)}");
        if (projectEdit is not null)
            foreach (var row in projectEdit.Rows)
                lines.Add($"Progress {row.Filter}: {row.Text}");
        foreach (var segment in pick.Segments)
            lines.Add(
                $"Segment {(segment.Mode == ImagingMode.Narrowband ? "NB" : "BB")} {local.Clock(segment.StartUtc)}-{local.Clock(segment.EndUtc)} "
                + $"{segment.FilterName ?? FilterRoles.DisplayName(segment.Role)}: {segment.Reason}");
        if (pick.Mosaic is { } mosaic)
            lines.Add(
                $"Mosaic: {mosaic.Columns} x {mosaic.Rows} panels ({mosaic.Panels.Count}), "
                + $"{PickText.Percent(mosaic.OverlapFraction)}% overlap, "
                + (mosaic.LockedOn is { } lockedOn ? $"locked {lockedOn:yyyy-MM-dd}" : "not locked"));
        return lines;
    }
}

