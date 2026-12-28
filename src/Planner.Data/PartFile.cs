using System.Text.Json;
using System.Text.Json.Nodes;

namespace Planner.Data;

/// <summary>
/// One filter line of a filter set as typed: the numbers and names are text, an empty flat exposure or station name means not set.
/// CatalogueId is the catalogue filter the line was added from (#342), kept in the file as <c>catalogueId</c>.
/// </summary>
public sealed record FilterLine(string Name, string StationName, string Kind, string Role, string FlatExposure, string? CatalogueId = null);

/// <summary>
/// A part as an editor holds it: the name, the fields of <see cref="ExtraFields.Of"/>, and for a filter set its filters. Origin is the
/// catalogue entry the part was copied from (CAT-003), null for a part typed by hand.
/// </summary>
public sealed record PartData(string Name, IReadOnlyDictionary<string, string> Values, IReadOnlyList<FilterLine> Filters, CatalogueOrigin? Origin = null)
{
    public static PartData Empty(PartKind kind) => new(
        "", ExtraFields.Of(kind).Where(f => f.Default.Length > 0).ToDictionary(f => f.Key, f => f.Default),
        kind is PartKind.FilterSet ? new[] { new FilterLine("", "", "broadband", "other", "") } : Array.Empty<FilterLine>());
}

/// <summary>
/// Reading and writing one equipment part file on its own (the Parts tab, #322): the file is edited in place so fields Asterly does not
/// know are kept, and the result is checked with the loader the Rigs use before anything is written.
/// </summary>
public static class PartFile
{
    public static readonly IReadOnlyList<string> FilterKinds = new[] { "narrowband", "broadband" };
    public static readonly IReadOnlyList<string> FilterRoles = new[] { "other", "dualBand", "siiOiii", "lightPollution", "uvIrCut" };

    /// <summary>A filter set lists its filters; so does a smart telescope (its built-in filters, which may be none).</summary>
    public static bool HasFilters(PartKind kind) => kind is PartKind.FilterSet or PartKind.SmartTelescope;

    /// <summary>The part as its file holds it. A file the loader would refuse is a <see cref="DataFileException"/> naming the file.</summary>
    public static PartData Read(string dataFolder, PartKind kind, string file)
    {
        var text = EquipmentLibrary.ReadText(dataFolder, kind, file)
            ?? throw new DataFileException($"{EquipmentLibrary.PathOf(dataFolder, kind, file)}: there is no {EquipmentLibrary.Subfolder(kind)} part named {file}");
        RigFile.ReadPart(dataFolder, kind, file);   // the loader's own rules, with the file's name in its message

        using var document = JsonFields.Parse(text);
        var root = document.RootElement;
        var name = JsonFields.Has(root, "name") ? JsonFields.String(root, "name") : file;
        var extra = ExtraFields.Read(kind, root);
        var filters = new List<FilterLine>();
        if (HasFilters(kind) && JsonFields.Has(root, "filters") && root.GetProperty("filters").ValueKind == JsonValueKind.Array)
        {
            string Text(JsonElement f, string key) =>
                f.TryGetProperty(key, out var v) ? (v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.GetRawText()) : "";
            foreach (var f in root.GetProperty("filters").EnumerateArray())
                filters.Add(new FilterLine(Text(f, "name"), Text(f, "stationName") is { Length: > 0 } s ? s : Text(f, "ninaName"), Text(f, "kind"), Text(f, "role") is { Length: > 0 } r ? r : "other", Text(f, "flatExposureSec"),
                    Text(f, "catalogueId") is { Length: > 0 } c ? c : null));
        }

        return new PartData(name, extra.Values, filters, OriginOf(root));
    }

    /// <summary>The <c>catalogue</c> block of a part file (CAT-003), or null when the part was typed by hand or the block is not usable.</summary>
    private static CatalogueOrigin? OriginOf(JsonElement root)
    {
        if (!root.TryGetProperty("catalogue", out var block) || block.ValueKind != JsonValueKind.Object
            || !block.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String
            || !block.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.String)
            return null;
        var values = new Dictionary<string, string>();
        if (block.TryGetProperty("values", out var copied) && copied.ValueKind == JsonValueKind.Object)
            foreach (var p in copied.EnumerateObject())
                values[p.Name] = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() ?? "" : p.Value.GetRawText();
        return new CatalogueOrigin(id.GetString()!, version.GetString()!, values);
    }

    /// <summary>The problems with typed values, in the form's words; empty when the part can be written.</summary>
    public static IReadOnlyList<string> Problems(PartKind kind, PartData data)
    {
        var problems = new List<string>(ExtraFields.Problems(kind, new ExtraEquipment(data.Name, data.Values)));
        if (!HasFilters(kind))
            return problems;

        if (data.Filters.Count == 0 && kind == PartKind.FilterSet)
            problems.Add("List at least one filter.");
        foreach (var (row, index) in data.Filters.Select((r, i) => (r, i)))
        {
            var name = row.Name.Trim();
            var label = name.Length > 0 ? $"Filter {index + 1} ({name})" : $"Filter {index + 1}";
            if (name.Length == 0)
                problems.Add($"Filter {index + 1} has no name.");
            if (!FilterKinds.Contains(row.Kind))
                problems.Add($"{label}: choose narrowband or broadband.");
            if (row.FlatExposure.Trim().Length > 0)
            {
                if (!double.TryParse(row.FlatExposure.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var seconds))
                    problems.Add($"{label}: flat exposure must be a number.");
                else if (seconds < RigFile.FlatExposureSec.Min || seconds > RigFile.FlatExposureSec.Max)
                    problems.Add($"{label}: flat exposure must be from 0.001 to 3600 s.");
            }
        }

        foreach (var twice in data.Filters.Where(f => f.Name.Trim().Length > 0).GroupBy(f => f.Name.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            problems.Add($"Two filters are named {twice.First().Name.Trim()}; use each name once.");
        return problems;
    }

    /// <summary>
    /// Writes the part file, a new one when <paramref name="create"/> (refused if the name is taken). The values are checked with the
    /// loader first; a refusal changes no file. Returns the path.
    /// </summary>
    public static string Write(string dataFolder, PartKind kind, string file, PartData data, bool create)
    {
        if (!RigFile.IsValidName(file))
            throw new DataFileException($"Part name '{file}' cannot be used for a file; use letters, digits, '-' and '_'.");
        var path = EquipmentLibrary.PathOf(dataFolder, kind, file);
        if (create && File.Exists(path))
            throw new DataFileException($"There is already a {ExtraFields.Title(kind).ToLowerInvariant()} part named {file}.");
        if (Problems(kind, data) is { Count: > 0 } problems)
            throw new DataFileException(string.Join(" ", problems));

        JsonObject root;
        try
        {
            root = !create && File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? new JsonObject() : new JsonObject();
        }
        catch (JsonException ex)
        {
            throw new DataFileException($"{path}: not valid JSON ({ex.Message}); fix or remove the file by hand first.");
        }

        root["schemaVersion"] = SchemaVersion.Supported;
        ExtraFields.Fill(kind, root, new ExtraEquipment(data.Name, data.Values));
        if (HasFilters(kind))
        {
            var old = (root["filters"] as JsonArray)?.OfType<JsonObject>().ToList() ?? new List<JsonObject>();
            var filters = new JsonArray();
            foreach (var line in data.Filters)
            {
                var node = old.FirstOrDefault(o => o["name"]?.GetValue<string>() == line.Name.Trim()) is { } known ? (JsonObject)known.DeepClone() : new JsonObject();
                node["name"] = line.Name.Trim();
                node["kind"] = line.Kind;
                node["role"] = line.Role;
                if (line.FlatExposure.Trim().Length > 0)
                    node["flatExposureSec"] = double.Parse(line.FlatExposure.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
                else
                    node.Remove("flatExposureSec");
                if (line.StationName.Trim().Length > 0)
                    node["stationName"] = line.StationName.Trim();
                else
                    node.Remove("stationName");
                node.Remove("ninaName");   // #340: the older name of stationName
                if (line.CatalogueId is { Length: > 0 } catalogueId)
                    node["catalogueId"] = catalogueId;
                filters.Add(node);
            }

            root["filters"] = filters;
        }

        if (data.Origin is { } origin)
        {
            var block = root["catalogue"] as JsonObject ?? new JsonObject();
            var entry = PartsCatalogue.Shipped.Find(origin.Id);
            block["id"] = origin.Id;
            block["version"] = origin.Version;
            var values = new JsonObject();
            foreach (var (key, value) in origin.Values.OrderBy(v => v.Key, StringComparer.Ordinal))
                values[key] = value;
            block["values"] = values;
            // The whole entry as the catalogue gave it, kept for later use (type, image circle, bands, ...); nothing in v1 reads it.
            if (create && entry is not null)
                block["entry"] = entry.Fields.DeepClone();
            root["catalogue"] = block;
        }
        else
        {
            root.Remove("catalogue");
        }

        var text = FileText.Json(root);
        RigFile.ReadPart(dataFolder, kind, file, text);   // the loader's own checks, on the text about to be written
        FileText.Replace(path, text);
        return path;
    }
}
