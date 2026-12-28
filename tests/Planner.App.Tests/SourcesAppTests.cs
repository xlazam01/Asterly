using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Engine;

namespace Planner.App.Tests;

public sealed class SourcesAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private const string AndromedaProject = """
        { "schemaVersion": 1, "name": "andromeda", "target": "NGC0224", "state": "active",
          "goals": [ { "filter": "L-Pro", "hours": 10 } ],
          "progress": [ { "filter": "L-Pro", "hours": 4, "source": "manual" } ] }
        """;

    private MainViewModel Create()
    {
        Directory.CreateDirectory(Path.Combine(_data.Folder, "projects"));
        File.WriteAllText(Path.Combine(_data.Folder, "projects", "andromeda.json"), AndromedaProject);
        _data.WriteCatalogue();
        return new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
        };
    }

    private string Value(MainViewModel vm, string label) => vm.Conditions!.Lines.Single(l => l.Label == label).Value;

    private static async Task Run(AsyncRelayCommand command)
    {
        command.Execute(null);
        await command.WaitAsync();
    }

    // ---- sky darkness ----------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "DATA-003")]
    public async Task Setting_the_sky_darkness_shows_it_as_manual_and_leaves_the_sites_own_file_alone()
    {
        var vm = Create();
        await vm.RefreshAsync();
        Assert.Equal("not set", Value(vm, "Sky darkness"));
        var siteFile = Path.Combine(_data.Folder, "sites", "home.json");
        var before = File.ReadAllText(siteFile);

        vm.EditKind = vm.SkyDarknessChoices.Single(k => k.Kind == SkyDarknessKind.ManualBortle);
        vm.EditValue = 6;
        await Run(vm.SetSkyDarknessCommand);

        Assert.Equal("Bortle 6 (manual); the file has none", Value(vm, "Sky darkness"));
        Assert.True(vm.Conditions!.SkyDarknessIsManual);
        Assert.Equal(before, File.ReadAllText(siteFile));

        await vm.RefreshAsync();   // a refresh never drops it
        Assert.Equal("Bortle 6 (manual); the file has none", Value(vm, "Sky darkness"));

        await Run(vm.ResetSkyDarknessCommand);
        Assert.Equal("not set", Value(vm, "Sky darkness"));
        Assert.False(vm.Conditions!.SkyDarknessIsManual);
    }

    [Fact]
    [Trait("Requirement", "DATA-003")]
    public async Task A_value_that_cannot_be_used_is_refused_with_a_message_and_nothing_changes()
    {
        var vm = Create();
        await vm.RefreshAsync();

        vm.EditKind = vm.SkyDarknessChoices.Single(k => k.Kind == SkyDarknessKind.ManualBortle);
        vm.EditValue = 12;
        await Run(vm.SetSkyDarknessCommand);

        Assert.Contains("sky darkness", vm.ErrorMessage);
        Assert.Equal("not set", Value(vm, "Sky darkness"));
        Assert.False(Directory.Exists(Path.Combine(_data.Folder, "overrides")));
    }

    [Fact]
    [Trait("Requirement", "DATA-003")]
    public async Task An_empty_value_asks_for_a_number()
    {
        var vm = Create();
        await vm.RefreshAsync();

        vm.EditValue = null;
        await Run(vm.SetSkyDarknessCommand);

        Assert.Equal("Sky darkness: enter a number first.", vm.ErrorMessage);
    }

    // ---- progress hours --------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "DATA-003")]
    public async Task Setting_progress_keeps_the_selected_pick_and_reset_restores_the_files_hours()
    {
        var vm = Create();
        var projectFileBefore = File.ReadAllText(Path.Combine(_data.Folder, "projects", "andromeda.json"));
        await vm.RefreshAsync();
        vm.SelectedPick = vm.Picks!.Rows.Single(r => r.Id == "NGC0224");
        var row = Assert.Single(vm.ProjectFilters);
        Assert.Equal("4 h of 10 h (manual)", row.ProgressText);
        Assert.False(row.IsOverridden);

        row.Progress = 10;
        await Run(vm.SaveProjectCommand);

        Assert.Equal("NGC0224", vm.SelectedPick!.Id);
        Assert.StartsWith("10 h of 10 h (manual)", vm.ProjectFilters[0].ProgressText);   // the Project tab is the progress's one home (#261)
        Assert.True(vm.ProjectFilters[0].IsOverridden);
        Assert.Equal("Saved the project for NGC0224 M31 Andromeda Galaxy (progress).", vm.ProjectStatus);

        await Run(vm.ProjectFilters[0].ResetCommand);

        Assert.Equal("NGC0224", vm.SelectedPick!.Id);
        Assert.StartsWith("4 h of 10 h (manual)", vm.ProjectFilters[0].ProgressText);
        Assert.Equal(projectFileBefore, File.ReadAllText(Path.Combine(_data.Folder, "projects", "andromeda.json")));   // never rewritten
    }

    [Fact]
    [Trait("Requirement", "UI-005")]
    public async Task A_pick_without_a_project_has_no_progress_to_edit()
    {
        var vm = Create();
        await vm.RefreshAsync();

        vm.SelectedPick = vm.Picks!.Rows.Single(r => r.Id == "NGC3031");

        Assert.Empty(vm.ProjectFilters);
        Assert.Null(vm.ProjectName);
    }

    // ---- what is drawn ---------------------------------------------------------------------------------------------

    private static async Task<(Views.MainWindow Window, MainViewModel Model, ListBox Rail)> OpenAsync(MainViewModel model)
    {
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        return (window, model, window.FindControl<ListBox>("StageRail")!);
    }

    private static T Named<T>(Views.MainWindow window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static IReadOnlyList<string> Texts(Window window) =>
        window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text))
            .Select(t => t.Text!).ToList();

    [AvaloniaFact]
    [Trait("Requirement", "UI-005")]
    public async Task The_Locations_tab_of_Settings_shows_the_sky_darkness_source_and_its_editor_and_Today_has_neither()
    {
        var (window, model, _) = await OpenAsync(Create());

        // #107: Today keeps no editor and no list of facts at its foot; the Location's sky darkness is edited in Settings.
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Control>(), c => c.Name == "SkyDarknessEditor" && c.IsEffectivelyVisible);
        Assert.DoesNotContain("Dusk", Texts(window));

        model.OpenSettingsCommand.Execute(null);
        model.Settings.SelectedTab = "Sites";
        Dispatcher.UIThread.RunJobs();

        Assert.True(Named<StackPanel>(window, "SkyDarknessEditor").IsEffectivelyVisible);
        Assert.Contains("not set", Texts(window));
        Assert.False(Named<Button>(window, "SkyResetButton").IsEffectivelyEnabled);

        // #129: the value waits for the page's Save bar, like every other change in Settings.
        model.EditValue = 5;
        Assert.Contains("Sites", model.Settings.ChangedTabs);
        Assert.True(Named<Border>(window, "SettingsSaveBar").IsEffectivelyVisible);
        model.Settings.SaveCommand.Execute(null);
        await model.SetSkyDarknessCommand.WaitAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.Contains("Bortle 5 (manual); the file has none", Texts(window));
        Assert.True(Named<Button>(window, "SkyResetButton").IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-005")]
    public async Task A_change_in_Settings_moves_nothing_under_the_pointer()
    {
        var (window, model, _) = await OpenAsync(Create());
        model.OpenSettingsCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var tabs = Named<ListBox>(window, "SettingsTabs");
        double Top() => Avalonia.VisualExtensions.TranslatePoint(tabs, default, window)!.Value.Y;

        // #188: the Save bar keeps its place while nothing is unsaved, so a change does not push the page down.
        var before = Top();
        Assert.False(Named<Button>(window, "SettingsSaveButton").IsEffectivelyEnabled);
        model.Settings.WeatherOnStart = !model.Settings.WeatherOnStart;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(before, Top());
        Assert.True(Named<Button>(window, "SettingsSaveButton").IsEffectivelyEnabled);
        Assert.Contains(Texts(window), t => t.StartsWith("Unsaved changes on Basic"));
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-005")]
    public async Task The_Cards_tab_opens_at_its_top()
    {
        var (window, model, _) = await OpenAsync(Create());
        model.OpenSettingsCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var page = Named<Button>(window, "SettingsBackButton").FindAncestorOfType<ScrollViewer>()!;

        // #441: each card's level list brought its selected level into view as it was built, so the page ended at the last card.
        model.Settings.SelectedTab = "Cards";
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();

        Assert.True(page.Extent.Height > page.Viewport.Height, "the Cards tab is taller than the page");
        Assert.Equal(0, page.Offset.Y);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-005")]
    public async Task The_pick_detail_offers_progress_editing_for_a_project_only()
    {
        var (window, model, rail) = await OpenAsync(Create());
        rail.Select("Pick");
        Dispatcher.UIThread.RunJobs();

        Assert.DoesNotContain(Texts(window), t => t.StartsWith("Progress L-Pro"));                  // #261: the Project tab says the progress
        Assert.DoesNotContain(Texts(window), t => t == "Done, hours");                              // and the editors are on the Project tab
        model.PickTab = "Project";
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(Texts(window), t => t == "Done, hours");
        // One row per filter with its goal and progress fields, and no per-field Set button (#84).
        var rows = Named<ItemsControl>(window, "ProjectFilterRows");
        Assert.Equal(2, rows.GetVisualDescendants().OfType<NumericUpDown>().Count());
        Assert.DoesNotContain(rows.GetVisualDescendants().OfType<Button>(), b => b.Content as string == "Set");

        model.SelectedPick = model.Picks!.Rows.Single(r => r.Id == "NGC3031");
        Dispatcher.UIThread.RunJobs();

        Assert.DoesNotContain(Texts(window), t => t == "Done, hours");
    }
}
