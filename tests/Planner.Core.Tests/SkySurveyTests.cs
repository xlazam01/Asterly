using System.Net;
using Planner.Engine;

namespace Planner.Core.Tests;

/// <summary>#326: the framing picture from DSS2 colour, Pan-STARRS, 2MASS or H-alpha, each with its own credit.</summary>
public sealed class SkySurveyTests : IDisposable
{
    private readonly TestData _fixture = new();
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "asterly-surveys-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        _fixture.Dispose();
        if (Directory.Exists(_cache))
            Directory.Delete(_cache, recursive: true);
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }

    private static HttpResponseMessage Image(byte[] bytes) =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) { Headers = { ContentType = new("image/jpeg") } } };

    private HttpCutoutSource Source(FakeHandler handler) => new(new HttpClient(handler), _cache, "Asterly/0.1 (+https://github.com/xlazam01/Asterly)");

    private static CutoutRequest Sample(SkySurvey survey) => new(10.6847, 41.2692, 1.5, 1800, 1200, 0, survey.Id);

    [Fact]
    [Trait("Requirement", "SKY-001")]
    public void The_four_surveys_are_dss2_colour_first_then_pan_starrs_2mass_and_h_alpha_each_with_its_own_credit()
    {
        Assert.Equal(new[] { "DSS2 colour", "Pan-STARRS", "2MASS", "H-alpha (Finkbeiner)" }, SkySurveys.All.Select(s => s.Name));
        Assert.Equal(new[] { "CDS/P/DSS2/color", "CDS/P/PanSTARRS/DR1/color-z-zg-g", "CDS/P/2MASS/color", "CDS/P/Finkbeiner" },
            SkySurveys.All.Select(s => s.Id));

        // Each credit names its own survey's source and the cutout service; no two are the same.
        Assert.Contains("Digitized Sky Survey", SkySurveys.Dss2Colour.Credit);
        Assert.Contains("Pan-STARRS1", SkySurveys.PanStarrs.Credit);
        Assert.Contains("Chambers et al. 2016", SkySurveys.PanStarrs.Credit);
        Assert.Contains("courtesy of 2MASS/UMass/IPAC-Caltech/NASA/NSF", SkySurveys.TwoMass.Credit);
        Assert.Contains("Finkbeiner 2003", SkySurveys.HAlpha.Credit);
        Assert.All(SkySurveys.All, s => Assert.EndsWith(SkySurveys.Hips2FitsCredit, s.Credit));
        Assert.Equal(4, SkySurveys.All.Select(s => s.Credit).Distinct().Count());
        Assert.Equal(CutoutPlan.Credit, SkySurveys.Dss2Colour.Credit);
    }

    [Fact]
    [Trait("Requirement", "SKY-001")]
    public void An_unknown_survey_reads_as_dss2_colour_and_a_hips_id_is_found_with_or_without_ivo()
    {
        Assert.Same(SkySurveys.Dss2Colour, SkySurveys.For(null));
        Assert.Same(SkySurveys.Dss2Colour, SkySurveys.For("CDS/P/Nothing"));
        Assert.Same(SkySurveys.TwoMass, SkySurveys.For("2MASS"));
        Assert.Same(SkySurveys.PanStarrs, SkySurveys.For("cds/p/panstarrs/dr1/color-z-zg-g"));
        Assert.Same(SkySurveys.TwoMass, SkySurveys.ForHipsId("ivo://CDS/P/2MASS/color"));
        Assert.Same(SkySurveys.HAlpha, SkySurveys.ForHipsId("CDS/P/Finkbeiner"));
        Assert.Null(SkySurveys.ForHipsId("ivo://CDS/P/SDSS9/color"));
        Assert.Null(SkySurveys.ForHipsId(""));
    }

    [Fact]
    [Trait("Requirement", "SKY-001")]
    public void Each_survey_asks_hips2fits_for_its_own_hips_and_keeps_its_own_cache_key()
    {
        var keys = SkySurveys.All.Select(s => Sample(s).CacheKey).ToList();
        Assert.Equal(4, keys.Distinct().Count());

        Assert.Contains("hips=CDS%2FP%2F2MASS%2Fcolor&", Sample(SkySurveys.TwoMass).Url(CutoutRequest.PrimaryHost));
        Assert.Contains("hips=CDS%2FP%2FPanSTARRS%2FDR1%2Fcolor-z-zg-g&", Sample(SkySurveys.PanStarrs).Url(CutoutRequest.MirrorHost));

        // A DSS2 colour request made before #326 (no survey given) is the same request, so pictures already saved are found.
        Assert.Equal(new CutoutRequest(10.6847, 41.2692, 1.5, 1800, 1200, 0).CacheKey, Sample(SkySurveys.Dss2Colour).CacheKey);
    }

    [Fact]
    [Trait("Requirement", "SKY-001")]
    public async Task Another_survey_tries_both_cds_hosts_never_skyview_and_carries_its_own_credit()
    {
        var failing = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var failed = await Source(failing).GetAsync(Sample(SkySurveys.TwoMass));

        Assert.Null(failed.Path);
        Assert.Equal(new[] { "alasky.cds.unistra.fr", "alaskybis.cds.unistra.fr" }, failing.Requests.Select(r => r.RequestUri!.Host));

        var working = new FakeHandler(_ => Image(new byte[] { 1, 2, 3 }));
        var source = Source(working);
        var fetched = await source.GetAsync(Sample(SkySurveys.HAlpha));
        var again = await source.GetAsync(Sample(SkySurveys.HAlpha));

        Assert.Equal(SkySurveys.HAlpha.Credit, fetched.Credit);
        Assert.Equal("Online: H-alpha (Finkbeiner) (CDS)", fetched.Status.Label);
        Assert.Equal((fetched.Path, SkySurveys.HAlpha.Credit), (again.Path, again.Credit));   // from the cache, with the same credit
        Assert.Single(working.Requests);
        Assert.False(source.IsCached(Sample(SkySurveys.TwoMass)));
    }

    [Fact]
    [Trait("Requirement", "SKY-001")]
    public async Task The_nina_cache_holds_dss_only_so_another_survey_goes_straight_to_the_download()
    {
        var handler = new FakeHandler(_ => Image(new byte[] { 4 }));
        // The NINA folder does not matter here: a non-DSS request never reads it, even offline.
        var nina = new NinaCacheCutoutSource(Source(handler), () => "no-such-folder", _cache, offline: () => true);

        Assert.False(nina.IsCached(Sample(SkySurveys.PanStarrs)));
        var fetched = await nina.GetAsync(Sample(SkySurveys.PanStarrs));

        Assert.Equal(SkySurveys.PanStarrs.Credit, fetched.Credit);
        Assert.True(nina.IsCached(Sample(SkySurveys.PanStarrs)));
    }

    [Fact]
    [Trait("Requirement", "SKY-001")]
    public void Pan_starrs_does_not_reach_south_of_minus_30_so_its_picture_is_not_asked_for()
    {
        var south = new CutoutRequest(83.8, -45.0, 2, 1800, 1200, 0, SkySurveys.PanStarrs.Id);
        var plan = new CutoutPlan(south, Array.Empty<IReadOnlyList<FramePoint>>(), "", null);
        Assert.Equal("Pan-STARRS does not cover declination -45 degrees (it reaches -30). Choose another survey.", plan.OutOfSurvey);

        Assert.Null((plan with { Request = south with { DecDeg = -29 } }).OutOfSurvey);
        Assert.Null((plan with { Request = south with { Survey = SkySurveys.Dss2Colour.Id } }).OutOfSurvey);
        Assert.All(new[] { SkySurveys.Dss2Colour, SkySurveys.TwoMass, SkySurveys.HAlpha }, s => Assert.True(s.Covers(-89)));
    }

    [Fact]
    [Trait("Requirement", "SKY-001")]
    public void A_mosaic_caption_names_the_survey()
    {
        var mosaic = Mosaic.FromLock(new FramingLock(new DateOnly(2026, 11, 4), 4.0, 36.0, 153.0, 0.2, 2, 1, 2.0, 1.3));
        var plan = CutoutPlan.ForMosaic(mosaic, new Target("X", 4.0, 36.0, MajorAxisArcmin: 60.0), SkySurveys.TwoMass);

        Assert.StartsWith("Survey image: 2MASS, 2 x 1 mosaic", plan.Caption);
        Assert.Equal(SkySurveys.TwoMass.Id, plan.Request!.Survey);
    }

    [Fact]
    [Trait("Requirement", "SKY-001")]
    public async Task The_prefetch_fetches_the_chosen_survey_and_skips_targets_outside_it()
    {
        var request = new PlanRequest(_fixture.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue());
        var rig = (await new PlanService().RunAsync(request)).Rig!;
        var catalogue = new[] { new Target("M31", 0.712, 41.27), new Target("NGC2070", 5.645, -69.1) };

        var requests = SurveyPrefetch.Requests(rig, new[] { "M31", "NGC2070" }, Array.Empty<Project>(), catalogue, out var skipped, SkySurveys.PanStarrs);

        Assert.Equal(SkySurveys.PanStarrs.Id, Assert.Single(requests).Survey);
        Assert.Equal(1, skipped);   // the Tarantula is south of Pan-STARRS
        Assert.Equal(2, SurveyPrefetch.Requests(rig, new[] { "M31", "NGC2070" }, Array.Empty<Project>(), catalogue, out _, SkySurveys.TwoMass).Count);
    }
}
