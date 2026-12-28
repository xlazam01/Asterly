using System.Net;
using System.Text.Json;
using Planner.Engine;

namespace Planner.Core;

/// <summary>One map tile of the Site's map (#218): its column and row in the 3 x 3 block, and its tile numbers at the zoom.</summary>
public sealed record MapTile(int Column, int Row, int X, int Y, int Zoom)
{
    public string Url => $"https://tile.openstreetmap.org/{Zoom}/{X}/{Y}.png";

    public string CacheName => $"{Zoom}-{X}-{Y}.png";
}

/// <summary>
/// The Site's map (#218): the 3 x 3 OpenStreetMap tiles round it at one of three zooms, and where the Site falls in that block, in
/// pixels from its top left corner (each tile is 256 pixels). The 3 x 3 is what the map shows, so it is the whole viewport and never
/// more (the tile usage policy allows the viewport only, no pre-seeding).
/// </summary>
public sealed record SiteMap(IReadOnlyList<MapTile> Tiles, double SiteX, double SiteY, int Zoom)
{
    /// <summary>The three zooms, wide to close: about 19 km, 5 km and 1.2 km across the 3 x 3 in central Europe.</summary>
    public static readonly IReadOnlyList<int> Zooms = new[] { 12, 14, 16 };

    /// <summary>The zoom shown first.</summary>
    public const int DefaultZoom = 14;

    public const int TileSize = 256;

    /// <summary>OpenStreetMap's attribution, shown on the map (its tile usage policy requires it).</summary>
    public const string Attribution = "© OpenStreetMap contributors";

    /// <summary>Web Mercator tile numbers, as the OpenStreetMap wiki gives them ("Slippy map tilenames").</summary>
    public static SiteMap For(Site site, int zoom = DefaultZoom)
    {
        var n = 1 << zoom;
        var x = (site.LongitudeDeg + 180.0) / 360.0 * n;
        var lat = site.LatitudeDeg * Math.PI / 180.0;
        var y = (1.0 - Math.Log(Math.Tan(lat) + 1.0 / Math.Cos(lat)) / Math.PI) / 2.0 * n;
        var centreX = (int)Math.Floor(x);
        var centreY = (int)Math.Floor(y);
        var tiles = new List<MapTile>();
        for (var row = 0; row < 3; row++)
            for (var column = 0; column < 3; column++)
                tiles.Add(new MapTile(column, row, ((centreX + column - 1) % n + n) % n, Math.Clamp(centreY + row - 1, 0, n - 1), zoom));
        return new SiteMap(tiles, (x - centreX + 1) * TileSize, (y - centreY + 1) * TileSize, zoom);
    }
}

/// <summary>Where the Site's map tiles come from; a tile is a local file path, or null with the problem in words.</summary>
public interface IMapTileSource
{
    /// <summary>A tile already in the cache, whatever its age, without asking the network; null when it is not there.</summary>
    string? Cached(MapTile tile);

    /// <summary>
    /// The tile from the cache while its cache time runs, else from OpenStreetMap (a conditional request when a copy is kept).
    /// <paramref name="revalidate"/> asks again even for a tile still in its cache time (Reload map), always conditionally.
    /// A kept copy is returned with the problem when the request fails.
    /// </summary>
    Task<(string? Path, string? Problem)> GetAsync(MapTile tile, bool revalidate = false, CancellationToken cancellationToken = default);
}

/// <summary>What is kept beside a cached tile: when its cache time ends and the validators for a conditional request.</summary>
public sealed record MapTileMeta(DateTimeOffset Fetched, DateTimeOffset Expires, string? ETag, DateTimeOffset? LastModified);

/// <summary>
/// Fetches OpenStreetMap tiles, one request at a time, with an identifying User-Agent, and keeps each in a local cache (never the
/// synced data folder) as the tile usage policy asks: a tile is not asked for again while its Cache-Control max-age or Expires runs,
/// and never sooner than 7 days; after that it is asked with If-None-Match / If-Modified-Since, and a 304 keeps the copy. No
/// Cache-Control or Pragma header is sent. Failures come back as a written problem.
/// </summary>
public sealed class HttpMapTileSource(HttpClient http, string cacheFolder, string userAgent, Func<DateTimeOffset>? clock = null) : IMapTileSource
{
    private const int MaxBytes = 1024 * 1024;

    /// <summary>The tile usage policy's floor: a tile is kept at least 7 days, whatever its headers say.</summary>
    public static readonly TimeSpan MinimumKeep = TimeSpan.FromDays(7);

    private readonly Func<DateTimeOffset> _clock = clock ?? (() => DateTimeOffset.UtcNow);

    public static string DefaultCacheFolder() =>
        Path.Combine(AppFolders.LocalData(), "map-tiles");

    private string PathOf(MapTile tile) => Path.Combine(cacheFolder, tile.CacheName);

    private string MetaPathOf(MapTile tile) => PathOf(tile) + ".json";

    public string? Cached(MapTile tile)
    {
        var path = PathOf(tile);
        return File.Exists(path) ? path : null;
    }

    /// <summary>The kept validators and cache time of a tile; null for a tile without them (one kept before #218 went offline).</summary>
    public MapTileMeta? Meta(MapTile tile)
    {
        try
        {
            return File.Exists(MetaPathOf(tile)) ? JsonSerializer.Deserialize<MapTileMeta>(File.ReadAllText(MetaPathOf(tile))) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public async Task<(string? Path, string? Problem)> GetAsync(MapTile tile, bool revalidate = false, CancellationToken cancellationToken = default)
    {
        var cached = Cached(tile);
        var meta = cached is null ? null : Meta(tile);
        var now = _clock();
        if (cached is not null && !revalidate && meta is not null && now < meta.Expires)
            return (cached, null);

        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Get, tile.Url);
            message.Headers.TryAddWithoutValidation("User-Agent", userAgent);
            if (cached is not null && meta?.ETag is { } etag)
                message.Headers.TryAddWithoutValidation("If-None-Match", etag);
            if (cached is not null)
                message.Headers.IfModifiedSince = meta?.LastModified ?? meta?.Fetched ?? new DateTimeOffset(File.GetLastWriteTimeUtc(cached));
            using var response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            if (response.StatusCode == HttpStatusCode.NotModified && cached is not null)
            {
                SaveMeta(tile, new MapTileMeta(now, ExpiresFrom(response, now), ETagOf(response) ?? meta?.ETag,
                    response.Content.Headers.LastModified ?? meta?.LastModified));
                return (cached, null);
            }

            if (!response.IsSuccessStatusCode)
                return (cached, $"OpenStreetMap answered {(int)response.StatusCode} ({response.ReasonPhrase ?? ((HttpStatusCode)response.StatusCode).ToString()}).");
            if (response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) != true)
                return (cached, "OpenStreetMap did not return an image.");

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            if (bytes.Length > MaxBytes)
                return (cached, "A map tile was larger than 1 MB; not used.");

            Directory.CreateDirectory(cacheFolder);
            var path = PathOf(tile);
            await File.WriteAllBytesAsync(path + ".part", bytes, cancellationToken);
            File.Move(path + ".part", path, overwrite: true);
            SaveMeta(tile, new MapTileMeta(now, ExpiresFrom(response, now), ETagOf(response), response.Content.Headers.LastModified));
            return (path, null);
        }
        catch (HttpRequestException ex)
        {
            return (cached, $"OpenStreetMap could not be reached: {ex.Message}.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (cached, "OpenStreetMap did not answer in time.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (cached, $"A map tile could not be saved: {ex.Message}.");
        }
    }

    /// <summary>The end of the cache time: max-age (less Age) over Expires, and never sooner than <see cref="MinimumKeep"/>.</summary>
    public static DateTimeOffset ExpiresFrom(HttpResponseMessage response, DateTimeOffset now)
    {
        DateTimeOffset? fromHeaders = null;
        if (response.Headers.CacheControl?.MaxAge is { } maxAge)
            fromHeaders = now + maxAge - (response.Headers.Age ?? TimeSpan.Zero);
        else if (response.Content.Headers.Expires is { } expires)
            fromHeaders = expires;
        var floor = now + MinimumKeep;
        return fromHeaders is { } h && h > floor ? h : floor;
    }

    private static string? ETagOf(HttpResponseMessage response) => response.Headers.ETag?.ToString();

    private void SaveMeta(MapTile tile, MapTileMeta meta)
    {
        Directory.CreateDirectory(cacheFolder);
        var path = MetaPathOf(tile);
        File.WriteAllText(path + ".part", JsonSerializer.Serialize(meta));
        File.Move(path + ".part", path, overwrite: true);
    }
}

/// <summary>
/// Loads a map's tiles one request at a time and stops at the first failure (#218). <see cref="ShownAsync"/> is the Site page's map in
/// view: only its 3 x 3, and only tiles missing or past their cache time. <see cref="ReloadAsync"/> is Settings › Sites' Reload map: it
/// asks again, conditionally, for the Site's tiles already kept at any of the three zooms, and fetches none that were never shown.
/// </summary>
public static class SiteMapLoad
{
    /// <summary>Each tile's path in the map's order (null where none is kept), and the first problem.</summary>
    public static async Task<(IReadOnlyList<string?> Paths, string? Problem)> ShownAsync(SiteMap map, IMapTileSource source,
        Action<IReadOnlyList<string?>>? progress = null, CancellationToken cancellationToken = default)
    {
        var paths = map.Tiles.Select(source.Cached).ToList();
        for (var i = 0; i < map.Tiles.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (path, problem) = await source.GetAsync(map.Tiles[i], cancellationToken: cancellationToken);
            paths[i] = path ?? paths[i];
            progress?.Invoke(paths.ToList());
            if (problem is not null)
                return (paths, problem);
        }

        return (paths, null);
    }

    /// <summary>How many kept tiles were asked again, and the first problem; nothing is asked for a Site whose map was never shown.</summary>
    public static async Task<(int Asked, string? Problem)> ReloadAsync(Site site, IMapTileSource source, CancellationToken cancellationToken = default)
    {
        var asked = 0;
        foreach (var zoom in SiteMap.Zooms)
            foreach (var tile in SiteMap.For(site, zoom).Tiles.Where(t => source.Cached(t) is not null))
            {
                cancellationToken.ThrowIfCancellationRequested();
                asked++;
                var (_, problem) = await source.GetAsync(tile, revalidate: true, cancellationToken);
                if (problem is not null)
                    return (asked, problem);
            }

        return (asked, null);
    }
}
