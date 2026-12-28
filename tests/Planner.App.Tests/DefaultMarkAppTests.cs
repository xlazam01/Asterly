using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

/// <summary>Make default on the Rig and Site editors (#331): the same choice as Rig/Site at start on Basic, written by the Save bar.</summary>
public sealed class DefaultMarkAppTests : IDisposable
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

    private void CopyRig(string from, string to)
    {
        var folder = Path.Combine(_data.Folder, "rigs");
        File.WriteAllText(Path.Combine(folder, to + ".json"), File.ReadAllText(Path.Combine(folder, from + ".json")));
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void Make_default_on_the_Rigs_tab_writes_defaultRig_and_clearing_goes_back_to_the_first_one_found()
    {
        CopyRig("main", "second");
        var model = Create();
        var settings = model.Settings;
        settings.RigEditor.Selected = "second";
        Assert.False(settings.EditedRigIsDefault);

        settings.MakeRigDefaultCommand.Execute(null);

        Assert.True(settings.EditedRigIsDefault);
        Assert.Equal("second", settings.DefaultRig);                  // the Basic dropdown shows the same value
        Assert.Contains("Basic", settings.ChangedTabs);
        settings.SaveCommand.Execute(null);
        Assert.Equal("second", AppSettings.Load(_data.Folder).DefaultRig);
        Assert.Equal("second", Create().SelectedRig);

        settings.RigEditor.Selected = "main";
        Assert.False(settings.EditedRigIsDefault);
        settings.RigEditor.Selected = "second";
        settings.ClearRigDefaultCommand.Execute(null);
        settings.SaveCommand.Execute(null);
        Assert.Null(AppSettings.Load(_data.Folder).DefaultRig);
        Assert.Equal(SettingsViewModel.NoDefault, settings.DefaultRig);
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void Make_default_on_the_Sites_tab_does_the_same_for_the_Site()
    {
        var model = Create();
        var settings = model.Settings;
        settings.SiteEditor.Selected = "home";

        settings.MakeSiteDefaultCommand.Execute(null);
        Assert.True(settings.EditedSiteIsDefault);
        settings.SaveCommand.Execute(null);
        Assert.Equal("home", AppSettings.Load(_data.Folder).DefaultSite);

        settings.ClearSiteDefaultCommand.Execute(null);
        settings.SaveCommand.Execute(null);
        Assert.Null(AppSettings.Load(_data.Folder).DefaultSite);
    }

    [Fact]
    [Trait("Requirement", "UI-007")]
    public void A_default_that_is_no_longer_in_the_list_is_cleared_and_the_list_marks_the_default_in_words()
    {
        CopyRig("main", "second");
        var model = Create();
        var settings = model.Settings;
        settings.RigEditor.Selected = "second";
        settings.MakeRigDefaultCommand.Execute(null);
        settings.SaveCommand.Execute(null);

        settings.SetRigs(new[] { "main" });                           // "second" was deleted

        Assert.Equal(SettingsViewModel.NoDefault, settings.DefaultRig);
        Assert.True(settings.HasChanges);
        settings.SaveCommand.Execute(null);
        Assert.Null(AppSettings.Load(_data.Folder).DefaultRig);

        var marker = SettingsViewModel.DefaultMarker;
        Assert.Equal("main  (default)", marker.Convert(new List<object?> { "main", "main" }, typeof(string), null, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("second", marker.Convert(new List<object?> { "second", "main" }, typeof(string), null, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    [Trait("Requirement", "DATA-011")]
    public void Renaming_a_Rig_lists_the_changes_first_and_the_default_and_the_Rig_in_use_follow()
    {
        CopyRig("main", "second");
        Directory.CreateDirectory(Path.Combine(_data.Folder, "projects"));
        File.WriteAllText(Path.Combine(_data.Folder, "projects", "m31.json"), """{ "name": "m31", "rig": "second" }""");
        var model = Create();
        var settings = model.Settings;
        var editor = settings.RigEditor;
        editor.Selected = "second";
        settings.MakeRigDefaultCommand.Execute(null);
        settings.SaveCommand.Execute(null);
        model.SelectedRig = "second";

        editor.StartRenameCommand.Execute(null);
        editor.RenameName = "third";
        editor.PreviewRenameCommand.Execute(null);

        Assert.True(editor.CanApplyRename);
        Assert.Contains(editor.RenameChanges!, l => l.Contains("rigs/second.json to rigs/third.json"));
        Assert.Contains(editor.RenameChanges!, l => l.Contains("projects/m31.json"));
        Assert.Contains(editor.RenameChanges!, l => l.StartsWith("Rig at start in Settings: second becomes third"));
        Assert.True(File.Exists(Path.Combine(_data.Folder, "rigs", "second.json")));      // nothing happened yet

        editor.ApplyRenameCommand.Execute(null);

        Assert.False(File.Exists(Path.Combine(_data.Folder, "rigs", "second.json")));
        Assert.Equal("third", editor.Selected);
        Assert.Contains("third", editor.Names);
        Assert.Equal("third", AppSettings.Load(_data.Folder).DefaultRig);
        Assert.Equal("third", settings.DefaultRig);
        Assert.False(settings.HasChanges);
        Assert.Equal("third", model.SelectedRig);
        Assert.Contains("third", model.RigChoices);
        Assert.Contains("\"rig\": \"third\"", File.ReadAllText(Path.Combine(_data.Folder, "projects", "m31.json")));
        Assert.Equal("third", Create().SelectedRig);
    }

    [Fact]
    [Trait("Requirement", "DATA-011")]
    public void A_rename_is_refused_with_the_reason_and_while_the_Rig_has_unsaved_changes()
    {
        CopyRig("main", "second");
        var model = Create();
        var editor = model.Settings.RigEditor;
        editor.Selected = "main";

        editor.StartRenameCommand.Execute(null);
        editor.RenameName = "second";
        editor.PreviewRenameCommand.Execute(null);
        Assert.False(editor.CanApplyRename);
        Assert.Contains("already a Rig named second", editor.RenameChanges![0]);
        editor.ApplyRenameCommand.Execute(null);
        Assert.True(File.Exists(Path.Combine(_data.Folder, "rigs", "main.json")));

        editor.CancelRenameCommand.Execute(null);
        editor.ScopeName = "Changed";
        editor.StartRenameCommand.Execute(null);
        Assert.False(editor.RenameOpen);
        Assert.Contains("Save or revert", editor.Message);
    }
}
