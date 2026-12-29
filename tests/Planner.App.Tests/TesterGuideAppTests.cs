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
}
