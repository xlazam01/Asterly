using System.Text.Json;
using Planner.Engine;

namespace Planner.Engine.Tests;

/// <summary>Golden data from tools/golden/moonlight.py: Astropy geometry and DESI specsim's Krisciunas and Schaefer brightness.</summary>
public sealed record GoldenMoonlight(
    string Site, DateTime Utc, string? Target, double? RaHours, double? DecDeg, double MoonAltitudeDeg, double SkyAltitudeDeg,
    double SeparationDeg, double PhaseAngleDeg, double MoonMag)
{
    public override string ToString() => $"{Site} {Utc:yyyy-MM-dd HH:mm} {Target ?? "zenith"}";
}

/// <summary>Moonlight through the night (#209): the Krisciunas and Schaefer model against specsim, and the curve's rules.</summary>
public class MoonlightTests
{
    private sealed record LightSite(string Name, double Lat, double Lon, double Elev);

    private sealed record GoldenFile(double Extinction, LightSite[] Sites, GoldenMoonlight[] Cases);

    private static readonly Lazy<GoldenFile> File = new(() => JsonSerializer.Deserialize<GoldenFile>(
        System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "golden", "moonlight.json")),
        new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!);

    public static IEnumerable<object[]> Cases() => File.Value.Cases.Select(c => new object[] { c });

    private static Site SiteOf(string name)
    {
        var s = File.Value.Sites.Single(x => x.Name == name);
        return new Site(s.Name, s.Lat, s.Lon, s.Elev, "UTC");
    }

    private static DateTime Utc(DateTime t) => DateTime.SpecifyKind(t, DateTimeKind.Utc);

    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("Requirement", "COND-010")]
    public void The_model_matches_specsim_for_the_same_geometry(GoldenMoonlight golden)
    {
        // The formula alone: specsim's inputs give specsim's brightness.
        var nanoLamberts = Moonlight.MoonNanoLamberts(
            golden.PhaseAngleDeg, 90 - golden.MoonAltitudeDeg, 90 - golden.SkyAltitudeDeg, golden.SeparationDeg, File.Value.Extinction);

        Assert.InRange(Moonlight.Magnitude(nanoLamberts) - golden.MoonMag, -0.001, 0.001);
    }

    /// <summary>
    /// The engine's own geometry (Astronomy Engine) against Astropy's, through the model. The geometry agrees to hundredths of a degree;
    /// 0.02 mag is far inside the model's own accuracy (about 0.3 mag, shown on the page).
    /// </summary>
    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("Requirement", "COND-010")]
    public void The_nights_moonlight_matches_astropy_and_specsim(GoldenMoonlight golden)
    {
        var target = golden.RaHours is { } ra && golden.DecDeg is { } dec ? (ra, dec) : ((double, double)?)null;
        var at = Utc(golden.Utc);
        var night = Moonlight.For(SiteOf(golden.Site), at, at, TimeSpan.FromMinutes(10), target, Moonlight.DarkSkyMag, File.Value.Extinction);
        var sample = Assert.Single(night.Samples);

        Assert.InRange(sample.MoonAltitudeDeg - golden.MoonAltitudeDeg, -0.05, 0.05);
        Assert.InRange(sample.TargetAltitudeDeg - golden.SkyAltitudeDeg, -0.05, 0.05);
        Assert.InRange(sample.SeparationDeg - golden.SeparationDeg, -0.05, 0.05);
        Assert.InRange(sample.PhaseAngleDeg - golden.PhaseAngleDeg, -0.05, 0.05);
        Assert.InRange(Moonlight.Magnitude(sample.MoonNanoLamberts!.Value) - golden.MoonMag, -0.02, 0.02);
    }

    [Fact]
    [Trait("Requirement", "COND-010")]
    public void Specsims_printed_example_is_reproduced()
    {
        // specsim's documented example: observation 20° from the zenith, the Moon 70°, 50° apart, phase 0.25 (45°), k = 0.15.
        var mag = Moonlight.Magnitude(Moonlight.MoonNanoLamberts(45, 70, 20, 50, 0.15));

        Assert.Equal(19.855, mag, 3);
    }

    [Fact]
    [Trait("Requirement", "COND-010")]
    public void The_moon_adds_nothing_while_down_and_the_sky_is_measured_against_the_baseline()
    {
        var site = SiteOf("prague");
        // 2026-11-17/18 at Prague: a first-quarter Moon up in the evening that sets around midnight.
        var night = Moonlight.For(site, new DateTime(2026, 11, 17, 16, 0, 0, DateTimeKind.Utc), new DateTime(2026, 11, 18, 5, 0, 0, DateTimeKind.Utc),
            TimeSpan.FromMinutes(10), null, 20.0);

        Assert.Equal(20.0, night.BaselineMag);
        Assert.Contains(night.Samples, s => s.MoonAltitudeDeg <= 0);
        Assert.Contains(night.Samples, s => s.MoonAltitudeDeg > 20);
        foreach (var s in night.Samples)
        {
            if (s.MoonAltitudeDeg <= 0)
            {
                Assert.Equal(0, s.MoonNanoLamberts);
                Assert.Equal(20.0, s.SkyMag!.Value, 9);
                Assert.Equal(0, s.BrighterMag!.Value, 9);
            }
            else
            {
                Assert.True(s.MoonNanoLamberts > 0);
                Assert.True(s.SkyMag < 20.0);
                Assert.Equal(20.0 - s.SkyMag!.Value, s.BrighterMag!.Value, 9);
            }
        }
    }

    [Fact]
    [Trait("Requirement", "COND-010")]
    public void A_target_under_the_horizon_has_no_brightness()
    {
        // M8 (declination -24°) from Prague at local midnight in December is far below the horizon.
        var at = new DateTime(2026, 12, 20, 23, 0, 0, DateTimeKind.Utc);
        var sample = Moonlight.For(SiteOf("prague"), at, at, TimeSpan.FromMinutes(10), (18.06, -24.39), Moonlight.DarkSkyMag).Samples.Single();

        Assert.True(sample.TargetAltitudeDeg < 0);
        Assert.Null(sample.SkyMag);
        Assert.Null(sample.BrighterMag);
    }

    [Fact]
    [Trait("Requirement", "COND-010")]
    public void A_bortle_class_becomes_the_usual_sqm_value()
    {
        Assert.Equal(21.6, Moonlight.BaselineFor(null).Mag);
        Assert.False(Moonlight.BaselineFor(null).FromSite);
        var sqm = Moonlight.BaselineFor(new SkyDarkness(SkyDarknessKind.MeasuredSqm, 20.3));
        Assert.Equal(20.3, sqm.Mag);
        Assert.True(sqm.FromSite);
        // Bortle 4 spans SQM 20.49 to 21.69 in the steps the Site page uses; the middle stands for the class.
        Assert.Equal(21.09, Moonlight.BaselineFor(new SkyDarkness(SkyDarknessKind.ManualBortle, 4)).Mag, 2);
        Assert.True(Moonlight.BaselineFor(new SkyDarkness(SkyDarknessKind.ManualBortle, 9)).Mag < 17.8);
    }
}
