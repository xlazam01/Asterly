using System.Globalization;
using System.Text;

namespace Planner.Tests.Shared;

/// <summary>
/// Synthetic FITS and XISF files for the folder-scan tests (#310): a header and no image, written into a test's own temporary folder.
/// Never the owner's astro data.
/// </summary>
public static class SyntheticFrames
{
    /// <summary>NGC0224 (M31) in J2000 degrees, as the test catalogue has it.</summary>
    public const double M31RaDeg = 10.684583, M31DecDeg = 41.269167;

    public static string Fits(
        string folder, string file, string? imageType = "LIGHT", string? filter = "L-Pro", double? exposure = 300,
        string? dateObs = "2025-10-05T21:33:12.345", string? obj = null, double? raDeg = M31RaDeg, double? decDeg = M31DecDeg,
        IEnumerable<(string Key, string Value)>? extra = null)
    {
        var cards = new List<string> { Card("SIMPLE", "T"), Card("BITPIX", "16"), Card("NAXIS", "0") };
        if (imageType is not null) cards.Add(Card("IMAGETYP", Quote(imageType)));
        if (filter is not null) cards.Add(Card("FILTER", Quote(filter)));
        if (exposure is { } e) cards.Add(Card("EXPOSURE", e.ToString("0.###", CultureInfo.InvariantCulture), "[s] Exposure duration"));
        if (dateObs is not null) cards.Add(Card("DATE-OBS", Quote(dateObs), "Time of observation (UTC)"));
        if (obj is not null) cards.Add(Card("OBJECT", Quote(obj)));
        if (raDeg is { } ra) cards.Add(Card("RA", ra.ToString("0.######", CultureInfo.InvariantCulture), "[deg] RA of telescope"));
        if (decDeg is { } dec) cards.Add(Card("DEC", dec.ToString("0.######", CultureInfo.InvariantCulture), "[deg] Declination of telescope"));
        foreach (var (key, value) in extra ?? Array.Empty<(string, string)>())
            cards.Add(Card(key, value));
        cards.Add("END".PadRight(80));

        var text = string.Concat(cards);
        var padded = text.PadRight((text.Length + 2879) / 2880 * 2880);
        var path = Path.Combine(folder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Encoding.ASCII.GetBytes(padded));
        return path;
    }

    public static string Xisf(
        string folder, string file, string? imageType = "LIGHT", string? filter = "L-Pro", double? exposure = 300,
        string? dateObs = "2025-10-05T21:33:12.345", string? obj = null, double? raDeg = M31RaDeg, double? decDeg = M31DecDeg,
        bool asProperties = false)
    {
        var inner = new StringBuilder();
        string N(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
        if (asProperties)
        {
            if (filter is not null) inner.Append($"<Property id=\"Instrument:Filter:Name\" type=\"String\">{filter}</Property>");
            if (exposure is { } e) inner.Append($"<Property id=\"Instrument:ExposureTime\" type=\"Float32\" value=\"{N(e)}\"/>");
            if (dateObs is not null) inner.Append($"<Property id=\"Observation:Time:Start\" type=\"TimePoint\" value=\"{dateObs}\"/>");
            if (obj is not null) inner.Append($"<Property id=\"Observation:Object:Name\" type=\"String\">{obj}</Property>");
            if (raDeg is { } ra) inner.Append($"<Property id=\"Observation:Object:RA\" type=\"Float64\" value=\"{N(ra)}\"/>");
            if (decDeg is { } dec) inner.Append($"<Property id=\"Observation:Object:Dec\" type=\"Float64\" value=\"{N(dec)}\"/>");
            if (imageType is not null) inner.Append($"<FITSKeyword name=\"IMAGETYP\" value=\"'{imageType}'\" comment=\"\"/>");
        }
        else
        {
            void Keyword(string name, string value) => inner.Append($"<FITSKeyword name=\"{name}\" value=\"{value}\" comment=\"\"/>");
            if (imageType is not null) Keyword("IMAGETYP", $"'{imageType}'");
            if (filter is not null) Keyword("FILTER", $"'{filter}'");
            if (exposure is { } e) Keyword("EXPTIME", N(e));
            if (dateObs is not null) Keyword("DATE-OBS", $"'{dateObs}'");
            if (obj is not null) Keyword("OBJECT", $"'{obj}'");
            if (raDeg is { } ra) Keyword("RA", N(ra));
            if (decDeg is { } dec) Keyword("DEC", N(dec));
        }

        var xml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><xisf version=\"1.0\" xmlns=\"http://www.pixinsight.com/xisf\">"
            + $"<Image geometry=\"1:1:1\" sampleFormat=\"UInt16\" colorSpace=\"Gray\" location=\"attachment:4096:2\">{inner}</Image></xisf>";
        var header = Encoding.UTF8.GetBytes(xml);
        var bytes = new List<byte>(Encoding.ASCII.GetBytes("XISF0100"));
        bytes.AddRange(BitConverter.GetBytes((uint)header.Length));
        bytes.AddRange(new byte[4]);
        bytes.AddRange(header);
        var path = Path.Combine(folder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes.ToArray());
        return path;
    }

    private static string Quote(string text) => ("'" + text.Replace("'", "''").PadRight(8) + "'");

    private static string Card(string key, string value, string? comment = null)
    {
        var field = value.StartsWith('\'') ? value.PadRight(20) : value.PadLeft(20);
        var card = $"{key,-8}= {field}" + (comment is null ? "" : " / " + comment);
        return card.Length > 80 ? card[..80] : card.PadRight(80);
    }
}
