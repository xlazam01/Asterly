using System.Globalization;
using System.Text;
using Planner.Engine;

namespace Planner.Data;

/// <summary>What was read from a horizon file: the points, which kind of file it was, and what the owner should know.</summary>
public sealed record HorizonImportResult(
    IReadOnlyList<HorizonPoint> Points,
    string Format,
    string Summary,
    IReadOnlyList<string> Warnings,
    DateOnly? SuggestedDate);

/// <summary>
/// Reads a horizon measured elsewhere: a NINA horizon file (a list of azimuth and altitude, with or without a header) or a
/// log from the Theodolite app. Azimuth is from true north through east, as in NINA and in Asterly's own Horizon files.
/// </summary>
public static class HorizonImport
{
    private const int MinimumHeadings = 8;
    private const double WideGapDegrees = 45.0;

    public static HorizonImportResult Parse(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n')
            .Select((line, i) => (Number: i + 1, Text: line.Trim()))
            .Where(l => l.Text.Length > 0 && !l.Text.StartsWith('#'))
            .ToList();

        if (lines.Count == 0)
            throw new DataFileException("no horizon points found: the file is empty");

        return lines[0].Text.Contains("HDG_DEG", StringComparison.Ordinal) && lines[0].Text.Contains("VERT", StringComparison.Ordinal)
            ? Theodolite(lines)
            : Nina(lines);
    }

    // ---- NINA --------------------------------------------------------------------------------------------------------

    private static readonly char[] Separators = { ',', ';', '\t', ' ' };

    private static HorizonImportResult Nina(List<(int Number, string Text)> lines)
    {
        var points = new List<HorizonPoint>();
        var raised = 0;
        foreach (var (number, text) in lines)
        {
            var fields = text.Split(Separators, StringSplitOptions.RemoveEmptyEntries);
            if (points.Count == 0 && fields.Length >= 2 && !IsNumber(fields[0]) && fields[0].StartsWith("Az", StringComparison.OrdinalIgnoreCase))
                continue;   // the header line

            if (fields.Length < 2)
                throw new DataFileException($"line {number}: expected two numbers (azimuth and altitude), found '{text}'");
            var azimuth = Read(fields[0], number, "azimuth");
            var altitude = Read(fields[1], number, "altitude");
            if (azimuth < 0 || azimuth > 360)
                throw new DataFileException($"line {number}: azimuth {fields[0]} is not between 0 and 360");
            if (altitude > 90)
                throw new DataFileException($"line {number}: altitude {fields[1]} is not between 0 and 90");
            if (altitude < 0)
            {
                altitude = 0;
                raised++;
            }

            points.Add(new HorizonPoint(azimuth, altitude));
        }

        if (points.Count == 0)
            throw new DataFileException("no horizon points found: the file has no azimuth and altitude lines");

        var warnings = new List<string>();
        if (raised > 0)
            warnings.Add(raised == 1
                ? "1 altitude below the horizon was raised to 0"
                : $"{raised} altitudes below the horizon were raised to 0");
        return new HorizonImportResult(points.OrderBy(p => p.AzimuthDeg).ToList(), "NINA horizon", $"{points.Count} points as given", warnings, null);
    }

    // ---- Theodolite ----------------------------------------------------------------------------------------------------

    private static HorizonImportResult Theodolite(List<(int Number, string Text)> lines)
    {
        var header = Split(lines[0].Text);
        int Column(string name) => header.IndexOf(name) is var i and >= 0 ? i : throw new DataFileException($"the log has no {name} column");
        int heading = Column("HDG_DEG"), vertical = Column("VERT"), type = header.IndexOf("HDG_TYPE"), time = header.IndexOf("DATE_TIME");

        var highest = new SortedDictionary<int, double>();
        DateOnly? date = null;
        var raised = 0;
        foreach (var (number, text) in lines.Skip(1))
        {
            var row = Split(text);
            if (row.Count <= Math.Max(heading, vertical))
                throw new DataFileException($"line {number}: expected at least {Math.Max(heading, vertical) + 1} fields, found {row.Count}");
            if (type >= 0 && row.Count > type && !row[type].Equals("TRUE", StringComparison.OrdinalIgnoreCase))
                throw new DataFileException($"line {number}: the headings are not true north (HDG_TYPE {row[type]}); measure with true north selected");

            var degrees = Read(row[heading], number, "heading");
            var altitude = Read(row[vertical], number, "vertical angle");
            if (altitude < 0)
            {
                altitude = 0;
                raised++;
            }

            var key = (int)Math.Round(degrees, MidpointRounding.AwayFromZero) % 360;
            highest[key] = highest.TryGetValue(key, out var seen) ? Math.Max(seen, altitude) : altitude;

            if (date is null && time >= 0 && row.Count > time && row[time].Length >= 10
                && DateOnly.TryParseExact(row[time][..10], "yyyy.MM.dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                date = parsed;
        }

        if (highest.Count < MinimumHeadings)
            throw new DataFileException($"the log has too few headings ({highest.Count}); sweep the whole skyline");

        var points = highest.Select(p => new HorizonPoint(p.Key, Math.Min(p.Value, 90))).ToList();
        var warnings = new List<string>();
        if (raised > 0)
            warnings.Add(raised == 1
                ? "1 vertical angle below the horizon was raised to 0"
                : $"{raised} vertical angles below the horizon were raised to 0");

        // The widest stretch with no reading, including the one across north.
        var ordered = points.Select(p => p.AzimuthDeg).ToList();
        var gaps = ordered.Zip(ordered.Skip(1), (a, b) => (From: a, To: b))
            .Append((From: ordered[^1], To: ordered[0] + 360.0))
            .OrderByDescending(g => g.To - g.From).First();
        if (gaps.To - gaps.From > WideGapDegrees)
            warnings.Add($"no readings between {gaps.From:0} and {gaps.To:0} degrees; the profile is interpolated there");

        return new HorizonImportResult(
            points,
            "Theodolite log",
            $"{points.Count} points from {highest.Count} whole-degree headings (max per whole degree, as the safest reading)",
            warnings,
            date);
    }

    private static List<string> Split(string line)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        foreach (var c in line)
        {
            if (c == '"')
                quoted = !quoted;
            else if (c == ',' && !quoted)
            {
                fields.Add(current.ToString().Trim());
                current.Clear();
            }
            else
                current.Append(c);
        }

        fields.Add(current.ToString().Trim());
        return fields;
    }

    private static bool IsNumber(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    private static double Read(string text, int line, string what) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? value
            : throw new DataFileException($"line {line}: {what} '{text}' is not a number");
}
