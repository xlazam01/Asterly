using Planner.Engine;

namespace Planner.Engine.Tests;

/// <summary>The Moon's path for charts: where it is in the sky and whether the Site's horizon hides it, against Astropy.</summary>
public class MoonTrackTests
{
    /// <summary>The track is sampled about every ten minutes; between samples it is read off a straight line.</summary>
    private static double At(MoonTrack track, IReadOnlyList<double> values, DateTime utc, bool angle = false)
    {
        var i = Enumerable.Range(0, track.TimesUtc.Count - 1).First(k => track.TimesUtc[k + 1] >= utc);
        var f = (utc - track.TimesUtc[i]).TotalSeconds / (track.TimesUtc[i + 1] - track.TimesUtc[i]).TotalSeconds;
        var step = values[i + 1] - values[i];
        if (angle)
            step = ((step + 540.0) % 360.0) - 180.0;
        return values[i] + f * step;
    }

    private static double Apart(double a, double b) => Math.Abs(((a - b + 540.0) % 360.0) - 180.0);

    [Theory]
    [MemberData(nameof(GoldenTargetWindows.MoonCases), MemberType = typeof(GoldenTargetWindows))]
    [Trait("Requirement", "COND-002")]
    public void The_moons_path_and_the_horizon_in_its_direction_match_astropy(GoldenMoonCase golden)
    {
        var nightCase = GoldenNightSummary.CaseFor(golden.Site, golden.LocalDate);
        var horizon = GoldenTargetWindows.Horizon();
        var site = GoldenNightSummary.SiteFor(nightCase) with { Horizons = new[] { horizon } };
        var applies = DateOnly.Parse(golden.LocalDate) >= horizon.EffectiveFrom;

        var track = NightPlanner.Plan(site, GoldenNightSummary.NightFor(nightCase)).Night.MoonTrack!;

        // Near the zenith or the nadir the path turns sharply and the azimuth swings fast, so a straight line between samples cuts
        // the corner there; those samples are left out.
        var checkable = golden.Track.Where(s => Math.Abs(s.AltitudeDeg) < 80).ToList();
        Assert.NotEmpty(checkable);
        foreach (var sample in checkable)
        {
            Assert.InRange(At(track, track.AltitudeDeg, sample.Utc) - sample.AltitudeDeg, -0.3, 0.3);
            Assert.True(Apart(At(track, track.AzimuthDeg!, sample.Utc, angle: true), sample.AzimuthDeg) < 0.5,
                $"azimuth at {sample.Utc:HH:mm}: {At(track, track.AzimuthDeg!, sample.Utc, angle: true):0.00} against {sample.AzimuthDeg:0.00}");
            // Next to a corner of the Horizon (from 150 to 165 it rises 40 degrees) a straight line between samples cuts it too.
            if (applies && horizon.Points.Any(p => Apart(p.AzimuthDeg, sample.AzimuthDeg) < 3.0))
                continue;
            var expected = applies ? sample.HorizonDeg : 0.0;
            Assert.InRange(At(track, track.HorizonDeg!, sample.Utc) - expected, -0.5, 0.5);
        }
    }
}
