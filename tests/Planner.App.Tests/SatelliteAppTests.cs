using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Weather;
using SkiaSharp;

namespace Planner.App.Tests;

/// <summary>
/// The satellite (#457) in the window, against a fake EUMETView: the loop and the cloud mask are asked while Today is shown (since
/// 2026-11-29; Weather asks nothing), nothing with the MET Norway forecast off; the check becomes Today's "Sky now" signal; another loop is fetched only when it is chosen.
/// </summary>
public sealed class SatelliteAppTests : IDisposable
{
    private readonly TestData _data = new();
    private readonly string _frames = Directory.CreateTempSubdirectory("asterly-sat-app-").FullName;

    public void Dispose()
    {
        _data.Dispose();
        Directory.Delete(_frames, recursive: true);
    }

    /// <summary>Keeps a real PNG for each picture it is asked for and counts the requests; nothing leaves the process.</summary>
    private sealed class FakeSatellite(string folder, double cloud) : ISatelliteSource
    {
        public List<string> Asked { get; } = new();

        private static string Name(string layers, SatelliteBox box, DateTime? time) =>
            $"{layers.Replace(':', '-').Replace(',', '-')}_{box.Key}_{time:yyyyMMddHHmm}.png";

        public string? Cached(string layers, SatelliteBox box, DateTime? timeUtc)
        {
            var path = Path.Combine(folder, Name(layers, box, timeUtc));
            return File.Exists(path) ? path : null;
        }

        public Task<(DateTime? Latest, string? Problem)> LatestAsync(SatelliteLayer layer, CancellationToken cancellationToken = default)
        {
            Asked.Add(layer.Name + " times");
            // TestData.Now is 14:00 UTC: the newest frames are 30 and 15 minutes old.
            var latest = layer == SatelliteLayer.CloudMask ? new DateTime(2026, 10, 21, 13, 45, 0, DateTimeKind.Utc) : new DateTime(2026, 10, 21, 13, 30, 0, DateTimeKind.Utc);
            return Task.FromResult<(DateTime?, string?)>((latest, null));
        }

        public Task<(string? Path, string? Problem)> GetAsync(string layers, SatelliteBox box, DateTime? timeUtc, bool transparent, CancellationToken cancellationToken = default)
        {
            Asked.Add(layers);
            var path = Path.Combine(folder, Name(layers, box, timeUtc));
            using var bitmap = new SKBitmap(box.Width, box.Height);
            if (layers == SatelliteLayer.CloudMask.Name)
                bitmap.Erase(cloud > 0.5 ? SKColors.White : new SKColor(0, 192, 0));
            else if (transparent)
            {
                bitmap.Erase(SKColors.Transparent);
                for (var x = 0; x < box.Width; x++)
                    bitmap.SetPixel(x, box.Height / 3, SKColors.Black);
            }
            else
                for (var y = 0; y < box.Height; y++)
                    for (var x = 0; x < box.Width; x++)
                        bitmap.SetPixel(x, y, new SKColor((byte)(x * 255 / box.Width), (byte)(y * 255 / box.Height), 200));
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(path, data.ToArray());
            return Task.FromResult<(string?, string?)>((path, null));
        }
    }

    /// <summary>A forecast of 10 % cloud every hour, so the check has MET Norway's hour to compare with; nothing leaves the process.</summary>
    private sealed class ClearForecast : IWeatherSource
    {
        public Task<WeatherResult> GetAsync(Engine.Site site, CancellationToken cancellationToken = default)
        {
            var hours = Enumerable.Range(0, 3 * 24).Select(h =>
                new Engine.HourlyConditions(new DateTime(2026, 10, 21, 8, 0, 0, DateTimeKind.Utc).AddHours(h), 10, 5, 60, 2)).ToList();
            return Task.FromResult(new WeatherResult(new Engine.ConditionsSnapshot(hours, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc)),
                null, MetNorwayClient.Attribution, false));
        }
    }

    /// <summary>
    /// The satellite follows the MET Norway switch (owner, 2026-11-28), not Sky pictures: Sky pictures is Offline here in every case,
    /// as on the owner's machine.
    /// </summary>
    private (MainViewModel Model, FakeSatellite Satellite) Create(bool weather, double cloud = 0.9)
    {
        _data.WriteCatalogue();
        var satellite = new FakeSatellite(_frames, cloud);
        var model = new MainViewModel(new PlanService(new ClearForecast()), _data.Folder, _data.Catalogue, () => TestData.Now, satellite: satellite)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
            UseSeeing = false,
            UseModels = false,
            UseWeather = weather,
        };
        model.SkyMode = AppSettings.SkyOfflineMode;
        return (model, satellite);
    }

    private static async Task<(Views.MainWindow Window, ListBox Rail)> OpenAsync(MainViewModel model, bool night = false)
    {
        model.IsNightMode = night;
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        await model.Satellite.SpotLoading;
        await model.Satellite.LoopLoading;
        Dispatcher.UIThread.RunJobs();
        return (window, window.FindControl<ListBox>("StageRail")!);
    }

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

    [AvaloniaFact]
    [Trait("Requirement", "SAT-002")]
    public async Task On_Today_the_loop_its_borders_and_the_cloud_mask_are_asked_and_Weather_asks_nothing()
    {
        var (model, satellite) = Create(weather: true);
        var (window, rail) = await OpenAsync(model);

        // Today (owner, 2026-11-29): the loop with its borders, and the cloud mask's hour (13:45 back to 12:45) for the check.
        Assert.Contains(SatelliteWms.Borders, satellite.Asked);
        Assert.Equal(19, satellite.Asked.Count(a => a == SatelliteLayer.GeoColour.Name));   // three hours every ten minutes
        Assert.Equal(5, satellite.Asked.Count(a => a == SatelliteLayer.CloudMask.Name));
        Assert.DoesNotContain(satellite.Asked, a => a == SatelliteLayer.Fog.Name);
        Assert.Equal(18, model.Satellite.Index);                                            // the newest frame first
        Assert.Equal("15:30 · 30 min ago", model.Satellite.FrameLabel);                     // Prague is UTC+2 on 21 October
        Assert.NotNull(model.Satellite.BordersPath);
        var loop = Named<Controls.SatelliteLoopView>(window, "SatelliteLoop");
        loop.BringIntoView();
        Assert.True(loop.IsEffectivelyVisible);
        Save(window, "today-satellite");

        // Weather no longer has the card, and showing it asks nothing.
        satellite.Asked.Clear();
        rail.Select("Weather");
        Dispatcher.UIThread.RunJobs();
        await model.Satellite.LoopLoading;
        Assert.Empty(satellite.Asked);
        Assert.False(model.Satellite.LoopActive);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Controls.SatelliteLoopView>(), c => c.IsEffectivelyVisible);

        rail.Select("Conditions");
        Dispatcher.UIThread.RunJobs();
        await model.Satellite.LoopLoading;
        Assert.Single(satellite.Asked, a => a == "mtg_fd:rgb_geocolour times");             // back on Today: the times, every frame kept

        // The other loop only when it is chosen.
        satellite.Asked.Clear();
        Named<ToggleButton>(window, "SatelliteFog").Command!.Execute("fog");
        await model.Satellite.LoopLoading;
        Assert.Equal(19, satellite.Asked.Count(a => a == SatelliteLayer.Fog.Name));
        Assert.True(model.Satellite.IsFog);

        // Leaving Weather stops the loop's fetching; the player steps through the frames and holds the newest.
        model.Satellite.Index = 0;
        model.Satellite.Step();
        Assert.Equal(1, model.Satellite.Index);
    }

    [AvaloniaFact]
    [Trait("Requirement", "SAT-002")]
    public async Task With_the_forecast_off_nothing_is_asked_and_the_card_says_no_picture_is_kept()
    {
        var (model, satellite) = Create(weather: false);
        var (window, _) = await OpenAsync(model);

        Assert.Empty(satellite.Asked);
        Assert.False(model.Satellite.HasFrames);
        Assert.Null(model.Satellite.Check);
        Assert.DoesNotContain(model.Signals, s => s.Label == "Sky now");
        Assert.True(Named<Controls.SatelliteLoopView>(window, "SatelliteLoop").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    [Trait("Requirement", "SAT-005")]
    public async Task The_satellites_cloud_becomes_Todays_sky_now_signal_and_the_card_says_it()
    {
        var (model, _) = Create(weather: true, cloud: 0.9);
        var (window, _) = await OpenAsync(model);

        var sky = Assert.Single(model.Signals, s => s.Label == "Sky now");
        Assert.Equal(0, sky.Value);
        Assert.Equal(Engine.SignalLevel.Red, sky.Level);
        Assert.Equal("satellite 100 % cloud, 15 min ago, steady; forecast said clear", sky.Detail);
        Assert.Equal("Satellite 15:45 (15 min ago): 100 % cloud within 20 km, steady. Forecast 10 %, clear: they disagree.", model.Satellite.CheckText);

        Assert.Equal(model.Satellite.CheckText, Named<TextBlock>(window, "SatelliteCheck").Text);
        Save(window, "today-satellite-check");
    }

    [AvaloniaFact]
    [Trait("Requirement", "SAT-002")]
    public async Task At_night_the_loop_is_drawn_in_red()
    {
        var (model, _) = Create(weather: true);
        var (window, _) = await OpenAsync(model, night: true);
        model.Satellite.Playing = false;

        // The card sits in Today's right panel under the favourability: bring the loop into view before looking at it.
        var loop = Named<Controls.SatelliteLoopView>(window, "SatelliteLoop");
        loop.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        var path = Save(window, "today-satellite-night");
        using var shot = SKBitmap.Decode(path);
        // Low on the visible part of the loop, right of the Site: the test picture is bright there (red and green high).
        var top = loop.TranslatePoint(new Avalonia.Point(0, 0), window)!.Value;
        var at = new Avalonia.Point(top.X + loop.Bounds.Width * 0.8, Math.Min(top.Y + loop.Bounds.Height * 0.85, window.Bounds.Height - 60));
        var (px, py) = ((int)(at.X * shot.Width / window.Bounds.Width), (int)(at.Y * shot.Height / window.Bounds.Height));
        Assert.InRange(px, 0, shot.Width - 1);
        Assert.InRange(py, 0, shot.Height - 1);
        var pixel = shot.GetPixel(px, py);
        Assert.True(pixel.Red > 40, $"red {pixel}");
        Assert.True(pixel.Green <= 6 && pixel.Blue <= 6, $"green or blue {pixel}");
    }

    [AvaloniaFact]
    [Trait("Requirement", "SAT-002")]
    public async Task The_right_panel_lays_out_at_every_window_height_without_a_layout_loop()
    {
        // 2026-11-29: Asterly stopped with "Infinite layout loop detected" on the owner's screen. The loop's height followed the panel's
        // width, so near the height where the panel's scroll bar comes and goes, the bar narrowed the panel, the loop got shorter, the
        // bar went, and round again. Every height from 600 to 1200 px is laid out here, at two widths.
        var (model, _) = Create(weather: true);
        var (window, _) = await OpenAsync(model);
        foreach (var width in new[] { 1280, 1600 })
            for (var height = 600; height <= 1200; height++)
            {
                window.Width = width;
                window.Height = height;
                Dispatcher.UIThread.RunJobs();
                window.CaptureRenderedFrame();
            }

        // The loop's height never follows the panel's width, so the scroll bar cannot feed back into it.
        var loop = Named<Controls.SatelliteLoopView>(window, "SatelliteLoop");
        var heights = new List<double>();
        foreach (var width in new[] { 1100, 1440, 1900 })
        {
            window.Width = width;
            Dispatcher.UIThread.RunJobs();
            heights.Add(loop.Bounds.Height);
        }

        Assert.All(heights, h => Assert.Equal(280, h));
    }

    [AvaloniaFact]
    [Trait("Requirement", "SAT-005")]
    public async Task Todays_favourability_is_a_row_of_chips_in_the_top_bar_and_a_chip_opens_its_detail()
    {
        // Owner, 2026-11-29: the favourability moved from the right panel to the top bar, right after the title, so The night and the
        // satellite keep the panel. One chip per signal, Sky now last; a click opens the detail the card used to show.
        var (model, _) = Create(weather: true, cloud: 0.9);
        var (window, _) = await OpenAsync(model);

        var chips = Named<ItemsControl>(window, "TitleSignals");
        Assert.True(chips.IsEffectivelyVisible);
        Assert.NotNull(chips.GetVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Name == "HeaderStrip"));
        var buttons = chips.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("signalChip")).ToList();
        Assert.Equal(model.Signals.Select(s => s.Label), buttons.Select(b => AutomationProperties.GetName(b)));
        Assert.Equal("Sky now", AutomationProperties.GetName(buttons[^1]));
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Controls.CollapsibleCard>(), c => c.CardId == "today.signals");

        buttons[^1].Flyout!.ShowAt(buttons[^1]);
        Dispatcher.UIThread.RunJobs();
        Assert.True(((Avalonia.Controls.Primitives.PopupFlyoutBase)buttons[^1].Flyout!).IsOpen);
        Save(window, "today-favourability-chips");
    }
}
