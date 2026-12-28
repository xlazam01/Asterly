using CosineKitty;
using Planner.Engine;

namespace Planner.Engine.Tests;

public class SkyProfileTests
{
    private static readonly TimeSpan Edge = TimeSpan.FromMinutes(2);

    private static (Pick Pick, NightSummary Night, Site Site) PlanFor(string site, string localDate, Target target)
    {
        var night = GoldenNightSummary.CaseFor(site, localDate);
        var siteModel = GoldenNightSummary.SiteFor(night);
        var plan = NightPlanner.Plan(siteModel, GoldenNightSummary.NightFor(night), new[] { target });
        return (plan.Picks[0], plan.Night, siteModel);
    }

    [Theory]
    [MemberData(nameof(GoldenTargetWindows.Cases), MemberType = typeof(GoldenTargetWindows))]
    [Trait("Requirement", "UI-002")]
    public void Samples_inside_an_astropy_window_are_above_the_limit_and_the_profile_spans_the_night(GoldenWindowCase golden)
    {
        var (pick, night, _) = PlanFor(golden.Site, golden.LocalDate, GoldenTargetWindows.TargetFor(golden));
        var sky = pick.Sky!;

        // The axis runs from sunset to sunrise so the twilight on either side of the night can be drawn.
        Assert.Equal(night.Twilight!.SunsetUtc, sky.TimesUtc[0]);
        Assert.Equal(night.Twilight.SunriseUtc, sky.TimesUtc[^1]);
        Assert.Equal(sky.TimesUtc.Count, sky.TargetAltitudeDeg.Count);
        Assert.Equal(sky.TimesUtc.Count, sky.LimitDeg.Count);
        Assert.Equal(sky.TimesUtc.Count, sky.MoonAltitudeDeg.Count);

        // Thinned to about one sample every ten minutes: enough to draw, far fewer than the engine's one a minute.
        var minutes = (night.Twilight.SunriseUtc - night.Twilight.SunsetUtc).TotalMinutes;
        Assert.InRange(sky.TimesUtc.Count, minutes / 10 - 1, minutes / 10 + 2);

        var inside = 0;
        for (var i = 0; i < sky.TimesUtc.Count; i++)
        {
            var time = sky.TimesUtc[i];
            if (golden.Windows.Any(w => time >= w.StartUtc + Edge && time <= w.EndUtc - Edge))
            {
                inside++;
                Assert.True(sky.TargetAltitudeDeg[i] >= sky.LimitDeg[i], $"{time:O}: {sky.TargetAltitudeDeg[i]} below {sky.LimitDeg[i]}");
            }
        }

        if (golden.Windows.Length > 0)
            Assert.True(inside > 0, "no sample fell inside a golden window");
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public void The_moon_track_matches_the_astronomy_library_at_each_sample()
    {
        var golden = ((IEnumerable<object[]>)GoldenTargetWindows.Cases()).Select(c => (GoldenWindowCase)c[0]).First();
        var (pick, _, site) = PlanFor(golden.Site, golden.LocalDate, GoldenTargetWindows.TargetFor(golden));
        var observer = new Observer(site.LatitudeDeg, site.LongitudeDeg, site.ElevationM);
        var sky = pick.Sky!;

        for (var i = 0; i < sky.TimesUtc.Count; i += 5)
        {
            var time = new AstroTime(sky.TimesUtc[i]);
            var equator = Astronomy.Equator(Body.Moon, time, observer, EquatorEpoch.OfDate, Aberration.Corrected);
            var expected = Astronomy.Horizon(time, observer, equator.ra, equator.dec, Refraction.None).altitude;
            Assert.Equal(expected, sky.MoonAltitudeDeg[i], 3);
        }
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public void The_target_azimuth_matches_the_astronomy_library_at_each_sample()
    {
        foreach (var golden in ((IEnumerable<object[]>)GoldenTargetWindows.Cases()).Select(c => (GoldenWindowCase)c[0]).Take(6))
        {
            var target = GoldenTargetWindows.TargetFor(golden);
            var (pick, _, site) = PlanFor(golden.Site, golden.LocalDate, target);
            var observer = new Observer(site.LatitudeDeg, site.LongitudeDeg, site.ElevationM);
            var sky = pick.Sky!;
            Assert.Equal(sky.TimesUtc.Count, sky.TargetAzimuthDeg.Count);

            for (var i = 0; i < sky.TimesUtc.Count; i += 7)
            {
                var time = new AstroTime(sky.TimesUtc[i]);
                var j2000 = Astronomy.VectorFromSphere(new Spherical(target.DecDeg, target.RaHours * 15.0, 1.0), time);
                var ofDate = Astronomy.EquatorFromVector(Astronomy.RotateVector(Astronomy.Rotation_EQJ_EQD(time), j2000));
                var expected = Astronomy.Horizon(time, observer, ofDate.ra, ofDate.dec, Refraction.None);
                Assert.Equal(expected.azimuth, sky.TargetAzimuthDeg[i], 2);
                Assert.Equal(expected.altitude, sky.TargetAltitudeDeg[i], 2);
            }
        }
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public void The_moon_track_covers_the_24_hours_from_local_noon_and_matches_the_astronomy_library()
    {
        var golden = ((IEnumerable<object[]>)GoldenTargetWindows.Cases()).Select(c => (GoldenWindowCase)c[0]).First();
        var (_, night, site) = PlanFor(golden.Site, golden.LocalDate, GoldenTargetWindows.TargetFor(golden));
        var track = night.MoonTrack!;
        var observer = new Observer(site.LatitudeDeg, site.LongitudeDeg, site.ElevationM);

        Assert.Equal(night.Night.SearchStartUtc, track.TimesUtc[0]);
        Assert.Equal(night.Night.SearchStartUtc.AddHours(24), track.TimesUtc[^1]);
        Assert.Equal(track.TimesUtc.Count, track.AltitudeDeg.Count);
        Assert.InRange(track.TimesUtc.Count, 24 * 6, 24 * 6 + 2);   // about one sample every ten minutes

        for (var i = 0; i < track.TimesUtc.Count; i += 11)
        {
            var time = new AstroTime(track.TimesUtc[i]);
            var equator = Astronomy.Equator(Body.Moon, time, observer, EquatorEpoch.OfDate, Aberration.Corrected);
            Assert.Equal(Astronomy.Horizon(time, observer, equator.ra, equator.dec, Refraction.None).altitude, track.AltitudeDeg[i], 3);
        }
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public void Moon_blocked_stretches_are_given_for_a_broadband_target_and_empty_for_narrowband()
    {
        var cases = ((IEnumerable<object[]>)GoldenTargetWindows.Cases()).Select(c => (GoldenWindowCase)c[0]).ToList();
        var blockedSomewhere = false;
        foreach (var golden in cases)
        {
            var target = GoldenTargetWindows.TargetFor(golden);
            var (broadband, _, _) = PlanFor(golden.Site, golden.LocalDate, target with { Mode = ImagingMode.Broadband });
            var (narrowband, _, _) = PlanFor(golden.Site, golden.LocalDate, target with { Mode = ImagingMode.Narrowband });

            Assert.Empty(narrowband.Sky!.MoonBlocked);
            blockedSomewhere |= broadband.Sky!.MoonBlocked.Count > 0;
        }

        Assert.True(blockedSomewhere, "the golden set never has the Moon blocking a broadband target");
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public void The_score_breakdown_is_kept_so_a_view_can_show_where_the_points_came_from()
    {
        var golden = ((IEnumerable<object[]>)GoldenTargetWindows.Cases()).Select(c => (GoldenWindowCase)c[0]).First();
        var (pick, _, _) = PlanFor(golden.Site, golden.LocalDate, GoldenTargetWindows.TargetFor(golden));

        Assert.NotNull(pick.Breakdown);
        Assert.Equal(pick.Score, pick.Breakdown!.Total);
        Assert.True(pick.UsableHours <= 6.0);                                       // below six hours the hours part is 0.9 x hours / 6
        Assert.Equal(0.9 * pick.UsableHours / 6.0, pick.Breakdown.HoursPart, 6);
    }
}
