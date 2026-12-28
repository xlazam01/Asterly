using System.Text.Json;
using System.Text.Json.Nodes;

namespace Planner.App;

/// <summary>
/// The folders the app starts with, kept in <c>paths.json</c> under the user's local application data: they cannot live in the data
/// folder, which is what they point to. A start-up argument (<c>--data</c>, <c>--catalogue</c>, <c>--template</c>) wins over this file,
/// and this file wins over the built-in default. A change takes effect at the next start.
/// </summary>
public sealed record LocalPaths(string? DataFolder = null, string? CatalogueFolder = null, string? TemplatePath = null)
{
    public const string FileName = "paths.json";

    public static LocalPaths Load(string folder)
    {
        try
        {
            var node = JsonNode.Parse(File.ReadAllText(Path.Combine(folder, FileName)));
            string? Text(string name) => node?[name]?.GetValue<string>() is { Length: > 0 } text ? text : null;
            return new LocalPaths(Text("dataFolder"), Text("catalogueFolder"), Text("templatePath"));
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or UnauthorizedAccessException or FormatException)
        {
            return new LocalPaths();
        }
    }

    /// <summary>Saves the paths; false when the file could not be written.</summary>
    public bool Save(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var root = new JsonObject { ["dataFolder"] = DataFolder, ["catalogueFolder"] = CatalogueFolder, ["templatePath"] = TemplatePath };
            File.WriteAllText(Path.Combine(folder, FileName), root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
