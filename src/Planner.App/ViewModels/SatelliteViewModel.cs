using Avalonia.Threading;
using Planner.Core;
using Planner.Engine;

namespace Planner.App.ViewModels;

/// <summary>
/// The satellite (#457): the loop on Today (since 2026-11-29; first on Weather) and the forecast check behind Today's "Sky now" signal. Pictures are asked for only while
/// a page that shows them is on screen and the MET Norway forecast is on (it is weather data; owner, 2026-11-28), one request at a time; a refresh every five
/// minutes asks the layer's times and fetches only the frames not kept yet. Offline it shows the frames already kept.
/// </summary>
public sealed class SatelliteViewModel : ViewModelBase
{
    /// <summary>How often the newest frame is looked for while a page is shown; EUMETView makes one every 10 or 15 minutes.</summary>
    public static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(5);

    /// <summary>The loop's speed: one frame every half second, the newest held a little longer.</summary>
    public static readonly TimeSpan FrameEvery = TimeSpan.FromMilliseconds(500);

    private readonly ISatelliteSource? _source;
    private readonly Func<bool> _isOnline;
    private readonly Func<DateTimeOffset> _clock;
    private Site? _site;
    private PlanResult? _result;
    private SatelliteLayer _layer = SatelliteLayer.GeoColour;
    private IReadOnlyList<SatelliteFrame> _frames = Array.Empty<SatelliteFrame>();
    private IReadOnlyList<CloudSample> _samples = Array.Empty<CloudSample>();
    private int _index;
    private bool _playing = true;
    private bool _loopActive;
    private bool _spotActive;
    private string? _status;
    private string? _bordersPath;
    private SatelliteCheck? _check;
    private int _loopVersion;
    private int _spotVersion;
    private DispatcherTimer? _refresh;
    private DispatcherTimer? _player;
    private int _hold;

    public SatelliteViewModel(ISatelliteSource? source, Func<bool> isOnline, Func<DateTimeOffset> clock)
    {
        _source = source;
        _isOnline = isOnline;
        _clock = clock;
        ChooseLayerCommand = new ParameterCommand(id => Layer = SatelliteLayer.Loops.FirstOrDefault(l => l.Id == id?.ToString()) ?? _layer);
        PlayCommand = new ParameterCommand(_ => Playing = !Playing);
    }

    /// <summary>Raised when the check changes, so Today's signals can be made again.</summary>
    public event Action? CheckChanged;

    public bool IsAvailable => _source is not null;

    public IReadOnlyList<SatelliteLayer> Layers => SatelliteLayer.Loops;

    public ParameterCommand ChooseLayerCommand { get; }

    public ParameterCommand PlayCommand { get; }

    /// <summary>The loop shown; another layer's frames are fetched only when it is chosen.</summary>
    public SatelliteLayer Layer
    {
        get => _layer;
        set
        {
            if (!Set(ref _layer, value))
                return;
            Raise(nameof(IsGeoColour));
            Raise(nameof(IsFog));
            ShowKept();
            LookAtLoop();
        }
    }

    public bool IsGeoColour => _layer == SatelliteLayer.GeoColour;

    public bool IsFog => _layer == SatelliteLayer.Fog;

    /// <summary>The loop's box round the Site; null without a Site.</summary>
    public SatelliteBox? Box => _site is null ? null : SatelliteBox.Around(_site);

    /// <summary>Where the Site falls on the loop, 0 to 1 from the left and top.</summary>
    public double SiteX => _site is { } s && Box is { } box ? box.Place(s.LatitudeDeg, s.LongitudeDeg).X : 0.5;

    public double SiteY => _site is { } s && Box is { } box ? box.Place(s.LatitudeDeg, s.LongitudeDeg).Y : 0.5;

    public IReadOnlyList<SatelliteFrame> Frames
    {
        get => _frames;
        private set
        {
            if (!Set(ref _frames, value))
                return;
            Raise(nameof(LastIndex));
            Raise(nameof(HasFrames));
            if (_index > LastIndex || _index < 0)
                Index = LastIndex;
            else
                RaiseFrame();
        }
    }

    public bool HasFrames => _frames.Any(f => f.Path is not null);

    public int LastIndex => Math.Max(0, _frames.Count - 1);

    /// <summary>The frame shown; moving the slider stops the loop.</summary>
    public int Index
    {
        get => _index;
        set
        {
            if (Set(ref _index, Math.Clamp(value, 0, LastIndex)))
                RaiseFrame();
        }
    }

    private void RaiseFrame()
    {
        Raise(nameof(FramePath));
        Raise(nameof(FrameLabel));
    }

    /// <summary>The picture of the frame shown; a frame not kept shows the nearest earlier one that is.</summary>
    public string? FramePath =>
        _frames.Take(_index + 1).Reverse().Select(f => f.Path).FirstOrDefault(p => p is not null);

    /// <summary>"13:10 · 35 min ago" for the frame shown, in the Site's time.</summary>
    public string FrameLabel
    {
        get
        {
            if (_frames.Count == 0 || _site is null)
                return "";
            var frame = _frames[Math.Clamp(_index, 0, _frames.Count - 1)];
            var zone = TimeZoneInfo.FindSystemTimeZoneById(_site.TimeZone);
            var local = TimeZoneInfo.ConvertTimeFromUtc(frame.TimeUtc, zone).ToString("HH:mm");
            var ago = (int)Math.Max(0, Math.Round((_clock().UtcDateTime - frame.TimeUtc).TotalMinutes));
            var agoText = ago < 60 ? $"{ago} min ago" : $"{ago / 60} h {ago % 60:00} min ago";
            return $"{local} · {agoText}" + (frame.Path is null ? " · not loaded" : "");
        }
    }

    /// <summary>The borders and coastlines over the loop, fetched once per box.</summary>
    public string? BordersPath { get => _bordersPath; private set => Set(ref _bordersPath, value); }

    public string Attribution => SatelliteWms.Attribution(_clock().Year);

    public bool Playing
    {
        get => _playing;
        set
        {
            if (!Set(ref _playing, value))
                return;
            Raise(nameof(PlayLabel));
            UpdateTimers();
        }
    }

    public string PlayLabel => _playing ? "Pause" : "Play";

    /// <summary>The first problem of the last load, in words; null when it went well.</summary>
    public string? Status { get => _status; private set => Set(ref _status, value); }

    /// <summary>The forecast check; null until a cloud mask frame is read.</summary>
    public SatelliteCheck? Check
    {
        get => _check;
        private set
        {
            if (!Set(ref _check, value))
                return;
            Raise(nameof(CheckText));
            Raise(nameof(CheckLevel));
            CheckChanged?.Invoke();
        }
    }

    public string? CheckText => _check is { } c && _site is { } s ? c.Text(s.TimeZone) : null;

    public SignalLevel? CheckLevel => _check is { IsFresh: true } c ? Favourability.Level(c.Score) : null;

    /// <summary>Today's "Sky now" signal for the plan shown; null when the check is missing, too old, or the plan is another night.</summary>
    public TrafficScore? Signal(PlanResult? result) =>
        result is not null && _check is { } c && SatelliteCheck.AppliesTo(result, _clock()) ? c.Signal() : null;

    /// <summary>True while Today is on screen: the loop is fetched and played only then.</summary>
    public bool LoopActive
    {
        get => _loopActive;
        set
        {
            if (!Set(ref _loopActive, value))
                return;
            UpdateTimers();
            if (value)
                LookAtLoop();
        }
    }

    /// <summary>True while Today is on screen: the cloud mask round the Site is fetched only then.</summary>
    public bool SpotActive
    {
        get => _spotActive;
        set
        {
            if (!Set(ref _spotActive, value))
                return;
            UpdateTimers();
            if (value)
                LookAtSpot();
        }
    }

    /// <summary>Completes when the loop load started last has finished.</summary>
    public Task LoopLoading { get; private set; } = Task.CompletedTask;

    /// <summary>Completes when the cloud mask load started last has finished.</summary>
    public Task SpotLoading { get; private set; } = Task.CompletedTask;

    /// <summary>After each plan: the Site (a new one starts the loop again) and the forecast the check compares with.</summary>
    public void Update(PlanResult? result)
    {
        _result = result;
        var site = result?.Site;
        if (site is null || _site is null || site.LatitudeDeg != _site.LatitudeDeg || site.LongitudeDeg != _site.LongitudeDeg || site.TimeZone != _site.TimeZone)
        {
            _site = site;
            _samples = Array.Empty<CloudSample>();
            Check = null;
            Raise(nameof(Box));
            Raise(nameof(SiteX));
            Raise(nameof(SiteY));
            ShowKept();
            LookAtLoop();
            LookAtSpot();
            return;
        }

        Check = SatelliteCheck.From(_samples, _result, _clock());
    }

    /// <summary>The MET Norway switch changed: on, the pages shown load again.</summary>
    public void OnlineChanged()
    {
        LookAtLoop();
        LookAtSpot();
    }

    /// <summary>Draws the frames already kept for the layer and box, without asking the network.</summary>
    private void ShowKept()
    {
        if (_source is null || Box is not { } box)
        {
            Frames = Array.Empty<SatelliteFrame>();
            BordersPath = null;
            return;
        }

        BordersPath = _source.Cached(SatelliteWms.Borders, box, null);
        var now = _clock().UtcDateTime;
        var step = _layer.StepMinutes;
        var newest = new DateTime(now.Ticks - now.Ticks % TimeSpan.FromMinutes(step).Ticks, DateTimeKind.Utc);
        // Kept frames of the last span; the newest one kept is the end of the loop until EUMETView is asked.
        var kept = Enumerable.Range(0, (int)(TimeSpan.FromHours(4).TotalMinutes / step))
            .Select(i => newest.AddMinutes(-step * i))
            .Select(t => new SatelliteFrame(t, _source.Cached(_layer.Name, box, t)))
            .Where(f => f.Path is not null)
            .OrderBy(f => f.TimeUtc)
            .ToList();
        var end = kept.Count > 0 ? kept[^1].TimeUtc : newest;
        Frames = kept.Where(f => f.TimeUtc > end - SatelliteLoad.LoopSpan - TimeSpan.FromMinutes(1)).ToList();
        Index = LastIndex;
    }

    public void LookAtLoop()
    {
        var version = ++_loopVersion;
        if (_source is null || Box is not { } box || !_loopActive || !_isOnline())
            return;
        LoopLoading = LoadLoopAsync(_source, _layer, box, version);
    }

    private async Task LoadLoopAsync(ISatelliteSource source, SatelliteLayer layer, SatelliteBox box, int version)
    {
        string? problem = null;
        if (source.Cached(SatelliteWms.Borders, box, null) is null)
        {
            var (borders, failed) = await source.GetAsync(SatelliteWms.Borders, box, null, transparent: true);
            if (version != _loopVersion)
                return;
            BordersPath = borders;
            problem = failed;
        }

        var wasAtEnd = _index >= LastIndex;
        var (frames, loopProblem) = await SatelliteLoad.LoopAsync(source, layer, box, SatelliteLoad.LoopSpan, progress =>
        {
            if (version == _loopVersion)
                Frames = progress;
        });
        if (version != _loopVersion)
            return;
        Frames = frames;
        if (wasAtEnd)
            Index = LastIndex;
        Status = loopProblem ?? problem;
        (source as HttpSatelliteSource)?.Prune();
    }

    public void LookAtSpot()
    {
        var version = ++_spotVersion;
        if (_source is null || _site is null || !_spotActive || !_isOnline())
            return;
        SpotLoading = LoadSpotAsync(_source, SatelliteBox.Spot(_site), version);
    }

    private async Task LoadSpotAsync(ISatelliteSource source, SatelliteBox box, int version)
    {
        var (frames, problem) = await SatelliteLoad.LoopAsync(source, SatelliteLayer.CloudMask, box, SatelliteLoad.SpotSpan);
        if (version != _spotVersion)
            return;
        var samples = await Task.Run(() => frames
            .Where(f => f.Path is not null)
            .Select(f => CloudMaskReader.Read(f.Path!, f.TimeUtc))
            .OfType<CloudSample>()
            .ToList());
        if (version != _spotVersion)
            return;
        _samples = samples;
        Check = SatelliteCheck.From(samples, _result, _clock());
        if (problem is not null && Status is null)
            Status = problem;
    }

    /// <summary>A refresh while a page is shown, and the loop's player while Today is shown and playing.</summary>
    private void UpdateTimers()
    {
        if (_source is null)
            return;
        var wantRefresh = _loopActive || _spotActive;
        if (wantRefresh && _refresh is null)
        {
            _refresh = new DispatcherTimer { Interval = RefreshEvery };
            _refresh.Tick += (_, _) =>
            {
                if (_loopActive)
                    LookAtLoop();
                if (_spotActive)
                    LookAtSpot();
            };
            _refresh.Start();
        }
        else if (!wantRefresh && _refresh is not null)
        {
            _refresh.Stop();
            _refresh = null;
        }

        var wantPlayer = _loopActive && _playing;
        if (wantPlayer && _player is null)
        {
            _player = new DispatcherTimer { Interval = FrameEvery };
            _player.Tick += (_, _) => Step();
            _player.Start();
        }
        else if (!wantPlayer && _player is not null)
        {
            _player.Stop();
            _player = null;
        }
    }

    /// <summary>One tick of the loop: the next frame, the newest held for three ticks before it starts again.</summary>
    public void Step()
    {
        if (_frames.Count < 2)
            return;
        if (_index >= LastIndex)
        {
            if (++_hold < 3)
                return;
            _hold = 0;
            Index = 0;
            return;
        }

        Index = _index + 1;
    }
}
