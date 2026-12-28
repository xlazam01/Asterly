using System.Text.Json;
using System.Text.Json.Nodes;

namespace Planner.Data;

/// <summary>
/// One labelled NINA template (#139): what the owner calls it, its file (relative to the data folder's <c>nina</c> folder, or a full
/// path), and the Rigs it is the default for at Export.
/// </summary>
public sealed record NinaTemplateEntry(string Label, string File, IReadOnlyList<string> DefaultForRigs)
{
    public string PathIn(string dataFolder) =>
        Path.IsPathRooted(File) ? File : Path.GetFullPath(Path.Combine(dataFolder, "nina", File));
}

/// <summary>
/// The owner's labelled NINA templates, <c>nina/templates.json</c> in the data folder (#139, docs/nina-template.md):
/// <c>{ "schemaVersion": 1, "templates": [ { "label": "LRGB", "file": "templates/lrgb.json", "defaultFor": ["main"] } ] }</c>.
/// Asterly only reads the templates themselves, never changes them. Without the file there is no list, and the export uses the single
/// template as before.
/// </summary>
public static class NinaTemplateList
{
    public const int CurrentSchemaVersion = 1;

    public static string PathOf(string dataFolder) => Path.Combine(dataFolder, "nina", "templates.json");

    /// <summary>The list in its saved order; empty without the file. A broken file throws <see cref="DataFileException"/>.</summary>
    public static IReadOnlyList<NinaTemplateEntry> Load(string dataFolder)
    {
        var path = PathOf(dataFolder);
        if (!System.IO.File.Exists(path))
            return Array.Empty<NinaTemplateEntry>();

        try
        {
            using var document = JsonDocument.Parse(System.IO.File.ReadAllText(path));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("templates", out var list) || list.ValueKind != JsonValueKind.Array)
                throw new DataFileException("templates.json: \"templates\" is missing or not a list");

            var entries = new List<NinaTemplateEntry>();
            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    throw new DataFileException("templates.json: every template is an object");
                var rigs = item.TryGetProperty("defaultFor", out var forRigs) && forRigs.ValueKind == JsonValueKind.Array
                    ? forRigs.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.String).Select(r => r.GetString()!.Trim()).Where(r => r.Length > 0).ToList()
                    : new List<string>();
                entries.Add(new NinaTemplateEntry(Text(item, "label"), Text(item, "file"), rigs));
            }

            if (Problem(entries) is { } problem)
                throw new DataFileException("templates.json: " + problem);
            return entries;
        }
        catch (JsonException ex)
        {
            throw new DataFileException($"templates.json is not valid JSON: {ex.Message}");
        }
    }

    /// <summary>What is wrong with a list, or null: every label and file given, labels unique, a Rig the default of one template at most.</summary>
    public static string? Problem(IReadOnlyList<NinaTemplateEntry> entries)
    {
        foreach (var entry in entries)
        {
            if (entry.Label.Trim().Length == 0)
                return "a template has no label";
            if (entry.File.Trim().Length == 0)
                return $"template '{entry.Label}' has no file";
        }

        if (entries.GroupBy(e => e.Label.Trim(), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
            return $"the label '{twice.Key}' is used twice";
        if (entries.SelectMany(e => e.DefaultForRigs.Select(r => (Rig: r, e.Label)))
                .GroupBy(x => x.Rig, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } rig)
            return $"Rig '{rig.Key}' is the default of {string.Join(" and ", rig.Select(x => x.Label))}; choose one";
        return null;
    }

    /// <summary>Writes the list in one step (an empty list removes the file). Throws <see cref="DataFileException"/> on a wrong list.</summary>
    public static void Save(string dataFolder, IReadOnlyList<NinaTemplateEntry> entries)
    {
        if (Problem(entries) is { } problem)
            throw new DataFileException(problem);

        var path = PathOf(dataFolder);
        if (entries.Count == 0)
        {
            if (System.IO.File.Exists(path))
            {
                System.IO.File.Delete(path);
                DataWrites.Report(path);
            }
            return;
        }

        var list = new JsonArray();
        foreach (var entry in entries)
        {
            var node = new JsonObject { ["label"] = entry.Label.Trim(), ["file"] = entry.File.Trim() };
            if (entry.DefaultForRigs.Count > 0)
                node["defaultFor"] = new JsonArray(entry.DefaultForRigs.Select(r => (JsonNode)JsonValue.Create(r)!).ToArray());
            list.Add(node);
        }

        FileText.Replace(path, FileText.Json(new JsonObject { ["schemaVersion"] = CurrentSchemaVersion, ["templates"] = list }));
    }

    /// <summary>The template a Rig exports with by default: the one that names it, else null.</summary>
    public static NinaTemplateEntry? DefaultFor(IReadOnlyList<NinaTemplateEntry> entries, string? rigName) =>
        rigName is null ? null : entries.FirstOrDefault(e => e.DefaultForRigs.Contains(rigName, StringComparer.OrdinalIgnoreCase));

    private static string Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : "";
}
