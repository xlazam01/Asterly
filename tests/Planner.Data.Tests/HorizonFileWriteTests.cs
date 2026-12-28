using Planner.Data;
using Planner.Engine;

namespace Planner.Data.Tests;

public sealed class HorizonFileWriteTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("asterly-horizon-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string PathOf(string site) => Path.Combine(_folder, "horizons", site + ".json");

    private static HorizonEntry Entry(string date, string? source, params (double Az, double Alt)[] points) => new(
        new Horizon(DateOnly.Parse(date), points.Select(p => new HorizonPoint(p.Az, p.Alt)).ToList()), source);

    [Fact]
    [Trait("Requirement", "DATA-010")]
    public void Dated_horizons_are_written_in_date_order_with_their_source_and_read_back_by_the_loader()
    {
        HorizonFile.Write(_folder, "home", new[]
        {
            Entry("2026-03-01", "manual", (0, 12), (180, 30)),
            Entry("2025-09-21", "NINA horizon: skyline.hrz", (90, 20)),
        });

        var entries = HorizonFile.Entries(_folder, "home");
        Assert.Equal(new[] { new DateOnly(2025, 9, 21), new DateOnly(2026, 3, 1) }, entries.Select(e => e.Horizon.EffectiveFrom));
        Assert.Equal(new[] { "NINA horizon: skyline.hrz", "manual" }, entries.Select(e => e.Source));
        Assert.Equal(30, SiteFileHorizons(new DateOnly(2026, 4, 1)).AltitudeAt(180));
    }

    private Horizon SiteFileHorizons(DateOnly on)
    {
        Directory.CreateDirectory(Path.Combine(_folder, "sites"));
        File.WriteAllText(Path.Combine(_folder, "sites", "home.json"), """
            { "schemaVersion": 1, "name": "home", "latitude": 50.0, "longitude": 14.4, "elevationM": 250, "timeZone": "Europe/Prague" }
            """);
        return SiteFile.Load(_folder, "home").HorizonFor(on)!;
    }

    [Fact]
    [Trait("Requirement", "DATA-010")]
    public void Fields_the_owner_added_are_kept_on_the_file_and_on_a_horizon_that_keeps_its_date()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf("home"))!);
        File.WriteAllText(PathOf("home"), """
            { "schemaVersion": 1, "note": "from the garden",
              "horizons": [ { "effectiveFrom": "2025-09-21", "source": "theodolite", "tree": "birch", "points": [ { "azimuth": 0, "altitude": 10 } ] } ] }
            """);

        HorizonFile.Write(_folder, "home", new[] { Entry("2025-09-21", "manual", (0, 15), (200, 25)) });

        var text = File.ReadAllText(PathOf("home"));
        Assert.Contains("\"note\": \"from the garden\"", text);
        Assert.Contains("\"tree\": \"birch\"", text);
        Assert.Equal(15, HorizonFile.Entries(_folder, "home").Single().Horizon.Points[0].AltitudeDeg);
    }

    [Fact]
    [Trait("Requirement", "DATA-010")]
    public void Removing_every_horizon_leaves_an_empty_list_and_the_flat_minimum_altitude_applies()
    {
        HorizonFile.Write(_folder, "home", new[] { Entry("2025-09-21", null, (0, 10)) });

        HorizonFile.Write(_folder, "home", Array.Empty<HorizonEntry>());

        Assert.Empty(HorizonFile.Entries(_folder, "home"));
        Assert.Null(SiteFileHorizons(new DateOnly(2026, 1, 1)));
    }

    [Fact]
    [Trait("Requirement", "DATA-010")]
    public void A_site_without_a_horizon_file_has_no_entries()
    {
        Assert.Empty(HorizonFile.Entries(_folder, "home"));
    }

    [Fact]
    [Trait("Requirement", "DATA-010")]
    public void Two_horizons_from_the_same_date_are_refused()
    {
        var ex = Assert.Throws<DataFileException>(() => HorizonFile.Write(_folder, "home", new[]
        {
            Entry("2025-09-21", null, (0, 10)), Entry("2025-09-21", null, (0, 20)),
        }));

        Assert.Contains("2025-09-21", ex.Message);
        Assert.False(File.Exists(PathOf("home")));
    }

    [Theory]
    [InlineData(400, 10, "azimuth")]
    [InlineData(10, 95, "altitude")]
    [InlineData(10, -1, "altitude")]
    [Trait("Requirement", "DATA-010")]
    public void A_point_the_loader_refuses_is_refused_and_the_file_stays_as_it_was(double azimuth, double altitude, string mentioned)
    {
        HorizonFile.Write(_folder, "home", new[] { Entry("2025-09-21", null, (0, 10)) });
        var before = File.ReadAllText(PathOf("home"));

        var ex = Assert.Throws<DataFileException>(() => HorizonFile.Write(_folder, "home", new[] { Entry("2025-09-21", null, (azimuth, altitude)) }));

        Assert.Contains(mentioned, ex.Message);
        Assert.Equal(before, File.ReadAllText(PathOf("home")));
    }

    [Fact]
    [Trait("Requirement", "DATA-010")]
    public void A_horizon_without_points_is_refused()
    {
        var ex = Assert.Throws<DataFileException>(() => HorizonFile.Write(_folder, "home", new[] { Entry("2025-09-21", null) }));

        Assert.Contains("points", ex.Message);
    }

    [Fact]
    [Trait("Requirement", "DATA-010")]
    public void A_damaged_horizon_file_is_never_overwritten()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf("home"))!);
        File.WriteAllText(PathOf("home"), "{ not json");

        Assert.Throws<DataFileException>(() => HorizonFile.Write(_folder, "home", new[] { Entry("2025-09-21", null, (0, 10)) }));

        Assert.Equal("{ not json", File.ReadAllText(PathOf("home")));
    }
}
