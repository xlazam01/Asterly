using System.Globalization;
using Planner.Engine;

namespace Planner.Data;

/// <summary>
/// Reads the OpenNGC catalogue (CC BY-SA 4.0, see catalogue/openngc) into Targets. Only deep-sky objects with
/// coordinates are kept: stars, duplicates, non-existent objects and other types are skipped.
/// </summary>
public static class OpenNgcCatalogue
{
    public const string OverridesFileName = "mode-overrides.csv";

    /// <summary>Well-known names for objects OpenNGC leaves unnamed (#91), <c>id,name</c>, beside the mode overrides.</summary>
    public const string CommonNamesFileName = "common-names.csv";

    /// <summary>Names that replace a wrong OpenNGC name (#241), <c>id,name,source</c>, beside the mode overrides.</summary>
    public const string NameCorrectionsFileName = "name-corrections.csv";

    /// <summary>
    /// Sizes that replace an OpenNGC size covering only one part of an object (#240),
    /// <c>id,majorArcmin,minorArcmin,positionAngle,source</c>, beside the mode overrides.
    /// </summary>
    public const string SizeOverridesFileName = "size-overrides.csv";

    /// <summary>
    /// Objects that are one part of another catalogue object (#246), <c>id,partOf,source</c>, beside the mode overrides: the part
    /// is not a candidate of its own, so the same object is not listed twice.
    /// </summary>
    public const string PartOfFileName = "part-of.csv";

    /// <summary>
    /// The Lynds (1965) brightness class, 1 brightest to 6 faintest, of the objects OpenNGC cross-identifies with an LBN
    /// nebula (#246), <c>id,lbn,brightness</c>, beside the mode overrides; taken from the HEASARC <c>lbn</c> table.
    /// </summary>
    public const string LbnBrightnessFileName = "lbn-brightness.csv";

    /// <summary>
    /// Reads NGC.csv and, when present, addendum.csv from the folder, then applies the owner's corrections from the
    /// folder's parent (the catalogue folder keeps OpenNGC's files unchanged): mode overrides, common names, name
    /// corrections and size overrides.
    /// </summary>
    public static IReadOnlyList<Target> Load(string folder) => LoadAll(folder).Targets;

    /// <summary>
    /// The Pick candidates of the catalogue (<see cref="CandidateFilter"/>, DATA-012): <see cref="Load"/> narrowed to named, listed
    /// and bright objects, without listed parts and unnamed regions inside galaxies. The identifiers in <paramref name="keep"/>
    /// (favourites and Project targets) always stay.
    /// </summary>
    public static IReadOnlyList<Target> LoadCandidates(string folder, IReadOnlySet<string> keep)
    {
        var (targets, facts, parent) = LoadAll(folder);
        if (parent is null)
            return CandidateFilter.Select(targets, facts, new Dictionary<string, string>(), new HashSet<string>(), keep);

        var partOf = ReadPartOf(Path.Combine(parent, PartOfFileName), facts);
        var brightLbn = ReadLbnBrightness(Path.Combine(parent, LbnBrightnessFileName), facts)
            .Where(r => r.Value <= CandidateFilter.LbnBrightnessLimit).Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        return CandidateFilter.Select(targets, facts, partOf, brightLbn, keep);
    }

    private static (List<Target> Targets, Dictionary<string, CatalogueFacts> Facts, string? Parent) LoadAll(string folder)
    {
        var main = Path.Combine(folder, "NGC.csv");
        if (!File.Exists(main))
            throw new DataFileException($"Catalogue file not found: {main}");

        var entries = new List<(Target Target, CatalogueFacts Facts)>();
        foreach (var path in new[] { main, Path.Combine(folder, "addendum.csv") }.Where(File.Exists))
            entries.AddRange(Read(path, ParseEntries));
        var targets = entries.Select(e => e.Target).ToList();
        var facts = new Dictionary<string, CatalogueFacts>(StringComparer.Ordinal);
        foreach (var (target, fact) in entries)
            facts.TryAdd(target.Id, fact);

        // A trailing separator would make the folder its own parent, so trim it first.
        var parent = Directory.GetParent(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)))?.FullName;
        if (parent is null)
            return (targets, facts, null);

        targets = Apply(targets, Path.Combine(parent, OverridesFileName),
            text => ModeOverrides.Parse(text.Split('\n').Select(l => l.TrimEnd('\r'))), (t, mode) => t with { Mode = mode });
        // A common name fills only an object OpenNGC leaves unnamed: OpenNGC's own name stays unless corrected below.
        targets = Apply(targets, Path.Combine(parent, CommonNamesFileName),
            text => ParseRows(text, "id,name", row => row[1]), (t, name) => t.Name is null ? t with { Name = name } : t);
        targets = Apply(targets, Path.Combine(parent, NameCorrectionsFileName),
            text => ParseRows(text, "id,name,source", row => row[1]), (t, name) => t with { Name = name });
        targets = Apply(targets, Path.Combine(parent, SizeOverridesFileName), text => ParseRows(text,
            "id,majorArcmin,minorArcmin,positionAngle,source", ParseSize), (t, size) => t with
        {
            MajorAxisArcmin = size.Major, MinorAxisArcmin = size.Minor, PositionAngleDeg = size.PositionAngle,
        });
        return (targets, facts, parent);
    }

    /// <summary>Reads the optional LBN brightness file: every identifier must be in the catalogue, every class 1 to 6.</summary>
    private static IReadOnlyDictionary<string, int> ReadLbnBrightness(string path, IReadOnlyDictionary<string, CatalogueFacts> known)
    {
        if (!File.Exists(path))
            return new Dictionary<string, int>();

        var rows = Read(path, text => ParseRows(text, "id,lbn,brightness", row =>
            int.TryParse(row[2], NumberStyles.None, CultureInfo.InvariantCulture, out var b) && b is >= 1 and <= 6
                ? b
                : throw new DataFileException($"{row[0]}: brightness '{row[2]}' is not a class from 1 to 6")));
        var missing = rows.Keys.FirstOrDefault(id => !known.ContainsKey(id));
        if (missing is not null)
            throw new DataFileException($"{path}: {missing} is not in the catalogue (check the identifier)");

        return rows;
    }

    /// <summary>Reads the optional part-of file: both identifiers must be in the catalogue, and a whole cannot itself be a part.</summary>
    private static Dictionary<string, string> ReadPartOf(string path, IReadOnlyDictionary<string, CatalogueFacts> known)
    {
        if (!File.Exists(path))
            return new Dictionary<string, string>();

        var rows = Read(path, text => ParseRows(text, "id,partOf,source", row => row[1]));
        foreach (var (id, whole) in rows)
        {
            var problem = id == whole ? $"{id} is listed as part of itself"
                : known.ContainsKey(id) is false ? $"{id} is not in the catalogue (check the identifier)"
                : known.ContainsKey(whole) is false ? $"{whole} is not in the catalogue (check the identifier)"
                : rows.ContainsKey(whole) ? $"{id} is part of {whole}, which is itself listed as a part"
                : null;
            if (problem is not null)
                throw new DataFileException($"{path}: {problem}");
        }

        return rows.ToDictionary(r => r.Key, r => r.Value, StringComparer.Ordinal);
    }

    private static T Read<T>(string path, Func<string, T> parse)
    {
        try
        {
            return parse(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is DataFileException or IOException or UnauthorizedAccessException)
        {
            throw new DataFileException($"{path}: {ex.Message}");
        }
    }

    /// <summary>Applies an optional correction file; an identifier that is not in the catalogue is an error naming the file.</summary>
    private static List<Target> Apply<T>(
        List<Target> targets, string path, Func<string, IReadOnlyDictionary<string, T>> parse, Func<Target, T, Target> apply)
    {
        if (!File.Exists(path))
            return targets;

        var rows = Read(path, parse);
        var known = targets.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var missing = rows.Keys.FirstOrDefault(id => !known.Contains(id));
        if (missing is not null)
            throw new DataFileException($"{path}: {missing} is not in the catalogue (check the identifier)");

        return targets.Select(t => rows.TryGetValue(t.Id, out var row) ? apply(t, row) : t).ToList();
    }

    /// <summary>
    /// Reads a comma-separated file with the given header; the last column takes the rest of the line (a source may
    /// contain commas) and every column but the position angle must be filled.
    /// </summary>
    private static IReadOnlyDictionary<string, T> ParseRows<T>(string text, string header, Func<string[], T> read)
    {
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (lines.Count == 0 || !lines[0].Trim().Equals(header, StringComparison.OrdinalIgnoreCase))
            throw new DataFileException($"first line must be the header '{header}'");

        var columns = header.Split(',');
        var rows = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var line in lines.Skip(1).Where(l => !string.IsNullOrWhiteSpace(l)))
        {
            var cells = line.Split(',', columns.Length).Select(c => c.Trim()).ToArray();
            var empty = Enumerable.Range(0, columns.Length)
                .FirstOrDefault(i => columns[i] != "positionAngle" && (i >= cells.Length || cells[i].Length == 0), -1);
            if (empty >= 0)
                throw new DataFileException($"a row needs a value for '{columns[empty]}': '{line}'");
            if (!rows.TryAdd(cells[0], read(cells)))
                throw new DataFileException($"{cells[0]}: listed more than once");
        }

        return rows;
    }

    private static (double Major, double Minor, double? PositionAngle) ParseSize(string[] row)
    {
        double Positive(string text, string column) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value > 0
                ? value
                : throw new DataFileException($"{row[0]}: {column} '{text}' is not a positive number");

        var (major, minor) = (Positive(row[1], "majorArcmin"), Positive(row[2], "minorArcmin"));
        if (minor > major)
            throw new DataFileException($"{row[0]}: minorArcmin {row[2]} is larger than majorArcmin {row[1]}");

        return (major, minor, OptionalNumber(row[3], row[0], "positionAngle"));
    }

    public static IReadOnlyList<Target> Parse(string csv) => ParseEntries(csv).Select(e => e.Target).ToList();

    private static List<(Target Target, CatalogueFacts Facts)> ParseEntries(string csv)
    {
        var lines = csv.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();
        if (lines.Count == 0)
            throw new DataFileException("catalogue file is empty");

        var header = SplitRow(lines[0]).ToList();
        int Column(string name) =>
            header.IndexOf(name) is var i and >= 0 ? i : throw new DataFileException($"column '{name}' is missing");
        int name = Column("Name"), type = Column("Type"), ra = Column("RA"), dec = Column("Dec"),
            messier = Column("M"), common = Column("Common names"),
            majorAxis = Column("MajAx"), minorAxis = Column("MinAx"), positionAngle = Column("PosAng"),
            bMag = Column("B-Mag"), vMag = Column("V-Mag"), identifiers = Column("Identifiers");

        var targets = new List<(Target, CatalogueFacts)>();
        foreach (var line in lines.Skip(1))
        {
            var cells = SplitRow(line);
            if (cells.Length != header.Count)
                throw new DataFileException($"{cells[0]}: row has {cells.Length} columns, expected {header.Count}");
            if (ImagingModeTable.For(cells[type]) is not { } mode || cells[ra].Length == 0 || cells[dec].Length == 0)
                continue;

            var target = new Target(
                cells[name],
                HoursFrom(cells[ra], cells[name]),
                DegreesFrom(cells[dec], cells[name]),
                DisplayName(cells[messier], cells[common]),
                mode,
                MajorAxisArcmin: OptionalNumber(cells[majorAxis], cells[name], "MajAx"),
                MinorAxisArcmin: OptionalNumber(cells[minorAxis], cells[name], "MinAx"),
                PositionAngleDeg: OptionalNumber(cells[positionAngle], cells[name], "PosAng"),
                NarrowbandFilter: ImagingModeTable.NarrowbandFilterFor(cells[type]));
            var magnitude = OptionalNumber(cells[vMag], cells[name], "V-Mag") ?? OptionalNumber(cells[bMag], cells[name], "B-Mag");
            targets.Add((target, new CatalogueFacts(cells[type], magnitude, Listed(cells[name], cells[messier], cells[identifiers]))));
        }

        return targets;
    }

    /// <summary>Splits a semicolon-separated row; a double-quoted field may itself contain semicolons.</summary>
    private static string[] SplitRow(string line)
    {
        var cells = new List<string>();
        var cell = new System.Text.StringBuilder();
        var quoted = false;
        foreach (var c in line)
        {
            if (c == '"')
                quoted = !quoted;
            else if (c == ';' && !quoted)
            {
                cells.Add(cell.ToString());
                cell.Clear();
            }
            else
                cell.Append(c);
        }

        cells.Add(cell.ToString());
        return cells.ToArray();
    }

    /// <summary>
    /// Whether a well-known list has the object: Messier (the M column), Caldwell (a "C nnn" identifier, or an addendum row named
    /// Cnnn) or Sharpless ("SH 2-nnn"). Lynds Bright Nebulae count through <see cref="LbnBrightnessFileName"/>, by class.
    /// </summary>
    private static bool Listed(string id, string messier, string identifiers) =>
        messier.Length > 0
        || (id.Length == 4 && id[0] == 'C' && id[1..].All(char.IsAsciiDigit))
        || identifiers.Split(',').Select(i => i.Trim()).Any(i =>
            (i.StartsWith("C ", StringComparison.Ordinal) && i[2..].All(char.IsAsciiDigit))
            || i.StartsWith("SH 2-", StringComparison.Ordinal));

    private static string? DisplayName(string messier, string commonNames)
    {
        var parts = new List<string>();
        if (int.TryParse(messier, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            parts.Add($"M{number}");
        var first = commonNames.Split(',')[0].Trim();
        if (first.Length > 0)
            parts.Add(first);

        return parts.Count == 0 ? null : string.Join(' ', parts);
    }

    private static double? OptionalNumber(string text, string id, string column)
    {
        if (text.Length == 0)
            return null;

        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new DataFileException($"{id}: {column} '{text}' is not a number");
    }

    private static double HoursFrom(string text, string id)
    {
        var (h, m, s) = Split(text, id);
        return h + m / 60.0 + s / 3600.0;
    }

    private static double DegreesFrom(string text, string id)
    {
        var negative = text.StartsWith('-');
        var (d, m, s) = Split(text.TrimStart('+', '-'), id);
        var value = d + m / 60.0 + s / 3600.0;
        return negative ? -value : value;
    }

    private static (double, double, double) Split(string text, string id)
    {
        var parts = text.Split(':');
        if (parts.Length != 3
            || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
            || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var b)
            || !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var c))
            throw new DataFileException($"{id}: coordinate '{text}' is not hh:mm:ss");

        return (a, b, c);
    }
}
