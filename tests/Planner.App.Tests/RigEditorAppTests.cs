using Planner.App.ViewModels;
using Planner.Core.Tests;
using Planner.Data;

namespace Planner.App.Tests;

/// <summary>The Rigs editor of Settings (#146): every field checked in the editor, defaults with Reset, and the filter list from NINA.</summary>
public sealed class RigEditorAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private string RigPath(string name) => Path.Combine(_data.Folder, "rigs", name + ".json");

    private RigEditorViewModel Create(Func<IReadOnlyList<string>?>? ninaFilters = null) => new(_data.Folder, _ => { }, ninaFilters);

    [Fact]
    [Trait("Requirement", "DATA-011")]
    public void Every_wrong_field_is_named_in_one_message_and_nothing_is_written()
    {
        var before = File.ReadAllText(RigPath("main"));
        var editor = Create();

        editor.ScopeName = " ";
        editor.FocalLength = "0";
        editor.Reducer = "9";
        editor.SensorWidth = "600";
        editor.PixelSize = "abc";
        editor.FlatDarkMin = "-1";
        editor.AddFilterCommand.Execute(null);
        editor.Filters[1].Name = "l-pro";
        editor.Filters[0].FlatExposure = "0";
        editor.SaveCommand.Execute(null);

        Assert.Equal(
            "Nothing was saved: Telescope is empty. Focal length must be from 1 to 20000 mm. Reducer must be from 0.1 to 5. "
            + "Sensor width must be from 0.1 to 500 mm. Pixel size must be a number. Dark-flat threshold must be from 0 to 3600 s. "
            + "Filter 1 (L-Pro): flat exposure must be from 0.001 to 3600 s. Two filters are named L-Pro; use each name once.",
            editor.Message);
        Assert.True(editor.IsDirty);
        Assert.Equal(before, File.ReadAllText(RigPath("main")));
    }

    [Fact]
    [Trait("Requirement", "STN-003")]
    public void Light_exposure_gain_offset_and_binning_are_checked_saved_and_cleared_with_the_Rig()
    {
        var editor = Create();
        editor.LightExposure = "0";
        editor.LightGain = "1.5";
        editor.LightBinning = "9";
        editor.SaveCommand.Execute(null);
        Assert.Equal(
            "Nothing was saved: Light exposure must be from 0.1 to 3600 s. Binning must be from 1 to 4. Gain must be a whole number.",
            editor.Message);

        editor.LightExposure = "240";
        editor.LightGain = "100";
        editor.LightOffset = "30";
        editor.LightBinning = "1";
        editor.SaveCommand.Execute(null);
        Assert.Equal(new Planner.Engine.LightFrames(240, 100, 30, 1), RigFile.Load(_data.Folder, "main").Light);

        editor.LightExposure = editor.LightGain = editor.LightOffset = editor.LightBinning = "";
        editor.SaveCommand.Execute(null);
        Assert.Null(RigFile.Load(_data.Folder, "main").Light);
    }

    [Fact]
    [Trait("Requirement", "DATA-011")]
    public void A_new_rig_is_checked_for_its_name_its_filters_and_their_kind_before_the_file_is_touched()
    {
        var editor = Create();
        editor.NewCommand.Execute(null);
        editor.Name = "my/rig";
        editor.ScopeName = "Lens";
        editor.CameraName = "Camera";
        editor.FocalLength = "135";
        editor.SensorWidth = editor.SensorHeight = "10";
        editor.PixelSize = "3";
        editor.Filters[0].Kind = "";
        editor.SaveCommand.Execute(null);

        Assert.Equal(
            "Nothing was saved: Name 'my/rig' cannot be a file name; use letters, digits, spaces, '-' and '_'. Filter 1 has no name. "
            + "Filter 1: choose narrowband or broadband.",
            editor.Message);

        editor.RemoveFilterCommand.Execute(editor.Filters[0]);
        editor.Name = "";
        editor.SaveCommand.Execute(null);
        Assert.Equal("Nothing was saved: Name is empty. List at least one filter.", editor.Message);
        Assert.Equal(new[] { RigPath("main") }, Directory.GetFiles(Path.Combine(_data.Folder, "rigs")));
    }

    [Fact]
    [Trait("Requirement", "DATA-011")]
    public void Calibration_values_with_a_built_in_default_say_default_or_manual_and_reset_to_the_default()
    {
        var editor = Create();                                             // main.json names none of them
        Assert.Equal(("default", "default", "default", "default"),
            (editor.DarksSource, editor.FlatDarkMinSource, editor.OffsetCorrectionSource, editor.AmpGlowSource));

        editor.Darks = "shared";
        editor.FlatDarkMin = "5";
        editor.OffsetCorrection = "biasFrames";
        editor.AmpGlow = "mild";
        Assert.Equal(("manual", "manual", "manual", "manual"),
            (editor.DarksSource, editor.FlatDarkMinSource, editor.OffsetCorrectionSource, editor.AmpGlowSource));

        editor.ResetDarksCommand.Execute(null);
        editor.ResetFlatDarkMinCommand.Execute(null);
        editor.ResetOffsetCorrectionCommand.Execute(null);
        editor.ResetAmpGlowCommand.Execute(null);
        Assert.Equal(("none", "10", "synthetic", "none"), (editor.Darks, editor.FlatDarkMin, editor.OffsetCorrection, editor.AmpGlow));
        Assert.False(editor.IsDirty);
    }

    [Fact]
    [Trait("Requirement", "DATA-011")]
    public void Filters_NINA_lists_that_the_rig_lacks_are_added_and_their_kind_must_be_chosen()
    {
        IReadOnlyList<string>? wheel = null;
        var editor = Create(() => wheel);

        editor.AddNinaFiltersCommand.Execute(null);
        Assert.Equal("The active station has not listed its filter wheel. Switch the connection on under Settings, Stations, and check it.", editor.Message);
        Assert.Single(editor.Filters);

        wheel = new[] { "l-pro", "Ha", "OIII" };                           // L-Pro is on the Rig already, in another case
        editor.AddNinaFiltersCommand.Execute(null);
        Assert.Equal(new[] { "L-Pro", "Ha", "OIII" }, editor.Filters.Select(f => f.Name));
        Assert.Equal("", editor.Filters[1].Kind);
        Assert.Equal("Added 2 filters from the station: Ha, OIII. Choose the kind and role of each, then save.", editor.Message);

        editor.SaveCommand.Execute(null);
        Assert.Equal("Nothing was saved: Filter 2 (Ha): choose narrowband or broadband. Filter 3 (OIII): choose narrowband or broadband.", editor.Message);

        editor.Filters[1].Kind = editor.Filters[2].Kind = "narrowband";
        editor.SaveCommand.Execute(null);
        Assert.StartsWith("Saved ", editor.Message);
        Assert.Equal(3, RigFile.Load(_data.Folder, "main").Filters.Count);

        editor.AddNinaFiltersCommand.Execute(null);
        Assert.Equal("Every filter the station lists is on this Rig already.", editor.Message);
    }

    [Fact]
    [Trait("Requirement", "DATA-011")]
    public void A_camera_kept_as_a_part_is_picked_by_another_rig_without_typing_it_again()
    {
        var editor = Create();
        editor.KeepAsPartCommand.Execute("Camera");
        editor.KeepAsPartCommand.Execute("FilterSet");
        editor.SaveCommand.Execute(null);

        Assert.StartsWith("Saved", editor.Message);
        Assert.DoesNotContain("sensorWidthMm", File.ReadAllText(RigPath("main")));
        Assert.Contains(editor.CameraPart, editor.CameraParts);

        editor.NewCommand.Execute(null);
        editor.Name = "second";
        editor.ScopeName = "Lens";
        editor.FocalLength = "135";
        editor.CameraPart = editor.CameraPart.Length > 0 ? editor.CameraPart : editor.CameraParts[1];
        editor.FilterSetPart = editor.FilterSetParts[1];
        editor.SaveCommand.Execute(null);

        Assert.StartsWith("Saved", editor.Message);
        var second = RigFile.Load(_data.Folder, "second");
        Assert.Equal(RigFile.Load(_data.Folder, "main").Camera, second.Camera);
        Assert.Equal(RigFile.Load(_data.Folder, "main").Filters, second.Filters);
        Assert.Equal("main", editor.CameraPartShared);                   // #412: the mark beside the slot names the other Rig
        Assert.Equal("main", editor.FilterSetPartShared);
        Assert.Null(editor.ScopePartShared);                              // second has its own telescope
    }

    [Fact]
    [Trait("Requirement", "DATA-011")]
    public void A_part_name_that_is_taken_is_not_overwritten_by_keeping_another_section_under_it()
    {
        var editor = Create();
        editor.KeepAsPartCommand.Execute("Scope");
        editor.SaveCommand.Execute(null);
        var part = editor.ScopePart;

        editor.ScopePart = "";
        editor.KeepAsPartCommand.Execute("Scope");

        Assert.Equal("", editor.ScopePart);
        Assert.Contains($"already a telescope part named {part}", editor.Message);
    }

    [Fact]
    [Trait("Requirement", "DATA-011")]
    public void A_filter_known_to_NINA_by_another_name_is_not_added_twice_and_a_new_rigs_blank_line_is_replaced()
    {
        var editor = Create(() => new[] { "LPro 2in", "UV/IR" });
        editor.Filters[0].StationName = "LPro 2in";
        editor.AddNinaFiltersCommand.Execute(null);
        Assert.Equal(new[] { "L-Pro", "UV/IR" }, editor.Filters.Select(f => f.Name));

        editor.NewCommand.Execute(null);                                   // a new Rig starts with one blank filter line
        editor.AddNinaFiltersCommand.Execute(null);
        Assert.Equal(new[] { "LPro 2in", "UV/IR" }, editor.Filters.Select(f => f.Name));
    }

    [Fact]
    [Trait("Requirement", "DATA-011")]
    public void A_reducer_a_guide_scope_and_a_guide_camera_are_saved_with_the_Rig_and_give_the_guiding_scale()
    {
        var editor = Create();
        editor.Reducer = "0.8";
        editor.GuideScopeSection.IsPresent = true;
        editor.GuideScopeSection.Name = "Mini guide";
        editor.GuideScopeSection.SetValue("focalLengthMm", "240");
        editor.GuideCameraSection.IsPresent = true;
        editor.GuideCameraSection.Name = "ASI120";
        editor.GuideCameraSection.SetValue("pixelSizeUm", "3.75");

        Assert.Contains("Guiding:", editor.GuideText);
        editor.SaveCommand.Execute(null);

        Assert.StartsWith("Saved", editor.Message);
        Assert.Equal(0.8, RigFile.Load(_data.Folder, "main").Scope.ReducerFactor);
        var again = Create();
        Assert.Equal("Mini guide", again.GuideScopeSection.Name);
        Assert.Equal("3.75", again.GuideCameraSection.Value("pixelSizeUm"));
        Assert.Equal("0.8", again.Reducer);
        Assert.False(again.FocuserSection.IsPresent);
    }

    [Fact]
    [Trait("Requirement", "DATA-011")]
    public void An_optional_part_with_a_missing_number_is_named_and_nothing_is_written()
    {
        var before = File.ReadAllText(RigPath("main"));
        var editor = Create();
        editor.GuideCameraSection.IsPresent = true;
        editor.GuideCameraSection.Name = "ASI120";
        editor.SaveCommand.Execute(null);

        Assert.Contains("Guide camera: pixel size is empty.", editor.Message);
        Assert.Equal(before, File.ReadAllText(RigPath("main")));
    }

    [Fact]
    [Trait("Requirement", "DATA-011")]
    public void A_part_is_deleted_from_the_editor_only_when_no_saved_Rig_uses_it()
    {
        var editor = Create();
        editor.KeepAsPartCommand.Execute("Camera");
        editor.SaveCommand.Execute(null);
        var part = editor.CameraPart;

        editor.DeletePartCommand.Execute("Camera");
        Assert.Contains($"{part} is used by main", editor.Message);
        Assert.Equal(part, editor.CameraPart);
        Assert.Contains(part, EquipmentLibrary.Names(_data.Folder, PartKind.Camera));

        editor.CameraPart = "";
        editor.SaveCommand.Execute(null);
        editor.CameraPart = part;
        editor.DeletePartCommand.Execute("Camera");

        Assert.StartsWith("Deleted the camera part", editor.Message);
        Assert.Equal("", editor.CameraPart);
        Assert.DoesNotContain(part, EquipmentLibrary.Names(_data.Folder, PartKind.Camera));
        Assert.DoesNotContain(part, editor.CameraParts);
    }
}
