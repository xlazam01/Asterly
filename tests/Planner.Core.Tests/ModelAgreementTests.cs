using Planner.Core;
using Planner.Engine;
using Planner.Weather;

namespace Planner.Core.Tests;

/// <summary>The other models from Open-Meteo (#237): shown as their agreement with MET Norway's cloud, never part of a recommendation.</summary>
public sealed class ModelAgreementTests : IDisposable
{
    private readonly TestData _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private sealed class Fixed(WeatherResult result) : IWeatherSource
    {
        public Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    private sealed class FixedModels(ModelsResult result) : IModelsSource
    {
        public int Calls { get; private set; }

        public Task<ModelsResult> GetAsync(Site site, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(result);
        }
    }

    private static readonly DateTime Start = new(2026, 10, 21, 8, 0, 0, DateTimeKind.Utc);

    // Eight days of MET Norway hours from 2026-10-21 08:00Z: clear (5 %) apart from the night of the 22nd, overcast (95 %).
    private static WeatherResult Forecast()
    {
        var hours = Enumerable.Range(0, 8 * 24).Select(h =>
        {
            var start = Start.AddHours(h);
            var overcast = start >= new DateTime(2026, 10, 22, 6, 0, 0, DateTimeKind.Utc) && start < new DateTime(2026, 10, 23, 6, 0, 0, DateTimeKind.Utc);
            return new HourlyConditions(start, overcast ? 95 : 5, 5, 60, 2);
        }).ToList();
        return new WeatherResult(new ConditionsSnapshot(hours, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc)), null, MetNorwayClient.Attribution, false);
    }

    // Four models over the first two days (48 hours), each with the cloud the caller gives it.
    private static ModelsResult Models(params Func<DateTime, double>[] clouds)
    {
        var models = clouds.Select((cloud, i) => new ModelForecast(OpenMeteoClient.Models[i],
            Enumerable.Range(0, 48).Select(h => new ModelCloudHour(Start.AddHours(h), cloud(Start.AddHours(h)), null, null, null)).ToList())).ToList();
        return new ModelsResult(new ModelsSnapshot(models, new DateTime(2026, 10, 21, 13, 30, 0, DateTimeKind.Utc)), null, OpenMeteoClient.Attribution, false);
    }

    private async Task<PlanResult> PlanAsync(ModelsResult? models, bool useModels = true)
    {
        var request = new PlanRequest(_fixture.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue(),
            UseWeather: true, UseModels: useModels && models is not null);
        return await new PlanService(new Fixed(Forecast()), models: models is null ? null : new FixedModels(models)).RunAsync(request);
    }

    [Fact]
    [Trait("Requirement", "COND-010")]
    public async Task Models_that_all_disagree_change_no_verdict_score_level_or_pick()
    {
        var without = await PlanAsync(null);
        // Every model says overcast on the clear night and clear on the overcast one.
        var with = await PlanAsync(Models(_ => 100, _ => 100, _ => 100, _ => 100));

        Assert.NotNull(with.Models?.Snapshot);
        Assert.Equal(JsonOutput.Serialize(PlanJson.From(without)), JsonOutput.Serialize(PlanJson.From(with)));
        Assert.Equal(without.Plan.Conditions.Verdict! with { Reasons = Array.Empty<string>() }, with.Plan.Conditions.Verdict! with { Reasons = Array.Empty<string>() });
        Assert.Equal(without.Plan.Conditions.Verdict!.Reasons, with.Plan.Conditions.Verdict!.Reasons);
        Assert.Equal("Go", ConditionsScreen.From(with).Verdict);
        var (weekWithout, weekWith) = (WeekScreen.From(without), WeekScreen.From(with));
        Assert.Equal(weekWithout.Rows.Select(r => (r.Rating, r.WeatherScore, r.ClearText, r.Sky)), weekWith.Rows.Select(r => (r.Rating, r.WeatherScore, r.ClearText, r.Sky)));
        Assert.Equal(Tonight.Tiles(without), Tonight.Tiles(with));
    }

    [Fact]
    [Trait("Requirement", "COND-010")]
    public async Task Each_hour_counts_the_models_in_the_same_cloud_level_as_met_norway_and_gives_their_range()
    {
        // MET Norway is clear (5 %) tonight; two models are clear too (5, 10), two overcast (90, 95): 2 of 4, score 5, yellow.
        var result = await PlanAsync(Models(_ => 5, _ => 10, _ => 90, _ => 95));

        var meteogram = WeatherNight.Meteogram(result)!;
        Assert.NotEmpty(meteogram.Models);
        Assert.All(meteogram.Models, a => Assert.Equal((5.0, 95.0, 2, 4, 5, SignalLevel.Yellow), (a.Min, a.Max, a.Agree, a.Count, a.Score, a.Level)));
        Assert.Contains(" · models 5–95 %, 2 of 4 agree", meteogram.Hours.First(h => h.Dark).Readout);
        Assert.Equal(0, meteogram.Models[0].From);          // the sunset hour is clipped to the axis, as the bars are
    }

    [Theory]
    [InlineData(4, 10, SignalLevel.Green)]
    [InlineData(3, 8, SignalLevel.Green)]
    [InlineData(2, 5, SignalLevel.Yellow)]
    [InlineData(1, 3, SignalLevel.Red)]
    [InlineData(0, 0, SignalLevel.Red)]
    [Trait("Requirement", "COND-010")]
    public void The_agreement_score_is_the_share_that_agrees_on_the_0_to_10_scale(int agree, int score, SignalLevel level)
    {
        Assert.Equal(score, Favourability.Agreement(agree, 4));
        Assert.Equal(level, Favourability.Level(Favourability.Agreement(agree, 4)));
    }

    [Fact]
    [Trait("Requirement", "COND-010")]
    public async Task A_week_row_shows_the_agreement_over_its_dark_hours_and_a_night_past_the_models_shows_none()
    {
        // Three models agree with MET Norway everywhere; the fourth always says the opposite: 3 of 4, green.
        var result = await PlanAsync(Models(t => 5, t => 5, t => 5, _ => 50));

        var rows = WeekScreen.From(result).Rows;
        var tonight = rows[0].Strip!;
        Assert.NotEmpty(tonight.Models);
        Assert.All(tonight.Models, a => Assert.True(a.From >= tonight.DarkFrom - 1e-9 && a.To <= tonight.DarkTo + 1e-9));   // the dark only
        Assert.All(tonight.Models, a => Assert.Equal(3, a.Agree));
        Assert.Equal($"models agree {tonight.Models.Count} of {tonight.Models.Count} dark hours", tonight.ModelsText);
        // The models were given for 48 hours: the night of the 23rd is past them.
        Assert.Empty(rows[2].Strip!.Models);
        Assert.Null(rows[2].Strip!.ModelsText);
    }

    [Fact]
    [Trait("Requirement", "COND-009")]
    public async Task The_models_are_asked_only_when_switched_on_and_their_source_line_says_so()
    {
        var models = new FixedModels(Models(_ => 5, _ => 5, _ => 5, _ => 5));
        var request = new PlanRequest(_fixture.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue(), UseWeather: true);
        var off = await new PlanService(new Fixed(Forecast()), models: models).RunAsync(request);

        Assert.Equal(0, models.Calls);
        Assert.Null(off.Models);
        Assert.Empty(WeatherNight.Meteogram(off)!.Models);
        Assert.Contains("Other models (Open-Meteo): off", WeatherPage.From(off).Sources);

        var on = await new PlanService(new Fixed(Forecast()), models: models).RunAsync(request with { UseModels = true });
        Assert.Equal(1, models.Calls);
        Assert.Contains(WeatherPage.From(on).Sources, s => s.StartsWith("Other models (Open-Meteo): ECMWF IFS 9 km, DWD ICON-D2, DWD ICON-EU, CHMI Aladin CZ, fetched "));
    }

    [Fact]
    [Trait("Requirement", "COND-009")]
    public async Task A_failed_request_keeps_the_last_good_answer_of_the_session_marked_kept()
    {
        var good = Models(_ => 5, _ => 5, _ => 5, _ => 5);
        var source = new SwitchingModels(good);
        var service = new PlanService(new Fixed(Forecast()), models: source);
        var request = new PlanRequest(_fixture.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue(),
            UseWeather: true, UseModels: true);
        await service.RunAsync(request);

        source.Next = new ModelsResult(null, "network error: no route", OpenMeteoClient.Attribution, false);
        var kept = await service.RunAsync(request);

        Assert.True(kept.Models!.Kept);
        Assert.Same(good.Snapshot, kept.Models.Snapshot);
        Assert.Contains(WeatherPage.From(kept).Sources, s => s.Contains("kept (network error: no route)"));
    }

    private sealed class SwitchingModels(ModelsResult first) : IModelsSource
    {
        public ModelsResult Next { get; set; } = first;

        public Task<ModelsResult> GetAsync(Site site, CancellationToken cancellationToken = default) => Task.FromResult(Next);
    }
}
