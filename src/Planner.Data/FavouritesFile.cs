using System.Text.Json;
using System.Text.Json.Nodes;

namespace Planner.Data;

/// <summary>
/// The owner's favourite targets, a list of catalogue identifiers in &lt;dataFolder&gt;/favourites.json. The file is created when the
/// first target is starred and edited in place afterwards, so fields the owner adds stay; a file that cannot be read is an error
/// naming it and is never overwritten.
/// </summary>
public static class FavouritesFile
{
    public static string PathIn(string dataFolder) => Path.Combine(DataFolder.Resolve(dataFolder), "favourites.json");

    public static IReadOnlySet<string> Load(string dataFolder)
    {
        var path = PathIn(dataFolder);
        return Read(path) is { } root ? Targets(root, path).ToHashSet(StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);
    }

    /// <summary>Stars or unstars one target.</summary>
    public static void Set(string dataFolder, string targetId, bool favourite)
    {
        if (string.IsNullOrWhiteSpace(targetId))
            throw new DataFileException("a favourite needs a target identifier");

        var path = PathIn(dataFolder);
        var root = Read(path) ?? new JsonObject { ["schemaVersion"] = SchemaVersion.Supported };
        var targets = Targets(root, path).ToList();
        if (favourite && !targets.Contains(targetId))
            targets.Add(targetId);
        else if (!favourite)
            targets.RemoveAll(t => t == targetId);

        root["targets"] = new JsonArray(targets.Select(t => (JsonNode?)JsonValue.Create(t)).ToArray());
        Write(path, root);
    }

    private static JsonObject? Read(string path)
    {
        if (!File.Exists(path))
            return null;

        try
        {
            var text = File.ReadAllText(path);
            using (var document = JsonFields.Parse(text))
                SchemaVersion.Check(document.RootElement);

            return JsonNode.Parse(text) as JsonObject ?? throw new DataFileException("the file must hold one JSON object");
        }
        catch (Exception ex) when (ex is DataFileException or IOException or UnauthorizedAccessException or JsonException)
        {
            throw new DataFileException($"{path}: {ex.Message}");
        }
    }

    private static IEnumerable<string> Targets(JsonObject root, string path)
    {
        if (root["targets"] is null)
            return Array.Empty<string>();

        if (root["targets"] is not JsonArray array || array.Any(n => n is not JsonValue v || !v.TryGetValue<string>(out var s) || s.Length == 0))
            throw new DataFileException($"{path}: targets must be a list of identifiers");

        return array.Select(n => n!.GetValue<string>()).ToList();
    }

    private static void Write(string path, JsonObject root)
    {
        SchemaVersion.KeepNewer(path);
        var temp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
            if (File.Exists(path))
                File.Replace(temp, path, destinationBackupFileName: null);
            else
                File.Move(temp, path);
            DataWrites.Report(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (File.Exists(temp))
                File.Delete(temp);
            throw new DataFileException($"{path}: {ex.Message}");
        }
    }
}
