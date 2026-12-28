using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using SkiaSharp;

namespace Planner.App.Tests;

/// <summary>
/// The Site map (#218) in the window, against a fake tile source: tiles are asked only for the map in view, while the Site page is
/// shown and Asterly is online; offline it draws the cache only, or the placeholder with the Site's mark; Reload map asks again.
/// </summary>
public sealed class SiteMapAppTests : IDisposable
{
    private readonly TestData _data = new();
    private readonly string _tiles = Directory.CreateTempSubdirectory("asterly-map-app-").FullName;

    public void Dispose()
    {
        _data.Dispose();
        Directory.Delete(_tiles, recursive: true);
    }

    /// <summary>Keeps a real 256 px PNG for each tile it is asked for and counts the requests; nothing leaves the process.</summary>
    private sealed class FakeTiles(string folder) : IMapTileSource
    {
        public List<(MapTile Tile, bool Revalidate)> Asked { get; } = new();

        private string PathOf(MapTile tile) => Path.Combine(folder, tile.CacheName);

        public string? Cached(MapTile tile) => File.Exists(PathOf(tile)) ? PathOf(tile) : null;

        public void Keep(MapTile tile)
        {
            using var bitmap = new SKBitmap(256, 256);
            bitmap.Erase(new SKColor(120, 200, 120));
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(PathOf(tile), data.ToArray());
        }

        public Task<(string? Path, string? Problem)> GetAsync(MapTile tile, bool revalidate = false, CancellationToken cancellationToken = default)
        {
            Asked.Add((tile, revalidate));
            if (Cached(tile) is null)
                Keep(tile);
            return Task.FromResult<(string?, string?)>((PathOf(tile), null));
        }
    }

    private (MainViewModel Model, FakeTiles Tiles) Create(bool online)
    {
        _data.WriteCatalogue();
        var tiles = new FakeTiles(_tiles);
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now, mapTiles: tiles)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
            UseWeather = false,
            UseSeeing = false,
        };
        model.SkyMode = online ? AppSettings.SkyCached : AppSettings.SkyOfflineMode;
        return (model, tiles);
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
    [Trait("Requirement", "MAP-001")]
    public async Task Tiles_are_asked_only_for_the_map_in_view_while_the_Site_page_is_shown()
    {
        var (model, tiles) = Create(online: true);
        var (window, rail) = await OpenAsync(model);
        Assert.Empty(tiles.Asked);                                        // Today is shown, not Site

        rail.Select("Site");
        Dispatcher.UIThread.RunJobs();
        await model.Today.MapLoading;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(model.Today.Map!.Tiles, tiles.Asked.Select(a => a.Tile));
        Assert.All(tiles.Asked, a => Assert.Equal(SiteMap.DefaultZoom, a.Tile.Zoom));
        Assert.All(model.Today.MapPaths, p => Assert.NotNull(p));
        Assert.True(Named<Controls.SiteMapView>(window, "SiteMapView").IsEffectivelyVisible);
        Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), b => b.Name == "LoadMapButton");

        // Another zoom only when it is picked: then its nine tiles, and nothing at the third zoom.
        tiles.Asked.Clear();
        Named<Button>(window, "MapZoomInButton").Command!.Execute(null);
        await model.Today.MapLoading;
        Assert.Equal(16, model.Today.MapZoom);
        Assert.Equal(9, tiles.Asked.Count);
        Assert.All(tiles.Asked, a => Assert.Equal(16, a.Tile.Zoom));
        Assert.False(model.Today.CanZoomIn);
        Save(window, "site-map-tiles");
    }

    [AvaloniaFact]
    [Trait("Requirement", "MAP-004")]
    public async Task Offline_the_map_asks_nothing_and_draws_what_is_kept_or_the_placeholder()
    {
        var (model, tiles) = Create(online: false);
        var (window, rail) = await OpenAsync(model);
        rail.Select("Site");
        Dispatcher.UIThread.RunJobs();
        await model.Today.MapLoading;

        Assert.Empty(tiles.Asked);
        Assert.All(model.Today.MapPaths, p => Assert.Null(p));
        Assert.True(Named<Controls.SiteMapView>(window, "SiteMapView").IsEffectivelyVisible);   // the placeholder with the Site's mark
        Save(window, "site-map-placeholder");

        foreach (var tile in model.Today.Map!.Tiles)
            tiles.Keep(tile);
        model.Today.RefreshMap();
        await model.Today.MapLoading;

        Assert.Empty(tiles.Asked);
        Assert.All(model.Today.MapPaths, p => Assert.NotNull(p));
    }

    [AvaloniaFact]
    [Trait("Requirement", "MAP-004")]
    public async Task At_night_the_map_is_drawn_from_the_cache_in_red()
    {
        var (model, tiles) = Create(online: false);
        var (window, rail) = await OpenAsync(model, night: true);
        foreach (var tile in model.Today.Map!.Tiles)
            tiles.Keep(tile);
        model.Today.RefreshMap();
        rail.Select("Site");
        Dispatcher.UIThread.RunJobs();

        var path = Save(window, "site-map-night");
        using var shot = SKBitmap.Decode(path);
        var map = Named<Controls.SiteMapView>(window, "SiteMapView");
        var at = map.TranslatePoint(new Avalonia.Point(40, 60), window)!.Value;
        var pixel = shot.GetPixel((int)(at.X * shot.Width / window.Bounds.Width), (int)(at.Y * shot.Height / window.Bounds.Height));
        // The green test tile is its brightness in red alone, laid at 75 % over the night card (whose own green and blue are a step or two).
        Assert.True(pixel.Red > 60, $"red {pixel}");
        Assert.True(pixel.Green <= 4 && pixel.Blue <= 4, $"green or blue {pixel}");
    }

    [AvaloniaFact]
    [Trait("Requirement", "MAP-003")]
    public async Task Reload_map_in_Settings_asks_again_for_the_kept_tiles_and_never_when_offline()
    {
        var (model, tiles) = Create(online: true);
        var (_, rail) = await OpenAsync(model);
        rail.Select("Site");
        Dispatcher.UIThread.RunJobs();
        await model.Today.MapLoading;
        tiles.Asked.Clear();

        var editor = model.Settings.SiteEditor;
        Assert.True(editor.CanReloadMap);
        editor.ReloadMapCommand.Execute(null);
        await editor.ReloadMapCommand.WaitAsync();

        // The nine kept tiles asked again; the map redrawn after it asks the source as usual, which a real cache answers itself (fresh).
        Assert.Equal(9, tiles.Asked.Count(a => a.Revalidate));
        Assert.Equal("The map was reloaded: 9 tiles asked from OpenStreetMap.", editor.Message);

        tiles.Asked.Clear();
        model.SkyMode = AppSettings.SkyOfflineMode;
        editor.ReloadMapCommand.Execute(null);
        await editor.ReloadMapCommand.WaitAsync();
        Assert.Empty(tiles.Asked);
        Assert.StartsWith("Offline: the map was not reloaded.", editor.Message);
    }
}
