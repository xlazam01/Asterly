using SkiaSharp;

namespace Planner.Core.Tests;

public sealed class NinaSkyCacheTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "asterly-nina-" + Guid.NewGuid().ToString("N"));
    private readonly string _cutouts = Path.Combine(Path.GetTempPath(), "asterly-nina-out-" + Guid.NewGuid().ToString("N"));

    public NinaSkyCacheTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        foreach (var folder in new[] { _folder, _cutouts })
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
    }

    private const int Size = 400;
    private const double Fov = 5.0;

    private static double Tan(double degrees) => Math.Tan(degrees * Math.PI / 180);

    /// <summary>A grey plate with a white square marking the sky 1 degree east and 1 degree north of its centre.</summary>
    private void WritePlate(string name, bool marker = true)
    {
        var scale = 2 * Tan(Fov / 2) / Size;
        using var bitmap = new SKBitmap(Size, Size);
        bitmap.Erase(new SKColor(100, 100, 100));
        if (marker)
        {
            using var canvas = new SKCanvas(bitmap);
            using var white = new SKPaint { Color = SKColors.White };
            double x = (Size - 1) / 2.0 - Tan(1) / scale, y = (Size - 1) / 2.0 - Tan(1) / scale;
            canvas.DrawRect((float)x - 12, (float)y - 12, 24, 24, white);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 95);
        File.WriteAllBytes(Path.Combine(_folder, name), data.ToArray());
    }

    private void WriteIndex(params (string File, double RaHours, double Dec, string Source, double Rotation)[] plates)
    {
        var rows = plates.Select(p => FormattableString.Invariant(
            $"""  <Image Id="{Guid.NewGuid()}" RA="{p.RaHours}" Dec="{p.Dec}" Rotation="{p.Rotation}" FoVW="{Fov * 60}" FoVH="{Fov * 60}" FileName="{p.File}" Source="{p.Source}" Name="" />"""));
        File.WriteAllText(Path.Combine(_folder, "CacheInfo.xml"), "<?xml version=\"1.0\"?>\n<ImageCacheInfo>\n" + string.Join("\n", rows) + "\n</ImageCacheInfo>");
    }

    private static SKColor Pixel(byte[] jpeg, int x, int y)
    {
        using var bitmap = SKBitmap.Decode(jpeg);
        return bitmap.GetPixel(x, y);
    }

    private static readonly CutoutRequest Field = new(90.0, 0.0, 3.0, 600, 600, 0);

    [Fact]
    [Trait("Requirement", "UI-002")]
    public void A_picture_cut_from_a_plate_is_north_up_and_east_left()
    {
        WritePlate("a.jpg");
        WriteIndex(("a.jpg", 6.0, 0.0, "Hips2FitsSurvey", 0));
        var cache = NinaSkyCache.Open(_folder)!;

        var bytes = cache.Cut(Field)!;

        // 1 degree east and north of the centre: left of and above the middle, as hips2fits draws it.
        var scale = 2 * Tan(1.5) / 600;
        var marked = (int)Math.Round(299.5 - Tan(1) / scale);
        Assert.True(Pixel(bytes, marked, marked).Red > 200);
        // The mirrored spot (west and south) is plain sky.
        var mirrored = 599 - marked;
        Assert.InRange(Pixel(bytes, mirrored, mirrored).Red, 80, 120);
        Assert.InRange(Pixel(bytes, 300, 300).Red, 80, 120);
    }

    [Fact]
    public void Only_the_shipped_unrotated_plates_are_used()
    {
        WritePlate("a.jpg");
        WritePlate("b.jpg");
        WritePlate("c.jpg");
        WriteIndex(("a.jpg", 6.0, 0.0, "Hips2FitsSurvey", 0), ("b.jpg", 6.0, 0.0, "NASASkySurvey", 0), ("c.jpg", 6.0, 0.0, "Hips2FitsSurvey", 30),
            ("missing.jpg", 6.0, 0.0, "Hips2FitsSurvey", 0));

        Assert.Single(NinaSkyCache.Open(_folder)!.Plates);
    }

    [Fact]
    public void A_folder_without_an_index_or_plates_is_not_a_cache()
    {
        Assert.Null(NinaSkyCache.Open(_folder));
        Assert.Null(NinaSkyCache.Open(null));
        WriteIndex(("gone.jpg", 6.0, 0.0, "Hips2FitsSurvey", 0));
        Assert.Null(NinaSkyCache.Open(_folder));
    }

    [Fact]
    public void A_field_is_covered_only_where_plates_hold_all_of_it()
    {
        WritePlate("a.jpg", marker: false);
        WriteIndex(("a.jpg", 6.0, 0.0, "Hips2FitsSurvey", 0));
        var cache = NinaSkyCache.Open(_folder)!;

        Assert.True(cache.Covers(Field));
        Assert.False(cache.Covers(Field with { RaDeg = 96.0 }));       // six degrees away
        Assert.False(cache.Covers(Field with { FovDeg = 8.0 }));       // wider than the plate
        Assert.False(cache.Covers(Field with { RotationDeg = 30 }));
    }

    [Fact]
    public async Task The_source_cuts_from_the_cache_once_then_serves_the_file_and_asks_the_network_only_off_the_plates()
    {
        WritePlate("a.jpg", marker: false);
        WriteIndex(("a.jpg", 6.0, 0.0, "Hips2FitsSurvey", 0));
        var network = new CountingSource();
        var source = new NinaCacheCutoutSource(network, () => _folder, _cutouts);

        var first = await source.GetAsync(Field);
        var second = await source.GetAsync(Field);
        var off = await source.GetAsync(Field with { RaDeg = 200.0 });

        Assert.Equal(first.Path, second.Path);
        Assert.Equal(NinaSkyCache.Credit, first.Credit);
        Assert.True(source.IsCached(Field));
        Assert.False(source.IsCached(Field with { RaDeg = 200.0 }));
        Assert.Equal(1, network.Asked);
        Assert.Equal("network.jpg", off.Path);
    }

    [Fact]
    public async Task Without_a_folder_the_network_source_answers()
    {
        var network = new CountingSource();
        var source = new NinaCacheCutoutSource(network, () => null, _cutouts);

        Assert.Equal("network.jpg", (await source.GetAsync(Field)).Path);
    }

    [Fact]
    public async Task Offline_never_asks_the_network()
    {
        var network = new CountingSource();
        var source = new NinaCacheCutoutSource(network, () => null, _cutouts, () => true);

        var result = await source.GetAsync(Field);

        Assert.Null(result.Path);
        Assert.NotNull(result.Problem);
        Assert.Equal(0, network.Asked);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task A_cut_from_plates_that_hold_the_field_is_the_green_nina_cache_status()
    {
        WritePlate("a.jpg", marker: false);
        WriteIndex(("a.jpg", 6.0, 0.0, "Hips2FitsSurvey", 0));
        var source = new NinaCacheCutoutSource(new CountingSource(), () => _folder, _cutouts);

        var first = await source.GetAsync(Field);
        var second = await source.GetAsync(Field);

        foreach (var result in new[] { first, second })
        {
            Assert.Equal(PictureSource.NinaCache, result.Status.Source);
            Assert.Equal(Planner.Engine.SignalLevel.Green, result.Status.Level);
            Assert.Equal("NINA cache", result.Status.Label);
        }
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task Offline_a_cache_that_holds_part_of_the_field_is_cut_and_yellow_but_online_it_is_not_used()
    {
        WritePlate("a.jpg", marker: false);
        WriteIndex(("a.jpg", 6.0, 0.0, "Hips2FitsSurvey", 0));
        var partial = Field with { RaDeg = 90.0 + 2.0 };           // spans 0.5 to 3.5 degrees; the plate ends 2.5 degrees from its centre
        var network = new CountingSource();

        var offline = await new NinaCacheCutoutSource(network, () => _folder, _cutouts, () => true).GetAsync(partial);
        var again = await new NinaCacheCutoutSource(network, () => _folder, _cutouts, () => true).GetAsync(partial);
        var online = await new NinaCacheCutoutSource(network, () => _folder, _cutouts, () => false).GetAsync(partial);

        Assert.NotNull(offline.Path);
        Assert.Equal(Planner.Engine.SignalLevel.Yellow, offline.Status.Level);
        Assert.Equal(offline.Path, again.Path);
        Assert.Equal(Planner.Engine.SignalLevel.Yellow, again.Status.Level);
        Assert.Equal("network.jpg", online.Path);                  // the partial file never stands in for a full picture online
        Assert.Equal(1, network.Asked);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task Offline_with_nothing_for_the_field_is_the_yellow_offline_status_and_asks_no_server()
    {
        var network = new CountingSource();

        var result = await new NinaCacheCutoutSource(network, () => null, _cutouts, () => true).GetAsync(Field);

        Assert.Equal("Offline, no picture", result.Status.Label);
        Assert.Equal(Planner.Engine.SignalLevel.Yellow, result.Status.Level);
        Assert.Equal(0, network.Asked);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task Online_downloads_even_where_the_plates_hold_the_field()
    {
        WritePlate("a.jpg", marker: false);
        WriteIndex(("a.jpg", 6.0, 0.0, "Hips2FitsSurvey", 0));
        var network = new CountingSource();
        var source = new NinaCacheCutoutSource(network, () => _folder, _cutouts, () => false, () => true);

        Assert.False(source.IsCached(Field));                      // so the caller shows the download
        Assert.Equal("network.jpg", (await source.GetAsync(Field)).Path);
        Assert.Equal(1, network.Asked);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task Online_falls_back_to_the_plates_when_the_download_fails()
    {
        WritePlate("a.jpg", marker: false);
        WriteIndex(("a.jpg", 6.0, 0.0, "Hips2FitsSurvey", 0));
        var network = new CountingSource { Fails = true };
        var source = new NinaCacheCutoutSource(network, () => _folder, _cutouts, () => false, () => true);

        var result = await source.GetAsync(Field);

        Assert.NotNull(result.Path);
        Assert.Equal(PictureSource.NinaCache, result.Status.Source);
        Assert.Equal(1, network.Asked);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task Cached_and_offline_show_the_plates_before_a_greyscale_SkyView_download_but_online_keeps_the_download()
    {
        WritePlate("a.jpg", marker: false);
        WriteIndex(("a.jpg", 6.0, 0.0, "Hips2FitsSurvey", 0));
        Directory.CreateDirectory(_cutouts);
        File.WriteAllBytes(Path.Combine(_cutouts, Field.CacheKey + CutoutRequest.SkyViewSuffix), new byte[] { 1 });
        var saved = new CountingSource { Saved = true };

        var cached = await new NinaCacheCutoutSource(saved, () => _folder, _cutouts, () => false, () => false).GetAsync(Field);
        var offline = await new NinaCacheCutoutSource(saved, () => _folder, _cutouts, () => true, () => true).GetAsync(Field);
        var online = await new NinaCacheCutoutSource(saved, () => _folder, _cutouts, () => false, () => true).GetAsync(Field);

        Assert.Equal(PictureSource.NinaCache, cached.Status.Source);
        Assert.Equal(PictureSource.NinaCache, offline.Status.Source);
        Assert.Equal("network.jpg", online.Path);

        // A CDS colour download ranks above the plates in every mode.
        File.WriteAllBytes(Path.Combine(_cutouts, Field.CacheKey + ".jpg"), new byte[] { 1 });
        Assert.Equal("network.jpg", (await new NinaCacheCutoutSource(saved, () => _folder, _cutouts, () => true).GetAsync(Field)).Path);
    }

    [Fact]
    public async Task Prefer_download_is_ignored_offline()
    {
        var network = new CountingSource();
        var result = await new NinaCacheCutoutSource(network, () => null, _cutouts, () => true, () => true).GetAsync(Field);

        Assert.Null(result.Path);
        Assert.Equal(0, network.Asked);
    }

    private sealed class CountingSource : ICutoutSource
    {
        public int Asked { get; private set; }

        public bool Fails { get; init; }

        /// <summary>Says a picture is saved, as the network source does once it downloaded one.</summary>
        public bool Saved { get; init; }

        public bool IsCached(CutoutRequest request) => Saved;

        public Task<CutoutResult> GetAsync(CutoutRequest request, CancellationToken cancellationToken = default)
        {
            Asked++;
            return Task.FromResult(Fails ? new CutoutResult(null, "No answer.") : new CutoutResult("network.jpg", null, CutoutPlan.Credit));
        }
    }
}
