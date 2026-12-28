using Planner.Core;

namespace Planner.Core.Tests;

public sealed class ExportFlowTests : IDisposable
{
    private readonly TestData _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private async Task<PlanResult> PlanAsync() =>
        await new PlanService().RunAsync(new PlanRequest(
            _fixture.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue()));

    [Fact]
    [Trait("Requirement", "EXP-001")]
    public async Task Before_exporting_the_screen_draws_the_target_and_the_backup_as_two_lanes()
    {
        var result = await PlanAsync();
        var primary = result.Plan.Picks.Single(p => p.Target.Id == "NGC0224");
        var backup = result.Plan.Picks.Single(p => p.Target.Id == "NGC3031");

        var lanes = ExportFlow.Lanes(result, ExportFlow.Choose(result, "NGC0224", "NGC3031", noBackup: false, flats: null))!;

        // #87, #261: what will be exported is drawn before the export: one lane per target, each stretch named by its filter.
        // #285: the flats have a lane of their own after the targets', and each lane says its first start and last end.
        Assert.Equal(new[] { "Target", "Backup", "Flats" }, lanes.Lanes.Select(l => l.Role));
        Assert.Equal(new[] { "NGC0224", "NGC3031" }, lanes.Lanes.Take(2).Select(l => l.Name));
        Assert.All(lanes.Lanes, l => Assert.Matches(@"^\d\d:\d\d$", l.StartClock!));
        Assert.All(lanes.Lanes, l => Assert.Matches(@"^\d\d:\d\d$", l.EndClock!));
        Assert.Equal(primary.Segments.Count > 0 ? primary.Segments.Count : primary.Windows.Count, lanes.Lanes[0].Stretches.Count);
        Assert.Equal(backup.Segments.Count > 0 ? backup.Segments.Count : backup.Windows.Count, lanes.Lanes[1].Stretches.Count);
        Assert.All(lanes.Lanes.SelectMany(l => l.Stretches), s =>
        {
            Assert.InRange(s.From, 0.0, 1.0);
            Assert.InRange(s.To, s.From, 1.0);
        });
        Assert.All(lanes.Lanes.Take(2).SelectMany(l => l.Stretches), s => Assert.False(string.IsNullOrEmpty(s.Label)));
        Assert.StartsWith("Sunset ", lanes.StartLabel);
        Assert.StartsWith("Sunrise ", lanes.EndLabel);
        var local = new LocalTime(result.Site.TimeZone);
        if (primary.MeridianCrossingUtc is { } crossing)
            Assert.Equal($"Flip {local.Clock(crossing)}", lanes.FlipLabel);

        // #116: without a backup its lane says why: the owner left it out, or no target meets the backup rule.
        var alone = ExportFlow.Lanes(result, ExportFlow.Choose(result, "NGC0224", null, noBackup: true, flats: null), backupWanted: false)!;
        Assert.Equal("not included", alone.Lanes[1].Note);
        Assert.Empty(alone.Lanes[1].Stretches);
        Assert.Equal("none qualifies: no other target is usable for 60 minutes from dusk and 30° or more from NGC0224",
            ExportFlow.Lanes(result, ExportFlow.Choose(result, "NGC0224", null, noBackup: true, flats: null), backupWanted: true)!.Lanes[1].Note);
    }

    [Fact]
    [Trait("Requirement", "EXP-006")]
    public void The_written_file_is_read_back_and_checked_as_a_NINA_sequence()
    {
        // #254: the NINA sequence check moved from Preflight to Export, where the file exists to be checked.
        var good = Path.Combine(_fixture.Folder, "good.json");
        File.WriteAllText(good, """{ "$id": "1", "Items": { "$id": "2", "$values": [ { "$id": "3", "Parent": { "$ref": "2" } } ] } }""");
        var check = ExportFlow.CheckWritten(good);
        Assert.Equal(("sequence", "NINA sequence", Planner.Engine.CheckStatus.Pass), (check.Id, check.Title, check.Status));
        Assert.Equal("The written file reads back as a NINA sequence: 3 ids, each once, and every reference defined before it is used.", check.Detail);

        var broken = Path.Combine(_fixture.Folder, "broken.json");
        File.WriteAllText(broken, """{ "$id": "1", "Items": { "$id": "1", "Parent": { "$ref": "9" } } }""");
        var failed = ExportFlow.CheckWritten(broken);
        Assert.Equal(Planner.Engine.CheckStatus.Fail, failed.Status);
        Assert.Equal("The written file would not load in NINA: duplicate $id 1; $ref 9 is not defined before it is used.", failed.Detail);

        var text = Path.Combine(_fixture.Folder, "text.json");
        File.WriteAllText(text, "not json");
        Assert.StartsWith("The written file is not JSON:", ExportFlow.CheckWritten(text).Detail);
        Assert.Equal(Planner.Engine.CheckStatus.Fail, ExportFlow.CheckWritten(Path.Combine(_fixture.Folder, "missing.json")).Status);
    }

    [Fact]
    [Trait("Requirement", "STN-004")]
    public async Task Each_station_type_has_its_export_behind_one_interface_and_no_station_means_the_NINA_sequence()
    {
        // #340: the station type picks the export; the app and the command line no longer choose between two methods.
        Assert.Same(StationExports.Nina, StationExports.For(null));
        Assert.Same(StationExports.Nina, StationExports.For(Planner.Engine.StationType.Nina));
        Assert.Same(StationExports.Polaris, StationExports.For(Planner.Engine.StationType.Polaris));
        Assert.Equal((true, ""), (StationExports.Nina.NeedsTemplate, StationExports.Nina.FileSuffix));
        Assert.Equal((false, ExportFlow.PolarisSuffix), (StationExports.Polaris.NeedsTemplate, StationExports.Polaris.FileSuffix));

        var result = await PlanAsync();
        var choice = ExportFlow.Choose(result, "NGC0224", null, noBackup: true, flats: null);
        var now = TestData.Now.UtcDateTime;
        Assert.Throws<Planner.Export.Nina.ExportException>(() => StationExports.Nina.Build(result, choice, new ExportInputs(now)));

        // The Polaris document needs no template, and the station checks it itself, so there is no read-back check of the file.
        var polaris = StationExports.Polaris.Build(result, choice, new ExportInputs(now));
        Assert.Contains("\"$type\": \"Sequential\"", polaris.Json);
        var written = ExportFlow.Save(Path.Combine(_fixture.Folder, "exports", "p.json"), polaris);
        Assert.Null(StationExports.Polaris.CheckWritten(written));
        Assert.Equal("sequence", StationExports.Nina.CheckWritten(written)!.Id);
    }

    // The Rigs the first start wizard writes (#486): no filter ticked, one, and the common mono set; and one with names of its own.
    [Theory]
    [Trait("Requirement", "EXP-001")]
    [InlineData("""{ "name": "No filter", "kind": "broadband" }""", "No filter")]
    [InlineData("""{ "name": "L", "kind": "broadband" }, { "name": "R", "kind": "broadband" }, { "name": "G", "kind": "broadband" }, { "name": "B", "kind": "broadband" }, { "name": "Ha", "kind": "narrowband" }, { "name": "OIII", "kind": "narrowband" }, { "name": "SII", "kind": "narrowband" }""", "L")]
    [InlineData("""{ "name": "Baader 7", "kind": "broadband", "role": "lightPollution", "stationName": "Slot 7" }, { "name": "ALP-T", "kind": "narrowband", "role": "dualBand" }""", "Slot 7")]
    public async Task Any_Rig_exports_with_the_simple_template_and_a_backup_it_has_a_filter_for(string filters, string expected)
    {
        File.WriteAllText(Path.Combine(_fixture.Folder, "rigs", "any.json"), $$"""
            { "schemaVersion": 1, "name": "any", "scope": { "name": "S", "focalLengthMm": 550 },
              "camera": { "name": "C", "sensorWidthMm": 23.5, "sensorHeightMm": 15.7, "pixelSizeUm": 3.76 },
              "filters": [ {{filters}} ], "flatsMethod": "panel" }
            """);
        var catalogue = _fixture.WriteCatalogue();
        // A nebula 40 degrees from M31 and high at dusk: the best backup, and narrowband.
        var fields = new string[32];
        Array.Fill(fields, "");
        (fields[0], fields[1], fields[2], fields[3], fields[4], fields[5], fields[6]) = ("NGC7000", "HII", "20:59:17.00", "+44:31:44.0", "Cyg", "120", "100");
        fields[28] = "North America Nebula";
        File.AppendAllText(Path.Combine(catalogue, "NGC.csv"), "\n" + string.Join(";", fields));
        var result = await new PlanService().RunAsync(new PlanRequest(_fixture.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), "any", catalogue));

        var choice = ExportFlow.Choose(result, "NGC0224", null, noBackup: false, flats: null);
        var exported = StationExports.Nina.Build(result, choice, new ExportInputs(TestData.Now.UtcDateTime, File.ReadAllText(Planner.Data.NinaTemplateFile.SimplePath())));

        Assert.Empty(Planner.Export.Nina.NinaExporter.CheckSequence(exported.Json).Problems);
        Assert.Contains(result.Plan.Picks, p => p.Target.Id == "NGC7000" && p.UsableHours > 0);
        Assert.Equal(result.Rig!.Filters.Any(f => f.Kind == Planner.Engine.FilterKind.Narrowband), choice.Backup?.Target.Id == "NGC7000");
        Assert.Contains(expected, ExportFlow.Lanes(result, choice)!.Lanes[0].Stretches.Select(s => s.Label));   // the name the file has

        // #487: without a narrowband filter the nebula stays listed and marked, after every target the Rig can image, and is never
        // Today's best, the default export or the one lifted by a project.
        var nebula = result.Plan.Picks.Single(p => p.Target.Id == "NGC7000");
        var lacks = result.Rig.Filters.All(f => f.Kind == Planner.Engine.FilterKind.Broadband);
        Assert.Equal(lacks ? Planner.Engine.FilterKind.Narrowband : null, nebula.NeedsFilter);
        var screen = PickScreen.From(result);
        var row = screen.Rows.Single(r => r.Id == "NGC7000");
        Assert.Equal(lacks, row.GroupHeader == "Needs a filter the Rig does not have");
        Assert.Equal(lacks ? "needs NB filter" : null, row.NeedsFilterLabel);
        Assert.Equal(!lacks, Tonight.Best(result, screen).Any(b => b.Id == "NGC7000"));
        if (!lacks)
            return;

        Assert.Same(row, screen.Rows[^1]);
        Assert.Contains("Filter: needs a narrowband filter, and the Rig has none", row.Detail);
        Assert.All(result.Plan.Picks.SkipWhile(p => p.NeedsFilter is null), p => Assert.NotNull(p.NeedsFilter));
        Assert.Null(ExportFlow.Choose(result, null, null, noBackup: true, flats: null).Primary.NeedsFilter);
        var project = nebula with { Project = new Planner.Engine.PickProject("nebula", Planner.Engine.ProjectState.Active, 1.0, 0.0, true) };
        Assert.False(PickText.IsLifted(project));

        // Preflight blames the Rig, not the template, and its button opens the Rig.
        var preflight = PreflightScreen.For(result, nebula, PreflightContext.Load(_fixture.Folder, null, TestData.Now));
        var rig = preflight.Rows.Single(r => r.Title == "Rig");
        Assert.Equal(("no narrowband filter", PreflightFix.EditRig), (rig.Short, rig.Fix));
        Assert.Equal("found", preflight.Rows.Single(r => r.Title == "NINA template").Short);
    }

    [Theory]
    [Trait("Requirement", "EXP-001")]
    [InlineData(0.7123056, 41.26917, "00h 42m 44.3s", "+41\u00b0 16' 09\"")]
    [InlineData(5.5881389, -5.391111, "05h 35m 17.3s", "-05\u00b0 23' 28\"")]
    [InlineData(23.99999999, -0.00001, "00h 00m 00.0s", "+00\u00b0 00' 00\"")]
    [InlineData(1.99999, 9.99999, "02h 00m 00.0s", "+10\u00b0 00' 00\"")]
    public void Positions_to_type_in_are_rounded_as_a_whole(double ra, double dec, string raText, string decText) =>
        Assert.Equal((raText, decText), (HandSetup.Ra(ra), HandSetup.Dec(dec)));

    [Fact]
    [Trait("Requirement", "CAT-006")]
    public async Task A_smart_telescope_Rig_plans_but_Export_says_it_does_not_run_NINA()
    {
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "equipment", "smarttelescopes"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "equipment", "smarttelescopes", "seestar.json"), """
            { "schemaVersion": 1, "name": "ZWO Seestar S50", "focalLengthMm": 250, "apertureMm": 50, "sensorWidthMm": 5.6, "sensorHeightMm": 3.2,
              "pixelSizeUm": 2.9, "minAltitudeDeg": 35, "mount": "altAz" }
            """);
        File.WriteAllText(Path.Combine(_fixture.Folder, "rigs", "smart.json"),
            """{ "schemaVersion": 1, "name": "smart", "smartTelescope": { "part": "seestar" }, "flatsMethod": "sky" }""");

        var result = await new PlanService().RunAsync(new PlanRequest(
            _fixture.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), "smart", _fixture.WriteCatalogue()));

        Assert.Equal("ZWO Seestar S50", result.Rig!.Device!.Name);
        Assert.Equal(35, result.Site.EquipmentMinAltitudeDeg);
        Assert.NotEmpty(result.Plan.Picks);   // Pick works: the field of view is the device's
        var refused = Assert.Throws<Planner.Export.Nina.ExportException>(() => ExportFlow.Choose(result, null, null, noBackup: true, flats: null));
        Assert.Contains("ZWO Seestar S50 is a smart telescope and does not run NINA", string.Join(" ", refused.Problems));

        // #486: the values to set up by hand; no camera angle, which a smart telescope cannot be turned to.
        var pick = result.Plan.Picks.Single(p => p.Target.Id == "NGC0224");
        var values = HandSetup.Values(result, pick, withTimes: true);
        Assert.Equal(new[] { "RA (J2000)", "Dec (J2000)", "Times" }, values.Select(v => v.Name));
        Assert.StartsWith("19:47", values[2].Value);
        Assert.StartsWith("M31 Andromeda Galaxy, night of Wed 21 Oct 2026", HandSetup.Text(result, pick));
    }
}
