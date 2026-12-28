using System.Globalization;
using SkiaSharp;

namespace Planner.Core;

/// <summary>
/// A HiPS on disk (#326): a folder with a HiPS <c>properties</c> file and its tiles as <c>Norder{k}/Dir{d}/Npix{n}.jpg</c> (or .png),
/// either a whole HiPS the owner already has or a region pack Asterly downloaded. Only HiPS of a survey of the Framing picker, in
/// equatorial coordinates, are used. A picture is cut from the tiles through the tangent projection, north up and east left, as
/// hips2fits draws the same request.
/// Tile layout, checked on 2026-11-16 against SkyView DSS2 red cutouts of four fields on three HEALPix faces (correlation 0.78 to
/// 0.97, every other way round below 0.61; docs/research/hips2fits.md): the HEALPix pixel at (x, y) inside a tile is the tile
/// image's column y and row x, counted from the top left.
/// </summary>
public sealed class HipsFolder
{
    public const string PropertiesFile = "properties";

    private const double Degrees = Math.PI / 180.0;
    private const int JpegQuality = 90;

    public string Folder { get; }
    public SkySurvey Survey { get; }

    /// <summary>The deepest order with tiles (hips_order), and the orders that have a folder on disk.</summary>
    public int MaxOrder { get; }
    public IReadOnlyList<int> Orders { get; }
    public int TileWidth { get; }

    private readonly string _extension;
    private readonly int _depth;

    private HipsFolder(string folder, SkySurvey survey, int maxOrder, IReadOnlyList<int> orders, int tileWidth, string extension)
    {
        Folder = folder;
        Survey = survey;
        MaxOrder = maxOrder;
        Orders = orders;
        TileWidth = tileWidth;
        _extension = extension;
        _depth = (int)Math.Round(Math.Log2(tileWidth));
    }

    /// <summary>The key = value lines of a HiPS properties file; lines starting with # are comments.</summary>
    public static IReadOnlyDictionary<string, string> ReadProperties(string path)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in File.ReadLines(path))
        {
            var text = line.Trim();
            var equals = text.IndexOf('=');
            if (text.StartsWith('#') || equals <= 0)
                continue;
            values.TryAdd(text[..equals].Trim(), text[(equals + 1)..].Trim());
        }

        return values;
    }

    /// <summary>The HiPS in the folder, or null when it has no readable properties, is not a survey of the picker or not equatorial.</summary>
    public static HipsFolder? Open(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !File.Exists(Path.Combine(folder, PropertiesFile)))
            return null;
        try
        {
            var p = ReadProperties(Path.Combine(folder, PropertiesFile));
            string? Value(string key) => p.TryGetValue(key, out var v) && v.Length > 0 ? v : null;

            var survey = SkySurveys.ForHipsId(Value("creator_did")) ?? SkySurveys.ForHipsId(Value("ID")) ?? SkySurveys.ForHipsId(Value("publisher_did"));
            var frame = Value("hips_frame") ?? Value("coordsys") ?? "equatorial";
            if (survey is null || !(frame.StartsWith("equatorial", StringComparison.OrdinalIgnoreCase) || frame.Equals("C", StringComparison.OrdinalIgnoreCase)))
                return null;
            if (!int.TryParse(Value("hips_order") ?? Value("maxOrder"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var maxOrder) || maxOrder is < 0 or > 20)
                return null;
            var width = int.TryParse(Value("hips_tile_width"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var w) ? w : 512;
            if (width is < 8 or > 4096 || (width & (width - 1)) != 0)
                return null;

            var formats = (Value("hips_tile_format") ?? "jpeg").ToLowerInvariant();
            var extension = formats.Contains("jpeg") || formats.Contains("jpg") ? ".jpg" : formats.Contains("png") ? ".png" : null;
            if (extension is null)
                return null;

            var orders = Directory.EnumerateDirectories(folder, "Norder*")
                .Select(d => int.TryParse(Path.GetFileName(d)[6..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var o) ? o : -1)
                .Where(o => o >= 0 && o <= maxOrder)
                .Order()
                .ToList();
            return orders.Count == 0 ? null : new HipsFolder(folder, survey, maxOrder, orders, width, extension);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static string TilePath(string folder, int order, long tile, string extension = ".jpg") =>
        Path.Combine(folder, $"Norder{order}", $"Dir{tile / 10000 * 10000}", $"Npix{tile}{extension}");

    private string TilePath(int order, long tile) => TilePath(Folder, order, tile, _extension);

    /// <summary>The pixel scale of a tile at the order, in degrees per pixel.</summary>
    public double ScaleDeg(int order) => Healpix.PixelSizeDeg(order + _depth);

    /// <summary>
    /// The order to cut a picture from: the coarsest on disk whose pixels are no larger than the picture's, else the finest on disk.
    /// </summary>
    public int OrderFor(CutoutRequest request)
    {
        var pictureScale = request.FovDeg / Math.Max(request.WidthPx, request.HeightPx);
        return Orders.FirstOrDefault(o => ScaleDeg(o) <= pictureScale, Orders[^1]);
    }

    private (long Tile, double Column, double Row) Locate(int order, double x, double y, double z)
    {
        var (fx, fy, face) = Healpix.VectorToFace(order + _depth, x, y, z);
        long ix = (long)fx, iy = (long)fy;
        var tile = Healpix.XyfToNest(order, ix >> _depth, iy >> _depth, face);
        // Column y, row x inside the tile (see the class notes); the pixel's middle is at the half.
        return (tile, fy - ((iy >> _depth) << _depth) - 0.5, fx - ((ix >> _depth) << _depth) - 0.5);
    }

    private static (double X, double Y, double Z) Direction(CutoutRequest request, double east, double north)
    {
        double a = request.RaDeg * Degrees, d = request.DecDeg * Degrees;
        double ca = Math.Cos(a), sa = Math.Sin(a), cd = Math.Cos(d), sd = Math.Sin(d);
        double x = cd * ca + east * -sa + north * (-sd * ca), y = cd * sa + east * ca + north * (-sd * sa), z = sd + north * cd;
        var length = Math.Sqrt(x * x + y * y + z * z);
        return (x / length, y / length, z / length);
    }

    private static double Tan(double fovDeg) => 2 * Math.Tan(fovDeg * Degrees / 2);

    /// <summary>The share (0 to 1) of a 5 x 5 grid over the picture whose tile is on disk; 1 when the folder holds the whole field.</summary>
    public double Coverage(CutoutRequest request)
    {
        if (request.RotationDeg != 0 || request.SkySurvey != Survey)
            return 0;
        var order = OrderFor(request);
        var (w, h) = request.SizeDeg;
        double halfW = Tan(w) / 2, halfH = Tan(h) / 2;
        var covered = 0;
        for (var i = 0; i <= 4; i++)
        {
            for (var j = 0; j <= 4; j++)
            {
                var (x, y, z) = Direction(request, (i / 2.0 - 1) * halfW, (j / 2.0 - 1) * halfH);
                if (File.Exists(TilePath(order, Locate(order, x, y, z).Tile)))
                    covered++;
            }
        }

        return covered / 25.0;
    }

    public bool Covers(CutoutRequest request) => Coverage(request) >= 1.0;

    /// <summary>The JPEG of the requested field cut from the tiles (north up, east left), or null when no tile could be read.</summary>
    public byte[]? Cut(CutoutRequest request)
    {
        var order = OrderFor(request);
        var tiles = new Dictionary<long, (int Width, int Height, byte[] Pixels)?>();
        (int Width, int Height, byte[] Pixels)? Tile(long tile)
        {
            if (tiles.TryGetValue(tile, out var known))
                return known;
            (int, int, byte[])? decoded = null;
            var path = TilePath(order, tile);
            if (File.Exists(path))
            {
                using var codec = SKCodec.Create(path);
                if (codec is not null)
                {
                    var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Opaque);
                    using var bitmap = SKBitmap.Decode(path, info);
                    if (bitmap is not null)
                        decoded = (info.Width, info.Height, bitmap.GetPixelSpan().ToArray());
                }
            }

            tiles[tile] = decoded;
            return decoded;
        }

        int outW = request.WidthPx, outH = request.HeightPx;
        var scale = Tan(request.FovDeg) / Math.Max(outW, outH);
        var output = new byte[outW * outH * 4];
        var any = false;
        for (var py = 0; py < outH; py++)
        {
            var north = ((outH - 1) / 2.0 - py) * scale;
            for (var px = 0; px < outW; px++)
            {
                var east = ((outW - 1) / 2.0 - px) * scale;
                var (x, y, z) = Direction(request, east, north);
                var (tile, column, row) = Locate(order, x, y, z);
                var o = (py * outW + px) * 4;
                output[o + 3] = 255;
                if (Tile(tile) is not { } t)
                    continue;
                any = true;
                Bilinear(t.Pixels, t.Width, t.Height, column * t.Width / TileWidth, row * t.Height / TileWidth, output, o);
            }
        }

        if (!any)
            return null;
        var outInfo = new SKImageInfo(outW, outH, SKColorType.Rgba8888, SKAlphaType.Opaque);
        using var result = new SKBitmap(outInfo);
        System.Runtime.InteropServices.Marshal.Copy(output, 0, result.GetPixels(), output.Length);
        using var image = SKImage.FromBitmap(result);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
        return data?.ToArray();
    }

    /// <summary>Colours one output pixel between the four nearest tile pixels; at the tile's edge the edge pixel is used.</summary>
    private static void Bilinear(byte[] pixels, int width, int height, double column, double row, byte[] output, int offset)
    {
        double cx = Math.Clamp(column, 0, width - 1), cy = Math.Clamp(row, 0, height - 1);
        int x0 = (int)Math.Floor(cx), y0 = (int)Math.Floor(cy);
        int x1 = Math.Min(x0 + 1, width - 1), y1 = Math.Min(y0 + 1, height - 1);
        double fx = cx - x0, fy = cy - y0;
        for (var c = 0; c < 3; c++)
        {
            double top = pixels[(y0 * width + x0) * 4 + c] * (1 - fx) + pixels[(y0 * width + x1) * 4 + c] * fx;
            double bottom = pixels[(y1 * width + x0) * 4 + c] * (1 - fx) + pixels[(y1 * width + x1) * 4 + c] * fx;
            output[offset + c] = (byte)Math.Round(top * (1 - fy) + bottom * fy);
        }
    }
}
