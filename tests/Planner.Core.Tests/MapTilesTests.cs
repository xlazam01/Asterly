using System.Net;
using System.Net.Http.Headers;
using Planner.Core;
using Planner.Engine;

namespace Planner.Core.Tests;

/// <summary>
/// The Site's map (#218): the OpenStreetMap tiles of the map in view, fetched one at a time with a User-Agent and kept in a cache by
/// their caching headers (at least 7 days), asked again conditionally when expired or on Reload map. All against a fake HTTP handler.
/// </summary>
public sealed class MapTilesTests : IDisposable
{
    private readonly string _cache = Directory.CreateTempSubdirectory("asterly-tiles-").FullName;
    private DateTimeOffset _now = new(2026, 11, 16, 20, 0, 0, TimeSpan.Zero);

    public void Dispose() => Directory.Delete(_cache, recursive: true);

    private static readonly Site Prague = new("home", 50.0755, 14.4378, 250, "Europe/Prague");

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = new();
        public int InFlight, MostInFlight;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            MostInFlight = Math.Max(MostInFlight, Interlocked.Increment(ref InFlight));
            await Task.Yield();
            Interlocked.Decrement(ref InFlight);
            return respond(request);
        }
    }

    private static HttpResponseMessage Png(TimeSpan? maxAge = null, string? etag = null)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(new byte[] { 0x89, 0x50, 0x4E, 0x47 }) { Headers = { ContentType = new("image/png") } },
        };
        if (maxAge is { } age)
            response.Headers.CacheControl = new CacheControlHeaderValue { MaxAge = age };
        if (etag is not null)
            response.Headers.ETag = new EntityTagHeaderValue(etag);
        return response;
    }

    private HttpMapTileSource Source(FakeHandler handler) => new(new HttpClient(handler), _cache, "Asterly/test", () => _now);

    [Fact]
    [Trait("Requirement", "MAP-001")]
    public void The_map_is_the_three_by_three_tiles_round_the_site_at_one_of_three_zooms()
    {
        var map = SiteMap.For(Prague);

        // Web Mercator at zoom 14: x = (lon + 180) / 360 * 2^14 = 8849.08, y = 5551.20 (the OpenStreetMap wiki's formula).
        Assert.Equal(9, map.Tiles.Count);
        Assert.Equal(14, map.Zoom);
        var middle = map.Tiles.Single(t => t is { Column: 1, Row: 1 });
        Assert.Equal((8849, 5551, 14), (middle.X, middle.Y, middle.Zoom));
        Assert.Equal((8848, 5550), (map.Tiles[0].X, map.Tiles[0].Y));
        Assert.Equal(256 + 0.0803 * 256, map.SiteX, 1);                                      // 276.6 px from the left of the block
        Assert.Equal(256 + 0.1982 * 256, map.SiteY, 1);                                      // 306.7 px from its top
        Assert.Equal("https://tile.openstreetmap.org/14/8849/5551.png", middle.Url);

        // Two zooms up the tile numbers are four times as large: 8849.08 * 4 = 35396.3, 5551.20 * 4 = 22204.8.
        var close = SiteMap.For(Prague, 16).Tiles.Single(t => t is { Column: 1, Row: 1 });
        Assert.Equal((35396, 22204), (close.X, close.Y));
        Assert.Equal(new[] { 12, 14, 16 }, SiteMap.Zooms);
    }

    [Fact]
    [Trait("Requirement", "MAP-001")]
    public async Task The_map_in_view_is_fetched_one_tile_at_a_time_with_the_user_agent_and_nothing_else()
    {
        var handler = new FakeHandler(_ => Png());
        var map = SiteMap.For(Prague);

        var (paths, problem) = await SiteMapLoad.ShownAsync(map, Source(handler));

        Assert.Null(problem);
        Assert.All(paths, p => Assert.True(File.Exists(p)));
        Assert.Equal(map.Tiles.Select(t => t.Url), handler.Requests.Select(r => r.RequestUri!.ToString()));
        Assert.Equal(1, handler.MostInFlight);
        Assert.All(handler.Requests, r =>
        {
            Assert.Equal("Asterly/test", r.Headers.UserAgent.ToString());
            Assert.Null(r.Headers.CacheControl);                                              // never no-cache
            Assert.False(r.Headers.Contains("Pragma"));
        });
    }

    [Fact]
    [Trait("Requirement", "MAP-001")]
    public async Task Loading_stops_at_the_first_failure_and_keeps_what_it_has()
    {
        var calls = 0;
        var handler = new FakeHandler(_ => ++calls == 3 ? new HttpResponseMessage(HttpStatusCode.Forbidden) : Png());

        var (paths, problem) = await SiteMapLoad.ShownAsync(SiteMap.For(Prague), Source(handler));

        Assert.Equal("OpenStreetMap answered 403 (Forbidden).", problem);
        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal(2, paths.Count(p => p is not null));
    }

    [Fact]
    [Trait("Requirement", "MAP-002")]
    public async Task A_tile_is_not_asked_again_inside_seven_days_even_when_its_headers_say_less()
    {
        var handler = new FakeHandler(_ => Png(maxAge: TimeSpan.FromHours(2)));
        var source = Source(handler);
        var tile = SiteMap.For(Prague).Tiles[4];
        Assert.Null(source.Cached(tile));

        var (path, _) = await source.GetAsync(tile);
        _now += TimeSpan.FromDays(6.9);
        var again = await source.GetAsync(tile);

        Assert.Equal(path, again.Path);
        Assert.Single(handler.Requests);
        Assert.Equal(new DateTimeOffset(2026, 11, 23, 20, 0, 0, TimeSpan.Zero), source.Meta(tile)!.Expires);
    }

    [Fact]
    [Trait("Requirement", "MAP-002")]
    public async Task A_longer_max_age_is_kept_to_and_an_expired_tile_is_asked_conditionally_and_kept_on_304()
    {
        var first = true;
        var handler = new FakeHandler(_ =>
        {
            if (!first)
                return new HttpResponseMessage(HttpStatusCode.NotModified) { Headers = { CacheControl = new() { MaxAge = TimeSpan.FromDays(10) } } };
            first = false;
            return Png(maxAge: TimeSpan.FromDays(10), etag: "\"abc\"");
        });
        var source = Source(handler);
        var tile = SiteMap.For(Prague).Tiles[0];

        await source.GetAsync(tile);
        _now += TimeSpan.FromDays(8);
        Assert.NotNull((await source.GetAsync(tile)).Path);
        Assert.Single(handler.Requests);                                                         // still inside the 10 days
        _now += TimeSpan.FromDays(3);
        var (path, problem) = await source.GetAsync(tile);

        Assert.Null(problem);
        Assert.Equal(source.Cached(tile), path);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("\"abc\"", handler.Requests[1].Headers.IfNoneMatch.Single().ToString());
        Assert.NotNull(handler.Requests[1].Headers.IfModifiedSince);
        Assert.Equal(_now + TimeSpan.FromDays(10), source.Meta(tile)!.Expires);                 // the 304's headers renew it
    }

    [Fact]
    [Trait("Requirement", "MAP-003")]
    public async Task Reload_asks_again_conditionally_for_kept_tiles_only()
    {
        var handler = new FakeHandler(r => r.Headers.IfNoneMatch.Count > 0 ? new HttpResponseMessage(HttpStatusCode.NotModified) : Png(etag: "\"v1\""));
        var source = Source(handler);
        await SiteMapLoad.ShownAsync(SiteMap.For(Prague, 14), source);
        handler.Requests.Clear();

        var (asked, problem) = await SiteMapLoad.ReloadAsync(Prague, source);

        // Only the nine tiles of zoom 14 were ever shown; zooms 12 and 16 are not fetched by a reload.
        Assert.Null(problem);
        Assert.Equal(9, asked);
        Assert.All(handler.Requests, r => Assert.Equal("\"v1\"", r.Headers.IfNoneMatch.Single().ToString()));
        Assert.All(handler.Requests, r => Assert.Contains("/14/", r.RequestUri!.ToString()));
    }

    [Fact]
    [Trait("Requirement", "MAP-003")]
    public async Task Reload_of_a_site_never_shown_asks_nothing()
    {
        var handler = new FakeHandler(_ => Png());

        Assert.Equal((0, (string?)null), await SiteMapLoad.ReloadAsync(Prague, Source(handler)));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    [Trait("Requirement", "MAP-002")]
    public async Task A_refusal_or_no_network_is_a_problem_in_words_and_a_kept_copy_stays()
    {
        var tile = SiteMap.For(Prague).Tiles[0];
        var refused = Source(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)));
        var offline = Source(new FakeHandler(_ => throw new HttpRequestException("no route")));

        Assert.Equal((null, "OpenStreetMap answered 403 (Forbidden)."), await refused.GetAsync(tile));
        Assert.Equal((null, "OpenStreetMap could not be reached: no route."), await offline.GetAsync(tile));
        Assert.Null(refused.Cached(tile));

        await Source(new FakeHandler(_ => Png())).GetAsync(tile);
        var (path, problem) = await offline.GetAsync(tile, revalidate: true);
        Assert.Equal(offline.Cached(tile), path);
        Assert.Equal("OpenStreetMap could not be reached: no route.", problem);
    }
}
