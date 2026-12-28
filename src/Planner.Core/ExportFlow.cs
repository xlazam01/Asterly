using Planner.Engine;
using Planner.Export.Nina;

namespace Planner.Core;

/// <summary>What is to be exported: the primary target, an optional backup and where the flats go.</summary>
public sealed record ExportChoice(Pick Primary, Pick? Backup, FlatsPlacement Flats);

/// <summary>One stretch of a lane: where it runs on the night's axis (0 to 1) and the filter it is imaged through.</summary>
public sealed record LaneStretch(double From, double To, string Label);

/// <summary>
/// A lane of the export (#261): its role (Target, Backup or Flats), the target's identifier or the flats' count, its stretches, and
/// a note: why it is empty, or for the flats what the user does by hand (#275). The clocks are its first start and last end (#285).
/// </summary>
public sealed record ExportLane(string Role, string Name, IReadOnlyList<LaneStretch> Stretches, string? Note, string? StartClock = null, string? EndClock = null);

/// <summary>The export's lanes on the night strip's axis, with the primary target's meridian flip.</summary>
public sealed record ExportLanes(string StartLabel, string EndLabel, IReadOnlyList<ExportLane> Lanes, double? FlipAt, string? FlipLabel);

/// <summary>
//// The export as the command line and the app run it: choose the targets and the flats from the plan by the rules, build the
/// file with the export of the station's type (<see cref="StationExports"/>, #340), and save it as one file per Night.
/// </summary>
public static class ExportFlow
{
    /// <summary>What Export says for a smart telescope (CAT-006): it does not run NINA; a device plan export is a later issue.</summary>
    public static string SmartTelescopeExport(SmartTelescope device) =>
        $"{device.Name} is a smart telescope and does not run NINA; there is no sequence to export. Plan with Pick and Frame and set the target up in the device's own app.";

    public static ExportChoice Choose(PlanResult result, string? targetId, string? backupId, bool noBackup, FlatsPlacement? flats)
    {
        if (result.Rig is null)
            throw new ExportException(new[] { "The export needs a Rig: choose one." });
        if (result.Rig.Device is { } device)
            throw new ExportException(new[] { SmartTelescopeExport(device) });
        if (result.Plan.Night.DuskUtc is not { } dusk)
            throw new ExportException(new[] { "There is no dark on this date (the Sun stays above -12°), so there is nothing to export." });

        var usable = result.Plan.Picks.Where(p => p.UsableHours > 0).ToList();
        Pick Find(string id, string what) =>
            result.Plan.Picks.FirstOrDefault(p => string.Equals(p.Target.Id, id, StringComparison.OrdinalIgnoreCase))
            ?? throw new ExportException(new[] { $"{id} is not a candidate for the {what}: it is not in the catalogue, or the candidate filter leaves it out (star it or start a Project to keep it)." });

        var primary = targetId is null ? usable.FirstOrDefault() : Find(targetId, "target");
        if (primary is null || primary.UsableHours <= 0)
            throw new ExportException(new[] { $"{(primary is null ? "No target" : PickName(primary))} has no Usable time on this Night; there is nothing to export." });

        // The sequence starts at the dusk of the primary's own dark: astronomical for broadband, nautical otherwise (#243).
        var start = result.Plan.Night.DuskFor(primary) ?? dusk;
        // A backup nobody asked for by name must be one the Rig has a filter for (#486), or the whole export would be refused.
        var backup = noBackup ? null : backupId is not null ? Find(backupId, "backup")
            : BackupTarget.Choose(usable.Where(p => p.NeedsFilter is null).ToList(), primary, start, result.Limits);
        return new ExportChoice(primary, backup, flats ?? NinaExporter.DefaultFlatsPlacement(result.Rig, primary, start));
    }

    /// <summary>
    /// What the sequence will hold, from the plan alone, so it is shown before writing and also while the export is blocked (#126):
    /// each target's filters and times, and the flats with their filters and frames.
    /// </summary>
    /// <param name="flatsOnly">The flats line alone, for Export, whose lanes draw the targets with their filters and times (#285).</param>
    public static IReadOnlyList<string> Contents(PlanResult result, ExportChoice choice, bool flatsOnly = false)
    {
        var local = new LocalTime(result.Site.TimeZone);
        string Stretch(DateTime from, DateTime to) => $"{local.Clock(from)}–{local.Clock(to)}";
        string Imaging(Pick pick) => string.Join(", ", ExportSegments.For(pick, result.Site, result.Rig)
            .Select(s => $"{s.FilterName ?? FilterRoles.DisplayName(s.Role)} {Stretch(s.StartUtc, s.EndUtc)}"));

        var lines = new List<string>();
        if (!flatsOnly)
        {
            lines.Add($"{choice.Primary.Target.Id}: {Imaging(choice.Primary)}");
            if (choice.Backup is { } backup)
                lines.Add($"Backup {backup.Target.Id}: {Imaging(backup)}");
        }
        if (choice.Flats == FlatsPlacement.None || result.Rig is null)
            lines.Add("Flats: none");
        else if (FlatsPlanner.For(choice.Primary, result.Site, result.Rig, result.Limits) is { Sets.Count: > 0 } flats)
            lines.Add($"Flats {(choice.Flats == FlatsPlacement.StartOfNight ? "at the start of the night" : "after capture")}: "
                + string.Join("; ", flats.Sets.Select(DetailText.FlatSetLine)));
        return lines;
    }

    /// <summary>
    /// What the export will hold, drawn before it is made (#87, #261): a lane for the target and one for the backup on the axis of the
    /// night strip (sunset to sunrise), each stretch the sequence images named by its filter, and the target's meridian flip. Without
    /// a backup its lane says why (#116): left out by the owner, or no target meets the backup rule. Null without a sky profile.
    /// </summary>
    public static ExportLanes? Lanes(PlanResult result, ExportChoice choice, bool backupWanted = true)
    {
        if (choice.Primary.Sky is not { TimesUtc: { Count: > 1 } times })
            return null;

        var local = new LocalTime(result.Site.TimeZone);
        var span = (times[^1] - times[0]).TotalSeconds;
        double At(DateTime utc) => Math.Clamp((utc - times[0]).TotalSeconds / span, 0.0, 1.0);
        IReadOnlyList<LaneStretch> Stretches(Pick pick) =>
            ExportSegments.For(pick, result.Site, result.Rig)
                .Select(s => new LaneStretch(At(s.StartUtc), At(s.EndUtc), s.FilterName ?? FilterRoles.DisplayName(s.Role))).ToList();

        var limits = result.Limits;
        var number = System.Globalization.CultureInfo.InvariantCulture;
        var backup = choice.Backup is { } chosen
            ? new ExportLane("Backup", chosen.Target.Id, Stretches(chosen), null)
            : new ExportLane("Backup", "none", Array.Empty<LaneStretch>(), backupWanted
                ? $"none qualifies: no other target is usable for {limits.BackupMinStartMinutes.ToString("0", number)} minutes from dusk "
                  + $"and {limits.BackupMinSeparationDeg.ToString("0", number)}° or more from {choice.Primary.Target.Id}"
                : "not included");
        var flip = choice.Primary.MeridianCrossingUtc is { } crossing && crossing > times[0] && crossing < times[^1] ? crossing : (DateTime?)null;

        // #285: each lane says its first start and last end at its ends, so no text line repeats it.
        (DateTime, DateTime)? Span(Pick pick) =>
            pick.Segments.Count > 0 ? (pick.Segments.Min(s => s.StartUtc), pick.Segments.Max(s => s.EndUtc))
            : pick.Windows.Count > 0 ? (pick.Windows.Min(w => w.StartUtc), pick.Windows.Max(w => w.EndUtc))
            : null;
        ExportLane Clocked(ExportLane lane, Pick? pick) =>
            pick is not null && Span(pick) is (DateTime from, DateTime to) ? lane with { StartClock = local.Clock(from), EndClock = local.Clock(to) } : lane;

        var lanes = new List<ExportLane>
        {
            Clocked(new ExportLane("Target", choice.Primary.Target.Id, Stretches(choice.Primary), null), choice.Primary),
            Clocked(backup, choice.Backup),
        };

        // #285: the flats as a block on their own lane, before capture or after it; the second side's rotator move is noted there (#275).
        if (choice.Flats != FlatsPlacement.None && result.Rig is not null
            && FlatsPlanner.For(choice.Primary, result.Site, result.Rig, result.Limits) is { Sets.Count: > 0 } flats
            && Span(choice.Primary) is (DateTime first, DateTime last))
        {
            // Before the night's first capture, the backup's included, or after the target's last.
            var length = TimeSpan.FromSeconds(flats.TotalSeconds);
            var opening = choice.Backup is { } other && Span(other) is (DateTime backupFirst, _) && backupFirst < first ? backupFirst : first;
            var (start, end) = choice.Flats == FlatsPlacement.StartOfNight ? (opening - length, opening) : (last, last + length);
            var count = $"{flats.Sets.Count} set{(flats.Sets.Count == 1 ? "" : "s")}";
            lanes.Add(new ExportLane("Flats", count, new[] { new LaneStretch(At(start), At(end), "") },
                NinaExporter.NeedsRotatorByHand(flats) ? "second side: turn the rotator by hand" : null,
                local.Clock(start), local.Clock(end)));
        }

        return new ExportLanes(
            "Sunset " + local.Clock(times[0]), "Sunrise " + local.Clock(times[^1]),
            lanes, flip is { } f ? At(f) : null, flip is { } at ? $"Flip {local.Clock(at)}" : null);
    }

    /// <summary>The file for one Night and target: &lt;data&gt;/exports/&lt;date&gt;-&lt;target&gt;.json, or the path given.</summary>
    /// <param name="suffix">Added to the name before ".json", so a Polaris document does not replace the NINA file of the same night and target (STN-004).</param>
    public static string PathFor(string dataFolder, PlanResult result, ExportChoice choice, string? explicitPath, string suffix = "") =>
        explicitPath ?? Path.Combine(
            dataFolder, "exports",
            $"{result.Plan.Night.Night.LocalDate:yyyy-MM-dd}-{string.Concat(choice.Primary.Target.Id.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_'))}{suffix}.json");

    /// <summary>The name suffix of a Polaris document's file.</summary>
    public const string PolarisSuffix = "-polaris";

    public static string Save(string path, ExportResult exported)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, exported.Json + "\n");
        return path;
    }

    /// <summary>
    /// The NINA sequence check (#254): the written file read back and checked as NINA would load it. It was a Preflight check that
    /// could never pass before the export, so it moved here, after the file is written.
    /// </summary>
    public static PreflightCheck CheckWritten(string path)
    {
        const string Id = "sequence", Title = "NINA sequence";
        try
        {
            var (ids, problems) = NinaExporter.CheckSequence(File.ReadAllText(path));
            return problems.Count == 0
                ? new PreflightCheck(Id, Title, CheckStatus.Pass,
                    $"The written file reads back as a NINA sequence: {ids} ids, each once, and every reference defined before it is used.")
                : new PreflightCheck(Id, Title, CheckStatus.Fail, $"The written file would not load in NINA: {string.Join("; ", problems)}.");
        }
        catch (System.Text.Json.JsonException ex)
        {
            return new PreflightCheck(Id, Title, CheckStatus.Fail, $"The written file is not JSON: {ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new PreflightCheck(Id, Title, CheckStatus.Fail, $"The written file could not be read back: {ex.Message}");
        }
    }

    private static string PickName(Pick pick) => pick.Target.Name ?? pick.Target.Id;
}
