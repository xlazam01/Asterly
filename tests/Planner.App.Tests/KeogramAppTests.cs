using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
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

public sealed class KeogramAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private sealed class Fixed(WeatherResult result) : IWeatherSource
    {
        public Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    // Clear until 21:00Z, then cloud building up to overcast.
    private static WeatherResult Forecast()
    {
        var hours = Enumerable.Range(0, 30).Select(h =>
        {
            var start = new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc).AddHours(h);
            var cloud = start < new DateTime(2026, 10, 21, 21, 0, 0, DateTimeKind.Utc) ? 5 : Math.Min(100, 5 + (start.Hour + 24 - 21) % 24 * 18);
            var rain = start.Day == 22 && start.Hour is 0 or 1 or 2 ? 1.2 : 0.0;
            var gust = start.Day == 21 && start.Hour is 19 or 20 ? 14.0 : (double?)null;
            var dew = start.Day == 22 && start.Hour is 2 or 3 or 4 ? 4.0 : (double?)null;
            return new HourlyConditions(start, cloud, 5, 60, 2, rain, gust, dew);
        }).ToList();
        return new WeatherResult(new ConditionsSnapshot(hours, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc)), null, MetNorwayClient.Attribution, false);
    }

    private sealed class FixedSeeing(SeeingResult result) : ISeeingSource
    {
        public Task<SeeingResult> GetAsync(Site site, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    // Three-hour blocks from 18:00Z: steady air first, poor in the middle, middling toward morning.
    private static SeeingResult Seeing()
    {
        var levels = new[] { 2, 1, 3, 6, 8, 5, 3, 2, 4, 4, 5, 6 };
        var points = levels.Select((l, i) => new SeeingPoint(
            new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc).AddHours(3 * i),
            new DateTime(2026, 10, 21, 15, 0, 0, DateTimeKind.Utc).AddHours(3 * i), l, Math.Min(8, l + 1))).ToList();
        return new SeeingResult(new SeeingSnapshot(points, new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc)), null, SevenTimerClient.Attribution, false);
    }

    private MainViewModel Create(bool weather, bool seeing = false, WeatherResult? forecast = null)
    {
        _data.WriteCatalogue();
        return new MainViewModel(new PlanService(new Fixed(forecast ?? Forecast()), seeing: new FixedSeeing(Seeing())), _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
            UseWeather = weather,
            UseSeeing = seeing,
        };
    }

    private static async Task<Views.MainWindow> OpenConditionsAsync(MainViewModel model)
    {
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        window.FindControl<ListBox>("StageRail")!.Select("Conditions");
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

    [AvaloniaFact]
    [Trait("Requirement", "COND-002")]
    public async Task Conditions_shows_the_keogram_with_the_picked_target_and_follows_the_selection()
    {
        var model = Create(weather: true);
        var window = await OpenConditionsAsync(model);

        var keogram = window.GetVisualDescendants().OfType<KeogramView>().Single();
        Assert.True(keogram.IsEffectivelyVisible);
        Assert.NotEmpty(keogram.Keogram!.Alerts);
        Assert.NotEmpty(keogram.Keogram.Rows.Single(r => r.Kind == KeogramRowKind.Cloud).Rain);
        Assert.Equal(new[] { KeogramRowKind.Cloud, KeogramRowKind.Moon, KeogramRowKind.Target }, keogram.Keogram!.Rows.Select(r => r.Kind));
        Assert.Contains("NGC0224", keogram.Keogram.Rows[2].Label);

        model.SelectedPick = model.Picks!.Rows[1];
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("NGC3031", keogram.Keogram!.Rows[2].Label);
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-002")]
    public async Task The_keogram_draws_in_both_themes_and_only_red_and_black_at_night()
    {
        var model = Create(weather: true);
        var window = await OpenConditionsAsync(model);
        var day = Save(window, "conditions-keogram");

        // #172, #388: with the present on the dial, the spoke draws and The night's bars carry a "now" ring at that hour.
        var view = window.GetVisualDescendants().OfType<KeogramView>().Single();
        view.NowUtc = new DateTime(2026, 10, 21, 20, 0, 0, DateTimeKind.Utc);
        Dispatcher.UIThread.RunJobs();
        Assert.NotEqual(new FileInfo(day).Length, new FileInfo(Save(window, "conditions-keogram-now")).Length);
        double? Cloud() => model.Tiles.Single(x => x.Label == "Cloud").Gauge!.Now;
        var present = Cloud();
        Assert.NotNull(present);

        // Pointing at an hour moves the ring there; letting go brings it back to the present.
        view.Point(0.9);
        Dispatcher.UIThread.RunJobs();
        Assert.NotEqual(present, Cloud());
        Save(window, "conditions-keogram-pointed");
        view.Point(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(present, Cloud());

        model.IsNightMode = true;
        var night = Save(window, "night-conditions-keogram");

        NightModeTests.AssertOnlyRedAndBlack(night);
        Assert.True(new FileInfo(day).Length > 3000);
        Assert.NotEqual(new FileInfo(day).Length, new FileInfo(night).Length);
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-004")]
    public async Task The_week_strip_shows_seven_nights_and_choosing_one_plans_it()
    {
        var model = Create(weather: true);
        var window = await OpenConditionsAsync(model);

        var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Equal(7, model.WeekNights.Count);
        Assert.Contains("Wed 21 Oct", texts);
        Assert.Contains(texts, t => t?.StartsWith("Go - warning · ") == true && t.EndsWith("/10"));   // Go with warnings, and its weather score (#131)
        // No headline above the keogram any more (owner, 2026-10-30): the night's word is in the dial's centre.
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Name is "VerdictWord" or "VerdictSentence" or "PlanStampText" or "WarningsLine");
        Assert.Equal("Go", window.GetVisualDescendants().OfType<KeogramView>().Single().Keogram!.Summary!.Word);
        Assert.Contains(model.WeekNights, n => n.IsPlanned && n.Row.Date == new DateOnly(2026, 10, 21));
        Save(window, "conditions-week");

        model.WeekNights[2].PlanCommand.Execute(null);
        await model.WeekNights[2].PlanCommand.WaitAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.Contains("Fri 23 Oct 2026", model.Conditions!.Heading);
        Assert.Single(model.WeekNights, n => n.IsPlanned);
        Assert.Equal(new DateOnly(2026, 10, 23), model.WeekNights.Single(n => n.IsPlanned).Row.Date);
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-004")]
    public async Task Nights_far_past_the_forecasts_issue_say_outlook_and_are_drawn_lighter_in_both_themes()
    {
        // A clear week of hourly forecast issued at 13:00Z on the 21st: the 25th to the 27th are more than 3 days past it (#138).
        var hours = Enumerable.Range(0, 8 * 24).Select(h => new HourlyConditions(new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc).AddHours(h), 5, 5, 60, 2)).ToList();
        var forecast = new WeatherResult(new ConditionsSnapshot(hours, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc)), null, MetNorwayClient.Attribution, false);
        var model = Create(weather: true, forecast: forecast);
        var window = await OpenConditionsAsync(model);

        Assert.Equal(new[] { false, false, false, false, true, true, true }, model.WeekNights.Select(n => n.Row.Outlook));
        Assert.Equal(3, window.GetVisualDescendants().OfType<TextBlock>().Count(t => t.Text == "Outlook" && t.IsEffectivelyVisible));
        var far = model.WeekNights[4];
        Assert.StartsWith("Go · ", far.RatingText);                                          // the verdict stays; only its weight drops
        Assert.True(far.Fade < 1.0 && far.GaugeFade < 1.0);
        Assert.EndsWith("Outlook: 4 days after the forecast was issued, more than 3", far.Tip);
        Assert.Contains(", outlook, Go", far.Spoken);
        Assert.Equal(1.0, model.WeekNights[3].GaugeFade);
        var day = Save(window, "conditions-week-outlook");

        model.IsNightMode = true;
        var night = Save(window, "night-conditions-week-outlook");

        NightModeTests.AssertOnlyRedAndBlack(night);
        Assert.NotEqual(new FileInfo(day).Length, new FileInfo(night).Length);
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-004")]
    public async Task Planning_another_night_of_the_week_puts_that_nights_rating_in_the_headline()
    {
        // Clear on the night of the 21st, overcast from noon on the 22nd.
        var hours = Enumerable.Range(0, 72).Select(h =>
        {
            var start = new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc).AddHours(h);
            return new HourlyConditions(start, start >= new DateTime(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc) ? 95 : 5, 5, 60, 2);
        }).ToList();
        var forecast = new WeatherResult(new ConditionsSnapshot(hours, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc)), null, MetNorwayClient.Attribution, false);
        var model = Create(weather: true, forecast: forecast);
        await OpenConditionsAsync(model);
        Assert.Equal("Go", model.VerdictWord);

        model.WeekNights[1].PlanCommand.Execute(null);
        await model.WeekNights[1].PlanCommand.WaitAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("No-go", model.WeekNights[1].Row.Rating);
        Assert.Equal("No-go", model.VerdictWord);                   // the headline and the strip agree on the planned night
        Assert.StartsWith("0.0 h clear", model.VerdictSentence);
        Assert.StartsWith("No-go", model.VerdictText);
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-006")]
    public async Task Ticking_seeing_adds_its_ring_and_its_attribution_and_it_draws_in_both_themes()
    {
        var model = Create(weather: true, seeing: true);
        var window = await OpenConditionsAsync(model);

        var keogram = window.GetVisualDescendants().OfType<KeogramView>().Single().Keogram!;
        Assert.Contains(keogram.Rows, r => r.Kind == KeogramRowKind.Seeing && r.Cells.Count > 0);
        Assert.Contains("7Timer", model.Conditions!.Attribution);
        Assert.Contains("MET Norway", model.Conditions.Attribution);
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text is not null && t.Text.StartsWith("Seeing ") && t.Text.EndsWith("arcsec"));
        Save(window, "conditions-seeing");

        model.IsNightMode = true;
        NightModeTests.AssertOnlyRedAndBlack(Save(window, "night-conditions-seeing"));
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-003")]
    public async Task Without_a_forecast_the_keogram_still_draws_and_the_cloud_row_says_so()
    {
        var model = Create(weather: false);
        var window = await OpenConditionsAsync(model);

        Assert.Equal("11.2 h dark", model.VerdictWord);                 // calm headline: the dark hours, not "No forecast"
        Assert.Equal("No forecast: the astronomy only.", model.VerdictNote);
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Name == "VerdictNote" && t.IsEffectivelyVisible);

        var keogram = window.GetVisualDescendants().OfType<KeogramView>().Single().Keogram!;
        Assert.Equal(Keogram.NoForecastNote, keogram.Rows.Single(r => r.Kind == KeogramRowKind.Cloud).Note);
        Save(window, "conditions-keogram-no-forecast");
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-004")]
    public async Task Today_shows_the_tiles_and_the_best_targets_and_choosing_one_opens_it_on_Pick()
    {
        var model = Create(weather: true, seeing: true);
        var window = await OpenConditionsAsync(model);

        var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        foreach (var label in new[] { "Seeing", "Cloud", "Rain", "Wind / gust", "Dew margin", "Moon" })
            Assert.Contains(label, texts);
        Assert.Contains("Best for tonight", texts);
        Assert.Equal(2, model.BestPicks.Count);                      // the test catalogue has two targets
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "NGC0224 M31 Andromeda Galaxy");
        Save(window, "conditions-layout-a");

        Assert.Equal(new[] { true, false }, model.BestPicks.Select(b => b.IsSelected));     // the picked target is marked in the list
        model.BestPicks[1].OpenCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.True(model.IsPickStage);
        Assert.Equal("NGC3031", model.SelectedPick!.Id);
        Assert.Equal(new[] { false, true }, model.BestPicks.Select(b => b.IsSelected));
    }
    [AvaloniaFact]
    [Trait("Requirement", "COND-004")]
    public async Task Best_for_tonight_cards_keep_their_titles_on_one_line_and_stay_put_when_one_is_chosen()
    {
        var model = Create(weather: true);
        var window = await OpenConditionsAsync(model);       // the default window, 1440 x 900

        List<Button> Cards() => window.GetVisualDescendants().OfType<ItemsControl>().Single(i => i.Name == "BestPicksList").GetVisualDescendants()
            .OfType<Button>().Where(b => b.Classes.Contains("bestCard")).ToList();
        var titles = window.GetVisualDescendants().OfType<ItemsControl>().Single(i => i.Name == "BestPicksList").GetVisualDescendants()
            .OfType<TextBlock>().Where(t => t.Classes.Contains("bestTitle")).ToList();

        Assert.Equal(2, Cards().Count);
        Assert.Contains(titles, t => t.Text == "NGC0224 M31 Andromeda Galaxy");
        Assert.All(titles, t =>
        {
            Assert.True(t.Bounds.Height < t.FontSize * 2, $"'{t.Text}' wraps to {t.Bounds.Height:0} px");
            Assert.True(t.Bounds.Width > 120, $"'{t.Text}' is squeezed to {t.Bounds.Width:0} px");
        });
        Assert.Single(Cards().Select(c => Math.Round(c.Bounds.Height)).Distinct());
        var before = Cards().Select(c => c.TranslatePoint(default, window)).ToList();
        Save(window, "conditions-best-cards");

        model.BestPicks[1].SelectCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new[] { false, true }, model.BestPicks.Select(b => b.IsSelected));
        Assert.Equal(before, Cards().Select(c => c.TranslatePoint(default, window)).ToList());

        // #382: only the chosen card's Export is the primary button.
        var exports = window.GetVisualDescendants().OfType<Button>().Where(b => b.Name == "BestCardExportButton").ToList();
        Assert.NotEmpty(exports);
        Assert.All(exports, b => Assert.Equal(((BestPickViewModel)b.DataContext!).IsSelected, b.Classes.Contains("primary")));
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-004")]
    public async Task An_overcast_night_shows_no_cards_and_says_which_night_is_next()
    {
        // Overcast through the 21st's night, clear from noon on the 22nd.
        var hours = Enumerable.Range(0, 72).Select(h =>
        {
            var start = new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc).AddHours(h);
            return new HourlyConditions(start, start < new DateTime(2026, 10, 22, 10, 0, 0, DateTimeKind.Utc) ? 95 : 5, 5, 60, 2);
        }).ToList();
        var model = Create(weather: true, forecast: new WeatherResult(new ConditionsSnapshot(hours, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc)), null, MetNorwayClient.Attribution, false));
        var window = await OpenConditionsAsync(model);

        Assert.Empty(model.BestPicks);                                                          // #77: hidden, not offered at 0 h
        var note = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "NoTargetsNote");
        Assert.True(note.IsEffectivelyVisible);
        Assert.Equal("Nothing to image tonight: no target has a clear window. Next good night: Thu 22 Oct, Go, 11.3 h clear.", note.Text);

        // #381: a button goes to that night, on Today and on the empty Targets page; no target, no favourite and no Export.
        var go = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "GoToNextNightButton");
        Assert.True(go.IsEffectivelyVisible);
        Assert.Equal("Go to Thu 22 Oct ›", go.Content);

        window.FindControl<ListBox>("StageRail")!.Select("Pick");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("No target can be imaged on this night.", model.Picks!.Empty);
        var onTargets = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "TargetsGoToNightButton");
        Assert.True(onTargets.IsEffectivelyVisible);
        Assert.False(model.ShowPickPane);                                   // no empty score boxes or Pro table
        Assert.False(model.HasCurrentTarget);

        // Export says why it is off and has the same way out; no values to copy without a target.
        model.SelectedStage = model.Stages[4];
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Cannot export", model.ExportPreview!.SignalText);
        Assert.Equal(new[] { "No target can be imaged on this night." }, model.ExportPreview.Problems);
        Assert.False(model.CanExport);
        Assert.Null(model.ExportLanes);
        Assert.True(window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ExportGoToNightButton").IsEffectivelyVisible);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), b => b.Name == "CopyTargetButton" && b.IsEffectivelyVisible);

        model.GoToNextGoodNightCommand.Execute(null);
        await model.GoToNextGoodNightCommand.WaitAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(22, model.SelectedDate!.Value.Day);
        Assert.NotEmpty(model.Picks!.Rows);
        Assert.False(model.HasNextGoodNight);
        Assert.False(model.ShowExportGoToNight);
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-002")]
    public async Task Pointing_between_the_rings_or_at_the_hour_numbers_still_reads_that_hour()
    {
        var model = Create(weather: true);
        var window = await OpenConditionsAsync(model);
        var view = window.GetVisualDescendants().OfType<KeogramView>().Single();
        var centre = new Point(view.Bounds.Width / 2, view.Bounds.Width / 2);

        // The gap between the warnings and the cloud ring, and the band of hour numbers outside the go stripe, have nothing drawn
        // on them; the pointer must reach the dial there too, or the readout stays on the last hour.
        foreach (var radius in new[] { 78.5, 196.0 })
        {
            var at = view.TranslatePoint(KeogramView.PointAt(centre, radius, 0), window)!.Value;
            var hit = window.InputHitTest(at);
            Assert.True(hit is Visual v && (v == view || v.GetVisualAncestors().Contains(view)), $"nothing answers the pointer at radius {radius}");
        }
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-002")]
    public void Heights_on_the_dial_are_one_line_through_the_middle_of_each_cell_broken_only_under_the_horizon()
    {
        var cells = new[]
        {
            new KeogramCell(0.0, 0.1, 0.2, ""), new KeogramCell(0.1, 0.2, 0.4, ""), new KeogramCell(0.2, 0.3, 0.0, ""),
            new KeogramCell(0.3, 0.4, 0.1, ""), new KeogramCell(0.4, 0.5, 0.3, ""),
        };

        var curves = KeogramView.Curves(cells, 0);

        // Not stepped: the line starts at the first cell's edge, passes the middle of each cell and ends at the last one's edge.
        Assert.Equal(2, curves.Count);
        Assert.Equal(new[] { 0.0, 0.05, 0.15, 0.2 }, curves[0].Select(p => Math.Round(p.At, 6)));
        Assert.Equal(new[] { 0.2, 0.2, 0.4, 0.4 }, curves[0].Select(p => p.Value));
        Assert.Equal(new[] { 0.3, 0.35, 0.45, 0.5 }, curves[1].Select(p => Math.Round(p.At, 6)));
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-002")]
    public async Task A_large_dial_keeps_its_text_and_lines_at_their_size_and_draws_the_moon_ring_in_both_themes()
    {
        var model = Create(weather: true);
        var window = await OpenConditionsAsync(model);
        window.Width = 2560;
        window.Height = 1400;
        for (var i = 0; i < 4; i++)
            Dispatcher.UIThread.RunJobs();

        // The Viewbox enlarges the rings; the hour numbers, ring names and the target and Moon lines stay at their natural size.
        var keogram = window.GetVisualDescendants().OfType<KeogramView>().Single();
        var box = window.GetVisualDescendants().OfType<Viewbox>().Single(v => v.Name == "KeogramBox");
        Assert.True(box.Bounds.Width > keogram.Bounds.Width * 1.5, $"the dial is {box.Bounds.Width:0} px for {keogram.Bounds.Width:0}");
        Assert.Contains(keogram.Keogram!.Rows.Single(r => r.Kind == KeogramRowKind.Moon).Cells, c => c.Value > 0);
        Save(window, "conditions-keogram-large");
        model.IsNightMode = true;
        Dispatcher.UIThread.RunJobs();
        NightModeTests.AssertOnlyRedAndBlack(Save(window, "night-conditions-keogram-large"));
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-004")]
    public async Task The_keogram_and_the_cards_share_the_width_and_the_cards_go_below_in_a_narrow_window()
    {
        var model = Create(weather: true);
        var window = await OpenConditionsAsync(model);
        Visual Keogram() => window.GetVisualDescendants().OfType<Viewbox>().Single(v => v.GetVisualDescendants().OfType<KeogramView>().Any());
        Visual Card() => window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("bestCard"));
        double Top(Visual v) => v.TranslatePoint(default, window)!.Value.Y;

        window.Width = 1920;
        window.Height = 1080;
        Dispatcher.UIThread.RunJobs();
        Save(window, "conditions-large-window");
        Assert.True(Card().Bounds.Width <= 520, $"a card is {Card().Bounds.Width:0} px wide");          // the cards stop growing (#101)
        Assert.InRange(Keogram().Bounds.Width, 400, 900);                                            // fitted, so the week strip stays in view (#121, #184)
        Assert.True(Top(Card()) < Top(Keogram()) + Keogram().Bounds.Height, "the cards sit beside the keogram");

        window.Width = 1100;                                                                          // the narrowest window (#121)
        window.Height = 760;
        Dispatcher.UIThread.RunJobs();
        Save(window, "conditions-narrow-window");
        Assert.True(Keogram().Bounds.Width > 300, $"the keogram is squeezed to {Keogram().Bounds.Width:0} px");
        Assert.True(Top(Card()) >= Top(Keogram()) + Keogram().Bounds.Height, "the cards go below the keogram");
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-004")]
    public async Task Today_draws_the_weather_as_icons_and_bars_and_stays_red_at_night()
    {
        var model = Create(weather: true, seeing: true);
        var window = await OpenConditionsAsync(model);
        var gauges = window.GetVisualDescendants().OfType<GaugeBar>().Where(g => g.IsEffectivelyVisible).ToList();

        Assert.Equal(model.Tiles.Count, gauges.Count(g => !g.Vertical && model.Tiles.Any(t => ReferenceEquals(t.Gauge, g.Gauge) && t.Gauge is not null)));
        Assert.Equal(7, window.GetVisualDescendants().OfType<SkyIcon>().Count());
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Control>(), c => c.Name == "CloudStrip");      // #105: the keogram's ring shows the cloud
        Assert.DoesNotContain(gauges, g => g.Vertical);
        var nightBars = gauges.Where(g => !g.Vertical && model.Tiles.Any(t => ReferenceEquals(t.Gauge, g.Gauge))).ToList();
        Assert.Single(nightBars.Select(g => Math.Round(g.TranslatePoint(default, window)!.Value.X)).Distinct());   // one column (#102)
        Assert.Single(nightBars.Select(g => Math.Round(g.Bounds.Width)).Distinct());                                // one width, whatever the value's length
        Save(window, "conditions-weather-visual");

        model.IsNightMode = true;
        NightModeTests.AssertOnlyRedAndBlack(Save(window, "night-conditions-weather-visual"));
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-004")]
    public async Task Every_text_on_Today_is_at_least_12_px_and_reads_at_4_5_to_1_in_the_dark_theme()
    {
        var model = Create(weather: true, seeing: true);
        var window = await OpenConditionsAsync(model);

        // Contrast against the lightest card (#1E1E1E), the worst case on Today; opacity is taken through every ancestor (#103).
        static double Luminance(double r, double g, double b)
        {
            static double Channel(double c) => c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            return 0.2126 * Channel(r) + 0.7152 * Channel(g) + 0.0722 * Channel(b);
        }

        const double ground = 0x1E / 255.0;
        var failures = new List<string>();
        // Disabled controls are exempt from the contrast rule, as in WCAG.
        foreach (var text in window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.IsEffectivelyEnabled && !string.IsNullOrWhiteSpace(t.Text)))
        {
            var opacity = text.GetSelfAndVisualAncestors().OfType<Visual>().Aggregate(1.0, (o, v) => o * v.Opacity);
            if (text.Foreground is not Avalonia.Media.ISolidColorBrush { Color: var color })
                continue;
            var alpha = opacity * color.A / 255.0 * text.Foreground.Opacity;
            double Mix(byte c) => c / 255.0 * alpha + ground * (1 - alpha);
            var contrast = (Luminance(Mix(color.R), Mix(color.G), Mix(color.B)) + 0.05) / (Luminance(ground, ground, ground) + 0.05);
            if (text.FontSize < 12 || contrast < 4.5)
                failures.Add($"'{text.Text![..Math.Min(30, text.Text.Length)]}' {text.FontSize:0} px, {contrast:0.0}:1");
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures.Distinct()));
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-004")]
    public async Task The_three_signals_are_chips_side_by_side_in_the_top_bar()
    {
        // Owner, 2026-11-29: the favourability left the right panel for the top bar, one chip per signal after the title.
        var model = Create(weather: true, seeing: true);
        var window = await OpenConditionsAsync(model);

        var strips = window.GetVisualDescendants().OfType<SignalStrip>().Where(b => b.IsEffectivelyVisible).ToList();
        var at = strips.Select(b => b.TranslatePoint(default, window)!.Value).ToList();

        Assert.Equal(3, strips.Count);
        Assert.All(at, p => Assert.Equal(at[0].Y, p.Y, 1));                     // one row
        Assert.True(at[0].X < at[1].X && at[1].X < at[2].X);                     // left to right, in order
        Assert.All(strips, s => Assert.NotNull(s.GetVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Name == "HeaderStrip")));
        Assert.Empty(window.GetVisualDescendants().OfType<SignalBar>().Where(b => b.IsEffectivelyVisible));   // the full bars only in a chip's detail
        Save(window, "conditions-signals-chips");
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-004")]
    public async Task Today_shows_three_scored_signals_and_no_availability_strip_in_both_themes()
    {
        var model = Create(weather: true, seeing: true);
        var window = await OpenConditionsAsync(model);

        Assert.Equal(new[] { "Weather", "Seeing", "Target" }, model.Signals.Select(s => s.Label));
        Assert.All(model.Signals, s => Assert.NotNull(s.Value));
        // The chips in the top bar (2026-11-29): each score as a number with its strip of ten cells.
        Assert.Equal(3, window.GetVisualDescendants().OfType<SignalStrip>().Count(s => s.IsEffectivelyVisible));
        // The keogram beside the panel shows the night, so the strip under the signals is hidden on Today (owner, 2026-10-31).
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<AvailabilityBar>(), b => b.IsEffectivelyVisible);
        Save(window, "conditions-signals");

        model.IsNightMode = true;
        NightModeTests.AssertOnlyRedAndBlack(Save(window, "night-conditions-signals"));
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-004")]
    public async Task The_target_signal_and_the_strip_follow_the_selected_target()
    {
        var model = Create(weather: true);
        await OpenConditionsAsync(model);
        var first = model.Signals[2].Detail;

        model.SelectedPick = model.Picks!.Rows[1];

        Assert.NotEqual(first, model.Signals[2].Detail);
        Assert.StartsWith("NGC3031", model.Signals[2].Detail);
        Assert.Equal("Target", model.PickTargetSignal!.Label);
    }
    [AvaloniaFact]
    [Trait("Requirement", "COND-004")]
    public async Task Pick_shows_each_target_with_its_signal_and_strip_and_the_three_signals_of_the_selected_one()
    {
        var model = Create(weather: true, seeing: true);
        var window = await OpenConditionsAsync(model);
        window.FindControl<ListBox>("StageRail")!.Select("Pick");
        Dispatcher.UIThread.RunJobs();

        var bars = window.GetVisualDescendants().OfType<SignalBar>().Where(b => b.IsEffectivelyVisible).ToList();
        var strips = window.GetVisualDescendants().OfType<AvailabilityBar>().Where(b => b.IsEffectivelyVisible && b.Name != "MoonDistanceBar").ToList();
        Assert.Equal(model.Picks!.Rows.Count + 1, bars.Count);         // one per list row, and the Target signal of the selected one (#261)
        Assert.Equal(model.Picks.Rows.Count + 1, strips.Count);        // one slim strip per row, and the labelled one in the signals
        Assert.All(model.Picks.Rows, r => Assert.NotNull(r.Signal));
        // #113: the selected target's Moon distance through the night, while the Moon (80% lit, up until 02:50) could block it.
        Assert.Contains(window.GetVisualDescendants().OfType<AvailabilityBar>(), b => b.Name == "MoonDistanceBar" && b.IsEffectivelyVisible);
        Save(window, "pick-signals");

        model.IsNightMode = true;
        NightModeTests.AssertOnlyRedAndBlack(Save(window, "night-pick-signals"));
    }
    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task Frame_draws_the_sensor_and_the_target_and_marks_the_meridian_on_the_night_strip()
    {
        var model = Create(weather: true);
        var window = await OpenConditionsAsync(model);
        window.FindControl<ListBox>("StageRail")!.Select("Frame");
        Dispatcher.UIThread.RunJobs();

        // #295: with a Rig the frame is drawn on the picture's place (a plain sky without a survey image), not on the diagram.
        Assert.Contains(window.GetVisualDescendants().OfType<SurveyImageView>(), v => v.IsEffectivelyVisible && v.Bounds.Height > 0);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<FramingDiagram>(), d => d.IsEffectivelyVisible);
        Assert.NotNull(model.SurveyPlan?.Target);
        Assert.Equal(297, model.SelectedFrame!.FillPercent!.Value, 0);
        // #130: Framing has no night bar of its own any more; the meridian and the flip are in its detail lines.
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<AvailabilityBar>(), b => b.Name == "FrameAvailability");
        Assert.Equal(10, model.FillScore);
        var texts = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        Assert.Contains("8 / 10", texts);                                 // the fit the Score used: 85% for a mosaic-sized target (#115)
        Assert.Contains("297 %", texts);
        Assert.Contains("Single frame", texts);                           // #286: the mode large, the suggestion small under it
        Assert.Contains("a mosaic is suggested", texts);
        Save(window, "frame-signals");

        model.IsNightMode = true;
        NightModeTests.AssertOnlyRedAndBlack(Save(window, "night-frame-signals"));
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task Preflight_and_Export_show_a_signal_per_check_and_for_the_export()
    {
        var model = Create(weather: true);
        var window = await OpenConditionsAsync(model);

        window.FindControl<ListBox>("StageRail")!.Select("Preflight");
        Dispatcher.UIThread.RunJobs();
        var rows = model.SelectedPreflight!.Rows;
        Assert.Equal(model.SelectedPreflight.Report.Checks.Count, rows.Count);
        Assert.All(rows, r => Assert.Equal(r.Signal.Value is null, r.Signal.Level is null));
        var checks = window.GetVisualDescendants().OfType<ItemsControl>().Single(s => s.Name == "PreflightRows");
        Assert.Empty(checks.GetVisualDescendants().OfType<SignalBar>());   // #261: a mark and a short value per check, no meter
        Assert.Equal(rows.Count, checks.GetVisualDescendants().OfType<SignalMark>().Count(m => m.IsEffectivelyVisible));
        Assert.Contains(rows, r => r.Signal.Value is null);               // NINA filters are not checked without a NINA
        Save(window, "preflight-signals");

        window.FindControl<ListBox>("StageRail")!.Select("Export");
        Dispatcher.UIThread.RunJobs();
        // #131: whether the file can be written is a mark and words, not a 0 to 10 meter.
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "ExportPane").GetVisualDescendants().OfType<SignalBar>(), b => b.IsEffectivelyVisible);
        Assert.Contains(window.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "ExportPane").GetVisualDescendants().OfType<SignalMark>(), m => m.IsEffectivelyVisible);
        Save(window, "export-signals");

        model.IsNightMode = true;
        NightModeTests.AssertOnlyRedAndBlack(Save(window, "night-export-signals"));
        window.FindControl<ListBox>("StageRail")!.Select("Preflight");
        Dispatcher.UIThread.RunJobs();
        NightModeTests.AssertOnlyRedAndBlack(Save(window, "night-preflight-signals"));
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public void The_diagram_scale_fits_a_target_larger_than_the_sensor_and_a_small_one_alike()
    {
        var box = new Avalonia.Size(380, 200);
        var big = new FrameVisual(1.5, 1.0, 177.8, 69.7, new TrafficScore("Fit", 10, Planner.Engine.SignalLevel.Green, ""), 297, "Single frame", 0);
        var small = new FrameVisual(1.5, 1.0, 6.0, 3.0, new TrafficScore("Fit", 0, Planner.Engine.SignalLevel.Red, ""), 10, "Single frame", 0);

        var bigScale = FramingDiagram.ScaleFor(big, box);
        var smallScale = FramingDiagram.ScaleFor(small, box);

        Assert.True(177.8 / 60.0 * bigScale <= box.Width);              // the target ellipse fits across the box
        Assert.True(1.5 * smallScale <= box.Width && 1.0 * smallScale <= box.Height);   // the sensor fits for a small target
        Assert.True(bigScale < smallScale);                             // the big target shrinks the whole drawing
    }}
