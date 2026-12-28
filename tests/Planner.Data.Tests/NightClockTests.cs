using System.Text.Json;
using Planner.Data;
using Planner.Engine;

namespace Planner.Data.Tests;

public class NightClockTests
{
    public sealed record GoldenSite(string Name, double Lat, double Lon, double Elev, string Tz);

    public sealed record GoldenCase(string Site, string LocalDate, DateTime SearchStartUtc)
    {
        public override string ToString() => $"{Site} {LocalDate}";
    }

    public sealed record GoldenFile(GoldenSite[] Sites, GoldenCase[] Cases);

    private static readonly Lazy<GoldenFile> Golden = new(() =>
        JsonSerializer.Deserialize<GoldenFile>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "golden", "night_summary.json")),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!);

    public static IEnumerable<object[]> GoldenCases() => Golden.Value.Cases.Select(c => new object[] { c });

    private static Site Prague => new("home", 50.0755, 14.4378, 250, "Europe/Prague");

    [Theory]
    [MemberData(nameof(GoldenCases))]
    [Trait("Requirement", "COND-001")]
    public void Local_noon_of_the_date_resolves_to_the_golden_utc_instant(GoldenCase golden)
    {
        var tz = Golden.Value.Sites.Single(s => s.Name == golden.Site).Tz;
        var site = new Site(golden.Site, 0, 0, 0, tz);

        var night = NightClock.ForLocalDate(site, DateOnly.Parse(golden.LocalDate));

        Assert.Equal(DateOnly.Parse(golden.LocalDate), night.LocalDate);
        Assert.Equal(DateTime.SpecifyKind(golden.SearchStartUtc, DateTimeKind.Utc), night.SearchStartUtc);
    }

    [Theory]
    [InlineData("2026-10-21T14:00:00Z", "2026-10-21")] // 16:00 local: tonight is today's night
    [InlineData("2026-10-21T22:00:00Z", "2026-10-21")] // 00:00 local on the 22nd: still the night that began the 21st
    [InlineData("2026-10-22T01:30:00Z", "2026-10-21")] // 03:30 local
    [InlineData("2026-10-22T03:55:00Z", "2026-10-21")] // 05:55 local: still dark for narrowband (nautical dawn is at 06:24, #243)
    [InlineData("2026-10-22T04:30:00Z", "2026-10-22")] // 06:30 local: that night is over, tonight is the coming one
    [InlineData("2026-10-22T09:59:00Z", "2026-10-22")] // 11:59 local
    [InlineData("2026-10-22T10:00:00Z", "2026-10-22")] // 12:00 local
    [Trait("Requirement", "COND-001")]
    public void Tonight_after_local_midnight_means_the_evening_before_until_its_dawn(string nowUtc, string expectedDate)
    {
        var now = DateTimeOffset.Parse(nowUtc);

        var night = NightClock.Tonight(Prague, now);

        Assert.Equal(DateOnly.Parse(expectedDate), night.LocalDate);
    }
}
