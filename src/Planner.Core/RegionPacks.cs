using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Planner.Core;

/// <summary>
/// A region pack before it is downloaded (#326): the HiPS tiles of one survey at one order that cover a disc of sky, how many there
/// are and about how much they weigh, so the user sees the size before anything is fetched.
/// </summary>
public sealed record RegionPackPlan(SkySurvey Survey, double RaDeg, double DecDeg, double RadiusDeg, int Order, IReadOnlyList<long> Tiles,
    int? CountedFromArea = null)
{
    /// <summary>A pack this large is refused: about 2 hours at one tile every 1.5 s.</summary>
    public const int MaxTiles = 5000;

    public const double MaxRadiusDeg = 30;

    /// <summary>The tiles of the disc, less those wholly outside the survey's declinations (Pan-STARRS south of -30 degrees).</summary>
    public static RegionPackPlan For(SkySurvey survey, double raDeg, double decDeg, double radiusDeg, int order)
    {
        var radius = Math.Clamp(radiusDeg, 0.1, MaxRadiusDeg);
        // Far too many tiles are counted from the area alone, so a huge disc at a deep order is not walked tile by tile.
        var capArea = 2 * Math.PI * (1 - Math.Cos(radius * Math.PI / 180));
        var byArea = capArea / (4 * Math.PI / Healpix.PixelCount(order));
        if (byArea > 4 * MaxTiles)
            return new RegionPackPlan(survey, raDeg, decDeg, radius, order, Array.Empty<long>(), (int)Math.Min(int.MaxValue, Math.Round(byArea)));

        var margin = Healpix.PixelSizeDeg(order);
        var tiles = Healpix.DiscPixels(order, raDeg, decDeg, radius)
            .Where(t => Healpix.NestToAng(order, t).DecDeg is var dec && dec + margin >= survey.MinDecDeg && dec - margin <= survey.MaxDecDeg)
            .ToList();
        return new RegionPackPlan(survey, raDeg, decDeg, radius, order, tiles);
    }

    /// <summary>The tiles to fetch, or about how many there would be when the pack is far too large to list.</summary>
    public int TileCount => CountedFromArea ?? Tiles.Count;

    public long EstimatedBytes => (long)TileCount * Survey.TileBytes;

    /// <summary>At one tile every <see cref="SurveyPrefetch.DefaultDelay"/>.</summary>
    public TimeSpan EstimatedTime => TimeSpan.FromSeconds(TileCount * SurveyPrefetch.DefaultDelay.TotalSeconds);

    /// <summary>The detail of the pack: arcseconds per pixel at its order.</summary>
    public double ArcsecPerPixel => Healpix.PixelSizeDeg(Order + (int)Math.Round(Math.Log2(Survey.TileWidth))) * 3600;

    public bool TooLarge => TileCount > MaxTiles;

    /// <summary>The order whose tile pixels are no larger than a picture's, capped at the survey's deepest order.</summary>
    public static int OrderFor(SkySurvey survey, double arcsecPerPixel)
    {
        var depth = (int)Math.Round(Math.Log2(survey.TileWidth));
        for (var order = 0; order < survey.MaxOrder; order++)
        {
            if (Healpix.PixelSizeDeg(order + depth) * 3600 <= arcsecPerPixel)
                return order;
        }

        return survey.MaxOrder;
    }

    /// <summary>"312 tiles, about 31 MB, about 8 min", in plain words for the estimate line.</summary>
    public string Estimate =>
        $"{TileCount.ToString(CultureInfo.InvariantCulture)} tiles, about {Megabytes(EstimatedBytes)}, {Minutes(EstimatedTime)}";

    public static string Megabytes(long bytes) =>
        bytes < 1_000_000 ? $"{Math.Max(1, bytes / 1000).ToString(CultureInfo.InvariantCulture)} kB" : $"{(bytes / 1e6).ToString(bytes < 10_000_000 ? "0.0" : "0", CultureInfo.InvariantCulture)} MB";

    private static string Minutes(TimeSpan time) =>
        time.TotalMinutes < 1 ? "under a minute"
        : time.TotalMinutes < 90 ? $"about {Math.Ceiling(time.TotalMinutes).ToString("0", CultureInfo.InvariantCulture)} min"
        : $"about {time.TotalHours.ToString("0.0", CultureInfo.InvariantCulture)} h";
}

/// <summary>A region pack on disk: its folder, what it was asked to hold and how much of it is there.</summary>
public sealed record RegionPack(string Folder, string Name, SkySurvey Survey, double RaDeg, double DecDeg, double RadiusDeg, int Order,
    int TileCount, int TilesOnDisk, long BytesOnDisk)
{
    public bool Complete => TilesOnDisk >= TileCount;
}

/// <summary>
/// The region packs in Asterly's own folder (<c>%LOCALAPPDATA%\Asterly\hips-packs</c>): each a HiPS folder (a properties file and the
/// tiles) plus <c>asterly-pack.json</c> with the area asked for, so the local HiPS source reads a pack like any HiPS. Packs are the
/// user's own copies, never bundled or shared. Deleting a pack removes only its own folder under this one.
/// </summary>
public sealed class RegionPackStore
{
    public const string PackFile = "asterly-pack.json";

    /// <summary>The pack file before the rename (docs/adr/0014), renamed to <see cref="PackFile"/> when a pack is listed.</summary>
    public const string LegacyPackFile = "jasno-pack.json";

    public string Root { get; }

    public RegionPackStore(string root) => Root = root;

    public static string DefaultRoot() =>
        Path.Combine(AppFolders.LocalData(), "hips-packs");

    /// <summary>The folders of every pack, for the local HiPS source.</summary>
    public IReadOnlyList<string> Folders() =>
        Directory.Exists(Root) ? Directory.EnumerateDirectories(Root).Where(HasPackFile).Order().ToList() : Array.Empty<string>();

    private static bool HasPackFile(string folder)
    {
        var path = Path.Combine(folder, PackFile);
        var legacy = Path.Combine(folder, LegacyPackFile);
        if (!File.Exists(path) && File.Exists(legacy))
        {
            try
            {
                File.Move(legacy, path);
            }
            catch (IOException)
            {
                return false;
            }
        }

        return File.Exists(path);
    }

    public IReadOnlyList<RegionPack> List() => Folders().Select(Read).OfType<RegionPack>().ToList();

    public static RegionPack? Read(string folder)
    {
        try
        {
            var node = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, PackFile)));
            if (node is null)
                return null;
            var survey = SkySurveys.ForHipsId(node["survey"]?.GetValue<string>());
            if (survey is null)
                return null;
            var order = node["order"]!.GetValue<int>();
            var tiles = node["tiles"] is JsonArray list ? list.Select(t => t!.GetValue<long>()).ToList() : new List<long>();
            int onDisk = 0;
            long bytes = 0;
            foreach (var tile in tiles)
            {
                var file = new FileInfo(HipsFolder.TilePath(folder, order, tile));
                if (file.Exists)
                {
                    onDisk++;
                    bytes += file.Length;
                }
            }

            return new RegionPack(folder, node["name"]?.GetValue<string>() ?? Path.GetFileName(folder), survey,
                node["ra"]!.GetValue<double>(), node["dec"]!.GetValue<double>(), node["radius"]!.GetValue<double>(), order, tiles.Count, onDisk, bytes);
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or NullReferenceException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Makes the pack's folder with its properties and plan (the tiles come later, from <see cref="RegionPackDownload"/>). The same
    /// survey, area and order is the same folder, so asking again continues a pack that stopped.
    /// </summary>
    public string Create(RegionPackPlan plan, string name)
    {
        string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        var slug = new string(name.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-').ToArray()).Trim('-');
        var surveySlug = plan.Survey.Name.Split(' ')[0].ToLowerInvariant().Replace("-", "");
        var folder = Path.Combine(Root, $"{surveySlug}-{(slug.Length == 0 ? "area" : slug)}-r{N(plan.RadiusDeg)}-o{plan.Order}");
        Directory.CreateDirectory(folder);

        var properties = string.Join("\n", new[]
        {
            "# A region pack made by Asterly: part of a HiPS, downloaded for the user's own use.",
            $"creator_did = {plan.Survey.CreatorDid}",
            $"obs_title = {plan.Survey.Name} (region pack)",
            $"obs_copyright = {plan.Survey.SourceCredit}",
            $"hips_order = {plan.Order}",
            $"hips_tile_width = {plan.Survey.TileWidth}",
            "hips_tile_format = jpeg",
            "hips_frame = equatorial",
            $"hips_service_url = {plan.Survey.ServiceUrl}",
        }) + "\n";
        File.WriteAllText(Path.Combine(folder, HipsFolder.PropertiesFile), properties);

        var json = new JsonObject
        {
            ["name"] = name,
            ["survey"] = plan.Survey.Id,
            ["ra"] = plan.RaDeg,
            ["dec"] = plan.DecDeg,
            ["radius"] = plan.RadiusDeg,
            ["order"] = plan.Order,
            ["created"] = DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture),
            ["tiles"] = new JsonArray(plan.Tiles.Select(t => (JsonNode)t).ToArray()),
        };
        var path = Path.Combine(folder, PackFile);
        File.WriteAllText(path + ".part", json.ToJsonString());
        File.Move(path + ".part", path, overwrite: true);
        return folder;
    }

    /// <summary>Deletes a pack's folder; anything that is not a pack folder directly under the root is refused.</summary>
    public bool Delete(string folder)
    {
        var root = Path.GetFullPath(Root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(folder);
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || Path.GetDirectoryName(full.TrimEnd(Path.DirectorySeparatorChar)) + Path.DirectorySeparatorChar != root
            || !File.Exists(Path.Combine(full, PackFile)))
            return false;
        Directory.Delete(full, recursive: true);
        return true;
    }
}

/// <summary>How far a pack download got: tiles fetched now, tiles already there, the total, and why it stopped, if it did.</summary>
public sealed record RegionPackProgress(int Fetched, int AlreadyThere, int Total, string? Stopped = null)
{
    public int Done => Fetched + AlreadyThere;
}

/// <summary>
/// Downloads a pack's tiles from the survey's CDS HiPS server (its mirror when the first host fails), one request at a time with a
/// pause between them, skipping tiles already on disk, and stops at the first tile neither host gives. Started only by the user,
/// after the estimate was shown, and never while Offline (the caller checks).
/// </summary>
public static class RegionPackDownload
{
    public const int MaxTileBytes = 2 * 1024 * 1024;

    /// <summary>The identifying User-Agent the picture services are asked with, as the cutouts are.</summary>
    public const string UserAgent = "Asterly/0.1 (+https://github.com/xlazam01/Asterly)";

    public static readonly TimeSpan TileTimeout = TimeSpan.FromSeconds(20);

    public static async Task<RegionPackProgress> RunAsync(
        HttpClient http, string userAgent, string folder, IProgress<RegionPackProgress>? progress = null, TimeSpan? delay = null,
        CancellationToken cancellationToken = default)
    {
        var pack = RegionPackStore.Read(folder) ?? throw new InvalidOperationException("Not a region pack: " + folder);
        var node = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, RegionPackStore.PackFile)))!;
        var tiles = ((JsonArray)node["tiles"]!).Select(t => t!.GetValue<long>()).ToList();
        var pause = delay ?? SurveyPrefetch.DefaultDelay;
        var hosts = new[] { pack.Survey.ServiceUrl, pack.Survey.ServiceUrl.Replace("//alasky.", "//alaskybis.", StringComparison.Ordinal) }.Distinct().ToList();

        int fetched = 0, there = 0;
        var report = () => new RegionPackProgress(fetched, there, tiles.Count);
        foreach (var tile in tiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = HipsFolder.TilePath(folder, pack.Order, tile);
            if (File.Exists(path))
            {
                there++;
                continue;
            }

            string? problem = null;
            byte[]? bytes = null;
            foreach (var host in hosts)
            {
                (bytes, problem) = await FetchAsync(http, userAgent, $"{host}/Norder{pack.Order}/Dir{tile / 10000 * 10000}/Npix{tile}.jpg", cancellationToken);
                if (bytes is not null)
                    break;
            }

            if (bytes is null)
            {
                var stopped = report() with { Stopped = problem };
                progress?.Report(stopped);
                return stopped;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path + ".part", bytes, cancellationToken);
            File.Move(path + ".part", path, overwrite: true);
            fetched++;
            progress?.Report(report());
            if (pause > TimeSpan.Zero)
                await Task.Delay(pause, cancellationToken);
        }

        var done = report();
        progress?.Report(done);
        return done;
    }

    private static async Task<(byte[]? Bytes, string? Problem)> FetchAsync(HttpClient http, string userAgent, string url, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TileTimeout);
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Get, url);
            message.Headers.TryAddWithoutValidation("User-Agent", userAgent);
            using var response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
                return (null, $"The HiPS server answered {(int)response.StatusCode} ({response.ReasonPhrase ?? ((HttpStatusCode)response.StatusCode).ToString()}) for {new Uri(url).Host}.");
            if (response.Content.Headers.ContentType?.MediaType?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) != true)
                return (null, "The HiPS server did not return an image.");
            if (response.Content.Headers.ContentLength > MaxTileBytes)
                return (null, "A tile is larger than 2 MB; not used.");
            var bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token);
            return bytes.Length > MaxTileBytes ? (null, "A tile is larger than 2 MB; not used.") : (bytes, null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (null, $"The HiPS server did not answer within {TileTimeout.TotalSeconds:0} s.");
        }
        catch (HttpRequestException ex)
        {
            return (null, $"The HiPS server could not be reached: {ex.Message}.");
        }
    }
}
