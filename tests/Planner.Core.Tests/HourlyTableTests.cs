using Planner.Core;
using Planner.Engine;
using Planner.Weather;

namespace Planner.Core.Tests;

public sealed class HourlyTableTests : IDisposable
{
    private readonly TestData _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private sealed class FixedWeather(WeatherResult result) : IWeatherSource
    {
        public Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    private async Task<PlanResult> PlanAsync(Func<DateTime, HourlyConditions, HourlyConditions>? weather = null, DateOnly? date = null)
    {
        WeatherResult? forecast = null;
        if (weather is not null)
        {
            var hours = Enumerable.Range(0, 36).Select(h =>
            {
                var start = new DateTime(2026, 10, 21, 8, 0, 0, DateTimeKind.Utc).AddHours(h);
                return weather(start, new HourlyConditions(start, 10, 5, 60, 3));
            }).ToList();
            forecast = new WeatherResult(new ConditionsSnapshot(hours, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc)), null, MetNorwayClient.Attribution, false);
        }

        var request = new PlanRequest(
            _fixture.Folder, "home", TestData.Now, date ?? new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue(), UseWeather: forecast is not null);
        return await new PlanService(forecast is null ? null : new FixedWeather(forecast)).RunAsync(request);
    }

    private static HourRow Row(HourlyTable table, int utcHour) => table.Rows.Single(r => r.Utc.Hour == utcHour);

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task One_row_per_local_hour_that_touches_the_dark_window()
    {
        var result = await PlanAsync();
        var row = PickScreen.From(result).Rows[0];                                   // M31
        var table = row.Hourly!;
        var night = result.Plan.Night;

        Assert.All(table.Rows.Zip(table.Rows.Skip(1)), p => Assert.Equal(TimeSpan.FromHours(1), p.Second.Utc - p.First.Utc));
        Assert.True(table.Rows[0].Utc <= night.DuskUtc && table.Rows[0].Utc.AddHours(1) > night.DuskUtc);
        Assert.True(table.Rows[^1].Utc <= night.DawnUtc && table.Rows[^1].Utc.AddHours(1) > night.DawnUtc);
        Assert.All(table.Rows, r => Assert.Equal(new LocalTime(result.Site.TimeZone).HourLabel(r.Utc, "HH:mm"), r.Time));
        Assert.All(table.Rows, r => Assert.EndsWith(":00", r.Time));
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task Positions_are_read_off_the_engine_profile_not_worked_out_again()
    {
        var result = await PlanAsync();
        var pick = result.Plan.Picks.Single(p => p.Target.Id == PickScreen.From(result).Rows[0].Id);
        var sky = pick.Sky!;
        var table = PickScreen.From(result).Rows[0].Hourly!;

        foreach (var row in table.Rows)
        {
            // Between the two profile samples around the hour, the value lies between theirs.
            var after = Enumerable.Range(0, sky.TimesUtc.Count).First(i => sky.TimesUtc[i] >= row.Utc);
            var before = Math.Max(0, after - 1);
            Assert.InRange(row.AltitudeDeg,
                Math.Min(sky.TargetAltitudeDeg[before], sky.TargetAltitudeDeg[after]) - 1e-9,
                Math.Max(sky.TargetAltitudeDeg[before], sky.TargetAltitudeDeg[after]) + 1e-9);
            Assert.Equal(Airmass.Of(row.AltitudeDeg), row.Airmass);
            Assert.InRange(row.AzimuthDeg, 0.0, 360.0);
        }
    }

    [Fact]
    [Trait("Requirement", "PICK-002")]
    public async Task Each_hour_carries_the_cause_the_strip_shows_at_that_moment()
    {
        var result = await PlanAsync();
        var row = PickScreen.From(result).Rows[0];
        var table = row.Hourly!;

        Assert.Equal(AvailabilityCause.Twilight, table.Rows[0].Cause);              // the hour the dark window opens in
        Assert.Equal(AvailabilityCause.Usable, Row(table, 21).Cause);
        Assert.Equal(AvailabilityCause.Usable, Row(table, 0).Cause);                // the 80% Moon stays more than 43° away (#250)

        // 2026-10-28: the 89% Moon blocks M31 from astronomical dusk to 19:35Z (Astropy golden, #250), so 18Z is the Moon's (#135).
        var waning = PickScreen.From(await PlanAsync(date: new DateOnly(2026, 10, 28))).Rows.First(r => r.Id == "NGC0224").Hourly!;
        Assert.Equal(AvailabilityCause.Moon, Row(waning, 18).Cause);
        Assert.Equal("Moon", Row(waning, 18).Status);
        Assert.Equal("the Moon blocks broadband", Row(waning, 18).StatusDetail);
        Assert.Equal(AvailabilityCause.Usable, Row(waning, 21).Cause);
        // The level follows the cause as on the strip.
        Assert.All(table.Rows, r => Assert.Equal(
            r.Cause switch { AvailabilityCause.Usable => SignalLevel.Green, AvailabilityCause.BelowHorizon => SignalLevel.Red, _ => SignalLevel.Yellow }, r.Level));
    }

    [Fact]
    [Trait("Requirement", "PICK-002")]
    public async Task A_cloudy_hour_that_the_sky_allows_says_cloud()
    {
        var result = await PlanAsync((start, hour) => start.Hour == 21 ? hour with { CloudCoverPercent = 90 } : hour);
        var table = PickScreen.From(result).Rows[0].Hourly!;

        Assert.Equal(AvailabilityCause.Cloud, Row(table, 21).Cause);
        Assert.Equal("cloud", Row(table, 21).Status);
        Assert.Equal("90 %", Row(table, 21).CloudText);
        Assert.Equal(AvailabilityCause.Usable, Row(table, 20).Cause);
        Assert.Equal("10 %", Row(table, 20).CloudText);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task Without_a_forecast_the_cloud_column_is_empty()
    {
        var result = await PlanAsync();
        var table = PickScreen.From(result).Rows[0].Hourly!;

        Assert.All(table.Rows, r => Assert.Equal("–", r.CloudText));
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task The_hour_of_the_meridian_crossing_is_marked_once()
    {
        var result = await PlanAsync();
        var rowWithCrossing = PickScreen.From(result).Rows
            .First(r => result.Plan.Picks.Single(p => p.Target.Id == r.Id).MeridianCrossingUtc is not null);
        var crossing = result.Plan.Picks.Single(p => p.Target.Id == rowWithCrossing.Id).MeridianCrossingUtc!.Value;

        var marked = Assert.Single(rowWithCrossing.Hourly!.Rows, r => r.Transit);
        Assert.True(marked.Utc <= crossing && crossing < marked.Utc.AddHours(1));
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task The_Moon_distance_is_shown_only_while_the_Moon_could_block()
    {
        var result = await PlanAsync();
        var table = PickScreen.From(result).Rows[0].Hourly!;

        // The Moon (80 % lit) is up in the evening and sets before dawn: a distance while it is up, none once it has set.
        Assert.Matches(@"^\d+°$", table.Rows[0].MoonText);
        Assert.Equal("–", table.Rows[^1].MoonText);
        Assert.Matches(@"^\d+°$", Row(table, 0).MoonText);
    }
}
