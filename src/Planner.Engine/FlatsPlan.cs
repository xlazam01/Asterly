using System.Globalization;

namespace Planner.Engine;

/// <summary>
/// Before the flip the camera sits in one orientation; after the mount has crossed the meridian it has turned half a
/// revolution, so dust shadows are rotated and need their own flats.
/// </summary>
public enum FlatOrientation { BeforeFlip, AfterFlip }

/// <summary>How a set's flats are calibrated: matching dark flats, or else the Rig's offset correction (PREF-003).</summary>
public sealed record FlatCalibration(bool DarkFlats, FlatOffsetCorrection OffsetCorrection);

/// <summary>
/// One set of flats: Frames through one filter in one orientation. ExposureSec and BudgetSeconds are null when the
/// Rig does not give a typical flat exposure for the filter. FilterName is null when the Rig has no filter of the kind.
/// </summary>
public sealed record FlatSet(
    string? FilterName,
    FilterRole Role,
    FlatOrientation Orientation,
    double PositionAngleDeg,
    int Frames,
    double? ExposureSec,
    FlatCalibration Calibration,
    double? BudgetSeconds);

public sealed record FlatsPlan(
    string TargetId,
    IReadOnlyList<FlatSet> Sets,
    double TotalSeconds,
    bool BudgetComplete,
    IReadOnlyList<string> Warnings);

/// <summary>The v1 flats numbers (docs/v1-thresholds.md). Not user-editable in v1.</summary>
public static class FlatsRules
{
    public const int FramesPerSet = 30;

    /// <summary>Download and settling time added to every frame.</summary>
    public const double OverheadPerFrameSec = 2.0;

    /// <summary>Filter wheel, rotator move and settling, once per set.</summary>
    public const double SetupPerSetSec = 30.0;
}

public static class FlatsPlanner
{
    private static readonly TimeSpan Noise = TimeSpan.FromMinutes(1);

    private sealed record Use(FilterRole Role, string? Name, Filter? Filter, List<(DateTime Start, DateTime End)> Spans);

    /// <summary>
    /// The flats a Night's imaging of one pick needs: a set per filter it uses and per orientation it uses it in. The
    /// owner decides when to take them; this only says how many and for how long.
    /// </summary>
    public static FlatsPlan For(Pick pick, Site site, Rig rig, Thresholds? thresholds = null)
    {
        var limits = thresholds ?? Thresholds.Default;
        var uses = new List<Use>();
        void Add(ImagingMode mode, FilterRole role, IEnumerable<(DateTime, DateTime)> spans)
        {
            var kind = mode == ImagingMode.Narrowband ? FilterKind.Narrowband : FilterKind.Broadband;
            var filter = FilterSegments.Find(rig, role, kind);
            var use = uses.FirstOrDefault(u => u.Role == role && u.Name == filter?.Name)
                ?? new Use(role, filter?.Name, filter, new List<(DateTime, DateTime)>());
            if (!uses.Contains(use))
                uses.Add(use);
            use.Spans.AddRange(spans);
        }

        if (pick.Segments.Count > 0)
            foreach (var segment in pick.Segments)
                Add(segment.Mode, segment.Role, new[] { (segment.StartUtc, segment.EndUtc) });
        else
            Add(pick.Mode, FilterSegments.RoleFor(pick.Mode, pick.Target, site), pick.Windows.Select(w => (w.StartUtc, w.EndUtc)));

        // The camera angle the export writes, so a flats set can be matched to the lights by the number in the sequence.
        var before = FrameAim.CameraAngleDeg(pick);
        var warnings = new List<string>();
        var sets = new List<FlatSet>();

        foreach (var use in uses.Where(u => u.Spans.Count > 0))
        {
            // The camera is in one orientation while the target is east of the meridian and the other while it is west.
            // A filter needs a set for each orientation it is used in; a minute of overlap either way is sample noise.
            var overlap = TimeSpan.Zero;
            var length = TimeSpan.Zero;
            foreach (var (start, end) in use.Spans)
            {
                length += end - start;
                foreach (var west in pick.WestOfMeridian)
                {
                    var from = start > west.StartUtc ? start : west.StartUtc;
                    var to = end < west.EndUtc ? end : west.EndUtc;
                    if (to > from)
                        overlap += to - from;
                }
            }

            var orientations = new List<FlatOrientation>();
            if (length - overlap > Noise)
                orientations.Add(FlatOrientation.BeforeFlip);
            if (overlap > Noise)
                orientations.Add(FlatOrientation.AfterFlip);

            foreach (var orientation in orientations)
                sets.Add(MakeSet(use, orientation, orientation == FlatOrientation.BeforeFlip ? before : (before + 180.0) % 360.0, rig, warnings, limits));
        }

        warnings.AddRange(RigWarnings(rig));
        var known = sets.Where(s => s.BudgetSeconds is not null).Sum(s => s.BudgetSeconds!.Value);
        return new FlatsPlan(pick.Target.Id, sets, known, sets.All(s => s.BudgetSeconds is not null), warnings.Distinct().ToList());
    }

    private static FlatSet MakeSet(Use use, FlatOrientation orientation, double positionAngle, Rig rig, List<string> warnings, Thresholds limits)
    {
        var exposure = use.Filter?.FlatExposureSec;
        if (use.Name is null)
            warnings.Add($"The Rig has no {(use.Role is FilterRole.DualBand or FilterRole.SiiOiii ? "narrowband" : "broadband")} filter for the {FilterRoles.DisplayName(use.Role)} flats.");
        else if (exposure is null)
            warnings.Add($"No typical flat exposure for '{use.Name}'; set flatExposureSec on that filter in the Rig file.");

        // Dark flats need darks enabled for the camera and a flat at least as long as the Rig's minimum; sky flats change
        // exposure frame to frame, so they cannot have matching dark flats.
        var darkFlats = rig.Camera.Darks != DarksSetting.None
            && rig.FlatsMethod == FlatsMethod.Panel
            && exposure is { } e && e >= rig.Camera.FlatDarkMinExposureSec;
        var calibration = new FlatCalibration(darkFlats, rig.Camera.FlatOffsetCorrection);

        double? budget = null;
        if (exposure is { } seconds)
        {
            var oneRun = limits.FramesPerSet * (seconds + limits.OverheadPerFrameSec);
            budget = oneRun + limits.SetupPerSetSec + (darkFlats ? oneRun : 0.0);
        }

        return new FlatSet(use.Filter?.SequenceName ?? use.Name, use.Role, orientation, positionAngle, limits.FramesPerSet, exposure, calibration, budget);
    }

    private static IEnumerable<string> RigWarnings(Rig rig)
    {
        if (rig.FlatsMethod == FlatsMethod.Sky)
            yield return "Sky flats: dark flats cannot be taken (the exposure changes frame to frame) and a flat cannot follow "
                + "the rotator; the offset correction is used instead.";
        if (rig.Camera.AmpGlow == AmpGlow.Strong)
            yield return "Strong amp glow: dark flats may be needed whatever the exposure, since nothing else corrects it; "
                + "enable darks for this camera.";
        if (!rig.Camera.Cooled)
            yield return "Uncooled sensor: dark current grows with temperature, so dark flats may be needed below the "
                + $"{rig.Camera.FlatDarkMinExposureSec.ToString("0.#", CultureInfo.InvariantCulture)} s minimum (no sourced limit); consider enabling darks.";
    }
}

