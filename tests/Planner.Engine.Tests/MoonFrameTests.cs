using System.Text.Json;
using Planner.Engine;

namespace Planner.Engine.Tests;

/// <summary>JPL Horizons golden data from tools/golden/moon_frame.py.</summary>
public sealed record GoldenMoonFrame(
    string Site, DateTime Utc, double MoonAltitudeDeg, double LitPercent, double LibrationLonDeg, double LibrationLatDeg,
    double SubSolarLonDeg, double SubSolarLatDeg, double ColongitudeDeg)
{
    public override string ToString() => $"{Site} {Utc:yyyy-MM-dd HH:mm}";
}

/// <summary>The Moon's frame on Sky and Moon (#207, #208): libration and colongitude against JPL Horizons, the instant and the terminator band.</summary>
public class MoonFrameTests
{
    private sealed record FrameSite(string Name, double Lat, double Lon, double Elev);

    private sealed record GoldenFile(FrameSite[] Sites, GoldenMoonFrame[] Cases);

    private static readonly Lazy<GoldenFile> File = new(() => JsonSerializer.Deserialize<GoldenFile>(
        System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "golden", "moon_frame.json")),
        new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!);

    public static IEnumerable<object[]> Cases() => File.Value.Cases.Select(c => new object[] { c });

    /// <summary>The owner's tolerance (2026-11-16): the page shows tenths of a degree.</summary>
    private const double Tolerance = 0.1;

    private static Site SiteOf(string name)
    {
        var s = File.Value.Sites.Single(x => x.Name == name);
        return new Site(s.Name, s.Lat, s.Lon, s.Elev, "UTC");
    }

    private static DateTime Utc(DateTime t) => DateTime.SpecifyKind(t, DateTimeKind.Utc);

    private static double Apart(double a, double b) => ((a - b + 540) % 360) - 180;

    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("Requirement", "COND-009")]
    public void Topocentric_libration_matches_horizons(GoldenMoonFrame golden)
    {
        var view = MoonFrame.At(SiteOf(golden.Site), Utc(golden.Utc));

        Assert.InRange(Apart(view.LibrationLonDeg, golden.LibrationLonDeg), -Tolerance, Tolerance);
        Assert.InRange(view.LibrationLatDeg - golden.LibrationLatDeg, -Tolerance, Tolerance);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("Requirement", "COND-009")]
    public void Sub_solar_point_and_colongitude_match_horizons(GoldenMoonFrame golden)
    {
        var view = MoonFrame.At(SiteOf(golden.Site), Utc(golden.Utc));

        Assert.InRange(Apart(view.SubSolarLonDeg, golden.SubSolarLonDeg), -Tolerance, Tolerance);
        Assert.InRange(view.SubSolarLatDeg - golden.SubSolarLatDeg, -Tolerance, Tolerance);
        Assert.InRange(Apart(view.ColongitudeDeg, golden.ColongitudeDeg), -Tolerance, Tolerance);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("Requirement", "COND-009")]
    public void Lit_fraction_for_the_picture_is_near_horizons(GoldenMoonFrame golden)
    {
        // Seen from the Site, as Horizons gives it (the geocentric fraction differs by up to 0.7 % of the disc).
        var view = MoonFrame.At(SiteOf(golden.Site), Utc(golden.Utc));

        Assert.InRange(view.LitFraction * 100 - golden.LitPercent, -0.1, 0.1);
    }

    [Fact]
    [Trait("Requirement", "COND-009")]
    public void The_diurnal_libration_is_in_the_golden_data()
    {
        // The parallax matters: the same instant from Prague and Sydney differs by more than the tolerance in the golden data.
        var byUtc = File.Value.Cases.GroupBy(c => c.Utc).ToList();
        Assert.Contains(byUtc, g => g.Max(c => c.LibrationLatDeg) - g.Min(c => c.LibrationLatDeg) > 0.5);
    }

    [Fact]
    [Trait("Requirement", "COND-009")]
    public void The_instant_is_when_the_moon_is_highest_in_the_dark()
    {
        var site = new Site("prague", 50.0755, 14.4378, 250, "Europe/Prague");
        // 2026-11-24: a waxing gibbous Moon up all evening, culminating before midnight.
        var dusk = new DateTime(2026, 11, 24, 15, 50, 0, DateTimeKind.Utc);
        var dawn = new DateTime(2026, 11, 25, 5, 0, 0, DateTimeKind.Utc);
        var midnight = new DateTime(2026, 11, 24, 23, 0, 0, DateTimeKind.Utc);

        var instant = MoonFrame.InstantFor(site, dusk, dawn, midnight);

        Assert.InRange(instant, dusk, dawn);
        Assert.NotEqual(midnight, instant);
        var at = Altitude(site, instant);
        for (var t = dusk; t <= dawn; t = t.AddMinutes(5))
            Assert.True(Altitude(site, t) <= at + 1e-6, $"{t:HH:mm} is higher than the chosen {instant:HH:mm}");
    }

    [Fact]
    [Trait("Requirement", "COND-009")]
    public void Without_the_moon_up_in_the_dark_the_instant_is_local_midnight()
    {
        var site = new Site("prague", 50.0755, 14.4378, 250, "Europe/Prague");
        // 2026-11-09: new Moon, up only by day.
        var dusk = new DateTime(2026, 11, 9, 15, 55, 0, DateTimeKind.Utc);
        var dawn = new DateTime(2026, 11, 10, 5, 0, 0, DateTimeKind.Utc);
        var midnight = new DateTime(2026, 11, 9, 23, 0, 0, DateTimeKind.Utc);
        for (var t = dusk; t <= dawn; t = t.AddMinutes(10))
            Assert.True(Altitude(site, t) <= 0, "the test night needs the Moon down all through the dark");

        Assert.Equal(midnight, MoonFrame.InstantFor(site, dusk, dawn, midnight));
    }

    [Fact]
    [Trait("Requirement", "COND-009")]
    public void Terminator_features_lie_in_the_band_on_the_lit_side_nearest_first()
    {
        foreach (var golden in File.Value.Cases)
        {
            var view = MoonFrame.At(SiteOf(golden.Site), Utc(golden.Utc));
            var on = MoonFrame.OnTerminator(view);

            Assert.True(on.Count <= MoonFrame.MaxTerminatorFeatures);
            Assert.Equal(on.OrderBy(f => f.IntoLitDeg).Select(f => f.IntoLitDeg), on.Select(f => f.IntoLitDeg));
            foreach (var f in on)
            {
                Assert.InRange(f.IntoLitDeg, 0, MoonFrame.TerminatorBandDeg);
                // Lit: within 90° of the sub-solar longitude, and the terminator it is named for is the one 90° away on that side.
                var fromSun = Apart(f.Feature.LonDeg, view.SubSolarLonDeg);
                Assert.InRange(Math.Abs(fromSun), 90 - MoonFrame.TerminatorBandDeg - 1e-9, 90 + 1e-9);
                Assert.Equal(f.Morning, fromSun < 0);
                Assert.True(MoonFrame.Visible(view, f.Feature));
            }

            // Every visible feature in the band is named, unless six nearer ones already are.
            var inBand = MoonFrame.Features.Count(feature => MoonFrame.Visible(view, feature)
                && Math.Abs(Apart(feature.LonDeg, view.SubSolarLonDeg)) is >= 90 - MoonFrame.TerminatorBandDeg and <= 90);
            Assert.Equal(Math.Min(inBand, MoonFrame.MaxTerminatorFeatures), on.Count);
        }
    }

    [Fact]
    [Trait("Requirement", "COND-009")]
    public void First_quarter_names_the_features_along_the_central_meridian()
    {
        // Near first quarter the colongitude is near 0, so the morning terminator runs near longitude 0: Ptolemaeus, Alphonsus,
        // Arzachel and the Alps lie just east of it on the lit side.
        var view = new MoonView(DateTime.UnixEpoch, 0, 0, 90 - 357.0, 0, 0.5, false);   // colongitude 357°: terminator at 3° E

        var names = MoonFrame.OnTerminator(view).Select(f => f.Feature.Name).ToList();

        Assert.Contains("Montes Caucasus", names);
        Assert.DoesNotContain("Ptolemaeus", names);    // at 1.8° W, still in the dark
        Assert.All(MoonFrame.OnTerminator(view), f => Assert.True(f.Morning));
    }

    private static double Altitude(Site site, DateTime utc)
    {
        var observer = new CosineKitty.Observer(site.LatitudeDeg, site.LongitudeDeg, site.ElevationM);
        var time = new CosineKitty.AstroTime(utc);
        var equ = CosineKitty.Astronomy.Equator(CosineKitty.Body.Moon, time, observer, CosineKitty.EquatorEpoch.OfDate, CosineKitty.Aberration.Corrected);
        return CosineKitty.Astronomy.Horizon(time, observer, equ.ra, equ.dec, CosineKitty.Refraction.None).altitude;
    }
}
