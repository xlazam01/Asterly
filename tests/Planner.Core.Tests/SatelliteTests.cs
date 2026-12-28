using System.Net;
using Planner.Core;
using Planner.Engine;
using Planner.Weather;
using SkiaSharp;

namespace Planner.Core.Tests;

/// <summary>
/// The satellite (#457): EUMETView's pictures round the Site, fetched one at a time with a User-Agent and kept by their time; the cloud
/// mask read round the Site; and the check of the satellite's cloud against the forecast. All against a fake HTTP handler.
/// </summary>
public sealed class SatelliteTests : IDisposable
{
    private readonly string _cache = Directory.CreateTempSubdirectory("asterly-sat-").FullName;
    private readonly TestData _fixture = new();
    private DateTimeOffset _now = new(2026, 11, 28, 13, 40, 0, TimeSpan.Zero);

    public void Dispose()
    {
        Directory.Delete(_cache, recursive: true);
        _fixture.Dispose();
    }

    private static readonly Site Home = new("home", 50.0755, 14.4378, 250, "Europe/Prague");

    private const string Capabilities = """
        <WMS_Capabilities><Capability><Layer><Layer queryable="1"><Name>rgb_geocolour</Name>
        <Dimension name="time" default="2026-11-28T13:10:00Z" units="ISO8601" nearestValue="1">2024-09-23T00:00:00.000Z/2026-11-28T13:10:00.000Z/PT10M</Dimension>
        </Layer></Layer></Capability></WMS_Capabilities>
        """;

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

    private static HttpResponseMessage Answer(HttpRequestMessage request)
    {
        if (request.RequestUri!.Query.Contains("GetCapabilities"))
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Capabilities) };
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(new byte[] { 0x89, 0x50, 0x4E, 0x47 }) { Headers = { ContentType = new("image/png") } },
        };
    }

    private HttpSatelliteSource Source(FakeHandler handler) => new(new HttpClient(handler), _cache, "Asterly/test", () => _now);

    [Fact]
    [Trait("Requirement", "SAT-001")]
    public void The_loop_box_is_round_the_Site_in_web_mercator_and_the_Site_sits_in_its_middle()
    {
        var box = SatelliteBox.Around(Home);

        Assert.Equal(46.8755, box.South, 9);
        Assert.Equal(8.9378, box.West, 9);
        Assert.Equal(53.2755, box.North, 9);
        Assert.Equal(19.9378, box.East, 9);
        Assert.Equal((640, 520), (box.Width, box.Height));
        // x = lon * 20037508.34 / 180, y = ln(tan((90 + lat) / 2)) * 6378137 (EPSG:3857), worked out by hand in Python.
        var parts = box.Bbox.Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        Assert.Equal(994951.34, parts[0], 1);
        Assert.Equal(5921776.13, parts[1], 1);
        Assert.Equal(2219465.74, parts[2], 1);
        Assert.Equal(7034121.44, parts[3], 1);
        var (x, y) = box.Place(Home.LatitudeDeg, Home.LongitudeDeg);
        Assert.Equal(0.5, x, 6);
        Assert.Equal(0.5167, y, 4);                              // Mercator stretches the north: the Site sits a little below the middle

        var url = SatelliteWms.MapUrl(SatelliteLayer.GeoColour.Name, box, new DateTime(2026, 11, 28, 13, 10, 0, DateTimeKind.Utc), false);
        Assert.StartsWith("https://view.eumetsat.int/geoserver/wms?service=WMS&version=1.3.0&request=GetMap&layers=mtg_fd%3Argb_geocolour", url);
        Assert.Contains("&crs=EPSG:3857&bbox=", url);
        Assert.EndsWith("&width=640&height=520&time=2026-11-28T13:10:00Z", url);
        Assert.Equal("https://view.eumetsat.int/geoserver/mtg_fd/rgb_geocolour/ows?service=WMS&version=1.3.0&request=GetCapabilities",
            SatelliteLayer.GeoColour.CapabilitiesUrl);
        Assert.Equal("Contains modified EUMETSAT Meteosat data 2026", SatelliteWms.Attribution(2026));
    }

    [Fact]
    [Trait("Requirement", "SAT-001")]
    public void The_newest_frame_is_the_end_of_the_layers_time_extent_and_the_loop_steps_back_three_hours()
    {
        Assert.Equal(new DateTime(2026, 11, 28, 13, 10, 0, DateTimeKind.Utc), SatelliteWms.LatestFrom(Capabilities));
        Assert.Equal(new DateTime(2026, 11, 28, 13, 15, 0, DateTimeKind.Utc),
            SatelliteWms.LatestFrom("""<Dimension name="time" default="2026-11-28T13:15:00Z" units="ISO8601"></Dimension>"""));
        Assert.Null(SatelliteWms.LatestFrom("<WMS_Capabilities />"));

        var times = SatelliteWms.FrameTimes(new DateTime(2026, 11, 28, 13, 10, 0, DateTimeKind.Utc), 10, SatelliteLoad.LoopSpan);
        Assert.Equal(19, times.Count);                                                   // 10:10 to 13:10 every 10 min
        Assert.Equal(new DateTime(2026, 11, 28, 10, 10, 0, DateTimeKind.Utc), times[0]);
        Assert.Equal(new DateTime(2026, 11, 28, 13, 10, 0, DateTimeKind.Utc), times[^1]);
        Assert.Equal(5, SatelliteWms.FrameTimes(times[^1], 15, SatelliteLoad.SpotSpan).Count);   // the check's hour of the cloud mask
    }

    [Fact]
    [Trait("Requirement", "SAT-001")]
    public async Task Frames_are_fetched_one_at_a_time_with_the_user_agent_and_a_kept_frame_is_never_asked_again()
    {
        var handler = new FakeHandler(Answer);
        var source = Source(handler);
        var box = SatelliteBox.Around(Home);

        var (frames, problem) = await SatelliteLoad.LoopAsync(source, SatelliteLayer.GeoColour, box, SatelliteLoad.LoopSpan);

        Assert.Null(problem);
        Assert.Equal(19, frames.Count);
        Assert.All(frames, f => Assert.NotNull(f.Path));
        Assert.All(frames, f => Assert.StartsWith(_cache, f.Path));
        Assert.Equal(20, handler.Requests.Count);                                         // the times once, then 19 frames
        Assert.Equal(1, handler.MostInFlight);
        Assert.All(handler.Requests, r => Assert.Equal("Asterly/test", r.Headers.UserAgent.ToString()));
        // The newest frame first, so it is there even when a later request fails.
        Assert.Contains("time=2026-11-28T13:10:00Z", handler.Requests[1].RequestUri!.Query);

        handler.Requests.Clear();
        (frames, _) = await SatelliteLoad.LoopAsync(source, SatelliteLayer.GeoColour, box, SatelliteLoad.LoopSpan);
        Assert.Single(handler.Requests);                                                  // only the times: every frame is kept
        Assert.All(frames, f => Assert.NotNull(f.Path));
    }

    [Fact]
    [Trait("Requirement", "SAT-001")]
    public async Task The_load_stops_at_the_first_failure_and_says_so()
    {
        var pictures = 0;
        var handler = new FakeHandler(r => r.RequestUri!.Query.Contains("GetCapabilities") || ++pictures <= 2
            ? Answer(r)
            : new HttpResponseMessage(HttpStatusCode.BadGateway) { ReasonPhrase = "Bad Gateway" });

        var (frames, problem) = await SatelliteLoad.LoopAsync(Source(handler), SatelliteLayer.GeoColour, SatelliteBox.Around(Home), SatelliteLoad.LoopSpan);

        Assert.Equal("EUMETView answered 502 (Bad Gateway).", problem);
        Assert.Equal(4, handler.Requests.Count);                                          // times, two frames, the failing one, nothing more
        Assert.Equal(2, frames.Count(f => f.Path is not null));
        Assert.NotNull(frames[^1].Path);                                                  // the newest
    }

    [Fact]
    [Trait("Requirement", "SAT-001")]
    public async Task Frames_older_than_a_day_are_removed_and_the_borders_are_kept()
    {
        var handler = new FakeHandler(Answer);
        var source = Source(handler);
        var box = SatelliteBox.Around(Home);
        var (frame, _) = await source.GetAsync(SatelliteLayer.GeoColour.Name, box, new DateTime(2026, 11, 28, 13, 10, 0, DateTimeKind.Utc), false);
        var (borders, _) = await source.GetAsync(SatelliteWms.Borders, box, null, true);
        File.SetLastWriteTimeUtc(frame!, _now.UtcDateTime.AddHours(-25));
        File.SetLastWriteTimeUtc(borders!, _now.UtcDateTime.AddDays(-30));

        Assert.Equal(1, source.Prune());
        Assert.False(File.Exists(frame));
        Assert.True(File.Exists(borders));
        Assert.Contains("transparent=true", handler.Requests[^1].RequestUri!.Query);
    }

    private static string MaskPicture(string folder, Func<int, int, SKColor> colour, int size = 24)
    {
        using var bitmap = new SKBitmap(size, size);
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
                bitmap.SetPixel(x, y, colour(x, y));
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".png");
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    [Fact]
    [Trait("Requirement", "SAT-003")]
    public void The_cloud_mask_is_read_as_the_share_of_cloud_in_the_circle_round_the_Site()
    {
        // The layer's colours: white cloud, green clear land, blue clear sea; smoothed edges count by the nearer one; dark is no data.
        Assert.Equal(1, CloudMaskReader.Classify(255, 255, 255));
        Assert.Equal(1, CloudMaskReader.Classify(247, 247, 255));
        Assert.Equal(0, CloudMaskReader.Classify(0, 192, 0));
        Assert.Equal(0, CloudMaskReader.Classify(0, 0, 255));
        Assert.Equal(0, CloudMaskReader.Classify(119, 221, 119));
        Assert.Null(CloudMaskReader.Classify(0, 0, 0));

        var time = new DateTime(2026, 11, 28, 13, 15, 0, DateTimeKind.Utc);
        // The left half cloud, the right half clear land: half the circle is cloud.
        var half = CloudMaskReader.Read(MaskPicture(_cache, (x, _) => x < 12 ? SKColors.White : new SKColor(0, 192, 0)), time)!;
        Assert.Equal(0.5, half.CloudShare, 2);
        Assert.Equal(time, half.TimeUtc);
        // Cloud only in the corners, outside the circle: the spot is clear.
        var corners = CloudMaskReader.Read(MaskPicture(_cache, (x, y) => (x < 3 || x > 20) && (y < 3 || y > 20) ? SKColors.White : new SKColor(0, 192, 0)), time)!;
        Assert.Equal(0.0, corners.CloudShare);
        Assert.InRange(corners.Pixels, 400, 460);                                         // pi * 12^2 = 452
        // No data at all: no sample.
        Assert.Null(CloudMaskReader.Read(MaskPicture(_cache, (_, _) => SKColors.Black), time));
    }

    private sealed class Fixed(WeatherResult result) : IWeatherSource
    {
        public Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    private async Task<PlanResult> PlanAsync(double cloud, DateTime? firstHourUtc = null)
    {
        var hours = Enumerable.Range(0, 3 * 24).Select(h =>
            new HourlyConditions((firstHourUtc ?? new DateTime(2026, 10, 21, 8, 0, 0, DateTimeKind.Utc)).AddHours(h), cloud, 5, 60, 2)).ToList();
        var forecast = new WeatherResult(new ConditionsSnapshot(hours, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc)), null, MetNorwayClient.Attribution, false);
        return await new PlanService(new Fixed(forecast)).RunAsync(new PlanRequest(
            _fixture.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue(), UseWeather: true));
    }

    private static CloudSample At(int hour, int minute, double share) =>
        new(new DateTime(2026, 10, 21, hour, minute, 0, DateTimeKind.Utc), share, 450);

    private static readonly DateTimeOffset Evening = new(2026, 10, 21, 19, 40, 0, TimeSpan.Zero);

    [Fact]
    [Trait("Requirement", "SAT-004")]
    public async Task The_check_says_when_the_satellite_sees_cloud_the_forecast_called_clear()
    {
        var result = await PlanAsync(cloud: 10);
        var samples = new[] { At(18, 30, 0.1), At(18, 45, 0.2), At(19, 0, 0.4), At(19, 15, 0.8) };

        var check = SatelliteCheck.From(samples, result, Evening)!;

        Assert.Equal(new DateTime(2026, 10, 21, 19, 15, 0, DateTimeKind.Utc), check.TimeUtc);
        Assert.Equal((0.8, 10.0, true, false), (check.CloudShare, check.ForecastCloudPercent!.Value, check.ForecastClear!.Value, check.SatelliteClear));
        Assert.True(check.Disagrees);
        Assert.Equal("clouding over", check.Trend);
        Assert.Equal(25, check.AgeMinutes);
        Assert.Equal(2, check.Score);
        Assert.Equal("Satellite 21:15 (25 min ago): 80 % cloud within 20 km, clouding over. Forecast 10 %, clear: they disagree.",
            check.Text("Europe/Prague"));
    }

    [Fact]
    [Trait("Requirement", "SAT-004")]
    public async Task A_clear_satellite_agrees_with_a_clear_forecast_and_a_cloudy_one_with_a_cloudy_forecast()
    {
        var clear = SatelliteCheck.From(new[] { At(19, 0, 0.1), At(19, 15, 0.05) }, await PlanAsync(cloud: 5), Evening)!;
        Assert.False(clear.Disagrees);
        Assert.Equal("steady", clear.Trend);
        Assert.Equal(10, clear.Score);
        Assert.EndsWith("Forecast 5 %, clear: they agree.", clear.Text("Europe/Prague"));

        var better = SatelliteCheck.From(new[] { At(18, 15, 0.9), At(19, 15, 0.1) }, await PlanAsync(cloud: 90), Evening)!;
        Assert.True(better.Disagrees);
        Assert.Equal("clearing", better.Trend);
        Assert.EndsWith("Forecast 90 %, not clear: they disagree.", better.Text("Europe/Prague"));

        Assert.Null(SatelliteCheck.From(Array.Empty<CloudSample>(), null, Evening));
        Assert.EndsWith("No forecast for that hour.", SatelliteCheck.From(new[] { At(19, 15, 0.5) }, null, Evening)!.Text("Europe/Prague"));
    }

    [Fact]
    [Trait("Requirement", "SAT-004")]
    public async Task A_sample_just_before_the_forecast_starts_is_compared_with_its_first_hour()
    {
        // Asked at 20:10Z, MET Norway starts at 20:00Z while the newest mask is from 19:45Z.
        var now = new DateTimeOffset(2026, 10, 21, 20, 10, 0, TimeSpan.Zero);
        var result = await PlanAsync(cloud: 10, firstHourUtc: new DateTime(2026, 10, 21, 20, 0, 0, DateTimeKind.Utc));

        var check = SatelliteCheck.From(new[] { At(19, 30, 0.8), At(19, 45, 0.8) }, result, now)!;
        Assert.True(check.Disagrees);
        Assert.EndsWith("Forecast 10 % for 22:00, clear: they disagree.", check.Text("Europe/Prague"));
        Assert.EndsWith("forecast said clear", check.Signal()!.Detail);

        // An hour or more before the first hour there is nothing to compare with.
        var early = SatelliteCheck.From(new[] { At(19, 0, 0.8) }, result, now)!;
        Assert.Null(early.ForecastClear);
        Assert.EndsWith("No forecast for that hour.", early.Text("Europe/Prague"));
    }

    [Fact]
    [Trait("Requirement", "SAT-005")]
    public async Task Todays_sky_now_signal_is_shown_only_while_the_frame_is_fresh_and_changes_nothing_in_the_plan()
    {
        var result = await PlanAsync(cloud: 10);
        var verdict = result.Plan.Conditions.Verdict;
        var check = SatelliteCheck.From(new[] { At(19, 0, 0.4), At(19, 15, 0.8) }, result, Evening)!;

        var signal = check.Signal()!;
        Assert.Equal("Sky now", signal.Label);
        Assert.Equal(2, signal.Value);
        Assert.Equal(SignalLevel.Red, signal.Level);
        Assert.Equal("satellite 80 % cloud, 25 min ago, clouding over; forecast said clear", signal.Detail);
        Assert.Same(verdict, result.Plan.Conditions.Verdict);                              // display only: the plan is not touched

        // A frame more than 90 minutes old is not "now".
        Assert.Null(SatelliteCheck.From(new[] { At(19, 15, 0.8) }, result, Evening.AddMinutes(70))!.Signal());

        // The signal belongs to tonight's plan (the night under way or the next), not another night's.
        Assert.True(SatelliteCheck.AppliesTo(result, Evening));
        Assert.False(SatelliteCheck.AppliesTo(result, Evening.AddDays(1)));
        Assert.False(SatelliteCheck.AppliesTo(result, Evening.AddDays(-2)));
    }
}
