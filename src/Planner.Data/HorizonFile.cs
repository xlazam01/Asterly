using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Planner.Engine;

namespace Planner.Data;

/// <summary>Reads &lt;dataFolder&gt;/horizons/&lt;site&gt;.json: dated Horizons for one Site.</summary>
public static partial class HorizonFile
{
    public static IReadOnlyList<Horizon> Parse(string json)
    {
        using (var document = JsonFields.Parse(json))
        {
            var root = document.RootElement;
            SchemaVersion.Check(root);

            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("horizons", out var list)
                || list.ValueKind != JsonValueKind.Array)
                throw new DataFileException("horizons is missing or not a list");

            return list.EnumerateArray().Select(Read).ToList();
        }
    }

    /// <summary>
    /// Adds a dated horizon to horizons/&lt;site&gt;.json, keeping the other dates and any fields Asterly does not know. A file that
    /// cannot be read (damaged, newer schema) is left as it is. The same date needs <paramref name="replace"/>.
    /// </summary>
    public static string Add(string dataFolder, string siteName, DateOnly effectiveFrom, IReadOnlyList<HorizonPoint> points, string source, bool replace)
    {
        if (!PlainName().IsMatch(siteName))
            throw new DataFileException($"Site name '{siteName}' cannot be used for a horizon file; use letters, digits, '-' and '_'.");

        var path = Path.Combine(dataFolder, "horizons", siteName + ".json");
        var date = effectiveFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        try
        {
            JsonObject root = new() { ["schemaVersion"] = SchemaVersion.Supported, ["horizons"] = new JsonArray() };
            if (File.Exists(path))
            {
                var text = File.ReadAllText(path);
                Parse(text);   // refuses a newer schema or a damaged file before anything is written
                root = JsonNode.Parse(text) as JsonObject ?? throw new DataFileException("the file must hold one JSON object");
            }

            var list = root["horizons"] as JsonArray ?? new JsonArray();
            var existing = list.OfType<JsonObject>().FirstOrDefault(h => h["effectiveFrom"]?.GetValue<string>() == date);
            if (existing is not null && !replace)
                throw new DataFileException($"Site '{siteName}' already has a horizon from {date}; use --replace to replace it");
            if (existing is not null)
                list.Remove(existing);

            list.Add(new JsonObject
            {
                ["effectiveFrom"] = date,
                ["source"] = source,
                ["points"] = new JsonArray(points.OrderBy(p => p.AzimuthDeg)
                    .Select(p => (JsonNode)new JsonObject { ["azimuth"] = p.AzimuthDeg, ["altitude"] = p.AltitudeDeg }).ToArray()),
            });
            var sorted = list.OfType<JsonObject>().OrderBy(h => h["effectiveFrom"]!.GetValue<string>(), StringComparer.Ordinal).ToList();
            var ordered = new JsonArray();
            foreach (var h in sorted)
            {
                list.Remove(h);
                ordered.Add(h);
            }

            root["horizons"] = ordered;
            SchemaVersion.KeepNewer(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
            DataWrites.Report(path);
            return path;
        }
        catch (Exception ex) when (ex is DataFileException or IOException or UnauthorizedAccessException or JsonException)
        {
            throw new DataFileException(ex.Message.StartsWith(path, StringComparison.Ordinal) ? ex.Message : $"{path}: {ex.Message}");
        }
    }

    /// <summary>The dated horizons of a Site with the source each records, in date order; none when the Site has no horizon file.</summary>
    public static IReadOnlyList<HorizonEntry> Entries(string dataFolder, string siteName)
    {
        var path = Path.Combine(dataFolder, "horizons", siteName + ".json");
        if (!File.Exists(path))
            return Array.Empty<HorizonEntry>();

        try
        {
            var text = File.ReadAllText(path);
            var horizons = Parse(text);
            using var document = JsonDocument.Parse(text);
            var sources = document.RootElement.GetProperty("horizons").EnumerateArray()
                .Select(h => h.TryGetProperty("source", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null)
                .ToList();
            return horizons.Zip(sources, (h, s) => new HorizonEntry(h, s)).OrderBy(e => e.Horizon.EffectiveFrom).ToList();
        }
        catch (Exception ex) when (ex is DataFileException or IOException or UnauthorizedAccessException)
        {
            throw new DataFileException($"{path}: {ex.Message}");
        }
    }

    /// <summary>
    /// Writes the whole list of dated horizons of a Site to horizons/&lt;site&gt;.json, in date order. Fields Asterly does not know are kept,
    /// on the file and on a horizon whose date stays the same. Two horizons from one date, a horizon without points or a point the
    /// loader refuses are refused with its message and nothing is written; a damaged file or a newer schema is never overwritten.
    /// </summary>
    public static string Write(string dataFolder, string siteName, IReadOnlyList<HorizonEntry> entries)
    {
        if (!PlainName().IsMatch(siteName))
            throw new DataFileException($"Site name '{siteName}' cannot be used for a horizon file; use letters, digits, '-' and '_'.");

        var path = Path.Combine(dataFolder, "horizons", siteName + ".json");
        var twice = entries.GroupBy(e => e.Horizon.EffectiveFrom).FirstOrDefault(g => g.Count() > 1);
        if (twice is not null)
            throw new DataFileException($"two horizons are from {Date(twice.Key)}; each date may have one horizon");

        try
        {
            JsonObject root = new() { ["schemaVersion"] = SchemaVersion.Supported };
            if (File.Exists(path))
            {
                var existing = File.ReadAllText(path);
                Parse(existing);   // refuses a newer schema or a damaged file before anything is written
                root = JsonNode.Parse(existing) as JsonObject ?? throw new DataFileException("the file must hold one JSON object");
            }

            var old = (root["horizons"] as JsonArray)?.OfType<JsonObject>().ToList() ?? new List<JsonObject>();
            var list = new JsonArray();
            foreach (var entry in entries.OrderBy(e => e.Horizon.EffectiveFrom))
            {
                var date = Date(entry.Horizon.EffectiveFrom);
                var node = old.FirstOrDefault(o => o["effectiveFrom"]?.GetValue<string>() == date) is { } known
                    ? (JsonObject)known.DeepClone()
                    : new JsonObject();
                node["effectiveFrom"] = date;
                if (entry.Source is { Length: > 0 } source)
                    node["source"] = source;
                else
                    node.Remove("source");
                node["points"] = new JsonArray(entry.Horizon.Points.OrderBy(p => p.AzimuthDeg)
                    .Select(p => (JsonNode)new JsonObject { ["azimuth"] = p.AzimuthDeg, ["altitude"] = p.AltitudeDeg }).ToArray());
                list.Add(node);
            }

            root["schemaVersion"] = SchemaVersion.Supported;
            root["horizons"] = list;
            var text = FileText.Json(root);
            Parse(text);   // the loader's own checks decide; a refusal leaves the file as it was
            FileText.Replace(path, text);
            return path;
        }
        catch (Exception ex) when (ex is DataFileException or IOException or UnauthorizedAccessException or JsonException)
        {
            throw new DataFileException(ex.Message.StartsWith(path, StringComparison.Ordinal) ? ex.Message : $"{path}: {ex.Message}");
        }
    }

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_-]*$")]
    private static partial Regex PlainName();

    private static Horizon Read(JsonElement element)
    {
        var from = Text(element, "effectiveFrom");
        if (!DateOnly.TryParseExact(from, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            throw new DataFileException($"effectiveFrom '{from}' is not a date; use yyyy-MM-dd");

        if (!element.TryGetProperty("points", out var points) || points.ValueKind != JsonValueKind.Array
            || points.GetArrayLength() == 0)
            throw new DataFileException($"horizon from {from}: points is missing or empty");

        return new Horizon(date, points.EnumerateArray()
            .Select(p => new HorizonPoint(Number(p, "azimuth", 0, 360), Number(p, "altitude", 0, 90)))
            .ToList());
    }

    private static string Text(JsonElement parent, string property) => JsonFields.String(parent, property);

    private static double Number(JsonElement parent, string property, double min, double max) =>
        JsonFields.Number(parent, property, min, max);
}

/// <summary>A dated Horizon as filed, with the source it records (for example "NINA horizon: skyline.hrz" or "manual").</summary>
public sealed record HorizonEntry(Horizon Horizon, string? Source);
