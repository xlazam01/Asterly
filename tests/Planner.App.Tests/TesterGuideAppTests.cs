using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Data;

namespace Planner.App.Tests;

/// <summary>What stopped a tester who followed docs/try-v1.md in the 0.1.0 app.</summary>
public sealed class TesterGuideAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private MainViewModel Create()
    {
        _data.WriteCatalogue();
        return new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
        };
    }

    private string SitePath => Path.Combine(_data.Folder, "sites", "home.json");

    private static void Settle()
    {
        for (var i = 0; i < 3; i++)
            Dispatcher.UIThread.RunJobs();
    }

    // ---- Convert to parts -----------------------------------------------------------------------------------------

    [AvaloniaFact]
    [Trait("Requirement", "UI-007")]
    public async Task The_first_Convert_to_parts_on_the_open_page_can_be_saved()
    {
        var model = Create();
        var window = new Planner.App.Views.MainWindow { DataContext = model, Width = 1440, Height = 1300 };
        window.Show();
        await model.RefreshAsync();
        model.IsSettingsOpen = true;
        model.Settings.SelectedTab = "Rigs";
        Settle();
        var editor = model.Settings.RigEditor;
        Assert.True(editor.HasInlineSections);

        editor.ConvertToPartsCommand.Execute(null);
        Settle();

        Assert.NotEqual("", editor.ScopePart);
        Assert.NotEqual("", editor.CameraPart);
        Assert.NotEqual("", editor.FilterSetPart);
        Assert.True(model.Settings.HasChanges);
        var scope = window.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "RigScopePartChoice");
        Assert.Equal(editor.ScopePart, scope.SelectedItem);                       // the slot names the part before the save too

        model.Settings.SelectedTab = "Parts";                                     // the way the message sends the user: nothing is lost
        Settle();
        model.Settings.SelectedTab = "Rigs";
        Settle();
        Assert.True(model.Settings.HasChanges);

        model.Settings.RevertCommand.Execute(null);                               // Revert takes the unsaved parts out of the lists again
        Settle();
        Assert.Equal("", editor.ScopePart);
        Assert.Equal(new[] { "" }, editor.ScopeParts);
        Assert.False(model.Settings.HasChanges);

        editor.ConvertToPartsCommand.Execute(null);
        Settle();
        model.Settings.SaveCommand.Execute(null);
        Settle();
        Assert.False(model.Settings.HasChanges);
        Assert.False(editor.HasInlineSections);
        window.Close();
    }

    // ---- a Site file edited outside Settings ------------------------------------------------------------------------

    private void EditSiteFile() => File.WriteAllText(SitePath, File.ReadAllText(SitePath).Replace("250", "612"));

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void The_Sites_tab_reads_a_file_edited_outside_the_app_again()
    {
        var model = Create();
        var editor = model.Settings.SiteEditor;
        Assert.Equal("250", editor.Elevation);

        EditSiteFile();
        model.IsSettingsOpen = true;
        Assert.Equal("612", editor.Elevation);

        File.WriteAllText(SitePath, File.ReadAllText(SitePath).Replace("612", "613"));
        model.Settings.SelectedTab = "Sites";
        Assert.Equal("613", editor.Elevation);
        Assert.False(model.Settings.HasChanges);
    }

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void Save_asks_before_it_writes_over_a_Site_file_edited_outside_the_app()
    {
        var model = Create();
        model.IsSettingsOpen = true;
        model.Settings.SelectedTab = "Sites";
        var editor = model.Settings.SiteEditor;
        editor.MinAltitude = "31";
        EditSiteFile();

        model.Settings.SaveCommand.Execute(null);

        Assert.Equal(612, SiteFile.Load(_data.Folder, "home").ElevationM);          // nothing was written
        Assert.StartsWith("Sites: not saved. ", Assert.Single(model.Settings.SaveResults).Text);
        Assert.Contains("outside Settings", editor.SyncChoice!.Heading);
        Assert.Equal("31", editor.MinAltitude);

        editor.SyncChoice.TakeTheirsCommand.Execute(null);
        Assert.Equal(("612", "30"), (editor.Elevation, editor.MinAltitude));
        Assert.False(model.Settings.HasChanges);
    }

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void Keeping_the_edits_writes_them_over_the_edited_Site_file()
    {
        var model = Create();
        var editor = model.Settings.SiteEditor;
        editor.MinAltitude = "31";
        EditSiteFile();
        model.Settings.SaveCommand.Execute(null);

        editor.SyncChoice!.KeepMineCommand.Execute(null);

        var site = SiteFile.Load(_data.Folder, "home");
        Assert.Equal((250.0, 31.0), (site.ElevationM, site.MinAltitudeDeg));
        Assert.False(editor.HasSyncChoice);
        Assert.False(model.Settings.HasChanges);

        editor.Elevation = "310";                                                 // the app's own save is not an edit from outside
        model.Settings.SaveCommand.Execute(null);
        Assert.False(editor.HasSyncChoice);
        Assert.Equal(310, SiteFile.Load(_data.Folder, "home").ElevationM);
    }

    // ---- a Rig file edited outside Settings -------------------------------------------------------------------------

    private string RigPath => Path.Combine(_data.Folder, "rigs", "main.json");

    private string ScopePartPath => EquipmentLibrary.PathOf(_data.Folder, PartKind.Scope, "tube");

    private void EditRigFile(double focalLength)
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(RigPath))!;
        root["scope"]!["focalLengthMm"] = focalLength;
        File.WriteAllText(RigPath, root.ToJsonString());
    }

    /// <summary>The Rig's telescope becomes the part "tube" with this focal length.</summary>
    private void WriteScopePart(double focalLength)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ScopePartPath)!);
        File.WriteAllText(ScopePartPath, $$"""{ "schemaVersion": 1, "name": "Tube", "focalLengthMm": {{focalLength}} }""");
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(RigPath))!;
        root["scope"] = new System.Text.Json.Nodes.JsonObject { ["part"] = "tube" };
        File.WriteAllText(RigPath, root.ToJsonString());
    }

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void The_Rigs_tab_reads_a_file_edited_outside_the_app_again()
    {
        var model = Create();
        var editor = model.Settings.RigEditor;

        EditRigFile(612);
        model.IsSettingsOpen = true;
        Assert.Equal("612", editor.FocalLength);

        EditRigFile(613);
        model.Settings.SelectedTab = "Rigs";
        Assert.Equal("613", editor.FocalLength);
        Assert.False(model.Settings.HasChanges);
    }

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void Save_asks_before_it_writes_over_a_Rig_file_edited_outside_the_app()
    {
        var model = Create();
        model.IsSettingsOpen = true;
        model.Settings.SelectedTab = "Rigs";
        var editor = model.Settings.RigEditor;
        editor.LightGain = "77";
        EditRigFile(612);

        model.Settings.SaveCommand.Execute(null);

        Assert.Equal(612, RigFile.Load(_data.Folder, "main").Scope.FocalLengthMm);   // nothing was written
        Assert.StartsWith("Rigs: not saved. ", Assert.Single(model.Settings.SaveResults).Text);
        Assert.Contains("outside Settings", editor.SyncChoice!.Heading);
        Assert.Equal("77", editor.LightGain);

        editor.SyncChoice.TakeTheirsCommand.Execute(null);
        Assert.Equal(("612", ""), (editor.FocalLength, editor.LightGain));
        Assert.False(model.Settings.HasChanges);
    }

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void Keeping_the_edits_writes_them_over_the_edited_Rig_file()
    {
        var model = Create();
        var editor = model.Settings.RigEditor;
        var focal = RigFile.Load(_data.Folder, "main").Scope.FocalLengthMm;
        editor.LightGain = "77";
        EditRigFile(612);
        model.Settings.SaveCommand.Execute(null);

        editor.SyncChoice!.KeepMineCommand.Execute(null);

        var rig = RigFile.Load(_data.Folder, "main");
        Assert.Equal((focal, (int?)77), (rig.Scope.FocalLengthMm, rig.Light?.Gain));
        Assert.False(editor.HasSyncChoice);
        Assert.False(model.Settings.HasChanges);

        editor.LightGain = "78";                                                  // the app's own save is not an edit from outside
        model.Settings.SaveCommand.Execute(null);
        Assert.False(editor.HasSyncChoice);
        Assert.Equal(78, RigFile.Load(_data.Folder, "main").Light?.Gain);
    }

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void Taking_a_Rig_file_that_cannot_be_read_says_why_and_keeps_asking()
    {
        var model = Create();
        var editor = model.Settings.RigEditor;
        editor.LightGain = "77";
        EditRigFile(-5);
        model.Settings.SaveCommand.Execute(null);

        editor.SyncChoice!.TakeTheirsCommand.Execute(null);
        Assert.Contains("main.json", Assert.Single(model.Settings.SaveResults).Text);
        Assert.Equal("77", editor.LightGain);

        model.Settings.SaveCommand.Execute(null);
        Assert.True(editor.HasSyncChoice);
        Assert.Contains("-5", File.ReadAllText(RigPath));
    }

    /// <summary>A Save of the Rig never writes a part file that exists, so a part edited outside is shown again but does not raise the question.</summary>
    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void A_part_file_edited_outside_the_app_is_shown_again_and_does_not_hold_up_a_Save_of_the_Rig()
    {
        WriteScopePart(500);
        var model = Create();
        var editor = model.Settings.RigEditor;
        Assert.Equal("500", editor.FocalLength);

        WriteScopePart(612);
        model.Settings.SelectedTab = "Rigs";
        Assert.Equal("612", editor.FocalLength);

        editor.LightGain = "77";
        WriteScopePart(613);
        model.Settings.SaveCommand.Execute(null);

        Assert.False(editor.HasSyncChoice);
        var rig = RigFile.Load(_data.Folder, "main");
        Assert.Equal((613.0, (int?)77), (rig.Scope.FocalLengthMm, rig.Light?.Gain));
    }

    // ---- a part file edited outside Settings ------------------------------------------------------------------------

    private static PartFieldRow FocalLength(PartsViewModel parts) => parts.Fields.Single(f => f.Field.Key == "focalLengthMm");

    private double FiledFocalLength => RigFile.Load(_data.Folder, "main").Scope.FocalLengthMm;

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void The_Parts_tab_reads_a_file_edited_outside_the_app_again()
    {
        WriteScopePart(500);
        var model = Create();
        var parts = model.Settings.Parts;
        Assert.Equal(("tube", "500"), (parts.Selected, FocalLength(parts).Value));

        WriteScopePart(612);
        model.IsSettingsOpen = true;
        Assert.Equal("612", FocalLength(parts).Value);

        WriteScopePart(613);
        model.Settings.SelectedTab = "Parts";
        Assert.Equal("613", FocalLength(parts).Value);
        Assert.False(model.Settings.HasChanges);
    }

    [AvaloniaFact]
    [Trait("Requirement", "DATA-009")]
    public async Task Save_asks_on_the_open_page_before_it_writes_over_a_part_file_edited_outside_the_app()
    {
        WriteScopePart(500);
        var model = Create();
        var window = new Planner.App.Views.MainWindow { DataContext = model, Width = 1440, Height = 1300 };
        window.Show();
        await model.RefreshAsync();
        model.IsSettingsOpen = true;
        model.Settings.SelectedTab = "Parts";
        Settle();
        var parts = model.Settings.Parts;
        parts.Name = "Tube two";
        WriteScopePart(612);

        model.Settings.SaveCommand.Execute(null);
        Settle();

        Assert.Equal(612, FiledFocalLength);                                      // nothing was written
        Assert.StartsWith("Parts: not saved. ", Assert.Single(model.Settings.SaveResults).Text);
        Assert.Contains("telescope part tube was changed outside Settings", parts.SyncChoice!.Heading);
        Assert.Equal("Tube two", parts.Name);
        var take = window.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Content as string == "Take the file's");

        take.Command!.Execute(null);
        Settle();
        Assert.Equal(("Tube", "612"), (parts.Name, FocalLength(parts).Value));
        Assert.False(parts.HasSyncChoice);
        Assert.False(model.Settings.HasChanges);
        window.Close();
    }

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void Keeping_the_edits_writes_them_over_the_edited_part_file()
    {
        WriteScopePart(500);
        var model = Create();
        var parts = model.Settings.Parts;
        FocalLength(parts).Value = "550";
        WriteScopePart(612);
        model.Settings.SaveCommand.Execute(null);

        parts.SyncChoice!.KeepMineCommand.Execute(null);
        Assert.Equal(550, FiledFocalLength);
        Assert.False(parts.HasSyncChoice);
        Assert.False(model.Settings.HasChanges);

        FocalLength(parts).Value = "560";                                         // the app's own save is not an edit from outside
        model.Settings.SaveCommand.Execute(null);
        Assert.False(parts.HasSyncChoice);
        Assert.Equal(560, FiledFocalLength);
    }

    [Fact]
    [Trait("Requirement", "DATA-009")]
    public void Taking_a_part_file_that_cannot_be_read_says_why_and_keeps_asking()
    {
        WriteScopePart(500);
        var model = Create();
        var parts = model.Settings.Parts;
        FocalLength(parts).Value = "550";
        WriteScopePart(-5);
        model.Settings.SaveCommand.Execute(null);

        parts.SyncChoice!.TakeTheirsCommand.Execute(null);
        Assert.Contains("tube.json", Assert.Single(model.Settings.SaveResults).Text);
        Assert.Equal("550", FocalLength(parts).Value);

        model.Settings.SaveCommand.Execute(null);
        Assert.True(parts.HasSyncChoice);
        Assert.Contains("-5", File.ReadAllText(ScopePartPath));
    }

    [Fact]
    [Trait("Requirement", "SYNC-013")]
    public void A_part_written_by_a_newer_Asterly_is_not_saved_over_and_the_editor_says_why()
    {
        WriteScopePart(500);
        var model = Create();
        var parts = model.Settings.Parts;
        FocalLength(parts).Value = "550";
        var newer = File.ReadAllText(ScopePartPath).Replace("\"schemaVersion\": 1", "\"schemaVersion\": 99");
        File.WriteAllText(ScopePartPath, newer);

        model.Settings.SaveCommand.Execute(null);

        Assert.Contains("written by a newer Asterly, update this computer", Assert.Single(model.Settings.SaveResults).Text);
        Assert.False(parts.HasSyncChoice);
        Assert.Equal(newer, File.ReadAllText(ScopePartPath));
    }
}
