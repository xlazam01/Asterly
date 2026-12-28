using System.Globalization;
using System.Net;
using System.Text.Json;
using Planner.Engine;

namespace Planner.Weather;

/// <summary>
/// Fetches the MET Norway locationforecast 2.0 forecast for a Site, following the service's terms: an identifying
/// User-Agent, coordinates rounded to four decimals, no repeat requests before the Expires time (an on-disk cache),
/// conditional requests with If-Modified-Since afterwards, and the attribution kept with every result.
/// </summary>
public sealed class MetNorwayClient : IWeatherSource
{
    public const string Attribution = "Weather data from MET Norway (api.met.no), licensed CC BY 4.0 and NLOD";

    private const string Endpoint = "https://api.met.no/weatherapi/locationforecast/2.0/complete";
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    private readonly HttpClient _http;
    private readonly string _userAgent;
    private readonly string? _cacheFolder;
    private readonly Func<DateTimeOffset> _clock;
    private readonly TimeSpan _timeout;

    /// <param name="userAgent">Identifies the application and a contact, as MET Norway requires.</param>
    /// <param name="cacheFolder">Where forecasts are kept until they expire; null for no cache.</param>
    public MetNorwayClient(
        HttpClient http, string userAgent, string? cacheFolder = null, Func<DateTimeOffset>? clock = null, TimeSpan? timeout = null)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
            throw new ArgumentException("MET Norway requires a User-Agent that identifies the application.", nameof(userAgent));
        if (userAgent.Any(char.IsControl))
            throw new ArgumentException("The User-Agent must be a single line of text.", nameof(userAgent));

        _http = http;
        _userAgent = userAgent;
        _cacheFolder = cacheFolder;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _timeout = timeout ?? DefaultTimeout;
    }

    public async Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default)
    {
        var latitude = site.LatitudeDeg.ToString("0.0000", CultureInfo.InvariantCulture);
        var longitude = site.LongitudeDeg.ToString("0.0000", CultureInfo.InvariantCulture);
        var altitude = Math.Round(site.ElevationM).ToString("0", CultureInfo.InvariantCulture);

        var cached = ReadCache(latitude, longitude);
        if (cached is { Expires: { } expires } && expires > _clock() && TryParse(cached.Body) is { } fresh)
            return new WeatherResult(fresh, null, Attribution, FromCache: true);

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Endpoint}?lat={latitude}&lon={longitude}&altitude={altitude}");
        // Sent as given: contact details such as a web address are not valid "product" tokens for .NET's header parser.
        request.Headers.TryAddWithoutValidation("User-Agent", _userAgent);
        if (cached?.LastModified is { } lastModified)
            request.Headers.IfModifiedSince = lastModified;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_timeout);

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, timeout.Token);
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

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.NotModified && cached is not null && TryParse(cached.Body) is { } same)
            {
                WriteCache(latitude, longitude, cached with { Expires = response.Content.Headers.Expires ?? cached.Expires });
                return new WeatherResult(same, null, Attribution, FromCache: true);
            }

            if (response.StatusCode != HttpStatusCode.OK)
                return Failed($"MET Norway answered {(int)response.StatusCode} {response.ReasonPhrase}".TrimEnd());

            string body;
            try
            {
                body = await response.Content.ReadAsStringAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException)
            {
                return Failed("the response could not be read in time");
            }

            ConditionsSnapshot snapshot;
            try
            {
                snapshot = MetNorwayForecast.Parse(body);
            }
            catch (WeatherException ex)
            {
                return Failed(ex.Message);
            }

            if (response.Content.Headers.Expires is not null)
                WriteCache(latitude, longitude,
                    new CacheEntry(response.Content.Headers.Expires, response.Content.Headers.LastModified, body));

            return new WeatherResult(snapshot, null, Attribution, FromCache: false);
        }
    }

    private static WeatherResult Failed(string problem) => new(null, problem, Attribution, FromCache: false);

    private static ConditionsSnapshot? TryParse(string body)
    {
        try
        {
            return MetNorwayForecast.Parse(body);
        }
        catch (WeatherException)
        {
            return null;
        }
    }

    private sealed record CacheEntry(DateTimeOffset? Expires, DateTimeOffset? LastModified, string Body);

    private string? CachePath(string latitude, string longitude) =>
        _cacheFolder is null ? null : Path.Combine(_cacheFolder, $"met-{latitude}-{longitude}.json");

    private CacheEntry? ReadCache(string latitude, string longitude)
    {
        try
        {
            var entry = CachePath(latitude, longitude) is { } path && File.Exists(path)
                ? JsonSerializer.Deserialize<CacheEntry>(File.ReadAllText(path))
                : null;

            // An entry whose body cannot be read would also poison conditional requests, so it counts as no entry.
            return entry is not null && TryParse(entry.Body) is not null ? entry : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null; // a bad cache is just a cache miss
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
            // the cache is optional; failing to write it must not fail the forecast
        }
    }
}
