using System.Globalization;
using Planner.Data;
using Planner.Engine;
using Planner.Export.Nina;

namespace Planner.Core;

/// <summary>Text pieces for framing and flats, shared by the command line and the screens so they never disagree.</summary>
public static class DetailText
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static string Hms(double hours)
    {
        var total = (int)Math.Round(hours * 3600) % 86400;
        return $"{total / 3600:00}:{total / 60 % 60:00}:{total % 60:00}";
    }

    public static string Dms(double degrees)
    {
        var total = (int)Math.Round(Math.Abs(degrees) * 3600);
        return $"{(degrees < 0 ? '-' : '+')}{total / 3600:00}:{total / 60 % 60:00}:{total % 60:00}";
    }

    public static string Duration(double seconds)
    {
        var total = (int)Math.Round(seconds);
        return total < 60 ? $"{total} s" : total % 60 == 0 ? $"{total / 60} min" : $"{total / 60} min {total % 60} s";
    }

    public static string StatusLabel(CheckStatus status) => status switch
    {
        CheckStatus.Pass => "[pass]",
        CheckStatus.Warn => "[warn]",
        CheckStatus.Fail => "[FAIL]",
        _ => "[n/a ]",
    };


    /// <summary>"2 x 3 panels (6), 20% overlap, locked 2026-10-21" for a mosaic.</summary>
    public static string MosaicSummary(MosaicPlan mosaic) =>
        $"{mosaic.Columns} x {mosaic.Rows} panels ({mosaic.Panels.Count}), "
        + $"{(mosaic.OverlapFraction * 100).ToString("0", Invariant)}% overlap, "
        + (mosaic.LockedOn is { } lockedOn ? $"locked {lockedOn:yyyy-MM-dd}" : "not locked");

    public static string PanelText(MosaicPanel panel) =>
        $"{panel.Index} (column {panel.Column + 1}, row {panel.Row + 1}): RA {Hms(panel.RaHours)} Dec {Dms(panel.DecDeg)}, "
        + $"position angle {panel.PositionAngleDeg.ToString("0", Invariant)} degrees";

    /// <summary>The heading line of a flats plan.</summary>
    public static string FlatsHeading(Pick pick, FlatsPlan flats)
    {
        var name = pick.Target.Name is { } n ? $" ({n})" : "";
        var minutes = Math.Round(flats.TotalSeconds / 60.0).ToString("0", Invariant);
        return $"Flats plan for {pick.Target.Id}{name}: {flats.Sets.Count} set{(flats.Sets.Count == 1 ? "" : "s")}, about {minutes} min"
            + (flats.BudgetComplete ? "" : " (incomplete)");
    }

    /// <summary>One line per flats set: filter, side of the flip, position angle, frames and calibration.</summary>
    public static string FlatSetLine(FlatSet set)
    {
        var filter = set.FilterName ?? FilterRoles.DisplayName(set.Role);
        var side = set.Orientation == FlatOrientation.BeforeFlip ? "before the flip" : "after the flip";
        var calibration = set.Calibration.DarkFlats
            ? "with dark flats"
            : "offset correction: " + set.Calibration.OffsetCorrection switch
            {
                FlatOffsetCorrection.Synthetic => "synthetic",
                FlatOffsetCorrection.BiasFrames => "bias frames",
                _ => "none",
            };
        var frames = set.ExposureSec is { } exposure ? $"{set.Frames} x {exposure.ToString("0.###", Invariant)} s" : "exposure unknown";
        var budget = set.BudgetSeconds is { } seconds ? $", {Duration(seconds)}" : "";
        return $"{filter}, {side}, camera angle {set.PositionAngleDeg.ToString("0", Invariant)}: {frames}, {calibration}{budget}";
    }
}

/// <summary>
/// What the Frame stage draws for one pick: the sensor's field of view and the target's size to the same scale, a fit signal, how
/// much of the short side the target fills, and whether it is a single frame or a mosaic. Null without a Rig.
/// </summary>
public sealed record FrameVisual(
    double FovWidthDeg,
    double FovHeightDeg,
    double? ObjectMajorArcmin,
    double? ObjectMinorArcmin,
    TrafficScore Fit,
    double? FillPercent,
    string ModeText,
    int Panels,
    TrafficScore? Fill = null)
{
    public static FrameVisual? For(PlanResult result, Pick pick)
    {
        if (result.Rig is not { } rig)
            return null;

        var (width, height) = FieldOfView.For(rig);
        TrafficScore fit;
        double? fill = null;
        // One fit everywhere (#115): the framing part the Score used, as 0 to 10 rounded down, so Frame, Detail and Pro agree.
        if (pick.Framing is { } framing)
        {
            var part = pick.Breakdown?.FramingPart ?? framing.Fit;
            var score = (int)Math.Clamp(Math.Floor(part * 10.0 + 1e-9), 0, 10);
            // #306: a mosaic is measured against the whole grid, not one of its panels.
            fill = pick.Mosaic is { } grid && pick.Target.MajorAxisArcmin is > 0
                ? GridFill(grid, pick.Target.MajorAxisArcmin.Value, pick.Target.MinorAxisArcmin ?? pick.Target.MajorAxisArcmin.Value) * 100.0
                : framing.SizeRatio * 100.0;
            var hint = framing.Hint switch
            {
                FramingHint.TooSmall => ", too small",
                FramingHint.MosaicAvailable => $"; larger than one frame, so it counts {PickText.Percent(result.Limits.MosaicFramingFactor)}% of a full fit",
                _ => "",
            };
            fit = new TrafficScore("Fit", score, Favourability.Level(score),
                $"fits {PickText.Percent(part)}%: fills {(framing.SizeRatio * 100.0).ToString("0", CultureInfo.InvariantCulture)}% of the short side{hint}");
        }
        else
        {
            fit = new TrafficScore("Fit", null, null, "target size unknown");
        }

        var project = result.Projects.FirstOrDefault(p => p.TargetId == pick.Target.Id && p.FramingMode == FramingMode.Mosaic);
        var panels = pick.Mosaic?.Panels.Count ?? 0;
        var mosaic = pick.Mosaic is not null || project is not null;
        // A target larger than the sensor without a mosaic project: the mode says a mosaic is suggested, so Mode and Fit agree (#115).
        var overflows = fill is > 100.0 && !mosaic;
        var mode = mosaic ? (panels > 0 ? $"Mosaic, {panels} panels" : "Mosaic") : overflows ? "Single frame; a mosaic is suggested" : "Single frame";

        // Ten segments for the share of the short side up to 100 %, in the Fit's colour. A target spilling out of one frame is flagged
        // red rather than shown as a full meter (#115).
        var fillScore = fill is { } share
            ? share > 100.0
                ? new TrafficScore("Fill", 10, SignalLevel.Red, $"{share.ToString("0", CultureInfo.InvariantCulture)} %, larger than the {(pick.Mosaic is null ? "frame" : "mosaic")}")
                : new TrafficScore("Fill", (int)Math.Clamp(Math.Round(share / 10.0, MidpointRounding.AwayFromZero), 0, 10), fit.Level, $"{share.ToString("0", CultureInfo.InvariantCulture)} %")
            : null;
        return new FrameVisual(width, height, pick.Target.MajorAxisArcmin, pick.Target.MinorAxisArcmin, fit, fill, mode, panels, fillScore);
    }

    /// <summary>How much of the grid the target takes: its major axis against the grid's long side, its minor against the short.</summary>
    private static double GridFill(MosaicPlan grid, double majorArcmin, double minorArcmin)
    {
        var across = grid.PanelWidthDeg * (1 + (grid.Columns - 1) * (1 - grid.OverlapFraction));
        var down = grid.PanelHeightDeg * (1 + (grid.Rows - 1) * (1 - grid.OverlapFraction));
        return Math.Max(majorArcmin / 60.0 / Math.Max(across, down), minorArcmin / 60.0 / Math.Min(across, down));
    }
}

/// <summary>What the Frame stage shows for one pick, as ready-made lines.</summary>
public static class FrameText
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static List<string> Lines(PlanResult result, Pick pick, LocalTime local)
    {
        var lines = new List<string>();
        if (result.Rig is { } rig)
        {
            var (width, height) = FieldOfView.For(rig);
            // In arcmin, like the target size under it (#132), with the degrees after.
            lines.Add($"Field of view: {(width * 60).ToString("0.0", Invariant)} x {(height * 60).ToString("0.0", Invariant)} arcmin "
                + $"({width.ToString("0.00", Invariant)} x {height.ToString("0.00", Invariant)} degrees, Rig {rig.Name})");
            lines.Add($"Pixel scale: {Sampling.Line(Sampling.ArcsecPerPixel(rig))} (computed)");
        }
        else
        {
            lines.Add("Rig: none selected; framing needs a Rig (choose one in the top bar).");
        }

        lines.Add(
            pick.Target.MajorAxisArcmin is { } major
                ? $"Target size: {major.ToString("0.0", Invariant)} x {(pick.Target.MinorAxisArcmin ?? major).ToString("0.0", Invariant)} arcmin"
                : "Target size: unknown");

        if (pick.Framing is { } framing)
            lines.Add($"Framing: {PickText.FramingLine(framing, pick.Breakdown?.FramingPart)}");

        // A frame placed by hand (FRAME-007) is a manual value with the computed one beside it (DATA-003).
        if (pick.Placement is { } placement)
        {
            lines.Add(
                $"Camera angle: {placement.CameraAngleDeg.ToString("0", Invariant)} degrees "
                + $"(manual; computed {FrameAim.ComputedCameraAngleDeg(pick).ToString("0", Invariant)}; the export writes this number)");
            var (ra, dec) = FrameAim.Centre(pick);
            lines.Add($"Frame centre: {OffsetText(placement)} (RA {DetailText.Hms(ra)} Dec {DetailText.Dms(dec)}, manual)");
        }
        else if (pick.Framing is { } computed)
        {
            // A mosaic's own angle is the grid's (#410): the exports write one frame on the target, so the two numbers are named apart.
            var writes = pick.Mosaic is null ? "the export writes this number" : "the export writes this number for one frame on the target, not for the mosaic";
            lines.Add(
                $"Camera angle: {FramingRules.CameraAngleDeg(computed.PositionAngleDeg).ToString("0", Invariant)} degrees "
                + $"(the long side's {computed.PositionAngleDeg.ToString("0", Invariant)} plus 90; {writes})");
        }

        if (pick.Mosaic is { } grid)
            lines.Insert(lines.FindIndex(l => l.StartsWith("Camera angle: ", StringComparison.Ordinal)) is var at and >= 0 ? at : lines.Count,
                $"Mosaic camera angle: {FramingRules.CameraAngleDeg(grid.PositionAngleDeg).ToString("0", Invariant)} degrees (the grid's; the panels are not exported)");

        var project = result.Projects.FirstOrDefault(p => p.TargetId == pick.Target.Id && p.FramingMode == FramingMode.Mosaic);
        lines.Add(pick.Mosaic is not null || project is not null ? "Mode: mosaic" : "Mode: single frame");

        if (pick.MeridianCrossingUtc is { } crossing)
            lines.Add($"Meridian: crosses at {local.Clock(crossing)}");
        if (pick.WestOfMeridian.Count > 0)
            lines.Add("After the flip (west of the meridian): " + string.Join(", ", pick.WestOfMeridian.Select(w => $"{local.Clock(w.StartUtc)}-{local.Clock(w.EndUtc)}")));

        if (pick.Mosaic is { } mosaic)
        {
            lines.Add($"Mosaic: {DetailText.MosaicSummary(mosaic)}");
            foreach (var panel in mosaic.Panels)
                lines.Add($"Panel {DetailText.PanelText(panel)}");
        }

        return lines;
    }

    /// <summary>"12.5 arcmin west, 20.0 arcmin north of the target", or "on the target".</summary>
    public static string OffsetText(FramePlacement placement)
    {
        string Part(double arcmin, string plus, string minus) =>
            $"{Math.Abs(arcmin).ToString("0.0", Invariant)} arcmin {(arcmin < 0 ? minus : plus)}";

        return Math.Abs(placement.OffsetEastArcmin) < 0.05 && Math.Abs(placement.OffsetNorthArcmin) < 0.05
            ? "on the target"
            : $"{Part(placement.OffsetEastArcmin, "east", "west")}, {Part(placement.OffsetNorthArcmin, "north", "south")} of the target";
    }
}

/// <summary>What Preflight needs from outside the plan: the clock, the state of the NINA template file and the active station (#340).</summary>
public sealed record PreflightContext(
    DateTimeOffset Now, TemplateState Template, string TemplatePath, TimeZoneInfo? LocalZone = null, IReadOnlyList<string>? StationFilters = null,
    StationInfo? Station = null, StationReach StationReach = StationReach.Unknown)
{
    /// <param name="stationFilters">The filter names the active station's wheel reported, once connected; null leaves the check not done.</param>
    /// <param name="station">The active station, or null when none is set up.</param>
    /// <param name="reach">Whether the station answered its last check (#378), from the same source as the rail.</param>
    public static PreflightContext Load(
        string dataFolder, string? templateSetting, DateTimeOffset now, IReadOnlyList<string>? stationFilters = null, StationInfo? station = null,
        StationReach reach = StationReach.Unknown)
    {
        var (state, path) = NinaTemplateFile.Inspect(DataFolder.Resolve(dataFolder), templateSetting);
        return new PreflightContext(now, state, path, StationFilters: stationFilters, Station: station, StationReach: reach);
    }
}

/// <summary>One Preflight check as a signal: the title, the detail text, and the 0 to 10 score with its level.</summary>
/// <summary>What the app can do to put a Preflight check right (#86); None when it passes or nothing in the app can fix it.</summary>
public enum PreflightFix { None, ChooseTemplate, OpenStations, OpenExport, EditRig, EditLocation, Refresh, OpenHorizonFolder }

public sealed record PreflightRow(string Title, string Detail, TrafficScore Signal, string Mark, PreflightFix Fix = PreflightFix.None, string FixLabel = "", string Short = "")
{
    /// <summary>The full detail is shown under a check that does not pass (#261); a passing one is its mark and short value.</summary>
    public bool ShowDetail => Signal.Level != SignalLevel.Green;

    /// <summary>A failing check opens its detail on its tile (#388); the others keep it behind the tile's "i".</summary>
    public bool IsFail => Signal.Level == SignalLevel.Red;

    /// <summary>Whether the tile has anything behind its "i": a detail, or the flats' sets on the Flats plan check.</summary>
    public bool HasMore => !string.IsNullOrEmpty(Detail) || Title == "Flats plan";

    public static PreflightRow From(PreflightCheck check, string detail)
    {
        int? score = check.Status switch { CheckStatus.Pass => 10, CheckStatus.Warn => 6, CheckStatus.Fail => 2, _ => null };
        var (fix, label) = check.Status == CheckStatus.Pass ? (PreflightFix.None, "") : check.Id switch
        {
            "template" => (PreflightFix.ChooseTemplate, "Choose template…"),
            // #125, #340: without a connected station the way is to connect it; with one, a missing name is mapped on the Rig's filters.
            // #378: connect only when the station did not answer (or was not asked); a station that answered has nothing to connect.
            "stationfilters" => check.Status != CheckStatus.NotChecked ? (PreflightFix.EditRig, "Filter names in Settings, Rigs")
                : check.Mark == SignalLevel.Yellow ? (PreflightFix.None, "")
                : (PreflightFix.OpenStations, "Connect the station"),
            "rig" => (PreflightFix.EditRig, "Rig settings"),
            // #125: the app cannot draw a horizon yet (#53); it opens the folder its file goes in. Sky darkness is set in Settings.
            "site" => check.Detail.Contains("no horizon profile") ? (PreflightFix.OpenHorizonFolder, "Open the horizons folder") : (PreflightFix.EditLocation, "Site settings"),
            "forecast" => (PreflightFix.Refresh, "Plan again"),
            _ => (PreflightFix.None, ""),
        };
        return new PreflightRow(check.Title, detail, new TrafficScore(check.Title, score, score is { } s ? Favourability.Level(s) : check.Mark, detail),
            DetailText.StatusLabel(check.Status), fix, label, check.Short ?? DetailText.StatusLabel(check.Status).Trim('[', ']'));
    }
}

/// <summary>What the Preflight stage shows for one pick: the automatic checks and the flats plan, as lines.</summary>
/// <summary>One part of the Preflight tally: an outcome, how many checks had it, and its level (none for not checked).</summary>
public sealed record TallyPart(string Label, int Count, SignalLevel? Level);

public sealed record PreflightScreen(
    string Heading,
    IReadOnlyList<string> Checks,
    string? Attribution,
    IReadOnlyList<string> Flats,
    IReadOnlyList<string> ProLines,
    PreflightReport Report,
    IReadOnlyList<PreflightRow> Rows,
    TrafficScore? Night = null)
{
    /// <summary>
    /// The checks by outcome, as the segmented bar draws them (#254): pass, warn, fail and not checked, each with its count and level
    /// (none for not checked), always in that order.
    /// </summary>
    public IReadOnlyList<TallyPart> TallyParts => new[]
    {
        new TallyPart("pass", Report.Checks.Count(c => c.Status == CheckStatus.Pass), SignalLevel.Green),
        new TallyPart("warn", Report.Checks.Count(c => c.Status == CheckStatus.Warn), SignalLevel.Yellow),
        new TallyPart("fail", Report.Checks.Count(c => c.Status == CheckStatus.Fail), SignalLevel.Red),
        new TallyPart("not checked", Report.Checks.Count(c => c.Status == CheckStatus.NotChecked), null),
    };

    /// <summary>The tally in words, "5 pass, 1 warn, 1 not checked", as a screen reader says the bar.</summary>
    public string Tally => string.Join(", ", TallyParts.Where(p => p.Count > 0).Select(p => $"{p.Count} {p.Label}"));

    /// <summary>How many checks did not run (#378).</summary>
    public int NotCheckedCount => Report.Checks.Count(c => c.Status == CheckStatus.NotChecked);

    /// <summary>
    /// The count beside the 0 to 10 (#378): "9 checked · 1 not checked", so a score of the checks that ran never reads as all of them.
    /// Empty when every check ran.
    /// </summary>
    public string CheckedText => NotCheckedCount == 0 ? ""
        : $"{Report.Checks.Count - NotCheckedCount} checked · {NotCheckedCount} not checked";

    /// <summary>
    /// Every check that could run passed (#262): none warns or fails and at least one ran. A check not run (no NINA connected) is grey
    /// on the bar and does not stand in the way; a Today card then offers Export.
    /// </summary>
    public bool AllChecksPass => Report.Checks.Any(c => c.Status == CheckStatus.Pass)
        && Report.Checks.All(c => c.Status is CheckStatus.Pass or CheckStatus.NotChecked);

    /// <summary>
    /// The share of the checks run that pass, out of ten (#86); a check not run is left out (#254). Held inside the band that says
    /// whether the night is ready (#131, ADR 0005): at most 4 (red) with a failure, at most 7 (yellow) with warnings only, so the
    /// number and its colour never disagree. None when no check could run.
    /// </summary>
    public int? ReadyScore
    {
        get
        {
            var run = Report.Checks.Count(c => c.Status != CheckStatus.NotChecked);
            if (run == 0)
                return null;
            var share = (int)Math.Round(10.0 * Report.Checks.Count(c => c.Status == CheckStatus.Pass) / run, MidpointRounding.AwayFromZero);
            return Report.Checks.Any(c => c.Status == CheckStatus.Fail) ? Math.Min(share, 4)
                : Report.Checks.Any(c => c.Status == CheckStatus.Warn) ? Math.Clamp(share, 5, 7)
                : Math.Max(share, 8);
        }
    }

    public SignalLevel ReadyLevel => Favourability.Level(ReadyScore ?? 0);

    /// <summary>The PC's and the Site's offsets from UTC at dusk of the planned Night.</summary>
    private static ClockOffsets ClockFor(PlanResult result, PreflightContext context)
    {
        var at = result.Plan.Night.DuskUtc ?? context.Now.UtcDateTime;
        var site = TimeZoneInfo.FindSystemTimeZoneById(result.Site.TimeZone);
        var pc = context.LocalZone ?? TimeZoneInfo.Local;
        return new ClockOffsets((int)pc.GetUtcOffset(at).TotalMinutes, (int)site.GetUtcOffset(at).TotalMinutes);
    }

    /// <summary>
    /// What the export would say about this target with the template, by running it with the default choices (backup, flats) and
    /// writing nothing (#114). Null when there is nothing to try: no readable template, no pick, no Rig or no night.
    /// </summary>
    private static IReadOnlyList<string>? TemplateProblems(PlanResult result, Pick? pick, PreflightContext context)
    {
        // A filter the Rig lacks is the Rig check's to say (#487); no template can put it right.
        if (context.Template != TemplateState.Valid || pick is null or { NeedsFilter: not null } || pick.UsableHours <= 0 || result.Rig is null || result.Plan.Night.DuskUtc is null)
            return null;

        try
        {
            StationExports.Nina.Build(result, ExportFlow.Choose(result, pick.Target.Id, null, false, null), new ExportInputs(context.Now.UtcDateTime, File.ReadAllText(context.TemplatePath)));
            return Array.Empty<string>();
        }
        catch (ExportException ex)
        {
            return ex.Problems;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>The Site's file name, which names its horizon file too.</summary>
    internal static string SiteFileName(PlanResult result) => result.SiteFileName ?? result.Site.Name;

    public static PreflightScreen For(PlanResult result, Pick? pick, PreflightContext context)
    {
        var flats = pick is null || result.Rig is null ? null : FlatsPlanner.For(pick, result.Site, result.Rig, result.Limits);
        var report = Preflight.Run(new PreflightInputs(
            result.Site, result.Rig, result.Forecast?.Snapshot, context.Now.UtcDateTime, context.Template, flats,
            ClockFor(result, context), context.StationFilters, result.Limits, TemplateProblems(result, pick, context), context.Station, context.StationReach,
            NeedsFilter: pick?.NeedsFilter));

        var rows = report.Checks.Select(check =>
        {
            var detail = check.Detail;
            // The real place, once and in the PC's own form (#85): not a fixed astro-data path, and no mixed slashes. A template that
            // passes needs no path (#261).
            if (check.Id == "template" && check.Status != CheckStatus.Pass)
                detail += $" Asterly looked for {Path.GetFullPath(context.TemplatePath)}.";
            if (check.Id == "template" && check.Status == CheckStatus.Pass && NinaTemplateFile.IsSimple(context.TemplatePath))
                detail += " It is Asterly's simple template: try the sequence with NINA's simulators first.";
            if (check.Id == "site" && check.Detail.Contains("no horizon profile"))
                detail += $" A horizon profile is read from the horizons folder of the data folder, as {SiteFileName(result)}.json (docs/settings.md); "
                    + "the app cannot draw one yet.";
            if (check.Id == "forecast" && result.Forecast?.Problem is { } problem)
                detail += $" (fetch failed: {problem})";
            return PreflightRow.From(check, detail);
        }).ToList();
        var checks = rows.Select(r => $"{r.Mark} {r.Title}: {r.Detail}").ToList();

        var flatLines = new List<string>();
        var pro = new List<string>();
        if (flats is { Sets.Count: > 0 } && pick is not null)
        {
            flatLines.Add(DetailText.FlatsHeading(pick, flats));
            flatLines.AddRange(flats.Sets.Select(DetailText.FlatSetLine));
            flatLines.AddRange(flats.Warnings.Select(w => $"Warning: {w}"));
        }

        var night = NightChip(result);

        // The heading names the target the checks are for (its flats, its sequence) and is written like the other headings (#86).
        var forTarget = pick is null ? "" : $"{pick.Target.Id}{(pick.Target.Name is { } targetName ? $" ({targetName})" : "")} on ";
        return new PreflightScreen(
            $"Preflight for {forTarget}the night of {LocalTime.Date(result.Plan.Night.Night.LocalDate)} at {result.Site.Name}: {(report.Ready ? "rig ready" : "rig not ready")}",
            checks,
            result.Forecast?.Attribution,
            flatLines,
            pro,
            report,
            rows,
            night);
    }

    /// <summary>The app's heading (#261): the rig's word alone; target, night and Site are the top bar's.</summary>
    /// <remarks>#291: with warnings it says how many, so the word never stands alone beside a yellow tally.</remarks>
    public string RigText
    {
        get
        {
            if (!Report.Ready)
                return "Rig not ready";
            var warnings = Report.Checks.Count(c => c.Status == CheckStatus.Warn);
            var parts = new List<string>();
            if (warnings > 0)
                parts.Add($"{warnings} warning{(warnings == 1 ? "" : "s")}");
            if (NotCheckedCount > 0)
                parts.Add($"{NotCheckedCount} not checked");   // #378: a ready rig with a check left open says so
            return parts.Count == 0 ? "Rig ready" : $"Rig ready, {string.Join(", ", parts)}";
        }
    }

    /// <summary>
    /// The night's verdict with the Weather score Today shows (#180), as the chip beside Preflight's heading and on Pick's Situation
    /// (#261), so a No-go night is never read as "ready". No forecast, no chip; an old one (#485) is named without a score.
    /// </summary>
    public static TrafficScore? NightChip(PlanResult result) =>
        result.Plan.Conditions.Verdict is { } verdict && Tonight.Scores(result, null)[0] is { Value: not null } weather
            ? weather with
            {
                Label = "Night",
                Detail = $"{verdict.Level switch { VerdictLevel.Go => "Go", VerdictLevel.Marginal => "Marginal", _ => "No-go" }} · {weather.Detail}",
            }
            : result.Plan.Conditions.ForecastOld ? new TrafficScore("Night", null, null, $"old forecast, {OldForecast.Age(result)}")
            : null;
}
