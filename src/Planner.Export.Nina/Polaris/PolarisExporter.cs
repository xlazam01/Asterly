using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Planner.Engine;
using Planner.Export.Nina;

namespace Planner.Export.Polaris;

/// <summary>
/// What the Rig and the plan do not know and a Polaris sequence needs (docs/research/polaris-api.md): the length of one light frame,
/// gain and offset, and the cooling set point. Defaults are stated, not guessed silently; the CLI shows them.
/// </summary>
public sealed record PolarisOptions(
    double SubExposureSeconds = 180,
    int? Gain = null,
    int? Offset = null,
    int Binning = 1,
    double CoolTempC = -10,
    double SunAltitudeDeg = -18,
    int DitherEveryFrames = 3,
    double DitherPixels = 5);

/// <summary>Everything one Polaris export needs. The engine's plan is already made. One Night per export, as for NINA.</summary>
public sealed record PolarisRequest(
    Site Site,
    Rig Rig,
    DateOnly Night,
    DateTime DuskUtc,
    Pick Primary,
    Pick? Backup,
    FlatsPlacement Flats,
    DateTime NowUtc,
    PolarisOptions? Options = null,
    Thresholds? Thresholds = null,
    LightFrames? LightOverride = null);

/// <summary>
/// Builds a Polaris Advanced Sequencer document (SequenceDocument, version 1) for one Night from the plan. It builds the tree from
/// Polaris's own types; it does not read a NINA template. Times are UTC "HH:mm", as the Polaris conditions take them. Ids are
/// numbered from 1 so the same plan gives the same file.
/// </summary>
public static class PolarisExporter
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static ExportResult Export(PolarisRequest request)
    {
        // STN-003: the Rig's light frames (and an override on top) win over the built-in defaults.
        var light = request.Rig.LightWith(request.LightOverride);
        var options = request.Options ?? new PolarisOptions();
        options = options with
        {
            SubExposureSeconds = light.ExposureSec ?? options.SubExposureSeconds,
            Gain = light.Gain ?? options.Gain,
            Offset = light.Offset ?? options.Offset,
            Binning = light.Binning ?? options.Binning,
        };
        var problems = new List<string>();
        var warnings = new List<string>();
        var notes = new List<string>();
        var summary = new List<string> { $"Night of {request.Night:yyyy-MM-dd} at {request.Site.Name} (Polaris)" };
        var zone = TimeZoneInfo.FindSystemTimeZoneById(request.Site.TimeZone);
        var next = 0;

        JsonObject Node(string type, string name, Action<JsonObject>? fill = null)
        {
            var node = new JsonObject { ["id"] = (++next).ToString("x32", Invariant), ["name"] = name, ["$type"] = type };
            fill?.Invoke(node);
            return node;
        }

        JsonObject Container(string type, string name, IEnumerable<JsonNode> items, Action<JsonObject>? fill = null) =>
            Node(type, name, n =>
            {
                n["items"] = new JsonArray(items.ToArray());
                n["triggers"] = new JsonArray();
                n["conditions"] = new JsonArray();
                n["isLoop"] = false;
                n["attempts"] = 1;
                n["errorBehavior"] = "AbortRun";
                fill?.Invoke(n);
            });

        string Clock(DateTime utc)
        {
            var rounded = new DateTime(utc.Year, utc.Month, utc.Day, utc.Hour, utc.Minute, 0, DateTimeKind.Utc).AddMinutes(utc.Second >= 30 ? 1 : 0);
            return rounded.ToString("HH:mm", Invariant);
        }

        string LocalClock(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone).ToString("HH:mm", Invariant);

        JsonObject Exposure(string name, string? filter, double seconds, int count, string imageType, string? target) =>
            Node("TakeExposure", name, n =>
            {
                n["exposureSeconds"] = seconds;
                n["count"] = count;
                if (options.Gain is { } gain) n["gain"] = gain;
                if (options.Offset is { } offset) n["offset"] = offset;
                n["binning"] = options.Binning;
                if (filter is not null) n["filter"] = filter;
                if (target is not null) n["targetName"] = target;
                n["imageType"] = imageType;
                n["attempts"] = 1;
                n["errorBehavior"] = "AbortRun";
            });

        var primarySegments = SegmentsOf(request.Primary, request, problems);
        var backupSegments = request.Backup is null ? new List<FilterSegment>() : SegmentsOf(request.Backup, request, problems);
        var flatsPlan = request.Flats == FlatsPlacement.None ? null : FlatsPlanner.For(request.Primary, request.Site, request.Rig, request.Thresholds);
        if (problems.Count > 0)
            throw new ExportException(problems);

        var cooled = request.Rig.Camera.Cooled;
        var prologue = new List<JsonNode> { Node("UnparkMount", "Unpark mount") };
        if (cooled)
            prologue.Add(Node("CoolCamera", "Cool camera", n => { n["targetTempC"] = options.CoolTempC; n["toleranceDegC"] = 1.0; n["timeoutSeconds"] = 600; n["errorBehavior"] = "ContinueOnError"; }));
        prologue.Add(Node("WaitForSunBelowHorizon", "Wait for dark", n => { n["sunAltitudeDeg"] = options.SunAltitudeDeg; n["timeoutSeconds"] = 43200; }));
        prologue.Add(Node("StartGuiding", "Start guiding", n => { n["settlePixels"] = 1.5; n["settleTimeSeconds"] = 10; n["settleTimeoutSeconds"] = 120; n["recalibrate"] = false; }));
        prologue.Add(Node("AutoFocus", "Auto-focus"));

        var items = new List<JsonNode>(prologue);
        var crossesMidnight = false;

        // Flats: a TakeExposure per set. The panel brightness and the cover are the owner's (nothing in the Rig says which panel).
        void AddFlats(string label)
        {
            if (flatsPlan is null)
                return;
            var sets = flatsPlan.Sets.Where(s => s.FilterName is not null && s.ExposureSec is not null).ToList();
            foreach (var skipped in flatsPlan.Sets.Where(s => s.FilterName is not null && s.ExposureSec is null))
                warnings.Add($"No typical flat exposure for the filter '{skipped.FilterName}' in the Rig, so no flats were written for it.");
            if (sets.Count == 0)
                return;
            items.Add(Container("Sequential", label, sets.Select(s => (JsonNode)Exposure(
                $"Flats {s.FilterName}", FilterName(request.Rig, s.FilterName!), s.ExposureSec!.Value, s.Frames, "Flat", null))));
            summary.Add($"{label}: {string.Join(", ", sets.Select(s => s.FilterName))}, {sets[0].Frames} frames each");
            notes.Add("The flats are exposures only: set the flat panel's brightness and open its cover (SetFlatBrightness, OpenFlatCover) in the Polaris editor.");
        }

        if (request.Flats == FlatsPlacement.StartOfNight)
            AddFlats("Flats at the start of the night");

        void AddTarget(Pick pick, IReadOnlyList<FilterSegment> segments, string label, bool isLast, DateTime? nextStartUtc)
        {
            var name = pick.Target.Name ?? pick.Target.Id;
            var first = segments.Min(s => s.StartUtc);
            var last = segments.Max(s => s.EndUtc);
            var (ra, dec) = FrameAim.Centre(pick);
            if (first > request.DuskUtc.AddMinutes(5))
                items.Add(Node("WaitUntilTime", $"Wait for {name}", n => { n["timeOfDayUtc"] = Clock(first); n["skipIfPast"] = true; }));

            var children = new List<JsonNode>();
            foreach (var segment in segments)
            {
                var filter = FilterName(request.Rig, segment.FilterName!);
                var loop = Container("Sequential", $"{filter} {LocalClock(segment.StartUtc)}-{LocalClock(segment.EndUtc)}",
                    new JsonNode[] { Exposure($"Light {filter}", filter, options.SubExposureSeconds, 1, "Light", name) },
                    n =>
                    {
                        n["isLoop"] = true;
                        n["conditions"] = new JsonArray(Node("LoopUntilTime", "Until segment end", c => c["timeOfDayUtc"] = Clock(segment.EndUtc)));
                    });
                if (segment.StartUtc > first.AddMinutes(1))
                    children.Add(Node("WaitUntilTime", $"Wait for {filter}", n => { n["timeOfDayUtc"] = Clock(segment.StartUtc); n["skipIfPast"] = true; }));
                children.Add(loop);
                crossesMidnight |= segment.StartUtc.Date != request.DuskUtc.Date || segment.EndUtc.Date != request.DuskUtc.Date;
            }

            var dso = Container("DeepSkyObject", label == "" ? name : $"{label}: {name}", children, n =>
            {
                n["target"] = name;
                n["raHours"] = Math.Round(ra, 5);
                n["decDeg"] = Math.Round(dec, 4);
                n["rotation"] = Math.Round(FrameAim.CameraAngleDeg(pick), 2);
                n["centerOnStart"] = true;
                n["windowEndUtc"] = Clock(last);
                if (nextStartUtc is { } following)
                    n["nextTargetStartUtc"] = Clock(following);
                n["hasNextTarget"] = !isLast;
                n["triggers"] = new JsonArray(
                    Node("MeridianFlip", "Meridian flip", t => { t["raHours"] = Math.Round(ra, 5); t["decDeg"] = Math.Round(dec, 4); }),
                    Node("DitherAfterNExposures", "Dither", t =>
                    {
                        t["everyNFrames"] = options.DitherEveryFrames; t["pixels"] = options.DitherPixels; t["raOnly"] = false;
                        t["settlePixels"] = 1.5; t["settleTimeSeconds"] = 10; t["settleTimeoutSeconds"] = 120;
                    }));
            });
            items.Add(dso);

            if (request.Flats == FlatsPlacement.AfterCapture && ReferenceEquals(pick, request.Primary))
                AddFlats("Flats after capture");

            summary.Add($"{(label == "" ? "Primary" : label)}: {name}, {segments.Count} segment{(segments.Count == 1 ? "" : "s")}: "
                + string.Join(", ", segments.Select(s => $"{FilterName(request.Rig, s.FilterName!)} {LocalClock(s.StartUtc)}-{LocalClock(s.EndUtc)}")));
        }

        AddTarget(request.Primary, primarySegments, "", request.Backup is null, request.Backup is null ? null : backupSegments.Min(s => s.StartUtc));
        if (request.Backup is not null)
            AddTarget(request.Backup, backupSegments, "Backup", true, null);
        if (request.Flats == FlatsPlacement.None || flatsPlan is null)
            summary.Add("No flats");

        if (crossesMidnight)
            warnings.Add("Part of the night is after midnight UTC. Polaris takes every time as a UTC clock time (WaitUntilTime, LoopUntilTime); how it treats a time that is earlier than the clock was not tested, so watch the first night.");

        items.Add(Node("StopGuiding", "Stop guiding"));
        items.Add(Node("ParkMount", "Park mount"));
        if (cooled)
            items.Add(Node("WarmCamera", "Warm camera", n => { n["targetTempC"] = 15.0; n["rateDegPerMinute"] = 2.0; n["errorBehavior"] = "ContinueOnError"; }));

        var name = $"Asterly {request.Night:yyyy-MM-dd} {request.Primary.Target.Name ?? request.Primary.Target.Id}";
        var root = Container("Sequential", "Root", items);
        var stamp = request.NowUtc.ToString("O", Invariant);
        var document = new JsonObject
        {
            ["version"] = 1,
            ["name"] = name,
            ["createdAt"] = stamp,
            ["updatedAt"] = stamp,
            ["description"] = "Built by Asterly from the plan for one Night.",
            ["root"] = root,
        };

        summary.Add($"Light frames: {options.SubExposureSeconds.ToString("0.#", Invariant)} s, binning {options.Binning}, gain {(options.Gain?.ToString(Invariant) ?? "camera default")}");
        notes.Add("Times are UTC clock times. Rotation is the camera angle; Polaris records it and does not turn a rotator yet.");
        return new ExportResult(document.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), warnings, summary, notes);
    }

    private static string FilterName(Rig rig, string name) =>
        rig.Filters.FirstOrDefault(f => f.Name == name || f.SequenceName == name)?.SequenceName ?? name;

    private static List<FilterSegment> SegmentsOf(Pick pick, PolarisRequest request, List<string> problems)
    {
        var segments = ExportSegments.For(pick, request.Site, request.Rig).ToList();
        var label = pick.Target.Name ?? pick.Target.Id;
        if (segments.Count == 0)
        {
            problems.Add($"{label} has no Usable time on this Night; there is nothing to export.");
            return segments;
        }

        foreach (var segment in segments.Where(s => s.FilterName is null).Take(1))
            problems.Add($"The Rig has no filter for {label}'s {FilterRoles.DisplayName(segment.Role)} segments; add one to the Rig under Settings, Rigs.");
        return segments;
    }
}
