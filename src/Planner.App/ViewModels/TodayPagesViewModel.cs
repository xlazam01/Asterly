using Planner.Core;
using Planner.Data;
using Planner.Engine;

namespace Planner.App.ViewModels;

/// <summary>
/// The sub-pages of Today (#109, ADR 0006): Weather, Sky and Moon, and Site, each the page its Core screen made from the plan. Week
/// shows the week strip of the main view model as a full page. Nothing here decides anything; it only holds what the screens say.
/// </summary>
public sealed class TodayPagesViewModel : ViewModelBase
{
    private WeatherPage? _weather;
    private SkyPage? _sky;
    private SitePage? _site;
    private MoonAhead? _ahead;
    private string? _aheadKey;
    private IReadOnlyList<Engine.MoonNight>? _aheadNights;
    private int _aheadVersion;

    private readonly Func<IReadOnlyList<string>> _recent;
    private readonly Func<Site, StellariumLandscape?> _findLandscape;
    private readonly Func<IReadOnlyList<string>> _siteNames;
    private readonly Func<string, Site?> _loadSite;
    private (string Site, StellariumLandscape? Landscape)? _landscape;
    private PlanResult? _result;
    private PickRow? _picked;
    private string _compareWith = NoComparison;
    private SiteComparison? _comparison;
    private readonly IMapTileSource? _mapTiles;
    private SiteMap? _map;
    private IReadOnlyList<string?> _mapPaths = Array.Empty<string?>();
    private string? _mapStatus;
    private int _mapZoom = SiteMap.DefaultZoom;
    private bool _mapActive;
    private int _mapVersion;
    private readonly Func<bool> _isOnline;
    private Site? _mapSite;

    /// <summary>The comparison choice that compares with nothing.</summary>
    public const string NoComparison = "none";

    /// <summary>
    /// Site lists the recent targets' horizon cost, shows the Site's Stellarium landscape (looked up once per Site), and compares with
    /// another Site file (#219), loaded when chosen.
    /// </summary>
    public TodayPagesViewModel(
        Action openLocations, Func<IReadOnlyList<string>>? recent = null, Func<Site, StellariumLandscape?>? findLandscape = null,
        Func<IReadOnlyList<string>>? siteNames = null, Func<string, Site?>? loadSite = null, IMapTileSource? mapTiles = null,
        SiteDeviceClients? devices = null, Func<bool>? isOnline = null)
    {
        _mapTiles = mapTiles;
        _isOnline = isOnline ?? (() => false);
        Devices = new SiteDevicesViewModel(devices);
        Devices.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SiteDevicesViewModel.HasAny))
                Raise(nameof(SiteIsEmpty));
        };
        ZoomInCommand = new ParameterCommand(_ => MapZoom = NextZoom(+1));
        ZoomOutCommand = new ParameterCommand(_ => MapZoom = NextZoom(-1));
        OpenLocationsCommand = new ParameterCommand(_ => openLocations());
        _recent = recent ?? (() => Array.Empty<string>());
        _findLandscape = findLandscape ?? (_ => null);
        _siteNames = siteNames ?? (() => Array.Empty<string>());
        _loadSite = loadSite ?? (_ => null);
    }

    /// <summary>The other Sites to compare with, "none" first.</summary>
    public IReadOnlyList<string> CompareChoices =>
        new[] { NoComparison }.Concat(_siteNames().Where(n => n != _result?.Site.Name)).ToList();

    public bool CanCompare => CompareChoices.Count > 1;

    public string CompareWith
    {
        get => _compareWith;
        set
        {
            if (Set(ref _compareWith, value ?? NoComparison))
                Comparison = ComparisonFrom();
        }
    }

    /// <summary>This Site beside the chosen one tonight; null when none is chosen or it cannot be read.</summary>
    public SiteComparison? Comparison { get => _comparison; private set => Set(ref _comparison, value); }

    /// <summary>The Site's map (#218): its tiles and where the Site is; null without a plan.</summary>
    public SiteMap? Map { get => _map; private set => Set(ref _map, value); }

    /// <summary>A local file for each of the map's tiles, in its order; null for a tile not kept.</summary>
    public IReadOnlyList<string?> MapPaths { get => _mapPaths; private set => Set(ref _mapPaths, value); }

    /// <summary>The first problem of the last load, in words; null when it went well or nothing was asked.</summary>
    public string? MapStatus { get => _mapStatus; private set => Set(ref _mapStatus, value); }

    /// <summary>The zoom shown, one of <see cref="SiteMap.Zooms"/>; another zoom's tiles are fetched only when it is picked.</summary>
    public int MapZoom
    {
        get => _mapZoom;
        set
        {
            if (!SiteMap.Zooms.Contains(value) || !Set(ref _mapZoom, value))
                return;
            Raise(nameof(CanZoomIn));
            Raise(nameof(CanZoomOut));
            ShowMap(_mapSite);
        }
    }

    public bool CanZoomIn => _mapZoom != SiteMap.Zooms[^1];

    public bool CanZoomOut => _mapZoom != SiteMap.Zooms[0];

    public ParameterCommand ZoomInCommand { get; }

    public ParameterCommand ZoomOutCommand { get; }

    private int NextZoom(int step)
    {
        var at = Math.Clamp(SiteMap.Zooms.ToList().IndexOf(_mapZoom) + step, 0, SiteMap.Zooms.Count - 1);
        return SiteMap.Zooms[at];
    }

    /// <summary>
    /// True while the Site page is on screen (#218): only then are the map's tiles asked for, as the tile usage policy allows the
    /// viewport only. Set by the main view model with the devices' switch.
    /// </summary>
    public bool MapActive
    {
        get => _mapActive;
        set
        {
            if (Set(ref _mapActive, value) && value)
                LookAtMap();
        }
    }

    /// <summary>Completes when the map load started last has finished.</summary>
    public Task MapLoading { get; private set; } = Task.CompletedTask;

    private void ShowMap(Site? site)
    {
        _mapSite = site;
        Map = site is null || _mapTiles is null ? null : SiteMap.For(site, _mapZoom);
        MapPaths = _map is null || _mapTiles is null ? Array.Empty<string?>() : _map.Tiles.Select(_mapTiles.Cached).ToList();
        MapStatus = null;
        LookAtMap();
    }

    /// <summary>Draws the map from the cache again, after Settings › Sites reloaded it.</summary>
    public void RefreshMap() => ShowMap(_mapSite);

    /// <summary>
    /// The map in view is loaded while the Site page is shown and Asterly is online: tiles missing or past their cache time, one request
    /// at a time. Offline it is drawn from the cache only. Called again when the Online / Offline choice changes.
    /// </summary>
    public void LookAtMap()
    {
        var version = ++_mapVersion;
        if (_mapTiles is null || _map is not { } map || !_mapActive || !_isOnline())
            return;
        MapLoading = LoadMapAsync(map, version);
    }

    private async Task LoadMapAsync(SiteMap map, int version)
    {
        var (paths, problem) = await SiteMapLoad.ShownAsync(map, _mapTiles!, progress =>
        {
            if (version == _mapVersion && _map == map)
                MapPaths = progress;
        });
        if (version != _mapVersion || _map != map)
            return;
        MapPaths = paths;
        MapStatus = problem;
    }

    private SiteComparison? ComparisonFrom()
    {
        if (_result is null || _compareWith == NoComparison || _compareWith == _result.Site.Name)
            return null;
        return _loadSite(_compareWith) is { } other ? SiteComparison.From(_result, other, _picked, _recent()) : null;
    }

    public WeatherPage? Weather { get => _weather; private set => Set(ref _weather, value); }

    public SkyPage? Sky { get => _sky; private set => Set(ref _sky, value); }

    public SitePage? Site
    {
        get => _site;
        private set
        {
            if (Set(ref _site, value))
                Raise(nameof(SiteIsEmpty));
        }
    }

    /// <summary>The Site has no devices and no Horizon (#397): the page says so and offers the Site settings as the next step.</summary>
    public bool SiteIsEmpty => _site is { HasHorizon: false } && !Devices.HasAny;

    /// <summary>The weeks ahead on Sky and Moon (#200, #202); null while they are worked out in the background, and without a plan.</summary>
    public MoonAhead? Ahead { get => _ahead; private set => Set(ref _ahead, value); }

    /// <summary>Completes when the weeks ahead asked for last are shown.</summary>
    public Task AheadLoading { get; private set; } = Task.CompletedTask;

    /// <summary>Site's Edit button: the sky darkness and the location are edited in Settings, Sites, the one editor for them.</summary>
    public ParameterCommand OpenLocationsCommand { get; }

    /// <summary>The Site's devices, live while the Site page is shown (#227).</summary>
    public SiteDevicesViewModel Devices { get; }

    /// <summary>Made again after each plan, and Sky and Moon and Site when another target is selected (it says how close the Moon comes to it).</summary>
    public void Update(PlanResult? result, PickRow? picked)
    {
        Weather = result is null ? null : WeatherPage.From(result);
        Sky = result is null ? null : SkyPage.From(result, picked);
        Site = SiteFrom(result, picked);
        AheadLoading = LoadAheadAsync(result);
    }

    /// <summary>
    /// The weeks ahead sample 84 nights, so they are worked out off the interface thread, and kept while the location, the night and
    /// the thresholds stay the same (another target or a new forecast does not change them).
    /// </summary>
    private async Task LoadAheadAsync(PlanResult? result)
    {
        var version = ++_aheadVersion;
        if (result is null)
        {
            (_aheadKey, _aheadNights, Ahead) = (null, null, null);
            return;
        }

        var site = result.Site;
        var key = string.Join("|", site.LatitudeDeg, site.LongitudeDeg, site.ElevationM, site.TimeZone, result.Plan.Night.Night.LocalDate,
            System.Text.Json.JsonSerializer.Serialize(result.Limits));
        if (key != _aheadKey || _aheadNights is null)
        {
            Ahead = null;
            var nights = await Task.Run(() => MoonAhead.Compute(result));
            if (version != _aheadVersion)
                return;
            (_aheadKey, _aheadNights) = (key, nights);
        }

        Ahead = MoonAhead.From(result, _aheadNights);
    }

    private SitePage? SiteFrom(PlanResult? result, PickRow? picked)
    {
        _result = result;
        _picked = picked;
        Raise(nameof(CompareChoices));
        Raise(nameof(CanCompare));
        if (result is not null && _compareWith == result.Site.Name)
            CompareWith = NoComparison;
        Comparison = ComparisonFrom();
        if (_map is null || result?.Site is not { } site || !SiteMap.For(site, _mapZoom).Tiles.SequenceEqual(_map.Tiles))
            ShowMap(result?.Site);
        Devices.Show(result?.Site.Name, result?.Site.Devices);
        if (result is null)
            return null;
        if (_landscape?.Site != result.Site.Name)
            _landscape = (result.Site.Name, _findLandscape(result.Site));
        return SitePage.From(result, picked, _recent(), _landscape.Value.Landscape);
    }

    /// <summary>On Site, the current target's row of tonight's horizon cost is set in bold.</summary>
    public static readonly Avalonia.Data.Converters.IValueConverter CurrentWeight =
        new Avalonia.Data.Converters.FuncValueConverter<bool, Avalonia.Media.FontWeight>(current => current ? Avalonia.Media.FontWeight.SemiBold : Avalonia.Media.FontWeight.Normal);

    /// <summary>An hour outside the dark (twilight) is drawn dimmer than the dark hours on Weather.</summary>
    public static readonly Avalonia.Data.Converters.IValueConverter DarkOpacity =
        new Avalonia.Data.Converters.FuncValueConverter<bool, double>(dark => dark ? 1.0 : 0.7);

    /// <summary>Sky and Moon says how close the Moon comes to the target; Site marks its declination and its cost tonight.</summary>
    public void SelectTarget(PlanResult? result, PickRow? picked)
    {
        Sky = result is null ? null : SkyPage.From(result, picked);
        Site = SiteFrom(result, picked);
    }
}
