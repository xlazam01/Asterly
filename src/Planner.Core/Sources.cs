using System.Globalization;
using Planner.Engine;

namespace Planner.Core;

/// <summary>The plain words for where a value came from (Provenance).</summary>
public static class SourceText
{
    public static string Tag(Source source) => source switch
    {
        Source.Computed => "(computed)",
        Source.Files => "(files)",
        Source.Station => "(station)",
        Source.Catalogue => "(catalogue)",
        _ => "(manual)",
    };

    public static string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}

public static class SkyDarknessText
{
    public static string Kind(SkyDarknessKind kind) => kind switch
    {
        SkyDarknessKind.MeasuredSqm => "measured SQM",
        SkyDarknessKind.ModelledSqm => "modelled SQM",
        _ => "Bortle",
    };

    /// <summary>"Bortle 6 (manual); the file says modelled SQM 20.1": the value in use, its source, and what the file holds.</summary>
    public static string Describe(Sourced<SkyDarkness>? inUse, Sourced<SkyDarkness>? asFiled)
    {
        if (inUse is null)
            return "not set";

        var text = $"{Kind(inUse.Value.Kind)} {SourceText.Number(inUse.Value.Value)} {SourceText.Tag(inUse.Source)}";
        if (inUse.Source != Source.Manual || asFiled?.Value == inUse.Value)
            return text;

        return asFiled is null
            ? text + "; the file has none"
            : text + $"; the file says {Kind(asFiled.Value.Kind)} {SourceText.Number(asFiled.Value.Value)}";
    }
}

/// <summary>One filter of a Project: the goal, the hours in use, and whether they are a manual value over the file's.</summary>
public sealed record ProjectProgressRow(string Filter, double GoalHours, double Hours, bool IsOverridden, string Text)
{
    /// <summary>The share of the goal done, 0 to 1, as a project card's bar fills (#259).</summary>
    public double Done => GoalHours > 0 ? Math.Clamp(Hours / GoalHours, 0.0, 1.0) : 0.0;

    /// <summary>"2 / 8 h", the numbers beside the bar.</summary>
    public string Short => $"{Hours.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} / {GoalHours.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} h";
}

/// <summary>What the Pick screen offers to edit for the Project behind a pick.</summary>
public sealed record ProjectEdit(string Name, IReadOnlyList<ProjectProgressRow> Rows);

public static class ProjectText
{
    public static ProjectEdit? For(PlanResult result, string targetId)
    {
        // The Project that speaks for a target is the one the engine used: Active first, then by name.
        var project = result.Projects
            .Where(p => p.TargetId == targetId && p.Goals.Count > 0)
            .OrderBy(p => p.State == ProjectState.Active ? 0 : 1)
            .ThenBy(p => p.Name, StringComparer.Ordinal)
            .FirstOrDefault();
        return project is null ? null : ForProject(result, project);
    }

    /// <summary>The progress rows of one Project, per goal filter, with their sources (the Projects page lists every project, #110).</summary>
    public static ProjectEdit ForProject(PlanResult result, Project project)
    {
        var filed = result.ProjectsAsFiled.FirstOrDefault(p => p.Name == project.Name);
        var rows = project.Goals.Select(goal =>
        {
            var inUse = project.Progress.FirstOrDefault(p => p.Filter == goal.Filter);
            var hours = project.Progress.Where(p => p.Filter == goal.Filter).Sum(p => p.Hours.Value);
            var source = inUse?.Hours.Source ?? Source.Files;
            var fileEntry = filed?.Progress.FirstOrDefault(p => p.Filter == goal.Filter);
            var fileHours = fileEntry?.Hours.Value ?? 0.0;

            // A manual value over the file's: what is in use differs from what the file holds.
            var overridden = filed is not null && !Equals(inUse, fileEntry);
            // #310: with a folder scan, a manual value sits over the files value, wherever it is kept, and Reset goes back to it.
            var scanned = project.Scanned?.FirstOrDefault(p => p.Filter == goal.Filter)?.Hours.Value;

            var text = $"{SourceText.Number(hours)} h of {SourceText.Number(goal.Hours)} h {SourceText.Tag(source)}";
            if (scanned is { } files && source == Source.Manual)
            {
                text += $"; the files say {SourceText.Number(Math.Round(files, 2))} h";
                overridden = true;
            }
            else if (overridden)
                text += $"; the file says {SourceText.Number(fileHours)} h";
            return new ProjectProgressRow(goal.Filter, goal.Hours, hours, overridden, text);
        }).ToList();

        return new ProjectEdit(project.Name, rows);
    }
}
