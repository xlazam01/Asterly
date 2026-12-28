using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Data;
using Planner.Engine;

namespace Planner.App.Tests;

public sealed class ProjectManagementAppTests : IDisposable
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

    private static async Task<Views.MainWindow> OpenAsync(MainViewModel model, string stage)
    {
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        window.FindControl<ListBox>("StageRail")!.Select(stage);
        model.PickTab = "Project";                                   // the project forms are on the Project tab of Pick
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static string Save(Views.MainWindow window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);   // draw the frame now: a theme change is not on screen until it is rendered
        Dispatcher.UIThread.RunJobs();
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame was rendered");
        var folder = Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name + ".png");
        frame.Save(path);
        return path;
    }

    private static T Named<T>(Views.MainWindow window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static IReadOnlyList<string?> Texts(Views.MainWindow window) =>
        window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();

    private void WriteProject(string name, string target, string state)
    {
        Directory.CreateDirectory(Path.Combine(_data.Folder, "projects"));
        File.WriteAllText(Path.Combine(_data.Folder, "projects", name + ".json"),
            $$"""{ "schemaVersion": 1, "name": "{{name}}", "target": "{{target}}", "state": "{{state}}", "goals": [ { "filter": "L-Pro", "hours": 10 } ] }""");
    }

    [AvaloniaFact]
    [Trait("Requirement", "PICK-007")]
    public async Task Pick_lists_active_projects_first_under_a_header_and_marks_the_state_of_the_others()
    {
        // #249: an Active project with hours to do is lifted; a planned one ranks with the rest and keeps its tag.
        WriteProject("m31", "NGC0224", "planned");
        WriteProject("m81", "NGC3031", "active");
        var model = Create();
        var window = await OpenAsync(model, "Pick");

        Assert.Equal(new[] { "NGC3031", "NGC0224" }, model.Picks!.Rows.Select(r => r.Id));
        var texts = Texts(window);
        Assert.Contains("Projects", texts);
        Assert.DoesNotContain("Other targets", texts);                       // #396: both targets are projects now
        Assert.Contains("Planned", texts);                                   // as the Project tab writes it (#127)
        Save(window, "pick-groups");
    }

    [AvaloniaFact]
    [Trait("Requirement", "PICK-007")]
    public async Task Start_project_writes_a_new_file_and_moves_the_target_into_the_projects_group()
    {
        var model = Create();
        var window = await OpenAsync(model, "Pick");
        Assert.True(model.CanStartProject);
        Assert.True(Named<Border>(window, "StartProjectForm").IsEffectivelyVisible);
        Save(window, "pick-start-project");

        model.StartRows.Single(r => r.Filter == "L-Pro").Goal = 10;
        model.StartState = "Active";
        model.StartProjectCommand.Execute(null);
        await model.StartProjectCommand.WaitAsync();
        Dispatcher.UIThread.RunJobs();

        var project = ProjectFile.Load(_data.Folder, "ngc0224");
        Assert.Equal((ProjectState.Active, "L-Pro", 10.0), (project.State, project.Goals[0].Filter, project.Goals[0].Hours));
        Assert.StartsWith("Started the project for NGC0224 M31 Andromeda Galaxy.", model.StartStatus);   // #396: the target, not the file id
        Assert.False(model.CanStartProject);
        Assert.Equal("Projects", model.Picks!.Rows[0].GroupHeader);
        Assert.Equal("NGC0224", model.Picks.Rows[0].Id);
        Assert.False(Named<Border>(window, "StartProjectForm").IsEffectivelyVisible);
        Assert.Contains(Texts(window), t => t is not null && t.StartsWith("Started the project for NGC0224 M31 Andromeda Galaxy."));
    }

    [AvaloniaFact]
    [Trait("Requirement", "PICK-007")]
    public async Task The_start_form_has_one_goal_field_per_Rig_filter_and_no_syntax_to_learn()
    {
        var model = Create();
        var window = await OpenAsync(model, "Pick");

        Assert.Equal(new[] { "L-Pro" }, model.StartRows.Select(r => r.Filter));
        Assert.True(Named<ItemsControl>(window, "StartGoalRows").IsEffectivelyVisible);

        // No goal typed: the project starts without goals.
        model.StartProjectCommand.Execute(null);
        await model.StartProjectCommand.WaitAsync();
        Assert.Empty(ProjectFile.Load(_data.Folder, "ngc0224").Goals);
    }

    [AvaloniaFact]
    [Trait("Requirement", "FRAME-004")]
    public async Task Frame_saves_a_mosaic_framing_into_the_project_and_locks_the_panels()
    {
        WriteProject("ngc0224", "NGC0224", "active");
        var model = Create();
        var window = await OpenAsync(model, "Frame");

        Assert.True(model.CanSaveFraming);
        Assert.Equal("ngc0224", model.SelectedProjectName);
        Assert.False(Named<Button>(window, "SaveFramingButton").IsEffectivelyEnabled);   // #260: nothing changed yet

        model.SelectedFramingChoice = "Mosaic";
        Dispatcher.UIThread.RunJobs();
        Assert.True(Named<Button>(window, "SaveFramingButton").IsEffectivelyEnabled);
        model.SaveFramingCommand.Execute(null);
        await model.SaveFramingCommand.WaitAsync();
        Dispatcher.UIThread.RunJobs();

        var project = ProjectFile.Load(_data.Folder, "ngc0224");
        Assert.Equal(FramingMode.Mosaic, project.FramingMode);
        Assert.NotNull(project.FramingLock);
        Assert.Contains("Locked a ", model.FramingStatus);
        Assert.True(model.Picks!.Rows.Single(r => r.Id == "NGC0224").ProjectIsMosaic);
        Save(window, "frame-save-framing");
    }

    [AvaloniaFact]
    [Trait("Requirement", "FRAME-004")]
    public async Task Frame_without_a_project_says_to_start_one_and_cannot_save()
    {
        var model = Create();
        var window = await OpenAsync(model, "Frame");

        Assert.False(model.CanSaveFraming);
        // #261: no prompt line; without a project there is no framing card to save from.
        Assert.False(window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "FramingCard").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-004")]
    public async Task The_new_forms_draw_only_red_and_black_at_night()
    {
        WriteProject("ngc0224", "NGC0224", "active");
        var model = Create();
        var window = await OpenAsync(model, "Pick");
        model.IsNightMode = true;
        NightModeTests.AssertOnlyRedAndBlack(Save(window, "night-pick-groups"));

        window.FindControl<ListBox>("StageRail")!.Select("Frame");
        Dispatcher.UIThread.RunJobs();
        NightModeTests.AssertOnlyRedAndBlack(Save(window, "night-frame-save-framing"));
    }

    private void WriteProjectWithProgress(string name, string target, string state, string goals, string progress)
    {
        Directory.CreateDirectory(Path.Combine(_data.Folder, "projects"));
        File.WriteAllText(Path.Combine(_data.Folder, "projects", name + ".json"),
            $$"""{ "schemaVersion": 1, "name": "{{name}}", "target": "{{target}}", "state": "{{state}}", "goals": [ {{goals}} ], "progress": [ {{progress}} ] }""");
    }

    [AvaloniaFact]
    [Trait("Requirement", "PICK-007")]
    public async Task The_state_of_a_project_is_changed_from_the_screen_and_shown_on_its_tag()
    {
        WriteProject("ngc0224", "NGC0224", "active");
        var model = Create();
        var window = await OpenAsync(model, "Pick");
        Assert.Equal("Active", model.EditState);                       // prefilled from the project
        Assert.True(Named<Border>(window, "ProjectEditForm").IsEffectivelyVisible);
        Assert.False(Named<Border>(window, "StartProjectForm").IsEffectivelyVisible);

        // #383: the bar is always there; Save and Undo are live only when something changed.
        Assert.False(Named<Button>(window, "SaveProjectButton").IsEnabled);
        model.EditState = "Paused";
        Dispatcher.UIThread.RunJobs();
        // Nothing is written before Save; the card says what is unsaved.
        Assert.Equal(ProjectState.Active, ProjectFile.Load(_data.Folder, "ngc0224").State);
        Assert.True(Named<Button>(window, "SaveProjectButton").IsEnabled);
        Assert.Equal("Unsaved changes: state.", model.ProjectChangesText);

        model.SaveProjectCommand.Execute(null);
        await model.SaveProjectCommand.WaitAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(ProjectState.Paused, ProjectFile.Load(_data.Folder, "ngc0224").State);
        Assert.Equal("Saved the project for NGC0224 M31 Andromeda Galaxy (state).", model.ProjectStatus);
        Assert.Equal("paused", model.Picks!.Rows.Single(r => r.Id == "NGC0224").ProjectState);
        Assert.Contains("Saved the project for NGC0224 M31 Andromeda Galaxy (state).", Texts(window));
        Assert.False(model.ProjectHasChanges);
        Assert.True(Named<TextBlock>(window, "ProjectSavedLine").IsEffectivelyVisible);   // #383: "Saved ✓"
        Save(window, "pick-edit-project");
    }

    [AvaloniaFact]
    [Trait("Requirement", "PICK-007")]
    public async Task Hour_goals_are_edited_with_a_warning_for_a_filter_the_rig_lacks_and_never_drop_a_goal_with_progress()
    {
        WriteProjectWithProgress("ngc0224", "NGC0224", "active", """{ "filter": "L-Pro", "hours": 10 }, { "filter": "Ha", "hours": 4 }""", """{ "filter": "Ha", "hours": 2, "source": "manual" }""");
        var model = Create();
        await OpenAsync(model, "Pick");
        // The Rig's filter first, then the goal filter the Rig lacks; one number field each.
        Assert.Equal(new[] { ("L-Pro", 10m), ("Ha", 4m) }, model.ProjectFilters.Select(r => (r.Filter, r.Goal!.Value)));
        ProjectFilterRowViewModel Row(string filter) => model.ProjectFilters.Single(r => r.Filter == filter);

        Row("Ha").Goal = 0;                                             // drops Ha, which has 2 h of progress
        var before = File.ReadAllText(Path.Combine(_data.Folder, "projects", "ngc0224.json"));
        model.SaveProjectCommand.Execute(null);
        await model.SaveProjectCommand.WaitAsync();
        Assert.StartsWith("Nothing was saved:", model.ProjectStatus);
        Assert.Contains("progress for 'Ha'", model.ProjectStatus);
        Assert.Equal(before, File.ReadAllText(Path.Combine(_data.Folder, "projects", "ngc0224.json")));
        Assert.True(model.ProjectHasChanges);                           // the change stays on the card to fix or revert

        Row("Ha").Goal = 4;
        Row("L-Pro").Goal = 12;
        model.SaveProjectCommand.Execute(null);
        await model.SaveProjectCommand.WaitAsync();
        Assert.StartsWith("Saved the project for NGC0224 M31 Andromeda Galaxy (goals).", model.ProjectStatus);
        Assert.Contains("Warning: Filter 'Ha' is not a filter of rig main (L-Pro).", model.ProjectStatus);
        Assert.Equal(new[] { ("L-Pro", 12.0), ("Ha", 4.0) }, ProjectFile.Load(_data.Folder, "ngc0224").Goals.Select(g => (g.Filter, g.Hours)));

        // Revert puts the card back to the project.
        Row("L-Pro").Goal = 20;
        model.EditState = "Paused";
        Assert.Equal("Unsaved changes: state, goals.", model.ProjectChangesText);
        model.RevertProjectCommand.Execute(null);
        Assert.False(model.ProjectHasChanges);
        Assert.Equal(12m, Row("L-Pro").Goal);
        Assert.Equal("Active", model.EditState);
    }

    [AvaloniaFact]
    [Trait("Requirement", "PICK-007")]
    public async Task Archive_hides_the_project_keeps_the_file_and_lets_the_target_start_a_new_one()
    {
        WriteProject("ngc0224", "NGC0224", "active");
        var model = Create();
        var window = await OpenAsync(model, "Pick");

        model.ArchiveCommand.Execute(null);
        await model.ArchiveCommand.WaitAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.True(File.Exists(Path.Combine(_data.Folder, "projects", "ngc0224.json")));
        Assert.Equal(ProjectState.Archived, ProjectFile.Load(_data.Folder, "ngc0224").State);
        Assert.True(model.CanStartProject);
        Assert.All(model.Picks!.Rows, r => Assert.Null(r.GroupHeader));
        Assert.Equal("Archived the project for NGC0224 M31 Andromeda Galaxy; its file stays in the projects folder.", model.ProjectStatus);
        Assert.True(model.CanUndoArchive);                                                  // #392

        // The default name is taken by the archived file, so a name is given for the new project.
        model.StartName = "ngc0224-ha";
        model.StartProjectCommand.Execute(null);
        await model.StartProjectCommand.WaitAsync();
        Assert.StartsWith("Started the project for NGC0224 M31 Andromeda Galaxy.", model.StartStatus);
        Assert.True(File.Exists(Path.Combine(_data.Folder, "projects", "ngc0224-ha.json")));
    }

    [AvaloniaFact]
    [Trait("Requirement", "PICK-007")]
    public async Task When_every_goal_hour_is_reached_the_screen_suggests_complete_without_setting_it()
    {
        WriteProjectWithProgress("ngc0224", "NGC0224", "active", """{ "filter": "L-Pro", "hours": 6 }""", """{ "filter": "L-Pro", "hours": 6, "source": "manual" }""");
        var model = Create();
        var window = await OpenAsync(model, "Pick");

        Assert.True(model.ProjectCompleteHint);
        Assert.True(Named<TextBlock>(window, "CompleteHint").IsEffectivelyVisible);
        Assert.Equal(ProjectState.Active, ProjectFile.Load(_data.Folder, "ngc0224").State);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-004")]
    public async Task The_project_editing_panel_draws_only_red_and_black_at_night()
    {
        WriteProject("ngc0224", "NGC0224", "active");
        var model = Create();
        var window = await OpenAsync(model, "Pick");
        model.IsNightMode = true;

        NightModeTests.AssertOnlyRedAndBlack(Save(window, "night-pick-edit-project"));
    }
    [AvaloniaFact]
    [Trait("Requirement", "SCORE-007")]
    public async Task A_favourite_is_starred_from_Pick_marked_in_the_list_and_raises_the_score()
    {
        var model = Create();
        var window = await OpenAsync(model, "Pick");
        var before = double.Parse(model.SelectedPick!.Score, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal("☆ Add to favourites", model.FavouriteButtonText);

        model.ToggleFavouriteCommand.Execute(null);
        await model.ToggleFavouriteCommand.WaitAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new[] { "NGC0224" }, FavouritesFile.Load(_data.Folder));
        Assert.True(model.SelectedIsFavourite);
        Assert.Equal("★ Remove from favourites", model.FavouriteButtonText);
        Assert.Equal(before + 6.0, double.Parse(model.Picks!.Rows.Single(r => r.Id == "NGC0224").Score, System.Globalization.CultureInfo.InvariantCulture), 1);
        Assert.Contains("★", Texts(window));
        Save(window, "pick-favourite");

        model.ToggleFavouriteCommand.Execute(null);
        await model.ToggleFavouriteCommand.WaitAsync();
        Assert.Empty(FavouritesFile.Load(_data.Folder));
    }
    [AvaloniaFact]
    [Trait("Requirement", "PICK-010")]
    public async Task The_mode_filter_hides_rows_never_changes_the_current_target_and_is_remembered()
    {
        _data.AddNarrowbandFilter();
        WriteProject("ngc3031", "NGC3031", "planned");                 // M81 stays broadband
        Directory.CreateDirectory(Path.Combine(_data.Folder, "projects"));
        File.WriteAllText(Path.Combine(_data.Folder, "projects", "m31.json"), """
            { "schemaVersion": 1, "name": "m31", "target": "NGC0224", "state": "planned", "mode": "narrowband" }
            """);
        var model = Create();
        var window = await OpenAsync(model, "Pick");
        Assert.Equal(2, model.Picks!.Rows.Count);
        Assert.Equal(new[] { "All", "Narrowband", "Broadband", "Both modes" }, model.ModeFilterChoices);
        model.SelectedPick = model.Picks.Rows.Single(r => r.Id == "NGC3031");

        model.SelectedModeFilter = "Narrowband";                        // only M31 (NB) stays
        Dispatcher.UIThread.RunJobs();

        // #124: a filter never changes the current target. #255: M81 is hidden by the filter, so it is pinned at the top and selected,
        // and list and detail agree.
        Assert.Equal(new[] { "NGC3031", "NGC0224" }, model.Picks!.Rows.Select(r => r.Id));
        Assert.True(model.Picks.Rows[0].IsPinned);
        Assert.Equal("NGC3031", model.SelectedPick!.Id);
        Assert.Same(model.Picks.Rows[0], model.ListSelection);
        Assert.Equal("NGC3031 M81 Bode's Galaxy", model.CurrentTargetText);
        Assert.Equal(2, model.BestPicks.Count);                         // Today still sees both targets
        Assert.Contains(Texts(window), t => t == "Narrowband");
        Assert.Contains(Texts(window), t => t == "Current target, hidden by the filter");

        model.ListSelection = model.Picks.Rows[1];                      // choosing a row makes it the target; the pin goes
        Assert.Equal("NGC0224", model.SelectedPick!.Id);
        Assert.Equal(new[] { "NGC0224" }, model.Picks!.Rows.Select(r => r.Id));

        model.SelectedModeFilter = "Both modes";
        Assert.Equal(new[] { "NGC0224" }, model.Picks!.Rows.Select(r => r.Id));   // only the pinned current target
        Assert.Equal("No targets using both modes on this night.", model.Picks.Empty);
        Assert.Equal("NGC0224", model.SelectedPick!.Id);

        Assert.Equal("both", AppSettings.Load(_data.Folder).ModeFilter);
        Assert.Equal("Both modes", Create().SelectedModeFilter);       // a new session starts with the remembered choice
    }

    [AvaloniaFact]
    [Trait("Requirement", "PICK-010")]
    public async Task Opening_a_hidden_target_from_Today_switches_the_filter_back_to_all()
    {
        var model = Create();
        await OpenAsync(model, "Pick");
        model.SelectedModeFilter = "Narrowband";                        // both test targets are broadband: only the pinned current target
        Assert.All(model.Picks!.Rows, r => Assert.True(r.IsPinned));
        Assert.NotNull(model.Picks.Empty);

        model.BestPicks[0].OpenCommand.Execute(null);

        Assert.Equal("All", model.SelectedModeFilter);
        Assert.NotNull(model.SelectedPick);
        Assert.Contains(model.Picks.Rows, r => r.Id == model.SelectedPick!.Id);
        Assert.True(model.IsPickStage);
    }}
