using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.Controls;
using Planner.App.ViewModels;
using Planner.App.Views;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

/// <summary>Sky and Moon's Moon content (#200 to #206) in the window: the strip's Moon-free bracket, the month, the map and the weeks.</summary>
public sealed class SkyMoonAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    [AvaloniaFact]
    [Trait("Requirement", "COND-002")]
    public async Task Sky_and_Moon_shows_the_moon_free_window_the_month_ahead_the_map_and_the_weeks()
    {
        _data.WriteCatalogue();
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
        };
        var window = new MainWindow { DataContext = model, Width = 1400, Height = 2600 };
        window.Show();
        await model.RefreshAsync();
        await model.Today.AheadLoading;
        window.FindControl<ListBox>("StageRail")!.Select("Sky");
        Dispatcher.UIThread.RunJobs();

        Assert.StartsWith("Moon-free ", Named<TextBlock>(window, "MoonFreeText").Text);
        Assert.NotEmpty(Named<SkyStrip>(window, "NightStrip").MoonFree!);
        Assert.StartsWith("Day ", Named<TextBlock>(window, "MoonAgeLabel").Text);
        Assert.Equal(4, Named<ItemsControl>(window, "NextPhases").ItemCount);
        Assert.Contains(" km, ", Named<TextBlock>(window, "MoonDistanceLabel").Text);
        Assert.True(Named<SkyMapChart>(window, "SkyMap").IsEffectivelyVisible);

        // The weeks ahead arrive from the background: thirty nights, each with its Moon picture, and the twelve-week chart.
        var month = Named<ItemsControl>(window, "MonthAhead");
        Assert.Equal(MoonAhead.MonthNights, month.ItemCount);
        Assert.Equal(MoonAhead.MonthNights, month.GetVisualDescendants().OfType<MoonPicture>().Count());
        Assert.True(Named<DarkHoursChart>(window, "DarkHoursChart").IsEffectivelyVisible);
        Assert.Contains("h dark tonight", Named<TextBlock>(window, "DarkTrendText").Text);

        // Choosing a target puts its path on the map.
        model.SelectedPick = model.Picks!.Rows.First(p => p.Id == "NGC0224");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("NGC0224", Named<SkyMapChart>(window, "SkyMap").Map!.TargetName);

        var folder = Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots");
        Directory.CreateDirectory(folder);
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame was rendered");
        frame.Save(Path.Combine(folder, "sky-moon.png"));
    }

    /// <summary>
    /// The large Moon picture is drawn for the Moon's highest point in the dark, seen from the Site (#207, #208): its libration, its lit
    /// side and the features on the shadow line come from one engine frame, and the line beside it names the instant.
    /// </summary>
    [AvaloniaFact]
    [Trait("Requirement", "COND-009")]
    public async Task The_moon_picture_shows_libration_and_the_terminator_features_for_one_instant()
    {
        _data.WriteCatalogue();
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            // 2026-10-21: a waxing Moon past first quarter (about 70 % lit), up in the evening dark.
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
        };
        var window = new MainWindow { DataContext = model, Width = 1400, Height = 2600 };
        window.Show();
        await model.RefreshAsync();
        window.FindControl<ListBox>("StageRail")!.Select("Sky");
        Dispatcher.UIThread.RunJobs();

        var picture = Named<MoonPicture>(window, "MoonPhasePicture");
        var sky = model.Today.Sky!;
        Assert.NotNull(picture.View);
        Assert.Same(sky.MoonView, picture.View);
        Assert.Equal(sky.MoonView!.LitFraction, picture.Fraction, 9);
        Assert.NotEmpty(picture.Terminator!);
        Assert.True(picture.Terminator!.Count <= Planner.Engine.MoonFrame.MaxTerminatorFeatures);
        Assert.StartsWith("Drawn for ", sky.LibrationText);            // kept for the screen reader; no line under the picture (#388)
        Assert.Contains(picture.Terminator![0].Feature.Name, sky.MoonPictureName);
    }

    /// <summary>
    /// Moonlight through the dark (#209): at the zenith with no target picked, toward the picked target once one is; against a dark
    /// sky of 21.6 when the Site has no sky darkness. Shown only: picking changes the curve, not the plan.
    /// </summary>
    [AvaloniaFact]
    [Trait("Requirement", "COND-010")]
    public async Task Moonlight_follows_the_picked_target_and_says_it_is_approximate()
    {
        _data.WriteCatalogue();
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            // 2026-10-21: a waxing Moon about 70 % lit, up in the evening dark.
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
        };
        var window = new MainWindow { DataContext = model, Width = 1400, Height = 2600 };
        window.Show();
        await model.RefreshAsync();
        model.SelectedPick = null;
        window.FindControl<ListBox>("StageRail")!.Select("Sky");
        Dispatcher.UIThread.RunJobs();

        var chart = Named<MoonlightChart>(window, "MoonlightChart");
        Assert.True(chart.IsEffectivelyVisible);
        var curve = chart.Curve!;
        Assert.StartsWith("Moonlight at the zenith", curve.Title);
        Assert.Contains("approximate (within about 0.3 mag)", curve.Title);
        Assert.NotEmpty(curve.Segments);
        Assert.All(curve.Segments.SelectMany(s => s), p => Assert.InRange(p.Y, 0, 1));
        Assert.StartsWith("Brightest ", Named<TextBlock>(window, "MoonlightText").Text);

        var scores = model.Picks!.Rows.Select(r => r.Score).ToList();
        model.SelectedPick = model.Picks!.Rows.First(p => p.Id == "NGC0224");
        Dispatcher.UIThread.RunJobs();
        Assert.StartsWith("Moonlight toward NGC0224", Named<MoonlightChart>(window, "MoonlightChart").Curve!.Title);
        Assert.Equal(scores, model.Picks!.Rows.Select(r => r.Score));
    }

    /// <summary>Sky and Moon in each look and at a narrow width, with a horizon file, kept as pictures for review (UI-003).</summary>
    [AvaloniaTheory]
    [InlineData("dark", 1400)]
    [InlineData("light", 1400)]
    [InlineData("night", 1400)]
    [InlineData("narrow", 900)]
    [Trait("Requirement", "UI-003")]
    public async Task Sky_and_Moon_is_rendered_in_each_look_and_saved(string look, int width)
    {
        _data.WriteCatalogue();
        Directory.CreateDirectory(Path.Combine(_data.Folder, "horizons"));
        File.WriteAllText(Path.Combine(_data.Folder, "horizons", "home.json"), """
            { "schemaVersion": 1, "horizons": [ { "effectiveFrom": "2020-01-01", "points": [
              { "azimuth": 0, "altitude": 15 }, { "azimuth": 90, "altitude": 25 }, { "azimuth": 150, "altitude": 8 },
              { "azimuth": 220, "altitude": 12 }, { "azimuth": 270, "altitude": 35 }, { "azimuth": 360, "altitude": 15 } ] } ] }
            """);
        if (look == "light")
            File.WriteAllText(Path.Combine(_data.Folder, "app-settings.json"),
                """{ "settingsVersion": 2, "weatherOnStart": false, "seeingOnStart": false, "look": "light" }""");
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
        };
        var window = new MainWindow { DataContext = model, Width = width, Height = 2700 };
        window.Show();
        await model.RefreshAsync();
        await model.Today.AheadLoading;
        model.IsNightMode = look == "night";
        window.FindControl<ListBox>("StageRail")!.Select("Sky");
        Dispatcher.UIThread.RunJobs();

        var folder = Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots");
        Directory.CreateDirectory(folder);
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame was rendered");
        var path = Path.Combine(folder, $"sky-moon-{look}.png");
        frame.Save(path);
        Assert.True(new FileInfo(path).Length > 3000);
    }

    /// <summary>
    /// The Site's Stellarium photo fills the terrain under the horizon line on tonight's map (#224), through the same loader and
    /// mapping as Site; at night it is red alone.
    /// </summary>
    [AvaloniaFact]
    [Trait("Requirement", "UI-003")]
    public async Task The_map_shows_the_sites_photo_under_its_horizon_and_red_alone_at_night()
    {
        _data.WriteCatalogue();
        Directory.CreateDirectory(Path.Combine(_data.Folder, "horizons"));
        File.WriteAllText(Path.Combine(_data.Folder, "horizons", "home.json"), """
            { "schemaVersion": 1, "horizons": [ { "effectiveFrom": "2020-01-01", "points": [
              { "azimuth": 0, "altitude": 10 }, { "azimuth": 360, "altitude": 10 } ] } ] }
            """);
        // A green ground up to 20 degrees and a clear sky above it, 2 pixels to the degree from 45 down to -90.
        var landscape = Path.Combine(_data.Folder, "landscapes", "home");
        Directory.CreateDirectory(landscape);
        File.WriteAllText(Path.Combine(landscape, "landscape.ini"), """
            [landscape]
            name = Test photo
            type = spherical
            maptex = pano.png
            maptex_top = 45
            maptex_bottom = -90
            angle_rotatez = -90
            """);
        using (var photo = new SkiaSharp.SKBitmap(720, 270))
        {
            for (var y = 0; y < 270; y++)
                for (var x = 0; x < 720; x++)
                    photo.SetPixel(x, y, y < 50 ? SkiaSharp.SKColors.Transparent : new SkiaSharp.SKColor(20, 200, 40));
            using var file = File.Create(Path.Combine(landscape, "pano.png"));
            photo.Encode(file, SkiaSharp.SKEncodedImageFormat.Png, 100);
        }

        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
        };
        var window = new MainWindow { DataContext = model, Width = 1400, Height = 2700 };
        window.Show();
        await model.RefreshAsync();
        window.FindControl<ListBox>("StageRail")!.Select("Sky");
        Dispatcher.UIThread.RunJobs();
        var map = Named<SkyMapChart>(window, "SkyMap");
        Assert.Equal("Test photo", map.Landscape?.Name);

        async Task<SkiaSharp.SKColor> Ground(string name)
        {
            for (var i = 0; i < 20 && (map.Landscape is null || !map.HasPhoto); i++)
                await Task.Delay(100);
            Dispatcher.UIThread.RunJobs();
            var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame was rendered");
            var folder = Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, name + ".png");
            frame.Save(path);
            // South at 5 degrees: under the 10-degree horizon, where the photo is ground.
            var at = Avalonia.VisualExtensions.TranslatePoint(map, new Avalonia.Point(30 + (map.Bounds.Width - 30) / 2, 6 + (map.Bounds.Height - 24) * (1 - 5 / 90.0)), window)!.Value;
            using var image = SkiaSharp.SKBitmap.Decode(path);
            return image.GetPixel((int)at.X, (int)at.Y);
        }

        var day = await Ground("sky-moon-photo");
        Assert.True(day.Green > 150 && day.Red < 80, $"the ground is {day}, not the photo");

        model.IsNightMode = true;
        Dispatcher.UIThread.RunJobs();
        var night = await Ground("night-sky-moon-photo");
        Assert.True(map.HasPhoto);
        Assert.True(night.Red > 8 * Math.Max(night.Green, night.Blue), $"the ground at night is {night}");
        NightModeTests.AssertOnlyRedAndBlack(Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots", "night-sky-moon-photo.png"));
    }

    /// <summary>
    /// A chart drawn before it has its height, smaller than its labels, puts them at its edge instead of throwing: the Site page's
    /// horizon chart stopped the app at start-up that way.
    /// </summary>
    [AvaloniaFact]
    [Trait("Requirement", "UI-003")]
    public void Charts_draw_when_smaller_than_their_labels()
    {
        foreach (var chart in new Control[] { new HorizonChart(), new ReachChart(), new DarkYearChart(), new SkyMapChart(), new DarkHoursChart() })
        {
            chart.Width = 300;
            chart.Height = 10;
            var window = new Window { Content = chart, Width = 320, Height = 40 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(window.CaptureRenderedFrame());
            window.Close();
        }
    }
}
