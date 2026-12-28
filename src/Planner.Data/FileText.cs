using System.Text.Json;
using System.Text.Json.Nodes;

namespace Planner.Data;

/// <summary>Writing the owner's data files from the editors: indented JSON, replaced in one step so a failed write leaves the old file.</summary>
internal static class FileText
{
    public static string Json(JsonNode root) => root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });

    public static void Replace(string path, string text)
    {
        SchemaVersion.KeepNewer(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, text + "\n");
        File.Move(temp, path, overwrite: true);
        DataWrites.Report(path);
    }
}
