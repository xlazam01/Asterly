using Planner.Data;

namespace Planner.Data.Tests;

public class HorizonFileTests
{
    private const string Valid = """
        {
          "schemaVersion": 1,
          "horizons": [
            { "effectiveFrom": "2026-02-01",
              "points": [ { "azimuth": 0, "altitude": 10 }, { "azimuth": 180, "altitude": 45.5 } ] },
            { "effectiveFrom": "2025-01-01",
              "points": [ { "azimuth": 90, "altitude": 20 } ] }
          ]
        }
        """;

    [Fact]
    [Trait("Requirement", "DATA-001")]
    [Trait("Requirement", "PICK-006")]
    public void Dated_horizons_load_with_their_points()
    {
        var horizons = HorizonFile.Parse(Valid);

        Assert.Equal(2, horizons.Count);
        Assert.Equal(new DateOnly(2026, 2, 1), horizons[0].EffectiveFrom);
        Assert.Equal(2, horizons[0].Points.Count);
        Assert.Equal(45.5, horizons[0].Points[1].AltitudeDeg);
    }

    [Theory]
    [InlineData("\"effectiveFrom\": \"2026-02-01\"", "\"effectiveFrom\": \"February\"", "effectiveFrom")]
    [InlineData("\"azimuth\": 180", "\"azimuth\": 400", "azimuth")]
    [InlineData("\"altitude\": 45.5", "\"altitude\": 95", "altitude")]
    [InlineData("\"schemaVersion\": 1", "\"schemaVersion\": 3", "newer")]
    [Trait("Requirement", "DATA-005")]
    public void Invalid_horizon_files_are_rejected_naming_the_problem(string from, string to, string mentioned)
    {
        var ex = Assert.Throws<DataFileException>(() => HorizonFile.Parse(Valid.Replace(from, to)));

        Assert.Contains(mentioned, ex.Message);
    }

    [Fact]
    [Trait("Requirement", "DATA-001")]
    public void A_horizon_with_no_points_is_rejected()
    {
        var json = """{ "schemaVersion": 1, "horizons": [ { "effectiveFrom": "2026-02-01", "points": [] } ] }""";

        var ex = Assert.Throws<DataFileException>(() => HorizonFile.Parse(json));

        Assert.Contains("points", ex.Message);
    }

    [Fact]
    [Trait("Requirement", "DATA-001")]
    public void Site_load_attaches_the_horizons_file_of_the_same_name_when_it_exists()
    {
        var data = Path.Combine(Path.GetTempPath(), "asterly-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(data, "sites"));
        Directory.CreateDirectory(Path.Combine(data, "horizons"));
        try
        {
            File.WriteAllText(Path.Combine(data, "sites", "home.json"),
                """{ "schemaVersion": 1, "name": "home", "latitude": 10, "longitude": 20, "elevationM": 0, "timeZone": "UTC" }""");
            File.WriteAllText(Path.Combine(data, "horizons", "home.json"), Valid);
            File.WriteAllText(Path.Combine(data, "sites", "bare.json"),
                """{ "schemaVersion": 1, "name": "bare", "latitude": 10, "longitude": 20, "elevationM": 0, "timeZone": "UTC" }""");

            Assert.Equal(2, SiteFile.Load(data, "home").Horizons!.Count);
            Assert.Empty(SiteFile.Load(data, "bare").Horizons ?? Array.Empty<Planner.Engine.Horizon>());
        }
        finally
        {
            Directory.Delete(data, recursive: true);
        }
    }
}
