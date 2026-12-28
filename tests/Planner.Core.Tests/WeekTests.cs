using Planner.Core;
using Planner.Engine;
using Planner.Weather;

namespace Planner.Core.Tests;

public sealed class WeekTests : IDisposable
{
    private readonly TestData _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private sealed class Fixed(WeatherResult result) : IWeatherSource
    {
        public Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    private async Task<PlanResult> PlanAsync(WeatherResult? forecast = null)
    {
        var request = new PlanRequest(
            _fixture.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue(),
            UseWeather: forecast is not null);
        return await new PlanService(forecast is null ? null : new Fixed(forecast)).RunAsync(request);
    }

    // Eight days of hourly forecast from 2026-10-21 08:00Z, cloud decided by the caller.
    private static WeatherResult Forecast(Func<DateTime, double> cloud)
    {
        var hours = Enumerable.Range(0, 8 * 24).Select(h =>
        {
            var start = new DateTime(2026, 10, 21, 8, 0, 0, DateTimeKind.Utc).AddHours(h);
            return new HourlyConditions(start, cloud(start), 5, 60, 2);
        }).ToList();
        return new WeatherResult(new ConditionsSnapshot(hours, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc)), null, MetNorwayClient.Attribution, false);
    }

    /// <summary>#485: the reported ages, and either side of the 12 h limit. Now is the test data's, 14:00Z on 21 October.</summary>
    [Theory]
    [Trait("Requirement", "COND-004")]
    [InlineData(1, true)]
    [InlineData(12, true)]
    [InlineData(12.1, false)]
    [InlineData(24, false)]
    [InlineData(72, false)]
    [InlineData(120, false)]
    public async Task A_forecast_rates_a_night_only_while_it_is_not_old(double age, bool rated)
    {
        var clear = Forecast(_ => 5);
        var result = await PlanAsync(clear with { Snapshot = clear.Snapshot! with { IssuedAtUtc = TestData.Now.UtcDateTime.AddHours(-age) } });
        var week = WeekScreen.From(result);

        Assert.Equal(rated ? "Go" : null, ConditionsScreen.From(result).Verdict);
        Assert.Equal(rated ? "Go" : null, week.Rows[0].Rating);
        Assert.Equal(!rated, week.Rows[0].OldForecast);
        Assert.Equal(rated ? 10 : null, Tonight.Scores(result, null)[0].Value);
        Assert.Equal(rated, PreflightScreen.NightChip(result)!.Value is not null);
        Assert.Equal(rated, Tonight.NextGoodNightRow(week, week.Rows[0].Date) is not null);
        if (!rated)
        {
            Assert.Contains($"{Math.Floor(age)} h ago; over 12 h it does not rate a night", VerdictLine.Headline(result, week.Rows[0]).Note);
            Assert.StartsWith("Old forecast: the forecast was issued", VerdictLine.For(result, week.Rows[0], null));
            Assert.Contains("too old", Tonight.NextGoodNight(week, week.Rows[0].Date));
        }
    }

    /// <summary>#485: an old forecast may still hold something back: its cloud leaves the usable windows and its warnings show.</summary>
    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task An_old_forecast_keeps_its_warnings_and_its_cloud()
    {
        var overcast = Forecast(_ => 95);
        var snapshot = overcast.Snapshot! with
        {
            Hours = overcast.Snapshot.Hours.Select(h => h with { WindSpeedMs = 11 }).ToList(),
            IssuedAtUtc = TestData.Now.UtcDateTime.AddHours(-24),
        };

        var result = await PlanAsync(overcast with { Snapshot = snapshot });

        Assert.Null(result.Plan.Conditions.Verdict);
        Assert.Contains(result.Plan.Conditions.Warnings, w => w.Kind == WarningKind.Wind);
        Assert.All(result.Plan.Picks, p => Assert.Equal(0.0, p.UsableHours));
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task A_forecast_without_an_issue_time_still_rates_the_night()
    {
        var clear = Forecast(_ => 5);
        var result = await PlanAsync(clear with { Snapshot = clear.Snapshot! with { IssuedAtUtc = null } });

        Assert.Equal("Go", ConditionsScreen.From(result).Verdict);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task The_week_has_seven_nights_and_tonights_rating_is_the_conditions_verdict()
    {
        var result = await PlanAsync(Forecast(_ => 5));

        var week = WeekScreen.From(result);

        Assert.Equal(7, week.Rows.Count);
        Assert.Equal(new DateOnly(2026, 10, 21), week.Rows[0].Date);
        Assert.Equal(new DateOnly(2026, 10, 27), week.Rows[6].Date);
        Assert.Equal("Wed 21 Oct", week.Rows[0].DateLabel);
        Assert.Equal(ConditionsScreen.From(result).Verdict, week.Rows[0].Rating);   // the strip and the Conditions verdict never disagree
        Assert.Equal("Go", week.Rows[0].Rating);
        Assert.Equal("11.2 h clear", week.Rows[0].ClearText);
        Assert.Null(week.Note);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task Each_night_is_rated_by_its_own_longest_clear_stretch()
    {
        // Overcast on the night of the 22nd (06:00Z on the 22nd to 06:00Z on the 23rd), clear otherwise.
        var week = WeekScreen.From(await PlanAsync(Forecast(t =>
            t >= new DateTime(2026, 10, 22, 6, 0, 0, DateTimeKind.Utc) && t < new DateTime(2026, 10, 23, 6, 0, 0, DateTimeKind.Utc) ? 95 : 5)));

        Assert.Equal(new[] { "Go", "No-go", "Go" }, week.Rows.Take(3).Select(r => r.Rating));
        Assert.Equal("0.0 h clear", week.Rows[1].ClearText);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task Each_night_has_a_sky_for_its_icon_and_its_clear_share_of_the_dark()
    {
        // Overcast on the night of the 22nd; on the 23rd clear until 23:00Z (01:00 local), then overcast; clear otherwise.
        var week = WeekScreen.From(await PlanAsync(Forecast(t =>
            t >= new DateTime(2026, 10, 22, 6, 0, 0, DateTimeKind.Utc) && t < new DateTime(2026, 10, 23, 6, 0, 0, DateTimeKind.Utc) ? 95
            : t >= new DateTime(2026, 10, 23, 23, 0, 0, DateTimeKind.Utc) && t < new DateTime(2026, 10, 24, 6, 0, 0, DateTimeKind.Utc) ? 95 : 5)));

        Assert.Equal(new[] { SkyKind.Clear, SkyKind.Overcast, SkyKind.Partly }, week.Rows.Take(3).Select(r => r.Sky));
        Assert.Equal(1.0, week.Rows[0].ClearFraction, 2);                      // 11.2 h clear of 11.2 h dark (the nautical night, #243)
        Assert.Equal(0.0, week.Rows[1].ClearFraction, 2);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task The_sky_icon_follows_the_clear_stretch_like_the_rating_never_the_mean_cloud()
    {
        // Every hour of the night of the 21st at 50 % cloud: over the 30 % clear limit, so no clear stretch and a No-go.
        var week = WeekScreen.From(await PlanAsync(Forecast(_ => 50)));

        Assert.Equal("No-go", week.Rows[0].Rating);
        Assert.Equal(SkyKind.Overcast, week.Rows[0].Sky);                      // the mean cloud alone would have said partly cloudy
    }

    [Fact]
    [Trait("Requirement", "COND-003")]
    public async Task A_night_without_a_rating_has_no_sky()
    {
        var week = WeekScreen.From(await PlanAsync());

        Assert.All(week.Rows, r => Assert.Equal(SkyKind.None, r.Sky));
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task Nights_more_than_three_days_after_the_forecast_was_issued_are_an_outlook_with_the_reason()
    {
        var week = WeekScreen.From(await PlanAsync(Forecast(_ => 5)));

        Assert.Equal(new[] { false, false, false, false, true, true, true }, week.Rows.Select(r => r.Outlook));
        Assert.Null(week.Rows[3].OutlookReason);
        Assert.Equal("Outlook: 4 days after the forecast was issued, more than 3", week.Rows[4].OutlookReason);
        Assert.Equal("Go", week.Rows[4].Rating);                                // an outlook keeps its verdict; only the weight changes
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task The_moon_is_described_and_limits_broadband_while_it_is_up()
    {
        var first = WeekScreen.From(await PlanAsync(Forecast(_ => 5))).Rows[0];

        // Tonight the Moon (80% lit) sets at 02:50 and the dark ends at 05:47: about 3 h Moon-free. Until it sets it blocks broadband
        // near it, so the night has no mode of its own (#76): that is decided per target.
        Assert.True(first.MoonLimitsBroadband);
        Assert.Matches(@"^Moon 80%, (2\.[89]|3\.[01]) h free$", first.MoonShort);
        // The Moon track is sampled every ten minutes, so the figure is good to about 0.2 h (the exact gap is 02:50 to 05:47, 2.95 h).
        Assert.StartsWith("80% Waxing Gibbous, Moon-free ", first.MoonText);
        var hours = double.Parse(first.MoonText.Split("Moon-free ")[1].Replace(" h", ""), System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(hours, 2.75, 3.15);
        Assert.Equal("11.2 h dark", first.DarkText);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task A_warning_in_the_forecast_flags_the_night_without_changing_its_rating()
    {
        var hours = Forecast(_ => 5).Snapshot!.Hours
            .Select(h => h.HourStartUtc == new DateTime(2026, 10, 21, 22, 0, 0, DateTimeKind.Utc) ? h with { WindSpeedMs = 12 } : h).ToList();
        var forecast = new WeatherResult(new ConditionsSnapshot(hours, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc)), null, MetNorwayClient.Attribution, false);

        var row = WeekScreen.From(await PlanAsync(forecast)).Rows[0];

        Assert.True(row.Warning);
        Assert.Equal("Go", row.Rating);
        Assert.False(WeekScreen.From(await PlanAsync(Forecast(_ => 5))).Rows[0].Warning);
    }

    [Fact]
    [Trait("Requirement", "COND-003")]
    public async Task A_night_the_forecast_does_not_reach_has_no_rating_instead_of_a_false_no_go()
    {
        var hours = Forecast(_ => 5).Snapshot!.Hours.Where(h => h.HourStartUtc < new DateTime(2026, 10, 23, 12, 0, 0, DateTimeKind.Utc)).ToList();
        var forecast = new WeatherResult(new ConditionsSnapshot(hours, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc)), null, MetNorwayClient.Attribution, false);

        var week = WeekScreen.From(await PlanAsync(forecast));

        Assert.Equal("Go", week.Rows[0].Rating);
        Assert.Equal("Go", week.Rows[1].Rating);
        Assert.All(week.Rows.Skip(3), r =>
        {
            Assert.Null(r.Rating);
            Assert.Null(r.ClearText);
            Assert.False(r.Outlook);
        });
    }

    [Fact]
    [Trait("Requirement", "COND-003")]
    public async Task Without_a_forecast_the_strip_shows_the_astronomy_only()
    {
        var week = WeekScreen.From(await PlanAsync());

        Assert.Equal(7, week.Rows.Count);
        Assert.All(week.Rows, r =>
        {
            Assert.Null(r.Rating);
            Assert.Null(r.ClearText);
            Assert.False(r.Outlook);
        });
        Assert.Equal("No forecast: the week shows the astronomy only", week.Note);
        Assert.Equal("11.2 h dark", week.Rows[0].DarkText);
    }

    private sealed class FixedSeeing(SeeingResult result) : ISeeingSource
    {
        public Task<SeeingResult> GetAsync(Site site, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    private async Task<PlanResult> PlanWithSeeingAsync(params int[] levels)
    {
        // Three-hour blocks from 15:00Z on the 21st (init plus the centring is already done: these are the blocks themselves).
        var points = levels.Select((l, i) => new SeeingPoint(
            new DateTime(2026, 10, 21, 15, 0, 0, DateTimeKind.Utc).AddHours(3 * i),
            new DateTime(2026, 10, 21, 18, 0, 0, DateTimeKind.Utc).AddHours(3 * i), l, l)).ToList();
        var seeing = new SeeingResult(new SeeingSnapshot(points, null), null, SevenTimerClient.Attribution, false);
        var request = new PlanRequest(_fixture.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue(), UseSeeing: true);
        return await new PlanService(seeing: new FixedSeeing(seeing)).RunAsync(request);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task A_night_covered_by_the_seeing_forecast_gets_one_figure_in_arcseconds_over_its_dark_hours()
    {
        // Dark (nautical, #243) 17:09:50Z to 04:24:33Z. Blocks 15-18, 18-21, 21-00, 00-03, 03-06 with levels 2, 4, 6, 2, 8 overlap it
        // for 0.836, 3, 3, 3 and 1.409 hours. Level 8 has no upper edge, so the text says "or more"; the lower edges (0.5, 1.0, 1.5,
        // 0.5, 2.5 arcsec) average (0.836*0.5 + 3*1.0 + 3*1.5 + 3*0.5 + 1.409*2.5) / 11.245 = 1.151.
        var week = WeekScreen.From(await PlanWithSeeingAsync(2, 4, 6, 2, 8));

        Assert.Equal("Seeing 1.15 arcsec or more", week.Rows[0].SeeingText);
        Assert.Null(week.Rows[1].SeeingText);       // the next night is beyond the forecast
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task A_night_the_seeing_forecast_covers_less_than_half_of_has_no_number()
    {
        var week = WeekScreen.From(await PlanWithSeeingAsync(2, 4));       // 15:00Z to 21:00Z: about 3.2 of 10 dark hours

        Assert.Null(week.Rows[0].SeeingText);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task Without_seeing_asked_for_no_night_has_a_seeing_number()
    {
        Assert.All(WeekScreen.From(await PlanAsync(Forecast(_ => 5))).Rows, r => Assert.Null(r.SeeingText));
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task Each_rated_night_has_a_cloud_strip_in_its_own_levels_for_the_week_ahead()
    {
        // Overcast on the night of the 22nd, clear otherwise (#235).
        var week = WeekScreen.From(await PlanAsync(Forecast(t =>
            t >= new DateTime(2026, 10, 22, 6, 0, 0, DateTimeKind.Utc) && t < new DateTime(2026, 10, 23, 6, 0, 0, DateTimeKind.Utc) ? 95 : 5)));

        var clear = week.Rows[0].Strip!;
        var overcast = week.Rows[1].Strip!;
        Assert.All(clear.Bars, b => Assert.Equal(SignalLevel.Green, b.Level));
        Assert.All(overcast.Bars, b => Assert.Equal(SignalLevel.Red, b.Level));
        Assert.InRange(clear.DarkFrom, 0.01, 0.5);
        Assert.InRange(clear.DarkTo, 0.5, 0.99);
        Assert.StartsWith("cloud up to 95 % · rain 0.0 mm · wind up to 2 m/s", overcast.Worst);
        Assert.Contains(clear.Ticks, t => t.Label == "00");
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task Hours_that_hold_one_forecast_step_are_one_bar_so_held_values_do_not_read_as_hourly()
    {
        // Hourly changes until the 24th, then 6-hour steps held flat, as MET Norway's later forecast is expanded (#235).
        var week = WeekScreen.From(await PlanAsync(Forecast(t =>
            t < new DateTime(2026, 10, 24, 0, 0, 0, DateTimeKind.Utc) ? (t.Hour % 2 == 0 ? 5 : 10) : (t.Hour / 6 % 2 == 0 ? 5 : 15))));

        Assert.True(week.Rows[0].Strip!.Bars.Count > 10);
        Assert.InRange(week.Rows[4].Strip!.Bars.Count, 2, 4);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task Without_a_forecast_no_night_has_a_cloud_strip()
    {
        Assert.All(WeekScreen.From(await PlanAsync()).Rows, r => Assert.Null(r.Strip));
    }
    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task Each_night_marks_rain_gusts_and_dew_in_the_dark_by_the_engine_rules_and_gives_the_air_range()
    {
        // Tonight: rain 21:00 to 23:00Z, a 14 m/s gust at 01:00Z, the air within 0.5 °C of the dew point 03:00 to 05:00Z (#235).
        var hours = Enumerable.Range(0, 8 * 24).Select(h =>
        {
            var start = new DateTime(2026, 10, 21, 8, 0, 0, DateTimeKind.Utc).AddHours(h);
            bool At(int from, int to) => start.Day == (from >= 12 ? 21 : 22) && start.Hour >= from && start.Hour < to;
            return new HourlyConditions(start, 5, start.Hour < 12 ? 2 : 6, 60, 2,
                At(21, 23) ? 1.0 : 0.0, start.Day == 21 ? null : At(1, 2) ? 14.0 : 4.0, At(3, 5) ? 5.5 : -3.0);
        }).ToList();
        var week = WeekScreen.From(await PlanAsync(new WeatherResult(
            new ConditionsSnapshot(hours, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc)), null, MetNorwayClient.Attribution, false)));

        var strip = week.Rows[0].Strip!;
        Assert.Equal(new[] { NightRisk.Rain, NightRisk.Gust, NightRisk.Dew }, strip.Risks.Select(r => r.Risk));
        Assert.Equal(new[] { SignalLevel.Red, SignalLevel.Yellow, SignalLevel.Yellow }, strip.Risks.Select(r => r.Level));
        Assert.True(strip.Risks[0].To > strip.Risks[0].From && strip.Risks[0].To < strip.Risks[1].From);   // two rain hours joined, before the gust
        Assert.Equal("air 2 to 6 °C", strip.Air);
        Assert.DoesNotContain("no gust data", strip.Worst);
        Assert.False(strip.NoGusts);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task A_night_without_gusts_in_the_forecast_says_so_rather_than_showing_calm()
    {
        var strip = WeekScreen.From(await PlanAsync(Forecast(_ => 5))).Rows[0].Strip!;

        Assert.Empty(strip.Risks);
        Assert.True(strip.NoGusts);                     // said once under the week ahead (#398), not in every row's text
        Assert.DoesNotContain("no gust data", strip.Worst);
    }
}
