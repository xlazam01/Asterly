using System.Globalization;
using System.Xml.Linq;
using SkiaSharp;

namespace Planner.Core;

/// <summary>One plate of N.I.N.A.'s Framing Assistant offline cache: a north-up, east-left JPEG centred on RA/Dec.</summary>
public sealed record NinaPlate(double RaDeg, double DecDeg, double FovWidthDeg, double FovHeightDeg, string Path);

/// <summary>
/// N.I.N.A.'s "Offline Sky Map Cache" (the Full download from nighttime-imaging.eu): plain JPEG plates and a CacheInfo.xml index
/// (docs/research/offline-sky-images.md). Asterly reads the folder the owner unpacked and never copies or redistributes it. Only the
/// shipped DSS plates (Source Hips2FitsSurvey, rotation 0) are used; plates NINA cached from other sources have another look and
/// scale. A picture is cut from the plates by sampling them through the tangent projection, so it matches what hips2fits draws
/// for the same request, at the plates' coarser scale (about 9 arcsec per pixel). Plate seams are not blended.
/// </summary>
public sealed class NinaSkyCache
{
    public const string IndexFile = "CacheInfo.xml";
    public const string ShippedSource = "Hips2FitsSurvey";

    public const string Credit =
        "Digitized Sky Survey, STScI/NASA, via the offline sky map cache of N.I.N.A. (nighttime-imaging.eu), made with hips2fits, CDS Strasbourg.";

    private const double Degrees = Math.PI / 180.0;
    private const int JpegQuality = 90;

    public IReadOnlyList<NinaPlate> Plates { get; }

    private NinaSkyCache(IReadOnlyList<NinaPlate> plates) => Plates = plates;

    /// <summary>The cache in <paramref name="folder"/>, or null when it has no readable index or no usable plate.</summary>
    public static NinaSkyCache? Open(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
            return null;
        var index = Path.Combine(folder, IndexFile);
        if (!File.Exists(index))
            return null;

        try
        {
            var plates = new List<NinaPlate>();
            foreach (var image in XDocument.Load(index).Descendants("Image"))
            {
                double? Number(string name) =>
                    double.TryParse((string?)image.Attribute(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

                var file = (string?)image.Attribute("FileName");
                if ((string?)image.Attribute("Source") != ShippedSource || string.IsNullOrWhiteSpace(file) || Number("Rotation") != 0.0)
                    continue;
                if (Number("RA") is not { } ra || Number("Dec") is not { } dec || Number("FoVW") is not { } fovW || Number("FoVH") is not { } fovH
                    || fovW <= 0 || fovH <= 0)
                    continue;

                var path = Path.Combine(folder, file);
                if (File.Exists(path))
                    plates.Add(new NinaPlate(ra * 15.0, dec, fovW / 60.0, fovH / 60.0, path));
            }

            return plates.Count == 0 ? null : new NinaSkyCache(plates);
        }
        catch (Exception ex) when (ex is IOException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // ---- sky geometry: unit vectors, so projecting needs no trigonometry per pixel ------------------------------------

    private readonly record struct Frame(double Cx, double Cy, double Cz, double Ex, double Ey, double Ez, double Nx, double Ny, double Nz)
    {
        /// <summary>The tangent frame at a point: its unit vector, east (increasing right ascension) and north.</summary>
        public static Frame At(double raDeg, double decDeg)
        {
            double a = raDeg * Degrees, d = decDeg * Degrees;
            double ca = Math.Cos(a), sa = Math.Sin(a), cd = Math.Cos(d), sd = Math.Sin(d);
            return new Frame(cd * ca, cd * sa, sd, -sa, ca, 0, -sd * ca, -sd * sa, cd);
        }
    }

    private static double Scale(double fovDeg) => 2 * Math.Tan(fovDeg * Degrees / 2);

    private sealed class Decoded(NinaPlate plate, int width, int height, byte[] rgba)
    {
        public readonly Frame Frame = Frame.At(plate.RaDeg, plate.DecDeg);
        public readonly int Width = width, Height = height;
        public readonly byte[] Pixels = rgba;
        public readonly double ScaleX = Scale(plate.FovWidthDeg) / width, ScaleY = Scale(plate.FovHeightDeg) / height;
    }

    private IEnumerable<NinaPlate> Near(CutoutRequest request)
    {
        // A plate can touch the picture when its centre is within half the picture's diagonal plus half its own.
        var (w, h) = request.SizeDeg;
        var picture = Math.Sqrt(w * w + h * h) / 2;
        var centre = Frame.At(request.RaDeg, request.DecDeg);
        return Plates.Where(p =>
        {
            var f = Frame.At(p.RaDeg, p.DecDeg);
            var dot = Math.Clamp(f.Cx * centre.Cx + f.Cy * centre.Cy + f.Cz * centre.Cz, -1, 1);
            return Math.Acos(dot) / Degrees <= picture + Math.Sqrt(p.FovWidthDeg * p.FovWidthDeg + p.FovHeightDeg * p.FovHeightDeg) / 2;
        });
    }

    /// <summary>True when the plates hold the whole picture (checked on a grid of points), so no part of it would come out black.</summary>
    public bool Covers(CutoutRequest request) => Coverage(request) >= 1.0;

    /// <summary>The share (0 to 1) of a grid of points over the picture that lies on some plate; 1 when the plates hold the whole picture.</summary>
    public double Coverage(CutoutRequest request)
    {
        if (request.RotationDeg != 0)
            return 0;

        var plates = Near(request).Select(p => (Plate: p, Frame: Frame.At(p.RaDeg, p.DecDeg))).ToList();
        var origin = Frame.At(request.RaDeg, request.DecDeg);
        var (w, h) = request.SizeDeg;
        double halfW = Scale(w) / 2, halfH = Scale(h) / 2;
        var covered = 0;
        for (var i = 0; i <= 4; i++)
        {
            for (var j = 0; j <= 4; j++)
            {
                var (x, y, z) = Direction(origin, (i / 2.0 - 1) * halfW, (j / 2.0 - 1) * halfH);
                if (plates.Any(p => Inside(p.Plate, p.Frame, x, y, z)))
                    covered++;
            }
        }

        return covered / 25.0;
    }

    private static (double X, double Y, double Z) Direction(Frame f, double east, double north)
    {
        double x = f.Cx + east * f.Ex + north * f.Nx, y = f.Cy + east * f.Ey + north * f.Ny, z = f.Cz + east * f.Ez + north * f.Nz;
        var length = Math.Sqrt(x * x + y * y + z * z);
        return (x / length, y / length, z / length);
    }

    private static bool Inside(NinaPlate plate, Frame f, double x, double y, double z)
    {
        var cos = x * f.Cx + y * f.Cy + z * f.Cz;
        if (cos <= 0)
            return false;
        double xi = (x * f.Ex + y * f.Ey + z * f.Ez) / cos, eta = (x * f.Nx + y * f.Ny + z * f.Nz) / cos;
        return Math.Abs(xi) <= Scale(plate.FovWidthDeg) / 2 && Math.Abs(eta) <= Scale(plate.FovHeightDeg) / 2;
    }

    /// <summary>The JPEG of the requested field cut from the plates (north up, east left), or null when a plate cannot be read.</summary>
    public byte[]? Cut(CutoutRequest request)
    {
        var decoded = new List<Decoded>();
        foreach (var plate in Near(request))
        {
            using var codec = SKCodec.Create(plate.Path);
            if (codec is null)
                return null;
            var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Opaque);
            using var bitmap = SKBitmap.Decode(plate.Path, info);
            if (bitmap is null)
                return null;
            decoded.Add(new Decoded(plate, info.Width, info.Height, bitmap.GetPixelSpan().ToArray()));
        }

        if (decoded.Count == 0)
            return null;

        var origin = Frame.At(request.RaDeg, request.DecDeg);
        int outW = request.WidthPx, outH = request.HeightPx;
        var scale = Scale(request.FovDeg) / Math.Max(outW, outH);
        var output = new byte[outW * outH * 4];
        for (var y = 0; y < outH; y++)
        {
            var north = ((outH - 1) / 2.0 - y) * scale;
            for (var x = 0; x < outW; x++)
            {
                var east = ((outW - 1) / 2.0 - x) * scale;
                var (vx, vy, vz) = Direction(origin, east, north);
                var o = (y * outW + x) * 4;
                Sample(decoded, vx, vy, vz, output, o);
            }
        }

        var outInfo = new SKImageInfo(outW, outH, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using var result = new SKBitmap(outInfo);
        System.Runtime.InteropServices.Marshal.Copy(output, 0, result.GetPixels(), output.Length);
        using var image = SKImage.FromBitmap(result);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
        return data?.ToArray();
    }

    /// <summary>Colours one output pixel from the plate that holds the direction most centrally; black where no plate does.</summary>
    private static void Sample(List<Decoded> plates, double vx, double vy, double vz, byte[] output, int offset)
    {
        Decoded? best = null;
        double bestMargin = -1, bestX = 0, bestY = 0;
        foreach (var plate in plates)
        {
            var f = plate.Frame;
            var cos = vx * f.Cx + vy * f.Cy + vz * f.Cz;
            if (cos <= 0)
                continue;
            double xi = (vx * f.Ex + vy * f.Ey + vz * f.Ez) / cos, eta = (vx * f.Nx + vy * f.Ny + vz * f.Nz) / cos;
            // East is to the left, north up.
            double px = (plate.Width - 1) / 2.0 - xi / plate.ScaleX, py = (plate.Height - 1) / 2.0 - eta / plate.ScaleY;
            var margin = 1 - Math.Max(Math.Abs(px - (plate.Width - 1) / 2.0) / (plate.Width / 2.0), Math.Abs(py - (plate.Height - 1) / 2.0) / (plate.Height / 2.0));
            if (margin > bestMargin)
            {
                best = plate;
                bestMargin = margin;
                bestX = px;
                bestY = py;
            }
        }

        if (best is null || bestMargin < 0)
        {
            output[offset] = output[offset + 1] = output[offset + 2] = 0;
            output[offset + 3] = 255;
            return;
        }

        // Bilinear between the four nearest pixels.
        int x0 = Math.Clamp((int)Math.Floor(bestX), 0, best.Width - 1), y0 = Math.Clamp((int)Math.Floor(bestY), 0, best.Height - 1);
        int x1 = Math.Min(x0 + 1, best.Width - 1), y1 = Math.Min(y0 + 1, best.Height - 1);
        double fx = Math.Clamp(bestX - x0, 0, 1), fy = Math.Clamp(bestY - y0, 0, 1);
        for (var c = 0; c < 3; c++)
        {
            double top = best.Pixels[(y0 * best.Width + x0) * 4 + c] * (1 - fx) + best.Pixels[(y0 * best.Width + x1) * 4 + c] * fx;
            double bottom = best.Pixels[(y1 * best.Width + x0) * 4 + c] * (1 - fx) + best.Pixels[(y1 * best.Width + x1) * 4 + c] * fx;
            output[offset + c] = (byte)Math.Round(top * (1 - fy) + bottom * fy);
        }

        output[offset + 3] = 255;
    }
}

/// <summary>
/// Cuts a survey picture from N.I.N.A.'s offline cache when the owner has set its folder and the plates hold the field, and
/// otherwise asks the next source (the network one). A picture already fetched from the network is kept in preference: it has
/// more detail than the plates. With the cache set, a prefetch finds the shortlist already on disk and fetches nothing.
/// </summary>
public sealed class NinaCacheCutoutSource : ICutoutSource
{
    private readonly ICutoutSource _next;
    private readonly Func<string?> _folder;
    private readonly string _cacheFolder;
    private readonly Func<bool> _offline;
    private readonly Func<bool> _preferDownload;
    private string? _openedFolder;
    private NinaSkyCache? _cache;

    /// <param name="preferDownload">
    /// True (the Online choice): the next source is asked even when the plates hold the field, as the survey servers draw it finer;
    /// the plates answer only when it fails. Ignored while offline.
    /// </param>
    public NinaCacheCutoutSource(ICutoutSource next, Func<string?> folder, string cacheFolder, Func<bool>? offline = null, Func<bool>? preferDownload = null)
    {
        _offline = offline ?? (() => false);
        _preferDownload = preferDownload ?? (() => false);
        _next = next;
        _folder = folder;
        _cacheFolder = cacheFolder;
    }

    private NinaSkyCache? Cache()
    {
        var folder = _folder();
        if (folder != _openedFolder)
        {
            _cache = NinaSkyCache.Open(folder);
            _openedFolder = folder;
        }

        return _cache;
    }

    private string PathFor(CutoutRequest request) => Path.Combine(_cacheFolder, request.CacheKey + "-nina.jpg");

    /// <summary>A picture cut from plates that hold only part of the field; used only offline, so it never stands in for a full one.</summary>
    private string PartialPathFor(CutoutRequest request) => Path.Combine(_cacheFolder, request.CacheKey + "-ninapart.jpg");

    /// <summary>On disk: saved, cut before, or held by the plates; offline, plates holding part of the field count too (#334).</summary>
    /// <remarks>Online (prefer download), only a downloaded picture counts, so the caller downloads the rest.</remarks>
    public bool IsCached(CutoutRequest request) =>
        _next.IsCached(request)
        || (request.IsDss && !PrefersDownload && (File.Exists(PathFor(request)) || Cache()?.Covers(request) == true))
        || (request.IsDss && _offline() && (File.Exists(PartialPathFor(request)) || Cache()?.Coverage(request) > 0));

    private bool PrefersDownload => _preferDownload() && !_offline();

    public Task<CutoutResult> GetAsync(CutoutRequest request, CancellationToken cancellationToken = default) => GetAsync(request, null, cancellationToken);

    /// <summary>
    /// True when the next source's saved picture is the one to show. Cached and Offline rank a CDS colour download first, then the
    /// plates (colour), then a SkyView download (greyscale, kept only because CDS did not answer). Online keeps any download.
    /// </summary>
    private bool NextFirst(CutoutRequest request)
    {
        if (!_next.IsCached(request))
            return false;
        if (PrefersDownload)
            return true;

        var key = request.CacheKey;
        var skyViewOnly = !File.Exists(Path.Combine(_cacheFolder, key + ".jpg")) && File.Exists(Path.Combine(_cacheFolder, key + CutoutRequest.SkyViewSuffix));
        return !(skyViewOnly && (File.Exists(PathFor(request)) || Cache()?.Covers(request) == true));
    }

    public async Task<CutoutResult> GetAsync(CutoutRequest request, IProgress<double>? progress, CancellationToken cancellationToken = default)
    {
        // The plates are DSS: another survey (#326) goes straight to the next source.
        if (!request.IsDss)
            return await _next.GetAsync(request, progress, cancellationToken);
        if (NextFirst(request))
            return await _next.GetAsync(request, cancellationToken);

        // Online: the servers first; the plates (or a cut saved before) only when the download fails.
        CutoutResult? downloadFailed = null;
        if (PrefersDownload)
        {
            var downloaded = await _next.GetAsync(request, progress, cancellationToken);
            if (downloaded.Path is not null)
                return downloaded;
            downloadFailed = downloaded;
        }

        var path = PathFor(request);
        if (File.Exists(path))
            return new CutoutResult(path, null, NinaSkyCache.Credit, PictureStatus.NinaCache(File.GetLastWriteTime(path)));

        var cache = Cache();
        var coverage = cache?.Coverage(request) ?? 0;
        // Offline, a cache that holds only part of the field still beats nothing; online the survey servers draw all of it.
        var partial = coverage < 1.0 && coverage > 0 && _offline();
        if (partial && File.Exists(PartialPathFor(request)))
            return new CutoutResult(PartialPathFor(request), null, NinaSkyCache.Credit,
                PictureStatus.NinaCachePartial(coverage, File.GetLastWriteTime(PartialPathFor(request))));

        if (cache is not null && (coverage >= 1.0 || partial))
        {
            if (partial)
                path = PartialPathFor(request);
            try
            {
                var bytes = await Task.Run(() => cache.Cut(request), cancellationToken);
                if (bytes is not null)
                {
                    Directory.CreateDirectory(_cacheFolder);
                    var temp = path + ".part";
                    await File.WriteAllBytesAsync(temp, bytes, cancellationToken);
                    File.Move(temp, path, overwrite: true);
                    var stamp = DateTimeOffset.Now;
                    return new CutoutResult(path, null, NinaSkyCache.Credit,
                        partial ? PictureStatus.NinaCachePartial(coverage, stamp) : PictureStatus.NinaCache(stamp));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The cache folder cannot be written; the network source answers instead.
            }
        }

        if (_offline())
            return new CutoutResult(null, "Offline: no saved picture or NINA cache plate covers this field. Choose Online to download it.",
                null, PictureStatus.OfflineNoPicture());

        return downloadFailed ?? await _next.GetAsync(request, progress, cancellationToken);
    }
}
