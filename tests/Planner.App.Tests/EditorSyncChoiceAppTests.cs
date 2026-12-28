using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Sync;

namespace Planner.App.Tests;

/// <summary>SYNC-025 (#325): a sync changed the file an editor holds unsaved edits of; Save asks which whole version to keep.</summary>
public sealed class EditorSyncChoiceAppTests : IDisposable
{
    private static readonly SyncVersion Theirs = new(new DateTimeOffset(2026, 11, 16, 14, 5, 0, TimeSpan.Zero), "Rig main: edited on ASTROPC", false);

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

    private string RigPath => Path.Combine(_data.Folder, "rigs", "main.json");

    /// <summary>What a sync does on this machine: writes the other machine's file and reports it.</summary>
    private string OtherMachineChangesTheRig(RigEditorViewModel editor)
    {
        var theirs = File.ReadAllText(RigPath).Replace("\"focalLengthMm\": 900", "\"focalLengthMm\": 1000");
        Assert.NotEqual(File.ReadAllText(RigPath), theirs);
        File.WriteAllText(RigPath, theirs);
        editor.FilesReceived(new[] { "rigs/main.json" }, path => path == "rigs/main.json" ? Theirs : null);
        return theirs;
    }

    [Fact]
    [Trait("Requirement", "SYNC-025")]
    public void Save_writes_nothing_while_the_file_changed_under_unsaved_edits_and_the_edits_stay()
    {
        var model = Create();
        var editor = model.Settings.RigEditor;
        editor.FocalLength = "720";
        var theirs = OtherMachineChangesTheRig(editor);

        model.Settings.SaveCommand.Execute(null);

        Assert.Equal(theirs, File.ReadAllText(RigPath));                               // the other machine's file is untouched
        Assert.Equal("720", editor.FocalLength);                                        // and the edits are kept
        Assert.True(editor.HasSyncChoice);
        Assert.Equal("Rig main", editor.SyncChoice!.What);
        Assert.Contains("Rig main: edited on ASTROPC", editor.SyncChoice.TheirsText);
        var result = Assert.Single(model.Settings.SaveResults);
        Assert.Equal(SaveOutcome.Refused, result.Outcome);
        Assert.Equal("Rigs: not saved. Rig main was changed on another computer since you opened it; choose a version on the Rigs tab.", result.Text);
        Assert.True(model.Settings.HasChanges);
    }

    [Fact]
    [Trait("Requirement", "SYNC-025")]
    public void Keeping_this_computers_version_writes_the_edits_and_the_save_bar_says_so()
    {
        var model = Create();
        var editor = model.Settings.RigEditor;
        editor.FocalLength = "720";
        OtherMachineChangesTheRig(editor);
        model.Settings.SaveCommand.Execute(null);

        editor.SyncChoice!.KeepMineCommand.Execute(null);

        Assert.False(editor.HasSyncChoice);
        Assert.Equal(720, Planner.Data.RigFile.Load(_data.Folder, "main").Scope.FocalLengthMm);
        Assert.False(model.Settings.HasChanges);
        var result = Assert.Single(model.Settings.SaveResults);
        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        Assert.StartsWith("Rigs: saved ", result.Text);
    }

    [Fact]
    [Trait("Requirement", "SYNC-025")]
    public void Taking_the_repos_version_shows_it_and_drops_the_edits()
    {
        var model = Create();
        var editor = model.Settings.RigEditor;
        editor.FocalLength = "720";
        var theirs = OtherMachineChangesTheRig(editor);

        editor.SyncChoice!.TakeTheirsCommand.Execute(null);

        Assert.False(editor.HasSyncChoice);
        Assert.Equal("1000", editor.FocalLength);
        Assert.False(editor.IsDirty);
        Assert.Equal(theirs, File.ReadAllText(RigPath));
        Assert.Equal("Rigs: took the other computer's version of Rig main; your unsaved edits were dropped.", Assert.Single(model.Settings.SaveResults).Text);
    }

    [Fact]
    [Trait("Requirement", "SYNC-025")]
    public void An_editor_without_unsaved_edits_shows_the_new_file_and_one_of_another_file_is_not_asked()
    {
        var model = Create();
        var editor = model.Settings.RigEditor;
        OtherMachineChangesTheRig(editor);

        Assert.False(editor.HasSyncChoice);
        Assert.Equal("1000", editor.FocalLength);                                       // read again at once

        editor.FocalLength = "720";
        editor.FilesReceived(new[] { "sites/home.json", "rigs/other.json" }, _ => Theirs);
        Assert.False(editor.HasSyncChoice);
    }

    [Fact]
    [Trait("Requirement", "SYNC-025")]
    public void A_site_whose_horizons_a_sync_changed_asks_too_and_keeping_mine_writes_the_site()
    {
        var model = Create();
        var editor = model.Settings.SiteEditor;
        editor.Elevation = "310";

        editor.FilesReceived(new[] { "horizons/home.json" }, path => path == "horizons/home.json" ? Theirs with { Message = "Site home: edited on ASTROPC" } : null);
        model.Settings.SaveCommand.Execute(null);

        Assert.True(editor.HasSyncChoice);
        Assert.Contains("Site home: edited on ASTROPC", editor.SyncChoice!.TheirsText);
        Assert.StartsWith("Sites: not saved. Site home was changed on another computer", Assert.Single(model.Settings.SaveResults).Text);
        Assert.NotEqual(310, Planner.Data.SiteFile.Load(_data.Folder, "home").ElevationM);

        editor.SyncChoice.KeepMineCommand.Execute(null);

        Assert.Equal(310, Planner.Data.SiteFile.Load(_data.Folder, "home").ElevationM);
        Assert.Equal(SaveOutcome.Saved, Assert.Single(model.Settings.SaveResults).Outcome);
    }

    [AvaloniaFact]
    [Trait("Requirement", "SYNC-025")]
    public void The_rigs_tab_shows_both_versions_and_draws_only_red_and_black_at_night()
    {
        var model = Create();
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        model.IsSettingsOpen = true;
        model.Settings.SelectedTab = "Rigs";
        model.Settings.RigEditor.FocalLength = "720";
        OtherMachineChangesTheRig(model.Settings.RigEditor);
        model.Settings.SaveCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        var card = window.GetVisualDescendants().OfType<ContentControl>().Single(c => c.Name == "RigSyncChoice");
        Assert.True(card.IsEffectivelyVisible);
        var texts = card.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Inlines?.Text ?? t.Text).ToList();
        Assert.Contains(texts, t => t?.Contains("This computer: your unsaved edits") == true);
        Assert.Contains(texts, t => t?.Contains("The repo: ") == true && t.Contains("Rig main: edited on ASTROPC"));
        Assert.Equal(2, card.GetVisualDescendants().OfType<Button>().Count());
        var shot = Save(window, "settings-rig-sync-choice");

        model.IsNightMode = true;
        NightModeTests.AssertOnlyRedAndBlack(Save(window, "night-settings-rig-sync-choice"));
        Assert.True(File.Exists(shot));
    }

    private static string Save(Views.MainWindow window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame was rendered");
        var folder = Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name + ".png");
        frame.Save(path);
        return path;
    }
}
