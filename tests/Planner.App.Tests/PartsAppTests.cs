using Planner.App.ViewModels;
using Planner.Core.Tests;
using Planner.Data;

namespace Planner.App.Tests;

/// <summary>The Parts tab and the slimmed Rig editor (#322): parts are typed once on the Parts tab, a Rig only picks them.</summary>
public sealed class PartsAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private string RigPath(string name) => Path.Combine(_data.Folder, "rigs", name + ".json");

    private (RigEditorViewModel Rig, PartsViewModel Parts) Create()
    {
        var rig = new RigEditorViewModel(_data.Folder, _ => { });
        return (rig, new PartsViewModel(_data.Folder, rig.RefreshParts));
    }

    [Fact]
    [Trait("Requirement", "DATA-011")]
    public void The_parts_are_grouped_in_three_categories_with_a_kind_each()
    {
        var (_, parts) = Create();

        Assert.Equal(new[] { "Optics", "Guiding", "Support" }, parts.CategoryTabs.Select(t => t.Label));
        Assert.Equal(new[] { "Telescope", "Reducer / flattener", "Filter set", "Camera", "Smart telescope" }, parts.KindTabs.Select(t => t.Label));
        parts.ChooseCategoryCommand.Execute("Support");
        Assert.Equal(new[] { "Mount", "Rotator", "Focuser", "Flat panel", "Power box and dew heaters" }, parts.KindTabs.Select(t => t.Label));
        Assert.Equal(PartKind.Mount, parts.Kind);
    }

    [Fact]
    [Trait("Requirement", "DATA-011")]
    public void A_part_is_made_on_the_Parts_tab_and_a_Rig_picks_it_without_typing_it_again()
    {
        var (rig, parts) = Create();
        parts.ChooseKindCommand.Execute("Reducer");
        parts.NewCommand.Execute(null);
        parts.Name = "TS 0.8x";
        parts.Fields.Single(f => f.Field.Key == "factor").Value = "0.8";
        parts.SaveCommand.Execute(null);

        Assert.StartsWith("Saved", parts.Message);
        var file = parts.Names.Single();

        rig.ReducerSection.Part = file;
        Assert.Equal("0.8", rig.Reducer);
        rig.SaveCommand.Execute(null);

        Assert.StartsWith("Saved", rig.Message);
        Assert.Equal(0.8, RigFile.Load(_data.Folder, "main").Scope.ReducerFactor);
        Assert.Equal(new[] { "main" }, EquipmentLibrary.UsedBy(_data.Folder, PartKind.Reducer, file));
        Assert.Contains("Used by main", parts.UsedByText);
    }

    [Fact]
    [Trait("Requirement", "DATA-011")]
    public void A_wrong_value_on_a_part_is_refused_and_a_part_in_use_cannot_be_deleted()
    {
        var (rig, parts) = Create();
        rig.KeepAsPartCommand.Execute("Camera");
        rig.SaveCommand.Execute(null);
        var file = rig.CameraPart;

        parts.ChooseKindCommand.Execute("Camera");
        parts.Selected = file;
        parts.Fields.Single(f => f.Field.Key == "pixelSizeUm").Value = "abc";
        Assert.True(parts.IsDirty);
        parts.SaveCommand.Execute(null);
        Assert.Contains("pixel size must be a number", parts.Message);

        parts.Revert();
        Assert.False(parts.IsDirty);
        parts.DeleteCommand.Execute(null);
        Assert.Contains($"{file} is used by main", parts.Message);
        Assert.Contains(file, parts.Names);
    }

    [Fact]
    [Trait("Requirement", "DATA-011")]
    public void A_part_changed_on_the_Parts_tab_shows_in_the_Rig_that_uses_it_and_the_Rig_save_does_not_overwrite_it()
    {
        var (rig, parts) = Create();
        rig.KeepAsPartCommand.Execute("Scope");
        rig.SaveCommand.Execute(null);
        var file = rig.ScopePart;
        Assert.Equal("900", rig.FocalLength);

        parts.ChooseKindCommand.Execute("Scope");
        parts.Selected = file;
        parts.Fields.Single(f => f.Field.Key == "focalLengthMm").Value = "750";
        parts.SaveCommand.Execute(null);

        Assert.Equal("750", rig.FocalLength);                           // the Rig editor read the part again
        rig.SaveCommand.Execute(null);
        Assert.Equal(750, RigFile.Load(_data.Folder, "main").Scope.FocalLengthMm);
    }

    [Fact]
    [Trait("Requirement", "DATA-011")]
    public void A_Rig_with_its_own_sections_is_converted_to_parts_and_then_has_none_left()
    {
        var (rig, parts) = Create();
        Assert.True(rig.HasInlineSections);
        Assert.Empty(EquipmentLibrary.Names(_data.Folder, PartKind.Camera));

        rig.ConvertToPartsCommand.Execute(null);
        rig.SaveCommand.Execute(null);

        Assert.StartsWith("Saved", rig.Message);
        Assert.False(rig.HasInlineSections);
        Assert.NotEmpty(EquipmentLibrary.Names(_data.Folder, PartKind.Camera));
        Assert.NotEmpty(EquipmentLibrary.Names(_data.Folder, PartKind.Scope));
        Assert.Contains("\"part\"", File.ReadAllText(RigPath("main")));
        Assert.Equal(900, RigFile.Load(_data.Folder, "main").Scope.FocalLengthMm);
        parts.Refresh();
        parts.ChooseKindCommand.Execute("FilterSet");
        Assert.Single(parts.Filters);
    }

    [Fact]
    [Trait("Requirement", "DATA-011")]
    public void Choosing_none_for_an_optional_part_removes_it_from_the_Rig_and_keeps_the_part_file()
    {
        var (rig, parts) = Create();
        parts.ChooseCategoryCommand.Execute("Guiding");
        parts.ChooseKindCommand.Execute("GuideCamera");
        parts.NewCommand.Execute(null);
        parts.Name = "ASI120";
        parts.Fields.Single(f => f.Field.Key == "pixelSizeUm").Value = "3.75";
        parts.SaveCommand.Execute(null);
        var file = parts.Names.Single();

        rig.GuideCameraSection.Part = file;
        Assert.True(rig.GuideCameraSection.IsPresent);
        rig.GuideCameraSection.Part = "";

        Assert.False(rig.GuideCameraSection.IsPresent);
        Assert.Contains(file, EquipmentLibrary.Names(_data.Folder, PartKind.GuideCamera));
    }

    // ---- #342: the parts catalogue ------------------------------------------------------------------------------------------------

    private const string Sheet = "\"dataSheet\": \"https://example.com/sheet\", \"checked\": \"2026-11-16\"";

    private static (string, string) CatalogueFile(string name, string category, string version, params string[] entries) =>
        (name, $$"""{ "version": "{{version}}", "category": "{{category}}", "entries": [ {{string.Join(", ", entries)}} ] }""");

    private static PartsCatalogue Catalogue(string version = "2026.11.1", double focal = 400) => PartsCatalogue.Parse(new[]
    {
        CatalogueFile("telescopes.json", "telescope", version,
            $$"""{ "id": "askar-fra400", "vendor": "Askar", "model": "FRA400", {{Sheet}}, "apertureMm": 72, "focalLengthMm": {{focal}} }""",
            $$"""{ "id": "skywatcher-esprit-100ed", "vendor": "Sky-Watcher", "model": "Esprit 100ED", {{Sheet}}, "apertureMm": 100, "focalLengthMm": 550 }"""),
        CatalogueFile("smart-telescopes.json", "smartTelescope", version,
            $$"""{ "id": "vaonis-vespera-ii", "vendor": "Vaonis", "model": "Vespera II", {{Sheet}}, "apertureMm": 50, "focalLengthMm": 250, "resolutionX": 3840, "resolutionY": 2160, "pixelSizeUm": 2.9, "mount": "altAz" }"""),
        CatalogueFile("filters.json", "filter", version,
            $$"""{ "id": "optolong-l-extreme", "vendor": "Optolong", "model": "L-eXtreme", {{Sheet}}, "type": "dualBand" }"""),
    });

    private PartsViewModel PickFra400()
    {
        var parts = new PartsViewModel(_data.Folder, () => { }, Catalogue());
        parts.CatalogueCommand.Execute(null);
        parts.SearchText = "fra400";
        parts.PickCommand.Execute(parts.Results.Single());
        return parts;
    }

    [Fact]
    [Trait("Requirement", "CAT-002")]
    public void Add_from_catalogue_searches_as_you_type_and_filters_by_vendor()
    {
        var parts = new PartsViewModel(_data.Folder, () => { }, Catalogue());

        parts.CatalogueCommand.Execute(null);
        Assert.True(parts.IsPicking);
        Assert.Equal(2, parts.Results.Count);
        Assert.Equal(new[] { PartsViewModel.AllVendors, "Askar", "Sky-Watcher" }, parts.VendorChoices);

        parts.SearchText = "esprit 100";
        Assert.Equal("Sky-Watcher Esprit 100ED", parts.Results.Single().Title);
        Assert.Equal("550 mm · Ø 100 mm · f/5.5", parts.Results.Single().KeyValues);
        parts.SearchText = "";
        parts.VendorChoice = "Askar";
        Assert.Equal("Askar FRA400", parts.Results.Single().Title);
        parts.SearchText = "nothing like it";
        Assert.Empty(parts.Results);
        Assert.StartsWith("Nothing matches", parts.ResultsText);
    }

    [Fact]
    [Trait("Requirement", "CAT-004")]
    public void A_picked_part_shows_catalogue_values_a_change_is_manual_and_Reset_brings_the_catalogue_value_back()
    {
        var parts = PickFra400();
        Assert.True(parts.IsNew);
        Assert.False(parts.IsPicking);
        Assert.Equal("Askar FRA400", parts.Name);
        var focal = parts.Fields.Single(f => f.Field.Key == "focalLengthMm");
        Assert.Equal(("400", "catalogue 2026.11.1", false), (focal.Value, focal.SourceText, focal.CanReset));
        parts.SaveCommand.Execute(null);
        Assert.StartsWith("Saved", parts.Message);
        Assert.Equal("Askar-FRA400", parts.Selected);
        Assert.StartsWith("From the catalogue 2026.11.1: Askar FRA400, data sheet https://example.com/sheet", parts.OriginText);

        focal = parts.Fields.Single(f => f.Field.Key == "focalLengthMm");
        focal.Value = "380";
        Assert.Equal(("manual", true), (focal.SourceText, focal.CanReset));
        parts.SaveCommand.Execute(null);
        Assert.Equal(380, RigFile.ReadPart(_data.Folder, PartKind.Scope, "Askar-FRA400").Scope.FocalLengthMm);

        focal = parts.Fields.Single(f => f.Field.Key == "focalLengthMm");
        Assert.Equal("manual", focal.SourceText);
        focal.ResetCommand.Execute(null);
        Assert.Equal(("400", "catalogue 2026.11.1"), (focal.Value, focal.SourceText));
        parts.SaveCommand.Execute(null);
        Assert.Equal(400, RigFile.ReadPart(_data.Folder, PartKind.Scope, "Askar-FRA400").Scope.FocalLengthMm);
    }

    [Fact]
    [Trait("Requirement", "CAT-004")]
    public void Unlink_makes_a_picked_part_the_users_own_with_no_catalogue_source_or_updates()
    {
        var old = PickFra400();
        old.SaveCommand.Execute(null);

        var parts = new PartsViewModel(_data.Folder, () => { }, Catalogue("2026.12.1", focal: 405));
        parts.Selected = "Askar-FRA400";
        Assert.True(parts.HasOrigin);
        Assert.True(parts.HasUpdate);

        parts.UnlinkCommand.Execute(null);
        Assert.False(parts.HasOrigin);
        Assert.Null(parts.OriginText);
        Assert.False(parts.HasUpdate);
        Assert.True(parts.IsDirty);
        var focal = parts.Fields.Single(f => f.Field.Key == "focalLengthMm");
        Assert.Equal(("400", null, false), (focal.Value, focal.SourceText, focal.CanReset));

        parts.SaveCommand.Execute(null);
        Assert.Null(PartFile.Read(_data.Folder, PartKind.Scope, "Askar-FRA400").Origin);
        Assert.Equal(400, RigFile.ReadPart(_data.Folder, PartKind.Scope, "Askar-FRA400").Scope.FocalLengthMm);

        var reopened = new PartsViewModel(_data.Folder, () => { }, Catalogue("2026.12.1", focal: 405));
        reopened.Selected = "Askar-FRA400";
        Assert.False(reopened.HasOrigin);
        Assert.False(reopened.HasUpdate);
        Assert.False(reopened.IsDirty);
    }

    [Fact]
    [Trait("Requirement", "CAT-005")]
    public void A_newer_catalogue_marks_the_part_and_Apply_takes_its_values_only_when_asked()
    {
        var old = PickFra400();
        old.SaveCommand.Execute(null);
        Assert.False(old.HasUpdate);

        var parts = new PartsViewModel(_data.Folder, () => { }, Catalogue("2026.12.1", focal: 405));
        parts.Selected = "Askar-FRA400";
        Assert.True(parts.HasUpdate);
        Assert.Equal("The catalogue 2026.12.1 gives other values for this part: focal length 400 → 405.", parts.UpdateText);
        Assert.Equal("400", parts.Fields.Single(f => f.Field.Key == "focalLengthMm").Value);   // nothing changed by itself
        Assert.False(parts.IsDirty);

        parts.ApplyCommand.Execute(null);
        Assert.Equal("405", parts.Fields.Single(f => f.Field.Key == "focalLengthMm").Value);
        Assert.True(parts.IsDirty);
        parts.SaveCommand.Execute(null);
        Assert.Equal(405, RigFile.ReadPart(_data.Folder, PartKind.Scope, "Askar-FRA400").Scope.FocalLengthMm);
        Assert.Equal("2026.12.1", PartFile.Read(_data.Folder, PartKind.Scope, "Askar-FRA400").Origin!.Version);
        Assert.False(parts.HasUpdate);
    }

    [Fact]
    [Trait("Requirement", "CAT-003")]
    public void A_catalogue_filter_is_added_to_the_open_filter_set()
    {
        var parts = new PartsViewModel(_data.Folder, () => { }, Catalogue());
        parts.ChooseKindCommand.Execute("FilterSet");
        parts.NewCommand.Execute(null);
        parts.Name = "Wheel";
        parts.Filters[0].Name = "L";
        parts.CatalogueCommand.Execute(null);

        parts.PickCommand.Execute(parts.Results.Single(r => r.Title == "Optolong L-eXtreme"));
        parts.SaveCommand.Execute(null);

        var filters = PartFile.Read(_data.Folder, PartKind.FilterSet, "Wheel").Filters;
        Assert.Equal(new[] { "L", "L-eXtreme" }, filters.Select(f => f.Name));
        Assert.Equal(("narrowband", "dualBand", "optolong-l-extreme"), (filters[1].Kind, filters[1].Role, filters[1].CatalogueId));
    }

    [Fact]
    [Trait("Requirement", "CAT-006")]
    public void A_smart_telescope_part_makes_a_Rig_without_a_telescope_camera_or_filter_set()
    {
        var (rig, _) = Create();
        var parts = new PartsViewModel(_data.Folder, rig.RefreshParts, Catalogue());
        parts.ChooseKindCommand.Execute("SmartTelescope");
        parts.CatalogueCommand.Execute(null);
        parts.PickCommand.Execute(parts.Results.Single());
        parts.SaveCommand.Execute(null);
        Assert.StartsWith("Saved", parts.Message);

        rig.NewCommand.Execute(null);
        rig.Name = "travel";
        rig.SmartTelescopePart = "Vaonis-Vespera-II";
        Assert.True(rig.IsSmartTelescope);
        rig.SaveCommand.Execute(null);

        Assert.StartsWith("Saved", rig.Message);
        var saved = RigFile.Load(_data.Folder, "travel");
        Assert.Equal("Vaonis Vespera II", saved.Device!.Name);
        Assert.Equal(250, saved.Scope.FocalLengthMm);
        var text = File.ReadAllText(RigPath("travel"));
        Assert.DoesNotContain("\"scope\"", text);
        Assert.Contains("\"smartTelescope\"", text);
    }

    [Fact]
    [Trait("Requirement", "CAT-008")]
    public void Not_listed_opens_the_request_form_with_the_search_text()
    {
        string? opened = null;
        var parts = new PartsViewModel(_data.Folder, () => { }, Catalogue(), url => opened = url);
        parts.CatalogueCommand.Execute(null);
        parts.SearchText = "Askar FRA999";

        parts.RequestCommand.Execute(null);

        Assert.Equal(PartsCatalogue.RequestUrl("Askar FRA999", PartKind.Scope), opened);
    }
}
