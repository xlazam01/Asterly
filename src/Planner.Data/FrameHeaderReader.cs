using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Xml;
using Planner.Engine;

namespace Planner.Data;

/// <summary>
/// Reads the header of a FITS or XISF file for a folder scan (#310). Read-only: the file is opened for reading with others free to
/// read and write it, only the header is read (never the image), and nothing is ever moved, renamed or written. A file that is not
/// a readable FITS or XISF header gives a <see cref="DataFileException"/> whose message is the reason the scan shows.
/// </summary>
public static class FrameHeaderReader
{
    private const int FitsBlock = 2880, FitsCard = 80;
    private const int MaxFitsBlocks = 200;          // 576 KB of header; a real one is a few blocks
    private const int MaxXisfHeader = 16 * 1024 * 1024;

    public static FrameHeader Read(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);
            return Path.GetExtension(path).Equals(".xisf", StringComparison.OrdinalIgnoreCase) ? ReadXisf(stream) : ReadFits(stream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DataFileException($"cannot be read ({ex.Message.TrimEnd('.')})");
        }
    }

    // ---- FITS -----------------------------------------------------------------------------------------------------

    public static FrameHeader ReadFits(Stream stream)
    {
        var cards = new Dictionary<string, string?>(StringComparer.Ordinal);
        var block = new byte[FitsBlock];
        for (var index = 0; index < MaxFitsBlocks; index++)
        {
            if (!Fill(stream, block))
                throw new DataFileException(index == 0 ? "not a FITS file (too short)" : "the FITS header has no END card");

            for (var at = 0; at < FitsBlock; at += FitsCard)
            {
                var card = Encoding.ASCII.GetString(block, at, FitsCard);
                var key = card[..8].TrimEnd();
                if (index == 0 && at == 0 && key != "SIMPLE")
                    throw new DataFileException("not a FITS file (no SIMPLE card)");
                if (key == "END")
                    return FromKeywords(cards, null);
                if (card.Length > 9 && card[8] == '=' && !cards.ContainsKey(key))
                    cards[key] = FitsValue(card[10..]);
            }
        }

        throw new DataFileException("the FITS header has no END card");
    }

    /// <summary>A card's value: a quoted string ('' is one quote, trailing blanks dropped) or the text before a comment.</summary>
    private static string? FitsValue(string field)
    {
        var text = field.TrimStart();
        if (text.StartsWith('\''))
        {
            var value = new StringBuilder();
            for (var i = 1; i < text.Length; i++)
            {
                if (text[i] == '\'')
                {
                    if (i + 1 < text.Length && text[i + 1] == '\'')
                    {
                        value.Append('\'');
                        i++;
                        continue;
                    }

                    break;
                }

                value.Append(text[i]);
            }

            return value.ToString().TrimEnd();
        }

        var slash = text.IndexOf('/');
        var plain = (slash >= 0 ? text[..slash] : text).Trim();
        return plain.Length == 0 ? null : plain;
    }

    private static bool Fill(Stream stream, byte[] buffer)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var n = stream.Read(buffer, read, buffer.Length - read);
            if (n == 0)
                return false;
            read += n;
        }

        return true;
    }

    // ---- XISF -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// An XISF 1.0 file: the signature "XISF0100", the header length (32-bit little endian), four reserved bytes, then the XML header.
    /// FITS keywords inside it win; XISF properties fill what they do not give.
    /// </summary>
    public static FrameHeader ReadXisf(Stream stream)
    {
        var start = new byte[16];
        if (!Fill(stream, start) || Encoding.ASCII.GetString(start, 0, 8) != "XISF0100")
            throw new DataFileException("not an XISF file (no XISF0100 signature)");

        var length = BinaryPrimitives.ReadUInt32LittleEndian(start.AsSpan(8, 4));
        if (length == 0 || length > MaxXisfHeader)
            throw new DataFileException("the XISF header length is not valid");

        var xml = new byte[length];
        if (!Fill(stream, xml))
            throw new DataFileException("the XISF header is cut short");

        var keywords = new Dictionary<string, string?>(StringComparer.Ordinal);
        var properties = new Dictionary<string, string?>(StringComparer.Ordinal);
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            reader.Read();
            while (!reader.EOF)
            {
                if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "FITSKeyword"
                    && reader.GetAttribute("name") is { } name && !keywords.ContainsKey(name.Trim()))
                    keywords[name.Trim()] = Unquote(reader.GetAttribute("value"));
                else if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "Property"
                    && reader.GetAttribute("id") is { } id && !properties.ContainsKey(id))
                {
                    if (reader.GetAttribute("value") is { } value)
                        properties[id] = value;
                    else if (reader.IsEmptyElement)
                        properties[id] = null;
                    else
                    {
                        properties[id] = reader.ReadElementContentAsString();   // moves on to the next node itself
                        continue;
                    }
                }

                reader.Read();
            }
        }
        catch (XmlException ex)
        {
            throw new DataFileException($"the XISF header is not valid XML ({ex.Message.TrimEnd('.')})");
        }

        return FromKeywords(keywords, properties);
    }

    private static string? Unquote(string? value)
    {
        if (value is null)
            return null;
        var text = value.Trim();
        if (text.Length >= 2 && text[0] == '\'' && text[^1] == '\'')
            text = text[1..^1].Replace("''", "'").TrimEnd();
        return text.Length == 0 ? null : text;
    }

    // ---- shared ---------------------------------------------------------------------------------------------------

    private static FrameHeader FromKeywords(IReadOnlyDictionary<string, string?> keywords, IReadOnlyDictionary<string, string?>? properties)
    {
        string? Key(string name) => keywords.TryGetValue(name, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;
        string? Property(string id) => properties is not null && properties.TryGetValue(id, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;

        var imageType = Key("IMAGETYP") ?? Key("FRAMETYP") ?? Key("FRAME");
        var filter = Key("FILTER") ?? Property("Instrument:Filter:Name");
        var exposure = Number(Key("EXPTIME")) ?? Number(Key("EXPOSURE")) ?? Number(Property("Instrument:ExposureTime"));
        var dateObs = Key("DATE-OBS") ?? Property("Observation:Time:Start");
        var obj = Key("OBJECT") ?? Property("Observation:Object:Name");

        // RA and DEC in degrees as NINA writes them; else OBJCTRA (hours) and OBJCTDEC as sexagesimal text; else XISF's properties.
        double? ra = Number(Key("RA")), dec = Number(Key("DEC"));
        if (ra is null || dec is null)
        {
            ra = Sexagesimal(Key("OBJCTRA")) is { } hours ? hours * 15.0 : null;
            dec = Sexagesimal(Key("OBJCTDEC"));
        }

        if (ra is null || dec is null)
        {
            ra = Number(Property("Observation:Object:RA"));
            dec = Number(Property("Observation:Object:Dec"));
        }

        if (ra is null || dec is null || ra < 0 || ra >= 360 || dec < -90 || dec > 90)
            (ra, dec) = (null, null);

        return new FrameHeader(imageType, filter, exposure, dateObs, obj, ra, dec);
    }

    private static double? Number(string? text) =>
        text is not null && double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? value
            : null;

    /// <summary>"12 34 56.7", "+41:16:09" or "-05 23 28" to a number of hours or degrees; a plain number passes as it is.</summary>
    public static double? Sexagesimal(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var parts = text.Trim().Split(new[] { ' ', ':' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 1 or > 3)
            return null;

        var negative = parts[0].StartsWith('-');
        var total = 0.0;
        var scale = 1.0;
        foreach (var part in parts)
        {
            if (!double.TryParse(part.TrimStart('+', '-'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                return null;
            total += value / scale;
            scale *= 60.0;
        }

        return negative ? -total : total;
    }
}
