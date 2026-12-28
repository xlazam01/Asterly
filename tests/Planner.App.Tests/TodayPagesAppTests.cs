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

/// <summary>Today's four sub-pages in the window (#109, ADR 0006): Weather, Sky and Moon, Week and Site.</summary>
public sealed class TodayPagesAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private sealed class Fixed(WeatherResult result) : IWeatherSource
    {
        public Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    private sealed class FixedSeeing(SeeingResult result) : ISeeingSource
    {
        public Task<SeeingResult> GetAsync(Site site, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    // Clear until 21:00Z, then cloud, a windy hour, rain and a damp morning: every level shows up somewhere.
    private static WeatherResult Forecast()
    {
        var hours = Enumerable.Range(0, 30).Select(h =>
        {
            var start = new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc).AddHours(h);
            var cloud = start < new DateTime(2026, 10, 21, 21, 0, 0, DateTimeKind.Utc) ? 5 : Math.Min(100, 5 + (start.Hour + 24 - 21) % 24 * 18);
            var rain = start.Day == 22 && start.Hour is 0 or 1 ? 1.2 : 0.0;
            var gust = start.Day == 21 && start.Hour is 19 ? 14.0 : 6.0;
            var dew = start.Day == 22 && start.Hour is 2 or 3 ? 4.0 : -1.0;
            return new HourlyConditions(start, cloud, 5, start.Day == 22 && start.Hour is 3 ? 97 : 60, 2, rain, gust, dew);
        }).ToList();
        return new WeatherResult(new ConditionsSnapshot(hours, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc)), null, MetNorwayClient.Attribution, false);
    }

    private sealed class FixedModels(ModelsResult result) : IModelsSource
    {
        public Task<ModelsResult> GetAsync(Site site, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    // The four models over the same 30 hours: two follow MET Norway's cloud, two say 60 % throughout.
    private static ModelsResult Models()
    {
        var met = Forecast().Snapshot!.Hours;
        var models = OpenMeteoClient.Models.Select((m, i) => new ModelForecast(m,
            met.Select(h => new ModelCloudHour(h.HourStartUtc, i < 2 ? h.CloudCoverPercent : 60, null, null, null)).ToList())).ToList();
        return new ModelsResult(new ModelsSnapshot(models, new DateTime(2026, 10, 21, 13, 30, 0, DateTimeKind.Utc)), null, OpenMeteoClient.Attribution, false);
    }

    private static SeeingResult Seeing()
    {
        var levels = new[] { 2, 1, 3, 6, 8, 5, 3, 2 };
        var points = levels.Select((l, i) => new SeeingPoint(
            new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc).AddHours(3 * i),
            new DateTime(2026, 10, 21, 15, 0, 0, DateTimeKind.Utc).AddHours(3 * i), l, l)).ToList();
        return new SeeingResult(new SeeingSnapshot(points, new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc)), null, SevenTimerClient.Attribution, false);
    }

    private MainViewModel Create(bool weather = true, bool models = false)
    {
        _data.WriteCatalogue();
        return new MainViewModel(new PlanService(new Fixed(Forecast()), seeing: new FixedSeeing(Seeing()), models: new FixedModels(Models())),
            _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
            UseWeather = weather,
            UseSeeing = weather,
            UseModels = models,
        };
    }

    private static async Task<(Views.MainWindow Window, ListBox Rail)> OpenAsync(MainViewModel model, bool night = false)
    {
        model.IsNightMode = night;
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        return (window, window.FindControl<ListBox>("StageRail")!);
    }

    private static IReadOnlyList<string> Texts(Window window) =>
        window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).Select(t => t.Text!).ToList();

    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static string Save(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame was rendered");
        var folder = Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name + ".png");
        frame.Save(path);
        return path;
    }

    private static readonly string[] Pages = { "Weather", "Sky", "Site" };

    [AvaloniaFact]
    [Trait("Requirement", "UI-003")]
    public async Task The_rail_shows_the_pages_indented_under_Today_and_the_right_panel_on_the_home_page_only_Site_keeps_its_panel_inside_the_page()
    {
        var model = Create();
        var (window, rail) = await OpenAsync(model);

        var items = rail.GetVisualDescendants().OfType<ListBoxItem>().Where(i => i.IsEffectivelyVisible).Select(i => (StageViewModel)i.DataContext!).ToList();
        Assert.Equal(new[] { "Today", "Weather", "Sky and Moon", "Site" }, items.Take(4).Select(s => s.Label));   // no Week page (#130)
        Assert.Equal(default, items[0].Indent);
        Assert.All(items.Skip(1).Take(3), s => Assert.Equal("Today", s.Group));
        Assert.All(items.Skip(1).Take(3), s => Assert.True(s.Indent.Left > 0));

        var panel = Named<Border>(window, "RightPanel");
        Assert.True(panel.IsEffectivelyVisible);
        foreach (var page in Pages)
        {
            rail.Select(page);
            Dispatcher.UIThread.RunJobs();
            // The window's right panel is Today's only. Site shows the site right now as the right column inside its own page (#386, one scroll),
            // and there is exactly one Site panel, so its devices and camera are opened once.
            Assert.False(panel.IsEffectivelyVisible);
            var sitePanels = window.GetVisualDescendants().OfType<Views.SitePanelView>().ToList();
            Assert.True(sitePanels.Count <= 1);
            Assert.Equal(page == "Site", sitePanels.Any(p => p.IsEffectivelyVisible));
            Assert.All(sitePanels, p => Assert.NotNull(p.FindAncestorOfType<Views.SiteView>()));
            Assert.False(window.GetVisualDescendants().OfType<Views.ConditionsView>().Single().IsEffectivelyVisible);
            Assert.True(Named<ItemsControl>(window, "TitleSignals").IsEffectivelyVisible);      // the favourability chips stay in the top bar on every page
        }
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-003")]
    public async Task Ctrl_1_to_8_follow_the_lines_of_the_rail()
    {
        var model = Create(weather: false);
        await OpenAsync(model);

        var expected = new[] { "Conditions", "Weather", "Sky", "Site", "Pick", "Projects", "Preflight", "Export" };
        for (var n = 1; n <= 8; n++)
        {
            model.SelectStageCommand.Execute(n.ToString());
            Assert.Equal(expected[n - 1], model.SelectedStage.Name);
        }
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-005")]
    public async Task Weather_shows_the_chapters_the_meteogram_the_margins_and_the_sources()
    {
        var model = Create();
        var (window, rail) = await OpenAsync(model);

        rail.Select("Weather");
        Dispatcher.UIThread.RunJobs();

        // #112: chapters on top, the meteogram as the page, the margins at the foot.
        var weather = model.Today.Weather!;
        Assert.NotEmpty(weather.Chapters);
        Assert.Equal(weather.Chapters.Count, Named<ItemsControl>(window, "WeatherChapters").ItemCount);
        Assert.True(Named<Controls.MeteogramView>(window, "NightMeteogram").IsEffectivelyVisible);
        Assert.True(weather.Meteogram!.Hours.Count >= 12);
        Assert.Equal(weather.Margins.Count, Named<ItemsControl>(window, "WeatherMargins").ItemCount);
        Assert.Contains("Gusts", weather.Margins.Select(m => m.Name));               // this forecast has gusts
        var texts = Texts(window);
        Assert.Contains(texts, t => t.StartsWith("Overcast") || t.StartsWith("Clear"));
        Assert.Contains("MET Norway: in use, issued 15:00, 1 h old", texts);
        Assert.Contains(texts, t => t.StartsWith("7Timer seeing: in use"));
        Assert.NotEmpty(model.Today.Weather.Seeing);
        Assert.DoesNotContain(texts, t => t.StartsWith("Night of Wed 21 Oct 2026"));   // the home page is hidden
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Requirement", "COND-010")]
    public async Task Weather_shows_the_other_models_agreement_with_the_open_meteo_credit_linked_only_when_they_are_on(bool on)
    {
        var model = Create(models: on);
        var (window, rail) = await OpenAsync(model);
        rail.Select("Weather");
        Dispatcher.UIThread.RunJobs();

        var credits = window.GetVisualDescendants().OfType<HyperlinkButton>().Where(b => b.Name is "MeteogramModelsCredit" or "WeekModelsCredit").ToList();
        Assert.Equal(2, credits.Count);
        Assert.All(credits, c => Assert.Equal(on, c.IsEffectivelyVisible));
        Assert.All(credits, c => Assert.Equal((OpenMeteoClient.Attribution, new Uri("https://open-meteo.com/")), ((string)c.Content!, c.NavigateUri)));
        Assert.Equal(on, model.Today.Weather!.Meteogram!.Models.Count > 0);
        // The verdict is MET Norway's either way.
        var other = Create(models: !on);
        await other.RefreshAsync();
        Assert.Equal(other.Conditions!.Verdict, model.Conditions!.Verdict);
        if (on)
            Save(window, "weather-models");
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-002")]
    public async Task Sky_and_Moon_shows_the_dark_window_the_stages_and_the_moon_near_the_selected_target()
    {
        var model = Create(weather: false);
        var (window, rail) = await OpenAsync(model);

        rail.Select("Sky");
        Dispatcher.UIThread.RunJobs();

        var texts = Texts(window);
        Assert.Contains("11.2 h dark, 19:09–06:24, broadband 10.0 h", texts);
        Assert.Contains("80 % lit, waxing gibbous", texts);
        Assert.Contains(texts, t => t.StartsWith($"{model.SelectedPick!.Id} ") && t.EndsWith("°"));   // #388: the closest approach is written on its bar

        // Selecting another target changes the line about the Moon.
        model.SelectedPick = model.Picks!.Rows[1];
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(Texts(window), t => t.StartsWith($"{model.Picks.Rows[1].Id} ") && t.EndsWith("°"));
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-002")]
    public async Task Site_shows_the_location_its_sky_and_horizon_and_links_to_the_editor_in_Settings()
    {
        var model = Create(weather: false);
        var (window, rail) = await OpenAsync(model);

        rail.Select("Site");
        Dispatcher.UIThread.RunJobs();

        var texts = Texts(window);
        Assert.Contains("50.0755° N, 14.4378° E", texts);
        Assert.Contains("30° flat", texts);                                  // #388: the Limit row is a value
        Assert.Contains("not set", texts);
        Assert.Contains("50 % of the sky is above the limit", texts);
        Assert.Equal(new[] { "clears −9°", "6 h from +4°", "never sets +70°" }, model.Today.Site!.ReachTicks.Select(t => t.Label));   // named lines on the chart
        Assert.True(Named<Controls.SkyDome>(window, "SiteDome").IsEffectivelyVisible);
        Assert.True(Named<Controls.ReachChart>(window, "SiteReach").IsEffectivelyVisible);
        Assert.Equal(30.0, Named<Controls.HorizonChart>(window, "SiteHorizon").Minimum);
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-002")]
    public async Task Site_shows_the_all_sky_circle_with_the_dome_to_its_right_and_a_button_to_the_cameras_web_page()
    {
        // #449: without an all-sky camera the dome stands beside Declination reach, as before, and there is no button.
        var model = Create(weather: false);
        var (window, rail) = await OpenAsync(model);
        rail.Select("Site");
        Dispatcher.UIThread.RunJobs();
        var split = Named<Controls.AdaptiveSplit>(window, "SiteDomeSplit");
        var dome = Named<Controls.CollapsibleCard>(window, "SiteDomeCard");
        var reach = Named<Controls.CollapsibleCard>(window, "SiteReachCard");
        Assert.Same(split, reach.Parent);
        Assert.False(window.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "AllSkyWebPage" && b.IsEffectivelyVisible));
        window.Close();

        var home = Planner.Data.SiteFile.Load(_data.Folder, "home");
        Planner.Data.SiteFile.Write(_data.Folder, home with
        {
            Devices = new[] { new SiteDevice(SiteDeviceRole.AllSky, "All-sky camera", "indi-allsky", "192.0.2.158", null, Source.Manual) },
        }, create: false);
        model = Create(weather: false);
        (window, rail) = await OpenAsync(model);
        window.Width = 2200;
        rail.Select("Site");
        Dispatcher.UIThread.RunJobs();

        split = Named<Controls.AdaptiveSplit>(window, "SiteDomeSplit");
        dome = Named<Controls.CollapsibleCard>(window, "SiteDomeCard");
        reach = Named<Controls.CollapsibleCard>(window, "SiteReachCard");
        var allSky = Named<ContentControl>(window, "AllSkyCard");
        Assert.Same(split, allSky.Parent);
        Assert.NotSame(split, reach.Parent);                                  // Declination reach moved below
        var picture = Named<Controls.DevicePictureView>(window, "AllSkyPicture");
        Assert.Equal(SkyCircle.Auto, picture.Circle);
        Assert.False(split.IsStacked);
        Assert.True(dome.Bounds.Left > allSky.Bounds.Right);                  // the dome to the right
        Assert.Equal(allSky.Bounds.Width, dome.Bounds.Width, 1);              // half and half (owner, 2026-11-30)
        Assert.Equal(allSky.Bounds.Height, dome.Bounds.Height, 1);            // the same height
        Assert.Equal(dome.Bounds.Height, allSky.DesiredSize.Height, 1);       // the picture's card is as tall as the dome's, not stretched to it

        var opened = new List<string>();
        var open = PictureDeviceViewModel.OpenUrl;
        PictureDeviceViewModel.OpenUrl = opened.Add;
        try
        {
            var button = Named<Button>(window, "AllSkyWebPage");
            Assert.True(button.IsEffectivelyVisible);
            button.Command!.Execute(null);
        }
        finally
        {
            PictureDeviceViewModel.OpenUrl = open;
        }
        Assert.Equal(new[] { "https://192.0.2.158/indi-allsky/" }, opened);
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-002")]
    public async Task Choosing_another_site_plans_for_it_without_F5()
    {
        Directory.CreateDirectory(Path.Combine(_data.Folder, "sites"));
        File.WriteAllText(Path.Combine(_data.Folder, "sites", "south.json"), """
            { "schemaVersion": 1, "name": "south", "latitude": 40, "longitude": 14.4378, "elevationM": 250, "timeZone": "Europe/Prague" }
            """);
        var model = Create(weather: false);
        var (window, rail) = await OpenAsync(model);
        rail.Select("Site");
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("50.0755° N, 14.4378° E", Texts(window));

        Named<ComboBox>(window, "SiteChoice").SelectedItem = "south";   // as the owner picks it in the sidebar (#221)
        await model.SiteChangePlanning;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("south", model.Today.Site!.Name);
        Assert.Contains("40° N, 14.4378° E", Texts(window));
        Assert.DoesNotContain("50.0755° N, 14.4378° E", Texts(window));
    }

    [AvaloniaFact]
    [Trait("Requirement", "PICK-006")]
    public async Task Site_compares_with_a_second_site_on_the_horizon_strip_and_shows_the_year()
    {
        Directory.CreateDirectory(Path.Combine(_data.Folder, "sites"));
        File.WriteAllText(Path.Combine(_data.Folder, "sites", "south.json"), """
            { "schemaVersion": 1, "name": "south", "latitude": 40, "longitude": 14.4378, "elevationM": 250, "timeZone": "Europe/Prague" }
            """);
        var model = Create(weather: false);
        var (window, rail) = await OpenAsync(model);
        rail.Select("Site");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new[] { "none", "south" }, model.Today.CompareChoices);
        Assert.True(Named<ComboBox>(window, "SiteCompareChoice").IsEffectivelyVisible);
        Assert.DoesNotContain(Texts(window), t => t.StartsWith("Tonight in the dark"));     // the cost card is gone (owner, 2026-11-01)
        Assert.True(Named<Controls.DarkYearChart>(window, "SiteYear").IsEffectivelyVisible);

        model.Today.CompareWith = "south";
        Dispatcher.UIThread.RunJobs();

        Assert.Same(model.Today.Comparison, Named<Controls.HorizonChart>(window, "SiteHorizon").Comparison);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-004")]
    public async Task Every_page_of_Today_draws_only_red_on_black_at_night()
    {
        var model = Create();
        var (window, rail) = await OpenAsync(model, night: true);

        foreach (var page in Pages)
        {
            rail.Select(page);
            NightModeTests.AssertOnlyRedAndBlack(Save(window, "night-today-" + page.ToLowerInvariant()));
        }
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-003")]
    public async Task Screenshots_of_the_four_pages_are_saved()
    {
        var model = Create();
        var (window, rail) = await OpenAsync(model);

        foreach (var page in Pages)
        {
            rail.Select(page);
            var path = Save(window, "today-" + page.ToLowerInvariant());
            Assert.True(new FileInfo(path).Length > 3000);
        }
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-005")]
    public async Task Pointing_at_an_hour_of_the_meteogram_reads_out_all_of_its_values()
    {
        var model = Create();
        var (window, rail) = await OpenAsync(model);
        rail.Select("Weather");
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();

        var chart = Named<Controls.MeteogramView>(window, "NightMeteogram");
        var readout = Named<TextBlock>(window, "MeteogramReadout");
        Assert.True(string.IsNullOrEmpty(readout.Text));                         // no prompt while nothing is pointed at (owner, 2026-10-31)

        var hour = model.Today.Weather!.Meteogram!.Hours.First(h => h.From > 0.4);
        var x = 96 + (hour.From + hour.To) / 2 * (chart.Bounds.Width - 96 - 8);
        var at = Avalonia.VisualExtensions.TranslatePoint(chart, new Avalonia.Point(x, 60), window)!.Value;
        window.MouseMove(at);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(hour.Readout, readout.Text);
        Assert.Contains("cloud", readout.Text);
        Assert.Contains("wind", readout.Text);
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-005")]
    public async Task Sky_and_Moon_uses_the_width_names_its_lanes_and_links_the_sky_darkness_to_Settings()
    {
        var model = Create();
        var (window, rail) = await OpenAsync(model);
        rail.Select("Sky");
        window.Width = 2560;
        window.Height = 1400;
        for (var i = 0; i < 4; i++)
            Dispatcher.UIThread.RunJobs();

        // Owner, 2026-10-31: no heading of its own and no explanation lines; the strip's lanes are named and the limit sits at the bar.
        var texts = Texts(window);
        Assert.DoesNotContain(texts, t => t.StartsWith("The lower bar") || t.StartsWith("The tick"));
        Assert.DoesNotContain(texts, t => t.StartsWith("The month ahead:") || t.StartsWith("Dark hours over the next 12 weeks"));   // #225
        Assert.Equal(1, texts.Count(t => t == "Sky and Moon"));                           // the rail only, not a page heading
        Assert.Contains("Moon", texts);
        Assert.Contains("43° limit tonight", texts);   // the night's Moon avoidance angle (#250)
        var strip = Named<Controls.SkyStrip>(window, "NightStrip");
        Assert.True(strip.Bounds.Width > 1800, $"the strip is {strip.Bounds.Width:0} px wide at 2560");
        Assert.NotEmpty(strip.Moon!);

        // The Moon as it is tonight, large: 80 % lit and waxing on the test night, so lit on the right; night mode keeps only red.
        var moon = Named<Controls.MoonPicture>(window, "MoonPhasePicture");
        Assert.Equal(0.8, moon.Fraction, 1);
        Assert.False(moon.Waning);
        Assert.True(moon.Bounds.Width >= 240, $"the Moon is {moon.Bounds.Width:0} px");
        // #223: centred against the block of rows beside it.
        var rows = ((Grid)moon.Parent!).Children.OfType<StackPanel>().Single();
        Assert.True(Math.Abs(moon.Bounds.Center.Y - rows.Bounds.Center.Y) < 2, $"the Moon centre is at {moon.Bounds.Center.Y:0}, the rows' at {rows.Bounds.Center.Y:0}");
        model.IsNightMode = true;
        NightModeTests.AssertOnlyRedAndBlack(Save(window, "night-sky-moon-picture"));
        model.IsNightMode = false;
        Save(window, "sky-moon-picture");
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-005")]
    public void The_Moon_picture_lights_the_side_the_Sun_is_on()
    {
        // Waxing: lit from the right; waning: from the left. At 80 % the terminator lies 59 units left of the centre for waxing.
        var waxing = Controls.MoonPicture.Lit(0.8, waning: false);
        Assert.True(waxing.FillContains(new Avalonia.Point(80, 0)) && waxing.FillContains(new Avalonia.Point(-50, 0)));
        Assert.False(waxing.FillContains(new Avalonia.Point(-80, 0)));
        var waning = Controls.MoonPicture.Lit(0.3, waning: true);
        Assert.True(waning.FillContains(new Avalonia.Point(-80, 0)));
        Assert.False(waning.FillContains(new Avalonia.Point(0, 0)) || waning.FillContains(new Avalonia.Point(80, 0)));
    }

    [AvaloniaTheory]
    [InlineData(1100, 680)]
    [InlineData(1440, 900)]
    [InlineData(2560, 1400)]
    [Trait("Requirement", "COND-005")]
    public async Task Weather_puts_the_meteogram_first_across_the_page_and_the_chapters_beside_the_limits_when_wide(double width, double height)
    {
        var model = Create();
        var (window, rail) = await OpenAsync(model);
        rail.Select("Weather");
        window.Width = width;
        window.Height = height;
        for (var i = 0; i < 4; i++)
            Dispatcher.UIThread.RunJobs();

        // Owner, 2026-10-31: the chart first and as wide as the page; no page heading and no legend lines under the chart.
        var chart = Named<Controls.MeteogramView>(window, "NightMeteogram");
        var chapters = Named<ItemsControl>(window, "WeatherChapters");
        var limits = Named<ItemsControl>(window, "WeatherMargins");
        double Top(Avalonia.Visual v) => Avalonia.VisualExtensions.TranslatePoint(v, default, window)!.Value.Y;
        double Left(Avalonia.Visual v) => Avalonia.VisualExtensions.TranslatePoint(v, default, window)!.Value.X;
        Assert.True(Top(chart) < Top(chapters) && Top(chart) < Top(limits), "the meteogram is not first");
        var page = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.GetVisualDescendants().Contains(chart));
        Assert.True(chart.Bounds.Width > page.Viewport.Width - 80, $"the meteogram is {chart.Bounds.Width:0} px of {page.Viewport.Width:0}");
        var texts = Texts(window);
        Assert.DoesNotContain("Weather through the night", texts);
        Assert.DoesNotContain(texts, t => t.StartsWith("Solid line") || t.StartsWith("Point at an hour"));

        // Side by side when the page is wide; under each other when not.
        if (width >= 1440)
            Assert.True(Left(limits) > Left(chapters) + chapters.Bounds.Width - 1 && Math.Abs(Top(limits) - Top(chapters)) < 40, "the limits are not beside the chapters");
        else
            Assert.True(Top(limits) > Top(chapters) + chapters.Bounds.Height - 1, "the limits are not under the chapters");
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-004")]
    public async Task Weather_shows_the_week_ahead_under_tonight_with_a_row_per_night_of_the_week_strip()
    {
        var model = Create();
        var (window, rail) = await OpenAsync(model);
        rail.Select("Weather");
        Dispatcher.UIThread.RunJobs();

        // #235: the same nights as the week strip, tonight's with its cloud strip (this forecast reaches only tonight).
        Assert.True(model.HasWeekStrips);
        Assert.Equal(model.WeekNights.Count, Named<ItemsControl>(window, "WeekAhead").ItemCount);
        Assert.Contains(window.GetVisualDescendants().OfType<Controls.NightStripView>(), v => v.Strip is not null);
        Assert.Contains(Texts(window), t => t.StartsWith("cloud up to "));
    }
}
