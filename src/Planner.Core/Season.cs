using System.Globalization;
using Planner.Data;
using Planner.Engine;

namespace Planner.Core;

/// <summary>One night of a Season line: the usable hours as a share of a full night (the hours the score saturates at), and their level; none when the target has no usable time.</summary>
public sealed record SeasonCell(double Fill, SignalLevel? Level);

/// <summary>A target's year on the Season panel: what it is (a project or a favourite), one cell per night, and the same facts in words.</summary>
public sealed record SeasonLine(string TargetId, string Title, string Kind, bool IsProject, IReadOnlyList<SeasonCell> Cells, string Summary);

/// <summary>
/// The Season panel (#111, ADR 0006): the calendar year of the chosen night at the chosen location, for the projects that are not
/// archived and the favourites. Each line has a cell per night, drawn as high as its usable hours and in the colour of the same
/// availability score as tonight's Target signal; MoonFree is the share of each night's dark the Moon cannot spoil. The chosen night
/// is the marker. The hours come from <see cref="SeasonPlanner"/>, by the astronomy alone.
/// </summary>
public sealed record SeasonScreen(
    int Year,
    IReadOnlyList<double> MoonFree,
    IReadOnlyList<SeasonLine> Lines,
    double MarkerAt,
    IReadOnlyList<AxisTick> Months,
    string? Empty,
    double FullHours = 0)
{
    /// <summary>#295: the top of the usable-hours bars, written at their scale end ("6 h").</summary>
    public string FullHoursText => $"{FullHours.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} h";

    /// <summary>The targets Season covers: those of projects that are not archived (by project name), then the favourites without one.</summary>
    public static IReadOnlyList<Target> TargetsFor(PlanResult result)
    {
        Target? Find(string id) => result.Plan.Picks.FirstOrDefault(p => p.Target.Id == id)?.Target;
        var projects = result.Projects.Where(p => p.State != ProjectState.Archived).OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => p.TargetId);
        var favourites = (result.Favourites ?? new HashSet<string>()).OrderBy(id => id, StringComparer.Ordinal);
        return projects.Concat(favourites).Distinct(StringComparer.Ordinal).Select(Find).OfType<Target>().ToList();
    }

    /// <summary>Every night of the chosen night's calendar year.</summary>
    public static IReadOnlyList<Night> NightsFor(PlanResult result)
    {
        var year = result.Plan.Night.Night.LocalDate.Year;
        var first = new DateOnly(year, 1, 1);
        return Enumerable.Range(0, DateTime.IsLeapYear(year) ? 366 : 365).Select(d => NightClock.ForLocalDate(result.Site, first.AddDays(d))).ToList();
    }

    /// <summary>The year's hours for the targets Season covers. It plans a whole year, so the app runs it in the background.</summary>
    public static Season Compute(PlanResult result) =>
        SeasonPlanner.Plan(result.Site, NightsFor(result), TargetsFor(result), result.Projects, result.Limits);

    public static SeasonScreen From(PlanResult result, Season season)
    {
        var number = CultureInfo.InvariantCulture;
        var planned = result.Plan.Night.Night.LocalDate;
        var first = new DateOnly(planned.Year, 1, 1);
        var count = season.Nights.Count;
        var full = result.Limits.SaturationHours;

        var lines = season.Rows.Select(row =>
        {
            var project = result.Projects.Where(p => p.TargetId == row.TargetId && p.State != ProjectState.Archived)
                .OrderBy(p => p.Name, StringComparer.Ordinal).FirstOrDefault();
            var target = result.Plan.Picks.FirstOrDefault(p => p.Target.Id == row.TargetId)?.Target;
            var cells = row.UsableHours.Select(h => new SeasonCell(
                Math.Min(h, full) / full, h > 0 ? Favourability.Level(Favourability.Availability(h)) : null)).ToList();

            var usable = row.UsableHours.Count(h => h > 0);
            var best = row.UsableHours.Select((h, n) => (Hours: h, Night: n)).MaxBy(x => x.Hours);
            var summary = usable == 0
                ? $"Never usable from {result.Site.Name} in {planned.Year}."
                : $"Usable on {usable} nights; most {best.Hours.ToString("0.0", number)} h, on {first.AddDays(best.Night).ToString("d MMM", number)}.";
            return new SeasonLine(row.TargetId, $"{row.TargetId} {target?.Name}".TrimEnd(), project is null ? "Favourite" : "Project",
                project is not null, cells, summary);
        }).ToList();

        var months = Enumerable.Range(1, 12).Select(m => new AxisTick(
            (new DateOnly(planned.Year, m, 1).DayNumber - first.DayNumber) / (double)count,
            new DateOnly(planned.Year, m, 1).ToString("MMM", number))).ToList();

        return new SeasonScreen(
            planned.Year,
            season.Nights.Select(n => n.DarkHours <= 0 ? 0.0 : n.MoonFreeHours / n.DarkHours).ToList(),
            lines,
            (planned.DayNumber - first.DayNumber) / (double)count,
            months,
            lines.Count == 0 ? "No projects or favourites yet: Season shows their year here." : null,
            full);
    }
}
