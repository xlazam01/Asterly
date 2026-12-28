namespace Planner.Core;

/// <summary>
/// #326: cuts the picture from a HiPS on disk (the folder set in Settings, or a region pack) when one of the chosen survey holds the
/// whole field, and otherwise asks the next source (the NINA cache, then the survey servers). The modes stay as they are: Cached and
/// Offline take a saved CDS download first, then the local HiPS, then the rest; Online downloads first and cuts from the local HiPS
/// only when the download fails. Offline never reaches a server: the caller asks only for what <see cref="IsCached"/> says is there.
/// </summary>
public sealed class LocalHipsCutoutSource : ICutoutSource
{
    private readonly ICutoutSource _next;
    private readonly Func<IEnumerable<string>> _folders;
    private readonly string _cacheFolder;
    private readonly Func<bool> _offline;
    private readonly Func<bool> _preferDownload;
    private readonly Dictionary<string, (DateTime Stamp, HipsFolder? Hips)> _opened = new(StringComparer.OrdinalIgnoreCase);

    public LocalHipsCutoutSource(ICutoutSource next, Func<IEnumerable<string>> folders, string cacheFolder, Func<bool>? offline = null,
        Func<bool>? preferDownload = null)
    {
        _next = next;
        _folders = folders;
        _cacheFolder = cacheFolder;
        _offline = offline ?? (() => false);
        _preferDownload = preferDownload ?? (() => false);
    }

    public const string Detail = "local HiPS";

    private bool PrefersDownload => _preferDownload() && !_offline();

    private string PathFor(CutoutRequest request) => Path.Combine(_cacheFolder, request.CacheKey + "-hips.jpg");

    private bool Downloaded(CutoutRequest request) => File.Exists(Path.Combine(_cacheFolder, request.CacheKey + ".jpg"));

    /// <summary>The first HiPS on disk of the request's survey that holds the whole field; a folder is opened again when its properties change.</summary>
    private HipsFolder? Holding(CutoutRequest request)
    {
        // The shortlist prefetch and the picture on screen ask from two threads.
        lock (_opened)
            return HoldingLocked(request);
    }

    private HipsFolder? HoldingLocked(CutoutRequest request)
    {
        foreach (var folder in _folders().Where(f => !string.IsNullOrWhiteSpace(f)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var properties = Path.Combine(folder, HipsFolder.PropertiesFile);
            var stamp = File.Exists(properties) ? File.GetLastWriteTimeUtc(properties) : DateTime.MinValue;
            if (!_opened.TryGetValue(folder, out var known) || known.Stamp != stamp)
                _opened[folder] = known = (stamp, HipsFolder.Open(folder));
            if (known.Hips is { } hips && hips.Survey == request.SkySurvey && hips.Covers(request))
                return hips;
        }

        return null;
    }

    public bool IsCached(CutoutRequest request) =>
        _next.IsCached(request) || (!PrefersDownload && (File.Exists(PathFor(request)) || Holding(request) is not null));

    public Task<CutoutResult> GetAsync(CutoutRequest request, CancellationToken cancellationToken = default) => GetAsync(request, null, cancellationToken);

    public async Task<CutoutResult> GetAsync(CutoutRequest request, IProgress<double>? progress, CancellationToken cancellationToken = default)
    {
        CutoutResult? downloadFailed = null;
        if (PrefersDownload)
        {
            var downloaded = await _next.GetAsync(request, progress, cancellationToken);
            if (downloaded.Path is not null)
                return downloaded;
            downloadFailed = downloaded;
        }
        else if (Downloaded(request))
            return await _next.GetAsync(request, progress, cancellationToken);

        var path = PathFor(request);
        if (File.Exists(path))
            return Result(request, path, File.GetLastWriteTime(path));

        if (Holding(request) is { } hips)
        {
            try
            {
                var bytes = await Task.Run(() => hips.Cut(request), cancellationToken);
                if (bytes is not null)
                {
                    Directory.CreateDirectory(_cacheFolder);
                    await File.WriteAllBytesAsync(path + ".part", bytes, cancellationToken);
                    File.Move(path + ".part", path, overwrite: true);
                    return Result(request, path, DateTimeOffset.Now);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The cache folder cannot be written; the next source answers instead.
            }
        }

        return downloadFailed ?? await _next.GetAsync(request, progress, cancellationToken);
    }

    private static CutoutResult Result(CutoutRequest request, string path, DateTimeOffset time) =>
        new(path, null, request.SkySurvey.LocalCredit, PictureStatus.LocalHips(request.SkySurvey.Name, time));
}
