using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Engine;
using Planner.Weather;

namespace Planner.App.Tests;

/// <summary>#73: the forecast is asked again every 30 minutes while the app is open, and a failed refresh keeps the last good one.</summary>
public sealed class AutoRefreshTests : IDisposable
{
    private readonly TestData _data = new();
    private DateTimeOffset _now = TestData.Now;

    public void Dispose() => _data.Dispose();

    private sealed class Counting : IWeatherSource, ISeeingSource
    {
        public int WeatherCalls, SeeingCalls;
        public bool Fail;
        public DateTime Issued = new(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc);

        private ConditionsSnapshot Snapshot => new(
            Enumerable.Range(0, 40).Select(h => new HourlyConditions(new DateTime(2026, 10, 21, 8, 0, 0, DateTimeKind.Utc).AddHours(h), 10, 5, 60, 2)).ToList(),
            Issued);

        public Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default)
        {
            WeatherCalls++;
            return Task.FromResult(Fail
                ? new WeatherResult(null, "network error: no route", MetNorwayClient.Attribution, false)
                : new WeatherResult(Snapshot, null, MetNorwayClient.Attribution, false));
        }

        Task<SeeingResult> ISeeingSource.GetAsync(Site site, CancellationToken cancellationToken)
        {
            SeeingCalls++;
            return Task.FromResult(new SeeingResult(
                new SeeingSnapshot(new[] { new SeeingPoint(new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc), new DateTime(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc), 3, 3) },
                    new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc)), null, SevenTimerClient.Attribution, false));
        }
    }

    private async Task<(MainViewModel Model, Counting Source)> CreateAsync(bool on = true)
    {
        _data.WriteCatalogue();
        var source = new Counting();
        var model = new MainViewModel(new PlanService(source, seeing: source), _data.Folder, _data.Catalogue, () => _now);
        model.UseWeather = on;
        model.UseSeeing = on;
        await model.RefreshCommand.WaitAsync();
        await model.RefreshAsync();
        source.WeatherCalls = source.SeeingCalls = 0;
        return (model, source);
    }

    private async Task TickAtAsync(MainViewModel model, int minutes)
    {
        _now = TestData.Now.AddMinutes(minutes);
        await model.TickAsync();
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task One_request_per_source_every_30_minutes_while_on()
    {
        var (model, source) = await CreateAsync();

        foreach (var minute in new[] { 1, 10, 29 })
            await TickAtAsync(model, minute);
        Assert.Equal(0, source.WeatherCalls);

        await TickAtAsync(model, 30);
        Assert.Equal((1, 1), (source.WeatherCalls, source.SeeingCalls));

        foreach (var minute in new[] { 31, 45, 59 })
            await TickAtAsync(model, minute);
        Assert.Equal(1, source.WeatherCalls);

        await TickAtAsync(model, 60);
        Assert.Equal((2, 2), (source.WeatherCalls, source.SeeingCalls));
        Assert.Equal("● MET Norway: updated 15:00, checked 17:00", model.WeatherStatus);   // asked at 15:00Z, 17:00 in Prague
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task Nothing_is_asked_while_both_sources_are_off()
    {
        var (model, source) = await CreateAsync(on: false);

        foreach (var minute in new[] { 30, 60, 120, 600 })
            await TickAtAsync(model, minute);

        Assert.Equal((0, 0), (source.WeatherCalls, source.SeeingCalls));
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task A_failed_refresh_keeps_the_last_good_forecast_and_says_so()
    {
        var (model, source) = await CreateAsync();
        var verdict = model.VerdictWord;

        source.Fail = true;
        await TickAtAsync(model, 30);

        Assert.Equal(1, source.WeatherCalls);
        Assert.Equal("■ MET Norway: updated 15:00, refresh at 16:30 failed (network error: no route); the last good forecast stays in use", model.WeatherStatus);
        Assert.Equal(verdict, model.VerdictWord);
        Assert.NotNull(model.Conditions);

        // The next good answer replaces it.
        source.Fail = false;
        await TickAtAsync(model, 60);
        Assert.StartsWith("● MET Norway: updated 15:00, checked 17:00", model.WeatherStatus);
    }

    /// <summary>#485: MET Norway stops answering while Asterly stays open. The forecast (issued 13:00Z) rates the night for 12 h, then no more.</summary>
    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task A_kept_forecast_stops_rating_the_night_when_it_is_too_old()
    {
        var (model, source) = await CreateAsync();
        source.Fail = true;

        await TickAtAsync(model, 10 * 60);   // 00:00Z, 11 h old
        Assert.Equal("Go", model.NightKeogram!.Summary!.Word);

        await TickAtAsync(model, 11 * 60 + 30);   // 01:30Z, 12.5 h old, 03:30 the next day in Prague
        Assert.Equal("Old forecast", model.NightKeogram!.Summary!.Word);
        Assert.Null(model.NightKeogram.Summary.Level);
        Assert.Null(model.Signals.Single(s => s.Label == "Weather").Value);
        Assert.Contains("issued Wed 21 Oct 15:00, 12 h ago", model.VerdictNote);
        Assert.Equal("■ MET Norway: updated Wed 21 Oct 15:00, refresh at 03:30 failed (network error: no route); too old to rate a night", model.WeatherStatus);
        Assert.DoesNotContain(model.WeekNights, n => n.Row.Rating is "Go" or "Marginal");
        Assert.False(model.HasNextGoodNight);

        source.Fail = false;
        source.Issued = new DateTime(2026, 10, 22, 1, 0, 0, DateTimeKind.Utc);
        await TickAtAsync(model, 12 * 60);
        Assert.Equal("Go", model.NightKeogram!.Summary!.Word);
        Assert.Null(model.VerdictNote);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public void Without_an_earlier_good_answer_a_failure_is_not_available_as_before()
    {
        var source = new Counting { Fail = true };
        _data.WriteCatalogue();
        var result = new PlanService(source).RunAsync(new PlanRequest(_data.Folder, "home", TestData.Now, null, null, _data.Catalogue, true, PlanService.DefaultUserAgent)).Result;

        Assert.Null(result.Forecast!.Snapshot);
        Assert.False(result.Forecast.Kept);
    }

    [Fact]
    [Trait("Requirement", "COND-007")]
    public async Task The_status_bar_counts_the_dark_down_on_each_tick_without_a_new_plan()
    {
        var (model, source) = await CreateAsync(on: false);
        Assert.Equal("Dark from 19:09", model.DarkLeft?.Text);   // Astropy nautical dusk 17:09:50Z (#243), 19:09 in Prague; it is 14:00Z
        Assert.Equal(1.0, model.DarkLeftGauge?.Fill);

        await TickAtAsync(model, 410);   // 20:50Z, Astropy nautical dawn 04:24:33Z

        Assert.Equal("Dark left 7 h 34 min, to 06:24", model.DarkLeft?.Text);
        Assert.Null(model.DarkLeftGauge?.Level);
        Assert.Equal(0, source.WeatherCalls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task After_dawn_the_next_tick_plans_the_coming_night(bool weather)
    {
        var (model, _) = await CreateAsync(on: weather);
        Assert.Equal(new DateOnly(2026, 10, 21), model.LastPlan!.Plan.Night.Night.LocalDate);

        await TickAtAsync(model, 860);   // 04:20Z, before the Astropy nautical dawn 04:24:33Z: still the same night
        Assert.Equal(new DateOnly(2026, 10, 21), model.LastPlan!.Plan.Night.Night.LocalDate);

        await TickAtAsync(model, 866);   // 04:26Z, after it (#454)
        Assert.Equal(new DateOnly(2026, 10, 22), model.LastPlan!.Plan.Night.Night.LocalDate);
        Assert.Equal(new DateOnly(2026, 10, 22), DateOnly.FromDateTime(model.SelectedDate!.Value.DateTime));
    }

    [Fact]
    public async Task A_night_chosen_by_hand_stays_after_dawn()
    {
        var (model, _) = await CreateAsync(on: false);
        model.SelectedDate = new DateTimeOffset(2026, 10, 24, 0, 0, 0, TimeSpan.Zero);
        await model.RefreshAsync();

        await TickAtAsync(model, 866);

        Assert.Equal(new DateOnly(2026, 10, 24), model.LastPlan!.Plan.Night.Night.LocalDate);
    }
}
