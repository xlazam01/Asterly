using System.Net;
using Planner.Engine;
using Planner.Weather;

namespace Planner.Weather.Tests;

public sealed class SevenTimerTests : IDisposable
{
    private const string UserAgent = "Asterly/0.1 github.com/xlazam01/Asterly";
    private static readonly Site Prague = new("home", 50.07554, 14.43777, 250.4, "Europe/Prague");

    // Shape of a live answer from http://www.7timer.info/bin/api.pl?product=astro&output=json (2026-10-21).
    private const string Body = """
        { "product" : "astro" , "init" : "2026102112" , "dataseries" : [
          { "timepoint" : 3, "cloudcover" : 9, "seeing" : 4, "transparency" : 2, "lifted_index" : 6, "rh2m" : 8,
            "wind10m" : { "direction" : "NE", "speed" : 2 }, "temp2m" : 16, "prec_type" : "none" },
          { "timepoint" : 6, "cloudcover" : 9, "seeing" : 3, "transparency" : 8, "lifted_index" : 6, "rh2m" : 12,
            "wind10m" : { "direction" : "W", "speed" : 2 }, "temp2m" : 12, "prec_type" : "rain" },
          { "timepoint" : 9, "cloudcover" : 2, "seeing" : 1, "transparency" : 1, "lifted_index" : 15, "rh2m" : 13,
            "wind10m" : { "direction" : "W", "speed" : 4 }, "temp2m" : 9, "prec_type" : "none" } ] }
        """;

    private readonly string _cache = Path.Combine(Path.GetTempPath(), "asterly-seeing-" + Guid.NewGuid().ToString("N"));
    private DateTimeOffset _now = DateTimeOffset.Parse("2026-10-21T14:00:00Z");

    public void Dispose()
    {
        if (Directory.Exists(_cache))
            Directory.Delete(_cache, recursive: true);
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = new();
        public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.OK);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(Respond(request));
        }
    }

    private SevenTimerClient Client(FakeHandler handler, bool cache = false) =>
        new(new HttpClient(handler), UserAgent, cache ? _cache : null, () => _now);

    [Fact]
    [Trait("Requirement", "COND-006")]
    public void Each_three_hour_point_becomes_a_block_centred_on_its_time_with_the_seeing_and_transparency_levels()
    {
        var snapshot = SevenTimerForecast.Parse(Body);

        Assert.Equal(new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc), snapshot.IssuedUtc);
        Assert.Equal(3, snapshot.Points.Count);
        Assert.Equal(new DateTime(2026, 10, 21, 13, 30, 0, DateTimeKind.Utc), snapshot.Points[0].StartUtc);   // init + 3 h, centred
        Assert.Equal(new DateTime(2026, 10, 21, 16, 30, 0, DateTimeKind.Utc), snapshot.Points[0].EndUtc);
        Assert.Equal(snapshot.Points[0].EndUtc, snapshot.Points[1].StartUtc);                                  // the blocks join up
        Assert.Equal((4, 2), (snapshot.Points[0].Seeing, snapshot.Points[0].Transparency));
        Assert.Equal((1, 1), (snapshot.Points[2].Seeing, snapshot.Points[2].Transparency));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{ \"product\": \"astro\" }")]
    [InlineData("{ \"init\": \"2026102112\", \"dataseries\": [ null ] }")]
    [InlineData("{ \"init\": \"2026102112\", \"dataseries\": [ { \"timepoint\": 3, \"seeing\": 9, \"transparency\": 2 } ] }")]
    [InlineData("{ \"init\": \"2026102112\", \"dataseries\": [ { \"timepoint\": 3, \"seeing\": 2, \"transparency\": 0 } ] }")]
    [InlineData("{ \"init\": \"yesterday\", \"dataseries\": [ { \"timepoint\": 3, \"seeing\": 2, \"transparency\": 2 } ] }")]
    [Trait("Requirement", "COND-006")]
    public void An_answer_that_is_not_a_seeing_forecast_is_refused(string json)
    {
        Assert.Throws<WeatherException>(() => SevenTimerForecast.Parse(json));
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task The_request_goes_over_https_names_the_application_and_sends_coordinates_rounded_to_a_hundredth_of_a_degree()
    {
        var handler = new FakeHandler { Respond = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Body) } };

        var result = await Client(handler).GetAsync(Prague);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(UserAgent, Assert.Single(request.Headers.GetValues("User-Agent")));
        Assert.Equal("https", request.RequestUri!.Scheme);
        Assert.Equal("www.7timer.info", request.RequestUri.Host);
        Assert.Equal("/bin/api.pl", request.RequestUri.AbsolutePath);
        Assert.Contains("lon=14.44&lat=50.08&product=astro&output=json", request.RequestUri.Query);
        Assert.NotNull(result.Snapshot);
        Assert.Contains("7Timer", result.Attribution);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task A_forecast_is_kept_for_three_hours_and_then_fetched_again()
    {
        var handler = new FakeHandler { Respond = _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Body) } };
        var client = Client(handler, cache: true);

        await client.GetAsync(Prague);
        _now = _now.AddHours(2.9);
        var cached = await client.GetAsync(Prague);
        Assert.Single(handler.Requests);
        Assert.True(cached.FromCache);

        _now = _now.AddHours(0.2);
        await client.GetAsync(Prague);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task A_failed_request_is_a_result_with_the_reason_not_an_exception()
    {
        var handler = new FakeHandler { Respond = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) };

        var result = await Client(handler).GetAsync(Prague);

        Assert.Null(result.Snapshot);
        Assert.Equal("7Timer! answered 503 Service Unavailable", result.Problem);
    }
}
