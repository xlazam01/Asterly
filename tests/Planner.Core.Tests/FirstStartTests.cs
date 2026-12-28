using Planner.Data;
using Planner.Engine;

namespace Planner.Core.Tests;

/// <summary>#339: what the first start wizard writes, without the wizard (docs/startup.md).</summary>
public sealed class FirstStartTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private static SiteEntry Site(string latitude = "49.195", string name = "garden") => new(name, latitude, "16,608", "250", "Europe/Prague");

    private static RigEntry Rig(string focal = "550", params string[] filters) =>
        new("travel", "Esprit 100", focal, "0.8", "ASI2600MM", "23.5", "15.7", "3.76", true, filters);

    [Fact]
    public void A_Site_is_read_with_a_dot_or_a_comma_and_written_as_the_Site_editor_writes_it()
    {
        var (site, _, problem) = FirstStart.ReadSite(Site());
        Assert.Null(problem);
        Assert.Equal(16.608, site!.LongitudeDeg, 6);

        FirstStart.WriteSite(_data.Folder, site);
        var loaded = SiteFile.Load(_data.Folder, "garden");
        Assert.Equal(49.195, loaded.LatitudeDeg, 6);
        Assert.Equal("Europe/Prague", loaded.TimeZone);
        Assert.Equal(Engine.Site.DefaultMinAltitudeDeg, loaded.MinAltitudeDeg);
    }

    [Fact]
    public void A_Site_value_the_loader_refuses_is_refused_with_its_reason()
    {
        Assert.Equal("Latitude: enter a number.", FirstStart.ReadSite(Site(latitude: "")).Problem);
        Assert.Contains("latitude", FirstStart.ReadSite(Site(latitude: "95")).Problem);
        Assert.StartsWith("Name:", FirstStart.ReadSite(Site(name: "a/b")).Problem);
        Assert.Contains("time zone", FirstStart.ReadSite(Site() with { TimeZone = "Mars/Olympus" }).Problem);
    }

    [Fact]
    public void A_Site_of_a_name_that_exists_is_not_overwritten()
    {
        var (site, _, _) = FirstStart.ReadSite(Site(name: "home"));
        Assert.Throws<DataFileException>(() => FirstStart.WriteSite(_data.Folder, site!));
    }

    [Fact]
    public void A_Rig_with_its_ticked_filters_is_written_and_read_back()
    {
        var (rig, problem) = FirstStart.ReadRig(Rig("550", "L", "Ha", "OIII"));
        Assert.Null(problem);

        FirstStart.WriteRig(_data.Folder, rig!);
        var loaded = RigFile.Load(_data.Folder, "travel");
        Assert.Equal(550, loaded.Scope.FocalLengthMm);
        Assert.Equal(0.8, loaded.Scope.ReducerFactor);
        Assert.Equal(3.76, loaded.Camera.PixelSizeUm);
        Assert.True(loaded.Camera.Cooled);
        Assert.Equal(new[] { ("L", FilterKind.Broadband), ("Ha", FilterKind.Narrowband), ("OIII", FilterKind.Narrowband) },
            loaded.Filters.Select(f => (f.Name, f.Kind)));
    }

    [Fact]
    public void A_Rig_without_filters_is_a_colour_camera()
    {
        var (rig, problem) = FirstStart.ReadRig(Rig());
        Assert.Null(problem);
        Assert.Equal(FirstStart.NoFilter, Assert.Single(rig!.Filters).Name);
        Assert.Equal(FilterKind.Broadband, rig.Filters[0].Kind);
    }

    [Fact]
    public void A_Rig_value_the_loader_refuses_is_refused_with_its_reason()
    {
        Assert.Equal("Focal length: enter a number.", FirstStart.ReadRig(Rig("")).Problem);
        Assert.Contains("focalLengthMm", FirstStart.ReadRig(Rig("0")).Problem);
        Assert.StartsWith("Reducer:", FirstStart.ReadRig(Rig() with { Reducer = "x" }).Problem);
        Assert.Equal("Camera: enter its name.", FirstStart.ReadRig(Rig() with { CameraName = " " }).Problem);
    }

    [Fact]
    public void The_time_zones_are_IANA_names_with_this_computers_zone_among_them()
    {
        var zones = FirstStart.TimeZones();
        Assert.Contains("Europe/Prague", zones);
        Assert.Contains(FirstStart.LocalTimeZone(), zones);
        Assert.All(zones, z => Assert.Contains('/', z));
    }

    [Theory]
    [InlineData("UTC", "Etc/UTC")]
    [InlineData("Dateline Standard Time", "Etc/GMT+12")]
    public void A_computer_set_to_UTC_or_a_plain_offset_finds_its_own_zone_in_the_list(string windowsZone, string expected)
    {
        var local = TimeZoneInfo.FindSystemTimeZoneById(windowsZone);
        Assert.Equal(expected, FirstStart.LocalTimeZone(local));
        Assert.Contains(expected, FirstStart.TimeZones(local));
    }
}
