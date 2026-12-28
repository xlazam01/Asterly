using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.Controls;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Engine;
using Planner.Weather;

namespace Planner.App.Tests;

/// <summary>The way from a target to its exported file (#258, #254, #262): few clicks, nothing to scroll at 1100 x 680.</summary>
public sealed class ExportPathAppTests : IDisposable
{
    private static readonly string Fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "template.asterly.json");
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private const string CheckedRig = """
        { "schemaVersion": 1, "name": "checked",
          "scope": { "name": "Refractor", "focalLengthMm": 550 },
          "camera": { "name": "Colour camera", "sensorWidthMm": 23.5, "sensorHeightMm": 15.7, "pixelSizeUm": 3.76, "cooled": true },
          "filters": [ { "name": "IR Cut", "kind": "broadband", "role": "uvIrCut", "flatExposureSec": 1.5 },
                       { "name": "L-Pro", "kind": "broadband", "role": "lightPollution", "flatExposureSec": 1.5 },
                       { "name": "L-Extreme", "kind": "narrowband", "role": "dualBand", "flatExposureSec": 4 } ],
          "flatsMethod": "panel" }
        """;

    private sealed class Fixed(WeatherResult result) : IWeatherSource
    {
        public Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    /// <summary>A clear night, issued an hour before the plan's clock, so the forecast check passes.</summary>
    private static WeatherResult Clear()
    {
        var hours = Enumerable.Range(0, 30).Select(h =>
            new HourlyConditions(new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc).AddHours(h), 5, 5, 60, 2, 0, 5, -3)).ToList();
        return new WeatherResult(new ConditionsSnapshot(hours, TestData.Now.UtcDateTime.AddHours(-1)), null, MetNorwayClient.Attribution, false);
    }

    /// <summary>
    /// A data folder where every check Preflight can run passes: a complete Rig with flat exposures, a Site on this PC's time zone with
    /// sky darkness and a horizon, a fresh forecast and a template that builds the sequence. NINA is not connected, so its filters are
    /// not checked.
    /// </summary>
    private MainViewModel AllPassing()
    {
        File.WriteAllText(Path.Combine(_data.Folder, "rigs", "checked.json"), CheckedRig);
        File.WriteAllText(Path.Combine(_data.Folder, "sites", "home.json"), $$"""
            { "schemaVersion": 1, "name": "home", "latitude": 50.0755, "longitude": 14.4378, "elevationM": 250,
              "timeZone": "{{TimeZoneInfo.Local.Id}}", "skyDarkness": { "kind": "manualBortle", "value": 4, "source": "manual" } }
            """);
        Directory.CreateDirectory(Path.Combine(_data.Folder, "horizons"));
        File.WriteAllText(Path.Combine(_data.Folder, "horizons", "home.json"), """
            { "schemaVersion": 1, "horizons": [ { "effectiveFrom": "2020-01-01", "points": [
              { "azimuth": 0, "altitude": 10 }, { "azimuth": 180, "altitude": 10 }, { "azimuth": 360, "altitude": 10 } ] } ] }
            """);
        _data.WriteCatalogue();
        return new MainViewModel(new PlanService(new Fixed(Clear())), _data.Folder, _data.Catalogue, () => TestData.Now, Fixture)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
            SelectedRig = "checked",
            UseWeather = true,
        };
    }

    private MainViewModel Plain(string? template = null)
    {
        File.WriteAllText(Path.Combine(_data.Folder, "rigs", "checked.json"), CheckedRig);
        _data.WriteCatalogue();
        return new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now, template)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
            SelectedRig = "checked",
        };
    }

    private static async Task<(Views.MainWindow Window, ListBox Rail)> OpenAsync(MainViewModel model, int width = 1100, int height = 680)
    {
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        window.Width = width;
        window.Height = height;
        await model.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        return (window, window.FindControl<ListBox>("StageRail")!);
    }

    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static IReadOnlyList<string> Texts(Window window) =>
        window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).Select(t => t.Text!).ToList();

    /// <summary>The control is shown whole inside the scroller's view as the page opens, with nothing scrolled.</summary>
    private static void AssertInView(ScrollViewer pane, Control control)
    {
        Assert.True(control.IsEffectivelyVisible, control.Name);
        Assert.Equal(0, pane.Offset.Y);
        var top = control.TranslatePoint(new Point(0, 0), pane)!.Value.Y;
        Assert.InRange(top, 0, pane.Viewport.Height - control.Bounds.Height);
    }

    private static void Click(Button button)
    {
        Assert.True(button.IsEffectivelyVisible && button.IsEffectivelyEnabled, button.Name);
        button.Command!.Execute(button.CommandParameter);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task Preflight_is_one_click_away_from_every_tab_of_the_target_detail()
    {
        var model = Plain();
        var (window, rail) = await OpenAsync(model);
        rail.Select("Pick");

        // #258: the button sits in the tab row, so it shows on Situation, Project and Framing alike.
        foreach (var tab in model.PickTabs)
        {
            model.PickTab = tab;
            Dispatcher.UIThread.RunJobs();
            var buttons = window.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Content as string == "Preflight ›").ToList();
            var button = Assert.Single(buttons);
            var tabs = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.IsEffectivelyVisible && l.Name is "PickTabChoice" or "FrameTabChoice");
            Assert.Equal(tabs.TranslatePoint(new Point(0, 0), window)!.Value.Y, button.TranslatePoint(new Point(0, 0), window)!.Value.Y, 8.0);
        }

        Click(window.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Content as string == "Preflight ›"));
        Assert.True(model.IsPreflightStage);
    }

    [AvaloniaFact]
    [Trait("Requirement", "EXP-001")]
    [Trait("Requirement", "EXP-006")]
    public async Task Export_shows_its_mark_and_buttons_in_one_row_at_the_top_and_checks_the_written_file()
    {
        var model = Plain(Fixture);
        var (window, rail) = await OpenAsync(model);
        rail.Select("Export");
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();

        // #258: can export, Export file and Open folder in one row, in view at 1100 x 680 without scrolling.
        var pane = Named<ScrollViewer>(window, "ExportPane");
        var row = new Control[] { Named<Control>(window, "ExportSignal"), Named<Button>(window, "ExportButton"), Named<Button>(window, "OpenExportFolderButton") };
        foreach (var control in row)
            AssertInView(pane, control);
        // #382: with a NINA station (or none) Export file is the one primary button.
        Assert.Contains("primary", Named<Button>(window, "ExportButton").Classes);
        Assert.DoesNotContain("primary", Named<Button>(window, "SendButton").Classes);
        var middles = row.Select(c => c.TranslatePoint(new Point(0, c.Bounds.Height / 2), pane)!.Value.Y).ToList();
        Assert.All(middles, y => Assert.Equal(middles[0], y, 4.0));

        // The warnings fold into one line under the row that says how many; opened, each is there in full.
        var warnings = Named<Expander>(window, "ExportWarnings");
        Assert.Equal(model.ExportPreview!.WarningsHeader, warnings.Header);
        // #275: the second side's rotator move is a note on the flats lane, not a warning.
        Assert.DoesNotContain(model.ExportPreview.Warnings, w => w.Contains("both sides of the meridian flip"));
        Assert.False(warnings.IsExpanded);
        Assert.DoesNotContain(Texts(window), t => t.StartsWith("Warning: The angle written is NINA's camera angle"));
        warnings.IsExpanded = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(Texts(window), t => t.StartsWith("Warning: The angle written is NINA's camera angle"));

        // #254: the NINA sequence is checked here, once the file is written, by reading it back.
        Assert.Null(model.SequenceCheck);
        Click(Named<Button>(window, "ExportButton"));
        await model.ExportCommand.WaitAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(CheckStatus.Pass, model.SequenceCheck!.Status);
        Assert.True(Named<Control>(window, "SequenceCheck").IsEffectivelyVisible);
        Assert.Contains(Texts(window), t => t.StartsWith("NINA sequence: The written file reads back as a NINA sequence"));

        // A change to what would be written takes the check away until the file is written again.
        model.SelectedFlats = model.FlatsChoices.First(c => c != model.SelectedFlats);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(model.SequenceCheck);
    }

    [AvaloniaFact]
    [Trait("Requirement", "PREF-001")]
    public async Task Preflight_shows_the_tally_as_pass_warn_fail_and_not_checked()
    {
        var model = Plain();
        var (window, rail) = await OpenAsync(model);
        rail.Select("Preflight");
        Dispatcher.UIThread.RunJobs();

        var bar = Named<TallyBar>(window, "PreflightTally");
        Assert.Equal(model.SelectedPreflight!.TallyParts, bar.Parts!);
        Assert.Equal(model.SelectedPreflight.Tally, AutomationPropertiesName(bar));
        Assert.DoesNotContain(Texts(window), t => t.EndsWith("checks pass"));
        Assert.DoesNotContain(Texts(window), t => t == "NINA sequence");
    }

    private static string? AutomationPropertiesName(Control control) => Avalonia.Automation.AutomationProperties.GetName(control);

    [AvaloniaFact]
    [Trait("Requirement", "PREF-001")]
    [Trait("Requirement", "UI-002")]
    public async Task A_Today_card_offers_Export_when_every_check_passes_and_the_file_is_two_clicks_away()
    {
        var model = AllPassing();
        var (window, rail) = await OpenAsync(model);
        rail.Select("Conditions");
        Dispatcher.UIThread.RunJobs();

        // #262, option B: Preflight is all green for the card's target, so the card goes straight to Export.
        var card = model.BestPicks.Single(c => c.IsSelected);
        var preflight = model.SelectedPreflight!;
        Assert.True(preflight.AllChecksPass, string.Join("; ", preflight.Report.Checks.Select(c => $"{c.Id} {c.Status} {c.Detail}")));
        Assert.True(card.CanExport);
        var exports = window.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Content as string == "Export ›").ToList();
        Assert.Equal(model.BestPicks.Count(c => c.CanExport), exports.Count);

        Click(exports[0]);                                                         // 1
        Assert.True(model.IsExportStage);
        Assert.Equal(card.Pick.Id, model.SelectedPick!.Id);
        window.CaptureRenderedFrame();
        AssertInView(Named<ScrollViewer>(window, "ExportPane"), Named<Button>(window, "ExportButton"));
        Click(Named<Button>(window, "ExportButton"));                              // 2
        await model.ExportCommand.WaitAsync();
        Assert.True(File.Exists(model.ExportFilePath));
    }

    [AvaloniaFact]
    [Trait("Requirement", "PREF-001")]
    public async Task A_Today_card_has_no_Export_while_a_check_warns_or_fails()
    {
        var model = Plain();                                                       // no template, no forecast, no horizon
        var (window, rail) = await OpenAsync(model);
        rail.Select("Conditions");
        Dispatcher.UIThread.RunJobs();

        Assert.NotEmpty(model.BestPicks);
        Assert.All(model.BestPicks, c => Assert.False(c.CanExport));
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && b.Content as string == "Export ›");
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task From_Pick_through_Framing_and_Preflight_to_the_file_without_scrolling_at_1100_by_640()
    {
        var model = AllPassing();
        var (window, rail) = await OpenAsync(model);
        rail.Select("Conditions");
        Dispatcher.UIThread.RunJobs();
        var clicks = 0;
        void Press(Button button)
        {
            Click(button);
            clicks++;
        }

        Press(window.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.Content as string == "Pick ›"));
        Assert.True(model.IsPickStage);
        model.PickTab = "Framing";                                                 // the Framing tab
        clicks++;
        Dispatcher.UIThread.RunJobs();
        Press(window.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Content as string == "Preflight ›"));
        Assert.True(model.IsPreflightStage);
        window.CaptureRenderedFrame();
        AssertInView(Named<ScrollViewer>(window, "PreflightPane"), Named<Button>(window, "ToExportButton"));
        Press(Named<Button>(window, "ToExportButton"));
        Assert.True(model.IsExportStage);
        window.CaptureRenderedFrame();
        AssertInView(Named<ScrollViewer>(window, "ExportPane"), Named<Button>(window, "ExportButton"));
        Press(Named<Button>(window, "ExportButton"));
        await model.ExportCommand.WaitAsync();
        Assert.True(File.Exists(model.ExportFilePath));
        Assert.Equal(5, clicks);                                                   // 6 before #258, with a scroll on Export
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task With_every_check_passing_the_tab_row_offers_Export_and_the_Framing_path_is_four_clicks()
    {
        var model = AllPassing();
        var (window, rail) = await OpenAsync(model);
        rail.Select("Conditions");
        Dispatcher.UIThread.RunJobs();
        var clicks = 0;
        void Press(Button button)
        {
            Click(button);
            clicks++;
        }

        // #292 (D1): the Today rule (#262) in the Pick tab row, so the way through Framing needs no Preflight page.
        Press(window.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.Content as string == "Pick ›"));
        model.PickTab = "Framing";
        clicks++;
        Dispatcher.UIThread.RunJobs();
        Assert.True(model.SelectedReadyForExport);
        var tabs = Named<ListBox>(window, "FrameTabChoice");
        var export = Named<Button>(window, "FrameToExportButton");
        Assert.True(export.IsEffectivelyVisible);
        // #291: next to the tabs, not at the far right of the pane.
        Assert.InRange(export.TranslatePoint(new Point(0, 0), window)!.Value.X - tabs.TranslatePoint(new Point(tabs.Bounds.Width, 0), window)!.Value.X, 0, 200);
        Press(export);
        Assert.True(model.IsExportStage);
        Press(Named<Button>(window, "ExportButton"));
        await model.ExportCommand.WaitAsync();
        Assert.True(File.Exists(model.ExportFilePath));
        Assert.Equal(4, clicks);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task The_tab_row_has_no_Export_while_a_check_fails()
    {
        var model = Plain();
        var (window, rail) = await OpenAsync(model);
        rail.Select("Pick");
        Dispatcher.UIThread.RunJobs();

        Assert.False(model.SelectedReadyForExport);
        Assert.False(Named<Button>(window, "PickToExportButton").IsEffectivelyVisible);
        Assert.True(Named<Button>(window, "ToPreflightButton").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task Situation_shows_the_score_of_the_target_row_not_a_second_one()
    {
        var model = Plain();
        var (window, rail) = await OpenAsync(model);
        rail.Select("Pick");
        Dispatcher.UIThread.RunJobs();

        // #276 (D3): one x / 10 per target: Situation's is the row's and the Today card's.
        var row = model.SelectedPick!;
        Assert.Equal(row.ScoreMeter!.Value, model.PickTargetSignal!.Value);
        Assert.Equal(row.ScoreMeter.Level, model.PickTargetSignal.Level);
        Assert.Contains("h usable", model.PickTargetSignal.Detail);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task Projects_keeps_the_current_target_and_shows_no_detail_when_it_has_no_project()
    {
        Directory.CreateDirectory(Path.Combine(_data.Folder, "projects"));
        File.WriteAllText(Path.Combine(_data.Folder, "projects", "m81.json"),
            """{ "schemaVersion": 1, "name": "m81", "target": "NGC3031", "state": "active" }""");
        var model = Plain();
        var (window, rail) = await OpenAsync(model);
        rail.Select("Pick");
        model.SelectedPick = model.Picks!.Rows.First(r => r.ProjectName is null);
        var before = model.SelectedPick!.Id;
        Dispatcher.UIThread.RunJobs();

        // #390: the target is the same before and after opening Projects; the page shows its cards and no detail.
        rail.Select("Projects");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, model.SelectedPick!.Id);
        Assert.DoesNotContain(model.ProjectRows, r => r.IsSelected);
        Assert.True(model.NoProjectDetail);
        Assert.False(model.ShowPickPane);

        // Only a click on a card changes the target.
        model.ProjectRows.Single().Open.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("NGC3031", model.SelectedPick!.Id);
        Assert.False(model.NoProjectDetail);
        Assert.True(model.ShowPickPane);
    }
}
