using System.Text.Json.Nodes;
using Planner.Engine;
using Planner.Export.Nina;

namespace Planner.Export.Nina.Tests;

public class ExporterTests
{
    private static readonly DateTime Dusk = new(2026, 10, 21, 17, 47, 0, DateTimeKind.Utc);   // 19:47 in Prague (CEST)
    private static readonly string TemplateText = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "template.asterly.json"));

    private static readonly Site Home = new("home", 50.0755, 14.4378, 250, "Europe/Prague");

    private static Rig RigWith(params Filter[] filters) =>
        new("ed100", new Scope("Esprit ED100", 550, null),
            new Camera("Poseidon-C PRO", 23.5, 15.7, 3.76, true, DarksSetting.None, 10, FlatOffsetCorrection.Synthetic),
            filters, HasRotator: true, Mount: "german-equatorial", FlatsMethod.Panel);

    private static readonly Filter IrCut = new("IR Cut", FilterKind.Broadband, FilterRole.UvIrCut, 1.0);
    private static readonly Filter LPro = new("L-Pro", FilterKind.Broadband, FilterRole.LightPollution, 1.0);
    private static readonly Filter LExtreme = new("L-Extreme", FilterKind.Narrowband, FilterRole.DualBand, 3.0);
    private static readonly Rig Ed100 = RigWith(IrCut, LPro, LExtreme);

    private static UsableWindow Window(double startMinutes, double minutes) => new(Dusk.AddMinutes(startMinutes), Dusk.AddMinutes(startMinutes + minutes));

    private static Pick Pick(Target target, ImagingMode mode, double? positionAngle, IReadOnlyList<UsableWindow> windows, IReadOnlyList<UsableWindow>? west = null) =>
        new(target, mode, windows, windows.Sum(w => w.Duration.TotalHours), 85, "why", 0,
            positionAngle is { } pa ? new FramingInfo(2.4, 1.6, 1.0, 1.0, FramingHint.None, pa) : null,
            false, null, Array.Empty<FilterSegment>(), null, null, west ?? Array.Empty<UsableWindow>());

    // M31: 00:42:44.3 +41:16:09, position angle 35. Usable 19:47-01:15 and 02:45-05:47 local (a gap while the Moon is up).
    private static readonly Target M31 = new("NGC0224", 0.7123055556, 41.2691666667, "M31 Andromeda Galaxy", ImagingMode.Broadband);
    private static readonly Target M81 = new("NGC3031", 9.9258333333, 69.0652777778, "M81 Bode's Galaxy", ImagingMode.Narrowband);

    private static Pick PrimaryPick(IReadOnlyList<UsableWindow>? west = null) =>
        Pick(M31, ImagingMode.Broadband, 35, new[] { Window(0, 328), Window(418, 182) }, west);

    private static Pick BackupPick() => Pick(M81, ImagingMode.Narrowband, 157, new[] { Window(0, 600) });

    private static ExportRequest Request(
        FlatsPlacement flats = FlatsPlacement.StartOfNight, Pick? backup = null, Pick? primary = null, string? template = null, Rig? rig = null) =>
        new(template ?? TemplateText, Home, rig ?? Ed100, new DateOnly(2026, 10, 21), Dusk, primary ?? PrimaryPick(), backup, flats);

    private static JsonObject Parse(string json) => JsonNode.Parse(json)!.AsObject();

    private static IEnumerable<JsonObject> Walk(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                yield return o;
                foreach (var child in o.Select(p => p.Value).ToList())
                    foreach (var inner in Walk(child))
                        yield return inner;
                break;
            case JsonArray a:
                foreach (var child in a.ToList())
                    foreach (var inner in Walk(child))
                        yield return inner;
                break;
        }
    }

    private static string Type(JsonObject n) => n["$type"]!.GetValue<string>().Split(',')[0].Split('.')[^1];

    private static List<JsonObject> Named(JsonNode root, string name) =>
        Walk(root).Where(n => n["Name"]?.GetValue<string>() == name).ToList();

    private static List<JsonObject> OfType(JsonNode root, string type) => Walk(root).Where(n => n.ContainsKey("$type") && Type(n) == type).ToList();

    private static JsonObject TargetsArea(JsonObject root) => root["Items"]!["$values"]![1]!.AsObject();

    private static List<string> TargetNames(JsonObject root) =>
        TargetsArea(root)["Items"]!["$values"]!.AsArray().OfType<JsonObject>().Select(i => i["Name"]?.GetValue<string>() ?? Type(i)).ToList();

    // ---- the target ---------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "STN-003")]
    public void The_Rigs_light_frames_are_written_into_the_segments_and_without_them_the_template_keeps_its_own()
    {
        Func<JsonObject, List<JsonObject>> lights = root => OfType(root, "TakeExposure").Where(e => e["ImageType"]!.GetValue<string>() == "LIGHT").ToList();

        var plain = lights(Parse(NinaExporter.Export(Request()).Json));
        Assert.NotEmpty(plain);
        Assert.All(plain, e => Assert.Equal(300.0, e["ExposureTime"]!.GetValue<double>()));   // the template's own value

        var request = Request(rig: Ed100 with { Light = new LightFrames(240, 100, 30, 2) });
        var result = NinaExporter.Export(request);
        Assert.All(lights(Parse(result.Json)), e =>
            Assert.Equal((240.0, 100, 30, 2), (e["ExposureTime"]!.GetValue<double>(), e["Gain"]!.GetValue<int>(), e["Offset"]!.GetValue<int>(), e["Binning"]!["X"]!.GetValue<int>())));
        Assert.Contains("Light frames: 240 s, gain 100, offset 30, binning 2", result.Summary);

        var overridden = NinaExporter.Export(request with { LightOverride = new LightFrames(ExposureSec: 60) });
        Assert.All(lights(Parse(overridden.Json)), e => Assert.Equal((60.0, 100), (e["ExposureTime"]!.GetValue<double>(), e["Gain"]!.GetValue<int>())));
    }

    [Fact]
    [Trait("Requirement", "EXP-002")]
    public void The_target_name_coordinates_and_position_angle_are_written_where_NINA_reads_them()
    {
        var root = Parse(NinaExporter.Export(Request()).Json);

        var dso = Named(root, "M31 Andromeda Galaxy").Single(n => Type(n) == "DeepSkyObjectContainer");
        var target = dso["Target"]!.AsObject();
        Assert.Equal("M31 Andromeda Galaxy", target["TargetName"]!.GetValue<string>());
        // Asterly's angle is that of the long side (35 for M31); NINA's angle is the camera's up direction, a quarter turn on: its own
        // Framing Assistant saved 125 for the same framing of M31 (owner's check, issue "Position angle").
        Assert.Equal(125.0, target["PositionAngle"]!.GetValue<double>());
        var coordinates = target["InputCoordinates"]!.AsObject();
        Assert.Equal((0, 42), (coordinates["RAHours"]!.GetValue<int>(), coordinates["RAMinutes"]!.GetValue<int>()));
        Assert.Equal(44.3, coordinates["RASeconds"]!.GetValue<double>(), 2);
        Assert.False(coordinates["NegativeDec"]!.GetValue<bool>());
        Assert.Equal((41, 16), (coordinates["DecDegrees"]!.GetValue<int>(), coordinates["DecMinutes"]!.GetValue<int>()));
        Assert.Equal(9.0, coordinates["DecSeconds"]!.GetValue<double>(), 2);

        // The items that inherit the target carry the same values.
        var centre = OfType(dso, "CenterAndRotate").Single();
        Assert.Equal(125.0, centre["PositionAngle"]!.GetValue<double>());
        Assert.True(centre["Inherited"]!.GetValue<bool>());
        Assert.Equal(42, centre["Coordinates"]!["RAMinutes"]!.GetValue<int>());
        Assert.Equal(41, OfType(dso, "AboveHorizonCondition").Single()["Data"]!["Coordinates"]!["DecDegrees"]!.GetValue<int>());
    }

    private static double RaHoursOf(JsonNode c) =>
        c["RAHours"]!.GetValue<int>() + c["RAMinutes"]!.GetValue<int>() / 60.0 + c["RASeconds"]!.GetValue<double>() / 3600.0;

    private static double DecDegOf(JsonNode c) =>
        (c["NegativeDec"]!.GetValue<bool>() ? -1 : 1)
        * (c["DecDegrees"]!.GetValue<int>() + c["DecMinutes"]!.GetValue<int>() / 60.0 + c["DecSeconds"]!.GetValue<double>() / 3600.0);

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public void A_mosaic_project_exports_one_frame_at_the_targets_angle_not_the_grids_angle()
    {
        // #410: the grid's camera angle (104 + 90 = 194) is not written; the export holds one frame at the angle computed for the target.
        var grid = new MosaicPlan(null, 3, 2, 0.2, 1.5, 1.0, M31.RaHours, M31.DecDeg, 104.0, Array.Empty<MosaicPanel>());
        var mosaic = PrimaryPick() with { Mosaic = grid };

        var dso = Named(Parse(NinaExporter.Export(Request(primary: mosaic)).Json), "M31 Andromeda Galaxy")
            .Single(n => Type(n) == "DeepSkyObjectContainer");

        Assert.Equal(125.0, dso["Target"]!["PositionAngle"]!.GetValue<double>());
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public void A_frame_placed_by_hand_is_exported_at_its_centre_and_chosen_camera_angle()
    {
        var placed = PrimaryPick() with { Placement = new FramePlacement(30.0, -10.0, 300.0) };
        var (ra, dec) = FrameAim.Offset(M31, 30.0, -10.0);

        var dso = Named(Parse(NinaExporter.Export(Request(primary: placed)).Json), "M31 Andromeda Galaxy")
            .Single(n => Type(n) == "DeepSkyObjectContainer");

        var target = dso["Target"]!.AsObject();
        Assert.Equal(300.0, target["PositionAngle"]!.GetValue<double>());
        var centre = OfType(dso, "CenterAndRotate").Single();
        Assert.Equal(300.0, centre["PositionAngle"]!.GetValue<double>());
        // Written to a thousandth of a second of RA and a hundredth of an arcsecond, as for the target itself.
        foreach (var coordinates in new[] { target["InputCoordinates"]!, centre["Coordinates"]!, OfType(dso, "AboveHorizonCondition").Single()["Data"]!["Coordinates"]! })
        {
            Assert.Equal(ra, RaHoursOf(coordinates), 1e-6);
            Assert.Equal(dec, DecDegOf(coordinates), 1e-5);
        }
    }

    [Fact]
    [Trait("Requirement", "EXP-002")]
    public void A_southern_target_has_a_negative_declination_written_with_its_sign_first()
    {
        var south = new Target("SOUTH", 5.5, -0.5, "Below the equator", ImagingMode.Broadband);   // between -1 and 0 degrees
        var request = Request(primary: Pick(south, ImagingMode.Broadband, 10, new[] { Window(0, 300) }));

        var coordinates = Walk(Parse(NinaExporter.Export(request).Json))
            .Single(n => n.ContainsKey("TargetName") && n["TargetName"]!.GetValue<string>() == "Below the equator")["InputCoordinates"]!.AsObject();

        Assert.True(coordinates["NegativeDec"]!.GetValue<bool>());
        Assert.Equal(0, coordinates["DecDegrees"]!.GetValue<int>());
        Assert.Equal(30, coordinates["DecMinutes"]!.GetValue<int>());
        var keys = coordinates.Select(p => p.Key).ToList();
        Assert.True(keys.IndexOf("NegativeDec") < keys.IndexOf("DecDegrees"));   // NINA's setters read the sign first
    }

    // ---- the segments -------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "EXP-002")]
    public void Each_usable_window_becomes_a_filter_segment_that_waits_for_its_start_and_ends_on_its_time()
    {
        var root = Parse(NinaExporter.Export(Request()).Json);

        var first = Named(root, "Asterly: segment L-Pro 19:47-01:15").Single();
        var second = Named(root, "Asterly: segment L-Pro 02:45-05:47").Single();

        var wait = OfType(first, "WaitForTime").Single();
        Assert.Equal((19, 47, 0), (wait["Hours"]!.GetValue<int>(), wait["Minutes"]!.GetValue<int>(), wait["Seconds"]!.GetValue<int>()));
        var until = OfType(first, "TimeCondition").Single();
        Assert.Equal((1, 15, 0), (until["Hours"]!.GetValue<int>(), until["Minutes"]!.GetValue<int>(), until["Seconds"]!.GetValue<int>()));

        Assert.Equal((2, 45), (OfType(second, "WaitForTime").Single()["Hours"]!.GetValue<int>(), OfType(second, "WaitForTime").Single()["Minutes"]!.GetValue<int>()));
        Assert.Equal((5, 47), (OfType(second, "TimeCondition").Single()["Hours"]!.GetValue<int>(), OfType(second, "TimeCondition").Single()["Minutes"]!.GetValue<int>()));

        // The segments use the sky darkness filter of the plan, and no other filter's segment is left in the target.
        Assert.All(OfType(first, "SwitchFilter"), s => Assert.Equal("L-Pro", s["Filter"]!["_name"]!.GetValue<string>()));
        Assert.Empty(Named(root, "Asterly: segment IR Cut"));
        Assert.Empty(Named(root, "Asterly: segment L-Extreme"));
    }

    [Fact]
    [Trait("Requirement", "EXP-002")]
    public void A_narrowband_target_uses_the_narrowband_filter()
    {
        var narrow = Pick(M81, ImagingMode.Narrowband, 157, new[] { Window(0, 600) });

        var root = Parse(NinaExporter.Export(Request(primary: narrow)).Json);

        Assert.Single(Named(root, "Asterly: segment L-Extreme 19:47-05:47"));
    }

    [Fact]
    [Trait("Requirement", "EXP-002")]
    public void The_wait_for_the_target_is_kept_only_when_it_is_not_usable_at_dusk()
    {
        var upAtDusk = Parse(NinaExporter.Export(Request()).Json);
        Assert.DoesNotContain("Asterly: wait for target", TargetNames(upAtDusk));

        var late = Pick(M31, ImagingMode.Broadband, 35, new[] { Window(135, 400) });
        var later = Parse(NinaExporter.Export(Request(primary: late)).Json);
        Assert.Contains("Asterly: wait for target", TargetNames(later));
        var wait = OfType(Named(later, "Asterly: wait for target").Single(), "WaitForTime").Single();
        Assert.Equal((22, 2), (wait["Hours"]!.GetValue<int>(), wait["Minutes"]!.GetValue<int>()));
    }

    // ---- flats --------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "EXP-003")]
    public void Flats_at_the_start_of_the_night_have_one_set_per_filter_the_plan_uses_and_nothing_after_capture()
    {
        var root = Parse(NinaExporter.Export(Request(FlatsPlacement.StartOfNight)).Json);

        var group = Named(root, "Asterly: flats at start of night").Single();
        var sets = OfType(group, "AutoExposureFlat");
        var set = Assert.Single(sets);
        Assert.Equal("L-Pro", OfType(set, "SwitchFilter").First()["Filter"]!["_name"]!.GetValue<string>());
        Assert.Equal(FlatsRules.FramesPerSet, OfType(set, "LoopCondition").Single()["Iterations"]!.GetValue<int>());
        Assert.Empty(Walk(root).Where(n => (n["Name"]?.GetValue<string>() ?? "").StartsWith("Asterly: flats after capture")));
        Assert.Equal("Annotation", TargetNames(root)[0]);   // the Target area still starts with its note
    }

    [Fact]
    [Trait("Requirement", "EXP-003")]
    public void Flats_after_capture_follow_the_segments_and_the_start_group_is_dropped()
    {
        var root = Parse(NinaExporter.Export(Request(FlatsPlacement.AfterCapture)).Json);

        Assert.Empty(Named(root, "Asterly: flats at start of night"));
        var after = Named(root, "Asterly: flats after capture L-Pro").Single();
        Assert.Equal(FlatsRules.FramesPerSet, OfType(after, "LoopCondition").First()["Iterations"]!.GetValue<int>());

        var imaging = Named(root, "Target Imaging Instructions").Single()["Items"]!["$values"]!.AsArray().OfType<JsonObject>()
            .Select(i => i["Name"]?.GetValue<string>() ?? Type(i)).ToList();
        Assert.Equal(new[] { "Annotation", "Asterly: segment L-Pro 19:47-01:15", "Asterly: segment L-Pro 02:45-05:47", "Asterly: flats after capture L-Pro" }, imaging);
    }

    [Fact]
    [Trait("Requirement", "EXP-003")]
    public void No_flats_leaves_neither_group()
    {
        var root = Parse(NinaExporter.Export(Request(FlatsPlacement.None)).Json);

        Assert.Empty(Named(root, "Asterly: flats at start of night"));
        Assert.Empty(Walk(root).Where(n => (n["Name"]?.GetValue<string>() ?? "").StartsWith("Asterly: flats after capture")));
        Assert.Empty(OfType(root, "AutoExposureFlat"));
    }

    [Fact]
    [Trait("Requirement", "EXP-003")]
    public void The_default_is_the_start_of_the_night_for_a_panel_when_the_target_is_not_yet_usable()
    {
        var late = Pick(M31, ImagingMode.Broadband, 35, new[] { Window(135, 400) });

        Assert.Equal(FlatsPlacement.StartOfNight, NinaExporter.DefaultFlatsPlacement(Ed100, late, Dusk));
        Assert.Equal(FlatsPlacement.AfterCapture, NinaExporter.DefaultFlatsPlacement(Ed100, PrimaryPick(), Dusk));
        Assert.Equal(FlatsPlacement.None, NinaExporter.DefaultFlatsPlacement(Ed100 with { FlatsMethod = FlatsMethod.Sky }, late, Dusk));
    }

    [Fact]
    [Trait("Requirement", "PREF-002")]
    public void A_meridian_flip_needs_flats_on_both_sides_and_the_export_says_it_includes_one_set_per_filter()
    {
        var west = new[] { Window(300, 300) };

        var result = NinaExporter.Export(Request(primary: PrimaryPick(west)));

        Assert.Contains(result.Notes, w => w.Contains("both sides of the meridian flip") && w.Contains("one set per filter"));
        Assert.DoesNotContain(result.Warnings, w => w.Contains("both sides of the meridian flip"));   // #275: a note, not a warning
    }

    // ---- the backup ---------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "EXP-004")]
    public void The_backup_target_follows_the_primary_with_its_own_segments_and_gate()
    {
        var root = Parse(NinaExporter.Export(Request(backup: BackupPick())).Json);

        var names = TargetNames(root);
        Assert.Equal(new[] { "Annotation", "Asterly: flats at start of night", "M31 Andromeda Galaxy", "Backup: M81 Bode's Galaxy" }, names);

        var backup = Named(root, "Backup: M81 Bode's Galaxy").Single();
        Assert.Equal("M81 Bode's Galaxy", backup["Target"]!["TargetName"]!.GetValue<string>());
        Assert.Equal(new[] { "LoopCondition", "AboveHorizonCondition" }, backup["Conditions"]!["$values"]!.AsArray().OfType<JsonObject>().Select(Type));
        Assert.Single(Named(backup, "Asterly: segment L-Extreme 19:47-05:47"));
        Assert.Equal(247.0, backup["Target"]!["PositionAngle"]!.GetValue<double>());
    }

    [Fact]
    [Trait("Requirement", "EXP-004")]
    public void Without_a_backup_nothing_of_it_is_left_and_a_late_backup_waits_for_its_start()
    {
        var none = Parse(NinaExporter.Export(Request()).Json);
        Assert.DoesNotContain(TargetNames(none), n => n.StartsWith("Backup") || n == "Asterly: wait for backup");

        var late = Pick(M81, ImagingMode.Narrowband, 157, new[] { Window(300, 250) });
        var root = Parse(NinaExporter.Export(Request(backup: late)).Json);
        var wait = OfType(Named(root, "Asterly: wait for backup").Single(), "WaitForTime").Single();
        Assert.Equal((0, 47), (wait["Hours"]!.GetValue<int>(), wait["Minutes"]!.GetValue<int>()));   // 17:47Z + 300 min = 22:47Z = 00:47 local
    }

    // ---- the file NINA gets -------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "EXP-005")]
    public void The_export_is_one_night_and_is_named_for_it()
    {
        var result = NinaExporter.Export(Request(backup: BackupPick()));

        Assert.Equal("Asterly 2026-10-21 M31 Andromeda Galaxy", Parse(result.Json)["Name"]!.GetValue<string>());
        Assert.Contains(result.Summary, l => l.StartsWith("Night of 2026-10-21"));
        Assert.Contains(result.Summary, l => l.StartsWith("Primary: M31 Andromeda Galaxy"));
        Assert.Contains(result.Summary, l => l.StartsWith("Backup: M81 Bode's Galaxy"));
    }

    [Fact]
    [Trait("Requirement", "EXP-006")]
    public void The_output_has_unique_ids_defined_before_use_one_clock_provider_and_the_right_parents()
    {
        var root = Parse(NinaExporter.Export(Request(FlatsPlacement.AfterCapture, BackupPick())).Json);

        var seen = new HashSet<string>();
        foreach (var node in Walk(root))
        {
            if (node.ContainsKey("$id"))
                Assert.True(seen.Add(node["$id"]!.GetValue<string>()), $"duplicate id {node["$id"]}");
            if (node.ContainsKey("$ref"))
                Assert.Contains(node["$ref"]!.GetValue<string>(), seen);
        }

        Assert.Single(Walk(root).Where(n => n.ContainsKey("$type") && n["$type"]!.GetValue<string>().Contains("DateTimeProvider.")));

        foreach (var container in Walk(root).Where(n => n.ContainsKey("$id") && n.ContainsKey("Items")))
            foreach (var item in container["Items"]!["$values"]!.AsArray().OfType<JsonObject>().Where(i => i.ContainsKey("Parent")))
                Assert.Equal(container["$id"]!.GetValue<string>(), item["Parent"]!["$ref"]!.GetValue<string>());

        var known = Walk(JsonNode.Parse(TemplateText)).Where(n => n.ContainsKey("$type")).Select(Type).ToHashSet();
        Assert.Empty(Walk(root).Where(n => n.ContainsKey("$type")).Select(Type).Where(t => !known.Contains(t)).Distinct());
    }

    [Fact]
    [Trait("Requirement", "EXP-006")]
    public void The_position_angle_is_flagged_as_not_yet_calibrated_for_a_rotated_frame_only()
    {
        // #261: the angle rule matters only when the frame is turned off the default (long side at 0, NINA's 90 or 270).
        var rotated = PrimaryPick() with { Placement = new FramePlacement(0.0, 0.0, 300.0) };
        Assert.Contains(NinaExporter.Export(Request(primary: rotated)).Warnings, w => w.Contains("camera angle") && w.Contains("solved frame"));

        foreach (var angle in new[] { 90.0, 270.0 })
        {
            var square = PrimaryPick() with { Placement = new FramePlacement(0.0, 0.0, angle) };
            Assert.DoesNotContain(NinaExporter.Export(Request(primary: square)).Warnings, w => w.Contains("camera angle"));
        }
    }

    // ---- refusing -----------------------------------------------------------------------------------------------------

    private static ExportException Refused(ExportRequest request) => Assert.Throws<ExportException>(() => NinaExporter.Export(request));

    [Fact]
    [Trait("Requirement", "EXP-006")]
    public void A_template_that_is_not_json_or_not_a_sequence_is_refused_with_the_reason()
    {
        Assert.Contains("The template is not valid JSON", Refused(Request(template: "{ nope")).Problems[0]);
        Assert.Contains("not a NINA sequence", Refused(Request(template: "{ \"a\": 1 }")).Problems[0]);
        Assert.Contains("The template is empty", Refused(Request(template: "")).Problems[0]);
    }

    [Fact]
    [Trait("Requirement", "EXP-006")]
    public void A_template_missing_a_group_says_which_ones()
    {
        var damaged = Parse(TemplateText);
        foreach (var group in Named(damaged, "Asterly: target").Concat(Named(damaged, "Asterly: flats at start of night")).ToList())
        {
            var parent = group.Parent!.AsArray();
            parent.Remove(group);
        }

        var problems = Refused(Request(template: damaged.ToJsonString())).Problems;

        Assert.Contains("The template has no group named 'Asterly: target'.", problems);
        Assert.Contains("The template has no group named 'Asterly: flats at start of night'.", problems);
    }

    [Fact]
    [Trait("Requirement", "EXP-006")]
    public void A_plain_nina_sequence_is_refused_in_words_a_user_can_act_on()
    {
        var plain = Parse(TemplateText);
        var area = TargetsArea(plain);
        area["Items"]!["$values"]!.AsArray().Clear();

        var problems = Refused(Request(template: plain.ToJsonString())).Problems;

        Assert.StartsWith("This is a NINA sequence without the groups Asterly fills in. Use Asterly's simple template", problems[0]);
        Assert.DoesNotContain(problems, p => p.Contains(".py"));                 // #486: no script that is not in the release
        Assert.Contains("The template has no group named 'Asterly: target'.", problems);
    }

    [Fact]
    [Trait("Requirement", "EXP-006")]
    public void A_filter_the_template_does_not_know_is_refused_and_the_fix_is_named()
    {
        var odd = RigWith(new Filter("Ha 3nm", FilterKind.Narrowband, FilterRole.DualBand), LPro);
        var narrow = Pick(M81, ImagingMode.Narrowband, 157, new[] { Window(0, 600) });

        var problems = Refused(Request(primary: narrow, rig: odd)).Problems;

        Assert.Contains(problems, p => p.Contains("no segment group for the filter 'Ha 3nm'") && p.Contains("Use Asterly's simple template") && p.Contains("'Asterly: segment Ha 3nm'"));
    }

    [Fact]
    [Trait("Requirement", "EXP-006")]
    public void A_target_without_usable_time_or_without_a_filter_is_refused()
    {
        var nothing = Pick(M31, ImagingMode.Broadband, 35, Array.Empty<UsableWindow>());
        Assert.Contains("has no Usable time on this Night", Refused(Request(primary: nothing)).Problems[0]);

        var noFilter = RigWith(LPro);
        var narrow = Pick(M81, ImagingMode.Narrowband, 157, new[] { Window(0, 600) });
        Assert.Contains(Refused(Request(primary: narrow, rig: noFilter)).Problems, p => p.Contains("no filter for") && p.Contains("Rig"));
    }

    [Fact]
    [Trait("Requirement", "EXP-002")]
    public void A_template_made_before_the_rename_with_Jasno_groups_exports_the_same_sequence()
    {
        Assert.Contains("\"Asterly: target\"", TemplateText);
        var legacy = TemplateText.Replace("\"Name\": \"Asterly: ", "\"Name\": \"Jasno: ", StringComparison.Ordinal);

        Assert.Equal(NinaExporter.Export(Request()).Json, NinaExporter.Export(Request(template: legacy)).Json);
    }
}
