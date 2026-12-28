using System.Collections.ObjectModel;
using System.Globalization;
using Planner.Core;

namespace Planner.App.ViewModels;

/// <summary>One detail level of a region pack: a HiPS order and its pixel size.</summary>
public sealed record PackDetailChoice(int Order, string Label)
{
    public override string ToString() => Label;
}

/// <summary>A region pack on disk, as its row on Framing shows it, with its Delete button.</summary>
public sealed class RegionPackRowViewModel
{
    public RegionPackRowViewModel(RegionPack pack, Action<RegionPack> delete, Action<RegionPack> resume, bool canResume)
    {
        Pack = pack;
        DeleteCommand = new ParameterCommand(_ => delete(pack));
        ResumeCommand = new ParameterCommand(_ => resume(pack));
        CanResume = canResume && !pack.Complete;
    }

    public RegionPack Pack { get; }

    public string Title => $"{Pack.Name} · {Pack.Survey.Name} · {Pack.RadiusDeg.ToString("0.#", CultureInfo.InvariantCulture)}° around";

    public string Detail =>
        $"{Pack.TilesOnDisk.ToString(CultureInfo.InvariantCulture)} of {Pack.TileCount.ToString(CultureInfo.InvariantCulture)} tiles · "
        + RegionPackPlan.Megabytes(Pack.BytesOnDisk) + (Pack.Complete ? "" : " · stopped");

    /// <summary>The share of the pack on disk, for its bar.</summary>
    public double Share => Pack.TileCount == 0 ? 1 : (double)Pack.TilesOnDisk / Pack.TileCount;

    public bool CanResume { get; }

    public ParameterCommand DeleteCommand { get; }

    public ParameterCommand ResumeCommand { get; }
}

/// <summary>
/// #326: region packs on Framing. The user picks the area (around the selected target, a radius and the detail), sees how many
/// tiles, how many megabytes and how long before anything is fetched, then the pack downloads in the background, one tile at a time,
/// and stops at the first failure; a stopped pack can be continued, and any pack deleted. Nothing is fetched while Offline.
/// </summary>
public sealed class RegionPacksViewModel : ViewModelBase
{
    private readonly RegionPackStore _store;
    private readonly HttpClient? _http;
    private readonly string _userAgent;
    private readonly Func<bool> _online;
    private readonly Func<SkySurvey> _survey;
    private readonly Action _changed;
    private readonly TimeSpan? _delay;
    private (string Name, double RaDeg, double DecDeg)? _centre;
    private double? _pictureArcsec;
    private double _radiusDeg = 3;
    private PackDetailChoice? _detail;
    private RegionPackPlan? _plan;
    private CancellationTokenSource? _cancel;
    private bool _isDownloading;
    private double _progress;
    private string _progressText = "";
    private string? _stopped;

    public RegionPacksViewModel(RegionPackStore store, HttpClient? http, string userAgent, Func<bool> online, Func<SkySurvey> survey, Action changed,
        TimeSpan? delay = null)
    {
        _store = store;
        _http = http;
        _userAgent = userAgent;
        _online = online;
        _survey = survey;
        _changed = changed;
        _delay = delay;
        // The button's IsEnabled follows CanDownload; Start checks it again.
        DownloadCommand = new ParameterCommand(_ => Start());
        StopCommand = new ParameterCommand(_ => _cancel?.Cancel());
        RefreshPacks();
        Update();
    }

    public ObservableCollection<RegionPackRowViewModel> Packs { get; } = new();

    /// <summary>The packs' folders, for the local HiPS source; read from disk each time, so a pack being downloaded counts as it grows.</summary>
    public IReadOnlyList<string> Folders => _store.Folders();

    public bool HasPacks => Packs.Count > 0;

    /// <summary>The last download, for tests to wait on.</summary>
    public Task DownloadTask { get; private set; } = Task.CompletedTask;

    /// <summary>The selected target the area is centred on, and the pixel size of its picture (for the default detail).</summary>
    public void Load((string Name, double RaDeg, double DecDeg)? centre, double? pictureArcsecPerPixel)
    {
        _centre = centre;
        _pictureArcsec = pictureArcsecPerPixel;
        _detail = null;
        Update();
    }

    /// <summary>The survey or Online / Cached / Offline changed: the detail levels and whether a download may start.</summary>
    public void Refresh()
    {
        if (_detail is { } detail && !DetailChoices.Any(d => d.Order == detail.Order))
            _detail = null;
        Update();
    }

    public string CentreText => _centre is { } c ? $"Around {c.Name}" : "Choose a target first";

    public double RadiusDeg
    {
        get => _radiusDeg;
        set
        {
            var radius = Math.Clamp(value, 0.5, RegionPackPlan.MaxRadiusDeg);
            if (Set(ref _radiusDeg, radius))
                Update();
        }
    }

    public double MaxRadiusDeg => RegionPackPlan.MaxRadiusDeg;

    /// <summary>The survey's orders from 3 (about 7 degrees a tile) to its deepest, each with its pixel size.</summary>
    public IReadOnlyList<PackDetailChoice> DetailChoices
    {
        get
        {
            var survey = _survey();
            var depth = (int)Math.Round(Math.Log2(survey.TileWidth));
            return Enumerable.Range(Math.Min(3, survey.MaxOrder), survey.MaxOrder - Math.Min(3, survey.MaxOrder) + 1)
                .Select(o => new PackDetailChoice(o, $"{(Healpix.PixelSizeDeg(o + depth) * 3600).ToString(Healpix.PixelSizeDeg(o + depth) * 3600 < 10 ? "0.0" : "0", CultureInfo.InvariantCulture)}″ per pixel"))
                .ToList();
        }
    }

    /// <summary>The detail; until chosen, the one that matches the picture shown (as fine as its pixels, no finer).</summary>
    public PackDetailChoice? Detail
    {
        get
        {
            if (_detail is { } chosen)
                return chosen;
            var order = RegionPackPlan.OrderFor(_survey(), _pictureArcsec ?? 12);
            return DetailChoices.FirstOrDefault(d => d.Order == order) ?? DetailChoices.LastOrDefault();
        }
        set
        {
            if (value is null || value == Detail)
                return;
            _detail = value;
            Update();
        }
    }

    public RegionPackPlan? Plan => _plan;

    /// <summary>"312 tiles, about 31 MB, about 8 min", or why there is no download.</summary>
    public string EstimateText => _plan is not { } plan
        ? ""
        : plan.TooLarge
            ? $"{plan.TileCount.ToString(CultureInfo.InvariantCulture)} tiles: more than {RegionPackPlan.MaxTiles.ToString(CultureInfo.InvariantCulture)}. Choose a smaller area or less detail."
            : plan.Estimate;

    /// <summary>Why the Download button is off, when it is (Offline, nothing selected, a download running), or the last stop.</summary>
    public string? Note => _stopped is { } stopped ? $"Stopped: {stopped}"
        : !_online() ? "Offline asks no server. Choose Online or Cached to download a region pack."
        : _http is null ? "Region packs are not set up in this run."
        : null;

    public bool HasNote => Note is not null;

    public bool CanDownload => _online() && _http is not null && _plan is { TooLarge: false, Tiles.Count: > 0 } && !_isDownloading;

    public bool IsDownloading { get => _isDownloading; private set { if (Set(ref _isDownloading, value)) RaiseState(); } }

    /// <summary>The share of the running download's tiles on disk, 0 to 1.</summary>
    public double Progress { get => _progress; private set => Set(ref _progress, value); }

    public string ProgressText { get => _progressText; private set => Set(ref _progressText, value); }

    public ParameterCommand DownloadCommand { get; }

    public ParameterCommand StopCommand { get; }

    private void Update()
    {
        _plan = _centre is { } c && Detail is { } detail ? RegionPackPlan.For(_survey(), c.RaDeg, c.DecDeg, _radiusDeg, detail.Order) : null;
        Raise(nameof(CentreText));
        Raise(nameof(DetailChoices));
        Raise(nameof(Detail));
        Raise(nameof(Plan));
        Raise(nameof(EstimateText));
        RaiseState();
    }

    private void RaiseState()
    {
        Raise(nameof(Note));
        Raise(nameof(HasNote));
        Raise(nameof(CanDownload));
    }

    private void RefreshPacks()
    {
        Packs.Clear();
        foreach (var pack in _store.List())
            Packs.Add(new RegionPackRowViewModel(pack, Delete, Resume, _online() && _http is not null));
        Raise(nameof(HasPacks));
    }

    private void Start()
    {
        if (!CanDownload || _plan is not { } plan || _centre is not { } centre)
            return;
        string folder;
        try
        {
            folder = _store.Create(plan, centre.Name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _stopped = $"the pack folder could not be written: {ex.Message}";
            RaiseState();
            return;
        }

        Run(folder);
    }

    private void Resume(RegionPack pack)
    {
        if (_online() && _http is not null && !_isDownloading)
            Run(pack.Folder);
    }

    private void Run(string folder)
    {
        _stopped = null;
        var cancel = _cancel = new CancellationTokenSource();
        IsDownloading = true;
        Progress = 0;
        ProgressText = "Starting";
        var http = _http!;
        // Progress<T> posts to the UI thread it was made on.
        var progress = new Progress<RegionPackProgress>(p =>
        {
            Progress = p.Total == 0 ? 1 : (double)p.Done / p.Total;
            ProgressText = $"{p.Done.ToString(CultureInfo.InvariantCulture)} of {p.Total.ToString(CultureInfo.InvariantCulture)} tiles";
        });
        DownloadTask = RunAsync(http, folder, progress, cancel);
    }

    private async Task RunAsync(HttpClient http, string folder, IProgress<RegionPackProgress> progress, CancellationTokenSource cancel)
    {
        try
        {
            var result = await Task.Run(() => RegionPackDownload.RunAsync(http, _userAgent, folder, progress, _delay, cancel.Token));
            _stopped = result.Stopped;
        }
        catch (OperationCanceledException)
        {
            _stopped = "by you. Continue it from its row.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _stopped = ex.Message;
        }
        finally
        {
            IsDownloading = false;
            RefreshPacks();
            RaiseState();
            _changed();
        }
    }

    private void Delete(RegionPack pack) => DownloadTask = DeleteAsync(pack);

    /// <summary>A running download is stopped first and waited for, so it writes nothing into the folder once it is gone.</summary>
    private async Task DeleteAsync(RegionPack pack)
    {
        if (_isDownloading)
        {
            _cancel?.Cancel();
            await DownloadTask;
        }

        try
        {
            _store.Delete(pack.Folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _stopped = $"the pack could not be deleted: {ex.Message}";
        }

        RefreshPacks();
        RaiseState();
        _changed();
    }
}
