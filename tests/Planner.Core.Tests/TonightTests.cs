using Planner.Core;
using Planner.Engine;
using Planner.Weather;

namespace Planner.Core.Tests;

public sealed class TonightTests : IDisposable
{
    private readonly TestData _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private sealed class FixedWeather(WeatherResult result) : IWeatherSource
    {
        public Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    private sealed class FixedSeeing(SeeingResult result) : ISeeingSource
    {
        public Task<SeeingResult> GetAsync(Site site, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    private async Task<PlanResult> PlanAsync(Func<DateTime, HourlyConditions, HourlyConditions>? weather = null, int? seeingLevel = null, DateTime? forecastEndUtc = null,
        DateOnly? date = null)
    {
        var night = date ?? new DateOnly(2026, 10, 21);
        var day = night.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        WeatherResult? forecast = null;
        if (weather is not null)
        {
            var hours = Enumerable.Range(0, 36).Select(h =>
            {
                var start = day.AddHours(8 + h);
                return weather(start, new HourlyConditions(start, 10, 5, 60, 3));
            }).Where(h => forecastEndUtc is null || h.HourStartUtc < forecastEndUtc).ToList();
            forecast = new WeatherResult(new ConditionsSnapshot(hours, day.AddHours(13)), null, MetNorwayClient.Attribution, false);
        }

        SeeingResult? seeing = null;
        if (seeingLevel is { } level)
        {
            var points = Enumerable.Range(0, 8).Select(i => new SeeingPoint(
                new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc).AddHours(3 * i),
                new DateTime(2026, 10, 21, 15, 0, 0, DateTimeKind.Utc).AddHours(3 * i), level, level)).ToList();
            seeing = new SeeingResult(new SeeingSnapshot(points, null), null, SevenTimerClient.Attribution, false);
        }

        var request = new PlanRequest(
            _fixture.Folder, "home", TestData.Now, night, "main", _fixture.WriteCatalogue(),
            UseWeather: forecast is not null, UseSeeing: seeing is not null);
        return await new PlanService(forecast is null ? null : new FixedWeather(forecast), seeing: seeing is null ? null : new FixedSeeing(seeing)).RunAsync(request);
    }

    private static TonightTile Tile(IReadOnlyList<TonightTile> tiles, string label) => tiles.Single(t => t.Label == label);

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task The_tiles_summarise_the_dark_hours_of_the_forecast()
    {
        var result = await PlanAsync((start, hour) => start.Hour switch
        {
            22 => hour with { PrecipitationMm = 0.5 },                                // 22:00Z on the 21st is inside the night
            20 => hour with { GustMs = 14, WindSpeedMs = 6 },
            23 => hour with { DewPointC = 3.2 },                                      // 5 C air: 1.8 C to the dew point
            _ => hour,
        }, seeingLevel: 3);

        var tiles = Tonight.Tiles(result);

        Assert.Equal(new[] { "Seeing", "Cloud", "Rain", "Wind / gust", "Dew margin", "Moon" }, tiles.Select(t => t.Label));
        Assert.Equal(("0.75-1.0", "arcsec"), (Tile(tiles, "Seeing").Value, Tile(tiles, "Seeing").Unit));
        Assert.Equal(("10", "% mean"), (Tile(tiles, "Cloud").Value, Tile(tiles, "Cloud").Unit));
        Assert.Equal(("0.5", "mm"), (Tile(tiles, "Rain").Value, Tile(tiles, "Rain").Unit));
        Assert.Equal(("6 / 14", "m/s"), (Tile(tiles, "Wind / gust").Value, Tile(tiles, "Wind / gust").Unit));
        Assert.Equal(("1.8", "°C"), (Tile(tiles, "Dew margin").Value, Tile(tiles, "Dew margin").Unit));   // #91: degrees, not C
        Assert.Equal(("80", "% lit"), (Tile(tiles, "Moon").Value, Tile(tiles, "Moon").Unit));
        Assert.Equal("Waxing Gibbous", Tile(tiles, "Moon").Detail);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task Each_weather_tile_carries_a_gauge_against_the_limit_the_verdict_uses()
    {
        var result = await PlanAsync((start, hour) => start.Hour switch
        {
            20 => hour with { GustMs = 14, WindSpeedMs = 6 },                       // the gust reaches its 12 m/s warning
            23 => hour with { DewPointC = 3.2 },                                      // 1.8 C to the dew point, under the 2 C warning
            _ => hour,
        }, seeingLevel: 3);

        var tiles = Tonight.Tiles(result);

        void Gauge(string label, double fill, double? limit, SignalLevel? level)
        {
            var gauge = Tile(tiles, label).Gauge!;
            Assert.Equal(fill, gauge.Fill, 2);
            Assert.Equal(limit is null, gauge.Limit is null);
            if (limit is { } l)
                Assert.Equal(l, gauge.Limit!.Value, 2);
            Assert.Equal(level, gauge.Level);
        }

        Gauge("Cloud", 0.10, 0.30, SignalLevel.Green);          // 10 % against the 30 % clear limit
        Gauge("Rain", 0.0, 0.10, SignalLevel.Green);            // scale 2 mm, limit 0.2 mm
        Gauge("Wind / gust", 0.375, 0.5, SignalLevel.Yellow);   // 6 of 16 m/s, warning at 8; the 14 m/s gust is over its 12
        Gauge("Dew margin", 0.225, 0.25, SignalLevel.Yellow);   // 1.8 of 8 C, warning at 2
        Gauge("Seeing", 1.0, null, SignalLevel.Green);          // level 3 (0.75-1 arcsec) scores 10, like the Seeing signal
        Gauge("Moon", 0.8, null, null);                         // 80 % lit, no traffic light
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task The_now_mark_puts_the_forecast_hour_on_the_same_scale_as_the_night_value()
    {
        var result = await PlanAsync((start, hour) => start.Hour switch
        {
            22 => hour with { CloudCoverPercent = 60, WindSpeedMs = 4 },
            _ => hour,
        }, seeingLevel: 3);

        var tiles = Tonight.WithNow(Tonight.Tiles(result), result, new DateTime(2026, 10, 21, 22, 30, 0, DateTimeKind.Utc));

        Assert.Equal(0.60, Tile(tiles, "Cloud").Gauge!.Now!.Value, 2);          // the night's bar still reads the mean of the dark hours (14 %), not that hour
        Assert.Equal(0.144, Tile(tiles, "Cloud").Gauge!.Fill, 2);
        Assert.Equal(0.25, Tile(tiles, "Wind").Gauge!.Now!.Value, 2);    // 4 of 16 m/s
        Assert.Equal(1.0, Tile(tiles, "Seeing").Gauge!.Now!.Value, 2);
        Assert.Null(Tile(tiles, "Moon").Gauge!.Now);                            // the Moon has no hourly value

        var before = Tonight.WithNow(Tonight.Tiles(result), result, new DateTime(2026, 10, 20, 12, 0, 0, DateTimeKind.Utc));
        Assert.All(before, t => Assert.Null(t.Gauge?.Now));                    // the forecast does not reach that moment: no mark
    }

    [Fact]
    [Trait("Requirement", "COND-003")]
    public async Task Without_a_forecast_the_weather_tiles_have_no_gauge()
    {
        var tiles = Tonight.Tiles(await PlanAsync());

        Assert.All(new[] { "Cloud", "Rain", "Wind / gust", "Dew margin", "Seeing" }, label => Assert.Null(Tile(tiles, label).Gauge));
        Assert.Empty(Tonight.CloudHours(await PlanAsync()));
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task The_cloud_strip_has_one_bar_per_hour_from_sunset_to_sunrise_with_its_level()
    {
        var result = await PlanAsync((start, hour) => start == new DateTime(2026, 10, 21, 22, 0, 0, DateTimeKind.Utc) ? hour with { CloudCoverPercent = 95 }
            : start == new DateTime(2026, 10, 21, 23, 0, 0, DateTimeKind.Utc) ? hour with { CloudCoverPercent = 45 } : hour);

        var hours = Tonight.CloudHours(result);

        var midnight = hours.Single(h => h.Label == "00");                     // 22:00Z is midnight in Prague (CEST)
        Assert.Equal((95.0, SignalLevel.Red, true), (midnight.CloudPercent, midnight.Level, midnight.Dark));
        Assert.Equal(SignalLevel.Yellow, hours.Single(h => h.Label == "01").Level);
        Assert.Equal(SignalLevel.Green, hours.Single(h => h.Label == "02").Level);
        Assert.False(hours[0].Dark);                                           // the strip starts at sunset, before the dark
        Assert.Equal("17", hours[0].Label);                                    // sunset is 17:59 in Prague on the 21st
        Assert.Equal(hours.Count, hours.Select(h => h.Label).Distinct().Count());
    }

    [Theory]
    [InlineData(1, "<0.5")]
    [InlineData(8, ">2.5")]
    [InlineData(5, "1.25-1.5")]
    [Trait("Requirement", "COND-006")]
    public async Task The_seeing_tile_is_written_short_enough_for_a_tile(int level, string expected)
    {
        var tiles = Tonight.Tiles(await PlanAsync(seeingLevel: level));

        Assert.Equal(expected, Tile(tiles, "Seeing").Value);
    }

    [Fact]
    [Trait("Requirement", "COND-003")]
    public async Task Without_a_forecast_the_weather_tiles_are_dashes_that_say_why_and_the_moon_still_shows()
    {
        var tiles = Tonight.Tiles(await PlanAsync());

        foreach (var label in new[] { "Cloud", "Rain", "Wind / gust", "Dew margin" })
        {
            Assert.Equal("-", Tile(tiles, label).Value);
            Assert.Equal("no forecast", Tile(tiles, label).Detail);
        }

        Assert.Equal(("-", "seeing not asked for"), (Tile(tiles, "Seeing").Value, Tile(tiles, "Seeing").Detail));
        Assert.Equal("80", Tile(tiles, "Moon").Value);
    }

    private void WriteProject(string name, string target, string state, int goal, int done)
    {
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "projects"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "projects", name + ".json"),
            $$"""{ "schemaVersion": 1, "name": "{{name}}", "target": "{{target}}", "state": "{{state}}", "goals": [ { "filter": "L-Pro", "hours": {{goal}} } ], "progress": [ { "filter": "L-Pro", "hours": {{done}} } ] }""");
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task A_target_with_an_active_project_that_still_needs_hours_comes_before_a_higher_ranked_target()
    {
        WriteProject("m81", "NGC3031", "active", 10, 4);        // M81 ranks second on its own
        var result = await PlanAsync();

        var best = Tonight.Best(result, PickScreen.From(result));

        Assert.Equal(new[] { "NGC3031", "NGC0224" }, best.Select(b => b.Id));
        Assert.Equal("Project: 4 of 10 h done", best[0].Subtitle);
        Assert.Equal("No project", best[1].Subtitle);
    }

    [Theory]
    [InlineData("paused", 10, 4)]       // not active
    [InlineData("active", 10, 10)]      // active but every goal hour is done
    [Trait("Requirement", "COND-004")]
    public async Task A_paused_or_finished_project_does_not_move_its_target_up(string state, int goal, int done)
    {
        WriteProject("m81", "NGC3031", state, goal, done);
        var result = await PlanAsync();

        var best = Tonight.Best(result, PickScreen.From(result));

        Assert.Equal(new[] { "NGC0224", "NGC3031" }, best.Select(b => b.Id));       // the order by Score
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task Best_marks_the_targets_of_active_projects_and_does_not_follow_the_selected_target()
    {
        WriteProject("m81", "NGC3031", "active", 10, 4);
        var result = await PlanAsync();
        var picks = PickScreen.From(result);

        Assert.Equal(new[] { "NGC3031" }, Tonight.Best(result, picks, count: 1).Select(b => b.Id));   // the active one leads
        Assert.True(Tonight.Best(result, picks, count: 1)[0].ActiveProject);

    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task An_overcast_night_has_no_best_picks_and_names_the_next_good_night()
    {
        // Overcast all of the 21st's night, clear from noon on the 22nd (three days of forecast).
        var hours = Enumerable.Range(0, 72).Select(h =>
        {
            var start = new DateTime(2026, 10, 21, 8, 0, 0, DateTimeKind.Utc).AddHours(h);
            return new HourlyConditions(start, start < new DateTime(2026, 10, 22, 10, 0, 0, DateTimeKind.Utc) ? 95 : 5, 5, 60, 3);
        }).ToList();
        var forecast = new WeatherResult(new ConditionsSnapshot(hours, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc)), null, MetNorwayClient.Attribution, false);
        var request = new PlanRequest(_fixture.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue(), UseWeather: true);
        var result = await new PlanService(new FixedWeather(forecast)).RunAsync(request);

        Assert.Empty(Tonight.Best(result, PickScreen.From(result)));                          // #77: nothing to image tonight
        Assert.Equal("Next good night: Thu 22 Oct, Go, 11.3 h clear.", Tonight.NextGoodNight(WeekScreen.From(result), new DateOnly(2026, 10, 21)));
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task Each_best_pick_says_when_it_is_usable_and_its_score_so_the_cards_differ()
    {
        var result = await PlanAsync();
        var picks = PickScreen.From(result);

        var best = Tonight.Best(result, picks);

        foreach (var pick in best)
        {
            var row = picks.Rows.Single(r => r.Id == pick.Id);
            var usable = row.Timeline!.Caption.Split("Usable ")[1].Split('.')[0];  // "19:45-02:16" in the Pick timeline's words
            Assert.Equal(usable.Replace("-", "–"), pick.Window);
            // The same 0 to 10 meter and mark as the Pick row (#78, #245), never the engine's 0 to 100.
            Assert.Equal($"{row.ScoreMeter!.Value} / 10", pick.ScoreText);
            Assert.Equal(row.ScoreMeter, pick.Score);
            Assert.Equal(row.ScoreExtra, pick.ScoreExtra);
        }
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task Active_projects_keep_the_score_order_among_themselves_and_so_do_the_rest()
    {
        WriteProject("m31", "NGC0224", "active", 10, 0);
        WriteProject("m81", "NGC3031", "active", 10, 0);
        var result = await PlanAsync();

        Assert.Equal(new[] { "NGC0224", "NGC3031" }, Tonight.Best(result, PickScreen.From(result)).Select(b => b.Id));
    }

    [Theory]
    [InlineData("m31", "NGC0224", "paused", "m81", "NGC3031", "active")]
    [Trait("Requirement", "COND-004")]
    public async Task Todays_cards_are_the_first_rows_of_Pick_in_its_order(string a, string aTarget, string aState, string b, string bTarget, string bState)
    {
        // #249: one rule for Pick and Today, so the cards are the top of Pick's list.
        WriteProject(a, aTarget, aState, 10, 4);
        WriteProject(b, bTarget, bState, 10, 4);
        var result = await PlanAsync();
        var picks = PickScreen.From(result);

        Assert.Equal(picks.Rows.Take(3).Select(r => r.Id), Tonight.Best(result, picks).Select(c => c.Id));
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task A_planned_project_is_listed_with_the_projects_on_Pick_but_Today_does_not_lift_it()
    {
        // #396 changes Pick's list only: a Planned project sits in the Projects group, while Today keeps the #249 rule (only an Active
        // project with hours to do is lifted), so its cards are still the best by Score.
        WriteProject("m31", "NGC0224", "complete", 10, 4);
        WriteProject("m81", "NGC3031", "planned", 10, 4);
        var result = await PlanAsync();
        var picks = PickScreen.From(result);

        Assert.Equal("NGC3031", picks.Rows[0].Id);
        Assert.Equal("NGC0224", Tonight.Best(result, picks)[0].Id);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task The_best_picks_are_the_top_three_with_their_project_and_hours()
    {
        var result = await PlanAsync();
        var picks = PickScreen.From(result);

        var best = Tonight.Best(result, picks);

        Assert.Equal(picks.Rows.Take(3).Select(r => r.Id), best.Select(b => b.Id));
        Assert.Equal("NGC0224 M31 Andromeda Galaxy", best[0].Title);
        Assert.Equal("10.0 h", best[0].Hours);
        Assert.Equal("BB", best[0].Mode);
        Assert.Equal("No project", best[0].Subtitle);
    }

    [Fact]
    [Trait("Requirement", "PICK-002")]
    public async Task The_moon_cuts_m31_on_a_waning_night_and_the_strip_says_so()
    {
        // Astropy golden, prague 2026-10-28: the 89% Moon is within the night's 50° avoidance of M31 from astronomical dusk (17:35Z)
        // to 19:35Z (#250); M31's broadband window runs from there to 03:20Z. The chart axis runs from sunset 15:46:05Z to sunrise
        // 05:46:55Z.
        var sunset = new DateTime(2026, 10, 28, 15, 46, 5, DateTimeKind.Utc);
        var sunrise = new DateTime(2026, 10, 29, 5, 46, 55, DateTimeKind.Utc);
        double Axis(DateTime utc) => (utc - sunset).TotalSeconds / (sunrise - sunset).TotalSeconds;

        var plain = PickScreen.From(await PlanAsync(date: new DateOnly(2026, 10, 28))).Rows.First(r => r.Id == "NGC0224");
        var strip = Tonight.Availability(plain)!;
        AvailabilityCell At(DateTime utc) => strip.Cells.Single(c => c.From <= Axis(utc) && c.To > Axis(utc));

        var blocked = At(new DateTime(2026, 10, 28, 18, 30, 0, DateTimeKind.Utc));
        Assert.Equal((AvailabilityCause.Moon, SignalLevel.Yellow), (blocked.Cause, blocked.Level));
        Assert.Equal("the Moon blocks broadband", blocked.CauseText(strip.LimitLabel));
        Assert.Equal(AvailabilityCause.Usable, At(new DateTime(2026, 10, 28, 21, 0, 0, DateTimeKind.Utc)).Cause);

        // An overcast 18Z: the hour the Moon blocks is the Moon's, not cloud; the Moon comes first.
        var cloudy = await PlanAsync((start, hour) => start.Hour == 18 ? hour with { CloudCoverPercent = 95 } : hour, date: new DateOnly(2026, 10, 28));
        var cut = PickScreen.From(cloudy).Rows.First(r => r.Id == "NGC0224").Strip!;
        Assert.Equal(AvailabilityCause.Moon, cut.Cells.Single(c => c.From <= Axis(new DateTime(2026, 10, 28, 18, 50, 0, DateTimeKind.Utc))
            && c.To > Axis(new DateTime(2026, 10, 28, 18, 50, 0, DateTimeKind.Utc))).Cause);
    }

    // Axis of the pick chart: sunset 15:59:14Z to sunrise 05:35:23Z.
    private static double AtSunsetAxis(DateTime utc) =>
        (utc - new DateTime(2026, 10, 21, 15, 59, 14, DateTimeKind.Utc)).TotalSeconds
        / (new DateTime(2026, 10, 22, 5, 35, 23, DateTimeKind.Utc) - new DateTime(2026, 10, 21, 15, 59, 14, DateTimeKind.Utc)).TotalSeconds;

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task The_three_signals_are_scored_from_the_forecast_the_seeing_and_the_picked_target()
    {
        var result = await PlanAsync((start, hour) => hour, seeingLevel: 3);      // clear (10% cloud) all night, seeing level 3
        var picked = PickScreen.From(result).Rows[0];                                // M31: 10.0 h usable

        var scores = Tonight.Scores(result, picked);

        Assert.Equal(new[] { "Weather", "Seeing", "Target" }, scores.Select(s => s.Label));
        Assert.Equal((10, SignalLevel.Green), (scores[0].Value, scores[0].Level));    // 10 h clear
        Assert.Equal((10, SignalLevel.Green), (scores[1].Value, scores[1].Level));    // level 3: 0.75-1 arcsec, better than 1 arcsec (#102)
        Assert.Equal((picked.ScoreMeter!.Value, picked.ScoreMeter.Level), (scores[2].Value, scores[2].Level));   // #276: the row's Score
        Assert.Equal("11.2 h clear", scores[0].Detail);
        Assert.Equal("NGC0224: 10.0 h usable", scores[2].Detail);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task Each_weather_warning_costs_a_point_of_the_weather_score()
    {
        var result = await PlanAsync((start, hour) => start.Hour == 20 ? hour with { GustMs = 14 } : start.Hour == 23 ? hour with { DewPointC = 4.5 } : hour);

        var weather = Tonight.Scores(result, null)[0];

        Assert.Equal(8, weather.Value);                                                  // 10 (clear all night) - gust - dew
        Assert.Equal("11.2 h clear, 2 warnings", weather.Detail);
    }

    [Fact]
    [Trait("Requirement", "COND-003")]
    public async Task A_signal_without_its_data_has_no_score_and_says_why_it_is_grey()
    {
        var scores = Tonight.Scores(await PlanAsync(), null);

        Assert.All(scores, s => Assert.Null(s.Value));
        Assert.All(scores, s => Assert.Null(s.Level));
        Assert.Equal(new[] { "no forecast", "seeing not asked for", "no target picked" }, scores.Select(s => s.Detail));
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task The_availability_strip_is_green_when_usable_yellow_when_up_but_not_usable_and_red_below_the_horizon()
    {
        var result = await PlanAsync();
        var strip = Tonight.Availability(PickScreen.From(result).Rows[0])!;

        SignalLevel LevelAt(DateTime utc) => strip.Cells.Single(c => c.From <= AtSunsetAxis(utc) && c.To > AtSunsetAxis(utc)).Level;

        Assert.Equal(SignalLevel.Yellow, LevelAt(new DateTime(2026, 10, 21, 16, 30, 0, DateTimeKind.Utc)));   // twilight: M31 is up but the night has not begun
        Assert.Equal(SignalLevel.Green, LevelAt(new DateTime(2026, 10, 21, 21, 0, 0, DateTimeKind.Utc)));     // 23:00 local, usable
        // 01:45 local: still usable, the 80% Moon stays more than the night's 43° avoidance from M31 (#250; Astropy golden window
        // 17:47Z to 03:47Z). A stretch the Moon blocks is yellow too: The_moon_cuts_m31_on_a_waning_night_and_the_strip_says_so.
        Assert.Equal(SignalLevel.Green, LevelAt(new DateTime(2026, 10, 21, 23, 45, 0, DateTimeKind.Utc)));
        Assert.Equal("Sunset 17:59", strip.StartLabel);     // #89: the bar says what it spans
        Assert.Equal("Sunrise 07:35", strip.EndLabel);
    }

    [Fact]
    [Trait("Requirement", "PICK-002")]
    public async Task Each_stretch_of_the_strip_says_what_makes_it_usable_or_not()
    {
        var result = await PlanAsync();
        var strip = Tonight.Availability(PickScreen.From(result).Rows[0])!;

        AvailabilityCell At(DateTime utc) => strip.Cells.Single(c => c.From <= AtSunsetAxis(utc) && c.To > AtSunsetAxis(utc));

        // #135: the same moments as the colours above, now with their cause.
        Assert.Equal(AvailabilityCause.Twilight, At(new DateTime(2026, 10, 21, 16, 30, 0, DateTimeKind.Utc)).Cause);
        Assert.Equal(AvailabilityCause.Usable, At(new DateTime(2026, 10, 21, 21, 0, 0, DateTimeKind.Utc)).Cause);
        Assert.Equal(AvailabilityCause.Usable, At(new DateTime(2026, 10, 21, 23, 45, 0, DateTimeKind.Utc)).Cause);   // the Moon: below
        Assert.All(strip.Cells, c => Assert.NotNull(c.CauseText(strip.LimitLabel)));
        // The colour follows the cause, so the two never disagree.
        Assert.All(strip.Cells, c => Assert.Equal(
            c.Cause switch { AvailabilityCause.Usable => SignalLevel.Green, AvailabilityCause.BelowHorizon => SignalLevel.Red, _ => SignalLevel.Yellow }, c.Level));
    }

    [Theory]
    [Trait("Requirement", "PICK-002")]
    [InlineData("30 degrees", "up, but under 30 degrees")]
    [InlineData("horizon profile, at least 20 degrees", "up, but under the horizon profile, at least 20 degrees")]
    public void Under_the_limit_names_the_limit(string limit, string expected)
    {
        Assert.Equal(expected, new AvailabilityCell(0, 0.1, SignalLevel.Yellow, AvailabilityCause.BelowLimit).CauseText(limit));
    }

    [Fact]
    [Trait("Requirement", "PICK-002")]
    public async Task A_stretch_the_forecast_rules_out_says_cloud_not_window_too_short()
    {
        // #251: 21Z is overcast, so the engine takes it out of M31's windows; the sky alone would call it a window too short.
        var result = await PlanAsync((start, hour) => start.Hour == 21 ? hour with { CloudCoverPercent = 90 } : hour);
        var row = PickScreen.From(result).Rows.First(r => r.Id == "NGC0224");
        AvailabilityCell At(DateTime utc) => row.Strip!.Cells.Single(c => c.From <= AtSunsetAxis(utc) && c.To > AtSunsetAxis(utc));

        var cloudy = At(new DateTime(2026, 10, 21, 21, 30, 0, DateTimeKind.Utc));
        Assert.Equal((AvailabilityCause.Cloud, SignalLevel.Yellow), (cloudy.Cause, cloudy.Level));
        Assert.Equal("the forecast hour is not clear", cloudy.CauseText());
        Assert.Equal(AvailabilityCause.Usable, At(new DateTime(2026, 10, 21, 20, 30, 0, DateTimeKind.Utc)).Cause);
        Assert.DoesNotContain(row.Strip!.Cells, c => c.Cause == AvailabilityCause.ShortWindow);

        // The strip and the hourly table name the same hours cloud.
        Assert.All(row.Hourly!.Rows.Where(r => r.Utc > result.Plan.Night.DuskUtc && r.Utc.AddHours(1) < result.Plan.Night.DawnUtc), r =>
            Assert.Equal(r.Cause == AvailabilityCause.Cloud, At(r.Utc.AddMinutes(30)).Cause == AvailabilityCause.Cloud));
    }

    [Fact]
    [Trait("Requirement", "PICK-002")]
    public async Task Dark_hours_a_forecast_that_reaches_the_night_does_not_give_are_cloud()
    {
        // #178: a forecast ending at 22Z leaves the rest of the night unknown, which the engine takes out of the windows.
        var result = await PlanAsync((_, hour) => hour, forecastEndUtc: new DateTime(2026, 10, 21, 22, 0, 0, DateTimeKind.Utc));
        var strip = PickScreen.From(result).Rows[0].Strip!;
        AvailabilityCell At(DateTime utc) => strip.Cells.Single(c => c.From <= AtSunsetAxis(utc) && c.To > AtSunsetAxis(utc));

        Assert.Equal(AvailabilityCause.Usable, At(new DateTime(2026, 10, 21, 21, 30, 0, DateTimeKind.Utc)).Cause);
        Assert.Equal(AvailabilityCause.Cloud, At(new DateTime(2026, 10, 21, 22, 30, 0, DateTimeKind.Utc)).Cause);
        Assert.Equal(AvailabilityCause.Cloud, At(new DateTime(2026, 10, 21, 23, 50, 0, DateTimeKind.Utc)).Cause);   // no Moon on M31 tonight (#250)
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task A_target_that_never_sets_has_no_red_in_the_strip()
    {
        // M31 at 50 degrees north: lowest altitude is 41.3 + 50.1 - 90 = 1.4 degrees, so it is up all night.
        var strip = Tonight.Availability(PickScreen.From(await PlanAsync()).Rows[0])!;

        Assert.DoesNotContain(strip.Cells, c => c.Level == SignalLevel.Red);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task A_forecast_without_gusts_shows_the_wind_alone_not_a_dash_for_the_gust()
    {
        var tiles = Tonight.Tiles(await PlanAsync((_, hour) => hour with { WindSpeedMs = 4 }));

        // #91: "4 / - m/s" read as a missing value on every night; MET Norway's compact forecast often gives no gusts.
        var wind = Assert.Single(tiles, t => t.Label.StartsWith("Wind"));
        Assert.Equal(("Wind", "4", "m/s"), (wind.Label, wind.Value, wind.Unit));
    }
}