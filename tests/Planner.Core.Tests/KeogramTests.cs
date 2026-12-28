using Planner.Core;
using Planner.Engine;
using Planner.Weather;

namespace Planner.Core.Tests;

public sealed class KeogramTests : IDisposable
{
    private readonly TestData _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private sealed class Fixed(WeatherResult result) : IWeatherSource
    {
        public Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    private async Task<PlanResult> PlanAsync(WeatherResult? forecast = null, DateOnly? date = null)
    {
        var request = new PlanRequest(
            _fixture.Folder, "home", TestData.Now, date ?? new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue(),
            UseWeather: forecast is not null);
        return await new PlanService(forecast is null ? null : new Fixed(forecast)).RunAsync(request);
    }

    // The axis is the night with an hour either side (#131): Astropy golden nautical dusk 17:09:50Z less an hour, to nautical dawn
    // 04:24:33Z plus an hour; the night is the nautical dark since #243 (Prague is UTC+2 on the 21st).
    private static readonly DateTime Start = new(2026, 10, 21, 16, 9, 50, DateTimeKind.Utc);
    private static readonly DateTime End = new(2026, 10, 22, 5, 24, 33, DateTimeKind.Utc);

    private static double At(DateTime utc) => Math.Clamp((utc - Start).TotalSeconds / (End - Start).TotalSeconds, 0.0, 1.0);

    private static WeatherResult Forecast(Func<DateTime, double> cloud)
    {
        var hours = Enumerable.Range(0, 36).Select(h =>
        {
            var start = new DateTime(2026, 10, 21, 8, 0, 0, DateTimeKind.Utc).AddHours(h);
            return new HourlyConditions(start, cloud(start), 5, 60, 2);
        }).ToList();
        return new WeatherResult(new ConditionsSnapshot(hours, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc)), null, MetNorwayClient.Attribution, false);
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task Pointing_at_an_hour_says_in_words_what_every_ring_shows_there()
    {
        var result = await PlanAsync(Forecast(t => t == new DateTime(2026, 10, 21, 22, 0, 0, DateTimeKind.Utc) ? 80 : 5));
        var pick = PickScreen.From(result).Rows.First(r => r.Id == "NGC0224");
        var keogram = Keogram.For(result, pick)!;

        var midnight = keogram.InsightAt(At(new DateTime(2026, 10, 21, 22, 30, 0, DateTimeKind.Utc)));

        Assert.Equal("00:30", midnight.Time);                                         // Prague is UTC+2 on the 21st
        Assert.Contains("Cloud 80%", midnight.Lines);
        Assert.Contains(midnight.Lines, l => l.StartsWith("Moon "));
        Assert.Contains(midnight.Lines, l => l.StartsWith(pick.Id + " "));

        var dusk = keogram.InsightAt(At(new DateTime(2026, 10, 21, 16, 30, 0, DateTimeKind.Utc)));   // 18:30, before the 19:09 dusk
        Assert.Equal("Not usable: outside the dark night", dusk.Verdict);

        var stripe = keogram.Rows.Single(r => r.Kind == KeogramRowKind.Target).Highlights[0];
        Assert.Equal("Usable", keogram.InsightAt((stripe.From + stripe.To) / 2).Verdict);           // the green stripe and the words agree
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task The_sky_ring_runs_from_an_hour_before_dusk_through_the_night_to_an_hour_after_dawn()
    {
        var keogram = Keogram.For(await PlanAsync(), null)!;

        Assert.Equal("2026-10-21 18:09 to 2026-10-22 07:24", keogram.DateLabel);    // #131: the night, not 24 hours
        Assert.Equal("Dark 19:09-06:24", keogram.DarkLabel);
        Assert.Equal(At(new DateTime(2026, 10, 21, 17, 9, 50, DateTimeKind.Utc)), keogram.DarkFrom, 0.002);
        Assert.Equal(At(new DateTime(2026, 10, 22, 4, 24, 33, DateTimeKind.Utc)), keogram.DarkTo, 0.002);
        Assert.Equal(
            new[] { "Day", "Civil twilight", "Nautical twilight", "Astronomical twilight", "Astronomical twilight", "Nautical twilight", "Civil twilight", "Day" },
            keogram.Sky.Select(b => b.Name));
        // Astropy golden times (UTC): sunset 15:59:14, astronomical dusk 17:47:13, astronomical dawn 03:47:05, sunrise 05:35:23.
        Assert.Equal(0.0, keogram.Sky[0].From, 6);
        Assert.Equal(0.0, keogram.Sky[0].To, 6);                                         // daylight (sunset 15:59:14) is before the axis
        Assert.Equal(At(new DateTime(2026, 10, 21, 17, 47, 13, DateTimeKind.Utc)), keogram.Sky[3].To, 0.002);
        Assert.Equal(At(new DateTime(2026, 10, 22, 3, 47, 5, DateTimeKind.Utc)), keogram.Sky[4].From, 0.002);
        Assert.Equal(1.0, keogram.Sky[7].From, 6);                                       // and after it (sunrise 05:35:23)
        Assert.Equal(1.0, keogram.Sky[7].To, 6);
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task The_moon_row_covers_the_whole_day_and_is_up_between_moonrise_and_moonset()
    {
        var moon = Keogram.For(await PlanAsync(), null)!.Rows.Single(r => r.Kind == KeogramRowKind.Moon);

        Assert.Equal("Moon 80% lit", moon.Label);
        Assert.Equal(0.0, moon.Cells.First().From, 6);
        Assert.Equal(1.0, moon.Cells.Last().To, 6);
        double ValueAt(DateTime utc) => moon.Cells.Single(c => c.From <= At(utc) && c.To > At(utc)).Value;

        Assert.True(ValueAt(new DateTime(2026, 10, 21, 18, 0, 0, DateTimeKind.Utc)) > 0);    // 20:00 local, Moon up
        Assert.Equal(0, ValueAt(new DateTime(2026, 10, 22, 1, 0, 0, DateTimeKind.Utc)));     // 03:00 local, after moonset at 02:50
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task The_moon_ring_has_four_stages_below_behind_the_local_horizon_up_and_blocking_the_target()
    {
        // A flat 20 degree horizon, so the setting Moon (02:50 local) spends its last stretch behind it.
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "horizons"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "horizons", "home.json"), """
            { "schemaVersion": 1, "horizons": [ { "effectiveFrom": "2020-01-01",
              "points": [ { "azimuth": 0, "altitude": 20 }, { "azimuth": 120, "altitude": 20 }, { "azimuth": 240, "altitude": 20 } ] } ] }
            """);
        // 2026-10-28: the waning 89% Moon rises in the evening and blocks M31 for a while (Astropy golden, #250).
        var result = await PlanAsync(date: new DateOnly(2026, 10, 28));
        var pick = PickScreen.From(result).Rows.First(r => r.Id == "NGC0224");
        var moon = Keogram.For(result, pick)!.Rows.Single(r => r.Kind == KeogramRowKind.Moon);

        foreach (var (cell, limit) in moon.Cells.Zip(moon.Limit))
        {
            var stage = cell.MoonStage;
            if (cell.Value <= 0)
                Assert.Equal(KeogramMoonStage.Below, stage);
            else if (stage != KeogramMoonStage.Blocks)                  // a ten-minute cell where the Moon clears the horizon may block
                Assert.Equal(cell.Value <= limit.Value ? KeogramMoonStage.Hidden : KeogramMoonStage.Up, stage);
            Assert.Equal(stage switch { KeogramMoonStage.Below => SignalLevel.Green, KeogramMoonStage.Blocks => SignalLevel.Red, _ => SignalLevel.Yellow }, cell.Level);
        }

        Assert.Equal(new[] { KeogramMoonStage.Below, KeogramMoonStage.Hidden, KeogramMoonStage.Up, KeogramMoonStage.Blocks },
            moon.Cells.Select(c => c.MoonStage!.Value).Distinct().Order());
        Assert.Contains(moon.Cells, c => c.Text.EndsWith("behind the local horizon"));
        Assert.Contains(moon.Cells, c => c.Text.EndsWith("blocks NGC0224 (broadband)"));

        // Without a target nothing is blocked.
        Assert.DoesNotContain(Keogram.For(result, null)!.Rows.Single(r => r.Kind == KeogramRowKind.Moon).Cells, c => c.MoonStage == KeogramMoonStage.Blocks);
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task The_moon_row_carries_the_horizon_in_the_moons_direction_cell_for_cell()
    {
        var result = await PlanAsync();
        var moon = Keogram.For(result, null)!.Rows.Single(r => r.Kind == KeogramRowKind.Moon);
        var track = result.Plan.Night.MoonTrack!;

        // The dial cuts the Moon's path where it is behind the local horizon; the engine's horizon (golden-checked against Astropy in
        // MoonTrackTests) is averaged over each cell as the altitude is.
        Assert.Equal(moon.Cells.Count, moon.Limit.Count);
        Assert.All(moon.Cells.Zip(moon.Limit), p => Assert.Equal((p.First.From, p.First.To), (p.Second.From, p.Second.To)));
        var expected = track.HorizonDeg!.Zip(track.HorizonDeg!.Skip(1), (a, b) => Math.Clamp((a + b) / 2 / 90.0, 0, 1));
        Assert.Equal(expected.Select(v => Math.Round(v, 6)), moon.Limit.Select(l => Math.Round(l.Value, 6)));
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task Every_whole_local_hour_of_the_night_window_is_a_tick()
    {
        var ticks = Keogram.For(await PlanAsync(), null)!.Ticks;

        Assert.Equal(13, ticks.Count);                                                   // 19:00 to 07:00 local (axis 18:09 to 07:24)
        Assert.Equal("19:00", ticks[0].Text);
        Assert.Equal("07:00", ticks[^1].Text);
        Assert.Equal(At(new DateTime(2026, 10, 21, 22, 0, 0, DateTimeKind.Utc)), ticks.Single(t => t.Text == "00:00").At, 0.002);
    }

    [Fact]
    [Trait("Requirement", "COND-003")]
    public async Task Without_a_forecast_the_cloud_row_says_so_and_has_no_cells()
    {
        var cloud = Keogram.For(await PlanAsync(), null)!.Rows.Single(r => r.Kind == KeogramRowKind.Cloud);

        Assert.Empty(cloud.Cells);
        Assert.Equal("No forecast (tick Use MET Norway forecast)", cloud.Note);
    }

    [Fact]
    [Trait("Requirement", "COND-003")]
    public async Task With_a_forecast_each_hour_is_a_cell_whose_value_is_the_cloud_cover()
    {
        // Clear until 21:00Z, then overcast from 22:00Z.
        var result = await PlanAsync(Forecast(t => t < new DateTime(2026, 10, 21, 22, 0, 0, DateTimeKind.Utc) ? 10 : 90));
        var cloud = Keogram.For(result, null)!.Rows.Single(r => r.Kind == KeogramRowKind.Cloud);

        Assert.Null(cloud.Note);
        double ValueAt(DateTime utc) => cloud.Cells.Single(c => c.From <= At(utc) && c.To > At(utc)).Value;
        Assert.Equal(0.10, ValueAt(new DateTime(2026, 10, 21, 20, 30, 0, DateTimeKind.Utc)), 6);
        Assert.Equal(0.90, ValueAt(new DateTime(2026, 10, 22, 1, 30, 0, DateTimeKind.Utc)), 6);
        Assert.Equal("Cloud 10%", cloud.Cells.First().Text);
        Assert.Equal(0.0, cloud.Cells.First().From, 6);      // the forecast starts before noon and is clipped to the axis
        Assert.Equal(1.0, cloud.Cells.Last().To, 6);
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task A_picked_target_adds_a_row_with_its_altitude_and_its_usable_windows_on_the_24_hour_axis()
    {
        var result = await PlanAsync();
        var row = PickScreen.From(result).Rows[0];

        var keogram = Keogram.For(result, row)!;

        var target = keogram.Rows.Single(r => r.Kind == KeogramRowKind.Target);
        Assert.Equal("NGC0224 M31 Andromeda Galaxy", target.Label);
        var only = Assert.Single(target.Highlights);   // the Usable window of TimelineTests: 19:47-05:47 local, the Moon never blocks it
        Assert.Equal(At(new DateTime(2026, 10, 21, 17, 47, 13, DateTimeKind.Utc)), only.From, 0.002);
        Assert.Equal(At(new DateTime(2026, 10, 22, 3, 47, 5, DateTimeKind.Utc)), only.To, 0.002);
        Assert.Contains(target.Cells, c => c.Value > 0.8);   // M31 passes high over Prague in the evening
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task Without_a_pick_there_is_no_target_row()
    {
        Assert.DoesNotContain(Keogram.For(await PlanAsync(), null)!.Rows, r => r.Kind == KeogramRowKind.Target);
    }

    private static WeatherResult Weather(Func<DateTime, HourlyConditions, HourlyConditions> change)
    {
        var hours = Enumerable.Range(0, 36).Select(h =>
        {
            var start = new DateTime(2026, 10, 21, 8, 0, 0, DateTimeKind.Utc).AddHours(h);
            return change(start, new HourlyConditions(start, 5, 5, 60, 2));
        }).ToList();
        return new WeatherResult(new ConditionsSnapshot(hours, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc)), null, MetNorwayClient.Attribution, false);
    }

    [Fact]
    [Trait("Requirement", "COND-003")]
    public async Task Rain_is_laid_over_the_cloud_row_as_cells_strongest_for_the_heaviest_rain()
    {
        var result = await PlanAsync(Weather((t, h) =>
            t == new DateTime(2026, 10, 21, 20, 0, 0, DateTimeKind.Utc) ? h with { PrecipitationMm = 0.5 }
            : t == new DateTime(2026, 10, 21, 21, 0, 0, DateTimeKind.Utc) ? h with { PrecipitationMm = 3.0 }
            : t == new DateTime(2026, 10, 21, 22, 0, 0, DateTimeKind.Utc) ? h with { PrecipitationMm = 0.1 } : h));

        var rain = Keogram.For(result, null)!.Rows.Single(r => r.Kind == KeogramRowKind.Cloud).Rain;

        Assert.Equal(2, rain.Count);       // 0.1 mm is below the 0.2 mm that counts
        Assert.Equal(0.25, rain[0].Value, 6);
        Assert.Equal("Rain 0.5 mm an hour", rain[0].Text);
        Assert.Equal(1.0, rain[1].Value, 6);   // 2 mm an hour or more is the strongest
        Assert.Equal(At(new DateTime(2026, 10, 21, 20, 0, 0, DateTimeKind.Utc)), rain[0].From, 0.002);
        Assert.Equal(At(new DateTime(2026, 10, 21, 21, 0, 0, DateTimeKind.Utc)), rain[0].To, 0.002);
    }

    [Fact]
    [Trait("Requirement", "COND-005")]
    public async Task Gust_and_dew_hours_are_alerts_on_the_rim_and_neighbouring_hours_join_up()
    {
        var result = await PlanAsync(Weather((t, h) =>
        {
            var hour = t.Hour + (t.Day - 21) * 24;
            return hour is 22 or 23 ? h with { GustMs = 14 }
                : hour is 26 ? h with { DewPointC = 4 } : h;     // 5 C air, 4 C dew point: within 2 C
        }));

        var alerts = Keogram.For(result, null)!.Alerts;

        var gust = Assert.Single(alerts, a => a.Kind == "Gust");
        Assert.Equal("Gusts 14.0 m/s", gust.Text);
        Assert.Equal(At(new DateTime(2026, 10, 21, 22, 0, 0, DateTimeKind.Utc)), gust.From, 0.002);
        Assert.Equal(At(new DateTime(2026, 10, 22, 0, 0, 0, DateTimeKind.Utc)), gust.To, 0.002);     // 22:00Z and 23:00Z, joined
        var dew = Assert.Single(alerts, a => a.Kind == "Dew");
        Assert.Equal("Dew risk", dew.Text);
        Assert.Equal(At(new DateTime(2026, 10, 22, 2, 0, 0, DateTimeKind.Utc)), dew.From, 0.002);
    }

    [Fact]
    [Trait("Requirement", "COND-003")]
    public async Task Without_a_forecast_there_is_no_rain_and_no_alert()
    {
        var keogram = Keogram.For(await PlanAsync(), null)!;

        Assert.Empty(keogram.Alerts);
        Assert.Empty(keogram.Rows.Single(r => r.Kind == KeogramRowKind.Cloud).Rain);
    }
    private sealed class FixedSeeing(SeeingResult result) : ISeeingSource
    {
        public Task<SeeingResult> GetAsync(Site site, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    private async Task<PlanResult> PlanWithSeeingAsync(SeeingResult? seeing)
    {
        var request = new PlanRequest(
            _fixture.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue(), UseSeeing: seeing is not null);
        return await new PlanService(seeing: seeing is null ? null : new FixedSeeing(seeing)).RunAsync(request);
    }

    private static SeeingResult SeeingBlocks(params (int Seeing, int Transparency)[] levels)
    {
        // Three-hour blocks from 18:00Z on the 21st.
        var points = levels.Select((l, i) => new SeeingPoint(
            new DateTime(2026, 10, 21, 18, 0, 0, DateTimeKind.Utc).AddHours(3 * i),
            new DateTime(2026, 10, 21, 21, 0, 0, DateTimeKind.Utc).AddHours(3 * i), l.Seeing, l.Transparency)).ToList();
        return new SeeingResult(new SeeingSnapshot(points, new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc)), null, SevenTimerClient.Attribution, false);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task The_seeing_row_follows_the_cloud_row_and_is_fullest_where_the_air_is_steadiest()
    {
        var keogram = Keogram.For(await PlanWithSeeingAsync(SeeingBlocks((1, 2), (8, 5), (4, 4))), null)!;

        // From the observer outward (#173): cloud, seeing, then the Moon.
        Assert.Equal(new[] { KeogramRowKind.Cloud, KeogramRowKind.Seeing, KeogramRowKind.Moon }, keogram.Rows.Select(r => r.Kind));
        var seeing = keogram.Rows[1];
        Assert.Equal("Seeing", seeing.Label);
        Assert.Null(seeing.Note);
        Assert.Equal(3, seeing.Cells.Count);
        Assert.Equal(1.0, seeing.Cells[0].Value, 6);              // level 1 is the best
        Assert.Equal(0.0, seeing.Cells[1].Value, 6);              // level 8 is the worst
        Assert.Equal(4.0 / 7.0, seeing.Cells[2].Value, 6);        // (8 - 4) / 7
        // #169: level and fill are the Seeing signal's arcsecond score (#102): 10, 0 and 9 (1.125 arcsec).
        Assert.Equal(new SignalLevel?[] { SignalLevel.Green, SignalLevel.Red, SignalLevel.Green }, seeing.Cells.Select(c => c.Level));
        Assert.Equal(new[] { 1.0, 0.0, 0.9 }, seeing.Cells.Select(c => c.Fill));
        Assert.Equal("Seeing under 0.5 arcsec (level 1 of 8), transparency level 2 of 8", seeing.Cells[0].Text);
        Assert.Equal(At(new DateTime(2026, 10, 21, 18, 0, 0, DateTimeKind.Utc)), seeing.Cells[0].From, 0.002);
        Assert.Equal(At(new DateTime(2026, 10, 21, 21, 0, 0, DateTimeKind.Utc)), seeing.Cells[0].To, 0.002);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task Seeing_that_was_not_asked_for_has_no_row_and_seeing_that_failed_says_why()
    {
        Assert.DoesNotContain(Keogram.For(await PlanAsync(), null)!.Rows, r => r.Kind == KeogramRowKind.Seeing);

        var failed = new SeeingResult(null, "network error: no route", SevenTimerClient.Attribution, false);
        var row = Keogram.For(await PlanWithSeeingAsync(failed), null)!.Rows.Single(r => r.Kind == KeogramRowKind.Seeing);
        Assert.Empty(row.Cells);
        Assert.Equal("Seeing not available: network error: no route", row.Note);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task Seeing_blocks_outside_the_24_hours_are_clipped_and_do_not_change_the_rating()
    {
        var result = await PlanWithSeeingAsync(SeeingBlocks((2, 2), (2, 2), (2, 2), (2, 2), (2, 2), (2, 2), (2, 2), (2, 2), (2, 2), (2, 2)));

        var seeing = Keogram.For(result, null)!.Rows.Single(r => r.Kind == KeogramRowKind.Seeing);
        Assert.Equal(1.0, seeing.Cells.Last().To, 6);
        Assert.InRange(seeing.Cells.First().From, 0.0, 1.0);
        Assert.All(seeing.Cells, c => Assert.InRange(c.To - c.From, 0.0, 1.0));
        Assert.Null(result.Plan.Conditions.Verdict);       // seeing alone is not a forecast of the weather
        }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task Cloud_and_moon_cells_carry_a_level_and_a_fill_where_more_is_better()
    {
        // Clear until 21:00Z, then 50% (fair: up to twice the 30% clear limit), then overcast from 23:00Z.
        var result = await PlanAsync(Forecast(t => t < new DateTime(2026, 10, 21, 22, 0, 0, DateTimeKind.Utc) ? 10
            : t < new DateTime(2026, 10, 21, 23, 0, 0, DateTimeKind.Utc) ? 50 : 90));
        var keogram = Keogram.For(result, null)!;

        KeogramCell CellAt(KeogramRowKind kind, DateTime utc) => keogram.Rows.Single(r => r.Kind == kind).Cells.Single(c => c.From <= At(utc) && c.To > At(utc));
        var clear = CellAt(KeogramRowKind.Cloud, new DateTime(2026, 10, 21, 20, 30, 0, DateTimeKind.Utc));
        Assert.Equal(SignalLevel.Green, clear.Level);
        Assert.Equal(0.9, clear.Fill, 6);
        Assert.Equal(SignalLevel.Yellow, CellAt(KeogramRowKind.Cloud, new DateTime(2026, 10, 21, 22, 30, 0, DateTimeKind.Utc)).Level);
        Assert.Equal(SignalLevel.Red, CellAt(KeogramRowKind.Cloud, new DateTime(2026, 10, 22, 1, 30, 0, DateTimeKind.Utc)).Level);

        var up = CellAt(KeogramRowKind.Moon, new DateTime(2026, 10, 21, 18, 0, 0, DateTimeKind.Utc));       // 20:00 local, Moon up
        Assert.Equal(SignalLevel.Yellow, up.Level);                                                       // no target, so nothing it blocks
        Assert.Equal(1.0 - up.Value, up.Fill, 6);
        var down = CellAt(KeogramRowKind.Moon, new DateTime(2026, 10, 22, 1, 0, 0, DateTimeKind.Utc));     // 03:00 local, after moonset
        Assert.Equal(SignalLevel.Green, down.Level);
        Assert.Equal(1.0, down.Fill, 6);
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task The_moon_is_poor_where_it_blocks_the_picked_target_and_the_target_is_levelled_as_its_strip()
    {
        var result = await PlanAsync(date: new DateOnly(2026, 10, 28));     // the Moon blocks M31 in the evening (#250)
        var blocked = PickScreen.From(result).Rows.First(r => r.Timeline!.Bands.Any(b => b.Kind == BandKind.MoonBlocked));
        var keogram = Keogram.For(result, blocked)!;

        Assert.Contains(keogram.Rows.Single(r => r.Kind == KeogramRowKind.Moon).Cells, c => c.Level == SignalLevel.Red);
        var target = keogram.Rows.Single(r => r.Kind == KeogramRowKind.Target);
        foreach (var window in target.Highlights)
            Assert.All(target.Cells.Where(c => (c.From + c.To) / 2 > window.From + 0.01 && (c.From + c.To) / 2 < window.To - 0.01),
                c => Assert.Equal(SignalLevel.Green, c.Level));
        Assert.All(target.Cells.Where(c => c.Value <= 0), c => Assert.Equal(SignalLevel.Red, c.Level));
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task The_go_windows_are_the_targets_usable_windows_which_leave_out_the_cloudy_hours()
    {
        // Overcast 22:00Z to 23:00Z (00:00 to 01:00 local), inside M31's Usable window (19:47-05:47 without a forecast).
        var result = await PlanAsync(Forecast(t => t == new DateTime(2026, 10, 21, 22, 0, 0, DateTimeKind.Utc) ? 90 : 5));
        var pick = PickScreen.From(result).Rows.First(r => r.Id == "NGC0224");
        var keogram = Keogram.For(result, pick)!;

        Assert.Equal(keogram.Rows.Single(r => r.Kind == KeogramRowKind.Target).Highlights, keogram.Go);
        var cloudy = At(new DateTime(2026, 10, 21, 22, 30, 0, DateTimeKind.Utc));
        Assert.DoesNotContain(keogram.Go, w => w.From < cloudy && w.To > cloudy);
        Assert.Equal("19:47 – 00:00", keogram.Summary!.Windows[0]);
        Assert.Equal("Go", keogram.Summary.Word);                                     // the engine's call for the night
        Assert.EndsWith(" h usable", keogram.Summary.Detail);
        Assert.Equal(SignalLevel.Green, keogram.Summary.Level);
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task Without_a_target_the_go_windows_are_the_clear_dark_hours_or_the_dark_without_a_forecast()
    {
        var keogram = Keogram.For(await PlanAsync(Forecast(t => t == new DateTime(2026, 10, 21, 22, 0, 0, DateTimeKind.Utc) ? 90 : 5)), null)!;
        Assert.Equal(2, keogram.Go.Count);
        Assert.Equal(keogram.DarkFrom, keogram.Go[0].From, 6);
        Assert.Equal(At(new DateTime(2026, 10, 21, 22, 0, 0, DateTimeKind.Utc)), keogram.Go[0].To, 0.002);
        Assert.Equal(At(new DateTime(2026, 10, 21, 23, 0, 0, DateTimeKind.Utc)), keogram.Go[1].From, 0.002);
        Assert.Equal(keogram.DarkTo, keogram.Go[1].To, 6);
        Assert.Equal(new[] { "19:09 – 00:00", "01:00 – 06:24" }, keogram.Summary!.Windows);     // the nautical night, #243

        var none = Keogram.For(await PlanAsync(), null)!;
        Assert.Equal(new[] { new KeogramSpan(none.DarkFrom, none.DarkTo) }, none.Go);
        Assert.Equal(new[] { "19:09 – 06:24" }, none.Summary!.Windows);
        Assert.Equal("Dark", none.Summary.Word);                                       // no forecast: no Go or No-go
        Assert.Equal("11.2 h dark", none.Summary.Detail);

        Assert.Null(keogram.NowLine(new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc)));                       // before the dial
        Assert.Equal("now: wait, go at 19:09", keogram.NowLine(new DateTime(2026, 10, 21, 17, 0, 0, DateTimeKind.Utc)));
        Assert.Equal("now: go until 00:00", keogram.NowLine(new DateTime(2026, 10, 21, 20, 0, 0, DateTimeKind.Utc)));
        Assert.Equal("now: wait, go at 01:00", keogram.NowLine(new DateTime(2026, 10, 21, 22, 30, 0, DateTimeKind.Utc)));
        Assert.Equal("now: no window left", keogram.NowLine(new DateTime(2026, 10, 22, 4, 30, 0, DateTimeKind.Utc)));   // after 06:24 local
        Assert.Null(none.Summary.Level);
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task The_dial_names_the_same_minutes_as_the_targets_timeline()
    {
        // #179: the dial rounded to the nearest minute while the cards and Pick drop the seconds, so 18:31:40 read 18:32 on one and 18:31 on the other.
        var result = await PlanAsync();
        foreach (var pick in PickScreen.From(result).Rows.Where(r => r.Timeline is not null).Take(5))
        {
            var keogram = Keogram.For(result, pick)!;
            var caption = pick.Timeline!.Caption.Split("Usable ")[1].Split(". ")[0].TrimEnd('.');
            if (caption == "none")
                continue;
            Assert.Equal(caption.Split(", ").Take(2).Select(r => r.Replace("-", " – ")), keogram.Summary!.Windows.Take(2));
        }
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task Hours_of_the_night_a_forecast_does_not_cover_are_no_go_and_read_as_no_forecast()
    {
        // #178: a forecast fetched in the night starts at 23:00Z (01:00 local), so the evening is unknown, not clear.
        var full = Forecast(_ => 5);
        var late = full with { Snapshot = new ConditionsSnapshot(full.Snapshot!.Hours.Where(h => h.HourStartUtc >= new DateTime(2026, 10, 21, 23, 0, 0, DateTimeKind.Utc)).ToList(), full.Snapshot.IssuedAtUtc) };
        var result = await PlanAsync(late);
        var firstHour = At(new DateTime(2026, 10, 21, 23, 0, 0, DateTimeKind.Utc));

        var bare = Keogram.For(result, null)!;
        Assert.All(bare.Go, w => Assert.True(w.From >= firstHour - 0.002));

        var pick = PickScreen.From(result).Rows.First();
        var keogram = Keogram.For(result, pick)!;
        Assert.All(keogram.Go, w => Assert.True(w.From >= firstHour - 0.002));

        var evening = keogram.InsightAt(At(new DateTime(2026, 10, 21, 20, 0, 0, DateTimeKind.Utc)));      // 22:00 local, dark, no forecast
        Assert.Equal("no forecast", evening.Rows.Single(r => r.Name == "Cloud").Value);
        Assert.Equal(new KeogramReadoutRow("Go window", "no", SignalLevel.Red), evening.Rows[^1]);
        Assert.Equal(new KeogramReadoutRow("Warnings", "no forecast", null), evening.Rows[0]);          // nothing known: the grey mark
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task The_readout_lists_every_ring_from_the_observer_outward_with_its_value_and_level()
    {
        var result = await PlanAsync(Forecast(t => t == new DateTime(2026, 10, 21, 22, 0, 0, DateTimeKind.Utc) ? 80 : 5));
        var pick = PickScreen.From(result).Rows.First(r => r.Id == "NGC0224");
        var keogram = Keogram.For(result, pick)!;

        var cloudy = keogram.InsightAt(At(new DateTime(2026, 10, 21, 22, 30, 0, DateTimeKind.Utc)));      // 00:30 local, overcast
        Assert.Equal(new[] { "Warnings", "Cloud", "Moon", "Target", "Go window" }, cloudy.Rows.Select(r => r.Name));
        Assert.Equal(new KeogramReadoutRow("Cloud", "80%", SignalLevel.Red), cloudy.Rows[1]);
        Assert.Equal("Not usable: the forecast hour is not clear", cloudy.Verdict);                     // cloud named, not "too short"
        var line = keogram.Rows.Single(r => r.Kind == KeogramRowKind.Target);
        Assert.Contains(line.Cells, c => c.Cause == AvailabilityCause.Cloud && c.Level == SignalLevel.Red);
        Assert.All(line.Cells, c => Assert.Equal(c.Cause == AvailabilityCause.Usable ? SignalLevel.Green : SignalLevel.Red, c.Level));   // no yellow
        Assert.Equal(new KeogramReadoutRow("Go window", "no", SignalLevel.Red), cloudy.Rows[^1]);
        Assert.Equal(new KeogramReadoutRow("Warnings", "none", SignalLevel.Green), cloudy.Rows[0]);    // forecast and no risk: green

        var clear = keogram.InsightAt(At(new DateTime(2026, 10, 21, 19, 0, 0, DateTimeKind.Utc)));        // 21:00 local
        Assert.EndsWith(" degrees up, usable", clear.Rows.Single(r => r.Name == "Target").Value);         // no catalogue id in front
        Assert.Equal(new KeogramReadoutRow("Go window", "yes, until 00:00", SignalLevel.Green), clear.Rows[^1]);
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task The_target_row_carries_the_real_horizon_in_its_direction()
    {
        var result = await PlanAsync();
        var pick = PickScreen.From(result).Rows.First();
        var target = Keogram.For(result, pick)!.Rows.Single(r => r.Kind == KeogramRowKind.Target);

        var chart = pick.Timeline!.Chart;
        Assert.Equal(chart.Limit.Count - 1, target.Limit.Count);
        Assert.All(target.Limit, l => Assert.Equal(chart.LimitLabel, l.Text));
        Assert.Equal(chart.Limit.Max(p => p.Y) / 90.0, target.Limit.Max(l => l.Value), 1);
    }
}
