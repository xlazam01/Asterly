using Planner.Data;
using Planner.Engine;

namespace Planner.Data.Tests;

public class SiteFileTests
{
    private const string Valid = """
        {
          "schemaVersion": 1,
          "name": "home",
          "latitude": 50.0755,
          "longitude": 14.4378,
          "elevationM": 250,
          "timeZone": "Europe/Prague",
          "minAltitude": 25,
          "skyDarkness": { "kind": "manualBortle", "value": 5, "source": "manual" },
          "pier": "portable"
        }
        """;

    [Fact]
    [Trait("Requirement", "DATA-001")]
    [Trait("Requirement", "DATA-008")]
    public void Site_file_loads_all_fields()
    {
        var site = SiteFile.Parse(Valid);

        Assert.Equal("home", site.Name);
        Assert.Equal(50.0755, site.LatitudeDeg);
        Assert.Equal(14.4378, site.LongitudeDeg);
        Assert.Equal(250, site.ElevationM);
        Assert.Equal("Europe/Prague", site.TimeZone);
        Assert.Equal(25, site.MinAltitudeDeg);
        Assert.Equal(PierType.Portable, site.Pier);
    }

    [Fact]
    [Trait("Requirement", "DATA-008")]
    public void Minimum_altitude_defaults_to_30_degrees_and_optional_fields_may_be_absent()
    {
        var json = """
            { "schemaVersion": 1, "name": "x", "latitude": 10, "longitude": 20, "elevationM": 0, "timeZone": "UTC" }
            """;

        var site = SiteFile.Parse(json);

        Assert.Equal(30, site.MinAltitudeDeg);
        Assert.Null(site.SkyDarkness);
        Assert.Equal(PierType.Permanent, site.Pier);
    }

    [Fact]
    [Trait("Requirement", "DATA-002")]
    public void Sky_darkness_carries_its_provenance_source()
    {
        var site = SiteFile.Parse(Valid);

        Assert.NotNull(site.SkyDarkness);
        Assert.Equal(Source.Manual, site.SkyDarkness.Source);
        Assert.Equal(SkyDarknessKind.ManualBortle, site.SkyDarkness.Value.Kind);
        Assert.Equal(5, site.SkyDarkness.Value.Value);
    }

    [Fact]
    [Trait("Requirement", "DATA-002")]
    public void Unknown_provenance_source_is_rejected()
    {
        var json = Valid.Replace("\"source\": \"manual\"", "\"source\": \"guess\"");

        var ex = Assert.Throws<DataFileException>(() => SiteFile.Parse(json));

        Assert.Contains("guess", ex.Message);
    }

    [Fact]
    [Trait("Requirement", "DATA-005")]
    public void Newer_schema_version_is_rejected_with_a_clear_message()
    {
        var json = Valid.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 2");

        var ex = Assert.Throws<DataFileException>(() => SiteFile.Parse(json));

        Assert.Contains("newer", ex.Message);
        Assert.Contains("2", ex.Message);
    }

    [Fact]
    [Trait("Requirement", "DATA-005")]
    public void Missing_schema_version_is_rejected()
    {
        var json = Valid.Replace("\"schemaVersion\": 1,", "");

        var ex = Assert.Throws<DataFileException>(() => SiteFile.Parse(json));

        Assert.Contains("schemaVersion", ex.Message);
    }

    [Theory]
    [InlineData("\"timeZone\": \"Europe/Prague\"", "\"timeZone\": \"Mars/Olympus\"", "Mars/Olympus")]
    [InlineData("\"latitude\": 50.0755", "\"latitude\": 91", "latitude")]
    [InlineData("\"longitude\": 14.4378", "\"longitude\": -181", "longitude")]
    [Trait("Requirement", "DATA-008")]
    public void Invalid_values_are_rejected_naming_the_problem(string from, string to, string mentioned)
    {
        var ex = Assert.Throws<DataFileException>(() => SiteFile.Parse(Valid.Replace(from, to)));

        Assert.Contains(mentioned, ex.Message);
    }

    [Fact]
    [Trait("Requirement", "DATA-001")]
    public void Site_is_read_from_the_sites_folder_of_the_data_folder()
    {
        var data = Path.Combine(Path.GetTempPath(), "asterly-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(data, "sites"));
        try
        {
            File.WriteAllText(Path.Combine(data, "sites", "home.json"), Valid);

            var site = SiteFile.Load(data, "home");

            Assert.Equal("home", site.Name);
        }
        finally
        {
            Directory.Delete(data, recursive: true);
        }
    }

    [Fact]
    [Trait("Requirement", "DATA-001")]
    public void A_site_file_that_cannot_be_read_is_reported_with_its_path()
    {
        var data = Path.Combine(Path.GetTempPath(), "asterly-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(data, "sites"));
        var path = Path.Combine(data, "sites", "locked.json");
        File.WriteAllText(path, Valid);
        try
        {
            using var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

            var ex = Assert.Throws<DataFileException>(() => SiteFile.Load(data, "locked"));

            Assert.Contains("locked.json", ex.Message);
        }
        finally
        {
            Directory.Delete(data, recursive: true);
        }
    }

    [Theory]
    [InlineData("\"schemaVersion\": \"1\"")]
    [InlineData("\"schemaVersion\": 1.5")]
    [Trait("Requirement", "DATA-005")]
    public void A_schema_version_that_is_not_a_whole_number_is_reported_as_such(string replacement)
    {
        var json = Valid.Replace("\"schemaVersion\": 1", replacement);

        var ex = Assert.Throws<DataFileException>(() => SiteFile.Parse(json));

        Assert.Contains("whole number", ex.Message);
    }

    [Fact]
    [Trait("Requirement", "DATA-001")]
    public void Missing_site_file_is_reported_with_its_path()
    {
        var data = Path.Combine(Path.GetTempPath(), "asterly-test-" + Guid.NewGuid().ToString("N"));

        var ex = Assert.Throws<DataFileException>(() => SiteFile.Load(data, "nowhere"));

        Assert.Contains("nowhere.json", ex.Message);
    }

    [Fact]
    [Trait("Requirement", "DATA-004")]
    public void Data_folder_defaults_to_astro_data_and_an_explicit_setting_wins()
    {
        Assert.Equal("astro-data", DataFolder.Resolve(null));
        Assert.Equal(@"D:\somewhere", DataFolder.Resolve(@"D:\somewhere"));
    }
}
