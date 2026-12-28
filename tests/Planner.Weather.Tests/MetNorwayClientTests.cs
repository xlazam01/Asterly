using System.Net;
using Planner.Engine;
using Planner.Weather;
using static Planner.Weather.Tests.Forecast;

namespace Planner.Weather.Tests;

public sealed class MetNorwayClientTests : IDisposable
{
    private const string UserAgent = "Asterly/0.1 github.com/xlazam01/Asterly";
    private static readonly Site Prague = new("home", 50.07554, 14.43777, 250.4, "Europe/Prague");
    private static readonly string Body = Json(new Step("2026-10-21T22:00:00Z"), new Step("2026-10-21T23:00:00Z"));

    private readonly string _cache = Path.Combine(Path.GetTempPath(), "asterly-weather-" + Guid.NewGuid().ToString("N"));
    private DateTimeOffset _now = DateTimeOffset.Parse("2026-10-21T06:00:00Z");

    public void Dispose()
    {
        if (Directory.Exists(_cache))
            Directory.Delete(_cache, recursive: true);
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = new();
        public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> Respond { get; set; } =
            (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            return Respond(request, ct);
        }
    }

    private static HttpResponseMessage Ok(string body, string? expires = null, string? lastModified = null)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
        if (expires is not null)
            response.Content.Headers.Expires = DateTimeOffset.Parse(expires);
        if (lastModified is not null)
            response.Content.Headers.LastModified = DateTimeOffset.Parse(lastModified);
        return response;
    }

    private MetNorwayClient Client(FakeHandler handler, bool cache = false, TimeSpan? timeout = null) =>
        new(new HttpClient(handler), UserAgent, cache ? _cache : null, () => _now, timeout);

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task The_request_carries_the_identifying_user_agent_and_rounded_coordinates()
    {
        var handler = new FakeHandler { Respond = (_, _) => Task.FromResult(Ok(Body)) };

        await Client(handler).GetAsync(Prague);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(UserAgent, Assert.Single(request.Headers.GetValues("User-Agent")));
        Assert.Equal("api.met.no", request.RequestUri!.Host);
        Assert.Equal("https", request.RequestUri.Scheme);
        Assert.Contains("lat=50.0755&lon=14.4378&altitude=250", request.RequestUri.Query);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Asterly/0.1\r\nX-Injected: yes")]
    [Trait("Requirement", "COND-006")]
    public void A_missing_user_agent_is_refused_before_any_request_is_made(string userAgent)
    {
        Assert.Throws<ArgumentException>(() => new MetNorwayClient(new HttpClient(new FakeHandler()), userAgent));
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task A_good_response_gives_a_snapshot_and_keeps_the_attribution()
    {
        var handler = new FakeHandler { Respond = (_, _) => Task.FromResult(Ok(Body)) };

        var result = await Client(handler).GetAsync(Prague);

        Assert.Null(result.Problem);
        Assert.Equal(2, result.Snapshot!.Hours.Count);
        Assert.Contains("MET Norway", result.Attribution);
        Assert.Contains("CC BY 4.0", result.Attribution);
        Assert.False(result.FromCache);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task The_attribution_is_present_even_when_the_fetch_fails()
    {
        var handler = new FakeHandler { Respond = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)) };

        var result = await Client(handler).GetAsync(Prague);

        Assert.Contains("MET Norway", result.Attribution);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "403")]
    [InlineData(HttpStatusCode.TooManyRequests, "429")]
    [InlineData(HttpStatusCode.InternalServerError, "500")]
    [Trait("Requirement", "COND-006")]
    public async Task An_error_status_gives_no_snapshot_and_no_exception(HttpStatusCode status, string code)
    {
        var handler = new FakeHandler { Respond = (_, _) => Task.FromResult(new HttpResponseMessage(status)) };

        var result = await Client(handler).GetAsync(Prague);

        Assert.Null(result.Snapshot);
        Assert.Contains(code, result.Problem);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task A_network_failure_gives_no_snapshot_and_no_exception()
    {
        var handler = new FakeHandler { Respond = (_, _) => throw new HttpRequestException("name resolution failed") };

        var result = await Client(handler).GetAsync(Prague);

        Assert.Null(result.Snapshot);
        Assert.Contains("name resolution failed", result.Problem);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task A_slow_service_times_out_with_no_snapshot()
    {
        var handler = new FakeHandler
        {
            Respond = async (_, ct) =>
            {
                await Task.Delay(Timeout.Infinite, ct);
                return new HttpResponseMessage(HttpStatusCode.OK);
            },
        };

        var result = await Client(handler, timeout: TimeSpan.FromMilliseconds(50)).GetAsync(Prague);

        Assert.Null(result.Snapshot);
        Assert.Contains("timed out", result.Problem);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task A_response_that_is_not_a_forecast_gives_no_snapshot_and_no_exception()
    {
        var handler = new FakeHandler { Respond = (_, _) => Task.FromResult(Ok("<html>maintenance</html>")) };

        var result = await Client(handler).GetAsync(Prague);

        Assert.Null(result.Snapshot);
        Assert.Contains("not valid JSON", result.Problem);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task Cancelling_by_the_caller_is_not_swallowed()
    {
        using var cts = new CancellationTokenSource();
        var handler = new FakeHandler
        {
            Respond = async (_, ct) =>
            {
                cts.Cancel();
                await Task.Delay(Timeout.Infinite, ct);
                return new HttpResponseMessage(HttpStatusCode.OK);
            },
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client(handler).GetAsync(Prague, cts.Token));
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task A_forecast_that_has_not_expired_is_served_from_the_cache_without_a_request()
    {
        var handler = new FakeHandler
        {
            Respond = (_, _) => Task.FromResult(Ok(Body, expires: "2026-10-21T06:30:00Z", lastModified: "2026-10-21T05:29:30Z")),
        };
        var client = Client(handler, cache: true);

        await client.GetAsync(Prague);
        _now = DateTimeOffset.Parse("2026-10-21T06:20:00Z");
        var second = await client.GetAsync(Prague);

        Assert.Single(handler.Requests);
        Assert.True(second.FromCache);
        Assert.Equal(2, second.Snapshot!.Hours.Count);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task An_expired_forecast_is_asked_for_again_with_if_modified_since_and_a_304_reuses_the_cache()
    {
        var calls = 0;
        var handler = new FakeHandler
        {
            Respond = (_, _) => Task.FromResult(++calls == 1
                ? Ok(Body, expires: "2026-10-21T06:30:00Z", lastModified: "2026-10-21T05:29:30Z")
                : new HttpResponseMessage(HttpStatusCode.NotModified)),
        };
        var client = Client(handler, cache: true);

        await client.GetAsync(Prague);
        _now = DateTimeOffset.Parse("2026-10-21T07:00:00Z");
        var second = await client.GetAsync(Prague);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(DateTimeOffset.Parse("2026-10-21T05:29:30Z"), handler.Requests[1].Headers.IfModifiedSince);
        Assert.Null(second.Problem);
        Assert.True(second.FromCache);
        Assert.Equal(2, second.Snapshot!.Hours.Count);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task A_damaged_cache_entry_is_ignored_and_the_forecast_is_fetched_afresh()
    {
        Directory.CreateDirectory(_cache);
        File.WriteAllText(
            Path.Combine(_cache, "met-50.0755-14.4378.json"),
            "{\"Expires\":\"2026-10-21T05:00:00+00:00\",\"LastModified\":\"2026-10-21T04:00:00+00:00\",\"Body\":\"{ truncated\"}");
        var handler = new FakeHandler { Respond = (_, _) => Task.FromResult(Ok(Body)) };

        var result = await Client(handler, cache: true).GetAsync(Prague);

        var request = Assert.Single(handler.Requests);
        Assert.Null(request.Headers.IfModifiedSince);
        Assert.Null(result.Problem);
        Assert.Equal(2, result.Snapshot!.Hours.Count);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task A_newer_forecast_after_expiry_replaces_the_cached_one()
    {
        var newer = Json(new Step("2026-10-21T22:00:00Z", Cloud: 95));
        var calls = 0;
        var handler = new FakeHandler
        {
            Respond = (_, _) => Task.FromResult(++calls == 1
                ? Ok(Body, expires: "2026-10-21T06:30:00Z", lastModified: "2026-10-21T05:29:30Z")
                : Ok(newer, expires: "2026-10-21T07:30:00Z", lastModified: "2026-10-21T06:59:00Z")),
        };
        var client = Client(handler, cache: true);

        await client.GetAsync(Prague);
        _now = DateTimeOffset.Parse("2026-10-21T07:00:00Z");
        var second = await client.GetAsync(Prague);

        Assert.False(second.FromCache);
        Assert.Equal(95, Assert.Single(second.Snapshot!.Hours).CloudCoverPercent);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task Without_a_cache_folder_every_call_asks_the_service()
    {
        var handler = new FakeHandler { Respond = (_, _) => Task.FromResult(Ok(Body, expires: "2026-10-21T09:00:00Z")) };
        var client = Client(handler);

        await client.GetAsync(Prague);
        await client.GetAsync(Prague);

        Assert.Equal(2, handler.Requests.Count);
    }
}
