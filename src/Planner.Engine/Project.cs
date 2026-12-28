namespace Planner.Engine;

public enum ProjectState { Idea, Planned, Active, Paused, Complete, Archived }

/// <summary>Single frame is positioned by hand (default); mosaic gets computed panels (a later ticket).</summary>
public enum FramingMode { SingleFrame, Mosaic }

/// <summary>A Project's say over a target's recommended imaging mode. Both splits the Night into filter segments.</summary>
public enum ImagingModeChoice { Narrowband, Broadband, Both }

public sealed record HourGoal(string Filter, double Hours);

/// <summary>Hours captured so far with one filter: entered by hand (source manual) or counted from frames in folders (source files, #310).</summary>
public sealed record ProgressHours(string Filter, Sourced<double> Hours);

/// <summary>
/// One target (or mosaic) followed across nights, with hour goals per filter. TargetId is the catalogue identifier of
/// the target (or MOON). Only an Active Project is boosted in the ranking; a mode override applies in any state.
/// </summary>
public sealed record Project(
    string Name,
    string TargetId,
    ProjectState State,
    ImagingModeChoice? ModeOverride,
    FramingMode FramingMode,
    IReadOnlyList<HourGoal> Goals,
    IReadOnlyList<ProgressHours> Progress,
    FramingLock? FramingLock = null,
    DateOnly? LastActivity = null,
    FramePlacement? Placement = null,
    IReadOnlyList<ProgressHours>? Scanned = null)
{
    /// <summary>True once a folder scan of existing frames was applied (#310); <see cref="Scanned"/> then holds its hours per goal filter.</summary>
    public bool HasScan => Scanned is not null;

    /// <summary>
    /// The share (0 to 1) of the goal hours still to do. Each filter counts at most its own goal, so hours beyond one
    /// filter's goal do not pay for another filter's. No goals means nothing to do.
    /// </summary>
    public double RemainingFraction
    {
        get
        {
            var total = Goals.Sum(g => g.Hours);
            if (total <= 0)
                return 0.0;

            var done = Goals.Sum(g => Math.Min(g.Hours, Progress.Where(p => p.Filter == g.Filter).Sum(p => p.Hours.Value)));
            return Math.Clamp(1.0 - done / total, 0.0, 1.0);
        }
    }

    public bool HasGoals => Goals.Sum(g => g.Hours) > 0;
}

/// <summary>What a pick says about the Project behind it. Boost is the Score points the Project added.</summary>
public sealed record PickProject(string Name, ProjectState State, double RemainingFraction, double Boost, bool HasGoals);
