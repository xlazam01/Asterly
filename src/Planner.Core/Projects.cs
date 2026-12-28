using System.Globalization;
using Planner.Data;
using Planner.Engine;

namespace Planner.Core;

/// <summary>
/// One project on Pick, Projects (ADR 0006, #110): its target, its state, the progress per filter, the hours still needed, and
/// the next good nights of the week: nights the forecast rates Go or Marginal on which the target also has usable hours. A target
/// that never clears the Site's limit for a usable window is not <see cref="Possible"/> there, and <see cref="PossibleText"/> says why (#297).
/// </summary>
public sealed record ProjectRow(
    string Name, string TargetId, string Title, string State, IReadOnlyList<ProjectProgressRow> Progress,
    double HoursNeeded, string HoursNeededText, IReadOnlyList<string> NextGoodNights, bool UsableTonight = true, string TonightText = "",
    PickRow? Target = null, IReadOnlyList<ProjectNight>? WeekNights = null, bool Possible = true, string PossibleText = "")
{
    /// <summary>The seven nights of Today's week strip for this project's target (#259), drawn as small night cells on the card.</summary>
    public IReadOnlyList<ProjectNight> Nights => WeekNights ?? Array.Empty<ProjectNight>();

    /// <summary>The forecast week, said as such: the season chart beside it counts the astronomy only, so the two can differ (#120).</summary>
    public string NextGoodNightsText => NextGoodNights.Count == 0
        ? "No night in the forecast week is clear while it is usable"
        : "Next good nights: " + string.Join(", ", NextGoodNights);
}

/// <summary>
/// One night of the week strip for a project's target (#259): its usable hours, the share of the night's dark they fill, and a level
/// from the night's verdict: green on a Go night and yellow on a Marginal one with usable hours, red when nothing is usable or the
/// night is No-go, none past the forecast (the hours are then the astronomy's).
/// </summary>
public sealed record ProjectNight(DateOnly Date, string DateLabel, string? Rating, double Hours, double Fill, SignalLevel? Level, bool IsPlanned = false, bool OldForecast = false)
{
    public string Day => Date.ToString("ddd", CultureInfo.InvariantCulture);

    public string HoursText => Hours.ToString("0.0", CultureInfo.InvariantCulture);

    public string Spoken => $"{DateLabel}: {HoursText} h usable, {Rating ?? (OldForecast ? "old forecast" : "no forecast")}";
}

/// <summary>
/// Pick, Projects: goal first. Every project that is not archived: those possible at the Site first (#297), then active ones first.
/// </summary>
public sealed record ProjectsScreen(IReadOnlyList<ProjectRow> Rows, string? Empty)
{
    public static ProjectsScreen From(PlanResult result)
    {
        var number = CultureInfo.InvariantCulture;
        var date = result.Plan.Night.Night.LocalDate;
        var reach = result.Projects
            .Select(p => result.Plan.Picks.FirstOrDefault(pick => pick.Target.Id == p.TargetId)?.Target)
            .OfType<Target>()
            .DistinctBy(t => t.Id)
            .ToDictionary(t => t.Id, t => SiteSky.ReachOf(result.Site, date, t.DecDeg, result.Limits));
        // A target not in the catalogue has no declination, so it is not ruled out here.
        bool Possible(Project p) => !reach.TryGetValue(p.TargetId, out var r) || SiteSky.Possible(r, result.Limits);
        var projects = result.Projects
            .Where(p => p.State != ProjectState.Archived)
            .OrderBy(p => Possible(p) ? 0 : 1)
            .ThenBy(p => p.State switch { ProjectState.Active => 0, ProjectState.Planned => 1, ProjectState.Paused => 2, _ => 3 })
            .ThenBy(p => p.Name, StringComparer.Ordinal)
            .ToList();
        if (projects.Count == 0)
            return new ProjectsScreen(Array.Empty<ProjectRow>(), "No projects yet. Start one from a target on Pick, Targets.");

        var weeks = Weeks(result, projects);
        var planned = result.Plan.Night.Night.LocalDate;
        var night = NightClock.Tonight(result.Site, result.Now).LocalDate == planned
            ? "tonight"
            : "on " + planned.ToString("ddd d MMM", CultureInfo.InvariantCulture);
        var rows = projects.Select(project =>
        {
            var progress = ProjectText.ForProject(result, project).Rows;
            var needed = progress.Sum(r => Math.Max(0.0, r.GoalHours - r.Hours));
            var pick = result.Plan.Picks.FirstOrDefault(p => p.Target.Id == project.TargetId);
            var target = pick?.Target;
            var title = target?.Name is { } name ? $"{project.TargetId} {name}" : project.TargetId;
            var nights = weeks.TryGetValue(project.TargetId, out var week) ? week : Array.Empty<ProjectNight>();
            return new ProjectRow(
                project.Name, project.TargetId, title, project.State.ToString().ToLowerInvariant(), progress, needed,
                progress.Count == 0 ? "No hour goals" : needed <= 0 ? "Goals done" : $"{needed.ToString("0.#", number)} h still needed",
                nights.Where(n => n.Date >= planned && n.Level is SignalLevel.Green or SignalLevel.Yellow)
                    .Select(n => $"{n.DateLabel} ({n.Hours.ToString("0.0", number)} h)").ToList(),
                pick is { UsableHours: > 0 },
                pick is { UsableHours: > 0 } usable
                    ? $"{usable.UsableHours.ToString("0.0", number)} h usable {night}"
                    : NotUsable(result, pick).Replace("on this night", night),
                PickScreen.RowFor(result, project.TargetId),
                nights,
                Possible(project),
                Possible(project) ? "" : NotPossible(reach[project.TargetId]));
        }).ToList();
        return new ProjectsScreen(rows, null);
    }

    /// <summary>Why a target is never usable at the Site (#297): it never clears the limit, or not for the smallest usable window.</summary>
    private static string NotPossible(DeclinationReach reach) =>
        reach.Hours <= 0
            ? "Never above the limit here"
            : $"At most {(reach.Hours * 60).ToString("0", CultureInfo.InvariantCulture)} min above the limit here";

    /// <summary>Why a project's target has no place on this night's list, in the terms of the usable-window rule.</summary>
    internal static string NotUsable(PlanResult result, Pick? pick)
    {
        if (pick is null)
            return "Not on this night's list: the target is not in the catalogue";

        var limits = result.Limits;
        var minutes = limits.MinimumWindowMinutes.ToString("0", CultureInfo.InvariantCulture);
        return pick.Windows.Count == 0 && result.Forecast?.Snapshot is not null
            ? $"Not usable on this night: no {minutes}-minute window that is high enough, dark and clear"
            : $"Not usable on this night: no {minutes}-minute window that is high enough and dark";
    }

    /// <summary>
    /// For each project target, the nights of the week strip (the same seven as Today's), each with the target's usable hours and the night's
    /// verdict. One plan per night, of the project targets only, so it stays cheap.
    /// </summary>
    private static Dictionary<string, IReadOnlyList<ProjectNight>> Weeks(PlanResult result, IReadOnlyList<Project> projects)
    {
        var targets = projects
            .Select(p => result.Plan.Picks.FirstOrDefault(pick => pick.Target.Id == p.TargetId)?.Target)
            .OfType<Target>()
            .DistinctBy(t => t.Id)
            .ToList();
        var found = targets.ToDictionary(t => t.Id, _ => new List<ProjectNight>());
        if (targets.Count == 0)
            return new Dictionary<string, IReadOnlyList<ProjectNight>>();

        var planned = result.Plan.Night.Night.LocalDate;
        foreach (var row in WeekScreen.From(result).Rows)
        {
            var plan = NightPlanner.Plan(
                result.Site, NightClock.ForLocalDate(result.Site, row.Date), targets, row.Rating is null && !row.OldForecast ? null : result.Forecast?.Snapshot, result.Rig, result.Projects,
                result.Favourites, result.Limits);
            // Past the forecast the night has no rating, and its hours are the astronomy's alone.
            var dark = plan.Night is { DuskUtc: { } dusk, DawnUtc: { } dawn } ? (dawn - dusk).TotalHours : 0.0;
            foreach (var target in targets)
            {
                var hours = plan.Picks.FirstOrDefault(p => p.Target.Id == target.Id)?.UsableHours ?? 0.0;
                SignalLevel? level = hours <= 0 ? SignalLevel.Red
                    : row.Rating switch { "Go" => SignalLevel.Green, "Marginal" => SignalLevel.Yellow, null => null, _ => SignalLevel.Red };
                found[target.Id].Add(new ProjectNight(row.Date, row.DateLabel, row.Rating, hours, dark > 0 ? Math.Clamp(hours / dark, 0.0, 1.0) : 0.0, level, row.Date == planned, row.OldForecast));
            }
        }

        return found.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<ProjectNight>)kv.Value);
    }
}
