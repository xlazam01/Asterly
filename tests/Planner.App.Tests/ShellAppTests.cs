using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Engine;
using Planner.Weather;

namespace Planner.App.Tests;

public sealed class ShellAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private sealed class Fixed(WeatherResult result) : IWeatherSource
    {
        public Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    private MainViewModel Create(WeatherResult? weather = null, string? template = null)
    {
        _data.WriteCatalogue();
        return new MainViewModel(new PlanService(weather is null ? null : new Fixed(weather)), _data.Folder, _data.Catalogue, () => TestData.Now, template)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
            UseWeather = weather is not null,
        };
    }

    private static async Task<Views.MainWindow> OpenAsync(MainViewModel model, string stage = "Conditions")
    {
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        window.FindControl<ListBox>("StageRail")!.Select(stage);
        Dispatcher.UIThread.RunJobs();
        return window;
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

    /// <summary>#485: a three-day-old forecast on Today, Weather and Pick. The screenshots are for a look by eye.</summary>
    [AvaloniaFact]
    public async Task An_old_forecast_is_named_on_every_page_and_rates_nothing()
    {
        var hours = Enumerable.Range(0, 8 * 24).Select(h => new HourlyConditions(new DateTime(2026, 10, 18, 13, 0, 0, DateTimeKind.Utc).AddHours(h), 5, 5, 60, 2)).ToList();
        var old = new WeatherResult(new ConditionsSnapshot(hours, new DateTime(2026, 10, 18, 13, 0, 0, DateTimeKind.Utc)), null, MetNorwayClient.Attribution, false);
        var model = Create(old);
        var window = await OpenAsync(model);
        window.Width = 1500;
        window.Height = 1000;

        Assert.Equal("Old forecast", model.NightKeogram!.Summary!.Word);
        Assert.EndsWith("updated Sun 18 Oct 15:00, checked 16:00; too old to rate a night", model.WeatherStatus);
        Assert.All(model.WeekNights, n => Assert.DoesNotContain("Go", n.RatingText));
        Save(window, "old-forecast-today");

        window.FindControl<ListBox>("StageRail")!.Select("Weather");
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t is { Name: "WeatherOldForecast", IsEffectivelyVisible: true } && t.Text!.Contains("Sun 18 Oct 15:00"));
        Save(window, "old-forecast-weather");

        window.FindControl<ListBox>("StageRail")!.Select("Pick");
        Dispatcher.UIThread.RunJobs();
        Assert.Null(model.PickWeather!.Value);
        Save(window, "old-forecast-pick");
        window.Close();
    }

    /// <summary>A forecast that arrives only when the test releases it, so the test can look at the window while it waits.</summary>
    private sealed class Held : IWeatherSource
    {
        public TaskCompletionSource<WeatherResult> Answer { get; } = new();

        public int Calls { get; private set; }

        public Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Answer.Task;
        }
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-003")]
    public async Task Ticking_the_forecast_plans_by_itself_and_the_window_shows_it_is_planning()
    {
        _data.WriteCatalogue();
        var weather = new Held();
        var model = new MainViewModel(new PlanService(weather), _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
        };
        var window = await OpenAsync(model);
        var bar = window.GetVisualDescendants().OfType<ProgressBar>().Single(p => p.Name == "PlanningBar");
        var stage = window.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "StageArea");
        Assert.Equal(0, weather.Calls);
        Assert.False(bar.IsVisible);

        model.UseWeather = true;                                    // no Refresh: the tick itself plans
        for (var i = 0; i < 200 && weather.Calls == 0; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }

        Assert.Equal(1, weather.Calls);
        Assert.True(model.IsBusy);
        Assert.True(bar.IsEffectivelyVisible);
        Assert.True(stage.Opacity < 1);                             // the old figures are dimmed while the new plan is made

        weather.Answer.SetResult(new WeatherResult(null, "unused", MetNorwayClient.Attribution, false));
        await model.RefreshCommand.WaitAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.False(model.IsBusy);
        Assert.False(bar.IsVisible);
        Assert.Equal(1, stage.Opacity);
        Assert.Contains("MET Norway", model.Conditions!.Attribution);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-003")]
    public async Task Every_list_item_and_button_has_a_name_a_screen_reader_can_read()
    {
        var model = Create();
        var window = await OpenAsync(model);

        // #92: what a screen reader announces is the automation peer's name; a type name or a record dump is noise.
        static bool Unreadable(string? name) =>
            string.IsNullOrWhiteSpace(name) || name.StartsWith("Avalonia.") || name.StartsWith("Planner.") || System.Text.RegularExpressions.Regex.IsMatch(name, @"^\w+ \{ ");
        List<string> Problems() => window.GetVisualDescendants().OfType<Control>()
            .Where(c => c is ListBoxItem or Button && c.IsEffectivelyVisible)
            .Select(c => (Control: c, Name: Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(c).GetName()))
            .Where(p => Unreadable(p.Name))
            .Select(p => $"{p.Control.GetType().Name} '{p.Name?[..Math.Min(40, p.Name.Length)]}' in {p.Control.GetVisualAncestors().OfType<Control>().FirstOrDefault(a => !string.IsNullOrEmpty(a.Name))?.Name}")
            .ToList();

        var today = Problems();
        model.SelectedStage = model.Stages.Single(s => s.Name == "Pick");
        Dispatcher.UIThread.RunJobs();
        var pick = Problems();

        Assert.True(today.Count == 0 && pick.Count == 0, "Today: " + string.Join("; ", today.Distinct()) + "\nPick: " + string.Join("; ", pick.Distinct()));
    }

    [AvaloniaFact]
    [Trait("Requirement", "PREF-001")]
    public async Task Preflight_rows_that_do_not_pass_show_their_fix_and_the_button_takes_the_owner_there()
    {
        var model = Create(template: Path.Combine(_data.Folder, "gone.json"));
        var window = await OpenAsync(model);
        model.SelectedStage = model.Stages.Single(s => s.Name == "Preflight");
        Dispatcher.UIThread.RunJobs();

        var fixes = window.GetVisualDescendants().OfType<Button>()
            .Where(b => b.Classes.Contains("preflightFix") && b.IsEffectivelyVisible).ToList();
        Assert.Contains(fixes, b => (string?)b.Content == "Choose template…");      // #86: the template is not there
        var nina = fixes.Single(b => (string?)b.Content == "Connect the station");    // #125, #340: no station connected, so the way is to connect one

        nina.Command!.Execute(nina.CommandParameter);
        Dispatcher.UIThread.RunJobs();

        Assert.True(model.IsSettingsOpen);
        Assert.Equal("Stations", model.Settings.SelectedTab);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-003")]
    public async Task The_selected_stage_has_a_mark_and_a_bold_label_that_hover_does_not_have()
    {
        var model = Create();
        var window = await OpenAsync(model, stage: "Pick");                      // Pick

        var items = window.GetVisualDescendants().OfType<ListBoxItem>()
            .Where(i => i.DataContext is StageViewModel && i.IsEffectivelyVisible).ToList();
        foreach (var item in items)
        {
            var mark = item.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "StageMark");
            var label = item.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "StageLabel");
            Assert.Equal(item.IsSelected, mark.IsEffectivelyVisible);       // #106: the mark follows the stage, not the pointer
            Assert.Equal(item.IsSelected, label.FontWeight >= Avalonia.Media.FontWeight.SemiBold);
        }
        Assert.Single(items, i => i.IsSelected);
    }

    private static IReadOnlyList<string?> Texts(Views.MainWindow window) =>
        window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();

    [AvaloniaFact]
    [Trait("Requirement", "UI-004")]
    public async Task The_owner_can_choose_a_light_look_and_night_mode_stays_dark_red_on_top_of_it()
    {
        var model = Create(weather: null);
        var window = await OpenAsync(model);
        Assert.Equal(Avalonia.Styling.ThemeVariant.Dark, window.ActualThemeVariant);

        model.Settings.Look = "Light";
        model.Settings.SaveCommand.Execute(null);                     // #129: the page's Save bar applies it
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("light", AppSettings.Load(_data.Folder).Look);
        Assert.Equal(Avalonia.Styling.ThemeVariant.Light, window.ActualThemeVariant);
        Save(window, "look-light");

        model.IsNightMode = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Planner.App.Theme.NightPalette.Variant, window.ActualThemeVariant);
        NightModeTests.AssertOnlyRedAndBlack(Save(window, "night-over-light-look"));

        model.IsNightMode = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Avalonia.Styling.ThemeVariant.Light, window.ActualThemeVariant);   // the look comes back after the night
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task Pick_has_Situation_Project_and_Framing_tabs_and_Frame_is_not_a_line_of_the_rail()
    {
        var model = Create();
        var window = await OpenAsync(model, "Pick");
        T Named<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

        Assert.Equal(new[] { "Situation", "Project", "Framing" }, model.PickTabs);
        Assert.True(Named<StackPanel>("SituationTab").IsEffectivelyVisible);
        Assert.False(Named<Grid>("ProjectTab").IsEffectivelyVisible);
        Assert.False(Named<ScrollViewer>("FramePane").IsEffectivelyVisible);
        Assert.True(Named<Grid>("PickTargetSignal").IsEffectivelyVisible);

        model.PickTab = "Project";
        Dispatcher.UIThread.RunJobs();
        Assert.True(Named<Grid>("ProjectTab").IsEffectivelyVisible);
        Assert.False(Named<StackPanel>("SituationTab").IsEffectivelyVisible);

        model.PickTab = "Framing";
        Dispatcher.UIThread.RunJobs();
        Assert.True(model.IsPickStage);                                    // still on Pick: the list of targets stays at the left
        Assert.True(Named<ScrollViewer>("FramePane").IsEffectivelyVisible);
        Assert.False(Named<ScrollViewer>("PickPane").IsEffectivelyVisible);
        Assert.True(Named<ListBox>("PickList").IsEffectivelyVisible);
        Assert.Contains(Texts(window), t => t == "Fit");
        Save(window, "pick-framing-tab");

        model.SelectedPick = model.Picks!.Rows[1];                         // another target: the framing follows
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("NGC3031", model.SelectedPick!.Id);
        Assert.True(Named<ScrollViewer>("FramePane").IsEffectivelyVisible);

        var rail = window.FindControl<ListBox>("StageRail")!;
        var railTexts = window.GetVisualDescendants().OfType<TextBlock>().Where(t => rail.IsVisualAncestorOf(t) && t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.DoesNotContain("Frame", railTexts);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-001")]
    public async Task The_window_has_no_system_frame_and_its_own_minimise_maximise_and_close_buttons()
    {
        var window = await OpenAsync(Create());

        Assert.True(window.ExtendClientAreaToDecorationsHint);
        Assert.Equal(Avalonia.Platform.ExtendClientAreaChromeHints.NoChrome, window.ExtendClientAreaChromeHints);
        foreach (var name in new[] { "MinimizeButton", "MaximizeButton", "CloseButton" })
            Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => b.Name == name && b.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-001")]
    public async Task Recent_targets_list_a_target_once_the_owner_does_something_with_it_not_while_browsing_and_survive_a_restart()
    {
        var model = Create();
        var window = await OpenAsync(model);
        Assert.Empty(model.SidebarItems);
        Assert.Contains("Targets that are exported, made a favourite or worked on in a project are listed here.", Texts(window));

        model.SelectedPick = model.Picks!.Rows[1];                        // browsing (#82): the sidebar does not move
        model.SelectedPick = model.Picks.Rows[0];
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(model.SidebarItems);

        model.SelectedPick = model.Picks.Rows.Single(r => r.Id == "NGC3031");   // the owner makes M81 a favourite
        model.ToggleFavouriteCommand.Execute(null);
        await model.ToggleFavouriteCommand.WaitAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new[] { "★ NGC3031 M81 Bode's Galaxy" }, model.SidebarItems.Select(i => i.Title));
        Assert.Equal("7.4 h", model.SidebarItems[0].Detail);
        Assert.True(model.SidebarItems.Single().IsSelected);
        Assert.Contains("★ NGC3031 M81 Bode's Galaxy", Texts(window));

        var again = Create();
        await again.RefreshAsync();
        Assert.Equal(new[] { "NGC3031" }, again.SidebarItems.Select(i => i.Id));
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-001")]
    public async Task Choosing_a_sidebar_line_makes_it_the_target_and_stays_on_Today()
    {
        var model = Create();
        await OpenAsync(model);
        model.SelectedPick = model.Picks!.Rows.Single(r => r.Id == "NGC3031");
        model.ToggleFavouriteCommand.Execute(null);                        // listed as recent
        await model.ToggleFavouriteCommand.WaitAsync();
        model.SelectedStage = model.Stages[0];
        model.SelectedPick = model.Picks!.Rows.Single(r => r.Id == "NGC0224");   // elsewhere now: M31 on Today

        var best = model.BestPicks.Select(b => b.Pick.Id).ToList();
        model.SidebarItems.Single(i => i.Id == "NGC3031").Open.Execute(null);

        // The best targets stay as they are; only the mark of the chosen one moves (owner, 2026-10-31).
        Assert.Equal(best, model.BestPicks.Select(b => b.Pick.Id));
        Assert.Equal(model.BestPicks.Select(b => b.Pick.Id == "NGC3031"), model.BestPicks.Select(b => b.IsSelected));

        // The page stays (owner, 2026-10-31): Today's keogram and signals follow the chosen target instead of jumping to Pick.
        Assert.False(model.IsPickStage);
        Assert.Equal(model.Stages[0], model.SelectedStage);
        Assert.Equal("NGC3031", model.SelectedPick!.Id);
        Assert.Contains("NGC3031", model.NightKeogram!.Rows.Single(r => r.Kind == Planner.Core.KeogramRowKind.Target).Label);
    }

    [AvaloniaFact]
    [Trait("Requirement", "PICK-009")]
    public async Task A_project_not_usable_on_the_night_still_opens_with_a_grey_mark_on_its_card()
    {
        // #256: an overcast night leaves M31 no window; the card opens anyway, so goals and state can be edited.
        Directory.CreateDirectory(Path.Combine(_data.Folder, "projects"));
        File.WriteAllText(Path.Combine(_data.Folder, "projects", "m31.json"), """
            { "schemaVersion": 1, "name": "m31", "target": "NGC0224", "state": "active", "goals": [ { "filter": "L-Pro", "hours": 10 } ] }
            """);
        var hours = Enumerable.Range(0, 36).Select(h => new HourlyConditions(new DateTime(2026, 10, 21, 8, 0, 0, DateTimeKind.Utc).AddHours(h), 100, 5, 60, 2)).ToList();
        var model = Create(new WeatherResult(new ConditionsSnapshot(hours, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc)), null, MetNorwayClient.Attribution, false));
        var window = await OpenAsync(model);
        window.FindControl<ListBox>("StageRail")!.Select("Projects");
        Dispatcher.UIThread.RunJobs();

        var project = Assert.Single(model.ProjectRows);
        Assert.False(project.Row.UsableTonight);
        var card = window.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("projectCard"));
        Assert.True(card.IsEffectivelyEnabled);
        var mark = card.GetVisualDescendants().OfType<Planner.App.Controls.SignalMark>().Single(m => m.IsEffectivelyVisible);
        Assert.Null(mark.Level);                                            // the grey mark of "no score"
        Assert.Equal(1.0, card.Opacity);                                    // possible at the Site, so not dimmed (#297)

        project.Open.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("NGC0224", model.SelectedPick!.Id);
        Assert.True(model.IsProjectsStage);
    }

    [AvaloniaFact]
    [Trait("Requirement", "PICK-009")]
    public async Task A_project_never_possible_at_the_site_is_dimmed_listed_last_and_says_why_with_a_red_mark()
    {
        // #297: the Site moved to El Sauce (30.5 S, a flat 15 degrees): M81 (+69) never rises there, M31 (+41) does.
        File.WriteAllText(Path.Combine(_data.Folder, "sites", "home.json"), """
            { "schemaVersion": 1, "name": "home", "latitude": -30.47, "longitude": -70.76,
              "elevationM": 1550, "timeZone": "America/Santiago", "minAltitude": 15 }
            """);
        Directory.CreateDirectory(Path.Combine(_data.Folder, "projects"));
        File.WriteAllText(Path.Combine(_data.Folder, "projects", "a-m81.json"), """
            { "schemaVersion": 1, "name": "a-m81", "target": "NGC3031", "state": "active", "goals": [] }
            """);
        File.WriteAllText(Path.Combine(_data.Folder, "projects", "m31.json"), """
            { "schemaVersion": 1, "name": "m31", "target": "NGC0224", "state": "active", "goals": [] }
            """);
        var model = Create();
        var window = await OpenAsync(model, "Projects");

        Assert.Equal(new[] { "m31", "a-m81" }, model.ProjectRows.Select(r => r.Row.Name));
        var cards = window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("projectCard")).ToList();
        Assert.Equal(new[] { 1.0, 0.55 }, cards.Select(c => c.Opacity));
        var site = cards[1].GetVisualDescendants().OfType<DockPanel>().Single(d => d.Name == "ProjectSiteLine");
        Assert.True(site.IsVisible);
        Assert.Equal(SignalLevel.Red, site.GetVisualDescendants().OfType<Planner.App.Controls.SignalMark>().Single().Level);
        Assert.Equal("Never above the limit here", site.GetVisualDescendants().OfType<TextBlock>().Single().Text);
        Assert.False(cards[1].GetVisualDescendants().OfType<DockPanel>().Single(d => d.Name == "ProjectTonightLine").IsVisible);
        Assert.False(cards[0].GetVisualDescendants().OfType<DockPanel>().Single(d => d.Name == "ProjectSiteLine").IsVisible);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-001")]
    public async Task Pick_has_Targets_and_Projects_in_the_rail_and_a_project_leads_to_the_same_detail_Preflight_and_Export()
    {
        Directory.CreateDirectory(Path.Combine(_data.Folder, "projects"));
        File.WriteAllText(Path.Combine(_data.Folder, "projects", "m81.json"), """
            { "schemaVersion": 1, "name": "m81", "target": "NGC3031", "state": "active", "goals": [ { "filter": "L-Pro", "hours": 10 } ], "progress": [ { "filter": "L-Pro", "hours": 4 } ] }
            """);
        File.WriteAllText(Path.Combine(_data.Folder, "projects", "old.json"), """
            { "schemaVersion": 1, "name": "old", "target": "NGC0224", "state": "archived" }
            """);
        var model = Create();
        var window = await OpenAsync(model);
        var rail = window.FindControl<ListBox>("StageRail")!;

        // #110 (ADR 0006): Pick is a label with its two pages under it; the sidebar keeps recent targets and has no switch.
        var lines = rail.GetVisualDescendants().OfType<ListBoxItem>().Where(i => i.IsEffectivelyVisible)
            .Select(i => ((StageViewModel)i.DataContext!).Label).ToList();
        Assert.Equal(new[] { "Today", "Weather", "Sky and Moon", "Site", "Targets", "Projects", "Preflight", "Export" }, lines);
        Assert.Contains(rail.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Pick" && t.IsEffectivelyVisible);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Control>(), c => c.Name == "SidebarModeChoice");
        Assert.Equal("Worked on recently", model.SidebarHeading);

        rail.Select("Projects");
        Dispatcher.UIThread.RunJobs();

        var project = Assert.Single(model.ProjectRows);                     // the archived one is not listed
        Assert.Equal(("m81", "6 h still needed"), (project.Row.Name, project.Row.HoursNeededText));
        Assert.Contains("6 h still needed", Texts(window));

        project.Open.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(model.IsProjectsStage);                                 // the detail opens beside the list, on the same page
        Assert.Equal("NGC3031", model.SelectedPick!.Id);

        model.SelectedStage = model.Stages.Single(s => s.Name == "Preflight");
        Assert.StartsWith("Preflight for NGC3031", model.SelectedPreflight!.Heading);
        model.SelectedStage = model.Stages.Single(s => s.Name == "Export");
        Assert.Equal("NGC3031", model.ExportLanes!.Lanes[0].Name);
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-003")]
    public async Task The_status_bar_says_what_each_connection_is_doing_without_inventing_any()
    {
        var off = await OpenAsync(Create());
        var texts = Texts(off);
        Assert.Contains("Station: not set up", texts);                         // there is no NINA connection in the app yet; the chip stands in front of it (#379)
        Assert.Contains("○", texts);
        Assert.Contains("○ MET Norway: off", texts);
        Assert.Contains("○ 7Timer seeing: off", texts);

        var hours = Enumerable.Range(0, 30).Select(h => new HourlyConditions(new DateTime(2026, 10, 21, 8, 0, 0, DateTimeKind.Utc).AddHours(h), 10, 5, 60, 2)).ToList();
        var good = new WeatherResult(new ConditionsSnapshot(hours, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc)), null, MetNorwayClient.Attribution, false);
        var withForecast = Create(good);
        await OpenAsync(withForecast);
        Assert.Equal("● MET Norway: updated 15:00, checked 16:00", withForecast.WeatherStatus);   // issued 13:00Z, 15:00 in Prague; asked at 14:00Z

        var bad = new WeatherResult(null, "network error: no route", MetNorwayClient.Attribution, false);
        var failed = Create(bad);
        await OpenAsync(failed);
        Assert.Equal("■ MET Norway: not available (network error: no route)", failed.WeatherStatus);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-001")]
    public async Task The_right_panel_shows_on_Today_only_and_lists_the_latest_exports()
    {
        Directory.CreateDirectory(Path.Combine(_data.Folder, "exports"));
        File.WriteAllText(Path.Combine(_data.Folder, "exports", "2026-10-21-C009.export.json"), "{}");
        var model = Create();
        var window = await OpenAsync(model);
        var panel = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "RightPanel");

        Assert.True(panel.IsEffectivelyVisible);
        Assert.Contains("2026-10-21-C009.export.json", Texts(window));
        Assert.True(window.FindControl<ItemsControl>("TitleSignals")!.IsEffectivelyVisible);   // the favourability, in the top bar since 2026-11-29

        window.FindControl<ListBox>("StageRail")!.Select("Pick");
        Dispatcher.UIThread.RunJobs();
        Assert.False(panel.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-004")]
    public async Task The_whole_shell_draws_only_red_and_black_at_night_and_is_saved_as_screenshots()
    {
        var model = Create();
        var window = await OpenAsync(model);
        model.SelectedPick = model.Picks!.Rows[1];
        model.SelectedStage = model.Stages[0];
        Save(window, "shell-today");

        model.IsNightMode = true;
        NightModeTests.AssertOnlyRedAndBlack(Save(window, "night-shell-today"));
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-004")]
    public async Task Every_stage_renders_in_the_shell_in_both_themes_and_only_red_and_black_at_night()
    {
        Directory.CreateDirectory(Path.Combine(_data.Folder, "projects"));
        File.WriteAllText(Path.Combine(_data.Folder, "projects", "m81.json"), """
            { "schemaVersion": 1, "name": "m81", "target": "NGC3031", "state": "active", "goals": [ { "filter": "L-Pro", "hours": 10 } ] }
            """);
        var model = Create();
        var window = await OpenAsync(model);
        var rail = window.FindControl<ListBox>("StageRail")!;

        var stages = new[] { ("Conditions", "today"), ("Pick", "pick"), ("Frame", "frame"), ("Preflight", "preflight"), ("Export", "export") };

        // Day first, ending on Today; then Night mode is switched on while Today is showing and every stage is opened in it. (The headless
        // frame capture repaints only what changed, so switching Night mode while a stage with long red text is showing leaves
        // that text as it was drawn in the day; a real window repaints everything when the theme changes.)
        foreach (var (stage, name) in stages.Skip(1).Concat(stages.Take(1)))
        {
            rail.Select(stage);
            Dispatcher.UIThread.RunJobs();
            Save(window, "shell-" + name);
        }

        model.IsNightMode = true;
        Dispatcher.UIThread.RunJobs();
        foreach (var (stage, name) in stages)
        {
            rail.Select(stage);
            Dispatcher.UIThread.RunJobs();
            NightModeTests.AssertOnlyRedAndBlack(Save(window, "night-shell-" + name));
        }
    }
    [AvaloniaFact]
    [Trait("Requirement", "UI-004")]
    public async Task Export_at_night_is_only_red_and_black_when_night_is_switched_on_before_the_stage_is_opened()
    {
        var model = Create();
        var window = await OpenAsync(model);
        model.IsNightMode = true;
        window.FindControl<ListBox>("StageRail")!.Select("Export");
        Dispatcher.UIThread.RunJobs();

        NightModeTests.AssertOnlyRedAndBlack(Save(window, "night-shell-export-direct"));
    }
    [AvaloniaFact]
    [Trait("Requirement", "UI-001")]
    public async Task Ctrl_1_to_9_choose_the_stage_and_F5_plans_again_as_key_bindings_of_the_window()
    {
        var model = Create();
        var window = await OpenAsync(model);

        Avalonia.Input.KeyBinding Binding(Avalonia.Input.Key key, Avalonia.Input.KeyModifiers modifiers) =>
            window.KeyBindings.SingleOrDefault(k => k.Gesture.Key == key && k.Gesture.KeyModifiers == modifiers)
            ?? throw new InvalidOperationException($"{key}+{modifiers} not in: " + string.Join(", ", window.KeyBindings.Select(k => $"{k.Gesture.Key}+{k.Gesture.KeyModifiers}")));

        Assert.NotNull(Binding(Avalonia.Input.Key.F5, Avalonia.Input.KeyModifiers.None));
        foreach (var key in new[] { Avalonia.Input.Key.D1, Avalonia.Input.Key.D2, Avalonia.Input.Key.D3, Avalonia.Input.Key.D4, Avalonia.Input.Key.D5,
                     Avalonia.Input.Key.D6, Avalonia.Input.Key.D7, Avalonia.Input.Key.D8, Avalonia.Input.Key.D9 })
            Assert.NotNull(Binding(key, Avalonia.Input.KeyModifiers.Control));

        // The rail's lines in order (ADR 0006, no Week page since #130): Today and its three pages, Targets, Projects, Preflight, Export.
        Binding(Avalonia.Input.Key.D6, Avalonia.Input.KeyModifiers.Control).Command!.Execute("6");
        Assert.True(model.IsProjectsStage);
        Binding(Avalonia.Input.Key.D7, Avalonia.Input.KeyModifiers.Control).Command!.Execute("7");
        Assert.True(model.IsPreflightStage);
        Binding(Avalonia.Input.Key.D1, Avalonia.Input.KeyModifiers.Control).Command!.Execute("1");
        Assert.True(model.IsConditionsStage);
        model.SelectStageCommand.Execute("10");                    // there is no line 10: nothing changes
        Assert.True(model.IsConditionsStage);
    }

    [AvaloniaFact]
    [Trait("Requirement", "SCORE-007")]
    public async Task A_favourite_target_has_a_star_in_the_sidebar_list()
    {
        var model = Create();
        await OpenAsync(model);
        model.SelectedPick = model.Picks!.Rows.Single(r => r.Id == "NGC3031");
        model.ToggleFavouriteCommand.Execute(null);
        await model.ToggleFavouriteCommand.WaitAsync();

        Assert.Equal("★ NGC3031 M81 Bode's Galaxy", model.SidebarItems.Single().Title);

        model.ToggleFavouriteCommand.Execute(null);                        // no longer a favourite: still recent, without the star
        await model.ToggleFavouriteCommand.WaitAsync();
        Assert.Equal("NGC3031 M81 Bode's Galaxy", model.SidebarItems.Single().Title);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-003")]
    public async Task The_night_and_target_sit_in_the_sidebar_and_keep_their_place_on_every_stage()
    {
        var window = await OpenAsync(Create());
        var rail = window.FindControl<ListBox>("StageRail")!;
        var names = new[] { "PreviousNightButton", "DateChoice", "NextNightButton", "TonightButton", "CurrentTargetChip", "NightChoice", "ProChoice" };

        // #81: no stage moves them; the night and the target sit under Site and Rig, the toggles hang off the top strip's right edge.
        Dictionary<string, Avalonia.Point> Centres()
        {
            Dispatcher.UIThread.RunJobs();
            return names.ToDictionary(n => n, n =>
            {
                var control = window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == n);
                return Avalonia.VisualExtensions.TranslatePoint(control, new Avalonia.Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
            });
        }

        var home = Centres();
        var nightRow = window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "NightRow");
        var sidebar = window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "SiteRigRow");
        foreach (var n in new[] { "PreviousNightButton", "DateChoice", "NextNightButton", "TonightButton", "CurrentTargetChip" })
            Assert.Contains(window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == n), nightRow.GetVisualDescendants());
        Assert.True(Avalonia.VisualExtensions.TranslatePoint(nightRow, default, window)!.Value.Y > Avalonia.VisualExtensions.TranslatePoint(sidebar, default, window)!.Value.Y);
        Assert.InRange(home["ProChoice"].Y, home["NightChoice"].Y - 2, home["NightChoice"].Y + 2);   // one row
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Control>(), c => c.Name == "RefreshButton");   // auto-refresh and F5 (#73)
        foreach (var stage in new[] { "Sky", "Projects", "Preflight", "Export" })
        {
            rail.Select(stage);
            var here = Centres();
            Assert.All(names, n => Assert.Equal(home[n], here[n]));
        }

        window.Width = 1100;                                                       // the smallest window keeps the toggles clear of the window buttons
        var narrow = Centres();
        var pro = window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "ProChoice");
        var minimise = window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "MinimizeButton");
        Assert.True(narrow["ProChoice"].X + pro.Bounds.Width / 2 <= Avalonia.VisualExtensions.TranslatePoint(minimise, default, window)!.Value.X, "Pro runs into the window buttons");
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-003")]
    public async Task The_rail_is_whole_at_the_smallest_window_and_does_not_move_without_a_target()
    {
        var model = Create();
        var window = await OpenAsync(model);
        var rail = window.FindControl<ListBox>("StageRail")!;
        double Top(Control c) => Avalonia.VisualExtensions.TranslatePoint(c, default, window)!.Value.Y;

        // #186: without a target the Target row keeps its place with "No target chosen", so the rail below it stays put.
        var withTarget = Top(rail);
        model.SelectedPick = null;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(withTarget, Top(rail));
        Assert.True(window.FindControl<Button>("CurrentTargetChip")!.IsEffectivelyVisible);

        // #186: at the smallest window every stage of the rail is on screen, none scrolled or cut.
        window.Width = 1100;
        window.Height = 680;
        Dispatcher.UIThread.RunJobs();
        var bottom = Top(rail) + rail.Bounds.Height;
        var items = rail.GetVisualDescendants().OfType<ListBoxItem>().Where(i => i.IsVisible).ToList();
        Assert.NotEmpty(items);
        Assert.All(items, i => Assert.True(Top(i) + i.Bounds.Height <= bottom + 0.5, $"{i.DataContext} is cut at the bottom of the rail"));
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-003")]
    public async Task Opening_a_target_on_Pick_shows_its_detail_from_the_top()
    {
        var model = Create();
        model.IsProMode = true;                                            // Pro shows the chart choice at the foot of the detail
        var window = await OpenAsync(model);

        // #82: the detail opened scrolled down, hiding the Situation / Project / Framing tabs: a list lower down scrolled its
        // selected item into view, and the request bubbled up to the pane.
        foreach (var card in new[] { 0, 1 })
        {
            window.FindControl<ListBox>("StageRail")!.Select("Conditions");
            Dispatcher.UIThread.RunJobs();
            model.BestPicks[card].OpenCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            window.CaptureRenderedFrame();                                 // layout and bring-into-view run with the frame
            Dispatcher.UIThread.RunJobs();

            Assert.True(model.IsTargetsStage);
            var pane = window.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "PickPane");
            Assert.Equal(0, pane.Offset.Y);
            Assert.True(window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "PickTabChoice").IsEffectivelyVisible);
        }

        // The headless window does not reproduce the scroll the real one showed, so the cause is pinned as well.
        foreach (var name in new[] { "PickTabChoice", "ChartViewChoice" })
            Assert.False(window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == name).AutoScrollToSelectedItem, name);

        // #191: the tabs are outside the scrolling content, so scrolling the detail never takes them off screen.
        var detail = window.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "PickPane");
        var tabs = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "PickTabChoice");
        Assert.DoesNotContain(tabs, detail.GetVisualDescendants());
        var before = Avalonia.VisualExtensions.TranslatePoint(tabs, default, window)!.Value.Y;
        detail.Offset = new Avalonia.Vector(0, 400);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, Avalonia.VisualExtensions.TranslatePoint(tabs, default, window)!.Value.Y);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-008")]
    public async Task The_survey_picture_sits_under_its_choice_so_loading_it_moves_nothing_above()
    {
        var model = Create();
        var window = await OpenAsync(model, "Pick");
        model.PickTab = "Framing";                                       // the picture is on Framing since #127
        Dispatcher.UIThread.RunJobs();

        // #82: the picture arriving pushed its own checkbox down, so a second click at the same place landed on the picture.
        Control Find(string name) => window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == name);
        double Top(string name) => Avalonia.VisualExtensions.TranslatePoint(Find(name), default, window)!.Value.Y;
        Assert.True(Top("SkyModeChoice") < Top("PictureThumbnail"));
        Assert.True(Top("PictureStatusChip") < Top("PictureThumbnail"));
    }
}