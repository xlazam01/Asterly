using System.Net;
using SkiaSharp;

namespace Planner.Core.Tests;

/// <summary>#326: HEALPix, a HiPS folder on disk as a picture source, and region packs.</summary>
public sealed class HipsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "asterly-hips-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    // ---- HEALPix ------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "SKY-002")]
    public void The_twelve_base_pixels_have_their_known_centres()
    {
        // Gorski et al. 2005, figure 4: four around the north pole at 41.81 degrees, four on the equator, four in the south.
        var north = Math.Round(Math.Asin(2.0 / 3.0) * 180 / Math.PI, 6);
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal((45.0 + 90 * i, north), Round(Healpix.NestToAng(0, i)));
            Assert.Equal((90.0 * i, 0.0), Round(Healpix.NestToAng(0, 4 + i)));
            Assert.Equal((45.0 + 90 * i, -north), Round(Healpix.NestToAng(0, 8 + i)));
        }

        Assert.Equal(12L * 4 * 4, Healpix.PixelCount(2));
        Assert.Equal(58.63, Healpix.PixelSizeDeg(0), 2);
    }

    private static (double, double) Round((double Ra, double Dec) a) => (Math.Round(a.Ra, 6) % 360, Math.Round(a.Dec, 6));

    [Theory]
    [Trait("Requirement", "SKY-002")]
    [InlineData(3)]
    [InlineData(9)]
    [InlineData(15)]
    public void Every_pixel_centre_is_found_in_its_own_pixel_and_a_direction_lies_near_its_pixels_centre(int order)
    {
        var random = new Random(order);
        for (var n = 0; n < 2000; n++)
        {
            var pix = (long)(random.NextDouble() * Healpix.PixelCount(order));
            var (ra, dec) = Healpix.NestToAng(order, pix);
            Assert.Equal(pix, Healpix.AngToNest(order, ra, dec));

            // Any direction, the poles included, is within a pixel's reach of the centre of the pixel it falls in.
            double ra2 = random.NextDouble() * 360, dec2 = Math.Asin(random.NextDouble() * 2 - 1) * 180 / Math.PI;
            var (cra, cdec) = Healpix.NestToAng(order, Healpix.AngToNest(order, ra2, dec2));
            Assert.True(Healpix.SeparationDeg(ra2, dec2, cra, cdec) < 1.5 * Healpix.PixelSizeDeg(order), $"{ra2} {dec2}");
        }

        Assert.InRange(Healpix.AngToNest(order, 0, 90), 0, Healpix.PixelCount(order) - 1);
        Assert.InRange(Healpix.AngToNest(order, 359.9999, -90), 0, Healpix.PixelCount(order) - 1);
    }

    [Fact]
    [Trait("Requirement", "SKY-002")]
    public void The_nested_index_interleaves_x_in_the_even_bits_and_y_in_the_odd_bits()
    {
        // x = 101 and y = 011, pair by pair from the top: (x 1, y 0), (x 0, y 1), (x 1, y 1), each pair written y then x.
        Assert.Equal(0b01_10_11L, Healpix.Spread(0b101) + 2 * Healpix.Spread(0b011));
        Assert.Equal((5L, 3L, 7), Healpix.NestToXyf(3, Healpix.XyfToNest(3, 5, 3, 7)));
        // A pixel's four children are the next order's 4p to 4p + 3.
        Assert.Equal(Healpix.AngToNest(4, 10.68, 41.27), Healpix.AngToNest(8, 10.68, 41.27) >> 8);
    }

    [Fact]
    [Trait("Requirement", "SKY-003")]
    public void A_disc_holds_every_pixel_it_touches_and_not_far_more()
    {
        const int order = 6;
        var tiles = Healpix.DiscPixels(order, 10.68, 41.27, 2.0).ToHashSet();

        var random = new Random(1);
        for (var n = 0; n < 3000; n++)
        {
            // Random directions inside the disc all fall in listed pixels.
            var r = 2.0 * Math.Sqrt(random.NextDouble());
            var a = random.NextDouble() * 2 * Math.PI;
            var dec = 41.27 + r * Math.Sin(a);
            var ra = 10.68 + r * Math.Cos(a) / Math.Cos(dec * Math.PI / 180);
            if (Healpix.SeparationDeg(ra, dec, 10.68, 41.27) <= 2.0)
                Assert.Contains(Healpix.AngToNest(order, ra, dec), tiles);
        }

        // The disc's area (12.6 square degrees) over a tile's (0.84) is about 15; the edge adds a ring, never many times that.
        Assert.InRange(tiles.Count, 15, 80);
    }

    // ---- a HiPS folder on disk ------------------------------------------------------------------------------------------

    private const int Width = 64;

    /// <summary>
    /// A small HiPS of 2MASS at order 4 painted from a sky function, each tile pixel at (x, y) written to column y and row x, as
    /// the tiles of CDS are laid out.
    /// </summary>
    private string PaintHips(Func<double, double, (byte R, byte G, byte B)> sky, IEnumerable<long> tiles, int order = 4, string survey = "ivo://CDS/P/2MASS/color")
    {
        var folder = Path.Combine(_root, "hips-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "properties"),
            $"creator_did = {survey}\nhips_order = {order}\nhips_tile_width = {Width}\nhips_tile_format = jpeg\nhips_frame = equatorial\n");
        var depth = (int)Math.Log2(Width);
        foreach (var tile in tiles)
        {
            using var bitmap = new SKBitmap(Width, Width);
            var (tx, ty, face) = Healpix.NestToXyf(order, tile);
            for (var x = 0; x < Width; x++)
            {
                for (var y = 0; y < Width; y++)
                {
                    var pix = Healpix.XyfToNest(order + depth, (tx << depth) + x, (ty << depth) + y, face);
                    var (ra, dec) = Healpix.NestToAng(order + depth, pix);
                    var (r, g, b) = sky(ra, dec);
                    bitmap.SetPixel(y, x, new SKColor(r, g, b));
                }
            }

            var path = HipsFolder.TilePath(folder, order, tile);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var image = SKImage.FromBitmap(bitmap);
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, 95);
            File.WriteAllBytes(path, data.ToArray());
        }

        return folder;
    }

    private static SKColor At(byte[] jpeg, int x, int y)
    {
        using var bitmap = SKBitmap.Decode(jpeg);
        return bitmap.GetPixel(x, y);
    }

    [Fact]
    [Trait("Requirement", "SKY-002")]
    public void A_picture_cut_from_tiles_is_north_up_and_east_left()
    {
        // A bright patch 0.4 degrees east of the centre and a grey one 0.4 degrees north, on a dark sky.
        const double ra0 = 150.0, dec0 = 30.0;
        var east = (Ra: ra0 + 0.4 / Math.Cos(dec0 * Math.PI / 180), Dec: dec0);
        var north = (Ra: ra0, Dec: dec0 + 0.4);
        (byte, byte, byte) Sky(double ra, double dec) =>
            Healpix.SeparationDeg(ra, dec, east.Ra, east.Dec) < 0.15 ? ((byte)250, (byte)250, (byte)250)
            : Healpix.SeparationDeg(ra, dec, north.Ra, north.Dec) < 0.15 ? ((byte)120, (byte)120, (byte)120)
            : ((byte)0, (byte)0, (byte)0);
        var folder = PaintHips(Sky, Healpix.DiscPixels(4, ra0, dec0, 2));
        var hips = HipsFolder.Open(folder)!;

        var request = new CutoutRequest(ra0, dec0, 1.2, 120, 120, 0, SkySurveys.TwoMass.Id);
        Assert.True(hips.Covers(request));
        var jpeg = hips.Cut(request)!;

        // 0.4 degrees of a 1.2 degree picture is 40 pixels from the middle (60, 60): east to the left, north up.
        Assert.True(At(jpeg, 20, 60).Red > 200, "east is left");
        Assert.InRange(At(jpeg, 60, 20).Red, 80, 160);
        Assert.True(At(jpeg, 100, 60).Red < 40, "west is dark");
        Assert.True(At(jpeg, 60, 100).Red < 40, "south is dark");
    }

    [Fact]
    [Trait("Requirement", "SKY-002")]
    public void A_folder_says_which_survey_it_holds_and_how_much_of_a_field()
    {
        // One tile of order 4 (about 3.7 degrees across).
        var tile = Healpix.AngToNest(4, 150, 30);
        var folder = PaintHips((_, _) => (100, 100, 100), new[] { tile });
        var hips = HipsFolder.Open(folder)!;
        Assert.Same(SkySurveys.TwoMass, hips.Survey);
        Assert.Equal(new[] { 4 }, hips.Orders);

        var (ra, dec) = Healpix.NestToAng(4, tile);
        var inside = new CutoutRequest(ra, dec, 0.5, 100, 100, 0, SkySurveys.TwoMass.Id);
        Assert.Equal(1.0, hips.Coverage(inside));
        Assert.Equal(0.0, hips.Coverage(inside with { Survey = SkySurveys.Dss2Colour.Id }));   // another survey's picture is not cut from it
        Assert.InRange(hips.Coverage(inside with { FovDeg = 10, WidthPx = 1000, HeightPx = 1000 }), 0.01, 0.99);   // larger than the tile
        Assert.Equal(0.0, hips.Coverage(inside with { RaDeg = ra + 20 }));

        // Not a survey of the picker, galactic, or no properties: not used.
        Assert.Null(HipsFolder.Open(PaintHips((_, _) => (1, 1, 1), new[] { 0L }, survey: "ivo://CDS/P/SDSS9/color")));
        File.AppendAllText(Path.Combine(folder, "properties"), "");
        var galactic = PaintHips((_, _) => (1, 1, 1), new[] { 0L });
        File.WriteAllText(Path.Combine(galactic, "properties"), "creator_did = ivo://CDS/P/2MASS/color\nhips_order = 4\nhips_frame = galactic\n");
        Assert.Null(HipsFolder.Open(galactic));
        Assert.Null(HipsFolder.Open(Path.Combine(_root, "nothing")));
    }

    [Fact]
    [Trait("Requirement", "SKY-002")]
    public void The_order_cut_from_is_the_coarsest_whose_pixels_are_no_larger_than_the_pictures()
    {
        var folder = PaintHips((_, _) => (9, 9, 9), new[] { 0L }, order: 6);
        foreach (var order in new[] { 3, 4, 5 })
            Directory.CreateDirectory(Path.Combine(folder, $"Norder{order}"));
        var hips = HipsFolder.Open(folder)!;

        // 64 px tiles: order 4 is 13.7 arcmin / 64 = 12.9 arcsec... per pixel at order 4 + 6.
        var scale4 = hips.ScaleDeg(4);
        Assert.Equal(4, hips.OrderFor(new CutoutRequest(0, 0, scale4 * 1000 * 1.01, 1000, 500, 0, SkySurveys.TwoMass.Id)));
        Assert.Equal(5, hips.OrderFor(new CutoutRequest(0, 0, scale4 * 1000 * 0.99, 1000, 500, 0, SkySurveys.TwoMass.Id)));
        Assert.Equal(6, hips.OrderFor(new CutoutRequest(0, 0, 0.001, 1000, 500, 0, SkySurveys.TwoMass.Id)));   // finer than any: the finest
    }

    // ---- the local HiPS source ------------------------------------------------------------------------------------------

    private sealed class FakeNext(bool downloads = true) : ICutoutSource
    {
        public List<CutoutRequest> Asked { get; } = new();

        public bool Cached { get; set; }

        public bool IsCached(CutoutRequest request) => Cached;

        public Task<CutoutResult> GetAsync(CutoutRequest request, CancellationToken cancellationToken = default)
        {
            Asked.Add(request);
            return Task.FromResult(downloads ? new CutoutResult("download.jpg", null, request.SkySurvey.Credit) : new CutoutResult(null, "No answer."));
        }
    }

    private (string Folder, CutoutRequest Request) LocalHips()
    {
        var folder = PaintHips((_, _) => (90, 90, 90), Healpix.DiscPixels(4, 150, 30, 1.5));
        return (folder, new CutoutRequest(150, 30, 0.5, 100, 100, 0, SkySurveys.TwoMass.Id));
    }

    [Fact]
    [Trait("Requirement", "SKY-002")]
    public async Task Cached_and_offline_cut_the_picture_from_a_local_hips_with_its_credit_before_asking_the_next_source()
    {
        var (folder, request) = LocalHips();
        var cache = Path.Combine(_root, "cutouts");
        foreach (var offline in new[] { false, true })
        {
            var next = new FakeNext();
            var source = new LocalHipsCutoutSource(next, () => new[] { folder }, cache, offline: () => offline);

            Assert.True(source.IsCached(request));
            var result = await source.GetAsync(request);

            Assert.Empty(next.Asked);
            Assert.EndsWith("-hips.jpg", result.Path);
            Assert.Equal(SkySurveys.TwoMass.LocalCredit, result.Credit);
            Assert.Contains("courtesy of 2MASS", result.Credit);
            Assert.Equal("Local HiPS", result.Status.Label);
        }

        // Another survey is not cut from it.
        var other = new LocalHipsCutoutSource(new FakeNext(), () => new[] { folder }, cache);
        Assert.False(other.IsCached(request with { Survey = SkySurveys.HAlpha.Id }));
    }

    [Fact]
    [Trait("Requirement", "SKY-002")]
    public async Task Online_downloads_first_and_cuts_from_the_local_hips_only_when_the_download_fails()
    {
        var (folder, request) = LocalHips();
        var cache = Path.Combine(_root, "cutouts");

        var working = new FakeNext();
        var online = new LocalHipsCutoutSource(working, () => new[] { folder }, cache, preferDownload: () => true);
        Assert.False(online.IsCached(request));
        Assert.Equal("download.jpg", (await online.GetAsync(request)).Path);

        var failing = new FakeNext(downloads: false);
        var fallback = await new LocalHipsCutoutSource(failing, () => new[] { folder }, cache, preferDownload: () => true).GetAsync(request);
        Assert.Single(failing.Asked);
        Assert.EndsWith("-hips.jpg", fallback.Path);
    }

    [Fact]
    [Trait("Requirement", "SKY-002")]
    public async Task A_saved_download_wins_over_the_local_hips_in_cached_mode()
    {
        var (folder, request) = LocalHips();
        var cache = Path.Combine(_root, "cutouts");
        Directory.CreateDirectory(cache);
        File.WriteAllBytes(Path.Combine(cache, request.CacheKey + ".jpg"), new byte[] { 1 });
        var next = new FakeNext { Cached = true };

        var result = await new LocalHipsCutoutSource(next, () => new[] { folder }, cache).GetAsync(request);

        Assert.Equal("download.jpg", result.Path);
        Assert.Single(next.Asked);
    }

    // ---- region packs ---------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "SKY-003")]
    public void A_pack_plan_counts_its_tiles_size_and_time_before_anything_is_fetched()
    {
        var plan = RegionPackPlan.For(SkySurveys.Dss2Colour, 10.68, 41.27, 2.0, 6);

        Assert.Equal(Healpix.DiscPixels(6, 10.68, 41.27, 2.0), plan.Tiles);
        Assert.Equal(plan.Tiles.Count * SkySurveys.Dss2Colour.TileBytes, plan.EstimatedBytes);
        Assert.Equal(TimeSpan.FromSeconds(plan.Tiles.Count * 1.5), plan.EstimatedTime);
        Assert.Equal($"{plan.Tiles.Count} tiles, about 3.1 MB, under a minute", plan.Estimate);
        Assert.Matches(@"^\d+ tiles, about \d+ MB, about \d+ min$", RegionPackPlan.For(SkySurveys.Dss2Colour, 10.68, 41.27, 5.0, 6).Estimate);
        Assert.Equal(6.4, plan.ArcsecPerPixel, 1);
        Assert.False(plan.TooLarge);

        // A whole hemisphere at order 9 is counted from its area alone and refused.
        var huge = RegionPackPlan.For(SkySurveys.Dss2Colour, 0, 0, 30, 9);
        Assert.True(huge.TooLarge);
        Assert.Empty(huge.Tiles);
        Assert.InRange(huge.TileCount, 200_000, 230_000);
    }

    [Fact]
    [Trait("Requirement", "SKY-003")]
    public void A_pan_starrs_pack_leaves_out_the_tiles_south_of_its_sky()
    {
        var south = RegionPackPlan.For(SkySurveys.PanStarrs, 83.8, -40, 4, 5);
        var dss = RegionPackPlan.For(SkySurveys.Dss2Colour, 83.8, -40, 4, 5);

        Assert.Empty(south.Tiles);
        Assert.NotEmpty(dss.Tiles);
        Assert.NotEmpty(RegionPackPlan.For(SkySurveys.PanStarrs, 83.8, -31, 4, 5).Tiles);   // across the edge: the northern part
    }

    [Fact]
    [Trait("Requirement", "SKY-003")]
    public void The_default_detail_is_the_order_whose_pixels_match_the_picture()
    {
        Assert.Equal(7, RegionPackPlan.OrderFor(SkySurveys.Dss2Colour, 4.0));    // order 7: 3.2 arcsec, order 6: 6.4
        Assert.Equal(5, RegionPackPlan.OrderFor(SkySurveys.Dss2Colour, 13.0));   // order 5: 12.9 arcsec
        Assert.Equal(9, RegionPackPlan.OrderFor(SkySurveys.Dss2Colour, 0.1));    // capped at the survey's deepest order
        Assert.Equal(3, RegionPackPlan.OrderFor(SkySurveys.HAlpha, 4.0));
    }

    private sealed class TileHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Requests)
                Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }

    private static HttpResponseMessage Jpeg() =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[] { 0xFF, 0xD8, 1, 2 }) { Headers = { ContentType = new("image/jpeg") } } };

    [Fact]
    [Trait("Requirement", "SKY-003")]
    public async Task A_pack_downloads_its_tiles_one_at_a_time_with_a_user_agent_and_is_a_hips_folder_the_source_can_read()
    {
        var store = new RegionPackStore(Path.Combine(_root, "packs"));
        var plan = RegionPackPlan.For(SkySurveys.TwoMass, 150, 30, 1.0, 5);
        var folder = store.Create(plan, "M 81");
        var handler = new TileHandler(_ => Jpeg());

        var done = await RegionPackDownload.RunAsync(new HttpClient(handler), "Asterly/0.1 (+https://github.com/xlazam01/Asterly)", folder, delay: TimeSpan.Zero);

        Assert.Null(done.Stopped);
        Assert.Equal(plan.Tiles.Count, done.Fetched);
        Assert.Equal(plan.Tiles.Count, handler.Requests.Count);
        Assert.All(handler.Requests, r => Assert.Contains("Asterly/0.1", r.Headers.UserAgent.ToString()));
        var first = plan.Tiles[0];
        Assert.Equal($"https://alasky.cds.unistra.fr/2MASS/Color/Norder5/Dir{first / 10000 * 10000}/Npix{first}.jpg", handler.Requests[0].RequestUri!.ToString());

        var pack = Assert.Single(store.List());
        Assert.True(pack.Complete);
        Assert.Equal("M 81", pack.Name);
        Assert.Equal(Path.Combine(store.Root, "2mass-m-81-r1-o5"), pack.Folder);
        Assert.Same(SkySurveys.TwoMass, HipsFolder.Open(folder)!.Survey);

        // Asked again, the tiles on disk are not fetched again.
        var again = await RegionPackDownload.RunAsync(new HttpClient(handler), "Asterly/0.1", folder, delay: TimeSpan.Zero);
        Assert.Equal((0, plan.Tiles.Count), (again.Fetched, again.AlreadyThere));
        Assert.Equal(plan.Tiles.Count, handler.Requests.Count);
    }

    [Fact]
    [Trait("Requirement", "SKY-003")]
    public async Task A_pack_tries_the_mirror_then_stops_at_the_first_tile_neither_host_gives_and_continues_later()
    {
        var store = new RegionPackStore(Path.Combine(_root, "packs"));
        var plan = RegionPackPlan.For(SkySurveys.Dss2Colour, 150, 30, 1.0, 5);
        var folder = store.Create(plan, "Leo");
        var failAt = plan.Tiles[2];
        var down = true;
        var handler = new TileHandler(r => down && r.RequestUri!.AbsolutePath.EndsWith($"Npix{failAt}.jpg")
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            : r.RequestUri!.Host.StartsWith("alaskybis") ? Jpeg() : new HttpResponseMessage(HttpStatusCode.NotFound));

        var stopped = await RegionPackDownload.RunAsync(new HttpClient(handler), "Asterly/0.1", folder, delay: TimeSpan.Zero);

        Assert.Equal(2, stopped.Fetched);                                       // from the mirror, after the main host refused
        Assert.Contains("503", stopped.Stopped);
        Assert.Equal(6, handler.Requests.Count);                                // two tiles twice, then the failing one twice; nothing after
        Assert.False(Assert.Single(store.List()).Complete);

        down = false;
        var resumed = await RegionPackDownload.RunAsync(new HttpClient(handler), "Asterly/0.1", folder, delay: TimeSpan.Zero);
        Assert.Null(resumed.Stopped);
        Assert.Equal(2, resumed.AlreadyThere);
        Assert.True(Assert.Single(store.List()).Complete);
    }

    [Fact]
    [Trait("Requirement", "SKY-003")]
    public void A_pack_can_be_deleted_and_nothing_outside_the_packs_folder_is()
    {
        var store = new RegionPackStore(Path.Combine(_root, "packs"));
        var folder = store.Create(RegionPackPlan.For(SkySurveys.HAlpha, 83.8, -5.4, 5, 3), "Orion");
        var outside = Path.Combine(_root, "keep");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, RegionPackStore.PackFile), "{}");

        Assert.False(store.Delete(outside));
        Assert.False(store.Delete(store.Root));
        Assert.False(store.Delete(Path.Combine(folder, "Norder3")));
        Assert.True(Directory.Exists(outside));

        Assert.True(store.Delete(folder));
        Assert.False(Directory.Exists(folder));
        Assert.Empty(store.List());
    }
}
