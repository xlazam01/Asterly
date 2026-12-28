using System.Net;
using Planner.Engine;

namespace Planner.Core.Tests;

public sealed class CutoutTests : IDisposable
{
    private readonly TestData _fixture = new();
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "asterly-cutouts-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        _fixture.Dispose();
        if (Directory.Exists(_cache))
            Directory.Delete(_cache, recursive: true);
    }

    private async Task<PlanResult> PlanAsync(string? rig = "main")
    {
        var request = new PlanRequest(
            _fixture.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), rig, _fixture.WriteCatalogue());
        return await new PlanService().RunAsync(request);
    }

    // ---- the request ------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "UI-002")]
    public void The_url_has_the_hips2fits_parameters_in_a_fixed_order()
    {
        var request = new CutoutRequest(10.6847, 41.2692, 1.5, 1800, 1200, 55);

        Assert.Equal(
            "https://alasky.cds.unistra.fr/hips-image-services/hips2fits?hips=CDS%2FP%2FDSS2%2Fcolor&width=1800&height=1200"
            + "&projection=TAN&coordsys=icrs&ra=10.6847&dec=41.2692&fov=1.5&rotation_angle=55&format=jpg",
            request.Url(CutoutRequest.PrimaryHost));
        Assert.StartsWith("https://alaskybis.cds.unistra.fr/", request.Url(CutoutRequest.MirrorHost));
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public void The_skyview_url_asks_for_the_same_field_north_up()
    {
        var request = new CutoutRequest(10.6847, 41.2692, 3.0, 1800, 1200, 0);

        // #295: NASA SkyView, the fallback; the width and height in degrees from the larger side and the pixel shape. Square-root
        // scaling, as the default log scaling washes the sky out to light grey.
        Assert.Equal(
            "https://skyview.gsfc.nasa.gov/current/cgi/runquery.pl?Survey=DSS2%20Red&Position=10.6847,41.2692&Coordinates=J2000"
            + "&Projection=Tan&Pixels=1800,1200&Size=3,2&Scaling=Sqrt&Return=JPEG",
            request.SkyViewUrl());
        Assert.Equal((2.0, 3.0), new CutoutRequest(0, 0, 3.0, 1200, 1800, 0).SizeDeg);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public void The_cache_key_differs_when_anything_that_changes_the_picture_differs()
    {
        var baseRequest = new CutoutRequest(10.6847, 41.2692, 1.5, 1800, 1200, 55);

        Assert.Equal(baseRequest.CacheKey, new CutoutRequest(10.6847, 41.2692, 1.5, 1800, 1200, 55).CacheKey);
        foreach (var other in new[]
        {
            baseRequest with { RaDeg = 10.7 }, baseRequest with { DecDeg = 41.3 }, baseRequest with { FovDeg = 1.6 },
            baseRequest with { WidthPx = 900 }, baseRequest with { RotationDeg = 56 },
        })
            Assert.NotEqual(baseRequest.CacheKey, other.CacheKey);

        Assert.Matches("^[0-9a-f]{64}$", baseRequest.CacheKey);   // safe as a file name
    }

    // ---- planning a cutout for a pick ---------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task A_single_frame_cutout_is_twice_the_rigs_field_north_up()
    {
        var result = await PlanAsync();
        var pick = result.Plan.Picks.Single(p => p.Target.Id == "NGC0224");

        var plan = CutoutPlan.For(result, pick);

        Assert.Null(plan.Unavailable);
        var request = plan.Request!;
        Assert.Equal(10.68458, request.RaDeg, 4);          // 00:42:44.3 of the catalogue
        Assert.Equal(41.26917, request.DecDeg, 4);         // +41:16:09
        Assert.Equal(2.9919, request.FovDeg, 3);           // twice the 23.5 mm side at 900 mm, so the frame can move and turn on it (#58)
        Assert.Equal((1800, 1203), (request.WidthPx, request.HeightPx));
        Assert.Equal(0.0, request.RotationDeg, 6);         // #295: north up and east left, as NINA's Framing Assistant
        Assert.Empty(plan.Frames);
        Assert.Contains("Survey image: DSS2 colour, 2.99 x 2.00 degrees around the 1.50 x 1.00 degree frame, north up", plan.Caption);
    }

    // ---- placing and turning the frame on the picture (#58) -------------------------------------------------------------

    private async Task<(Pick Pick, CutoutPlan Plan)> SingleFrameAsync()
    {
        var result = await PlanAsync();
        var pick = result.Plan.Picks.Single(p => p.Target.Id == "NGC0224");
        return (pick, CutoutPlan.For(result, pick));
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public async Task At_camera_angle_0_the_frame_lies_across_the_middle_as_nina_draws_it()
    {
        var (_, plan) = await SingleFrameAsync();

        // NINA's 0 degrees: the long side east-west, so across a north-up picture.
        var outline = plan.Sky!.Outline(new FramePlacement(0, 0, 0));

        Assert.Equal(4, outline.Count);
        Assert.Equal(0.25, outline.Min(p => p.X), 6);
        Assert.Equal(0.75, outline.Max(p => p.X), 6);
        // The picture's height is a whole number of pixels, so it is twice the short side to a few hundredths of a percent.
        Assert.Equal(0.25, outline.Min(p => p.Y), 3);
        Assert.Equal(0.75, outline.Max(p => p.Y), 3);
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public async Task A_quarter_turn_stands_the_frame_upright_and_half_a_turn_looks_the_same()
    {
        var (_, plan) = await SingleFrameAsync();
        var sky = plan.Sky!;

        var upright = sky.Outline(new FramePlacement(0, 0, 90));

        // The long side (1.50 degrees) now runs down the picture (2.00 degrees tall), the short one (1.00) across it (2.99 wide).
        Assert.Equal(sky.FrameShortDeg / sky.WidthDeg, upright.Max(p => p.X) - upright.Min(p => p.X), 6);
        Assert.Equal(sky.FrameLongDeg / sky.HeightDeg, upright.Max(p => p.Y) - upright.Min(p => p.Y), 6);
        var flipped = sky.Outline(new FramePlacement(0, 0, 180));
        Assert.Equal(0.25, flipped.Min(p => p.X), 6);
        Assert.Equal(0.75, flipped.Max(p => p.Y), 3);
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public async Task The_computed_frame_for_m31_leans_with_the_galaxy_on_the_north_up_picture()
    {
        var (pick, plan) = await SingleFrameAsync();

        // Camera angle 125 (long side at position angle 35): from the centre, the long side runs up and to the east (left),
        // 35 degrees off north, as M31 lies in NINA's Framing Assistant.
        var outline = plan.Sky!.Outline(new FramePlacement(0, 0, FrameAim.ComputedCameraAngleDeg(pick)));
        var edges = outline.Select((p, i) => (From: p, To: outline[(i + 1) % 4])).ToList();
        var (from, to) = edges.MaxBy(e => Math.Pow((e.To.X - e.From.X) * plan.Sky.WidthDeg, 2) + Math.Pow((e.To.Y - e.From.Y) * plan.Sky.HeightDeg, 2));
        var dx = (to.X - from.X) * plan.Sky.WidthDeg;
        var dy = (to.Y - from.Y) * plan.Sky.HeightDeg;
        if (dy > 0)
            (dx, dy) = (-dx, -dy);                          // point it upwards
        Assert.Equal(35.0, Math.Atan2(-dx, -dy) * 180 / Math.PI, 3);
        Assert.Equal(0.0, plan.Target!.TiltDeg - (35.0 - 90.0), 6);   // the galaxy's ellipse along the same line
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public async Task North_and_east_on_the_picture_turn_with_it_as_the_compass_shows()
    {
        var (_, plan) = await SingleFrameAsync();
        var sky = plan.Sky!;
        var r = plan.Request!.RotationDeg * Math.PI / 180.0;

        // The compass draws north at (-sin r, -cos r) and east at (-cos r, sin r) on the screen (SurveyImageView).
        var north = sky.ToPicture(0, 30);
        Assert.Equal(-Math.Sin(r) * 0.5 / sky.WidthDeg, north.X - 0.5, 6);
        Assert.Equal(-Math.Cos(r) * 0.5 / sky.HeightDeg, north.Y - 0.5, 6);
        var east = sky.ToPicture(30, 0);
        Assert.Equal(-Math.Cos(r) * 0.5 / sky.WidthDeg, east.X - 0.5, 6);
        Assert.Equal(Math.Sin(r) * 0.5 / sky.HeightDeg, east.Y - 0.5, 6);
    }

    [Theory]
    [InlineData(0.5, 0.5)]
    [InlineData(0.1, 0.8)]
    [InlineData(0.9, 0.05)]
    [Trait("Requirement", "FRAME-007")]
    public async Task A_point_on_the_picture_is_an_offset_from_the_target_and_back(double x, double y)
    {
        var (_, plan) = await SingleFrameAsync();
        var sky = plan.Sky!;

        var (east, north) = sky.ToOffset(new FramePoint(x, y));
        var back = sky.ToPicture(east, north);

        Assert.Equal(x, back.X, 9);
        Assert.Equal(y, back.Y, 9);
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public async Task A_moved_frame_is_drawn_around_its_new_centre()
    {
        var (pick, plan) = await SingleFrameAsync();
        var sky = plan.Sky!;

        var outline = sky.Outline(new FramePlacement(20, -10, FrameAim.ComputedCameraAngleDeg(pick)));
        var centre = sky.ToPicture(20, -10);

        Assert.Equal(centre.X, outline.Average(p => p.X), 9);
        Assert.Equal(centre.Y, outline.Average(p => p.Y), 9);
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public async Task A_mosaic_has_no_frame_to_place()
    {
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "projects"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "projects", "andromeda.json"), """
            { "schemaVersion": 1, "name": "andromeda", "target": "NGC0224", "state": "active", "framing": "mosaic" }
            """);
        var result = await PlanAsync();

        Assert.Null(CutoutPlan.For(result, result.Plan.Picks.Single(p => p.Target.Id == "NGC0224")).Sky);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task There_is_no_cutout_without_a_rig_or_for_the_moon()
    {
        var withoutRig = await PlanAsync(rig: null);
        Assert.Equal(
            "No survey image: it needs a Rig for the field of view.",
            CutoutPlan.For(withoutRig, withoutRig.Plan.Picks.First(p => p.Target.Id == "NGC0224")).Unavailable);

        var result = await PlanAsync();
        var moon = result.Plan.Picks.FirstOrDefault(p => p.Target.Kind == TargetKind.Moon);
        if (moon is not null)
            Assert.Equal("No survey image for the Moon: it moves across the sky.", CutoutPlan.For(result, moon).Unavailable);
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public async Task A_mosaic_cutout_covers_every_panel_and_outlines_each_one()
    {
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "projects"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "projects", "andromeda.json"), """
            { "schemaVersion": 1, "name": "andromeda", "target": "NGC0224", "state": "active", "framing": "mosaic" }
            """);
        var result = await PlanAsync();
        var pick = result.Plan.Picks.Single(p => p.Target.Id == "NGC0224");
        var mosaic = pick.Mosaic!;

        var plan = CutoutPlan.For(result, pick);

        Assert.Equal(mosaic.Panels.Count, plan.Frames.Count);
        var corners = plan.Frames.SelectMany(f => f).ToList();
        Assert.All(plan.Frames, f => Assert.Equal(4, f.Count));
        Assert.All(corners, c => { Assert.InRange(c.X, 0.0, 1.0); Assert.InRange(c.Y, 0.0, 1.0); });
        // #295: north up with room around the turned grid; the grid is centred and fills the picture to the margin on one side.
        Assert.Equal(0.0, plan.Request!.RotationDeg, 6);
        Assert.Equal(0.5, corners.Average(c => c.X), 3);
        Assert.Equal(0.5, corners.Average(c => c.Y), 3);
        var spanX = corners.Max(c => c.X) - corners.Min(c => c.X);
        var spanY = corners.Max(c => c.Y) - corners.Min(c => c.Y);
        Assert.Equal(1 / CutoutPlan.MosaicMargin, Math.Max(spanX, spanY), 2);
        // Each numbered outline sits where its panel's coordinates are on the north-up picture (east to the left), so the
        // number on the picture is the panel the export points the telescope at.
        var (width, height) = plan.Request.SizeDeg;
        for (var i = 0; i < mosaic.Panels.Count; i++)
        {
            var panel = mosaic.Panels[i];
            var east = (panel.RaHours - mosaic.CenterRaHours) * 15 * Math.Cos(mosaic.CenterDecDeg * Math.PI / 180);
            var north = panel.DecDeg - mosaic.CenterDecDeg;
            Assert.Equal(0.5 - east / width, plan.Frames[i].Average(c => c.X), tolerance: 0.01);
            Assert.Equal(0.5 - north / height, plan.Frames[i].Average(c => c.Y), tolerance: 0.01);
        }

        Assert.Contains($"{mosaic.Columns} x {mosaic.Rows} mosaic", plan.Caption);
        Assert.Equal(mosaic.CenterRaHours * 15.0, plan.Request.RaDeg, 6);
    }

    // ---- fetching and caching -----------------------------------------------------------------------------------------

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void The_sky_under_a_point_of_the_picture_is_the_centre_in_the_middle_and_west_to_the_right()
    {
        var request = new CutoutRequest(10.0, 40.0, 2.0, 1800, 900, 0);
        var (ra, dec) = CutoutPlan.SkyAt(request, new FramePoint(0.5, 0.5));
        Assert.Equal(10.0 / 15.0, ra, 9);
        Assert.Equal(40.0, dec, 9);

        // A tenth of the 2-degree width to the right is 0.2 degrees west, stretched by the declination; a tenth of the height up is 0.1 north.
        var (west, north) = CutoutPlan.SkyAt(request, new FramePoint(0.6, 0.4));
        Assert.Equal((10.0 - 0.2 / Math.Cos(40.0 * Math.PI / 180.0)) / 15.0, west, 9);
        Assert.Equal(40.1, north, 9);
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void A_mosaic_caption_gives_ninas_camera_angle_and_holds_says_whether_the_panels_are_on_the_picture()
    {
        var mosaic = Mosaic.FromLock(new FramingLock(new DateOnly(2026, 11, 4), 4.0, 36.0, 153.0, 0.2, 2, 1, 2.0, 1.3));
        var plan = CutoutPlan.ForMosaic(mosaic, new Target("X", 4.0, 36.0, MajorAxisArcmin: 60.0));
        Assert.Contains("camera angle 243 degrees", plan.Caption);
        Assert.True(CutoutPlan.Holds(plan.Frames));
        Assert.False(CutoutPlan.Holds(new[] { (IReadOnlyList<FramePoint>)new[] { new FramePoint(0.5, 0.5), new FramePoint(1.02, 0.5) } }));
    }

    private static HttpResponseMessage Image(byte[] bytes) =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) { Headers = { ContentType = new("image/jpeg") } } };

    private HttpCutoutSource Source(FakeHandler handler) =>
        new(new HttpClient(handler), _cache, "Asterly/0.1 (+https://github.com/xlazam01/Asterly)");

    private static readonly CutoutRequest Sample = new(10.6847, 41.2692, 1.5, 1800, 1200, 55);

    private sealed class Shares : IProgress<double>
    {
        public List<double> Seen { get; } = new();

        public void Report(double value) => Seen.Add(value);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task A_download_of_known_length_reports_its_share_up_to_all_of_it_and_a_saved_one_reports_nothing()
    {
        // #334: the chip fills as the picture comes; the body is read in pieces, so a 300 kB picture reports more than once.
        var bytes = Enumerable.Range(0, 300_000).Select(i => (byte)i).ToArray();
        var source = Source(new FakeHandler(_ => Image(bytes)));
        var shares = new Shares();

        var fetched = await source.GetAsync(Sample, shares);

        Assert.Equal(bytes, File.ReadAllBytes(fetched.Path!));
        Assert.True(shares.Seen.Count > 1);
        Assert.Equal(shares.Seen.OrderBy(s => s), shares.Seen);
        Assert.Equal(1.0, shares.Seen[^1], 9);

        var again = new Shares();
        await source.GetAsync(Sample, again);
        Assert.Empty(again.Seen);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task A_cutout_is_fetched_once_with_an_identifying_user_agent_and_then_served_from_the_cache()
    {
        var bytes = new byte[] { 1, 2, 3, 4 };
        var handler = new FakeHandler(_ => Image(bytes));
        var source = Source(handler);

        var first = await source.GetAsync(Sample);
        var second = await source.GetAsync(Sample);

        Assert.Equal(1, handler.Requests.Count);
        Assert.Equal(first.Path, second.Path);
        Assert.Equal(bytes, File.ReadAllBytes(first.Path!));
        Assert.Null(first.Problem);
        Assert.Contains("Asterly/0.1", handler.Requests[0].Headers.UserAgent.ToString());
        Assert.StartsWith("https://alasky.cds.unistra.fr/", handler.Requests[0].RequestUri!.ToString());
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task A_failing_primary_host_falls_back_to_the_mirror()
    {
        var handler = new FakeHandler(r => r.RequestUri!.Host.StartsWith("alaskybis")
            ? Image(new byte[] { 9 })
            : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        var result = await Source(handler).GetAsync(Sample);

        Assert.Null(result.Problem);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("alaskybis.cds.unistra.fr", handler.Requests[1].RequestUri!.Host);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task When_both_cds_hosts_fail_nasa_skyview_draws_it_with_its_own_credit()
    {
        var handler = new FakeHandler(r => r.RequestUri!.Host == "skyview.gsfc.nasa.gov"
            ? Image(new byte[] { 7 })
            : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var source = Source(handler);

        var result = await source.GetAsync(Sample);
        var again = await source.GetAsync(Sample);

        Assert.Null(result.Problem);
        Assert.Equal(3, handler.Requests.Count);                   // CDS, its mirror, then SkyView; the second ask is the cache
        Assert.Equal(CutoutPlan.SkyViewCredit, result.Credit);
        Assert.Equal((result.Path, CutoutPlan.SkyViewCredit), (again.Path, again.Credit));
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task A_host_that_does_not_answer_is_passed_over_after_its_timeout()
    {
        var handler = new SlowHandler();

        var source = new HttpCutoutSource(new HttpClient(handler), _cache, "Asterly/0.1", TimeSpan.FromMilliseconds(50), TimeSpan.FromSeconds(1));

        var result = await source.GetAsync(Sample);

        Assert.Null(result.Path);
        Assert.Equal("The survey service did not answer within 1 s.", result.Problem);
        Assert.Equal(3, handler.Count);
    }

    private sealed class SlowHandler : HttpMessageHandler
    {
        public int Count { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Count++;
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("not reached");
        }
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task When_every_service_fails_the_problem_is_written_out_and_nothing_is_cached()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

        var result = await Source(handler).GetAsync(Sample);

        Assert.Null(result.Path);
        Assert.Equal("The survey service answered 503 (Service Unavailable).", result.Problem);
        Assert.False(Directory.Exists(_cache) && Directory.EnumerateFiles(_cache).Any());
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task A_network_error_is_reported_without_throwing()
    {
        var handler = new FakeHandler(_ => throw new HttpRequestException("no route to host"));

        var result = await Source(handler).GetAsync(Sample);

        Assert.Null(result.Path);
        Assert.Equal("The survey service could not be reached: no route to host.", result.Problem);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task An_answer_that_is_not_an_image_or_is_far_too_big_is_refused()
    {
        var notAnImage = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("<html>error</html>", System.Text.Encoding.UTF8, "text/html"),
        });
        Assert.Equal("The survey service did not return an image.", (await Source(notAnImage).GetAsync(Sample)).Problem);
        Assert.Equal(3, notAnImage.Requests.Count);                // an error page from one service is not the end

        var tooBig = new FakeHandler(_ => Image(new byte[HttpCutoutSource.MaxBytes + 1]));
        Assert.Equal("The survey image is larger than 8 MB; not used.", (await Source(tooBig).GetAsync(Sample)).Problem);
        Assert.False(Directory.Exists(_cache) && Directory.EnumerateFiles(_cache).Any());
    }
}
