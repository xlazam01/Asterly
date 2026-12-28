using System.Text.Json;
using Planner.Core;
using Planner.Engine;
using Planner.Weather;

namespace Planner.Core.Tests;

public sealed class ScreenTests : IDisposable
{
    private readonly TestData _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private async Task<PlanResult> PlanAsync(
        DateOnly? date = null, string? rig = null, WeatherResult? forecast = null, bool catalogue = true)
    {
        var request = new PlanRequest(
            _fixture.Folder, "home", TestData.Now, date ?? new DateOnly(2026, 10, 21), rig,
            catalogue ? _fixture.WriteCatalogue() : null, UseWeather: forecast is not null);
        return await new PlanService(forecast is null ? null : new Fixed(forecast)).RunAsync(request);
    }

    private sealed class Fixed(WeatherResult result) : IWeatherSource
    {
        public Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    // ---- Conditions ----------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task Conditions_shows_the_night_in_the_sites_local_time()
    {
        var screen = ConditionsScreen.From(await PlanAsync());

        Assert.Equal("Night of Wed 21 Oct 2026 at home (Europe/Prague)", screen.Heading);
        string Value(string label) => screen.Lines.Single(l => l.Label == label).Value;
        // The night is the nautical dark (#243); the astronomical dark inside it is listed too (Astropy golden data).
        Assert.Equal("2026-10-21 19:09", Value("Dusk"));
        Assert.Equal("2026-10-21 19:47", Value("Astronomical dusk"));
        Assert.Equal("2026-10-22 05:47", Value("Astronomical dawn"));
        Assert.Equal("2026-10-22 06:24", Value("Dawn"));
        Assert.Equal("Waxing Gibbous, 80% lit at local midnight", Value("Moon"));
        Assert.Equal("2026-10-21 16:07", Value("Moonrise"));
        Assert.Equal("2026-10-22 02:50", Value("Moonset"));
    }

    [Fact]
    [Trait("Requirement", "COND-003")]
    public async Task Conditions_says_when_weather_is_not_available()
    {
        var screen = ConditionsScreen.From(await PlanAsync());

        Assert.Equal("not available (no forecast requested); the plan rests on astronomy alone",
            screen.Lines.Single(l => l.Label == "Weather").Value);
        Assert.Null(screen.Verdict);
        Assert.Null(screen.Attribution);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    [Trait("Requirement", "COND-005")]
    public async Task Conditions_shows_the_verdict_its_reasons_the_warnings_and_the_attribution()
    {
        // Prague, night of Wed 21 Oct 2026 (dusk 17:47Z, dawn 03:47Z): clear all night, a gale at 22:00Z (midnight local).
        var hours = Enumerable.Range(0, 24).Select(h => new HourlyConditions(
            new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc).AddHours(h), 5, 5, 60, h == 10 ? 11.5 : 2)).ToList();
        var forecast = new WeatherResult(
            new ConditionsSnapshot(hours, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc)), null, MetNorwayClient.Attribution, false);

        var screen = ConditionsScreen.From(await PlanAsync(forecast: forecast));

        Assert.Equal("Go", screen.Verdict);
        Assert.Contains(screen.Reasons, r => r.StartsWith("Longest clear stretch"));
        Assert.Equal("Wind 11.5 m/s (warning from 8.0 m/s), from 2026-10-22 00:00", Assert.Single(screen.Warnings));
        Assert.Contains("MET Norway", screen.Attribution);
        Assert.Equal("forecast in use", screen.Lines.Single(l => l.Label == "Weather").Value);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task A_failed_forecast_is_shown_as_not_available_with_the_reason_and_the_attribution()
    {
        var forecast = new WeatherResult(null, "network error: no route", MetNorwayClient.Attribution, false);

        var screen = ConditionsScreen.From(await PlanAsync(forecast: forecast));

        Assert.Equal("not available (network error: no route); the plan rests on astronomy alone",
            screen.Lines.Single(l => l.Label == "Weather").Value);
        Assert.Contains("MET Norway", screen.Attribution);
    }

    [Fact]
    [Trait("Requirement", "COND-001")]
    [Trait("Requirement", "COND-008")]
    public async Task Conditions_says_a_night_without_astronomical_dark_is_narrowband_only()
    {
        var screen = ConditionsScreen.From(await PlanAsync(new DateOnly(2026, 6, 21)));

        // At 50 N on midsummer the Sun stays above -18 but goes below -12: the nautical dark is planned, for narrowband (#243).
        Assert.Contains("narrowband only", screen.Lines.Single(l => l.Label == "Night").Value);
        Assert.Contains(screen.Lines, l => l.Label == "Dusk");
    }

    // ---- Pick ----------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "PICK-009")]
    public async Task Pick_lists_the_usable_targets_best_first_with_score_hours_and_mode()
    {
        var screen = PickScreen.From(await PlanAsync());

        // Astropy golden data, prague 2026-10-21: M31 broadband 10.0 h, the whole astronomical dark, since the 80% Moon is never within
        // the night's 43° avoidance of it (#250) (hours part 0.967), M81 7.4 h (0.923); no Rig here, so the score is 80 x the hours
        // part: 77.3 and 73.9.
        Assert.Equal(new[] { "NGC0224", "NGC3031" }, screen.Rows.Select(r => r.Id));
        var first = screen.Rows[0];
        Assert.Equal((1, "M31 Andromeda Galaxy", "77.3", "10.0 h", "BB"), (first.Rank, first.Name, first.Score, first.Hours, first.Mode));
        Assert.Null(screen.Empty);
    }

    [Fact]
    [Trait("Requirement", "PICK-008")]
    public async Task A_picks_detail_has_its_why_and_leaves_the_windows_and_meridian_to_the_timeline()
    {
        var detail = PickScreen.From(await PlanAsync()).Rows[0].Detail;

        Assert.Contains("Why: 10.0 h usable, broadband", detail);
        // #130: the usable windows and the meridian are the Timeline's (beside the detail) and Frame's, not repeated here.
        Assert.DoesNotContain(detail, line => line.StartsWith("Usable: ") || line.StartsWith("Meridian: "));
    }

    [Fact]
    [Trait("Requirement", "PICK-001")]
    public async Task Pick_shows_only_the_requested_number_of_rows()
    {
        var screen = PickScreen.From(await PlanAsync(), top: 1);

        Assert.Single(screen.Rows);
    }

    [Fact]
    [Trait("Requirement", "PICK-001")]
    public async Task Pick_says_so_when_nothing_can_be_imaged()
    {
        var screen = PickScreen.From(await PlanAsync(new DateOnly(2026, 6, 21)));

        Assert.Empty(screen.Rows);
        Assert.Equal("No target can be imaged on this night.", screen.Empty);
    }

    [Fact]
    [Trait("Requirement", "FRAME-002")]
    public async Task With_a_rig_the_detail_adds_the_framing_and_the_sky_position_angle()
    {
        var detail = PickScreen.From(await PlanAsync(rig: "main")).Rows[0].Detail;

        Assert.Contains(detail, line => line.StartsWith("Framing: fills") && line.Contains("mosaic available") && line.Contains("position angle 35 degrees"));
    }

    [Fact]
    [Trait("Requirement", "SCORE-003")]
    public async Task Active_projects_come_first_each_group_by_score_numbered_by_row_with_a_score_meter_of_ten()
    {
        // #78, #249: the header says what the order is, the number is the row's place (not the global rank) and the meter is Score / 10.
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "projects"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "projects", "m81.json"),
            """{ "schemaVersion": 1, "name": "m81", "target": "NGC3031", "state": "active" }""");

        var screen = PickScreen.From(await PlanAsync());

        Assert.StartsWith("Projects first (Active with hours to do, then Planned), then the other targets, each by Score", screen.Heading);
        Assert.Equal(Enumerable.Range(1, screen.Rows.Count), screen.Rows.Select(r => r.Place));
        Assert.Equal("NGC3031", screen.Rows[0].Id);
        var others = screen.Rows.Skip(1).Select(r => r.Rank).ToList();
        Assert.Equal(others.OrderBy(r => r), others);
        // #245: the meter is the base score over its 80-point maximum; with nothing added that is Score / 8.
        Assert.All(screen.Rows, r => Assert.Null(r.ScoreExtra));
        Assert.All(screen.Rows, r => Assert.Equal(
            (int)Math.Floor(double.Parse(r.Score, System.Globalization.CultureInfo.InvariantCulture) / 8 + 1e-9), r.ScoreMeter!.Value));
    }

    [Fact]
    [Trait("Requirement", "SCORE-007")]
    public async Task A_favourite_adds_a_mark_beside_the_meter_and_leaves_the_meter_as_it_was()
    {
        var before = PickScreen.From(await PlanAsync()).Rows.Single(r => r.Id == "NGC3031");
        Planner.Data.FavouritesFile.Set(_fixture.Folder, "NGC3031", true);

        var after = PickScreen.From(await PlanAsync()).Rows.Single(r => r.Id == "NGC3031");

        Assert.Equal(before.ScoreMeter, after.ScoreMeter with { Detail = before.ScoreMeter!.Detail });
        Assert.Equal("+0.6", after.ScoreExtra);
        Assert.Contains("score", after.Spoken);
        Assert.Contains("+0.6", after.Spoken);
    }

    [Fact]
    [Trait("Requirement", "FRAME-002")]
    public async Task A_mosaic_sized_target_shows_its_panel_count_on_the_row_and_a_single_frame_target_none()
    {
        // #248: the framing part stays 0.85 for any mosaic; the row says how many panels it takes.
        var result = await PlanAsync(rig: "main");
        var rows = PickScreen.From(result).Rows;

        var m31 = rows.Single(r => r.Id == "NGC0224");                        // "mosaic available" on the main rig
        var mosaic = Planner.Engine.Mosaic.For(result.Rig!, result.Plan.Picks.Single(p => p.Target.Id == "NGC0224").Target, result.Limits)!;
        Assert.Equal($"{mosaic.Columns}×{mosaic.Rows}", m31.Panels);
        Assert.True(mosaic.Panels.Count > 1);
        Assert.Contains($"mosaic {m31.Panels}", m31.Spoken);
        Assert.Null(PickScreen.From(await PlanAsync()).Rows.Single(r => r.Id == "NGC0224").Panels);   // no Rig, no framing
    }

    [Fact]
    [Trait("Requirement", "FRAME-002")]
    public async Task A_project_saved_as_a_single_frame_shows_no_panel_count_on_its_row()
    {
        // #293: the row follows the owner's framing; the Framing tab keeps the mosaic suggestion.
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "projects"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "projects", "m31.json"),
            """{ "schemaVersion": 1, "name": "m31", "target": "NGC0224", "state": "active", "framing": "single" }""");

        var result = await PlanAsync(rig: "main");

        Assert.Null(PickScreen.From(result).Rows.Single(r => r.Id == "NGC0224").Panels);
        Assert.Contains("a mosaic is suggested", FrameVisual.For(result, result.Plan.Picks.Single(p => p.Target.Id == "NGC0224"))!.ModeText);
    }

    [Fact]
    [Trait("Requirement", "SCORE-003")]
    public async Task A_project_and_its_boost_show_in_the_detail()
    {
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "projects"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "projects", "m81.json"),
            """{ "schemaVersion": 1, "name": "m81", "target": "NGC3031", "state": "active", "goals": [ { "filter": "L-Pro", "hours": 10 } ], "progress": [ { "filter": "L-Pro", "hours": 4 } ] }""");

        var row = PickScreen.From(await PlanAsync()).Rows.Single(r => r.Id == "NGC3031");

        Assert.Equal(1, row.Rank);                         // 85 + 9 beats M31's 85
        Assert.Equal("79.9", row.Score);                // 80 x 0.923 (7.4 h) + 10 x 0.6
        Assert.Contains("Project: active, 60% of the hours still needed, +0.6 to the score", row.Detail);
    }

    // ---- wording ------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "UI-006")]
    public async Task The_wording_is_plain_and_technical_with_no_persona()
    {
        var result = await PlanAsync(rig: "main");
        var text = JsonSerializer.Serialize(new object[] { ConditionsScreen.From(result), PickScreen.From(result) }).ToLowerInvariant();

        foreach (var banned in new[] { "coach", "assistant", "hello", "hey ", "great ", "awesome", "sorry", "please", "let's", "!", "you " })
            Assert.DoesNotContain(banned, text);
    }
}

