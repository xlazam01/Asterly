using Planner.Data;
using Planner.Engine;

namespace Planner.Data.Tests;

public sealed class HorizonImportTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "asterly-horizon-" + Guid.NewGuid().ToString("N"));

    public HorizonImportTests()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "sites"));
        File.WriteAllText(Path.Combine(_folder, "sites", "home.json"), """
            { "schemaVersion": 1, "name": "home", "latitude": 50.0, "longitude": 14.4, "elevationM": 250, "timeZone": "Europe/Prague" }
            """);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private const string TheodoliteHeader =
        "DATE_TIME,LAT_DEG,LON_DEG,POS_STRING,ALT,ALT_UNITS,DATUM,HDG_DEG,HDG_MILS,HDG_TYPE,VERT,HORIZ,VH_UNITS,NOTE";

    private static string TheodoliteRow(string time, double heading, double vertical, string type = "TRUE") =>
        $"{time},50.075500,14.437800,\"+050.075500d / +014.437800d\",250,METERS,WGE,{heading.ToString(System.Globalization.CultureInfo.InvariantCulture)},6222,{type},"
        + $"{vertical.ToString(System.Globalization.CultureInfo.InvariantCulture)},1.2,DEG";

    // ---- NINA files ----------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "DATA-008")]
    public void A_nina_horizon_with_a_header_is_read_as_azimuth_and_altitude()
    {
        var result = HorizonImport.Parse("Azimuth,Altitude\n0,10.4\n90,38.3\n180,25.7\n360,10.4\n");

        Assert.Equal("NINA horizon", result.Format);
        Assert.Equal(new[] { 0.0, 90.0, 180.0, 360.0 }, result.Points.Select(p => p.AzimuthDeg));
        Assert.Equal(new[] { 10.4, 38.3, 25.7, 10.4 }, result.Points.Select(p => p.AltitudeDeg));
    }

    [Fact]
    [Trait("Requirement", "DATA-008")]
    public void A_nina_horizon_may_have_no_header_other_separators_blank_lines_and_comments()
    {
        var result = HorizonImport.Parse("# my horizon\n\n0 10.4\n90;38.3\n180\t25.7\r\n");

        Assert.Equal(3, result.Points.Count);
        Assert.Equal(25.7, result.Points[2].AltitudeDeg);
    }

    [Fact]
    [Trait("Requirement", "DATA-008")]
    public void Negative_altitudes_are_raised_to_zero_and_counted()
    {
        var result = HorizonImport.Parse("Azimuth,Altitude\n0,-2.5\n90,5\n");

        Assert.Equal(0.0, result.Points[0].AltitudeDeg);
        Assert.Contains(result.Warnings, w => w.Contains("1 altitude below the horizon was raised to 0"));
    }

    [Theory]
    [Trait("Requirement", "DATA-008")]
    [InlineData("Azimuth,Altitude\n400,10\n", "line 2", "azimuth")]
    [InlineData("Azimuth,Altitude\n10,95\n", "line 2", "altitude")]
    [InlineData("Azimuth,Altitude\nten,10\n", "line 2", "azimuth")]
    [InlineData("Azimuth,Altitude\n10\n", "line 2", "two numbers")]
    [InlineData("", "no horizon", "points")]
    public void A_bad_file_is_refused_with_the_line_and_the_reason(string text, string line, string reason)
    {
        var error = Assert.Throws<DataFileException>(() => HorizonImport.Parse(text));

        Assert.Contains(line, error.Message);
        Assert.Contains(reason, error.Message);
    }

    // ---- Theodolite logs -------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "DATA-008")]
    public void A_theodolite_log_gives_the_highest_reading_for_each_whole_degree_of_heading()
    {
        var text = string.Join("\n", TheodoliteHeader,
            TheodoliteRow("2025.09.21_18.36.07", 350, 3.6),
            TheodoliteRow("2025.09.21_18.36.08", 349.6, 12.9),     // rounds to 350, higher
            TheodoliteRow("2025.09.21_18.36.09", 90, 20.0),
            TheodoliteRow("2025.09.21_18.36.10", 90.2, 18.0),      // rounds to 90, lower
            TheodoliteRow("2025.09.21_18.36.11", 359.6, 9.2),      // rounds to 360, which is 0
            TheodoliteRow("2025.09.21_18.36.12", 180, 25.7),
            TheodoliteRow("2025.09.21_18.36.13", 200, 22.0),
            TheodoliteRow("2025.09.21_18.36.14", 220, 10.0),
            TheodoliteRow("2025.09.21_18.36.15", 250, 8.0),
            TheodoliteRow("2025.09.21_18.36.16", 280, 6.0),
            TheodoliteRow("2025.09.21_18.36.17", 310, 5.0));

        var result = HorizonImport.Parse(text);

        Assert.Equal("Theodolite log", result.Format);
        Assert.Equal(new DateOnly(2025, 9, 21), result.SuggestedDate);
        Assert.Equal(new[] { 0.0, 90.0, 180.0, 200.0, 220.0, 250.0, 280.0, 310.0, 350.0 }, result.Points.Select(p => p.AzimuthDeg));
        Assert.Equal(9.2, result.Points.Single(p => p.AzimuthDeg == 0).AltitudeDeg);
        Assert.Equal(20.0, result.Points.Single(p => p.AzimuthDeg == 90).AltitudeDeg);
        Assert.Equal(12.9, result.Points.Single(p => p.AzimuthDeg == 350).AltitudeDeg);
        Assert.Contains("max per whole degree", result.Summary);
    }

    [Fact]
    [Trait("Requirement", "DATA-008")]
    public void A_log_whose_headings_are_not_true_north_is_refused()
    {
        var text = string.Join("\n", TheodoliteHeader, TheodoliteRow("2025.09.21_18.36.07", 10, 5, type: "MAGNETIC"));

        var error = Assert.Throws<DataFileException>(() => HorizonImport.Parse(text));

        Assert.Contains("true north", error.Message);
    }

    [Fact]
    [Trait("Requirement", "DATA-008")]
    public void A_log_with_too_few_headings_is_refused_and_a_wide_gap_is_warned_about()
    {
        var few = string.Join("\n", TheodoliteHeader,
            TheodoliteRow("2025.09.21_18.36.07", 10, 5), TheodoliteRow("2025.09.21_18.36.08", 11, 6));
        Assert.Contains("too few", Assert.Throws<DataFileException>(() => HorizonImport.Parse(few)).Message);

        var gapped = string.Join("\n", new[] { TheodoliteHeader }.Concat(
            new[] { 0, 10, 20, 30, 40, 50, 60, 70, 80 }.Select(h => TheodoliteRow("2025.09.21_18.36.07", h, 5))));
        Assert.Contains(HorizonImport.Parse(gapped).Warnings, w => w.Contains("no readings between 80 and 360 degrees"));
    }

    // ---- saving ------------------------------------------------------------------------------------------------------------

    private static IReadOnlyList<HorizonPoint> Points(double altitude) =>
        new[] { new HorizonPoint(0, altitude), new HorizonPoint(120, altitude), new HorizonPoint(240, altitude) };

    [Fact]
    [Trait("Requirement", "DATA-008")]
    public void A_saved_horizon_is_found_by_the_site_for_nights_from_its_date()
    {
        HorizonFile.Add(_folder, "home", new DateOnly(2025, 9, 21), Points(12), "Theodolite log", replace: false);

        var site = SiteFile.Load(_folder, "home");

        Assert.Equal(12.0, site.HorizonFor(new DateOnly(2026, 1, 1))!.AltitudeAt(120));
        Assert.Null(site.HorizonFor(new DateOnly(2025, 9, 20)));
    }

    [Fact]
    [Trait("Requirement", "DATA-008")]
    public void A_second_date_is_added_beside_the_first_and_the_same_date_needs_replace()
    {
        HorizonFile.Add(_folder, "home", new DateOnly(2025, 9, 21), Points(12), "first", replace: false);
        HorizonFile.Add(_folder, "home", new DateOnly(2026, 3, 1), Points(20), "second", replace: false);

        var error = Assert.Throws<DataFileException>(
            () => HorizonFile.Add(_folder, "home", new DateOnly(2025, 9, 21), Points(99 - 90), "again", replace: false));
        Assert.Contains("already has a horizon from 2025-09-21", error.Message);
        Assert.Contains("--replace", error.Message);

        var site = SiteFile.Load(_folder, "home");
        Assert.Equal(12.0, site.HorizonFor(new DateOnly(2025, 12, 1))!.AltitudeAt(0));
        Assert.Equal(20.0, site.HorizonFor(new DateOnly(2026, 4, 1))!.AltitudeAt(0));

        HorizonFile.Add(_folder, "home", new DateOnly(2025, 9, 21), Points(7), "replaced", replace: true);
        Assert.Equal(7.0, SiteFile.Load(_folder, "home").HorizonFor(new DateOnly(2025, 12, 1))!.AltitudeAt(0));
        Assert.Equal(2, HorizonFile.Parse(File.ReadAllText(Path.Combine(_folder, "horizons", "home.json"))).Count);
    }

    [Fact]
    [Trait("Requirement", "DATA-005")]
    public void A_horizon_file_of_a_newer_schema_or_one_that_is_damaged_is_not_overwritten()
    {
        var path = Path.Combine(_folder, "horizons", "home.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        File.WriteAllText(path, """{ "schemaVersion": 9, "horizons": [] }""");
        Assert.Throws<DataFileException>(() => HorizonFile.Add(_folder, "home", new DateOnly(2025, 9, 21), Points(12), "x", replace: true));

        File.WriteAllText(path, "{ not json");
        Assert.Throws<DataFileException>(() => HorizonFile.Add(_folder, "home", new DateOnly(2025, 9, 21), Points(12), "x", replace: true));
        Assert.Equal("{ not json", File.ReadAllText(path));
    }

    [Theory]
    [Trait("Requirement", "DATA-008")]
    [InlineData("../evil")]
    [InlineData("")]
    public void A_site_name_that_is_not_a_plain_file_name_is_refused(string name)
    {
        Assert.Throws<DataFileException>(() => HorizonFile.Add(_folder, name, new DateOnly(2025, 9, 21), Points(12), "x", replace: false));
    }
}
