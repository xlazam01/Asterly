using System.Text.Json;
using Planner.Engine;

namespace Planner.Engine.Tests;

public sealed record GoldenPhase(int Quarter, DateTime Utc);

public sealed record GoldenApsis(DateTime Utc, double DistanceKm);

/// <summary>Astropy golden data from tools/golden/moon_month.py.</summary>
public sealed record GoldenMoonMonth(
    DateTime Utc, DateTime LastNewUtc, double AgeDays, GoldenPhase[] NextPhases, double DistanceKm, double DiameterDeg,
    GoldenApsis NextPerigee, GoldenApsis NextApogee)
{
    public override string ToString() => Utc.ToString("yyyy-MM-dd HH:mm");
}

/// <summary>The Moon's month on Sky and Moon (#205, #206): phases, age, distance and apsides against Astropy; the nights ahead (#200, #202).</summary>
public class MoonMonthTests
{
    private sealed record GoldenFile(GoldenMoonMonth[] Cases);

    private static readonly Lazy<GoldenFile> File = new(() => JsonSerializer.Deserialize<GoldenFile>(
        System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "golden", "moon_month.json")),
        new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!);

    public static IEnumerable<object[]> Cases() => File.Value.Cases.Select(c => new object[] { c });

    /// <summary>
    /// Astronomy Engine's and Astropy's lunar series differ by up to about 50 km in distance (0.013 %); the page shows the distance to
    /// 100 km and the size to whole percent, so 60 km is far inside what is shown.
    /// </summary>
    private const double DistanceKm = 60;

    private static DateTime Utc(DateTime t) => DateTime.SpecifyKind(t, DateTimeKind.Utc);

    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("Requirement", "COND-002")]
    public void Phases_and_age_match_astropy(GoldenMoonMonth golden)
    {
        var facts = MoonMonth.At(Utc(golden.Utc));

        Assert.InRange((facts.LastNewUtc - Utc(golden.LastNewUtc)).TotalMinutes, -2, 2);
        Assert.InRange(facts.AgeDays - golden.AgeDays, -0.002, 0.002);
        Assert.Equal(golden.NextPhases.Select(p => (MoonQuarter)p.Quarter), facts.NextPhases.Select(p => p.Quarter));
        foreach (var (phase, expected) in facts.NextPhases.Zip(golden.NextPhases))
            Assert.InRange((phase.Utc - Utc(expected.Utc)).TotalMinutes, -2, 2);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("Requirement", "COND-002")]
    public void Distance_size_and_apsides_match_astropy(GoldenMoonMonth golden)
    {
        var facts = MoonMonth.At(Utc(golden.Utc));

        Assert.InRange(facts.DistanceKm - golden.DistanceKm, -DistanceKm, DistanceKm);
        Assert.InRange(facts.DiameterDeg - golden.DiameterDeg, -0.0001, 0.0001);
        // The distance is flat at its extremes, so the time of an apsis is less sharp than its distance.
        Assert.True(facts.NextPerigee.Perigee);
        Assert.InRange((facts.NextPerigee.Utc - Utc(golden.NextPerigee.Utc)).TotalHours, -1, 1);
        Assert.InRange(facts.NextPerigee.DistanceKm - golden.NextPerigee.DistanceKm, -DistanceKm, DistanceKm);
        Assert.False(facts.NextApogee.Perigee);
        Assert.InRange((facts.NextApogee.Utc - Utc(golden.NextApogee.Utc)).TotalHours, -1, 1);
        Assert.InRange(facts.NextApogee.DistanceKm - golden.NextApogee.DistanceKm, -DistanceKm, DistanceKm);
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public void The_nights_ahead_have_the_same_moon_free_hours_as_the_season()
    {
        var nightCase = GoldenNightSummary.CaseFor("prague", "2026-10-21");
        var site = GoldenNightSummary.SiteFor(nightCase);
        var first = GoldenNightSummary.NightFor(nightCase);
        var nights = Enumerable.Range(0, 10).Select(d => first with { LocalDate = first.LocalDate.AddDays(d), SearchStartUtc = first.SearchStartUtc.AddDays(d) }).ToList();

        var month = MoonMonth.Nights(site, nights);
        var season = SeasonPlanner.Plan(site, nights, Array.Empty<Target>());

        foreach (var (moon, night) in month.Zip(season.Nights))
        {
            Assert.Equal(night.DarkHours, moon.DarkHours, 6);
            Assert.InRange(moon.MoonFreeHours - night.MoonFreeHours, -0.09, 0.09);
            Assert.All(moon.MoonFree, w => Assert.True(w.StartUtc >= moon.DuskUtc && w.EndUtc <= moon.DawnUtc));
        }

        // Lit at local midnight as in a night's plan, against Astropy.
        Assert.InRange(month[0].IlluminationPercent - nightCase.MoonIlluminationPercentAtLocalMidnight, -0.5, 0.5);
    }
}
