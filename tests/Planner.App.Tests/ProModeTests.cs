using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.Controls;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

public sealed class ProModeTests : IDisposable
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

    // ---- the setting and the panels --------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "UI-001")]
    public void Pro_is_on_for_a_first_run_and_the_choice_is_remembered_next_to_night_mode()
    {
        var first = Create();
        Assert.True(first.IsProMode);                    // no settings file yet: Pro starts on (issue 47)

        first.IsNightMode = true;
        first.IsProMode = false;

        var second = Create();
        Assert.False(second.IsProMode);                  // the owner's choice wins from then on
        Assert.True(second.IsNightMode);

        second.IsProMode = true;
        Assert.True(Create().IsProMode);
    }

    [Fact]
    [Trait("Requirement", "UI-001")]
    public void A_settings_file_without_a_pro_choice_or_one_that_cannot_be_read_still_starts_in_pro()
    {
        var path = Path.Combine(_data.Folder, AppSettings.FileName);

        File.WriteAllText(path, "{ \"nightMode\": true }");
        Assert.True(Create().IsProMode);

        File.WriteAllText(path, "{ not json");
        Assert.True(Create().IsProMode);
    }
    [Fact]
    [Trait("Requirement", "UI-002")]
    public void Each_panel_expands_and_collapses_on_its_own_and_pro_no_longer_reopens_them()
    {
        var vm = Create();
        vm.IsProMode = false;
        Assert.Equal(new[] { "Detail", "Timeline", "Pro detail" }, vm.Panels.Select(p => p.Title));
        Assert.True(vm.DetailPanel.IsExpanded);
        Assert.True(vm.TimelinePanel.IsExpanded);
        Assert.False(vm.ShowProPanel);

        vm.DetailPanel.IsExpanded = false;
        Assert.False(vm.DetailPanel.IsExpanded);
        Assert.True(vm.TimelinePanel.IsExpanded);

        vm.IsProMode = true;

        Assert.True(vm.ShowProPanel);
        Assert.False(vm.DetailPanel.IsExpanded);          // #380: the owner's choice stays; Pro only sets the first-start default
    }

    [Fact]
    [Trait("Requirement", "UI-001")]
    public async Task Pro_never_changes_what_is_recommended()
    {
        var vm = Create();
        await vm.RefreshAsync();
        var basic = vm.Picks!.Rows.Select(r => (r.Rank, r.Id, r.Score, r.Hours, r.Mode, string.Join("|", r.Detail))).ToList();
        var selected = vm.SelectedPick!.Id;

        vm.IsProMode = true;

        Assert.Equal(basic, vm.Picks!.Rows.Select(r => (r.Rank, r.Id, r.Score, r.Hours, r.Mode, string.Join("|", r.Detail))).ToList());
        Assert.Equal(selected, vm.SelectedPick!.Id);

        await vm.RefreshAsync();   // planned again with Pro on: same answer
        Assert.Equal(basic, vm.Picks!.Rows.Select(r => (r.Rank, r.Id, r.Score, r.Hours, r.Mode, string.Join("|", r.Detail))).ToList());
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task The_selected_pick_supplies_its_timeline_and_pro_lines()
    {
        var vm = Create();
        await vm.RefreshAsync();

        Assert.NotNull(vm.SelectedTimeline);
        Assert.Contains(vm.SelectedProDetail, l => l.StartsWith("Score inputs"));

        vm.SelectedPick = vm.Picks!.Rows[1];
        Assert.Same(vm.Picks.Rows[1].Timeline, vm.SelectedTimeline);
    }

    // ---- what is drawn ---------------------------------------------------------------------------------------------

    private static async Task<(Views.MainWindow Window, MainViewModel Model)> OpenPickAsync(MainViewModel model)
    {
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        window.FindControl<ListBox>("StageRail")!.Select("Pick");
        Dispatcher.UIThread.RunJobs();
        return (window, model);
    }

    private static T Named<T>(Views.MainWindow window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static IReadOnlyList<string> Texts(Views.MainWindow window) =>
        window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text))
            .Select(t => t.Text!).ToList();

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task Basic_shows_the_strip_with_its_words_and_no_chart()
    {
        var basic = Create();
        basic.IsProMode = false;
        var (window, model) = await OpenPickAsync(basic);

        Assert.True(Named<TimelineStrip>(window, "TimelineStrip").IsEffectivelyVisible);
        Assert.False(Named<AltitudeChart>(window, "AltitudeChart").IsEffectivelyVisible);
        // #261: no caption under the strip; the flip is named on the strip itself.
        Assert.DoesNotContain(Texts(window), t => t.StartsWith("Dark 19:47-05:47."));
        Assert.Contains(model.SelectedTimeline!.Marks, m => m.Text == "Flip 23:45");
        Assert.DoesNotContain(Texts(window), t => t.StartsWith("Score inputs"));
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task Pro_replaces_the_strip_with_the_chart_and_adds_the_score_inputs()
    {
        var start = Create();
        start.IsProMode = false;
        var (window, model) = await OpenPickAsync(start);

        window.FindControl<CheckBox>("ProChoice")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        Assert.True(model.IsProMode);
        Assert.True(Named<AltitudeChart>(window, "AltitudeChart").IsEffectivelyVisible);
        Assert.False(Named<TimelineStrip>(window, "TimelineStrip").IsEffectivelyVisible);   // Pro shows the chart instead of the strip
        Assert.Contains(Texts(window), t => t.StartsWith("Score inputs: hours 97%"));
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task Collapsing_a_panel_hides_its_content()
    {
        var basic = Create();
        basic.IsProMode = false;
        var (window, model) = await OpenPickAsync(basic);
        Assert.True(Named<TimelineStrip>(window, "TimelineStrip").IsEffectivelyVisible);

        model.TimelinePanel.IsExpanded = false;
        Dispatcher.UIThread.RunJobs();

        Assert.False(Named<TimelineStrip>(window, "TimelineStrip").IsEffectivelyVisible);
        Assert.True(Named<Grid>(window, "PickTargetSignal").IsEffectivelyVisible);   // the signal above the panels stays
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task The_chart_and_strip_draw_something_in_both_themes()
    {
        var model = Create();
        var (window, _) = await OpenPickAsync(model);
        model.IsProMode = true;
        Dispatcher.UIThread.RunJobs();

        var day = Frame(window, "pro-pick");
        model.IsNightMode = true;
        var night = Frame(window, "night-pro-pick");

        NightModeTests.AssertOnlyRedAndBlack(night);   // the chart and strip follow the theme too
        Assert.True(new FileInfo(day).Length > 3000);
        Assert.True(new FileInfo(night).Length > 3000);
        Assert.NotEqual(new FileInfo(day).Length, new FileInfo(night).Length);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task Pro_has_a_Moon_toggle_for_the_chart_and_a_skyline_panel_in_both_themes()
    {
        var model = Create();
        var (window, _) = await OpenPickAsync(model);
        model.IsProMode = true;
        Dispatcher.UIThread.RunJobs();

        var chart = Named<AltitudeChart>(window, "AltitudeChart");
        Assert.True(chart.ShowMoon);
        Named<CheckBox>(window, "MoonToggle").IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.False(model.ShowMoonOnChart);
        Assert.False(chart.ShowMoon);
        Assert.NotNull(chart.Timeline!.Chart.Transit);

        Assert.False(Named<SkylineChart>(window, "SkylineChart").IsEffectivelyVisible);   // the time chart is the first page
        model.ChartView = "Skyline";
        Dispatcher.UIThread.RunJobs();
        Assert.False(Named<AltitudeChart>(window, "AltitudeChart").IsEffectivelyVisible);
        var skyline = Named<SkylineChart>(window, "SkylineChart");
        Assert.True(skyline.IsEffectivelyVisible);
        Assert.NotNull(skyline.Timeline);

        // Bring the chart and the skyline into the frame before the capture.
        model.DetailPanel.IsExpanded = false;
        Dispatcher.UIThread.RunJobs();
        skyline.FindAncestorOfType<ScrollViewer>()!.ScrollToEnd();
        Dispatcher.UIThread.RunJobs();
        Frame(window, "pro-skyline");
        model.IsNightMode = true;
        NightModeTests.AssertOnlyRedAndBlack(Frame(window, "night-pro-skyline"));
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task Pro_lists_the_target_hour_by_hour_and_Basic_does_not()
    {
        var model = Create();
        model.IsProMode = false;
        var (window, _) = await OpenPickAsync(model);
        // #136: Basic shows nothing new (the Pro panel is hidden, so the table is not even built).
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<StackPanel>(), p => p.Name == "HourlyPanel" && p.IsEffectivelyVisible);

        model.IsProMode = true;
        model.ProPanel.IsExpanded = true;
        Dispatcher.UIThread.RunJobs();

        var panel = Named<StackPanel>(window, "HourlyPanel");
        Assert.True(panel.IsEffectivelyVisible);
        var rows = model.SelectedPick!.Hourly!.Rows;
        Assert.Equal(rows.Count, panel.GetVisualDescendants().OfType<SignalMark>().Count());
        Assert.Contains(Texts(window), t => t == rows[0].Time);

        // Bring the table into the frame before the capture.
        model.DetailPanel.IsExpanded = false;
        model.TimelinePanel.IsExpanded = false;
        Dispatcher.UIThread.RunJobs();
        panel.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        Frame(window, "pro-hourly");
        model.IsNightMode = true;
        NightModeTests.AssertOnlyRedAndBlack(Frame(window, "night-pro-hourly"));
    }

    private static string Frame(Views.MainWindow window, string name)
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
