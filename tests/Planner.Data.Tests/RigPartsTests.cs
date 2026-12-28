using Planner.Data;
using Planner.Engine;

namespace Planner.Data.Tests;

/// <summary>#322: a Rig built from equipment part files (camera, telescope, filter set, mount, rotator) that many Rigs share.</summary>
public sealed class RigPartsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("asterly-parts-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static Rig Sample(string name, double focal = 900) => new(
        name, new Scope("ED100", focal, null),
        new Camera("Poseidon-C", 23.5, 15.7, 3.76, true, DarksSetting.None, 10, FlatOffsetCorrection.Synthetic),
        new[] { new Filter("L-Pro", FilterKind.Broadband, FilterRole.LightPollution, 1.0), new Filter("Dual-band", FilterKind.Narrowband, FilterRole.DualBand) },
        HasRotator: true, Mount: "EQ6-R", FlatsMethod.Panel);

    private static readonly RigParts All = new("ed100", "poseidon", "wheel-7", "eq6", "falcon");

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void A_rig_written_with_parts_keeps_them_in_part_files_and_reads_back_the_same()
    {
        RigFile.Write(_folder, Sample("main"), create: true, All);

        var rigText = File.ReadAllText(Path.Combine(_folder, "rigs", "main.json"));
        Assert.DoesNotContain("focalLengthMm", rigText);   // only the reference is in the Rig file
        Assert.Contains("\"part\": \"ed100\"", rigText);
        Assert.True(File.Exists(EquipmentLibrary.PathOf(_folder, PartKind.Camera, "poseidon")));
        var back = RigFile.Load(_folder, "main");
        Assert.Equal(Sample("main").Scope, back.Scope);
        Assert.Equal(Sample("main").Camera, back.Camera);
        Assert.Equal(Sample("main").Filters, back.Filters);
        Assert.Equal(("EQ6-R", true), (back.Mount, back.HasRotator));
        Assert.Equal(All, RigFile.ReadParts(_folder, "main"));
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void Two_rigs_share_a_part_and_changing_it_changes_both()
    {
        RigFile.Write(_folder, Sample("one"), create: true, All);
        RigFile.Write(_folder, Sample("two"), create: true, All with { Scope = "ed100" });
        Assert.Equal(new[] { "one", "two" }, EquipmentLibrary.UsedBy(_folder, PartKind.Camera, "poseidon"));

        RigFile.Write(_folder, Sample("one", focal: 600), create: false, All);

        Assert.Equal(600, RigFile.Load(_folder, "two").Scope.FocalLengthMm);
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void A_section_not_named_as_a_part_stays_inline_and_a_rig_can_go_back_to_inline()
    {
        RigFile.Write(_folder, Sample("main"), create: true, new RigParts(Camera: "poseidon"));
        var text = File.ReadAllText(Path.Combine(_folder, "rigs", "main.json"));
        Assert.Contains("focalLengthMm", text);
        Assert.DoesNotContain("sensorWidthMm", text);

        RigFile.Write(_folder, Sample("main"), create: false);

        Assert.Contains("sensorWidthMm", File.ReadAllText(Path.Combine(_folder, "rigs", "main.json")));
        Assert.Equal(Sample("main").Camera, RigFile.Load(_folder, "main").Camera);
        Assert.Equal(new RigParts(), RigFile.ReadParts(_folder, "main"));
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void A_missing_part_file_is_reported_by_the_loader_with_its_name()
    {
        RigFile.Write(_folder, Sample("main"), create: true, All);
        File.Delete(EquipmentLibrary.PathOf(_folder, PartKind.FilterSet, "wheel-7"));

        var ex = Assert.Throws<DataFileException>(() => RigFile.Load(_folder, "main"));

        Assert.Contains("filtersets part named wheel-7", ex.Message);
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void A_value_the_loader_refuses_changes_no_part_file_and_no_rig_file()
    {
        var bad = Sample("main") with { Scope = new Scope("ED100", 0, null) };

        Assert.Throws<DataFileException>(() => RigFile.Write(_folder, bad, create: true, All));

        Assert.False(File.Exists(EquipmentLibrary.PathOf(_folder, PartKind.Scope, "ed100")));
        Assert.False(File.Exists(Path.Combine(_folder, "rigs", "main.json")));
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void A_filter_set_part_keeps_fields_Asterly_does_not_know()
    {
        RigFile.Write(_folder, Sample("main"), create: true, All);
        var path = EquipmentLibrary.PathOf(_folder, PartKind.FilterSet, "wheel-7");
        File.WriteAllText(path, File.ReadAllText(path).Replace("\"name\": \"wheel-7\"", "\"name\": \"wheel-7\", \"type\": \"drawer\""));

        RigFile.Write(_folder, Sample("main"), create: false, All);

        Assert.Contains("\"type\": \"drawer\"", File.ReadAllText(path));
    }

    [Theory]
    [InlineData("ASI 2600MC Pro", "ASI-2600MC-Pro")]
    [InlineData("  Esprit 100/ED  ", "Esprit-100-ED")]
    public void A_part_file_name_is_made_from_its_display_name(string display, string expected) =>
        Assert.Equal(expected, EquipmentLibrary.FileName(display));

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void A_part_nobody_uses_can_be_deleted_and_one_in_use_is_refused_naming_the_rigs()
    {
        RigFile.Write(_folder, Sample("main"), create: true, All);
        RigFile.Write(_folder, Sample("spare"), create: true, new RigParts(Camera: "poseidon"));

        var refused = Assert.Throws<DataFileException>(() => EquipmentLibrary.Delete(_folder, PartKind.Camera, "poseidon"));
        Assert.Contains("main, spare", refused.Message);
        Assert.True(File.Exists(EquipmentLibrary.PathOf(_folder, PartKind.Camera, "poseidon")));

        RigFile.Write(_folder, Sample("main"), create: false, All with { Camera = null });
        RigFile.Write(_folder, Sample("spare"), create: false);
        var removed = EquipmentLibrary.Delete(_folder, PartKind.Camera, "poseidon");

        Assert.False(File.Exists(removed));
        Assert.DoesNotContain("poseidon", EquipmentLibrary.Names(_folder, PartKind.Camera));
        Assert.Throws<DataFileException>(() => EquipmentLibrary.Delete(_folder, PartKind.Camera, "poseidon"));   // already gone
        Assert.Throws<DataFileException>(() => EquipmentLibrary.Delete(_folder, PartKind.Camera, "../x"));      // not a file name
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void A_reducer_part_replaces_the_telescopes_reducer_and_the_other_optional_parts_round_trip()
    {
        var extras = new Dictionary<PartKind, ExtraEquipment>
        {
            [PartKind.Reducer] = new("TS 0.8x", new Dictionary<string, string> { ["factor"] = "0.8", ["backfocusMm"] = "55" }),
            [PartKind.GuideScope] = new("Mini guide", new Dictionary<string, string> { ["focalLengthMm"] = "240" }),
            [PartKind.GuideCamera] = new("ASI120", new Dictionary<string, string> { ["pixelSizeUm"] = "3.75" }),
            [PartKind.FlatPanel] = new("Flip-flat", new Dictionary<string, string> { ["cover"] = "yes" }),
        };
        var parts = new RigParts(Reducer: "ts-08", GuideCamera: "asi120");

        RigFile.Write(_folder, Sample("main"), create: true, parts, extras);

        Assert.Equal(0.8, RigFile.Load(_folder, "main").Scope.ReducerFactor);
        Assert.True(File.Exists(EquipmentLibrary.PathOf(_folder, PartKind.Reducer, "ts-08")));
        var back = RigFile.ReadExtras(_folder, "main");
        Assert.Equal(extras.Keys.OrderBy(k => k), back.Keys.OrderBy(k => k));
        Assert.Equal("55", back[PartKind.Reducer].ValueOf("backfocusMm"));
        Assert.Equal("3.75", back[PartKind.GuideCamera].ValueOf("pixelSizeUm"));
        Assert.Equal(parts, RigFile.ReadParts(_folder, "main"));
        Assert.Equal(new[] { "main" }, EquipmentLibrary.UsedBy(_folder, PartKind.Reducer, "ts-08"));
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void An_optional_part_with_a_value_out_of_range_is_refused_and_nothing_is_written()
    {
        var extras = new Dictionary<PartKind, ExtraEquipment>
        {
            [PartKind.Reducer] = new("Odd", new Dictionary<string, string> { ["factor"] = "9" }),
        };

        var ex = Assert.Throws<DataFileException>(() => RigFile.Write(_folder, Sample("main"), create: true, new RigParts(Reducer: "odd"), extras));

        Assert.Contains("factor", ex.Message);
        Assert.False(File.Exists(Path.Combine(_folder, "rigs", "main.json")));
        Assert.False(File.Exists(EquipmentLibrary.PathOf(_folder, PartKind.Reducer, "odd")));
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void A_part_is_created_edited_in_place_and_read_back_with_unknown_fields_kept()
    {
        var camera = new PartData("Poseidon", new Dictionary<string, string>
        {
            ["sensorWidthMm"] = "23.5", ["sensorHeightMm"] = "15.7", ["pixelSizeUm"] = "3.76", ["cooled"] = "yes", ["darks"] = "none",
        }, Array.Empty<FilterLine>());

        PartFile.Write(_folder, PartKind.Camera, "poseidon", camera, create: true);
        var path = EquipmentLibrary.PathOf(_folder, PartKind.Camera, "poseidon");
        File.WriteAllText(path, File.ReadAllText(path).Replace("\"name\"", "\"vendorNote\": \"keep me\", \"name\""));
        PartFile.Write(_folder, PartKind.Camera, "poseidon", camera with { Values = new Dictionary<string, string>(camera.Values) { ["pixelSizeUm"] = "4.63" } }, create: false);

        Assert.Contains("keep me", File.ReadAllText(path));
        var back = PartFile.Read(_folder, PartKind.Camera, "poseidon");
        Assert.Equal(("Poseidon", "4.63", "yes"), (back.Name, back.Values["pixelSizeUm"], back.Values["cooled"]));
        Assert.Throws<DataFileException>(() => PartFile.Write(_folder, PartKind.Camera, "poseidon", camera, create: true));   // name taken
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void A_part_with_a_wrong_value_is_refused_in_the_forms_words_and_no_file_is_written()
    {
        var bad = new PartData("Odd", new Dictionary<string, string> { ["sensorWidthMm"] = "600", ["sensorHeightMm"] = "", ["pixelSizeUm"] = "abc" }, Array.Empty<FilterLine>());

        var ex = Assert.Throws<DataFileException>(() => PartFile.Write(_folder, PartKind.Camera, "odd", bad, create: true));

        Assert.Contains("sensor width must be from 0.1 to 500", ex.Message);
        Assert.Contains("sensor height is empty", ex.Message);
        Assert.Contains("pixel size must be a number", ex.Message);
        Assert.False(File.Exists(EquipmentLibrary.PathOf(_folder, PartKind.Camera, "odd")));
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void A_filter_set_round_trips_with_its_filters_and_a_rig_can_use_it()
    {
        var set = new PartData("Wheel 1", new Dictionary<string, string>(), new[]
        {
            new FilterLine("L-Pro", "LPro 2in", "broadband", "lightPollution", "0.4"), new FilterLine("L-Extreme", "", "narrowband", "dualBand", ""),
        });

        PartFile.Write(_folder, PartKind.FilterSet, "wheel-1", set, create: true);
        RigFile.Write(_folder, Sample("main"), create: true, new RigParts(FilterSet: "wheel-1"), keepExistingParts: true);

        var back = PartFile.Read(_folder, PartKind.FilterSet, "wheel-1");
        Assert.Equal(set.Filters, back.Filters);
        Assert.Equal(new[] { "main" }, EquipmentLibrary.UsedBy(_folder, PartKind.FilterSet, "wheel-1"));
        Assert.Equal("LPro 2in", RigFile.Load(_folder, "main").Filters[0].StationName is { } n ? n : "");
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void A_filter_sets_older_ninaName_still_loads_and_a_save_writes_stationName()
    {
        // #340: a filter set saved before the rename keeps its names on the station; the next save writes the new field only.
        PartFile.Write(_folder, PartKind.FilterSet, "wheel-1", new PartData("Wheel 1", new Dictionary<string, string>(), new[]
        {
            new FilterLine("L-Pro", "LPro 2in", "broadband", "lightPollution", ""),
        }), create: true);
        var path = EquipmentLibrary.PathOf(_folder, PartKind.FilterSet, "wheel-1");
        File.WriteAllText(path, File.ReadAllText(path).Replace("\"stationName\"", "\"ninaName\""));

        var old = PartFile.Read(_folder, PartKind.FilterSet, "wheel-1");
        Assert.Equal("LPro 2in", old.Filters[0].StationName);
        RigFile.Write(_folder, Sample("main"), create: true, new RigParts(FilterSet: "wheel-1"), keepExistingParts: true);
        Assert.Equal("LPro 2in", RigFile.Load(_folder, "main").Filters[0].StationName);

        PartFile.Write(_folder, PartKind.FilterSet, "wheel-1", old, create: false);
        Assert.DoesNotContain("ninaName", File.ReadAllText(path));
        Assert.Contains("stationName", File.ReadAllText(path));
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void Saving_a_rig_does_not_rewrite_a_part_that_exists_when_asked_to_keep_existing_parts()
    {
        RigFile.Write(_folder, Sample("main"), create: true, All);
        var before = File.ReadAllText(EquipmentLibrary.PathOf(_folder, PartKind.Scope, "ed100"));

        RigFile.Write(_folder, Sample("main", focal: 111), create: false, All, keepExistingParts: true);

        Assert.Equal(before, File.ReadAllText(EquipmentLibrary.PathOf(_folder, PartKind.Scope, "ed100")));
        Assert.Equal(900, RigFile.Load(_folder, "main").Scope.FocalLengthMm);   // the part rules, not the Rig's copy
    }
}
