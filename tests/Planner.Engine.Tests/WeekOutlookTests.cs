using Planner.Engine;

namespace Planner.Engine.Tests;

/// <summary>Nights too far past the forecast's issue for it to be trusted are an outlook, not a forecast (#138).</summary>
public class WeekOutlookTests
{
    private static readonly DateTime Issued = new(2026, 1, 15, 10, 0, 0, DateTimeKind.Utc);

    private static IReadOnlyList<NightOutlook> Week(ConditionsSnapshot? snapshot, Thresholds? thresholds = null)
    {
        var golden = GoldenNightSummary.CaseFor("prague", "2026-01-15");   // dusk 17:24Z (Astropy golden data)
        var first = GoldenNightSummary.NightFor(golden);
        var nights = Enumerable.Range(0, 7).Select(i => new Night(first.LocalDate.AddDays(i), first.SearchStartUtc.AddDays(i))).ToList();
        return WeekPlanner.Outlook(GoldenNightSummary.SiteFor(golden), nights, snapshot, thresholds);
    }

    private static ConditionsSnapshot Forecast(DateTime? issued) =>
        new(Enumerable.Range(0, 8 * 24).Select(h => new HourlyConditions(Issued.AddHours(h), 5, -2, 60, 3)).ToList(), issued);

    [Fact]
    [Trait("Requirement", "COND-004")]
    public void Nights_whose_dusk_is_more_than_three_days_after_the_forecast_was_issued_are_an_outlook()
    {
        var week = Week(Forecast(Issued));

        Assert.Equal(new[] { false, false, false, false, true, true, true }, week.Select(n => n.IsOutlook));
        Assert.All(week.Take(4), n => Assert.Null(n.OutlookReason));
        Assert.Equal("Outlook: 4 days after the forecast was issued, more than 3", week[4].OutlookReason);
    }

    [Fact]
    [Trait("Requirement", "SET-001")]
    public void The_outlook_threshold_is_the_owners_setting()
    {
        var week = Week(Forecast(Issued), Thresholds.Default with { OutlookAfterDays = 1 });

        Assert.Equal(new[] { false, false, true, true, true, true, true }, week.Select(n => n.IsOutlook));
        Assert.Equal("Outlook: 2 days after the forecast was issued, more than 1", week[2].OutlookReason);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public void Without_an_issue_time_the_forecast_counts_from_its_first_hour()
    {
        var week = Week(Forecast(null));

        Assert.Equal(new[] { false, false, false, false, true, true, true }, week.Select(n => n.IsOutlook));
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public void Without_a_forecast_no_night_is_an_outlook()
    {
        Assert.All(Week(null), n =>
        {
            Assert.False(n.IsOutlook);
            Assert.Null(n.OutlookReason);
        });
    }
}
