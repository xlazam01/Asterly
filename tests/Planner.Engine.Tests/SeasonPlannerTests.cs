using System.Text.Json;
using Planner.Engine;

namespace Planner.Engine.Tests;

public sealed record GoldenSeasonSite(string Name, double Lat, double Lon, double Elev);

public sealed record GoldenSeasonTarget(string Id, double RaHours, double DecDeg, string Mode);

public sealed record GoldenSeasonNight(
    string Site,
    string LocalDate,
    DateTime SearchStartUtc,
    DateTime? DuskUtc,
    DateTime? DawnUtc,
    double MoonFreeHours,
    Dictionary<string, double>? UsableHours,
    Dictionary<string, bool>? NearLimit);

public sealed record GoldenSeasonFile(GoldenSeasonSite[] Sites, GoldenSeasonTarget[] Targets, GoldenSeasonNight[] Cases);

/// <summary>Season (#111) against Astropy golden data from tools/golden/season.py: every night of 2026 at two sites.</summary>
public sealed class SeasonPlannerTests
{
    private static readonly Lazy<GoldenSeasonFile> Golden = new(() => JsonSerializer.Deserialize<GoldenSeasonFile>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "golden", "season.json")),
        new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!);

    private static readonly Dictionary<string, Season> Planned = new();

    public static IEnumerable<object[]> Sites() => new[] { new object[] { "prague" }, new object[] { "tenerife" } };

    private static (Season Season, GoldenSeasonNight[] Nights) For(string siteName)
    {
        var golden = Golden.Value;
        var nights = golden.Cases.Where(c => c.Site == siteName).ToArray();
        lock (Planned)
        {
            if (!Planned.TryGetValue(siteName, out var season))
            {
                var s = golden.Sites.Single(x => x.Name == siteName);
                var site = new Site(s.Name, s.Lat, s.Lon, s.Elev, "UTC");
                var targets = golden.Targets.Select(t => new Target(t.Id, t.RaHours, t.DecDeg,
                    Mode: t.Mode == "broadband" ? ImagingMode.Broadband : ImagingMode.Narrowband)).ToList();
                season = SeasonPlanner.Plan(site, nights.Select(n => new Night(DateOnly.Parse(n.LocalDate), n.SearchStartUtc)).ToList(), targets);
                Planned[siteName] = season;
            }

            return (season, nights);
        }
    }

    [Theory]
    [MemberData(nameof(Sites))]
    [Trait("Requirement", "PICK-003")]
    public void Every_night_of_the_year_has_the_usable_hours_astropy_gives_within_the_five_minute_sampling(string site)
    {
        var (season, nights) = For(site);

        Assert.Equal(365, season.Nights.Count);
        var compared = 0;
        foreach (var row in season.Rows)
            for (var n = 0; n < nights.Length; n++)
            {
                var golden = nights[n];
                if (golden.UsableHours is null || golden.NearLimit![row.TargetId])
                    continue;

                // Edges of a Moon-blocked stretch fall on the five-minute samples: up to ten minutes per stretch.
                Assert.True(Math.Abs(row.UsableHours[n] - golden.UsableHours[row.TargetId]) <= 0.2,
                    $"{site} {golden.LocalDate} {row.TargetId}: {row.UsableHours[n]:0.###} h, Astropy {golden.UsableHours[row.TargetId]:0.###} h");
                compared++;
            }

        Assert.True(compared > 0.9 * season.Rows.Count * nights.Count(n => n.UsableHours is not null), $"only {compared} target nights compared");
    }

    [Theory]
    [MemberData(nameof(Sites))]
    [Trait("Requirement", "PICK-003")]
    public void The_year_adds_up_to_the_astropy_total_for_each_target(string site)
    {
        var (season, nights) = For(site);

        foreach (var row in season.Rows)
        {
            var golden = nights.Where(n => n.UsableHours is not null).Sum(n => n.UsableHours![row.TargetId]);
            Assert.True(Math.Abs(row.UsableHours.Sum() - golden) <= 0.01 * golden + 1, $"{site} {row.TargetId}: {row.UsableHours.Sum():0.#} h a year, Astropy {golden:0.#} h");
        }
    }

    [Theory]
    [MemberData(nameof(Sites))]
    [Trait("Requirement", "COND-002")]
    public void Each_night_has_the_dark_hours_and_the_moon_free_hours_astropy_gives(string site)
    {
        var (season, nights) = For(site);

        for (var n = 0; n < nights.Length; n++)
        {
            var golden = nights[n];
            var night = season.Nights[n];
            Assert.Equal(DateOnly.Parse(golden.LocalDate), night.LocalDate);
            if (golden.DuskUtc is null)
            {
                Assert.Equal(0.0, night.DarkHours);
                continue;
            }

            var dark = (golden.DawnUtc!.Value - golden.DuskUtc.Value).TotalHours;
            Assert.True(Math.Abs(night.DarkHours - dark) <= 0.02, $"{site} {golden.LocalDate}: {night.DarkHours:0.###} h dark, Astropy {dark:0.###} h");
            Assert.True(Math.Abs(night.MoonFreeHours - golden.MoonFreeHours) <= 0.2,
                $"{site} {golden.LocalDate}: {night.MoonFreeHours:0.###} h Moon-free, Astropy {golden.MoonFreeHours:0.###} h");
        }
    }

    [Fact]
    [Trait("Requirement", "COND-001")]
    public void A_short_night_near_midsummer_has_its_dark_window_in_the_nights_own_plan_too()
    {
        // At Prague in late May the Sun only just goes below -18 degrees; the dawn search used to return the dusk itself.
        var golden = Golden.Value;
        var s = golden.Sites.Single(x => x.Name == "prague");
        var night = golden.Cases.Single(c => c.Site == "prague" && c.LocalDate == "2026-05-22");

        var plan = NightPlanner.Plan(new Site(s.Name, s.Lat, s.Lon, s.Elev, "UTC"), new Night(DateOnly.Parse(night.LocalDate), night.SearchStartUtc));

        // The Season counts the astronomical dark; the night's plan holds it inside its nautical dark (#243).
        Assert.InRange((plan.Night.AstronomicalDawnUtc!.Value - night.DawnUtc!.Value).Duration(), TimeSpan.Zero, TimeSpan.FromMinutes(1));
        Assert.InRange((plan.Night.AstronomicalDuskUtc!.Value - night.DuskUtc!.Value).Duration(), TimeSpan.Zero, TimeSpan.FromMinutes(1));
    }

    [Fact]
    [Trait("Requirement", "PICK-004")]
    public void A_project_in_narrowband_frees_a_broadband_target_from_the_moon_for_the_whole_year()
    {
        var golden = Golden.Value;
        var s = golden.Sites.Single(x => x.Name == "prague");
        var site = new Site(s.Name, s.Lat, s.Lon, s.Elev, "UTC");
        var nights = golden.Cases.Where(c => c.Site == "prague").Take(60).Select(n => new Night(DateOnly.Parse(n.LocalDate), n.SearchStartUtc)).ToList();
        var m42 = new Target("M42", 5.58814, -5.3911, Mode: ImagingMode.Broadband);
        var project = new Project("orion", "M42", ProjectState.Active, ImagingModeChoice.Narrowband, FramingMode.SingleFrame,
            Array.Empty<HourGoal>(), Array.Empty<ProgressHours>());

        var plain = SeasonPlanner.Plan(site, nights, new[] { m42 }).Rows.Single();
        var narrow = SeasonPlanner.Plan(site, nights, new[] { m42 }, new[] { project }).Rows.Single();

        Assert.Equal(ImagingMode.Narrowband, narrow.Mode);
        Assert.True(narrow.UsableHours.Sum() > plain.UsableHours.Sum());
        Assert.All(narrow.UsableHours.Zip(plain.UsableHours), pair => Assert.True(pair.First >= pair.Second - 1e-9));
    }

    [Theory]
    [MemberData(nameof(Sites))]
    [Trait("Requirement", "PICK-011")]
    public void Each_night_keeps_its_usable_windows_and_they_add_up_to_its_hours(string site)
    {
        var (season, nights) = For(site);

        foreach (var row in season.Rows)
        {
            Assert.Equal(nights.Length, row.Windows.Count);
            for (var n = 0; n < nights.Length; n++)
            {
                Assert.Equal(row.UsableHours[n], row.Windows[n].Sum(w => w.Duration.TotalHours), 9);
                Assert.All(row.Windows[n], w => Assert.True(w.StartUtc < w.EndUtc));
                if (nights[n].DuskUtc is { } dusk)
                    Assert.All(row.Windows[n], w => Assert.True(w.StartUtc >= dusk.AddMinutes(-1) && w.EndUtc <= nights[n].DawnUtc!.Value.AddMinutes(1)));
            }
        }
    }
}
