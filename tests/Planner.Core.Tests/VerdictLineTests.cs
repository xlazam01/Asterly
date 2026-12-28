using Planner.Core;
using Planner.Engine;
using Planner.Weather;

namespace Planner.Core.Tests;

public sealed class VerdictLineTests : IDisposable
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

    private static WeatherResult Forecast(Func<DateTime, double> cloud, Func<DateTime, double>? wind = null)
    {
        var hours = Enumerable.Range(0, 8 * 24).Select(h =>
        {
            var start = new DateTime(2026, 10, 21, 8, 0, 0, DateTimeKind.Utc).AddHours(h);
            return new HourlyConditions(start, cloud(start), 5, 60, wind?.Invoke(start) ?? 2);
        }).ToList();
        return new WeatherResult(new ConditionsSnapshot(hours, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc)), null, MetNorwayClient.Attribution, false);
    }

    private static string LineFor(PlanResult result) =>
        VerdictLine.For(result, WeekScreen.From(result).Rows[0], PickScreen.From(result).Rows.FirstOrDefault());

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task A_clear_night_gets_one_line_with_the_rating_the_clear_stretch_the_modes_and_the_best_target()
    {
        var line = LineFor(await PlanAsync(Forecast(_ => 5)));

        Assert.Equal(
            "Go: 11.2 h clear, 19:09 to 06:24. Broadband only for targets more than 43° from the Moon while it is up (80% lit, Moon-free 3.1 h). "
            + "Best target: NGC0224 M31 Andromeda Galaxy (10.0 h usable).",
            line);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task A_cloudy_night_says_no_go_and_a_warning_is_added_to_the_line()
    {
        var cloudy = LineFor(await PlanAsync(Forecast(_ => 95)));
        Assert.StartsWith("No-go: 0.0 h clear.", cloudy);

        var windy = LineFor(await PlanAsync(Forecast(_ => 5, t => t == new DateTime(2026, 10, 21, 22, 0, 0, DateTimeKind.Utc) ? 12 : 2)));
        Assert.Contains("Warning: Wind 12.0 m/s (warning from 8.0 m/s), from 2026-10-22 00:00.", windy);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task The_line_can_be_split_into_a_headline_word_and_a_sentence_without_the_warnings()
    {
        var result = await PlanAsync(Forecast(_ => 5, t => t == new DateTime(2026, 10, 21, 22, 0, 0, DateTimeKind.Utc) ? 12 : 2));
        var night = WeekScreen.From(result).Rows[0];

        var (word, sentence) = VerdictLine.Parts(result, night, null, includeWarnings: false);

        Assert.Equal("Go", word);
        Assert.Equal("11.2 h clear, 19:09 to 06:24. Broadband only for targets more than 43° from the Moon while it is up (80% lit, Moon-free 3.1 h).", sentence);
        Assert.StartsWith("Go: 11.2 h clear", VerdictLine.For(result, night, null));
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task The_headline_of_a_rated_night_is_the_rating_and_has_no_note()
    {
        var result = await PlanAsync(Forecast(_ => 5));

        var headline = VerdictLine.Headline(result, WeekScreen.From(result).Rows[0]);

        Assert.Equal("Go", headline.Word);
        Assert.Equal("11.2 h clear, 19:09 to 06:24. Broadband only for targets more than 43° from the Moon while it is up (80% lit, Moon-free 3.1 h).", headline.Sentence);
        Assert.Null(headline.Note);
    }

    [Fact]
    [Trait("Requirement", "COND-003")]
    public async Task Without_a_forecast_the_headline_is_the_dark_hours_and_the_missing_forecast_is_a_quiet_note()
    {
        var result = await PlanAsync();

        var headline = VerdictLine.Headline(result, WeekScreen.From(result).Rows[0]);

        Assert.Equal("11.2 h dark", headline.Word);
        Assert.Equal("Broadband only for targets more than 43° from the Moon while it is up (80% lit, Moon-free 3.1 h).", headline.Sentence);
        Assert.Equal("No forecast: the astronomy only.", headline.Note);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task The_moon_wording_follows_the_per_target_rule_not_a_night_level_mode()
    {
        var result = await PlanAsync();
        var night = WeekScreen.From(result).Rows[0];

        // Moon down or too dim all night: both modes are open to every target.
        Assert.Equal("Narrowband and broadband possible.", VerdictLine.Headline(result, night with { MoonLimitsBroadband = false }).Sentence);
        // Up and lit all night: never "Narrowband only", since a target far enough from the Moon still takes broadband (#76).
        Assert.Equal("Broadband only for targets more than 43° from the Moon (80% lit).",
            VerdictLine.Headline(result, night with { MoonFreeHours = 0.0 }).Sentence);
    }

    [Fact]
    [Trait("Requirement", "COND-003")]
    public async Task Without_a_forecast_the_line_says_so_and_gives_the_astronomy_only()
    {
        var line = LineFor(await PlanAsync());

        Assert.StartsWith("No forecast: the astronomy only. 11.2 h dark, broadband only for targets more than 43° from the Moon while it is up (80% lit, Moon-free 3.1 h).", line);
        Assert.DoesNotContain("clear", line);
    }
}
