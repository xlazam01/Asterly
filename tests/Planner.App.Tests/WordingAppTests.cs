using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

/// <summary>Dates and night wording across the window (#88).</summary>
public sealed class WordingAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private async Task<(Views.MainWindow Window, MainViewModel Model)> OpenAsync()
    {
        _data.WriteCatalogue();
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
        };
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        return (window, model);
    }

    private static IReadOnlyList<string> Texts(Control root) =>
        root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).Select(t => t.Text!).ToList();

    [AvaloniaFact]
    [Trait("Requirement", "UI-006")]
    public async Task The_date_picker_writes_the_month_in_English()
    {
        var (window, _) = await OpenAsync();

        var picker = window.GetVisualDescendants().OfType<DatePicker>().Single(d => d.Name == "DateChoice");
        Assert.Contains("October", Texts(picker));
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-006")]
    public async Task A_night_is_written_one_way_in_the_title_Preflight_and_the_detail()
    {
        var (window, model) = await OpenAsync();

        Assert.Equal("Today · Wed 21 Oct 2026", model.HeaderTitle);
        Assert.StartsWith("Preflight for NGC0224 (M31 Andromeda Galaxy) on the night of Wed 21 Oct 2026 at home", model.SelectedPreflight!.Heading);
        Assert.Contains("Meridian: crosses at 23:45", model.SelectedFrameDetail);       // the meridian is the Timeline's and Frame's (#130)
        Assert.DoesNotContain(Texts(window), t => System.Text.RegularExpressions.Regex.IsMatch(t, @"\b2026-\d\d-\d\d\b"));
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-006")]
    public async Task The_current_target_stays_chosen_on_a_night_it_is_not_usable_and_says_so()
    {
        // #189: the target is the owner's choice, not a row of one night's list; another night never drops it.
        var (_, model) = await OpenAsync();
        var on21 = await new PlanService().RunAsync(new PlanRequest(_data.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), "main", _data.Catalogue));
        var unusable = on21.Plan.Picks.First(p => p.UsableHours == 0).Target.Id;

        // Chosen on the 22nd, where it is usable, then back to the 21st, where it is not.
        model.SelectedDate = new DateTimeOffset(2026, 10, 22, 0, 0, 0, TimeSpan.Zero);
        await model.RefreshAsync();
        model.SelectedPick = model.Picks!.Rows.Single(r => r.Id == unusable);
        model.SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero);
        await model.RefreshAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(unusable, model.SelectedPick?.Id);
        Assert.True(model.HasCurrentTarget);
        Assert.EndsWith("not usable", model.CurrentTargetText);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-006")]
    public async Task Another_night_is_named_by_its_date_not_called_tonight()
    {
        var (window, model) = await OpenAsync();
        Assert.Equal(("Tonight's favourability", "Best for tonight"), (model.FavourabilityTitle, model.BestTitle));

        model.SelectedDate = new DateTimeOffset(2026, 10, 25, 0, 0, 0, TimeSpan.Zero);
        await model.RefreshAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Today · Sun 25 Oct 2026", model.HeaderTitle);               // #387: one form on every night

        Assert.Equal(("Favourability, Sun 25 Oct", "Best for Sun 25 Oct"), (model.FavourabilityTitle, model.BestTitle));
        var texts = Texts(window);
        // The favourability is the chips in the top bar since 2026-11-29; its title is their name for a screen reader.
        Assert.Equal("Favourability, Sun 25 Oct", Avalonia.Automation.AutomationProperties.GetName(window.FindControl<ItemsControl>("TitleSignals")!));
        Assert.Contains("Best for Sun 25 Oct", texts);
        Assert.DoesNotContain(texts, t => t.Contains("tonight", StringComparison.OrdinalIgnoreCase) && t != "Tonight");   // the button that goes back to tonight stays
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-004")]
    public async Task The_week_strip_shows_each_date_whole()
    {
        var (window, _) = await OpenAsync();

        var dates = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("weekDate")).ToList();
        Assert.Equal(7, dates.Count);
        Assert.All(dates, d => Assert.True(d.TextLayout.WidthIncludingTrailingWhitespace <= d.Bounds.Width + 0.5, $"'{d.Text}' is cut"));
    }

    [AvaloniaFact]
    [Trait("Requirement", "DATA-003")]
    public async Task The_detail_and_the_Project_tab_name_the_progress_source_in_the_same_words()
    {
        Directory.CreateDirectory(Path.Combine(_data.Folder, "projects"));
        File.WriteAllText(Path.Combine(_data.Folder, "projects", "m31.json"),
            """{ "schemaVersion": 1, "name": "m31", "target": "NGC0224", "state": "active", "goals": [ { "filter": "L-Pro", "hours": 4 } ] }""");
        var (window, model) = await OpenAsync();
        window.FindControl<ListBox>("StageRail")!.Select("Pick");
        model.SelectedPick = model.Picks!.Rows.Single(r => r.Id == "NGC0224");
        model.PickTab = "Project";
        Dispatcher.UIThread.RunJobs();

        // #89: the detail said "(files)" while the Project tab said progress is set by hand; both now name files and manual.
        // #261: the detail no longer repeats the progress; the Project tab is its one home.
        Assert.DoesNotContain(model.SelectedPickDetail, l => l.StartsWith("Progress "));
        // #261: the Project tab's source line was a caption; each filter row names its own source.
        Assert.Contains(model.ProjectFilters, r => r.ProgressText!.EndsWith("(files)"));
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-006")]
    public async Task Charts_carry_no_legend_line_and_name_their_own_lines()
    {
        var (window, model) = await OpenAsync();
        model.IsProMode = true;
        var rail = window.FindControl<ListBox>("StageRail")!;

        // The keogram has no caption and no tooltip (owner, 2026-10-31): its ring names stand in the dial's gap.
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Name == "KeogramCaption");
        Assert.Null(ToolTip.GetTip(window.GetVisualDescendants().OfType<Viewbox>().Single(v => v.Name == "KeogramBox")));
        // #261: no legend under the Pick charts either; the target, the Moon, the limit and the flip are named on their lines.
        rail.Select("Pick");
        model.ChartView = model.ChartViews.Single(v => v.Contains("Skyline"));
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Name is "AltitudeLegend" or "SkylineLegend");
        Assert.Equal(model.SelectedPick!.Id, model.SelectedTimeline!.Chart.TargetLabel);
    }

    [AvaloniaFact]
    [Trait("Requirement", "PICK-010")]
    public async Task The_mode_badge_shows_NB_plus_BB_whole()
    {
        Directory.CreateDirectory(Path.Combine(_data.Folder, "projects"));
        File.WriteAllText(Path.Combine(_data.Folder, "projects", "m31.json"),
            """{ "schemaVersion": 1, "name": "m31", "target": "NGC0224", "state": "planned", "mode": "both" }""");
        var (window, _) = await OpenAsync();
        window.FindControl<ListBox>("StageRail")!.Select("Pick");
        Dispatcher.UIThread.RunJobs();

        // #91: the badge read "NB+E".
        var badge = window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "NB+BB" && t.IsEffectivelyVisible);
        Assert.True(badge.TextLayout.WidthIncludingTrailingWhitespace <= badge.Bounds.Width + 0.5, $"the badge is cut at {badge.Bounds.Width}");
    }
}