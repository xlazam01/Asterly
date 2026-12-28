using System.Net;
using Planner.Engine;
using Planner.Weather;

namespace Planner.Weather.Tests;

public sealed class OpenMeteoTests : IDisposable
{
    private const string UserAgent = "Asterly/0.1 github.com/xlazam01/Asterly";
    private static readonly Site Prague = new("home", 50.07554, 14.43777, 250.4, "Europe/Prague");

    // Shape of a live answer from api.open-meteo.com/v1/forecast with hourly cloud_cover(_low, _mid, _high) and the four models
    // (2026-11-16), cut to three hours: ICON-D2 has run out by the third, as it does after about two days.
    private const string Body = """
        { "latitude": 50.08787, "longitude": 14.475525, "utc_offset_seconds": 0, "timezone": "GMT", "elevation": 208.0,
          "hourly": {
            "time": ["2026-10-21T18:00", "2026-10-21T19:00", "2026-10-21T20:00"],
            "cloud_cover_ecmwf_ifs": [70, 73, 99], "cloud_cover_low_ecmwf_ifs": [11, 22, 5],
            "cloud_cover_mid_ecmwf_ifs": [9, 22, 98], "cloud_cover_high_ecmwf_ifs": [66, 64, 77],
            "cloud_cover_dwd_icon_d2_native": [99, 97, null], "cloud_cover_low_dwd_icon_d2_native": [24, 45, null],
            "cloud_cover_mid_dwd_icon_d2_native": [7, 74, null], "cloud_cover_high_dwd_icon_d2_native": [97, 75, null],
            "cloud_cover_dwd_icon_eu_native": [100, 100, 100], "cloud_cover_low_dwd_icon_eu_native": [63, 36, 50],
            "cloud_cover_mid_dwd_icon_eu_native": [37, 100, 100], "cloud_cover_high_dwd_icon_eu_native": [100, 100, 100],
            "cloud_cover_chmi_aladin_cz_1km": [99, 65, 99], "cloud_cover_low_chmi_aladin_cz_1km": [67, 6, 22],
            "cloud_cover_mid_chmi_aladin_cz_1km": [62, 26, 97], "cloud_cover_high_chmi_aladin_cz_1km": [90, 52, 86] } }
        """;

    private readonly string _cache = Path.Combine(Path.GetTempPath(), "asterly-models-" + Guid.NewGuid().ToString("N"));
    private DateTimeOffset _now = DateTimeOffset.Parse("2026-10-21T14:00:00Z");

    public void Dispose()
    {
        if (Directory.Exists(_cache))
            Directory.Delete(_cache, recursive: true);
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = new();
        public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Body) };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(Respond(request));
        }
    }

    private OpenMeteoClient Client(FakeHandler handler, bool cache = false) =>
        new(new HttpClient(handler), UserAgent, cache ? _cache : null, () => _now);

    [Fact]
    [Trait("Requirement", "COND-009")]
    public void Each_model_gets_its_own_hourly_cloud_and_an_hour_past_its_range_is_left_out()
    {
        var snapshot = OpenMeteoForecast.Parse(Body, OpenMeteoClient.Models, new DateTime(2026, 10, 21, 14, 0, 0, DateTimeKind.Utc));

        Assert.Equal(new[] { "ECMWF IFS 9 km", "DWD ICON-D2", "DWD ICON-EU", "CHMI Aladin CZ" }, snapshot.Models.Select(m => m.Model.Name));
        var ecmwf = snapshot.Models[0].Hours;
        Assert.Equal(new DateTime(2026, 10, 21, 18, 0, 0, DateTimeKind.Utc), ecmwf[0].HourStartUtc);
        Assert.Equal(DateTimeKind.Utc, ecmwf[0].HourStartUtc.Kind);
        Assert.Equal((70.0, 11.0, 9.0, 66.0), (ecmwf[0].Total, ecmwf[0].Low!.Value, ecmwf[0].Mid!.Value, ecmwf[0].High!.Value));
        Assert.Equal(2, snapshot.Models[1].Hours.Count);    // ICON-D2 ends after 19:00
        Assert.Equal(3, snapshot.Models[3].Hours.Count);
    }

    [Fact]
    [Trait("Requirement", "COND-009")]
    public void The_native_model_names_are_asked_for_since_the_others_end_on_2026_11_30()
    {
        Assert.Equal(new[] { "ecmwf_ifs", "dwd_icon_d2_native", "dwd_icon_eu_native", "chmi_aladin_cz_1km" }, OpenMeteoClient.Models.Select(m => m.Id));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{ \"latitude\": 50 }")]
    [InlineData("{ \"hourly\": { \"time\": [\"2026-10-21T18:00\"], \"cloud_cover_other_model\": [5] } }")]
    [InlineData("{ \"hourly\": { \"time\": [\"2026-10-21T18:00\"], \"cloud_cover_ecmwf_ifs\": [5, 6] } }")]
    [InlineData("{ \"hourly\": { \"time\": [\"2026-10-21T18:00\"], \"cloud_cover_ecmwf_ifs\": [140] } }")]
    [InlineData("{ \"hourly\": { \"time\": [\"tonight\"], \"cloud_cover_ecmwf_ifs\": [5] } }")]
    [InlineData("{ \"error\": true, \"reason\": \"The service is overloaded\" }")]
    [Trait("Requirement", "COND-009")]
    public void An_answer_that_is_not_a_model_cloud_forecast_is_refused(string json)
    {
        Assert.Throws<WeatherException>(() => OpenMeteoForecast.Parse(json, OpenMeteoClient.Models, DateTime.UtcNow));
    }

    [Fact]
    [Trait("Requirement", "COND-009")]
    public async Task One_request_names_the_application_and_asks_for_all_four_models_at_coordinates_rounded_to_a_hundredth()
    {
        var handler = new FakeHandler();

        var result = await Client(handler).GetAsync(Prague);

        Assert.NotNull(result.Snapshot);
        Assert.Null(result.Problem);
        Assert.Equal("Weather data by Open-Meteo.com", result.Attribution);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(UserAgent, string.Join(" ", request.Headers.GetValues("User-Agent")));
        var uri = request.RequestUri!.ToString();
        Assert.StartsWith("https://api.open-meteo.com/v1/forecast?latitude=50.08&longitude=14.44&", uri);
        Assert.Contains("hourly=cloud_cover,cloud_cover_low,cloud_cover_mid,cloud_cover_high", uri);
        Assert.Contains("models=ecmwf_ifs,dwd_icon_d2_native,dwd_icon_eu_native,chmi_aladin_cz_1km", uri);
        Assert.Contains("timezone=GMT", uri);
        Assert.DoesNotContain("apikey", uri);
    }

    [Fact]
    [Trait("Requirement", "COND-009")]
    public void A_user_agent_is_required()
    {
        Assert.Throws<ArgumentException>(() => new OpenMeteoClient(new HttpClient(), " "));
        Assert.Throws<ArgumentException>(() => new OpenMeteoClient(new HttpClient(), "Asterly\r\nX: y"));
    }

    [Fact]
    [Trait("Requirement", "COND-009")]
    public async Task An_answer_is_kept_for_an_hour_and_asked_for_again_after()
    {
        var handler = new FakeHandler();
        await Client(handler, cache: true).GetAsync(Prague);

        _now = _now.AddMinutes(59);
        var again = await Client(handler, cache: true).GetAsync(Prague);
        Assert.True(again.FromCache);
        Assert.Single(handler.Requests);

        _now = _now.AddMinutes(2);
        var later = await Client(handler, cache: true).GetAsync(Prague);
        Assert.False(later.FromCache);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    [Trait("Requirement", "COND-009")]
    public async Task Offline_an_answer_up_to_a_day_old_is_used_and_marked_kept_then_none()
    {
        var handler = new FakeHandler();
        await Client(handler, cache: true).GetAsync(Prague);
        handler.Respond = _ => throw new HttpRequestException("no route to host");

        _now = _now.AddHours(5);
        var offline = await Client(handler, cache: true).GetAsync(Prague);
        Assert.NotNull(offline.Snapshot);
        Assert.True(offline.Kept);
        Assert.Equal("network error: no route to host", offline.Problem);
        Assert.Equal(new DateTime(2026, 10, 21, 14, 0, 0, DateTimeKind.Utc), offline.Snapshot!.FetchedUtc);   // the time it was fetched

        _now = _now.AddHours(20);
        var stale = await Client(handler, cache: true).GetAsync(Prague);
        Assert.Null(stale.Snapshot);
        Assert.Equal("network error: no route to host", stale.Problem);
    }

    [Fact]
    [Trait("Requirement", "COND-009")]
    public async Task A_refusal_says_open_meteos_reason()
    {
        var handler = new FakeHandler
        {
            Respond = _ => new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new StringContent("""{ "error": true, "reason": "Daily API request limit exceeded." }""") },
        };

        var result = await Client(handler).GetAsync(Prague);

        Assert.Null(result.Snapshot);
        Assert.Equal("Open-Meteo refused the request: Daily API request limit exceeded.", result.Problem);
    }
}
