using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Planner.Engine;

namespace Planner.Data;

/// <summary>The fields of a Project that can be changed in place; null leaves a field alone, ClearMode removes the mode override.</summary>
public sealed record ProjectChange(
    ProjectState? State = null, ImagingModeChoice? Mode = null, bool ClearMode = false, FramingMode? Framing = null,
    IReadOnlyList<HourGoal>? Goals = null, DateOnly? UpdatedOn = null);

/// <summary>Projects are one JSON file each under &lt;dataFolder&gt;/projects/, named after the Project.</summary>
public static partial class ProjectFile
{
    private static readonly Dictionary<string, ProjectState> StateNames = new()
    {
        ["idea"] = ProjectState.Idea, ["planned"] = ProjectState.Planned, ["active"] = ProjectState.Active,
        ["paused"] = ProjectState.Paused, ["complete"] = ProjectState.Complete, ["archived"] = ProjectState.Archived,
    };

    private static readonly Dictionary<string, ImagingModeChoice> ModeNames = new()
    {
        ["narrowband"] = ImagingModeChoice.Narrowband, ["broadband"] = ImagingModeChoice.Broadband,
        ["both"] = ImagingModeChoice.Both,
    };

    private static readonly Dictionary<string, FramingMode> FramingNames = new()
    {
        ["single"] = FramingMode.SingleFrame, ["mosaic"] = FramingMode.Mosaic,
    };

    private static readonly Dictionary<string, Source> SourceNames = new()
    {
        ["computed"] = Source.Computed, ["files"] = Source.Files, ["station"] = Source.Station, ["manual"] = Source.Manual,
        ["nina"] = Source.Station,   // #340: the source was called NINA before; older files still load
    };

    /// <summary>A candidate becomes a Project named after its identifier, Planned and with no goals yet.</summary>
    public static Project Create(
        Target candidate, string? name = null, ProjectState state = ProjectState.Planned, IReadOnlyList<HourGoal>? goals = null)
    {
        var projectName = name ?? NameFrom(candidate.Id);
        CheckName(projectName);
        return new Project(
            projectName, candidate.Id, state, null, FramingMode.SingleFrame,
            goals ?? Array.Empty<HourGoal>(), Array.Empty<ProgressHours>());
    }

    /// <summary>Writes the Project to projects/&lt;name&gt;.json and refuses to replace a file the owner may have edited.</summary>
    public static string Save(string dataFolder, Project project)
    {
        CheckName(project.Name);
        var path = Path.Combine(dataFolder, "projects", project.Name + ".json");
        var exists = new DataFileException($"{path} already exists; edit that file or choose another name");
        if (File.Exists(path))
            throw exists;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            // CreateNew fails if the file appeared since the check above, so an existing file is never replaced.
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            stream.Write(Encoding.UTF8.GetBytes(Serialize(project)));
        }
        catch (IOException) when (File.Exists(path))
        {
            throw exists;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DataFileException($"{path}: {ex.Message}");
        }

        return path;
    }

    /// <summary>
    /// Stores (or, with null, removes) the framing lock in an existing Project file and changes nothing else in it, so
    /// fields the owner added themselves survive. Never creates a file.
    /// </summary>
    public static void SetFramingLock(string dataFolder, string name, FramingLock? framingLock, DateOnly? updatedOn = null) =>
        EditInPlace(dataFolder, name, root =>
        {
            root.Remove("framingLock");
            if (framingLock is not null)
                root["framingLock"] = JsonNode.Parse(LockJson(framingLock));
            Stamp(root, updatedOn);
        });

    /// <summary>The date the app last wrote to the project, kept as updatedOn (yyyy-MM-dd) for the Score's recent-project points.</summary>
    private static void Stamp(JsonObject root, DateOnly? updatedOn)
    {
        if (updatedOn is { } date)
            root["updatedOn"] = date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Changes the named fields of an existing Project file and nothing else in it, so fields the owner added survive. The result is
    /// checked as a whole before it is swapped in, so a refused change leaves the file as it was. A goal cannot be dropped while it
    /// still has progress (reset the progress first). Never creates a file and never renames one.
    /// </summary>
    public static void Update(string dataFolder, string name, ProjectChange change) =>
        EditInPlace(dataFolder, name, root =>
        {
            if (change.State is { } state)
                root["state"] = Token(state);
            if (change.Framing is { } framing)
                root["framing"] = framing == FramingMode.Mosaic ? "mosaic" : "single";
            if (change.ClearMode)
                root.Remove("mode");
            else if (change.Mode is { } mode)
                root["mode"] = Token(mode);

            if (change.Goals is { } goals)
            {
                var array = new JsonArray();
                foreach (var goal in goals)
                    array.Add(new JsonObject { ["filter"] = goal.Filter, ["hours"] = goal.Hours });
                root["goals"] = array;
            }

            Stamp(root, change.UpdatedOn);
        });

    /// <summary>
    /// Takes one filter's entry out of the file's progress, and nothing else (#310): Reset of a manual value the owner wrote into the
    /// file, once a folder scan has a files value for it to fall back to. No entry for the filter changes nothing.
    /// </summary>
    public static void RemoveProgress(string dataFolder, string name, string filter, DateOnly? updatedOn = null)
    {
        if (Load(dataFolder, name).Progress.All(p => p.Filter != filter))
            return;

        EditInPlace(dataFolder, name, root =>
        {
            if (root["progress"] is not JsonArray items)
                return;
            foreach (var item in items.OfType<JsonObject>().Where(i => i["filter"]?.GetValue<string>() == filter).ToList())
                items.Remove(item);
            if (items.Count == 0)
                root.Remove("progress");
            Stamp(root, updatedOn);
        });
    }

    /// <summary>
    /// Reads the file, lets <paramref name="edit"/> change the JSON, checks the result parses as a Project, and swaps it in
    /// atomically from a file beside it.
    /// </summary>
    private static void EditInPlace(string dataFolder, string name, Action<JsonObject> edit)
    {
        CheckName(name);
        var path = Path.Combine(dataFolder, "projects", name + ".json");
        if (!File.Exists(path))
            throw new DataFileException($"Project file not found: {path}");

        var temp = path + ".tmp";
        try
        {
            if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject root)
                throw new DataFileException($"{path}: not a JSON object");

            edit(root);
            var text = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";
            Parse(text);   // refuse a result that is not a valid Project, before anything is written

            File.WriteAllText(temp, text);
            File.Replace(temp, path, destinationBackupFileName: null);
            DataWrites.Report(path);
        }
        catch (JsonException ex)
        {
            throw new DataFileException($"{path}: not valid JSON ({ex.Message})");
        }
        catch (DataFileException ex) when (!ex.Message.StartsWith(path))
        {
            throw new DataFileException($"{path}: {ex.Message}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (File.Exists(temp))
                File.Delete(temp);
            throw new DataFileException($"{path}: {ex.Message}");
        }
    }
    public static Project Load(string dataFolder, string name)
    {
        var path = Path.Combine(dataFolder, "projects", name + ".json");
        if (!File.Exists(path))
            throw new DataFileException($"Project file not found: {path}");

        return Read(path);
    }

    /// <summary>Every Project in the folder, in name order; an absent folder means no Projects.</summary>
    public static IReadOnlyList<Project> LoadAll(string dataFolder)
    {
        var folder = Path.Combine(dataFolder, "projects");
        if (!Directory.Exists(folder))
            return Array.Empty<Project>();

        var projects = new List<(Project Project, string Path)>();
        foreach (var path in Directory.EnumerateFiles(folder, "*.json").OrderBy(p => p, StringComparer.Ordinal))
        {
            var project = Read(path);
            if (projects.FirstOrDefault(x => x.Project.Name == project.Name) is { Path: not null } first)
                throw new DataFileException($"{path}: project name '{project.Name}' is already used by {first.Path}");
            projects.Add((project, path));
        }

        return projects.Select(x => x.Project).OrderBy(p => p.Name, StringComparer.Ordinal).ToList();
    }

    private static Project Read(string path)
    {
        try
        {
            return Parse(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is DataFileException or IOException or UnauthorizedAccessException)
        {
            throw new DataFileException($"{path}: {ex.Message}");
        }
    }

    public static Project Parse(string json)
    {
        using var document = JsonFields.Parse(json);
        var root = document.RootElement;
        SchemaVersion.Check(root);

        var name = JsonFields.String(root, "name");
        CheckName(name);

        var goals = Goals(root);
        return new Project(
            name,
            JsonFields.String(root, "target"),
            JsonFields.Choice(root, "state", StateNames),
            JsonFields.Has(root, "mode") ? JsonFields.Choice(root, "mode", ModeNames) : null,
            JsonFields.Choice(root, "framing", FramingNames, FramingMode.SingleFrame),
            goals,
            Progress(root, goals),
            FramingLockFrom(root),
            LastActivityFrom(root));
    }

    private static DateOnly? LastActivityFrom(JsonElement root)
    {
        if (!JsonFields.Has(root, "updatedOn"))
            return null;

        var text = JsonFields.String(root, "updatedOn");
        return DateOnly.TryParseExact(text, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date)
            ? date
            : throw new DataFileException($"updatedOn '{text}' is not a date; use yyyy-MM-dd");
    }

    private static FramingLock? FramingLockFrom(JsonElement root)
    {
        if (!JsonFields.Has(root, "framingLock"))
            return null;

        var framingLock = JsonFields.Object(root, "framingLock");
        var lockedOn = JsonFields.String(framingLock, "lockedOn");
        if (!DateOnly.TryParseExact(lockedOn, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var date))
            throw new DataFileException($"lockedOn '{lockedOn}' is not a date; use yyyy-MM-dd");

        return new FramingLock(
            date,
            JsonFields.Number(framingLock, "centerRaHours", 0, 23.9999999),
            JsonFields.Number(framingLock, "centerDecDeg", -90, 90),
            JsonFields.Number(framingLock, "positionAngleDeg", 0, 179.9999999),
            JsonFields.Number(framingLock, "overlap", 0, 0.9),
            WholeNumber(framingLock, "columns"),
            WholeNumber(framingLock, "rows"),
            JsonFields.Number(framingLock, "panelWidthDeg", 0.01, 20),
            JsonFields.Number(framingLock, "panelHeightDeg", 0.01, 20));
    }

    private static int WholeNumber(JsonElement parent, string property)
    {
        var value = JsonFields.Number(parent, property, 1, 50);
        return value == Math.Floor(value) ? (int)value : throw new DataFileException($"{property} {value} must be a whole number");
    }

    public static string Serialize(Project project)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", SchemaVersion.Supported);
            writer.WriteString("name", project.Name);
            writer.WriteString("target", project.TargetId);
            writer.WriteString("state", Token(project.State));
            if (project.ModeOverride is { } mode)
                writer.WriteString("mode", Token(mode));
            writer.WriteString("framing", project.FramingMode == FramingMode.Mosaic ? "mosaic" : "single");
            if (project.LastActivity is { } updated)
                writer.WriteString("updatedOn", updated.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));

            writer.WriteStartArray("goals");
            foreach (var goal in project.Goals)
            {
                writer.WriteStartObject();
                writer.WriteString("filter", goal.Filter);
                writer.WriteNumber("hours", goal.Hours);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteStartArray("progress");
            foreach (var progress in project.Progress)
            {
                writer.WriteStartObject();
                writer.WriteString("filter", progress.Filter);
                writer.WriteNumber("hours", progress.Hours.Value);
                writer.WriteString("source", Token(progress.Hours.Source));
                writer.WriteEndObject();
            }

            writer.WriteEndArray();

            if (project.FramingLock is { } framingLock)
            {
                writer.WritePropertyName("framingLock");
                WriteLock(writer, framingLock);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    private static string LockJson(FramingLock framingLock)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
            WriteLock(writer, framingLock);

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteLock(Utf8JsonWriter writer, FramingLock framingLock)
    {
        writer.WriteStartObject();
        writer.WriteString("lockedOn", framingLock.LockedOn.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        writer.WriteNumber("centerRaHours", framingLock.CenterRaHours);
        writer.WriteNumber("centerDecDeg", framingLock.CenterDecDeg);
        writer.WriteNumber("positionAngleDeg", framingLock.PositionAngleDeg);
        writer.WriteNumber("overlap", framingLock.OverlapFraction);
        writer.WriteNumber("columns", framingLock.Columns);
        writer.WriteNumber("rows", framingLock.Rows);
        writer.WriteNumber("panelWidthDeg", framingLock.PanelWidthDeg);
        writer.WriteNumber("panelHeightDeg", framingLock.PanelHeightDeg);
        writer.WriteEndObject();
    }

    private static string Token<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();

    private static List<HourGoal> Goals(JsonElement root)
    {
        var goals = new List<HourGoal>();
        if (!JsonFields.Has(root, "goals"))
            return goals;

        foreach (var item in JsonFields.Array(root, "goals").EnumerateArray())
        {
            var filter = JsonFields.String(item, "filter");
            if (goals.Any(g => g.Filter == filter))
                throw new DataFileException($"goal for '{filter}' is listed more than once");
            goals.Add(new HourGoal(filter, JsonFields.Number(item, "hours", 0, 1000)));
        }

        return goals;
    }

    private static List<ProgressHours> Progress(JsonElement root, List<HourGoal> goals)
    {
        var progress = new List<ProgressHours>();
        if (!JsonFields.Has(root, "progress"))
            return progress;

        foreach (var item in JsonFields.Array(root, "progress").EnumerateArray())
        {
            var filter = JsonFields.String(item, "filter");
            if (goals.All(g => g.Filter != filter))
                throw new DataFileException($"progress for '{filter}' has no goal; add a goal for that filter");
            if (progress.Any(p => p.Filter == filter))
                throw new DataFileException($"progress for '{filter}' is listed more than once");

            var source = JsonFields.Choice(item, "source", SourceNames, Source.Manual);
            progress.Add(new ProgressHours(filter, new Sourced<double>(JsonFields.Number(item, "hours", 0, 10000), source)));
        }

        return progress;
    }

    private static string NameFrom(string targetId) =>
        NameCharacters().Replace(targetId.ToLowerInvariant(), "-").Trim('-');

    /// <summary>Lower-case letters, digits, '-' and '_' only, because the name becomes the file name.</summary>
    public static bool IsValidName(string name) => ValidName().IsMatch(name);

    private static void CheckName(string name)
    {
        if (!IsValidName(name))
            throw new DataFileException(
                $"name '{name}' is not allowed; use lower-case letters, digits, '-' and '_' (it becomes the file name)");
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]*$")]
    private static partial Regex ValidName();

    [GeneratedRegex("[^a-z0-9_-]+")]
    private static partial Regex NameCharacters();
}
