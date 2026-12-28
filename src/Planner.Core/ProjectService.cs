using System.Globalization;
using Planner.Data;
using Planner.Engine;

namespace Planner.Core;

/// <summary>One goal of a project: the hours in use, whether they are manual, and the hours a folder scan counted (null without a scan, #310).</summary>
public sealed record ProjectGoalSummary(string Filter, double GoalHours, double Hours, bool Manual, double? FilesHours = null);

/// <summary>One project as a screen or the command line shows it. CompleteSuggested only says every goal hour is reached; the state is the owner's.</summary>
public sealed record ProjectSummary(
    string Name,
    string TargetId,
    string? TargetName,
    ProjectState State,
    ImagingModeChoice? Mode,
    FramingMode Framing,
    bool FramingLocked,
    IReadOnlyList<ProjectGoalSummary> Goals,
    double DoneFraction,
    bool CompleteSuggested,
    DateOnly? LastActivity = null);

public sealed record ProjectOutcome(string Name, string Path, IReadOnlyList<string> Warnings, IReadOnlyList<string>? Notes = null);

/// <summary>
/// Project management without a screen: list, start, change, archive and set progress, over the project files of one data
/// folder (issue #63). The app, the command line and a later interface for other apps all go through it. Files the owner may have
/// edited are changed field by field and never replaced; nothing is deleted; the state never changes by itself.
/// </summary>
public sealed class ProjectService(string dataFolder, IReadOnlyList<Target> candidates, Func<DateOnly>? today = null)
{
    private readonly string _data = DataFolder.Resolve(dataFolder);

    /// <summary>The date written as the activity of a project: the app records when it last wrote to one (SCORE-007).</summary>
    private DateOnly Today() => today?.Invoke() ?? DateOnly.FromDateTime(DateTime.UtcNow);

    /// <summary>Every project in name order, with the manual progress put over the file's.</summary>
    public IReadOnlyList<ProjectSummary> List() =>
        ProjectFile.LoadAll(_data).Select(file =>
        {
            var project = OverrideFile.ApplyToProject(_data, FrameListFile.ApplyToProject(_data, file));
            var goals = project.Goals.Select(goal =>
            {
                var progress = project.Progress.FirstOrDefault(p => p.Filter == goal.Filter);
                return new ProjectGoalSummary(goal.Filter, goal.Hours, progress?.Hours.Value ?? 0.0, progress?.Hours.Source == Source.Manual,
                    project.Scanned?.FirstOrDefault(p => p.Filter == goal.Filter)?.Hours.Value);
            }).ToList();

            return new ProjectSummary(
                project.Name, project.TargetId, candidates.FirstOrDefault(c => c.Id == project.TargetId)?.Name, project.State,
                project.ModeOverride, project.FramingMode, project.FramingLock is not null, goals,
                project.Goals.Count == 0 ? 0.0 : 1.0 - project.RemainingFraction,
                project.State == ProjectState.Active && project.Goals.Count > 0 && project.RemainingFraction <= 0,
                project.LastActivity);
        }).ToList();

    /// <summary>A candidate (or the Moon) becomes a new project file. Never replaces a file; one Active project per target.</summary>
    public ProjectOutcome Start(
        string targetId, string? name = null, ProjectState state = ProjectState.Planned, IReadOnlyList<HourGoal>? goals = null,
        ImagingModeChoice? mode = null, FramingMode framing = FramingMode.SingleFrame, string? rigName = null)
    {
        var target = candidates.FirstOrDefault(c => string.Equals(c.Id, targetId, StringComparison.OrdinalIgnoreCase))
            ?? throw new DataFileException($"{targetId} is not a candidate: it is not in the catalogue (and is not MOON).");

        var project = ProjectFile.Create(target, name, state, goals) with { ModeOverride = mode, FramingMode = framing, LastActivity = Today() };
        if (state == ProjectState.Active)
            RefuseSecondActive(project.Name, target.Id);

        var path = ProjectFile.Save(_data, project);
        return new ProjectOutcome(project.Name, path, FilterWarnings(project.Goals, rigName));
    }

    /// <summary>Changes fields of an existing project in place. Going Active is refused while another project on the target is Active.</summary>
    public ProjectOutcome Change(string name, ProjectChange change, string? rigName = null)
    {
        var project = ProjectFile.Load(_data, name);
        if (change.State == ProjectState.Active && project.State != ProjectState.Active)
            RefuseSecondActive(name, project.TargetId);

        ProjectFile.Update(_data, name, change with { UpdatedOn = Today() });
        return new ProjectOutcome(name, Path.Combine(_data, "projects", name + ".json"), FilterWarnings(change.Goals ?? Array.Empty<HourGoal>(), rigName));
    }

    /// <summary>
    /// Saves the framing of a project: the mode, and for a mosaic the computed panels locked once so every night uses the same ones.
    /// A single frame removes an existing lock (the mosaic is computed afresh if mosaic mode is chosen again). Says what it did in Notes.
    /// </summary>
    public ProjectOutcome SaveFraming(string name, FramingMode framing, string rigName, DateOnly lockedOn)
    {
        var project = ProjectFile.Load(_data, name);
        var rig = RigFile.Load(_data, rigName);
        var notes = new List<string>();
        var warnings = new List<string>();

        ProjectFile.Update(_data, name, new ProjectChange(Framing: framing, UpdatedOn: Today()));
        if (framing == FramingMode.Mosaic)
        {
            if (project.FramingLock is not null)
            {
                notes.Add($"The mosaic is already locked (since {project.FramingLock.LockedOn:yyyy-MM-dd}); it was kept.");
            }
            else if (candidates.FirstOrDefault(c => c.Id == project.TargetId) is { } target && Mosaic.For(rig, target, ThresholdsFile.Load(_data)) is { } mosaic)
            {
                ProjectFile.SetFramingLock(_data, name, mosaic.ToLock(lockedOn), Today());
                notes.Add($"Locked a {mosaic.Columns} x {mosaic.Rows} mosaic ({mosaic.Panels.Count} panels) on project '{name}'.");
            }
            else
            {
                warnings.Add($"{project.TargetId} has no known size, so there is no mosaic to lock.");
            }
        }
        else if (project.FramingLock is not null)
        {
            ProjectFile.SetFramingLock(_data, name, null, Today());
            notes.Add("Removed the framing lock; a mosaic would be computed afresh.");
        }

        return new ProjectOutcome(name, Path.Combine(_data, "projects", name + ".json"), warnings, notes);
    }

    /// <summary>
    /// Keeps a mosaic set by hand (#303) as the project's lock: its grid, overlap and angle, panels the Rig's field. The centre
    /// stays where the lock had it, or the target's. The project is put in mosaic mode.
    /// </summary>
    public ProjectOutcome SaveMosaic(string name, string rigName, MosaicSettings settings, DateOnly lockedOn,
        (double RaHours, double DecDeg)? centre = null)
    {
        if (settings.Problem is { } problem)
            throw new DataFileException($"project '{name}': {problem}");

        var project = ProjectFile.Load(_data, name);
        var rig = RigFile.Load(_data, rigName);
        // #306: a mosaic dragged on the picture is kept where it was dropped; otherwise where the kept one was.
        var (ra, dec) = centre is { } moved ? moved
            : project.FramingLock is { } existing
            ? (existing.CenterRaHours, existing.CenterDecDeg)
            : candidates.FirstOrDefault(c => c.Id == project.TargetId) is { } target
                ? (target.RaHours, target.DecDeg)
                : throw new DataFileException($"project '{name}': target {project.TargetId} is not in the catalogue");

        ProjectFile.Update(_data, name, new ProjectChange(Framing: FramingMode.Mosaic, UpdatedOn: Today()));
        ProjectFile.SetFramingLock(_data, name, Mosaic.LockFor(rig, ra, dec, settings, lockedOn), Today());
        var panels = settings.Columns * settings.Rows;
        return new ProjectOutcome(name, Path.Combine(_data, "projects", name + ".json"), Array.Empty<string>(),
            new[] { $"Locked a {settings.Columns} x {settings.Rows} mosaic ({panels} panel{(panels == 1 ? "" : "s")}) set by hand on project '{name}'." });
    }

    /// <summary>Back to the computed mosaic (#303): the lock is dropped and the mosaic the Rig and the target give is locked afresh.</summary>
    public ProjectOutcome ResetMosaic(string name, string rigName, DateOnly lockedOn)
    {
        ProjectFile.Load(_data, name);
        ProjectFile.SetFramingLock(_data, name, null, Today());
        return SaveFraming(name, FramingMode.Mosaic, rigName, lockedOn);
    }

    /// <summary>Archived hides a project; the file stays.</summary>
    public ProjectOutcome Archive(string name) => Change(name, new ProjectChange(State: ProjectState.Archived));

    /// <summary>Manual progress hours for a filter that has a goal; kept in the overrides, not in the owner's file.</summary>
    public void SetProgress(string name, string filter, double hours)
    {
        if (ProjectFile.Load(_data, name).Goals.All(g => g.Filter != filter))
            throw new DataFileException($"project '{name}' has no goal for filter '{filter}'; add the goal first");

        OverrideFile.SetProgress(_data, name, filter, hours, Today());
    }

    /// <summary>
    /// Back to the value under the manual one. Without a folder scan that is the project file's value (the override is deleted). With a
    /// scan it is the files value (#310): a manual value the owner wrote into the project file for this filter is taken out of it too.
    /// </summary>
    public void ResetProgress(string name, string filter)
    {
        ProjectFile.Load(_data, name);
        OverrideFile.ResetProgress(_data, name, filter, Today());
        if (FrameListFile.Load(_data, name) is not null)
            ProjectFile.RemoveProgress(_data, name, filter, Today());
    }

    private void RefuseSecondActive(string name, string targetId)
    {
        var other = ProjectFile.LoadAll(_data).FirstOrDefault(p => p.TargetId == targetId && p.State == ProjectState.Active && p.Name != name);
        if (other is not null)
            throw new DataFileException(
                $"project '{other.Name}' on {targetId} is already Active; pause or archive it first (one Active project per target)");
    }

    /// <summary>A goal for a filter the rig does not have is only a warning: the owner may be planning for another setup.</summary>
    private IReadOnlyList<string> FilterWarnings(IReadOnlyList<HourGoal> goals, string? rigName)
    {
        if (rigName is null)
            return Array.Empty<string>();

        var rig = RigFile.Load(_data, rigName);
        var names = rig.Filters.Select(f => f.Name).ToList();
        return goals.Where(g => !names.Contains(g.Filter))
            .Select(g => $"Filter '{g.Filter}' is not a filter of rig {rig.Name} ({string.Join(", ", names)}).")
            .ToList();
    }
}

/// <summary>The "Filter=hours,..." text of hour goals, as the command line and the Start project form take it.</summary>
public static class ProjectGoals
{
    /// <summary>The goals, or a message saying which part is not Filter=hours. Empty text is no goals.</summary>
    public static (List<HourGoal> Goals, string? Error) Parse(string? text)
    {
        var goals = new List<HourGoal>();
        foreach (var part in (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var pair = part.Split('=');
            if (pair.Length != 2 || pair[0].Trim().Length == 0
                || !double.TryParse(pair[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var hours)
                || hours < 0 || hours > 1000)
                return (goals, $"'{part}' is not Filter=hours (for example Dual-band=10).");

            goals.Add(new HourGoal(pair[0].Trim(), hours));
        }

        return (goals, null);
    }
}
