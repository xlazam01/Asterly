using Planner.Engine;

namespace Planner.Engine.Tests;

/// <summary>Rain, dew point and gusts in the Conditions of the same Prague night as <see cref="ConditionsTests"/>.</summary>
public class ConditionsExtrasTests
{
    // From 16:00Z for 14 hours: the whole nautical night, 16:45:53Z to 05:37:12Z (12.855 h, golden data, #243).
    private static readonly DateTime FirstHour = new(2026, 1, 15, 16, 0, 0, DateTimeKind.Utc);

    private static Plan PlanWith(Func<int, HourlyConditions, HourlyConditions> change)
    {
        var golden = GoldenNightSummary.CaseFor("prague", "2026-01-15");
        var hours = Enumerable.Range(0, 14)
            .Select(h => change(h, new HourlyConditions(FirstHour.AddHours(h), 0, -2, 60, 3)))
            .ToList();
        return NightPlanner.Plan(GoldenNightSummary.SiteFor(golden), GoldenNightSummary.NightFor(golden), GoldenTargetWindows.AllTargets(), new ConditionsSnapshot(hours));
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public void Rain_of_two_tenths_of_a_millimetre_an_hour_or_more_makes_that_hour_not_clear()
    {
        var drizzle = PlanWith((h, c) => c with { PrecipitationMm = 0.19 });
        Assert.Equal(VerdictLevel.Go, drizzle.Conditions.Verdict!.Level);
        Assert.Equal(12.855, drizzle.Conditions.Verdict.LongestClearHours, 1);

        var shower = PlanWith((h, c) => h is 5 or 6 ? c with { PrecipitationMm = 0.2 } : c);
        var verdict = shower.Conditions.Verdict!;
        Assert.Equal(6.62, verdict.LongestClearHours, 1);          // 16:45:53Z to 21:00Z is 4.235 h; 23:00Z to dawn 05:37:12Z is 6.62 h
        Assert.Contains(verdict.Reasons, r => r == "Rain in 2.0 h of the night (0.2 mm an hour or more counts as not clear)");

        var wet = PlanWith((h, c) => c with { PrecipitationMm = 1.5 });
        Assert.Equal(VerdictLevel.NoGo, wet.Conditions.Verdict!.Level);
        Assert.Equal(0, wet.Conditions.Verdict.LongestClearHours);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public void The_verdict_counts_every_clear_hour_of_the_night_beside_its_longest_stretch()
    {
        // #277: two clear stretches around a shower; the screens say the total, the level still rests on the longest.
        var verdict = PlanWith((h, c) => h is 5 or 6 ? c with { PrecipitationMm = 0.2 } : c).Conditions.Verdict!;

        Assert.Equal(4.235 + 6.62, verdict.TotalClearHours, 1);     // 16:45:53Z to 21:00Z and 23:00Z to dawn 05:37:12Z
        Assert.Equal(6.62, verdict.LongestClearHours, 1);
        Assert.Equal(0, PlanWith((h, c) => c with { PrecipitationMm = 1.5 }).Conditions.Verdict!.TotalClearHours);
    }

    [Theory]
    [InlineData(11.9, false)]
    [InlineData(12.0, true)]
    [InlineData(null, false)]
    [Trait("Requirement", "COND-005")]
    public void A_gust_of_12_metres_per_second_or_more_is_a_warning_of_its_own(double? gust, bool warned)
    {
        var plan = PlanWith((h, c) => h == 7 ? c with { GustMs = gust } : c);

        var warning = plan.Conditions.Warnings.SingleOrDefault(w => w.Kind == WarningKind.Gust);
        Assert.Equal(warned, warning is not null);
        if (warning is not null)
        {
            Assert.Equal("Gusts 12.0 m/s (warning from 12.0 m/s)", warning.Message);
            Assert.Equal(FirstHour.AddHours(7), warning.FirstHourUtc);
        }
    }

    [Theory]
    [InlineData(-2.0, true)]    // air temperature -2: dew point -2, no spread
    [InlineData(-4.0, true)]    // spread exactly 2.0
    [InlineData(-4.1, false)]
    [Trait("Requirement", "COND-005")]
    public void An_air_temperature_within_two_degrees_of_the_dew_point_is_a_dew_warning(double dewPoint, bool warned)
    {
        var plan = PlanWith((h, c) => c with { DewPointC = dewPoint });

        var warning = plan.Conditions.Warnings.SingleOrDefault(w => w.Kind == WarningKind.Dew);
        Assert.Equal(warned, warning is not null);
        if (warning is not null)
            Assert.Equal("Air temperature within 2.0 C of the dew point (dew risk)", warning.Message);
    }

    [Fact]
    [Trait("Requirement", "COND-005")]
    public void With_a_dew_point_the_humidity_rule_is_not_used_and_without_one_it_still_is()
    {
        var dry = PlanWith((h, c) => c with { HumidityPercent = 99, DewPointC = -10 });
        Assert.DoesNotContain(dry.Conditions.Warnings, w => w.Kind == WarningKind.Dew);

        var noDewPoint = PlanWith((h, c) => c with { HumidityPercent = 99 });
        Assert.Equal("Humidity 99% (dew risk)", Assert.Single(noDewPoint.Conditions.Warnings, w => w.Kind == WarningKind.Dew).Message);
    }
}
