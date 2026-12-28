using Planner.App.Controls;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

/// <summary>The Season panel in the window (#111, ADR 0006).</summary>
public sealed class SeasonAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private void WriteProject(string name, string target)
    {
        Directory.CreateDirectory(Path.Combine(_data.Folder, "projects"));
        File.WriteAllText(Path.Combine(_data.Folder, "projects", name + ".json"),
            $$"""{ "schemaVersion": 1, "name": "{{name}}", "target": "{{target}}", "state": "active", "goals": [ { "filter": "L-Pro", "hours": 10 } ] }""");
    }

    private async Task<(Views.MainWindow Window, MainViewModel Model, ListBox Rail)> OpenAsync(bool pro = false, bool night = false)
    {
        _data.WriteCatalogue();
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
            IsProMode = pro,
            IsNightMode = night,
        };
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        await model.Season.Loading;
        Dispatcher.UIThread.RunJobs();
        return (window, model, window.FindControl<ListBox>("StageRail")!);
    }

    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    [AvaloniaFact]
    [Trait("Requirement", "PICK-009")]
    public async Task Each_project_card_carries_its_own_year_in_card_order_with_no_season_panel_above_the_cards()
    {
        WriteProject("m31", "NGC0224");
        WriteProject("m81", "NGC3031");
        var (window, model, rail) = await OpenAsync();

        rail.Select("Projects");
        Dispatcher.UIThread.RunJobs();

        // #259: the cards come first; the year that sat above them in its own order is on each card instead.
        Assert.Empty(Named<ScrollViewer>(window, "ProjectsPane").GetVisualDescendants().OfType<Expander>());
        var charts = window.GetVisualDescendants().OfType<Controls.SeasonChart>().Where(c => c.Name == "ProjectSeason" && c.IsEffectivelyVisible).ToList();
        Assert.Equal(model.ProjectRows.Count, charts.Count);
        Assert.Equal(model.ProjectRows.Select(r => r.Row.TargetId), model.ProjectRows.Select(r => r.Season!.TargetId));
        Assert.Equal(model.ProjectRows.Select(r => r.Season!.Cells), charts.Select(c => c.Cells));
        Assert.All(charts, c => Assert.Equal(model.Season.Screen!.MarkerAt, c.MarkerAt));
    }

    [AvaloniaFact]
    [Trait("Requirement", "PICK-009")]
    public async Task A_project_card_draws_a_bar_per_filter_and_the_week_as_night_cells()
    {
        WriteProject("m31", "NGC0224");
        var (window, model, rail) = await OpenAsync();
        rail.Select("Projects");
        Dispatcher.UIThread.RunJobs();

        var card = Assert.Single(model.ProjectRows);
        Assert.Equal(card.Row.Progress.Count, window.GetVisualDescendants().OfType<Controls.FillBar>().Count(b => b.IsEffectivelyVisible));
        var cells = window.GetVisualDescendants().OfType<Controls.NightCells>().Single(c => c.Name == "ProjectNights");
        Assert.Same(card.Row.Nights, cells.Nights);
        Assert.Equal(7, cells.Nights!.Count);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text?.StartsWith("Next good nights") == true);
    }

    [AvaloniaFact]
    [Trait("Requirement", "PICK-009")]
    public async Task The_detail_shows_the_year_of_a_project_or_a_favourite_and_nothing_for_another_target()
    {
        WriteProject("m31", "NGC0224");
        Planner.Data.FavouritesFile.Set(_data.Folder, "NGC3031", true);
        var (window, model, rail) = await OpenAsync(pro: true);
        rail.Select("Pick");
        Dispatcher.UIThread.RunJobs();
        var expander = Named<CollapsibleCard>(window, "SeasonExpander");

        model.SelectedPick = model.Picks!.Rows.Single(r => r.Id == "NGC0224");
        Dispatcher.UIThread.RunJobs();
        Assert.True(expander.IsEffectivelyVisible);
        Assert.Equal("Project", model.Season.SelectedLine!.Kind);

        model.SelectedPick = model.Picks.Rows.Single(r => r.Id == "NGC3031");
        Dispatcher.UIThread.RunJobs();
        Assert.True(expander.IsEffectivelyVisible);
        Assert.Equal("Favourite", model.Season.SelectedLine!.Kind);
        // #287: no sentence under the chart; the summary is the chart's name for a screen reader.
        Assert.Equal(model.Season.SelectedLine.Summary, AutomationProperties.GetName(Named<Control>(window, "SeasonSelectedChart")));
    }

    [AvaloniaFact]
    [Trait("Requirement", "PICK-009")]
    public async Task A_target_that_is_neither_a_project_nor_a_favourite_has_no_season()
    {
        WriteProject("m31", "NGC0224");
        var (window, model, rail) = await OpenAsync(pro: true);
        rail.Select("Pick");

        model.SelectedPick = model.Picks!.Rows.Single(r => r.Id == "NGC3031");
        Dispatcher.UIThread.RunJobs();

        Assert.Null(model.Season.SelectedLine);
        Assert.False(Named<CollapsibleCard>(window, "SeasonExpander").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    [Trait("Requirement", "PICK-009")]
    public async Task Choosing_another_night_of_the_same_year_only_moves_the_marker()
    {
        WriteProject("m31", "NGC0224");
        var (_, model, _) = await OpenAsync(pro: true);
        var before = model.Season.Screen!;

        model.SelectedDate = new DateTimeOffset(2026, 10, 25, 0, 0, 0, TimeSpan.Zero);
        await model.RefreshAsync();
        await model.Season.Loading;

        var after = model.Season.Screen!;
        Assert.Equal(before.MarkerAt + 4.0 / 365, after.MarkerAt, 9);
        Assert.Equal(before.Lines[0].Cells, after.Lines[0].Cells);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-004")]
    public async Task The_panel_draws_only_red_on_black_at_night()
    {
        WriteProject("m31", "NGC0224");
        WriteProject("m81", "NGC3031");
        var (window, _, rail) = await OpenAsync(pro: true, night: true);

        rail.Select("Projects");
        Dispatcher.UIThread.RunJobs();
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame was rendered");
        var path = Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots", "night-season.png");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        frame.Save(path);
        NightModeTests.AssertOnlyRedAndBlack(path);
    }

    [AvaloniaFact]
    [Trait("Requirement", "PICK-011")]
    public async Task The_detail_adds_the_best_nights_to_a_calendar_file_in_the_exports_folder_and_says_before_it_replaces_one()
    {
        WriteProject("m31", "NGC0224");
        var (window, model, rail) = await OpenAsync(pro: true);
        rail.Select("Pick");
        model.SelectedPick = model.Picks!.Rows.Single(r => r.Id == "NGC0224");
        Dispatcher.UIThread.RunJobs();

        var path = Path.Combine(_data.Folder, "exports", "2026-10-21-NGC0224-best-nights.ics");
        var button = Named<Button>(window, "SeasonCalendarButton");
        Assert.True(button.IsEffectivelyVisible && button.IsEnabled);
        Assert.Equal("Add best nights to calendar (.ics)", button.Content);
        Assert.Equal(Path.GetFullPath(path), model.Season.CalendarFilePath);
        Assert.Contains("geometry and Moon only, no weather", model.Season.CalendarNote);
        Assert.Contains($"Writes {Path.GetFullPath(path)}", model.Season.CalendarNote);

        model.Season.SaveCalendarCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        var ics = File.ReadAllText(path);
        Assert.StartsWith("BEGIN:VCALENDAR\r\n", ics);
        var events = ics.Split("BEGIN:VEVENT").Length - 1;
        Assert.InRange(events, 14, 28);                                       // 14 nights, one event per usable window
        Assert.Equal($"Wrote {Path.GetFullPath(path)}", model.Season.CalendarStatus);
        Assert.Equal("Add best nights to calendar and replace the file", button.Content);
        Assert.StartsWith($"Replaces {Path.GetFullPath(path)}, written ", model.Season.CalendarNote);
        Assert.True(Named<Button>(window, "SeasonCalendarFolderButton").IsEnabled);
    }

    [AvaloniaFact]
    [Trait("Requirement", "PICK-011")]
    public async Task The_best_nights_are_counted_from_the_chosen_night_to_the_end_of_its_year()
    {
        WriteProject("m31", "NGC0224");
        var (window, model, rail) = await OpenAsync(pro: true);
        model.SelectedDate = new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
        await model.RefreshAsync();
        await model.Season.Loading;
        rail.Select("Pick");
        model.SelectedPick = model.Picks!.Rows.Single(r => r.Id == "NGC0224");
        Dispatcher.UIThread.RunJobs();

        // On the last night of the year only that night is left.
        Assert.True(model.Season.CanSaveCalendar);
        Assert.StartsWith("1 best night from Thu 31 Dec 2026", model.Season.CalendarNote);
    }
}
