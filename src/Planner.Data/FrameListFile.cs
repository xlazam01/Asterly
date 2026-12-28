using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Planner.Engine;

namespace Planner.Data;

/// <summary>One folder a Project remembers (#310): its path as typed on the machine that scanned it, when it was last read, and the light frames found then.</summary>
public sealed record ScannedFolder(string Path, DateOnly ScannedOn, IReadOnlyList<LightFrame> Frames);

/// <summary>
/// The existing frames of a Project (#310), kept in &lt;dataFolder&gt;/projects/frames/&lt;project&gt;.json beside the project files (so it syncs with them) and apart from the owner's file:
/// the remembered folders, each with the frame list of its last scan (start, filter, exposure, file), so Sessions can be built later
/// without a rescan. The files-sourced hours are worked out from it, never stored. Asterly writes this file whole, atomically.
/// </summary>
public static class FrameListFile
{
    public static string PathFor(string dataFolder, string projectName)
    {
        if (!ProjectFile.IsValidName(projectName))
            throw new DataFileException($"project name '{projectName}' cannot be used for a frame list");
        return System.IO.Path.Combine(dataFolder, "projects", "frames", projectName + ".json");
    }

    /// <summary>The remembered folders, or null when the Project has never had a scan applied.</summary>
    public static IReadOnlyList<ScannedFolder>? Load(string dataFolder, string projectName)
    {
        var path = PathFor(dataFolder, projectName);
        if (!File.Exists(path))
            return null;

        try
        {
            using var document = JsonFields.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            SchemaVersion.Check(root);
            var folders = new List<ScannedFolder>();
            foreach (var folder in JsonFields.Array(root, "folders").EnumerateArray())
            {
                var frames = new List<LightFrame>();
                foreach (var frame in JsonFields.Array(folder, "frames").EnumerateArray())
                {
                    var start = ExistingFrames.StartOf(JsonFields.String(frame, "dateObs"))
                        ?? throw new DataFileException("a frame's dateObs is not a date and time");
                    frames.Add(new LightFrame(start, JsonFields.String(frame, "filter"), JsonFields.Number(frame, "exposure", 0, 1e6),
                        JsonFields.String(frame, "file")));
                }

                var on = JsonFields.String(folder, "scannedOn");
                if (!DateOnly.TryParseExact(on, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var scannedOn))
                    throw new DataFileException($"scannedOn '{on}' is not a date; use yyyy-MM-dd");
                folders.Add(new ScannedFolder(JsonFields.String(folder, "path"), scannedOn, frames));
            }

            return folders;
        }
        catch (Exception ex) when (ex is DataFileException or JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            throw new DataFileException($"{path}: {ex.Message}");
        }
    }

    /// <summary>The scan's hours per filter over the unique frames of all folders, or null without a frame list.</summary>
    public static IReadOnlyList<FilterFrames>? Totals(string dataFolder, string projectName) =>
        Load(dataFolder, projectName) is { } folders ? ExistingFrames.Totals(folders.SelectMany(f => f.Frames)) : null;

    /// <summary>The Project with its files-sourced hours from the frame list put over the project file's (see ExistingFrames.WithScan).</summary>
    public static Project ApplyToProject(string dataFolder, Project project) =>
        ExistingFrames.WithScan(project, Totals(dataFolder, project.Name));

    /// <summary>Writes the folder list whole: to a file beside it first, swapped in only once it is all written.</summary>
    public static string Save(string dataFolder, string projectName, IReadOnlyList<ScannedFolder> folders)
    {
        var path = PathFor(dataFolder, projectName);
        SchemaVersion.KeepNewer(path);
        var root = new JsonObject
        {
            ["schemaVersion"] = SchemaVersion.Supported,
            ["folders"] = new JsonArray(folders.Select(folder => (JsonNode)new JsonObject
            {
                ["path"] = folder.Path,
                ["scannedOn"] = folder.ScannedOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["frames"] = new JsonArray(folder.Frames.Select(frame => (JsonNode)new JsonObject
                {
                    ["dateObs"] = frame.StartUtc.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
                    ["filter"] = frame.Filter,
                    ["exposure"] = frame.ExposureSeconds,
                    ["file"] = frame.File,
                }).ToArray()),
            }).ToArray()),
        };

        var temp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllText(temp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
            File.Move(temp, path, overwrite: true);
            DataWrites.Report(path);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (File.Exists(temp))
                File.Delete(temp);
            throw new DataFileException($"{path}: {ex.Message}");
        }
    }
}
