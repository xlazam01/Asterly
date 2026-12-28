using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Planner.Engine;
using SkiaSharp;

namespace Planner.Core;

/// <summary>
/// One EUMETView layer Asterly shows (#457): its WMS name ("namespace:layer"), the name on screen, and its time step. All are EUMETSAT
/// Advanced Image or Derived Products, which the EUMETSAT Data Policy puts in the Core class (CC BY 4.0, credit required).
/// </summary>
public sealed record SatelliteLayer(string Id, string Name, string Title, int StepMinutes)
{
    /// <summary>MTG GeoColour: true colour by day, infrared cloud over city lights by night. The loop shown first.</summary>
    public static readonly SatelliteLayer GeoColour = new("geocolour", "mtg_fd:rgb_geocolour", "GeoColour", 10);

    /// <summary>MTG fog / low cloud RGB: low cloud and fog stand out, which plain infrared misses in a winter inversion.</summary>
    public static readonly SatelliteLayer Fog = new("fog", "mtg_fd:rgb_fog", "Low cloud and fog", 10);

    /// <summary>MSG cloud mask: cloud (white) or clear (green over land, blue over sea) per pixel; the input of the forecast check.</summary>
    public static readonly SatelliteLayer CloudMask = new("clm", "msg_fes:clm", "Cloud mask", 15);

    /// <summary>The loops the Satellite card offers, first the one shown first.</summary>
    public static readonly IReadOnlyList<SatelliteLayer> Loops = new[] { GeoColour, Fog };

    /// <summary>The per-layer capabilities URL (a few kilobytes, not the whole service's).</summary>
    public string CapabilitiesUrl
    {
        get
        {
            var parts = Name.Split(':');
            return $"{SatelliteWms.Root}/{parts[0]}/{parts[1]}/ows?service=WMS&version=1.3.0&request=GetCapabilities";
        }
    }
}

/// <summary>
/// The area a picture covers, in degrees, and its size in pixels. Pictures are asked in Web Mercator (EPSG:3857) for this box, so the
/// Site's place on them is a plain fraction of the width and height.
/// </summary>
public sealed record SatelliteBox(double South, double West, double North, double East, int Width, int Height)
{
    /// <summary>The loop: about 700 km north to south and 800 km east to west round the Site.</summary>
    public static SatelliteBox Around(Site site) => Round(site, 3.2, 5.5, 640, 520);

    /// <summary>The forecast check's spot: about 40 km by 40 km round the Site, small enough to be one quick picture.</summary>
    public static SatelliteBox Spot(Site site) => Round(site, 0.18, 0.28, 24, 24);

    private static SatelliteBox Round(Site site, double halfLat, double halfLon, int width, int height) =>
        new(site.LatitudeDeg - halfLat, site.LongitudeDeg - halfLon, site.LatitudeDeg + halfLat, site.LongitudeDeg + halfLon, width, height);

    public static (double X, double Y) Mercator(double lat, double lon) =>
        (lon * 20037508.34 / 180.0, Math.Log(Math.Tan((90.0 + lat) * Math.PI / 360.0)) * 6378137.0);

    /// <summary>The WMS 1.3.0 BBOX in EPSG:3857: minx, miny, maxx, maxy in metres.</summary>
    public string Bbox
    {
        get
        {
            var (x1, y1) = Mercator(South, West);
            var (x2, y2) = Mercator(North, East);
            return string.Join(",", new[] { x1, y1, x2, y2 }.Select(v => v.ToString("0.##", CultureInfo.InvariantCulture)));
        }
    }

    /// <summary>Where a point falls on the picture, 0 to 1 from the left and from the top.</summary>
    public (double X, double Y) Place(double lat, double lon)
    {
        var (x1, y1) = Mercator(South, West);
        var (x2, y2) = Mercator(North, East);
        var (x, y) = Mercator(lat, lon);
        return ((x - x1) / (x2 - x1), (y2 - y) / (y2 - y1));
    }

    /// <summary>Part of a cache file name: the same box gives the same name.</summary>
    public string Key => string.Join("_", new[] { South, West, North, East }.Select(v => v.ToString("0.000", CultureInfo.InvariantCulture)))
        + $"_{Width}x{Height}";
}

/// <summary>EUMETView's WMS: the addresses, the credit, and reading the newest frame's time from a layer's capabilities.</summary>
public static class SatelliteWms
{
    public const string Root = "https://view.eumetsat.int/geoserver";

    /// <summary>Country borders and coastlines from EUMETView itself, drawn over the loop (no OpenStreetMap tiles needed).</summary>
    public const string Borders = "backgrounds:ne_boundary_lines_land,backgrounds:ne_10m_coastline";

    /// <summary>The credit the EUMETSAT Data Policy asks for Core products, shown on the picture.</summary>
    public static string Attribution(int year) => $"Contains modified EUMETSAT Meteosat data {year}";

    public static string MapUrl(string layers, SatelliteBox box, DateTime? timeUtc, bool transparent)
    {
        var url = $"{Root}/wms?service=WMS&version=1.3.0&request=GetMap&layers={Uri.EscapeDataString(layers)}&styles="
            + $"&format=image/png&transparent={(transparent ? "true" : "false")}&crs=EPSG:3857&bbox={box.Bbox}&width={box.Width}&height={box.Height}";
        return timeUtc is { } t ? url + "&time=" + Time(t) : url;
    }

    public static string Time(DateTime utc) => utc.ToString("yyyy-MM-ddTHH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>
    /// The newest frame's time from a layer's capabilities: the end of its time extent ("start/end/PT10M"), else its default. Null
    /// when the answer has neither.
    /// </summary>
    public static DateTime? LatestFrom(string capabilities)
    {
        var extent = Regex.Match(capabilities, "<Dimension[^>]*name=\"time\"[^>]*>([^<]+)</Dimension>");
        if (extent.Success)
        {
            var parts = extent.Groups[1].Value.Trim().Split(',').Last().Split('/');
            var end = parts.Length >= 2 ? parts[1] : parts[0];
            if (Parse(end) is { } latest)
                return latest;
        }

        var fallback = Regex.Match(capabilities, "<Dimension[^>]*name=\"time\"[^>]*default=\"([^\"]+)\"");
        return fallback.Success ? Parse(fallback.Groups[1].Value) : null;
    }

    private static DateTime? Parse(string text) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) ? t : null;

    /// <summary>The frames of the loop, oldest first: every step back from the newest for the given span, the newest included.</summary>
    public static IReadOnlyList<DateTime> FrameTimes(DateTime latestUtc, int stepMinutes, TimeSpan span)
    {
        var count = (int)Math.Floor(span.TotalMinutes / stepMinutes);
        return Enumerable.Range(0, count + 1).Select(i => latestUtc.AddMinutes(-stepMinutes * (count - i))).ToList();
    }
}

/// <summary>One frame of a loop: its time and its local file, null while it is not kept.</summary>
public sealed record SatelliteFrame(DateTime TimeUtc, string? Path);

/// <summary>Where satellite pictures come from; a picture is a local file path, or null with the problem in words.</summary>
public interface ISatelliteSource
{
    /// <summary>The newest frame's time of a layer, asked from EUMETView each time.</summary>
    Task<(DateTime? Latest, string? Problem)> LatestAsync(SatelliteLayer layer, CancellationToken cancellationToken = default);

    /// <summary>A picture already kept, without asking the network; null when it is not there.</summary>
    string? Cached(string layers, SatelliteBox box, DateTime? timeUtc);

    /// <summary>A picture from the cache, else from EUMETView. A frame with a time never changes, so a kept one is never asked again.</summary>
    Task<(string? Path, string? Problem)> GetAsync(string layers, SatelliteBox box, DateTime? timeUtc, bool transparent, CancellationToken cancellationToken = default);
}

/// <summary>
/// Fetches EUMETView pictures with an identifying User-Agent and keeps them in a local cache (never the synced data folder). A frame
/// is named by its layer, box and time, so it is fetched once; frames older than a day are removed by <see cref="Prune"/>.
/// </summary>
public sealed class HttpSatelliteSource(HttpClient http, string cacheFolder, string userAgent, Func<DateTimeOffset>? clock = null) : ISatelliteSource
{
    private const int MaxBytes = 4 * 1024 * 1024;

    /// <summary>How long a frame is kept: the loop shows three hours, a day leaves room for an evening's look back.</summary>
    public static readonly TimeSpan Keep = TimeSpan.FromHours(24);

    private readonly Func<DateTimeOffset> _clock = clock ?? (() => DateTimeOffset.UtcNow);

    public static string DefaultCacheFolder() =>
        Path.Combine(AppFolders.LocalData(), "sat-frames");

    public string PathOf(string layers, SatelliteBox box, DateTime? timeUtc)
    {
        var layer = Regex.Replace(layers, "[^A-Za-z0-9]+", "-");
        var time = timeUtc is { } t ? t.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture) : "static";
        return Path.Combine(cacheFolder, $"{layer}_{box.Key}_{time}.png");
    }

    public string? Cached(string layers, SatelliteBox box, DateTime? timeUtc)
    {
        var path = PathOf(layers, box, timeUtc);
        return File.Exists(path) ? path : null;
    }

    public async Task<(DateTime? Latest, string? Problem)> LatestAsync(SatelliteLayer layer, CancellationToken cancellationToken = default)
    {
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Get, layer.CapabilitiesUrl);
            message.Headers.TryAddWithoutValidation("User-Agent", userAgent);
            using var response = await http.SendAsync(message, cancellationToken);
            if (!response.IsSuccessStatusCode)
                return (null, $"EUMETView answered {(int)response.StatusCode} for the {layer.Title} times.");
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            return SatelliteWms.LatestFrom(text) is { } latest ? (latest, null) : (null, $"EUMETView gave no times for {layer.Title}.");
        }
        catch (HttpRequestException ex)
        {
            return (null, $"EUMETView could not be reached: {ex.Message}.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (null, "EUMETView did not answer in time.");
        }
    }

    public async Task<(string? Path, string? Problem)> GetAsync(string layers, SatelliteBox box, DateTime? timeUtc, bool transparent,
        CancellationToken cancellationToken = default)
    {
        if (Cached(layers, box, timeUtc) is { } kept)
            return (kept, null);
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Get, SatelliteWms.MapUrl(layers, box, timeUtc, transparent));
            message.Headers.TryAddWithoutValidation("User-Agent", userAgent);
            using var response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode)
                return (null, $"EUMETView answered {(int)response.StatusCode} ({response.ReasonPhrase ?? ((HttpStatusCode)response.StatusCode).ToString()}).");
            if (response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) != true)
                return (null, "EUMETView did not return a picture.");
            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            if (bytes.Length > MaxBytes)
                return (null, "A satellite picture was larger than 4 MB; not used.");

            Directory.CreateDirectory(cacheFolder);
            var path = PathOf(layers, box, timeUtc);
            await File.WriteAllBytesAsync(path + ".part", bytes, cancellationToken);
            File.Move(path + ".part", path, overwrite: true);
            return (path, null);
        }
        catch (HttpRequestException ex)
        {
            return (null, $"EUMETView could not be reached: {ex.Message}.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (null, "EUMETView did not answer in time.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, $"A satellite picture could not be saved: {ex.Message}.");
        }
    }

    /// <summary>Removes frames (pictures with a time) kept longer than <see cref="Keep"/>; the borders stay. Returns how many went.</summary>
    public int Prune()
    {
        if (!Directory.Exists(cacheFolder))
            return 0;
        var removed = 0;
        var before = _clock().UtcDateTime - Keep;
        foreach (var file in Directory.EnumerateFiles(cacheFolder, "*.png"))
        {
            if (file.EndsWith("_static.png", StringComparison.Ordinal) || File.GetLastWriteTimeUtc(file) >= before)
                continue;
            try
            {
                File.Delete(file);
                removed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return removed;
    }
}

/// <summary>
/// Loads the pictures one request at a time and stops at the first failure, as the Site map does (#218). Only frames not kept yet are
/// asked for, so after the first load a refresh asks the layer's times and one new frame per step.
/// </summary>
public static class SatelliteLoad
{
    /// <summary>The loop's span: the last three hours.</summary>
    public static readonly TimeSpan LoopSpan = TimeSpan.FromHours(3);

    /// <summary>The forecast check reads the last hour of the cloud mask.</summary>
    public static readonly TimeSpan SpotSpan = TimeSpan.FromHours(1);

    /// <summary>The frames of a loop, oldest first (a frame not fetched has no path), and the first problem.</summary>
    public static async Task<(IReadOnlyList<SatelliteFrame> Frames, string? Problem)> LoopAsync(ISatelliteSource source, SatelliteLayer layer,
        SatelliteBox box, TimeSpan span, Action<IReadOnlyList<SatelliteFrame>>? progress = null, CancellationToken cancellationToken = default)
    {
        var (latest, problem) = await source.LatestAsync(layer, cancellationToken);
        if (latest is not { } newest)
            return (Array.Empty<SatelliteFrame>(), problem);

        var frames = SatelliteWms.FrameTimes(newest, layer.StepMinutes, span)
            .Select(t => new SatelliteFrame(t, source.Cached(layer.Name, box, t))).ToList();
        // Newest first, so the frame that matters most is there even when a later request fails.
        for (var i = frames.Count - 1; i >= 0; i--)
        {
            if (frames[i].Path is not null)
                continue;
            cancellationToken.ThrowIfCancellationRequested();
            var (path, failed) = await source.GetAsync(layer.Name, box, frames[i].TimeUtc, transparent: false, cancellationToken);
            frames[i] = frames[i] with { Path = path };
            progress?.Invoke(frames.ToList());
            if (failed is not null)
                return (frames, failed);
        }

        return (frames, null);
    }
}

/// <summary>The cloud mask round the Site at one time: the share of cloudy pixels among those read, and how many were read.</summary>
public sealed record CloudSample(DateTime TimeUtc, double CloudShare, int Pixels);

/// <summary>
/// Reads EUMETView's cloud mask picture: white is cloud, green clear land, blue clear sea (checked against the layer, 2026-11-28).
/// Pixels between the colours (edges smoothed by the server) are counted by the nearer one; dark pixels (no data) are left out.
/// Only the pixels inside the circle round the picture's centre count, so the spot is round.
/// </summary>
public static class CloudMaskReader
{
    /// <summary>1 for cloud, 0 for clear, null for no data.</summary>
    public static int? Classify(byte r, byte g, byte b)
    {
        int min = Math.Min(r, Math.Min(g, b)), max = Math.Max(r, Math.Max(g, b));
        if (max < 80)
            return null;
        if (min >= 160)
            return 1;
        return max - min >= 80 ? 0 : null;
    }

    /// <summary>The share of cloud in an RGB(A) pixel array of the given size, inside the circle that fits it.</summary>
    public static (double Share, int Pixels) Share(byte[] rgba, int width, int height)
    {
        int cloud = 0, read = 0;
        double cx = (width - 1) / 2.0, cy = (height - 1) / 2.0, radius = Math.Min(width, height) / 2.0;
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                if ((x - cx) * (x - cx) + (y - cy) * (y - cy) > radius * radius)
                    continue;
                var i = 4 * (y * width + x);
                if (rgba[i + 3] == 0 || Classify(rgba[i], rgba[i + 1], rgba[i + 2]) is not { } kind)
                    continue;
                read++;
                cloud += kind;
            }

        return (read == 0 ? 0 : (double)cloud / read, read);
    }

    /// <summary>The sample of a kept cloud mask picture; null when it cannot be read or holds no data.</summary>
    public static CloudSample? Read(string path, DateTime timeUtc)
    {
        using var decoded = SKBitmap.Decode(path);
        if (decoded is null)
            return null;
        using var rgba = decoded.Copy(SKColorType.Rgba8888);
        if (rgba is null)
            return null;
        var bytes = new byte[rgba.Width * rgba.Height * 4];
        if (rgba.RowBytes == rgba.Width * 4)
            Marshal.Copy(rgba.GetPixels(), bytes, 0, bytes.Length);
        else
            for (var y = 0; y < rgba.Height; y++)
                Marshal.Copy(rgba.GetPixels() + y * rgba.RowBytes, bytes, y * rgba.Width * 4, rgba.Width * 4);
        var (share, pixels) = Share(bytes, rgba.Width, rgba.Height);
        return pixels == 0 ? null : new CloudSample(timeUtc, share, pixels);
    }
}

/// <summary>
/// The forecast check (#457): the satellite's cloud round the Site now against MET Norway's cloud for the same hour. Display only,
/// as the other models (#237): it never changes the verdict, the Score or a recommendation; it tells what the sky is doing.
/// </summary>
public sealed record SatelliteCheck(
    DateTime TimeUtc,
    double CloudShare,
    double? ForecastCloudPercent,
    bool? ForecastClear,
    bool SatelliteClear,
    string Trend,
    int AgeMinutes,
    DateTime? LaterForecastHourUtc = null)
{
    /// <summary>Cloud over at most this share of the spot counts as clear, as the forecast's 30 % clear limit does for its cloud cover.</summary>
    public const double ClearShare = 0.3;

    /// <summary>A newer frame than this is "now"; an older one is too old for Today's signal (EUMETView is 20 to 30 min behind).</summary>
    public const int FreshMinutes = 90;

    /// <summary>The radius the spot covers, as said on screen.</summary>
    public const int RadiusKm = 20;

    /// <summary>The forecast said clear and the satellite sees cloud, or the other way round.</summary>
    public bool Disagrees => ForecastClear is { } clear && clear != SatelliteClear;

    public bool IsFresh => AgeMinutes <= FreshMinutes;

    /// <summary>0 to 10: the clear share of the spot, as the other signals score favourability.</summary>
    public int Score => (int)Math.Round(10 * (1 - CloudShare), MidpointRounding.AwayFromZero);

    /// <summary>
    /// The check from the samples of the last hour (any order) and the plan's forecast; null without a sample. The trend compares the
    /// oldest and newest sample of that hour: a quarter of the spot or more is "clearing" or "clouding over".
    /// MET Norway's answer starts at the hour it was asked in, and the satellite is 20 to 30 min behind it: a sample less than an hour
    /// before the first forecast hour is compared with that hour, which the text then names.
    /// </summary>
    public static SatelliteCheck? From(IReadOnlyList<CloudSample> samples, PlanResult? result, DateTimeOffset now)
    {
        if (samples.Count == 0)
            return null;
        var ordered = samples.OrderBy(s => s.TimeUtc).ToList();
        var latest = ordered[^1];
        var change = latest.CloudShare - ordered[0].CloudShare;
        var trend = ordered.Count < 2 ? "" : change >= 0.25 ? "clouding over" : change <= -0.25 ? "clearing" : "steady";

        double? forecast = null;
        bool? forecastClear = null;
        DateTime? laterHour = null;
        if (result?.Forecast?.Snapshot is { } snapshot)
        {
            var hour = snapshot.Hours.FirstOrDefault(h => h.HourStartUtc <= latest.TimeUtc && latest.TimeUtc < h.HourStartUtc.AddHours(1));
            if (hour is null && snapshot.Hours.MinBy(h => h.HourStartUtc) is { } first
                && latest.TimeUtc < first.HourStartUtc && first.HourStartUtc - latest.TimeUtc < TimeSpan.FromHours(1))
            {
                hour = first;
                laterHour = first.HourStartUtc;
            }

            if (hour is not null)
            {
                forecast = hour.CloudCoverPercent;
                forecastClear = hour.CloudCoverPercent <= result.Limits.ClearCloudMaxPercent;
            }
        }

        var age = (int)Math.Max(0, Math.Round((now.UtcDateTime - latest.TimeUtc).TotalMinutes));
        return new SatelliteCheck(latest.TimeUtc, latest.CloudShare, forecast, forecastClear, latest.CloudShare <= ClearShare, trend, age, laterHour);
    }

    /// <summary>"Satellite 13:15 (35 min ago): 80 % cloud within 20 km, clouding over. Forecast 10 %, clear: they disagree."</summary>
    public string Text(string timeZone)
    {
        var number = CultureInfo.InvariantCulture;
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZone);
        var local = TimeZoneInfo.ConvertTimeFromUtc(TimeUtc, zone).ToString("HH:mm", number);
        var text = $"Satellite {local} ({AgeMinutes} min ago): {(100 * CloudShare).ToString("0", number)} % cloud within {RadiusKm} km"
            + (Trend.Length > 0 ? $", {Trend}." : ".");
        if (ForecastCloudPercent is not { } forecast)
            return text + " No forecast for that hour.";
        var forHour = LaterForecastHourUtc is { } later ? " for " + TimeZoneInfo.ConvertTimeFromUtc(later, zone).ToString("HH:mm", number) : "";
        return text + $" Forecast {forecast.ToString("0", number)} %{forHour}, {(ForecastClear == true ? "clear" : "not clear")}: "
            + (Disagrees ? "they disagree." : "they agree.");
    }

    /// <summary>Today's "Sky now" signal; null when the newest frame is too old to say what the sky is doing.</summary>
    public TrafficScore? Signal()
    {
        if (!IsFresh)
            return null;
        var number = CultureInfo.InvariantCulture;
        var detail = $"satellite {(100 * CloudShare).ToString("0", number)} % cloud, {AgeMinutes} min ago"
            + (Trend.Length > 0 ? $", {Trend}" : "")
            + (Disagrees ? ForecastClear == true ? "; forecast said clear" : "; forecast said cloud" : "");
        return new TrafficScore("Sky now", Score, Favourability.Level(Score), detail);
    }

    /// <summary>Whether Today's signal belongs to the plan: the planned night is the one under way or the next one.</summary>
    public static bool AppliesTo(PlanResult result, DateTimeOffset now) =>
        result.Plan.Night.Twilight is { } twilight
        && now.UtcDateTime < twilight.SunriseUtc
        && twilight.SunsetUtc - now.UtcDateTime < TimeSpan.FromHours(24);
}
