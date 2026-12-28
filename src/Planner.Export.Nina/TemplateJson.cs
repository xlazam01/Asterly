using System.Text.Json.Nodes;

namespace Planner.Export.Nina;

/// <summary>
/// Helpers for NINA's sequence files: Json.NET with type names and reference preservation ($id / $ref). Mirrors
/// tools/template/nina_template.py, which builds the template the export fills in.
/// </summary>
internal static class TemplateJson
{
    public static IEnumerable<JsonObject> Walk(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                yield return o;
                foreach (var child in o.Select(p => p.Value).ToList())
                    foreach (var inner in Walk(child))
                        yield return inner;
                break;
            case JsonArray a:
                foreach (var child in a.ToList())
                    foreach (var inner in Walk(child))
                        yield return inner;
                break;
        }
    }

    public static string ShortType(JsonObject node) => node["$type"]!.GetValue<string>().Split(',')[0].Split('.')[^1];

    public static bool IsType(JsonObject node, string type) => node["$type"] is JsonValue && ShortType(node) == type;

    public static string? NameOf(JsonObject node) => node["Name"] is JsonValue v && v.TryGetValue<string>(out var name) ? name : null;

    public static JsonArray Items(JsonObject container) => container["Items"]!["$values"]!.AsArray();

    public static JsonArray Conditions(JsonObject container) => container["Conditions"]!["$values"]!.AsArray();

    public static List<JsonObject> OfType(JsonNode root, string type) => Walk(root).Where(n => IsType(n, type)).ToList();

    public static JsonObject? FindNamed(JsonNode root, string name) => Walk(root).FirstOrDefault(n => NameOf(n) == name);

    /// <summary>
    /// Replaces every reference (except Parent) by a full copy of the object it points at. A template shares objects, for
    /// example the clock provider, through the first definition; once groups are dropped or cloned that definition may be
    /// gone or in the wrong place, so each use carries its own copy until <see cref="ShareProviders"/> shares them again.
    /// </summary>
    public static void ExpandReferences(JsonNode root)
    {
        var definitions = new Dictionary<string, JsonObject>();
        foreach (var node in Walk(root))
            if (node["$id"] is JsonValue id)
                definitions.TryAdd(id.GetValue<string>(), node);

        for (var pass = 0; pass < 3; pass++)
            foreach (var node in Walk(root))
                foreach (var key in node.Select(p => p.Key).ToList())
                    if (key != "Parent" && node[key] is JsonObject value && value.Count == 1 && value["$ref"] is JsonValue reference
                        && definitions.TryGetValue(reference.GetValue<string>(), out var target))
                        node[key] = target.DeepClone();
    }

    /// <summary>Forgets every Parent reference; cloned items point at containers that may come later or be gone.</summary>
    public static void ClearParents(JsonNode root)
    {
        foreach (var node in Walk(root))
            if (node["Parent"] is JsonObject parent && parent.ContainsKey("$ref"))
                node["Parent"] = null;
    }

    /// <summary>
    /// One pass in document order: every $id gets the next number; a $ref points at the latest earlier definition of its old id,
    /// which inside a clone is the clone's own copy.
    /// </summary>
    public static void Renumber(JsonNode root)
    {
        var current = new Dictionary<string, string>();
        var counter = 0;
        foreach (var node in Walk(root))
        {
            if (node["$id"] is JsonValue id)
            {
                counter++;
                current[id.GetValue<string>()] = counter.ToString();
                node["$id"] = counter.ToString();
            }
            else if (node["$ref"] is JsonValue reference)
            {
                var old = reference.GetValue<string>();
                node["$ref"] = current.TryGetValue(old, out var mapped)
                    ? mapped
                    : throw new InvalidOperationException($"$ref {old} points at no earlier $id");
            }
        }
    }

    /// <summary>
    /// NINA keeps one object per date-time provider: written once, referred to afterwards. A second full definition makes the
    /// item that holds it load as an empty placeholder. Call after <see cref="Renumber"/>, then renumber again.
    /// </summary>
    public static void ShareProviders(JsonNode root)
    {
        var first = new Dictionary<string, string>();
        foreach (var node in Walk(root))
            foreach (var key in node.Select(p => p.Key).ToList())
                if (node[key] is JsonObject value && value["$type"] is JsonValue type && value["$id"] is JsonValue id
                    && type.GetValue<string>().Contains("DateTimeProvider.", StringComparison.Ordinal))
                {
                    var kind = type.GetValue<string>();
                    if (first.TryGetValue(kind, out var shared))
                        node[key] = new JsonObject { ["$ref"] = shared };
                    else
                        first[kind] = id.GetValue<string>();
                }
    }

    /// <summary>Points every item, condition and trigger at the container that holds it, as NINA writes them.</summary>
    public static void SetParents(JsonNode root)
    {
        foreach (var container in Walk(root).Where(n => n["$id"] is JsonValue).ToList())
            foreach (var key in new[] { "Items", "Conditions", "Triggers" })
                if (container[key] is JsonObject collection && collection["$values"] is JsonArray values)
                    foreach (var item in values.OfType<JsonObject>().Where(i => i.ContainsKey("Parent")))
                        item["Parent"] = new JsonObject { ["$ref"] = container["$id"]!.GetValue<string>() };
    }

    /// <summary>Problems a NINA load would trip over: duplicate ids, references to ids not defined before.</summary>
    public static List<string> Check(JsonNode root)
    {
        var problems = new List<string>();
        var seen = new HashSet<string>();
        foreach (var node in Walk(root))
        {
            if (node["$id"] is JsonValue id && !seen.Add(id.GetValue<string>()))
                problems.Add($"duplicate $id {id.GetValue<string>()}");
            if (node["$ref"] is JsonValue reference && !seen.Contains(reference.GetValue<string>()))
                problems.Add($"$ref {reference.GetValue<string>()} is not defined before it is used");
        }

        return problems;
    }
}
