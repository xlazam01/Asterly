using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Planner.Engine;
using static Planner.Export.Nina.TemplateJson;

namespace Planner.Export.Nina;

/// <summary>Where the flats go in the exported sequence (EXP-003).</summary>
public enum FlatsPlacement { StartOfNight, AfterCapture, None }

/// <summary>Everything one export needs; the engine's plan is already made. One Night per export (EXP-005).</summary>
public sealed record ExportRequest(
    string TemplateJson,
    Site Site,
    Rig Rig,
    DateOnly Night,
    DateTime DuskUtc,
    Pick Primary,
    Pick? Backup,
    FlatsPlacement Flats,
    Thresholds? Thresholds = null,
    LightFrames? LightOverride = null);

/// <summary>The sequence file as text, what the owner should know, and a short description of what it holds.</summary>
/// <summary>
/// The exported sequence with what to know about it: warnings to act on, and notes (#275) that say how the file is meant to be used
/// but ask nothing of Asterly's checks, such as turning the rotator by hand for the second side's flats.
/// </summary>
public sealed record ExportResult(string Json, IReadOnlyList<string> Warnings, IReadOnlyList<string> Summary, IReadOnlyList<string>? Notes = null)
{
    public IReadOnlyList<string> Notes { get; init; } = Notes ?? Array.Empty<string>();
}

/// <summary>The export was refused; each problem says what is missing or wrong (EXP-006).</summary>
public sealed class ExportException : Exception
{
    public ExportException(IReadOnlyList<string> problems) : base(string.Join(" ", problems)) => Problems = problems;

    public IReadOnlyList<string> Problems { get; }
}

/// <summary>
/// Turns the owner's Asterly template into a sequence for one Night: it finds the groups named "Asterly: ..." in the template,
/// clones the ones the plan needs, writes the target, the position angle and the clock times into them and drops the rest. It
/// builds nothing the template does not contain (ADR 0002), and it refuses a template that lacks something.
/// </summary>
public static class NinaExporter
{
    private const string FlatsStart = "Asterly: flats at start of night";
    private const string WaitTarget = "Asterly: wait for target";
    private const string Target = "Asterly: target";
    private const string WaitBackup = "Asterly: wait for backup";
    private const string BackupTarget = "Asterly: backup target";
    private const string Imaging = "Target Imaging Instructions";
    private const string Prepare = "Asterly: prepare";
    private const string Finish = "Asterly: finish";
    // The simple template has one group for any filter instead of one per filter (docs/nina-template.md).
    private const string AnyFilter = "*";
    private const double WaitWhenLaterThanMinutes = 5.0;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>EXP-003: start of the night for a panel when the target is not yet usable, after capture for a panel otherwise, none for sky flats.</summary>
    public static FlatsPlacement DefaultFlatsPlacement(Rig rig, Pick primary, DateTime duskUtc)
    {
        if (rig.FlatsMethod != FlatsMethod.Panel)
            return FlatsPlacement.None;

        var start = primary.Windows.Count > 0 ? primary.Windows.Min(w => w.StartUtc) : duskUtc;
        return start > duskUtc.AddMinutes(WaitWhenLaterThanMinutes) ? FlatsPlacement.StartOfNight : FlatsPlacement.AfterCapture;
    }

    /// <summary>
    /// A sequence file read back, as NINA would load it (#254): how many ids it defines and what a load would trip over (duplicate
    /// ids, references to ids not defined before). Throws <see cref="System.Text.Json.JsonException"/> when the text is not JSON.
    /// </summary>
    public static (int Ids, IReadOnlyList<string> Problems) CheckSequence(string json)
    {
        var root = JsonNode.Parse(json) ?? throw new System.Text.Json.JsonException("the file is empty");
        return (Walk(root).Count(n => n["$id"] is JsonValue), Check(root));
    }

    public static ExportResult Export(ExportRequest request)
    {
        var root = ReadTemplate(request.TemplateJson);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(request.Site.TimeZone);
        var problems = new List<string>();
        var warnings = new List<string>();
        var summary = new List<string> { $"Night of {request.Night:yyyy-MM-dd} at {request.Site.Name}" };

        var targets = Items(root)[1]!.AsObject();
        JsonObject? Group(string name)
        {
            var found = Items(targets).OfType<JsonObject>().FirstOrDefault(i => NameOf(i) == name);
            if (found is null)
                problems.Add($"The template has no group named '{name}'.");
            return found;
        }

        var flatsStart = request.Flats == FlatsPlacement.StartOfNight ? Group(FlatsStart) : null;
        var waitTarget = Group(WaitTarget);
        var primaryTemplate = Group(Target);
        var waitBackup = request.Backup is null ? null : Group(WaitBackup);
        var backupTemplate = request.Backup is null ? null : Group(BackupTarget);
        if (waitTarget is null && primaryTemplate is null)
            problems.Insert(0,
                "This is a NINA sequence without the groups Asterly fills in. Use Asterly's simple template, or start your own from a copy of it "
                + "and keep the group names.");
        if (problems.Count > 0)
            throw new ExportException(problems);

        var primarySegments = SegmentsOf(request.Primary, request, problems);
        var backupSegments = request.Backup is null ? new List<FilterSegment>() : SegmentsOf(request.Backup, request, problems);
        var flatsPlan = request.Flats == FlatsPlacement.None ? null : FlatsPlanner.For(request.Primary, request.Site, request.Rig, request.Thresholds);
        var flatFilters = flatsPlan?.Sets.Where(s => s.FilterName is not null).Select(s => s.FilterName!).Distinct().ToList() ?? new List<string>();
        if (problems.Count > 0)
            throw new ExportException(problems);

        var light = request.Rig.LightWith(request.LightOverride);
        var newItems = new JsonArray { Items(targets)[0]!.DeepClone() };   // the note that starts the Target area

        if (flatsStart is not null && flatFilters.Count > 0)
        {
            var group = flatsStart.DeepClone().AsObject();
            var kept = Items(group).OfType<JsonObject>().Where(i => IsType(i, "AutoExposureFlat")).ToList();
            if (kept.FirstOrDefault(i => FilterNameOf(i) == AnyFilter) is { } any)
            {
                foreach (var filter in flatFilters)
                {
                    var set = any.DeepClone().AsObject();
                    SetFilter(set, filter);
                    Items(group).Insert(Items(group).IndexOf(any), set);
                    kept.Add(set);
                }
            }

            var wanted = kept.Where(i => flatFilters.Contains(FilterNameOf(i) ?? "")).ToList();
            foreach (var missing in flatFilters.Where(f => wanted.All(i => FilterNameOf(i) != f)))
                problems.Add($"The template has no flats for the filter '{missing}' at the start of the night. Add an Auto Exposure Flat with that "
                    + $"filter to its group '{FlatsStart}' in NINA, use Asterly's simple template, or choose other flats or none.");
            foreach (var drop in kept.Except(wanted))
                Items(group).Remove(drop);
            foreach (var set in wanted)
                SetFrames(set, flatsPlan!.Sets.First(s => s.FilterName == FilterNameOf(set)).Frames);
            newItems.Add(group);
            summary.Add($"Flats at the start of the night: {string.Join(", ", flatFilters)}, {flatsPlan!.Sets[0].Frames} frames each");
        }

        void AddTarget(Pick pick, IReadOnlyList<FilterSegment> segments, JsonObject template, JsonObject? wait, string label)
        {
            var name = DisplayName(pick);
            var first = segments.Min(s => s.StartUtc);
            if (wait is not null && first > request.DuskUtc.AddMinutes(WaitWhenLaterThanMinutes))
            {
                var waitGroup = wait.DeepClone().AsObject();
                SetClock(OfType(waitGroup, "WaitForTime").Single(), Local(zone, first));
                newItems.Add(waitGroup);
            }

            var dso = template.DeepClone().AsObject();
            dso["Name"] = label == "" ? name : $"{label}: {name}";
            KeepCentring(dso, request.Rig);
            FillTarget(dso, pick, name);

            var imaging = Items(dso).OfType<JsonObject>().First(i => NameOf(i) == Imaging);
            var groupTemplates = Items(template).OfType<JsonObject>().First(i => NameOf(i) == Imaging);
            var built = new JsonArray { Items(imaging)[0]!.DeepClone() };   // the note at the top of the imaging instructions

            foreach (var segment in segments)
            {
                var filter = segment.FilterName!;
                var source = ForFilter(groupTemplates, "Asterly: segment ", filter);
                if (source is null)
                {
                    problems.Add($"The template has no segment group for the filter '{filter}'. {OwnGroup($"Asterly: segment {filter}")}");
                    continue;
                }

                var group = source.DeepClone().AsObject();
                var (start, end) = (Local(zone, segment.StartUtc), Local(zone, segment.EndUtc));
                group["Name"] = $"{NameOf(source)} {start:HH\\:mm}-{end:HH\\:mm}";
                SetClock(OfType(group, "WaitForTime").Single(), start);
                SetClock(OfType(group, "TimeCondition").Single(), end);
                ApplyLight(group, light);
                built.Add(group);
            }

            if (request.Flats == FlatsPlacement.AfterCapture && ReferenceEquals(pick, request.Primary))
            {
                foreach (var filter in segments.Select(s => s.FilterName!).Distinct().Where(f => flatFilters.Contains(f)))
                {
                    var source = ForFilter(groupTemplates, "Asterly: flats after capture ", filter);
                    if (source is null)
                    {
                        problems.Add($"The template has no flats group after capture for the filter '{filter}'. {OwnGroup($"Asterly: flats after capture {filter}")}");
                        continue;
                    }

                    var group = source.DeepClone().AsObject();
                    SetFrames(OfType(group, "AutoExposureFlat").Single(), flatsPlan!.Sets.First(s => s.FilterName == filter).Frames);
                    built.Add(group);
                }
            }

            Items(imaging).Clear();
            foreach (var item in built)
                Items(imaging).Add(item!.DeepClone());
            newItems.Add(dso);

            summary.Add($"{(label == "" ? "Primary" : label)}: {name}, {segments.Count} segment{(segments.Count == 1 ? "" : "s")}: "
                + string.Join(", ", segments.Select(s => $"{s.FilterName} {Local(zone, s.StartUtc):HH\\:mm}-{Local(zone, s.EndUtc):HH\\:mm}")));
        }

        AddTarget(request.Primary, primarySegments, primaryTemplate!, waitTarget, "");
        if (request.Flats == FlatsPlacement.AfterCapture && flatFilters.Count > 0)
            summary.Add($"Flats after capture: {string.Join(", ", flatFilters)}, {flatsPlan!.Sets[0].Frames} frames each");
        else if (!summary.Any(l => l.StartsWith("Flats at the start", StringComparison.Ordinal)))
            summary.Add("No flats");
        if (request.Backup is not null)
            AddTarget(request.Backup, backupSegments, backupTemplate!, waitBackup, "Backup");

        if (problems.Count > 0)
            throw new ExportException(problems);

        Items(targets).Clear();
        foreach (var item in newItems)
            Items(targets).Add(item!.DeepClone());
        if (!request.Rig.Camera.Cooled)
            DropCooling(root);
        if (request.Rig.Filters.Count == 1)
            LeaveTheOnlyFilter(root);
        root["Name"] = $"Asterly {request.Night:yyyy-MM-dd} {DisplayName(request.Primary)}";

        ClearParents(root);
        Renumber(root);
        ShareProviders(root);
        Renumber(root);
        SetParents(root);

        var output = Check(root);
        if (output.Count > 0)
            throw new ExportException(output.Select(p => $"The exported file would not load in NINA: {p}.").ToList());

        // #261: the rule matters for a turned frame only; the default (long side at 0, NINA's 90 or 270) reads the same either way.
        if (Rotated(request.Primary) || (request.Backup is { } turned && Rotated(turned)))
            warnings.Add(
            "The angle written is NINA's camera angle: the long side's angle plus 90, as NINA's Framing Assistant saves it. That rule was "
            + "checked against one solved target, so look at the first solved frame before trusting a rotated one.");
        // #275: a note, not a warning: Preflight passes, and nothing in Asterly can put it right; Export draws it on the flats lane.
        var notes = new List<string>();
        if (NeedsRotatorByHand(flatsPlan))
            notes.Add(
                "The target needs flats on both sides of the meridian flip. The export includes one set per filter; NINA's flat "
                + "routines contain no rotator move, so add that yourself for the other side.");
        if (!request.Rig.HasRotator && OfType(root, "Center").Count > 0)
            warnings.Add($"The Rig has no rotator, so turn the camera by hand to NINA's camera angle {FrameAim.CameraAngleDeg(request.Primary).ToString("0.#", Invariant)}\u00b0 "
                + "before the night; the sequence centres the target only.");
        warnings.AddRange(flatsPlan?.Warnings ?? Array.Empty<string>());
        if (LightLine(light) is { } lightLine)
            summary.Add(lightLine);

        return new ExportResult(root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), warnings, summary, notes);
    }

    /// <summary>
    /// STN-003: the light frames' exposure, gain, offset and binning from the Rig (or an override) into the segment's light exposures.
    /// A field that is not set leaves the template's value alone.
    /// </summary>
    private static void ApplyLight(JsonObject group, LightFrames light)
    {
        foreach (var exposure in OfType(group, "TakeExposure").Where(e => e["ImageType"]?.GetValue<string>() == "LIGHT"))
        {
            if (light.ExposureSec is { } seconds) exposure["ExposureTime"] = seconds;
            if (light.Gain is { } gain) exposure["Gain"] = gain;
            if (light.Offset is { } offset) exposure["Offset"] = offset;
            if (light.Binning is { } binning && exposure["Binning"] is JsonObject mode)
            {
                mode["X"] = binning;
                mode["Y"] = binning;
            }
        }
    }

    /// <summary>The settings as a summary line, or null when none is set.</summary>
    public static string? LightLine(LightFrames light) => light.IsEmpty ? null : "Light frames: "
        + string.Join(", ", new[]
        {
            light.ExposureSec is { } s ? $"{s.ToString("0.#", Invariant)} s" : null,
            light.Gain is { } g ? $"gain {g}" : null,
            light.Offset is { } o ? $"offset {o}" : null,
            light.Binning is { } b ? $"binning {b}" : null,
        }.Where(x => x is not null));

    /// <summary>The flats need both sides of the meridian flip, so the second side's rotator move is the user's (#275).</summary>
    public static bool NeedsRotatorByHand(FlatsPlan? flats) => flats is not null && flats.Sets.Select(s => s.Orientation).Distinct().Count() > 1;

    /// <summary>The frame is turned off the default: its NINA camera angle is not 90 or 270 degrees (long side at 0).</summary>
    private static bool Rotated(Pick pick)
    {
        var off = ((FrameAim.CameraAngleDeg(pick) - 90.0) % 180.0 + 180.0) % 180.0;
        return Math.Min(off, 180.0 - off) > 0.5;
    }

    // ---- reading and the pieces ---------------------------------------------------------------------------------------

    private static JsonObject ReadTemplate(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new ExportException(new[] { "The template is empty." });

        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(text);
        }
        catch (JsonException ex)
        {
            throw new ExportException(new[] { $"The template is not valid JSON: {ex.Message}" });
        }

        if (parsed is not JsonObject root || !IsRoot(root))
            throw new ExportException(new[] { "The template is not a NINA sequence (it has no root container with Start, Target and End areas)." });

        ExpandReferences(root);
        RenameLegacyGroups(root);
        return root;
    }

    /// <summary>
    /// A template made before the rename (docs/adr/0014) names its groups "Jasno: ..."; they are read as "Asterly: ...", so the owner's
    /// template keeps working without an edit. Only the copy in memory changes, never the template file.
    /// </summary>
    private static void RenameLegacyGroups(JsonObject root)
    {
        const string legacy = "Jasno: ", current = "Asterly: ";
        foreach (var node in TemplateJson.Walk(root).ToList())
            if (TemplateJson.NameOf(node) is { } name && name.StartsWith(legacy, StringComparison.Ordinal))
                node["Name"] = current + name[legacy.Length..];
    }

    private static bool IsRoot(JsonObject root) =>
        root["$type"] is JsonValue && IsType(root, "SequenceRootContainer") && root["Items"]?["$values"] is JsonArray { Count: >= 3 };

    /// <summary>What to do about a filter the owner's template has no group for (#486): the simple template takes any filter.</summary>
    private static string OwnGroup(string name) =>
        $"Use Asterly's simple template, which takes any filter, or copy a filter's group in NINA, set the filter and name it '{name}'.";

    private static string DisplayName(Pick pick) => pick.Target.Name ?? pick.Target.Id;

    private static List<FilterSegment> SegmentsOf(Pick pick, ExportRequest request, List<string> problems)
    {
        var segments = ExportSegments.For(pick, request.Site, request.Rig).ToList();
        if (segments.Count == 0)
        {
            problems.Add($"{DisplayName(pick)} has no Usable time on this Night; there is nothing to export.");
            return segments;
        }

        foreach (var segment in segments.Where(s => s.FilterName is null).Take(1))
            problems.Add($"The Rig has no filter for {DisplayName(pick)}'s {FilterRoles.DisplayName(segment.Role)} segments; add one to the Rig under Settings, Rigs.");
        return segments;
    }

    private static DateTime Local(TimeZoneInfo zone, DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);

    private static void SetClock(JsonObject item, DateTime local)
    {
        var rounded = new DateTime(local.Year, local.Month, local.Day, local.Hour, local.Minute, 0).AddMinutes(local.Second >= 30 ? 1 : 0);
        item["Hours"] = rounded.Hour;
        item["Minutes"] = rounded.Minute;
        item["Seconds"] = 0;
    }

    private static string? FilterNameOf(JsonObject autoExposureFlat) =>
        OfType(autoExposureFlat, "SwitchFilter").FirstOrDefault(s => s["Filter"] is JsonObject)?["Filter"]?["_name"]?.GetValue<string>();

    /// <summary>The template's group for this filter, else its group for any filter with this filter written into it, else null.</summary>
    private static JsonObject? ForFilter(JsonObject imaging, string prefix, string filter)
    {
        var groups = Items(imaging).OfType<JsonObject>().ToList();
        if (groups.FirstOrDefault(i => NameOf(i) == prefix + filter) is { } own)
            return own;
        if (groups.FirstOrDefault(i => NameOf(i) == prefix + AnyFilter)?.DeepClone().AsObject() is not { } any)
            return null;

        foreach (var node in Walk(any).ToList())
            if (NameOf(node) is { } name && name.StartsWith("Asterly: ", StringComparison.Ordinal) && name.EndsWith(" " + AnyFilter, StringComparison.Ordinal))
                node["Name"] = name[..^AnyFilter.Length] + filter;
        SetFilter(any, filter);
        return any;
    }

    /// <summary>The filter by name only: the any-filter's position is -1, so NINA never takes another filter by its position.</summary>
    private static void SetFilter(JsonObject group, string filter)
    {
        foreach (var info in OfType(group, "SwitchFilter").Select(s => s["Filter"]).OfType<JsonObject>().Where(i => NameIn(i) == AnyFilter))
            info["_name"] = filter;
    }

    private static string? NameIn(JsonObject filterInfo) => filterInfo["_name"]?.GetValue<string>();

    /// <summary>A target group with both ways of centring keeps the one for this Rig; a group with one keeps what its owner built.</summary>
    private static void KeepCentring(JsonObject dso, Rig rig)
    {
        var centre = Items(dso).OfType<JsonObject>().FirstOrDefault(i => IsType(i, "Center"));
        var rotate = Items(dso).OfType<JsonObject>().FirstOrDefault(i => IsType(i, "CenterAndRotate"));
        if (centre is not null && rotate is not null)
            Items(dso).Remove(rig.HasRotator ? centre : rotate);
    }

    /// <summary>Takes cooling and warming out of the simple template's own groups; an owner's Start and End are never edited.</summary>
    private static void DropCooling(JsonObject root)
    {
        foreach (var group in Walk(root).Where(n => NameOf(n) is Prepare or Finish).ToList())
            foreach (var item in Items(group).OfType<JsonObject>().Where(i => IsType(i, "CoolCamera") || IsType(i, "WarmCamera")).ToList())
                Items(group).Remove(item);
    }

    /// <summary>
    /// A Rig with one filter may have no filter wheel. The simple template then names no filter, which NINA skips; a filter from an
    /// owner's template (it has a wheel position) stays.
    /// </summary>
    private static void LeaveTheOnlyFilter(JsonObject root)
    {
        foreach (var change in OfType(root, "SwitchFilter").Where(s => s["Filter"]?["_position"]?.GetValue<int>() == -1))
            change["Filter"] = null;
    }

    private static void SetFrames(JsonObject autoExposureFlat, int frames)
    {
        var loop = OfType(autoExposureFlat, "LoopCondition").Single();
        loop["Iterations"] = frames;
        loop["CompletedIterations"] = 0;
    }

    /// <summary>
    /// Name, J2000 position and NINA camera angle of the frame, and the same on the items that inherit them. The position is
    /// the frame's centre and the angle the chosen one when the owner placed the frame by hand (FRAME-007), else the target's.
    /// </summary>
    private static void FillTarget(JsonObject dso, Pick pick, string name)
    {
        var angle = FrameAim.CameraAngleDeg(pick);
        var (raHours, decDeg) = FrameAim.Centre(pick);
        var target = dso["Target"]!.AsObject();
        target["TargetName"] = name;
        target["PositionAngle"] = angle;
        WriteCoordinates(target["InputCoordinates"]!.AsObject(), raHours, decDeg);

        foreach (var centre in OfType(dso, "Center"))
            WriteCoordinates(centre["Coordinates"]!.AsObject(), raHours, decDeg);
        foreach (var centre in OfType(dso, "CenterAndRotate"))
        {
            centre["PositionAngle"] = angle;
            WriteCoordinates(centre["Coordinates"]!.AsObject(), raHours, decDeg);
        }

        foreach (var gate in OfType(dso, "AboveHorizonCondition"))
            WriteCoordinates(gate["Data"]!["Coordinates"]!.AsObject(), raHours, decDeg);
    }

    private static void WriteCoordinates(JsonObject coordinates, double raHoursJ2000, double decDegJ2000)
    {
        var raSeconds = Math.Round(raHoursJ2000 * 3600.0, 3);
        var raHours = (int)(raSeconds / 3600.0);
        var raMinutes = (int)((raSeconds - raHours * 3600.0) / 60.0);
        var decSeconds = Math.Round(Math.Abs(decDegJ2000) * 3600.0, 2);
        var decDegrees = (int)(decSeconds / 3600.0);
        var decMinutes = (int)((decSeconds - decDegrees * 3600.0) / 60.0);

        // NINA's property setters read NegativeDec first, so it keeps its place before the declination fields.
        coordinates["RAHours"] = raHours;
        coordinates["RAMinutes"] = raMinutes;
        coordinates["RASeconds"] = Math.Round(raSeconds - raHours * 3600.0 - raMinutes * 60.0, 3);
        coordinates["NegativeDec"] = decDegJ2000 < 0;
        coordinates["DecDegrees"] = decDegrees;
        coordinates["DecMinutes"] = decMinutes;
        coordinates["DecSeconds"] = Math.Round(decSeconds - decDegrees * 3600.0 - decMinutes * 60.0, 2);
    }
}
