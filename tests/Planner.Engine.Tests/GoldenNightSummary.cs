using System.Text.Json;
using Planner.Engine;

namespace Planner.Engine.Tests;

/// <summary>Astropy golden data from tools/golden/night_summary.py, read from the test output folder.</summary>
public sealed record GoldenSite(string Name, double Lat, double Lon, double Elev, string Tz);

public sealed record GoldenCase(
    string Site,
    string LocalDate,
    DateTime SearchStartUtc,
    double MinSunAltitudeDeg,
    DateTime? DuskUtc,
    DateTime? DawnUtc,
    DateTime? SunsetUtc,
    DateTime? CivilDuskUtc,
    DateTime? NauticalDuskUtc,
    DateTime? NauticalDawnUtc,
    DateTime? CivilDawnUtc,
    DateTime? SunriseUtc,
    DateTime[] MoonRiseUtc,
    DateTime[] MoonSetUtc,
    double MoonIlluminationPercentAtLocalMidnight,
    bool NarrowbandOnly = false,
    DateTime? AstronomicalDuskUtc = null,
    DateTime? AstronomicalDawnUtc = null)
{
    public override string ToString() => $"{Site} {LocalDate}";
}

public sealed record GoldenFile(GoldenSite[] Sites, GoldenCase[] Cases);

public static class GoldenNightSummary
{
    private static readonly Lazy<GoldenFile> File = new(() =>
    {
        var path = Path.Combine(AppContext.BaseDirectory, "golden", "night_summary.json");
        return JsonSerializer.Deserialize<GoldenFile>(
            System.IO.File.ReadAllText(path),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
    });

    public static IEnumerable<object[]> Cases() => File.Value.Cases.Select(c => new object[] { c });

    public static GoldenCase CaseFor(string site, string localDate) =>
        File.Value.Cases.Single(c => c.Site == site && c.LocalDate == localDate);

    public static Site SiteFor(GoldenCase c)
    {
        var s = File.Value.Sites.Single(x => x.Name == c.Site);
        return new Site(s.Name, s.Lat, s.Lon, s.Elev, s.Tz);
    }

    public static Night NightFor(GoldenCase c) =>
        new(DateOnly.Parse(c.LocalDate), DateTime.SpecifyKind(c.SearchStartUtc, DateTimeKind.Utc));
}
