using System.Globalization;
using System.Net;
using System.Text.Json;
using Planner.Engine;

namespace Planner.Weather;

/// <summary>
/// Fetches the 7Timer! ASTRO forecast (seeing and transparency, about 3 days) for a Site. The service asks for no key and
/// allows non-commercial use; it updates four times a day, so an answer is kept for three hours. The Site's
/// coordinates leave the machine, so they go over HTTPS, rounded to about a kilometre, and only when the owner has ticked it.
/// </summary>
public sealed class SevenTimerClient : ISeeingSource
{
    public const string Attribution = "Seeing and transparency forecast from 7Timer! (www.7timer.info), free for non-commercial use, no warranty";

    private const string Endpoint = "https://www.7timer.info/bin/api.pl";
    private static readonly TimeSpan KeepFor = TimeSpan.FromHours(3);
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    private readonly HttpClient _http;
    private readonly string _userAgent;
    private readonly string? _cacheFolder;
    private readonly Func<DateTimeOffset> _clock;

    public SevenTimerClient(HttpClient http, string userAgent, string? cacheFolder = null, Func<DateTimeOffset>? clock = null)
    {
        if (string.IsNullOrWhiteSpace(userAgent) || userAgent.Any(char.IsControl))
            throw new ArgumentException("A single-line User-Agent that names the application is required.", nameof(userAgent));

        _http = http;
        _userAgent = userAgent;
        _cacheFolder = cacheFolder;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public async Task<SeeingResult> GetAsync(Site site, CancellationToken cancellationToken = default)
    {
        // A hundredth of a degree, about 1 km: the forecast grid is far coarser, and the exact place stays on this PC.
        var latitude = site.LatitudeDeg.ToString("0.00", CultureInfo.InvariantCulture);
        var longitude = site.LongitudeDeg.ToString("0.00", CultureInfo.InvariantCulture);

        if (ReadCache(latitude, longitude) is { } cached && cached.FetchedAt + KeepFor > _clock() && TryParse(cached.Body) is { } fresh)
            return new SeeingResult(fresh, null, Attribution, FromCache: true);

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Endpoint}?lon={longitude}&lat={latitude}&product=astro&output=json");
        request.Headers.TryAddWithoutValidation("User-Agent", _userAgent);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(DefaultTimeout);

        try
        {
            using var response = await _http.SendAsync(request, timeout.Token);
            if (response.StatusCode != HttpStatusCode.OK)
                return Failed($"7Timer! answered {(int)response.StatusCode} {response.ReasonPhrase}".TrimEnd());

            var body = await response.Content.ReadAsStringAsync(timeout.Token);
            SeeingSnapshot snapshot;
            try
            {
                snapshot = SevenTimerForecast.Parse(body);
            }
            catch (WeatherException ex)
            {
                return Failed(ex.Message);
            }

            WriteCache(latitude, longitude, new CacheEntry(_clock(), body));
            return new SeeingResult(snapshot, null, Attribution, FromCache: false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return Failed("the request timed out");
        }
        catch (HttpRequestException ex)
        {
            return Failed($"network error: {ex.Message}");
        }
    }

    private static SeeingResult Failed(string problem) => new(null, problem, Attribution, FromCache: false);

    private static SeeingSnapshot? TryParse(string body)
    {
        try
        {
            return SevenTimerForecast.Parse(body);
        }
        catch (WeatherException)
        {
            return null;
        }
    }

    private sealed record CacheEntry(DateTimeOffset FetchedAt, string Body);

    private string? CachePath(string latitude, string longitude) =>
        _cacheFolder is null ? null : Path.Combine(_cacheFolder, $"7timer-{latitude}-{longitude}.json");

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
