using System.Globalization;
using System.Net;
using System.Text.Json;
using Planner.Engine;

namespace Planner.Weather;

/// <summary>
/// Fetches the cloud cover (total, low, mid, high) of the other forecast models from Open-Meteo's free forecast API (#237), to show how
/// far they agree with MET Norway. The free API asks for no key and allows non-commercial use only; its data are CC BY 4.0 with
/// "Weather data by Open-Meteo.com" linked beside them. The request names the application, coordinates are rounded to a hundredth of a
/// degree (the models' grids are coarser), and one call fetches all four models. An answer is kept on disk for an hour, the models'
/// update rate; when the network fails an answer up to a day old is used instead and marked Kept. The Site's coordinates leave the
/// machine, so the app only calls it when the owner has ticked it (COND-009).
/// </summary>
public sealed class OpenMeteoClient : IModelsSource
{
    /// <summary>The credit Open-Meteo's licence asks for, shown linked to <see cref="Link"/> wherever its data are shown.</summary>
    public const string Attribution = "Weather data by Open-Meteo.com";

    public const string Link = "https://open-meteo.com/";

    /// <summary>
    /// The models of the owner's decision (2026-11-16), by their native Open-Meteo identifiers: the non-native DWD names end 2026-11-30.
    /// </summary>
    public static readonly IReadOnlyList<CloudModel> Models = new[]
    {
        new CloudModel("ecmwf_ifs", "ECMWF IFS 9 km"),
        new CloudModel("dwd_icon_d2_native", "DWD ICON-D2"),
        new CloudModel("dwd_icon_eu_native", "DWD ICON-EU"),
        new CloudModel("chmi_aladin_cz_1km", "CHMI Aladin CZ"),
    };

    private const string Endpoint = "https://api.open-meteo.com/v1/forecast";
    // Eight days cover the morning of the week strip's seventh night.
    private const int ForecastDays = 8;
    private static readonly TimeSpan KeepFor = TimeSpan.FromHours(1);
    private static readonly TimeSpan UseOfflineFor = TimeSpan.FromHours(24);
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    private readonly HttpClient _http;
    private readonly string _userAgent;
    private readonly string? _cacheFolder;
    private readonly Func<DateTimeOffset> _clock;

    public OpenMeteoClient(HttpClient http, string userAgent, string? cacheFolder = null, Func<DateTimeOffset>? clock = null)
    {
        if (string.IsNullOrWhiteSpace(userAgent) || userAgent.Any(char.IsControl))
            throw new ArgumentException("A single-line User-Agent that names the application is required.", nameof(userAgent));

        _http = http;
        _userAgent = userAgent;
        _cacheFolder = cacheFolder;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public static string RequestUri(string latitude, string longitude) =>
        $"{Endpoint}?latitude={latitude}&longitude={longitude}"
        + "&hourly=cloud_cover,cloud_cover_low,cloud_cover_mid,cloud_cover_high"
        + $"&models={string.Join(",", Models.Select(m => m.Id))}&forecast_days={ForecastDays}&timezone=GMT";

    public async Task<ModelsResult> GetAsync(Site site, CancellationToken cancellationToken = default)
    {
        var latitude = site.LatitudeDeg.ToString("0.00", CultureInfo.InvariantCulture);
        var longitude = site.LongitudeDeg.ToString("0.00", CultureInfo.InvariantCulture);

        var cached = ReadCache(latitude, longitude);
        if (cached is { } entry && entry.FetchedAt + KeepFor > _clock() && TryParse(entry) is { } fresh)
            return new ModelsResult(fresh, null, Attribution, FromCache: true);

        using var request = new HttpRequestMessage(HttpMethod.Get, RequestUri(latitude, longitude));
        request.Headers.TryAddWithoutValidation("User-Agent", _userAgent);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(DefaultTimeout);

        string problem;
        try
        {
            using var response = await _http.SendAsync(request, timeout.Token);
            var body = await response.Content.ReadAsStringAsync(timeout.Token);
            var now = _clock();
            try
            {
                // Open-Meteo says why it refused in the body ({"error": true, "reason": ...}), so a refusal is parsed for its reason too.
                var snapshot = OpenMeteoForecast.Parse(body, Models, now.UtcDateTime);
                if (response.StatusCode == HttpStatusCode.OK)
                {
                    WriteCache(latitude, longitude, new CacheEntry(now, body));
                    return new ModelsResult(snapshot, null, Attribution, FromCache: false);
                }
                problem = $"Open-Meteo answered {(int)response.StatusCode} {response.ReasonPhrase}".TrimEnd();
            }
            catch (WeatherException ex)
            {
                problem = response.StatusCode == HttpStatusCode.OK || ex.Message.StartsWith("Open-Meteo", StringComparison.Ordinal)
                    ? ex.Message
                    : $"Open-Meteo answered {(int)response.StatusCode} {response.ReasonPhrase}".TrimEnd();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            problem = "the request timed out";
        }
        catch (HttpRequestException ex)
        {
            problem = $"network error: {ex.Message}";
        }

        // Offline or refused: an answer from the last day is better than none, and says it is kept.
        if (cached is { } old && old.FetchedAt + UseOfflineFor > _clock() && TryParse(old) is { } kept)
            return new ModelsResult(kept, problem, Attribution, FromCache: true, Kept: true);
        return new ModelsResult(null, problem, Attribution, FromCache: false);
    }

    private static ModelsSnapshot? TryParse(CacheEntry entry)
    {
        try
        {
            return OpenMeteoForecast.Parse(entry.Body, Models, entry.FetchedAt.UtcDateTime);
        }
        catch (WeatherException)
        {
            return null;
        }
    }

    private sealed record CacheEntry(DateTimeOffset FetchedAt, string Body);

    private string? CachePath(string latitude, string longitude) =>
        _cacheFolder is null ? null : Path.Combine(_cacheFolder, $"open-meteo-{latitude}-{longitude}.json");

    private CacheEntry? ReadCache(string latitude, string longitude)
    {
        try
        {
            return CachePath(latitude, longitude) is { } path && File.Exists(path)
                ? JsonSerializer.Deserialize<CacheEntry>(File.ReadAllText(path))
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private void WriteCache(string latitude, string longitude, CacheEntry entry)
    {
        try
        {
            if (CachePath(latitude, longitude) is not { } path)
                return;

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(entry));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the cache is optional
        }
    }
}
