using Planner.Data;
using Planner.Engine;

namespace Planner.Data.Tests;

public sealed class RigFileWriteTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("asterly-rig-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string PathOf(string name) => Path.Combine(_folder, "rigs", name + ".json");

    private static Rig Sample(string name = "main") => new(
        name, new Scope("ED100", 900, null),
        new Camera("Poseidon-C", 23.5, 15.7, 3.76, true, DarksSetting.None, 10, FlatOffsetCorrection.Synthetic),
        new[] { new Filter("L-Pro", FilterKind.Broadband, FilterRole.LightPollution, 1.0), new Filter("Dual-band", FilterKind.Narrowband, FilterRole.DualBand) },
        HasRotator: true, Mount: "german-equatorial", FlatsMethod.Panel);

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void A_new_rig_is_written_and_read_back_by_the_loader_as_the_same_rig_without_the_defaults_cluttering_the_file()
    {
        RigFile.Write(_folder, Sample(), create: true);

        var back = RigFile.Load(_folder, "main");
        Assert.Equal(Sample().Scope, back.Scope);
        Assert.Equal(Sample().Camera, back.Camera);
        Assert.Equal(("german-equatorial", true, FlatsMethod.Panel), (back.Mount, back.HasRotator, back.FlatsMethod));
        var text = File.ReadAllText(PathOf("main"));
        Assert.DoesNotContain("flatDarkMinExposureSec", text);          // the default is not written
        Assert.DoesNotContain("ampGlow", text);
        Assert.DoesNotContain("reducer", text);
        Assert.Contains("\"darks\": \"none\"", text);
        Assert.Equal(Sample().Filters, RigFile.Load(_folder, "main").Filters);
    }

    [Fact]
    [Trait("Requirement", "STN-003")]
    public void The_light_frames_are_written_read_back_and_removed_again_when_none_is_set()
    {
        var rig = Sample() with { Light = new LightFrames(240, 100, null, 2) };
        RigFile.Write(_folder, rig, create: true);

        Assert.Equal(new LightFrames(240, 100, null, 2), RigFile.Load(_folder, "main").Light);
        Assert.DoesNotContain("\"offset\"", File.ReadAllText(PathOf("main")));

        RigFile.Write(_folder, Sample(), create: false);
        Assert.Null(RigFile.Load(_folder, "main").Light);
        Assert.DoesNotContain("lightFrames", File.ReadAllText(PathOf("main")));
    }

    [Fact]
    [Trait("Requirement", "STN-003")]
    public void A_light_frame_value_out_of_range_or_fractional_is_refused_with_the_loaders_message()
    {
        Assert.Throws<DataFileException>(() => RigFile.Write(_folder, Sample() with { Light = new LightFrames(ExposureSec: 0) }, create: true));
        Assert.Throws<DataFileException>(() => RigFile.Write(_folder, Sample() with { Light = new LightFrames(Binning: 9) }, create: true));
        Assert.False(File.Exists(PathOf("main")));
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void Editing_a_rig_keeps_the_fields_the_owner_added_also_on_a_filter_that_keeps_its_name()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf("main"))!);
        File.WriteAllText(PathOf("main"), """
            { "schemaVersion": 1, "name": "main", "note": "my own note",
              "scope": { "name": "ED100", "focalLengthMm": 900, "price": 1200 },
              "camera": { "name": "Poseidon-C", "sensorWidthMm": 23.5, "sensorHeightMm": 15.7, "pixelSizeUm": 3.76, "cooled": true, "serial": "X1" },
              "filters": [ { "name": "L-Pro", "kind": "broadband", "role": "lightPollution", "thread": "2 inch" } ],
              "rotator": true, "flatsMethod": "panel" }
            """);
        var rig = RigFile.Load(_folder, "main");

        RigFile.Write(_folder, rig with { Scope = rig.Scope with { FocalLengthMm = 720 } }, create: false);

        var text = File.ReadAllText(PathOf("main"));
        Assert.Contains("\"note\": \"my own note\"", text);
        Assert.Contains("\"price\": 1200", text);
        Assert.Contains("\"serial\": \"X1\"", text);
        Assert.Contains("\"thread\": \"2 inch\"", text);
        Assert.Equal(720, RigFile.Load(_folder, "main").Scope.FocalLengthMm);
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void A_value_the_loader_would_refuse_is_refused_with_its_message_and_the_file_is_left_as_it_was()
    {
        RigFile.Write(_folder, Sample(), create: true);
        var before = File.ReadAllText(PathOf("main"));

        var ex = Assert.Throws<DataFileException>(() => RigFile.Write(_folder, Sample() with { Scope = new Scope("ED100", 0, null) }, create: false));
        Assert.Contains("focalLengthMm 0 is outside 1 to 20000", ex.Message);
        Assert.Throws<DataFileException>(() => RigFile.Write(_folder, Sample() with { Filters = Array.Empty<Filter>() }, create: false));
        Assert.Throws<DataFileException>(() => RigFile.Write(_folder, Sample() with { Scope = new Scope("", 900, null) }, create: false));

        Assert.Equal(before, File.ReadAllText(PathOf("main")));
        Assert.False(File.Exists(PathOf("main") + ".tmp"));
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void A_new_rig_cannot_take_an_existing_name_or_a_name_that_is_not_a_safe_file_name()
    {
        RigFile.Write(_folder, Sample(), create: true);

        Assert.Contains("already a Rig named main", Assert.Throws<DataFileException>(() => RigFile.Write(_folder, Sample(), create: true)).Message);
        foreach (var bad in new[] { "", "../x", " a", "a ", "a  b", "a/b", "a.b", new string('x', 65) })
            Assert.Throws<DataFileException>(() => RigFile.Write(_folder, Sample(bad), create: true));

        Assert.Single(Directory.GetFiles(Path.Combine(_folder, "rigs")));
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void A_damaged_file_is_not_overwritten()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathOf("main"))!);
        File.WriteAllText(PathOf("main"), "{ not json");

        var ex = Assert.Throws<DataFileException>(() => RigFile.Write(_folder, Sample(), create: false));

        Assert.Contains("fix or remove the file by hand", ex.Message);
        Assert.Equal("{ not json", File.ReadAllText(PathOf("main")));
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void Optional_values_set_by_the_owner_are_written_and_read_back()
    {
        var rig = Sample() with
        {
            Scope = new Scope("ED100", 900, 0.8),
            Camera = Sample().Camera with { FlatDarkMinExposureSec = 3, Darks = DarksSetting.PerSession, AmpGlow = AmpGlow.Strong, FlatOffsetCorrection = FlatOffsetCorrection.BiasFrames },
            FlatsMethod = FlatsMethod.Sky,
            Mount = null,
        };

        RigFile.Write(_folder, rig, create: true);

        var reread = RigFile.Load(_folder, "main");
        Assert.Equal(0.8, reread.Scope.ReducerFactor);
        Assert.Equal(3, reread.Camera.FlatDarkMinExposureSec);
        Assert.Equal(DarksSetting.PerSession, reread.Camera.Darks);
        Assert.Equal(AmpGlow.Strong, reread.Camera.AmpGlow);
        Assert.Equal(FlatOffsetCorrection.BiasFrames, reread.Camera.FlatOffsetCorrection);
        Assert.Equal(FlatsMethod.Sky, reread.FlatsMethod);
        Assert.Null(reread.Mount);
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void A_filters_name_in_NINA_is_kept_in_the_file_only_when_it_differs()
    {
        // #125: the Rig's name stays (project goals use it); NINA's own name is a field beside it.
        var rig = Sample() with { Filters = new[] { new Filter("Dual-band", FilterKind.Narrowband, FilterRole.DualBand, StationName: "L-eXtreme"), new Filter("L-Pro", FilterKind.Broadband) } };
        RigFile.Write(_folder, rig, create: true);

        var back = RigFile.Load(_folder, "main").Filters;
        Assert.Equal(("Dual-band", "L-eXtreme", "L-eXtreme"), (back[0].Name, back[0].StationName, back[0].SequenceName));
        Assert.Equal((null, "L-Pro"), (back[1].StationName, back[1].SequenceName));
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(PathOf("main")), "stationName").Count);
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void An_older_ninaName_still_loads_and_a_save_writes_it_as_stationName()
    {
        // #340: the field was ninaName before; a file not saved since keeps working, and the next save renames the field.
        RigFile.Write(_folder, Sample() with { Filters = new[] { new Filter("Dual-band", FilterKind.Narrowband, FilterRole.DualBand, StationName: "L-eXtreme") } }, create: true);
        File.WriteAllText(PathOf("main"), File.ReadAllText(PathOf("main")).Replace("\"stationName\"", "\"ninaName\""));
        Assert.Equal("L-eXtreme", RigFile.Load(_folder, "main").Filters[0].StationName);

        RigFile.Write(_folder, RigFile.Load(_folder, "main"), create: false);
        var text = File.ReadAllText(PathOf("main"));
        Assert.DoesNotContain("ninaName", text);
        Assert.Contains("\"stationName\": \"L-eXtreme\"", text);
    }
}
