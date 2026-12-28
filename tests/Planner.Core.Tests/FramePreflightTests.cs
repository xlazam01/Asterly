using Planner.Engine;
using Planner.Weather;

namespace Planner.Core.Tests;

public sealed class FramePreflightTests : IDisposable
{
    private readonly TestData _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private const string CheckedRig = """
        { "schemaVersion": 1, "name": "checked",
          "scope": { "name": "Refractor", "focalLengthMm": 900 },
          "camera": { "name": "Colour camera", "sensorWidthMm": 23.5, "sensorHeightMm": 15.7, "pixelSizeUm": 3.76 },
          "filters": [ { "name": "L-Pro", "kind": "broadband", "flatExposureSec": 1.5 } ],
          "flatsMethod": "panel",
          "checklist": [ "Cap off", "Dew heater on" ] }
        """;

    private async Task<PlanResult> PlanAsync(string? rig = "main")
    {
        File.WriteAllText(Path.Combine(_fixture.Folder, "rigs", "checked.json"), CheckedRig);
        var request = new PlanRequest(
            _fixture.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), rig, _fixture.WriteCatalogue());
        return await new PlanService().RunAsync(request);
    }

    private static PreflightContext Context(TemplateState template = TemplateState.NotProvided) =>
        new(TestData.Now, template, "astro-data/nina/template.json");

    // ---- Frame -----------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task Frame_detail_gives_the_field_of_view_target_size_framing_and_the_flip()
    {
        var row = PickScreen.From(await PlanAsync()).Rows[0];

        Assert.Equal("Field of view: 89.8 x 60.0 arcmin (1.50 x 1.00 degrees, Rig main)", row.FrameDetail[0]);
        Assert.Equal("Pixel scale: 0.86″/px, matched to typical seeing of 2″ to 3″ (computed)", row.FrameDetail[1]);
        Assert.Equal("Target size: 177.8 x 69.7 arcmin", row.FrameDetail[2]);
        Assert.Contains("Framing: fills 297% of the short side (fit 85%), position angle 35 degrees - mosaic available", row.FrameDetail);
        Assert.Contains("Camera angle: 125 degrees (the long side's 35 plus 90; the export writes this number)", row.FrameDetail);
        Assert.Contains("Mode: single frame", row.FrameDetail);
        Assert.Contains("Meridian: crosses at 23:45", row.FrameDetail);
        Assert.Contains(row.FrameDetail, l => l.StartsWith("After the flip (west of the meridian): "));
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    [Trait("Requirement", "DATA-003")]
    public async Task A_frame_placed_by_hand_shows_its_centre_and_angle_as_manual_with_the_computed_angle_beside()
    {
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "projects"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "projects", "andromeda.json"), """
            { "schemaVersion": 1, "name": "andromeda", "target": "NGC0224", "state": "active" }
            """);
        Planner.Data.OverrideFile.SetFramePlacement(_fixture.Folder, "andromeda", new FramePlacement(-12.5, 20, 300));

        var row = PickScreen.From(await PlanAsync()).Rows.Single(r => r.Id == "NGC0224");

        Assert.Contains("Camera angle: 300 degrees (manual; computed 125; the export writes this number)", row.FrameDetail);
        Assert.Contains(row.FrameDetail, l => l.StartsWith("Frame centre: 12.5 arcmin west, 20.0 arcmin north of the target (RA 00:41:") && l.EndsWith(", manual)"));
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task Frame_visual_gives_the_sizes_to_draw_the_fit_signal_and_the_fill()
    {
        var rows = PickScreen.From(await PlanAsync()).Rows;

        var m31 = rows.Single(r => r.Id == "NGC0224").Frame!;
        Assert.Equal(1.496, m31.FovWidthDeg, 3);
        Assert.Equal(1.0, m31.FovHeightDeg, 2);
        Assert.Equal((177.83, 69.66), (Math.Round(m31.ObjectMajorArcmin!.Value, 2), Math.Round(m31.ObjectMinorArcmin!.Value, 2)));
        // 297% of the short side: the Score counts a mosaic-sized target at 85% of a full fit, and every place shows that 85% (#115).
        Assert.Equal((8, SignalLevel.Green), (m31.Fit!.Value, m31.Fit.Level));
        Assert.Equal(297, m31.FillPercent!.Value, 0);
        Assert.Equal("Single frame; a mosaic is suggested", m31.ModeText);
        Assert.Equal("fits 85%: fills 297% of the short side; larger than one frame, so it counts 85% of a full fit", m31.Fit.Detail);

        // M81 is 20 x 10 arcmin: a third of the short side, so (0.333 - 0.15) / (0.40 - 0.15) = 0.73 of the fit.
        var m81 = rows.Single(r => r.Id == "NGC3031").Frame!;
        Assert.Equal((7, SignalLevel.Yellow), (m81.Fit!.Value, m81.Fit.Level));
        Assert.Equal(33, m81.FillPercent!.Value, 0);
        Assert.Equal("fits 73%: fills 33% of the short side", m81.Fit.Detail);
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public async Task Frame_visual_of_a_mosaic_project_says_mosaic_with_the_panel_count()
    {
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "projects"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "projects", "andromeda.json"), """
            { "schemaVersion": 1, "name": "andromeda", "target": "NGC0224", "state": "active", "framing": "mosaic" }
            """);

        var visual = PickScreen.From(await PlanAsync()).Rows.Single(r => r.Id == "NGC0224").Frame!;

        Assert.StartsWith("Mosaic, ", visual.ModeText);
        Assert.True(visual.Panels > 1);
        Assert.Equal($"Mosaic, {visual.Panels} panels", visual.ModeText);

        // #306: the fill is the target against the whole grid (major axis along its long side), not against one panel.
        var mosaic = (await PlanAsync()).Plan.Picks.Single(p => p.Target.Id == "NGC0224").Mosaic!;
        var across = mosaic.PanelWidthDeg * (1 + (mosaic.Columns - 1) * (1 - mosaic.OverlapFraction));
        var down = mosaic.PanelHeightDeg * (1 + (mosaic.Rows - 1) * (1 - mosaic.OverlapFraction));
        var expected = Math.Max(177.83 / 60.0 / Math.Max(across, down), 69.66 / 60.0 / Math.Min(across, down)) * 100.0;
        Assert.Equal(expected, visual.FillPercent!.Value, 0);
        Assert.True(visual.FillPercent < 100);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task Frame_visual_needs_a_rig()
    {
        Assert.All(PickScreen.From(await PlanAsync(rig: null)).Rows, r => Assert.Null(r.Frame));
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task Frame_detail_without_a_rig_says_a_rig_is_needed()
    {
        var row = PickScreen.From(await PlanAsync(rig: null)).Rows[0];

        Assert.Equal("Rig: none selected; framing needs a Rig (choose one in the top bar).", row.FrameDetail[0]);
        Assert.DoesNotContain(row.FrameDetail, l => l.StartsWith("Field of view"));
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public async Task Frame_detail_lists_mosaic_panels_when_the_project_is_a_mosaic()
    {
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "projects"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "projects", "andromeda.json"), """
            { "schemaVersion": 1, "name": "andromeda", "target": "NGC0224", "state": "active", "framing": "mosaic" }
            """);

        var row = PickScreen.From(await PlanAsync()).Rows.Single(r => r.Id == "NGC0224");

        Assert.Contains("Mode: mosaic", row.FrameDetail);
        Assert.Contains(row.FrameDetail, l => l.StartsWith("Mosaic: ") && l.Contains("not locked"));
        Assert.Contains(row.FrameDetail, l => l.StartsWith("Panel 1 (column 1, row 1): RA "));
    }

    // ---- Preflight -------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "FRAME-001")]
    public async Task A_target_that_overflows_a_single_frame_shows_the_scored_fit_suggests_a_mosaic_and_flags_the_fill()
    {
        var result = await PlanAsync();
        var m31 = result.Plan.Picks.Single(p => p.Target.Id == "NGC0224");        // 178 arcmin against a 60 arcmin short side

        var frame = FrameVisual.For(result, m31)!;

        // #115 (replacing the display-only cap of #79): the Fit is the framing part the Score used, the same 85% Detail and Pro give;
        // the mode says a mosaic is suggested, and the overflowing fill is flagged red instead of reading as a full, good meter.
        Assert.Equal("Single frame; a mosaic is suggested", frame.ModeText);
        Assert.Equal(m31.Breakdown!.FramingPart!.Value, 0.85, 6);
        Assert.Equal(8, frame.Fit.Value);
        Assert.Contains("larger than one frame", frame.Fit.Detail);
        Assert.Equal((10, SignalLevel.Red), (frame.Fill!.Value, frame.Fill.Level));
        Assert.Equal("297 %, larger than the frame", frame.Fill.Detail);

        // The survey picture of a single frame is the frame itself: no partial rectangle is drawn on it.
        Assert.Empty(CutoutPlan.For(result, m31).Frames);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public async Task Every_check_that_does_not_pass_offers_its_fix_and_the_summary_fills_to_the_pass_count()
    {
        var result = await PlanAsync();
        var pick = result.Plan.Picks.First(p => p.UsableHours > 0);

        var screen = PreflightScreen.For(result, pick, Context());
        PreflightRow Row(string title) => screen.Rows.Single(r => r.Title == title);

        // #86: a check that fails or was not checked says how to put it right, as an action the app can take.
        Assert.Equal((PreflightFix.ChooseTemplate, "Choose template…"), (Row("NINA template").Fix, Row("NINA template").FixLabel));
        Assert.Equal((PreflightFix.OpenStations, "Connect the station"), (Row("Station filters").Fix, Row("Station filters").FixLabel));
        Assert.DoesNotContain(screen.Rows, r => r.Title == "NINA sequence");   // #254: checked on Export once the file is written
        Assert.Equal(PreflightFix.Refresh, Row("Forecast age").Fix);         // no forecast in this plan
        // #125: a missing horizon cannot be drawn in the app yet; the row says where its file goes and opens that folder.
        Assert.Equal((PreflightFix.OpenHorizonFolder, "Open the horizons folder"), (Row("Site").Fix, Row("Site").FixLabel));
        Assert.Contains("horizons folder of the data folder, as home.json", Row("Site").Detail);
        Assert.Equal(PreflightFix.None, Row("Rig").Fix);                          // it passes: nothing to do

        // The meter fills to the share of the checks run that pass; its colour still says the night is not ready.
        var run = screen.Report.Checks.Count(c => c.Status != CheckStatus.NotChecked);
        Assert.Equal((int)Math.Round(10.0 * screen.Report.Checks.Count(c => c.Status == CheckStatus.Pass) / run, MidpointRounding.AwayFromZero), screen.ReadyScore);
        Assert.True(screen.ReadyScore > 0);
        Assert.Equal(SignalLevel.Red, screen.ReadyLevel);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public async Task The_tally_counts_pass_warn_fail_and_not_checked_and_the_score_leaves_not_checked_out()
    {
        // #254: "rig ready" stood beside a yellow "4 of 8 checks pass" because checks that could not run counted as not passing.
        var result = await PlanAsync("checked");
        var screen = PreflightScreen.For(result, result.Plan.Picks.First(p => p.UsableHours > 0), Context());

        Assert.Equal(new[] { "pass", "warn", "fail", "not checked" }, screen.TallyParts.Select(p => p.Label));
        Assert.Equal(new SignalLevel?[] { SignalLevel.Green, SignalLevel.Yellow, SignalLevel.Red, null }, screen.TallyParts.Select(p => p.Level));
        foreach (var (part, status) in screen.TallyParts.Zip(new[] { CheckStatus.Pass, CheckStatus.Warn, CheckStatus.Fail, CheckStatus.NotChecked }))
            Assert.Equal(screen.Report.Checks.Count(c => c.Status == status), part.Count);
        Assert.Equal(screen.Report.Checks.Count, screen.TallyParts.Sum(p => p.Count));
        Assert.Equal(string.Join(", ", screen.TallyParts.Where(p => p.Count > 0).Select(p => $"{p.Count} {p.Label}")), screen.Tally);

        // A check that was not run does not lower the score: the same checks with one more "not checked" score the same.
        var checks = screen.Report.Checks.Where(c => c.Status != CheckStatus.NotChecked).ToList();
        var fewer = screen with { Report = new PreflightReport(checks) };
        var more = screen with { Report = new PreflightReport(checks.Append(new PreflightCheck("x", "X", CheckStatus.NotChecked, "")).ToList()) };
        Assert.Equal(fewer.ReadyScore, more.ReadyScore);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void Every_check_passes_only_when_none_warns_or_fails_and_one_was_run()
    {
        PreflightScreen With(params CheckStatus[] statuses) => new(
            "", Array.Empty<string>(), null, Array.Empty<string>(), Array.Empty<string>(),
            new PreflightReport(statuses.Select((s, i) => new PreflightCheck($"c{i}", $"C{i}", s, "")).ToList()), Array.Empty<PreflightRow>());

        Assert.True(With(CheckStatus.Pass, CheckStatus.Pass).AllChecksPass);
        Assert.True(With(CheckStatus.Pass, CheckStatus.NotChecked).AllChecksPass);      // not checked is grey, not a warning (#262)
        Assert.Equal(10, With(CheckStatus.Pass, CheckStatus.NotChecked).ReadyScore);
        Assert.False(With(CheckStatus.Pass, CheckStatus.Warn).AllChecksPass);
        Assert.False(With(CheckStatus.Pass, CheckStatus.Fail).AllChecksPass);
        Assert.False(With(CheckStatus.NotChecked).AllChecksPass);
        Assert.Null(With(CheckStatus.NotChecked).ReadyScore);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public async Task Preflight_lists_the_checks_with_their_status_and_says_whether_the_night_is_ready()
    {
        var result = await PlanAsync();
        var pick = result.Plan.Picks.First(p => p.UsableHours > 0);

        var screen = PreflightScreen.For(result, pick, Context());

        Assert.Equal($"Preflight for {pick.Target.Id} ({pick.Target.Name}) on the night of Wed 21 Oct 2026 at home: rig not ready", screen.Heading);   // no template yet; #86 names the target
        Assert.Contains("[pass] Rig: Rig main: Refractor at 900 mm, Colour camera, 1 filter(s), flats by panel.", screen.Checks);
        Assert.Contains(screen.Checks, l => l.StartsWith("[FAIL] NINA template: No NINA template is set up")
            && l.EndsWith($"Asterly looked for {Path.GetFullPath("astro-data/nina/template.json")}."));          // #85: the real place, once
        Assert.Contains(screen.Checks, l => l.StartsWith("[warn] Forecast age: No forecast"));
    }

    private sealed class Overcast : IWeatherSource
    {
        public Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default)
        {
            var hours = Enumerable.Range(0, 36).Select(h => new HourlyConditions(new DateTime(2026, 10, 21, 8, 0, 0, DateTimeKind.Utc).AddHours(h), 100, 5, 60, 2)).ToList();
            return Task.FromResult(new WeatherResult(new ConditionsSnapshot(hours, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc)), null, MetNorwayClient.Attribution, false));
        }
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public async Task The_heading_speaks_for_the_rig_and_the_night_verdict_stands_beside_it()
    {
        // #180: "ready" on a No-go night read as a go; the heading is the rig's, and the night's verdict and score sit beside it.
        File.WriteAllText(Path.Combine(_fixture.Folder, "rigs", "checked.json"), CheckedRig);
        var result = await new PlanService(new Overcast()).RunAsync(new PlanRequest(
            _fixture.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue(), UseWeather: true));

        var screen = PreflightScreen.For(result, result.Plan.Picks[0], Context(TemplateState.Valid));

        Assert.EndsWith(": rig ready", screen.Heading);
        Assert.Equal(("Night", 0, SignalLevel.Red), (screen.Night!.Label, screen.Night.Value, screen.Night.Level));
        Assert.StartsWith("No-go", screen.Night.Detail);
        Assert.Contains(screen.Rows, r => r.Title == "Forecast age");                  // the check measures the forecast's age, not the sky

        Assert.Null(PreflightScreen.For(await PlanAsync(), result.Plan.Picks[0], Context()).Night);   // no forecast: no verdict to show
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public async Task A_valid_template_makes_preflight_ready()
    {
        var result = await PlanAsync();

        var screen = PreflightScreen.For(result, result.Plan.Picks[0], Context(TemplateState.Valid));

        Assert.EndsWith(": rig ready", screen.Heading);
        // #261: the app's heading, beside the night chip; #291: with the warnings counted, so it never reads ready beside a yellow tally.
        var warnings = screen.Report.Checks.Count(c => c.Status == CheckStatus.Warn);
        var notChecked = screen.Report.Checks.Count(c => c.Status == CheckStatus.NotChecked);   // #378: a ready rig with an open check says so
        var parts = new List<string>();
        if (warnings > 0) parts.Add($"{warnings} warning{(warnings == 1 ? "" : "s")}");
        if (notChecked > 0) parts.Add($"{notChecked} not checked");
        Assert.Equal(parts.Count == 0 ? "Rig ready" : $"Rig ready, {string.Join(", ", parts)}", screen.RigText);
        Assert.Contains(screen.Checks, l => l.StartsWith("[pass] NINA template"));
        // #261: a passing template check names no path; the place is said only when it is not found or not set up (#85).
        Assert.DoesNotContain("looked for", screen.Rows.Single(r => r.Title == "NINA template").Detail);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public async Task Each_check_has_a_short_value_for_the_compact_grid()
    {
        var result = await PlanAsync("checked");
        var screen = PreflightScreen.For(result, result.Plan.Picks.Single(p => p.Target.Id == "NGC0224"), Context(TemplateState.Valid));

        // #261: one mark and a short value per check; the full detail stays for a check that does not pass.
        string Short(string title) => screen.Rows.Single(r => r.Title == title).Short;
        Assert.Equal("checked", Short("Rig"));
        Assert.Equal("home", Short("Site"));
        Assert.Equal("found", Short("NINA template"));
        Assert.Equal("no station", Short("Station filters"));
        Assert.Equal("none", Short("Forecast age"));
        Assert.Matches(@"^\d+ sets?, \d+ min$", Short("Flats plan"));
        Assert.All(screen.Rows, r => Assert.InRange(r.Short.Length, 1, 24));
        Assert.All(screen.Rows, r => Assert.Equal(r.Signal.Level != SignalLevel.Green, r.ShowDetail));
        Assert.Equal("Rig not ready", PreflightScreen.For(result, result.Plan.Picks[0], Context()).RigText);
    }

    [Fact]
    [Trait("Requirement", "PREF-002")]
    public async Task Preflight_shows_the_flats_plan_for_the_chosen_pick()
    {
        var result = await PlanAsync("checked");
        var pick = result.Plan.Picks.Single(p => p.Target.Id == "NGC0224");

        var screen = PreflightScreen.For(result, pick, Context());

        Assert.StartsWith("Flats plan for NGC0224 (M31 Andromeda Galaxy): ", screen.Flats[0]);
        Assert.Contains(screen.Flats, l => l.Contains("L-Pro") && l.Contains("30 x 1.5 s"));
        Assert.DoesNotContain(screen.ProLines, l => l.StartsWith("Flats budget"));     // #261: a caption, gone from the page
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public async Task Preflight_without_a_rig_fails_the_rig_check_and_plans_no_flats()
    {
        var result = await PlanAsync(rig: null);

        var screen = PreflightScreen.For(result, result.Plan.Picks[0], Context());

        Assert.Contains(screen.Checks, l => l.StartsWith("[FAIL] Rig: No Rig selected"));
        Assert.Empty(screen.Flats);
    }

    // ---- the PC clock ----------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public async Task Preflight_compares_the_pcs_time_zone_with_the_sites()
    {
        var result = await PlanAsync();
        var prague = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");

        var same = PreflightScreen.For(result, result.Plan.Picks[0], Context() with { LocalZone = prague });
        var different = PreflightScreen.For(result, result.Plan.Picks[0], Context() with { LocalZone = TimeZoneInfo.Utc });

        Assert.Contains(same.Checks, l => l.StartsWith("[pass] PC clock: This PC's clock is on the Site's time (UTC+02:00)"));
        Assert.Contains(different.Checks, l => l.StartsWith("[warn] PC clock: This PC is on UTC+00:00 but the Site is on UTC+02:00"));
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public async Task The_ready_meter_and_its_colour_agree_with_the_signal_bands()
    {
        // #131: "4 of 8 checks pass" drew red at 5 / 10; with a failure the number stays in the red band, so it and the colour agree.
        var result = await PlanAsync();
        var screen = PreflightScreen.For(result, result.Plan.Picks.First(p => p.UsableHours > 0), Context());

        Assert.Contains(screen.Report.Checks, c => c.Status == CheckStatus.Fail);         // no template in this data folder
        Assert.InRange(screen.ReadyScore!.Value, 0, 4);
        Assert.Equal(SignalLevel.Red, screen.ReadyLevel);
        Assert.Equal(Favourability.Level(screen.ReadyScore.Value), screen.ReadyLevel);
    }
}
