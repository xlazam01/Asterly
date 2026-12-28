using Planner.Engine;

namespace Planner.Engine.Tests;

/// <summary>
/// Prague, night of 2026-01-15: nautical dusk 16:45:53Z, nautical dawn 05:37:12Z (Astropy golden data), 12.855 hours long; the
/// night is planned in the nautical dark since #243. Snapshot hours start on the hour, 16:00Z of the 15th to 05:00Z of the 16th.
/// </summary>
public class ConditionsTests
{
    private static readonly DateTime FirstHour = new(2026, 1, 15, 16, 0, 0, DateTimeKind.Utc);
    private const double NightHours = 12.855;
    private const int WholeNight = 14;

    private static (Site Site, Night Night) Prague()
    {
        var golden = GoldenNightSummary.CaseFor("prague", "2026-01-15");
        return (GoldenNightSummary.SiteFor(golden), GoldenNightSummary.NightFor(golden));
    }

    /// <summary>One entry per hour from 16:00Z on; cloud by hour index (0 = 16:00Z).</summary>
    private static ConditionsSnapshot Snapshot(int hours, Func<int, double> cloud,
        Func<int, double>? wind = null, Func<int, double>? humidity = null) =>
        new(Enumerable.Range(0, hours)
            .Select(h => new HourlyConditions(FirstHour.AddHours(h), cloud(h), -2, humidity?.Invoke(h) ?? 60, wind?.Invoke(h) ?? 3))
            .ToList());

    private static Plan PlanWith(ConditionsSnapshot? snapshot)
    {
        var (site, night) = Prague();
        return NightPlanner.Plan(site, night, GoldenTargetWindows.AllTargets(), snapshot);
    }

    [Fact]
    [Trait("Requirement", "COND-003")]
    public void Without_a_snapshot_weather_is_not_available_and_the_plan_is_astronomy_only()
    {
        var plan = PlanWith(null);

        Assert.False(plan.Conditions.WeatherAvailable);
        Assert.Null(plan.Conditions.Verdict);
        Assert.Empty(plan.Conditions.Warnings);
        Assert.NotEmpty(plan.Picks);
        Assert.NotNull(plan.Night.DuskUtc);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public void A_fully_clear_night_is_go()
    {
        var plan = PlanWith(Snapshot(WholeNight, _ => 0));

        var verdict = plan.Conditions.Verdict!;
        Assert.True(plan.Conditions.WeatherAvailable);
        Assert.Equal(VerdictLevel.Go, verdict.Level);
        Assert.Equal(NightHours, verdict.LongestClearHours, 1);
        Assert.Equal(0, verdict.MissingHours, 1);
    }

    [Theory]
    [InlineData(4, VerdictLevel.Go)]        // exactly 4 clear hours in a row
    [InlineData(3, VerdictLevel.Marginal)]
    [InlineData(2, VerdictLevel.Marginal)]  // exactly 2
    [InlineData(1, VerdictLevel.NoGo)]
    [InlineData(0, VerdictLevel.NoGo)]
    [Trait("Requirement", "COND-004")]
    public void The_longest_clear_run_decides_the_verdict(int clearHours, VerdictLevel expected)
    {
        // Cloudy except for a run of clear hours starting at 22:00Z.
        var plan = PlanWith(Snapshot(WholeNight, h => h >= 6 && h < 6 + clearHours ? 10 : 100));

        var verdict = plan.Conditions.Verdict!;
        Assert.Equal(expected, verdict.Level);
        Assert.Equal(clearHours, verdict.LongestClearHours, 6);
    }

    [Theory]
    [InlineData(30.0, VerdictLevel.Go)]
    [InlineData(30.1, VerdictLevel.NoGo)]
    [Trait("Requirement", "COND-004")]
    public void Thirty_percent_cloud_still_counts_as_clear(double cloud, VerdictLevel expected)
    {
        var plan = PlanWith(Snapshot(WholeNight, _ => cloud));

        Assert.Equal(expected, plan.Conditions.Verdict!.Level);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public void Separate_clear_stretches_are_not_added_together()
    {
        // 2 clear hours, a cloudy hour, then 3 clear hours: the longest run is 3, not 5.
        var plan = PlanWith(Snapshot(WholeNight, h => h is 3 or 4 or 6 or 7 or 8 ? 0 : 100));

        var verdict = plan.Conditions.Verdict!;
        Assert.Equal(3.0, verdict.LongestClearHours, 6);
        Assert.Equal(VerdictLevel.Marginal, verdict.Level);
        Assert.Equal(new DateTime(2026, 1, 15, 22, 0, 0, DateTimeKind.Utc), verdict.LongestClearStartUtc);
        Assert.Equal(new DateTime(2026, 1, 16, 1, 0, 0, DateTimeKind.Utc), verdict.LongestClearEndUtc);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public void Night_hours_without_a_forecast_count_as_not_clear_and_are_reported()
    {
        // Forecast only up to 23:00Z: clipped to dusk it covers 16:45:53-23:00 = 6.235 h of the 12.855 h night.
        var plan = PlanWith(Snapshot(7, _ => 0));

        var verdict = plan.Conditions.Verdict!;
        Assert.Equal(VerdictLevel.Go, verdict.Level);
        Assert.Equal(6.235, verdict.LongestClearHours, 1);
        Assert.Equal(NightHours - 6.235, verdict.MissingHours, 1);
        Assert.Contains(verdict.Reasons, r => r.Contains("no forecast"));
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public void The_verdict_comes_with_reasons()
    {
        var plan = PlanWith(Snapshot(WholeNight, h => h >= 6 && h < 9 ? 10 : 100));

        var reasons = plan.Conditions.Verdict!.Reasons;
        Assert.Contains(reasons, r => r.Contains("3.0 h") && r.Contains("30%"));
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public void A_clear_forecast_keeps_the_ranking_and_an_overcast_one_leaves_no_usable_time()
    {
        var clear = PlanWith(Snapshot(WholeNight, _ => 0));
        var cloudy = PlanWith(Snapshot(WholeNight, _ => 100));
        var none = PlanWith(null);

        Assert.Equal(VerdictLevel.NoGo, cloudy.Conditions.Verdict!.Level);
        Assert.Equal(none.Picks.Select(p => (p.Target.Id, p.UsableHours)), clear.Picks.Select(p => (p.Target.Id, p.UsableHours)));
        Assert.All(cloudy.Picks, p => Assert.Equal(0.0, p.UsableHours));      // #77: cloudy hours are not usable
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public void Without_any_dark_the_verdict_is_no_go_whatever_the_weather()
    {
        // At 65 N on midsummer the Sun stays above -12 degrees: no nautical dark either.
        var site = new Site("north", 65.0, 25.0, 0.0, "Europe/Helsinki");
        var night = new Night(new DateOnly(2026, 6, 21), new DateTime(2026, 6, 21, 9, 0, 0, DateTimeKind.Utc));
        var clear = new ConditionsSnapshot(Enumerable.Range(0, 24)
            .Select(h => new HourlyConditions(night.SearchStartUtc.AddHours(h), 0, 15, 50, 2)).ToList());

        var plan = NightPlanner.Plan(site, night, null, clear);

        Assert.Null(plan.Night.DuskUtc);
        Assert.Equal(VerdictLevel.NoGo, plan.Conditions.Verdict!.Level);
        Assert.Contains(plan.Conditions.Verdict.Reasons, r => r.Contains("No dark"));
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    [Trait("Requirement", "COND-008")]
    public void A_narrowband_only_night_is_judged_on_its_weather_and_says_it_is_narrowband_only()
    {
        var golden = GoldenNightSummary.CaseFor("prague", "2026-06-21");
        var clear = new ConditionsSnapshot(Enumerable.Range(0, 24)
            .Select(h => new HourlyConditions(golden.SearchStartUtc.AddHours(h), 0, 15, 50, 2)).ToList());

        var plan = NightPlanner.Plan(GoldenNightSummary.SiteFor(golden), GoldenNightSummary.NightFor(golden), null, clear);

        Assert.NotEqual(VerdictLevel.NoGo, plan.Conditions.Verdict!.Level);
        Assert.StartsWith("No usable astronomical night: narrowband only", plan.Conditions.Verdict.Reasons[0]);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public void An_hour_listed_twice_is_counted_once()
    {
        // Every hour appears twice, right after itself (two forecast runs merged): 14 distinct hours, 4 of them clear.
        var once = Snapshot(WholeNight, h => h is >= 6 and <= 9 ? 0 : 100).Hours;
        var twice = once.SelectMany(h => new[] { h, h }).ToList();
        var plan = PlanWith(new ConditionsSnapshot(twice));

        var verdict = plan.Conditions.Verdict!;
        Assert.Equal(4.0, verdict.LongestClearHours, 6);
        Assert.Equal(VerdictLevel.Go, verdict.Level);
        Assert.Equal(0, verdict.MissingHours, 1);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public void A_snapshot_with_no_hours_in_the_night_is_reported_as_missing_not_as_cloudy()
    {
        var yesterday = new ConditionsSnapshot(Enumerable.Range(0, WholeNight)
            .Select(h => new HourlyConditions(FirstHour.AddDays(-1).AddHours(h), 100, 0, 60, 3)).ToList());

        var verdict = PlanWith(yesterday).Conditions.Verdict!;

        Assert.Equal(VerdictLevel.NoGo, verdict.Level);
        Assert.Contains(verdict.Reasons, r => r.Contains("no forecast"));
        Assert.DoesNotContain(verdict.Reasons, r => r.Contains("cloud above"));
    }

    [Fact]
    [Trait("Requirement", "COND-005")]
    public void The_wind_warning_reports_the_strongest_hour_of_the_night()
    {
        var plan = PlanWith(Snapshot(WholeNight, _ => 0, wind: h => h switch { 5 => 8.5, 7 => 11.5, _ => 3 }));

        var warning = Assert.Single(plan.Conditions.Warnings, w => w.Kind == WarningKind.Wind);
        Assert.Contains("11.5 m/s", warning.Message);
        Assert.Equal(FirstHour.AddHours(5), warning.FirstHourUtc);
    }

    [Theory]
    [InlineData(8.0, true)]
    [InlineData(7.9, false)]
    [Trait("Requirement", "COND-005")]
    public void Wind_of_8_metres_per_second_or_more_in_the_night_is_a_critical_warning(double wind, bool warned)
    {
        var plan = PlanWith(Snapshot(WholeNight, _ => 0, wind: h => h == 7 ? wind : 3));

        var warning = plan.Conditions.Warnings.SingleOrDefault(w => w.Kind == WarningKind.Wind);
        Assert.Equal(warned, warning is not null);
        if (warned)
        {
            Assert.Equal(FirstHour.AddHours(7), warning!.FirstHourUtc);
            Assert.Contains("8.0 m/s", warning.Message);
        }
    }

    [Theory]
    [InlineData(95.0, true)]
    [InlineData(94.9, false)]
    [Trait("Requirement", "COND-005")]
    public void Humidity_of_95_percent_or_more_in_the_night_is_a_dew_warning(double humidity, bool warned)
    {
        var plan = PlanWith(Snapshot(WholeNight, _ => 0, humidity: h => h == 4 ? humidity : 60));

        Assert.Equal(warned, plan.Conditions.Warnings.Any(w => w.Kind == WarningKind.Dew));
    }

    [Fact]
    [Trait("Requirement", "COND-005")]
    public void Weather_outside_the_night_does_not_raise_warnings()
    {
        // Gale and fog all afternoon (13:00Z-16:00Z), before nautical dusk at 16:45:53Z.
        var snapshot = new ConditionsSnapshot(new[]
        {
            new HourlyConditions(FirstHour.AddHours(-3), 0, 0, 100, 25),
            new HourlyConditions(FirstHour.AddHours(-2), 0, 0, 100, 25),
            new HourlyConditions(FirstHour.AddHours(-1), 0, 0, 100, 25),
        }.Concat(Snapshot(WholeNight, _ => 0).Hours).ToList());

        Assert.Empty(PlanWith(snapshot).Conditions.Warnings);
    }

    [Fact]
    [Trait("Requirement", "COND-005")]
    public void Temperature_never_raises_a_warning()
    {
        var snapshot = new ConditionsSnapshot(Enumerable.Range(0, WholeNight)
            .Select(h => new HourlyConditions(FirstHour.AddHours(h), 0, -30, 60, 3)).ToList());

        Assert.Empty(PlanWith(snapshot).Conditions.Warnings);
    }
}
