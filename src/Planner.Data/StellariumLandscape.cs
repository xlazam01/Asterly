using System.Globalization;
using Planner.Engine;

namespace Planner.Data;

/// <summary>
/// A Stellarium spherical landscape for a Site: a 360-degree equirectangular photo with the sky transparent. Column 0 is at
/// <see cref="LeftAzimuthDeg"/> and azimuth grows to the right (north through east); the top row is at <see cref="TopDeg"/> and the
/// bottom row at <see cref="BottomDeg"/> of altitude. Read only: Asterly never writes a landscape.
/// </summary>
public sealed record StellariumLandscape(string Name, string ImagePath, double TopDeg, double BottomDeg, double LeftAzimuthDeg, string Folder)
{
    /// <summary>The azimuth at a column of the photo (0 at its left edge, <paramref name="width"/> at its right), 0 to 360.</summary>
    public double AzimuthAt(double column, int width) => ((LeftAzimuthDeg + 360.0 * column / width) % 360 + 360) % 360;

    /// <summary>The column of the photo, 0 to <paramref name="width"/>, that shows an azimuth; the inverse of <see cref="AzimuthAt"/>.</summary>
    public double ColumnAt(double azimuthDeg, int width) => ((azimuthDeg - LeftAzimuthDeg) % 360 + 360) % 360 / 360.0 * width;

    /// <summary>
    /// The photo's skyline (#296): every <paramref name="stepDeg"/> of azimuth from north, the altitude where the sky stops being
    /// transparent, that is the top edge of the highest pixel with an alpha of at least half in the columns around that azimuth. A
    /// column with no opaque pixel is open sky down to the photo's bottom. Altitudes are held to 0 to 90 degrees, as a Horizon's are.
    /// </summary>
    /// <param name="alpha">The photo's alpha channel, row by row from the top, <paramref name="width"/> by <paramref name="height"/>.</param>
    public IReadOnlyList<HorizonPoint> Skyline(ReadOnlySpan<byte> alpha, int width, int height, double stepDeg = 0.5)
    {
        var top = new int[width];
        for (var x = 0; x < width; x++)
        {
            top[x] = height;
            for (var y = 0; y < height; y++)
                if (alpha[y * width + x] >= 128)
                {
                    top[x] = y;
                    break;
                }
        }

        var points = new List<HorizonPoint>();
        for (var azimuth = 0.0; azimuth < 360 - 1e-9; azimuth += stepDeg)
        {
            var from = (int)Math.Floor(ColumnAt(azimuth - stepDeg / 2, width));
            var count = (int)Math.Floor(stepDeg / 360 * width) + 1;   // the columns the step touches, both ends included
            var highest = height;
            for (var i = 0; i < count; i++)
                highest = Math.Min(highest, top[((from + i) % width + width) % width]);
            var altitude = TopDeg - (TopDeg - BottomDeg) * highest / height;
            points.Add(new HorizonPoint(azimuth, Math.Clamp(altitude, 0, 90)));
        }

        return points;
    }
}

/// <summary>
/// Finds the photo landscape for a Site: first <c>&lt;data&gt;/landscapes/&lt;site&gt;/landscape.ini</c>, then the landscapes installed in
/// Stellarium (<c>%APPDATA%\Stellarium\landscapes</c>) whose location is within about a kilometre of the Site. Only the spherical type
/// (one photo round the horizon) is used; polygonal landscapes are horizon lists, which Settings, Sites imports instead.
/// </summary>
public static class StellariumLandscapes
{
    private const double SameSiteDeg = 0.01;

    public static string StellariumFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Stellarium", "landscapes");

    public static StellariumLandscape? Find(string? dataFolder, Site site, string? stellariumFolder = null)
    {
        if (dataFolder is not null && Read(Path.Combine(dataFolder, "landscapes", site.Name)) is { } own)
            return own;

        var installed = stellariumFolder ?? StellariumFolder;
        if (!Directory.Exists(installed))
            return null;

        return Directory.EnumerateDirectories(installed)
            .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
            .Select(folder => (Folder: folder, Ini: IniFile(Path.Combine(folder, "landscape.ini"))))
            .Where(x => x.Ini is not null && Near(x.Ini, site))
            .Select(x => Read(x.Folder))
            .FirstOrDefault(l => l is not null);
    }

    /// <summary>The landscape in a folder, or null when there is none, it is not spherical, or its photo is missing.</summary>
    public static StellariumLandscape? Read(string folder)
    {
        var ini = IniFile(Path.Combine(folder, "landscape.ini"));
        if (ini is null || !ini.TryGetValue("landscape.type", out var type) || !type.Equals("spherical", StringComparison.OrdinalIgnoreCase))
            return null;
        if (!ini.TryGetValue("landscape.maptex", out var texture))
            return null;

        var image = Path.Combine(folder, texture);
        if (!File.Exists(image))
            return null;

        // Stellarium puts the seam (the texture's left edge) of a spherical landscape at east, then turns it by -angle_rotatez about the
        // zenith (landscape.cpp); in compass azimuth that is 90 + angle_rotatez, so -90 puts the left edge at north (#226).
        var rotation = Number(ini, "landscape.angle_rotatez", 0);
        return new StellariumLandscape(
            ini.TryGetValue("landscape.name", out var name) ? name : Path.GetFileName(folder),
            image,
            Number(ini, "landscape.maptex_top", 90),
            Number(ini, "landscape.maptex_bottom", -90),
            ((90 + rotation) % 360 + 360) % 360,
            folder);
    }

    private static bool Near(Dictionary<string, string> ini, Site site) =>
        ini.ContainsKey("location.latitude") && ini.ContainsKey("location.longitude")
        && Math.Abs(Number(ini, "location.latitude", double.NaN) - site.LatitudeDeg) <= SameSiteDeg
        && Math.Abs(Number(ini, "location.longitude", double.NaN) - site.LongitudeDeg) <= SameSiteDeg;

    private static double Number(Dictionary<string, string> ini, string key, double fallback) =>
        ini.TryGetValue(key, out var text) && double.TryParse(text.Trim().TrimStart('+'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;

    /// <summary>The ini file as "section.key" to value, or null when it is missing or unreadable.</summary>
    private static Dictionary<string, string>? IniFile(string path)
    {
        if (!File.Exists(path))
            return null;
        try
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var section = "";
            foreach (var raw in File.ReadLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';'))
                    continue;
                if (line.StartsWith('[') && line.EndsWith(']'))
                {
                    section = line[1..^1].Trim();
                    continue;
                }

                var equals = line.IndexOf('=');
                if (equals > 0)
                    values[section + "." + line[..equals].Trim()] = line[(equals + 1)..].Trim();
            }

            return values;
        }
        catch (IOException)
        {
            return null;
        }
    }
}
