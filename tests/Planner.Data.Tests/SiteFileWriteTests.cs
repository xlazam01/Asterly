using Planner.Data;
using Planner.Engine;

namespace Planner.Data.Tests;

public sealed class SiteFileWriteTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("asterly-site-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string PathOf(string name) => Path.Combine(_folder, "sites", name + ".json");

    private static Site Sample(string name = "home") => new(
        name, 50.0755, 14.4378, 250, "Europe/Prague", Site.DefaultMinAltitudeDeg, null, PierType.Permanent);

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void A_new_site_is_written_and_read_back_by_the_loader_as_the_same_site_without_the_defaults_cluttering_the_file()
    {
        SiteFile.Write(_folder, Sample(), create: true);

        Assert.Equal(Sample(), SiteFile.Load(_folder, "home"));
        var text = File.ReadAllText(PathOf("home"));
        Assert.DoesNotContain("minAltitude", text);
        Assert.DoesNotContain("pier", text);
        Assert.DoesNotContain("skyDarkness", text);
        Assert.Contains("\"timeZone\": \"Europe/Prague\"", text);
    }

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void Editing_a_site_keeps_the_fields_the_owner_added_and_writes_the_sky_darkness_with_its_source()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf("home"))!);
        File.WriteAllText(PathOf("home"), """
            { "schemaVersion": 1, "name": "home", "note": "garden", "latitude": 50, "longitude": 14, "elevationM": 250,
              "timeZone": "Europe/Prague", "minAltitude": 30,
              "skyDarkness": { "kind": "modelledSqm", "value": 20.1, "source": "computed", "atlas": "World Atlas 2015" } }
            """);
        var site = SiteFile.Load(_folder, "home");

        SiteFile.Write(_folder, site with
        {
            ElevationM = 300,
            Pier = PierType.Portable,
            SkyDarkness = new Sourced<SkyDarkness>(new SkyDarkness(SkyDarknessKind.ManualBortle, 5), Source.Manual),
        }, create: false);

        var text = File.ReadAllText(PathOf("home"));
        Assert.Contains("\"note\": \"garden\"", text);
        Assert.Contains("\"atlas\": \"World Atlas 2015\"", text);
        Assert.Contains("\"minAltitude\": 30", text);     // present in the file, so kept even at the default
        var back = SiteFile.Load(_folder, "home");
        Assert.Equal((300.0, PierType.Portable), (back.ElevationM, back.Pier));
        Assert.Equal(new Sourced<SkyDarkness>(new SkyDarkness(SkyDarknessKind.ManualBortle, 5), Source.Manual), back.SkyDarkness);
    }

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void Clearing_the_sky_darkness_removes_it_from_the_file()
    {
        SiteFile.Write(_folder, Sample() with
        {
            SkyDarkness = new Sourced<SkyDarkness>(new SkyDarkness(SkyDarknessKind.MeasuredSqm, 21.2), Source.Manual),
        }, create: true);

        SiteFile.Write(_folder, Sample(), create: false);

        Assert.DoesNotContain("skyDarkness", File.ReadAllText(PathOf("home")));
    }

    [Theory]
    [InlineData("Europe/Nowhere", "timeZone")]
    [InlineData("", "timeZone")]
    [Trait("Requirement", "DATA-009")]
    public void A_value_the_loader_refuses_is_refused_with_its_message_and_the_file_stays_as_it_was(string zone, string mentioned)
    {
        SiteFile.Write(_folder, Sample(), create: true);
        var before = File.ReadAllText(PathOf("home"));

        var ex = Assert.Throws<DataFileException>(() => SiteFile.Write(_folder, Sample() with { TimeZone = zone }, create: false));

        Assert.Contains(mentioned, ex.Message);
        Assert.Equal(before, File.ReadAllText(PathOf("home")));
    }

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void A_latitude_out_of_range_is_refused()
    {
        var ex = Assert.Throws<DataFileException>(() => SiteFile.Write(_folder, Sample() with { LatitudeDeg = 95 }, create: true));

        Assert.Contains("latitude", ex.Message);
        Assert.False(File.Exists(PathOf("home")));
    }

    [Theory]
    [InlineData("../evil")]
    [InlineData("my site")]
    [InlineData("")]
    [Trait("Requirement", "DATA-009")]
    public void A_name_that_cannot_be_a_file_name_is_refused(string name)
    {
        Assert.Throws<DataFileException>(() => SiteFile.Write(_folder, Sample(name), create: true));
    }

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void A_new_site_may_not_take_the_name_of_an_existing_file()
    {
        SiteFile.Write(_folder, Sample(), create: true);

        var ex = Assert.Throws<DataFileException>(() => SiteFile.Write(_folder, Sample(), create: true));

        Assert.Contains("already", ex.Message);
    }

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void A_damaged_file_is_never_overwritten()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf("home"))!);
        File.WriteAllText(PathOf("home"), "{ not json");

        Assert.Throws<DataFileException>(() => SiteFile.Write(_folder, Sample(), create: false));

        Assert.Equal("{ not json", File.ReadAllText(PathOf("home")));
    }

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void A_newer_schema_is_never_overwritten()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf("home"))!);
        var newer = """{ "schemaVersion": 2, "name": "home" }""";
        File.WriteAllText(PathOf("home"), newer);

        var ex = Assert.Throws<DataFileException>(() => SiteFile.Write(_folder, Sample(), create: false));

        Assert.Contains("newer", ex.Message);
        Assert.Equal(newer, File.ReadAllText(PathOf("home")));
    }

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void Light_domes_are_written_and_read_back_and_none_leaves_no_field()
    {
        var domes = new[] { new LightDome("Praha", 300, 40), new LightDome("Kolín", 80, 20) };
        SiteFile.Write(_folder, Sample() with { LightDomes = domes }, create: true);

        Assert.Equal(domes, SiteFile.Load(_folder, "home").LightDomes);
        Assert.Contains("\"lightDomes\"", File.ReadAllText(PathOf("home")));

        SiteFile.Write(_folder, Sample(), create: false);
        Assert.DoesNotContain("lightDomes", File.ReadAllText(PathOf("home")));
        Assert.Null(SiteFile.Load(_folder, "home").LightDomes);
    }

    [Theory]
    [InlineData("""[ { "name": "Praha", "azimuth": 400, "width": 40 } ]""", "lightDomes, entry 1")]
    [InlineData("""[ { "azimuth": 300, "width": 40 } ]""", "lightDomes, entry 1")]
    [InlineData("""{ "name": "Praha" }""", "lightDomes must be a list")]
    public void A_wrong_light_dome_is_refused_with_its_entry(string domes, string message)
    {
        var ex = Assert.Throws<DataFileException>(() => SiteFile.Parse($$"""
            { "schemaVersion": 1, "name": "x", "latitude": 50, "longitude": 14, "elevationM": 0, "timeZone": "Europe/Prague", "lightDomes": {{domes}} }
            """));

        Assert.Contains(message, ex.Message);
    }

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void Devices_are_written_and_read_back_with_their_source_and_none_leaves_no_field()
    {
        var devices = new[]
        {
            new SiteDevice(SiteDeviceRole.Power, "Pier power", "Shelly", "http://192.0.2.31/", null, Source.Manual),
            new SiteDevice(SiteDeviceRole.Camera, "Site camera", "Reolink, RTSP", "192.0.2.51", "http://192.0.2.51/", Source.Manual,
                DeviceProtocol.Onvif, User: "viewer"),
            new SiteDevice(SiteDeviceRole.AllSky, "All-sky camera", "indi-allsky", "192.0.2.58", null, Source.Manual, DeviceProtocol.Image,
                "https://192.0.2.58/indi-allsky/images/latest.jpg", 30, TrustSelfSigned: true),
            new SiteDevice(SiteDeviceRole.Light, "Pier LED", "IKEA LED", "mqtt://192.0.2.10:1883", null, Source.Manual, DeviceProtocol.Zigbee2Mqtt,
                "zigbee2mqtt/Pier LED", User: "asterly", PoweredBy: SiteDeviceRole.Power),
        };
        SiteFile.Write(_folder, Sample() with { Devices = devices }, create: true);

        Assert.Equal(devices, SiteFile.Load(_folder, "home").Devices);
        var text = File.ReadAllText(PathOf("home"));
        Assert.Contains("\"role\": \"power\"", text);
        Assert.Contains("\"source\": \"manual\"", text);
        Assert.Contains("\"protocol\": \"onvif\"", text);
        Assert.Contains("\"role\": \"light\"", text);                 // #233
        Assert.Contains("\"protocol\": \"zigbee2mqtt\"", text);
        Assert.Contains("\"trustSelfSigned\": true", text);
        Assert.Contains("\"poweredBy\": \"power\"", text);         // #429: the light hangs on the pier power
        Assert.Contains("\"user\": \"viewer\"", text);                // CRED-003: the user name is configuration, the password never is
        Assert.DoesNotContain("password", text);

        SiteFile.Write(_folder, Sample(), create: false);
        Assert.DoesNotContain("devices", File.ReadAllText(PathOf("home")));
        Assert.Null(SiteFile.Load(_folder, "home").Devices);
    }

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void The_all_sky_cameras_sky_circle_is_written_and_read_back_and_a_file_without_one_reads_as_auto()
    {
        var allSky = new SiteDevice(SiteDeviceRole.AllSky, "All-sky camera", "indi-allsky", "192.0.2.158", "https://192.0.2.158/indi-allsky/",
            Source.Manual, SkyCircle: new SkyCircle(0.48, 0.52, 0.45));
        SiteFile.Write(_folder, Sample() with { Devices = new[] { allSky } }, create: true);

        Assert.Equal(allSky, Assert.Single(SiteFile.Load(_folder, "home").Devices!));
        Assert.Contains("\"skyCircle\"", File.ReadAllText(PathOf("home")));

        // #449: older Site files have no skyCircle; they still load, and the picture is cut to the centred circle.
        SiteFile.Write(_folder, Sample() with { Devices = new[] { allSky with { SkyCircle = null } } }, create: false);
        Assert.DoesNotContain("skyCircle", File.ReadAllText(PathOf("home")));
        var read = Assert.Single(SiteFile.Load(_folder, "home").Devices!);
        Assert.Null(read.SkyCircle);
        Assert.Equal(SkyCircle.Auto, read.SkyCircleOrAuto);
    }

    [Theory]
    [InlineData("""[ { "role": "door", "name": "a", "kind": "b", "address": "c", "source": "manual" } ]""", "devices, entry 1: role 'door'")]
    [InlineData("""[ { "role": "power", "name": "a", "kind": "b", "source": "manual" } ]""", "devices, entry 1: address")]
    [InlineData("""[ { "role": "power", "name": "a", "kind": "b", "address": "c" } ]""", "devices, entry 1: source")]
    [InlineData("""[ { "role": "power", "name": "a", "kind": "b", "address": "c", "source": "manual" }, { "role": "power", "name": "d", "kind": "e", "address": "f", "source": "manual" } ]""", "power is given twice")]
    [InlineData("""{ "role": "power" }""", "devices must be a list")]
    [InlineData("""[ { "role": "camera", "name": "a", "kind": "b", "address": "c", "poweredBy": "power", "source": "manual" } ]""", "poweredBy is read only on the light")]
    [InlineData("""[ { "role": "light", "name": "a", "kind": "b", "address": "c", "poweredBy": "camera", "source": "manual" } ]""", "poweredBy must be power")]
    [InlineData("""[ { "role": "power", "name": "a", "kind": "b", "address": "c", "protocol": "telnet", "source": "manual" } ]""", "protocol 'telnet' is not known")]
    [InlineData("""[ { "role": "allSky", "name": "a", "kind": "b", "address": "c", "refreshSeconds": 1, "source": "manual" } ]""", "refreshSeconds")]
    [InlineData("""[ { "role": "camera", "name": "a", "kind": "b", "address": "c", "skyCircle": { "x": 0.5, "y": 0.5, "radius": 0.5 }, "source": "manual" } ]""", "skyCircle is read only on the all-sky camera")]
    [InlineData("""[ { "role": "allSky", "name": "a", "kind": "b", "address": "c", "skyCircle": { "x": 1.5, "y": 0.5, "radius": 0.5 }, "source": "manual" } ]""", "devices, entry 1: x")]
    [InlineData("""[ { "role": "allSky", "name": "a", "kind": "b", "address": "c", "skyCircle": { "x": 0.5, "y": 0.5 }, "source": "manual" } ]""", "radius")]
    [InlineData("""[ { "role": "allSky", "name": "a", "kind": "b", "address": "c", "skyCircle": "auto", "source": "manual" } ]""", "skyCircle must be")]
    [InlineData("""[ { "role": "allSky", "name": "a", "kind": "b", "address": "c", "webAddress": "file:///x.exe", "source": "manual" } ]""", "devices, entry 1: webAddress must start with http")]
    [InlineData("""[ { "role": "allSky", "name": "a", "kind": "b", "address": "c", "webAddress": "\\\\server\\share\\x.exe", "source": "manual" } ]""", "webAddress must start with http")]
    [InlineData("""[ { "role": "allSky", "name": "a", "kind": "b", "address": "FILE://server/share", "source": "manual" } ]""", "address must be a network address")]
    [InlineData("""[ { "role": "camera", "name": "a", "kind": "b", "address": "c", "feed": "smb://server/x.mp4", "source": "manual" } ]""", "feed must start with")]
    public void A_wrong_device_is_refused_with_its_entry(string devices, string message)
    {
        var ex = Assert.Throws<DataFileException>(() => SiteFile.Parse($$"""
            { "schemaVersion": 1, "name": "x", "latitude": 50, "longitude": 14, "elevationM": 0, "timeZone": "Europe/Prague", "devices": {{devices}} }
            """));

        Assert.Contains(message, ex.Message);
    }
}
