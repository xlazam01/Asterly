using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Planner.Engine;

namespace Planner.Data;

/// <summary>
/// Manual values the owner sets in the app, kept apart from the owner's own files: &lt;dataFolder&gt;/overrides/sites/&lt;site&gt;.json
/// (sky darkness) and &lt;dataFolder&gt;/overrides/projects/&lt;project&gt;.json (progress hours per filter, and a frame placed by
/// hand). Site and Project files are
/// never touched, so a value in them is never overwritten; resetting an override only deletes it and the file's value shows
/// again (DATA-003). Fields in an override file that Asterly does not know are kept.
/// </summary>
public static partial class OverrideFile
{
    private const double SqmMax = 30.0;
    private const double BortleMin = 1.0, BortleMax = 9.0;
    private const double HoursMax = 10000.0;
    private const double OffsetMaxArcmin = 600.0;

    private static readonly Dictionary<string, SkyDarknessKind> Kinds = new()
    {
        ["measuredSqm"] = SkyDarknessKind.MeasuredSqm,
        ["modelledSqm"] = SkyDarknessKind.ModelledSqm,
        ["manualBortle"] = SkyDarknessKind.ManualBortle,
    };

    // ---- applying -------------------------------------------------------------------------------------------------

    /// <summary>The Site with its sky darkness replaced by the manual value, when there is one.</summary>
    public static Site ApplyToSite(string dataFolder, string siteFileName, Site site)
    {
        var path = SitePath(dataFolder, siteFileName);
        if (Read(path) is not { } root || root["skyDarkness"] is not JsonObject section)
            return site;

        return Guarded(path, () =>
        {
            var kind = KindFrom(section);
            var value = ValueFrom(section, kind);
            return site with { SkyDarkness = new Sourced<SkyDarkness>(new SkyDarkness(kind, value), Source.Manual) };
        });
    }

    /// <summary>The Project with the manual progress hours put over the file's, filter by filter. Filters without a goal are ignored.</summary>
    public static Project ApplyToProject(string dataFolder, Project project)
    {
        var path = ProjectPath(dataFolder, project.Name);
        if (Read(path) is not { } root)
            return project;

        return Guarded(path, () =>
        {
            var activity = ActivityFrom(root);
            var lastActivity = activity is { } a && (project.LastActivity is not { } known || a > known) ? a : project.LastActivity;
            var placement = root["framing"] is JsonObject framing ? PlacementFrom(framing) : project.Placement;
            if (root["progress"] is not JsonArray items)
                return project with { LastActivity = lastActivity, Placement = placement };

            var progress = project.Progress.ToList();
            foreach (var item in items.OfType<JsonObject>())
            {
                var filter = item["filter"]?.GetValue<string>() ?? throw new DataFileException("progress needs a filter");
                var hours = HoursFrom(item);
                if (project.Goals.All(g => g.Filter != filter))
                    continue;

                var manual = new ProgressHours(filter, new Sourced<double>(hours, Source.Manual));
                var index = progress.FindIndex(p => p.Filter == filter);
                if (index >= 0)
                    progress[index] = manual;
                else
                    progress.Add(manual);
            }

            return project with { Progress = progress, LastActivity = lastActivity, Placement = placement };
        });
    }

    private static DateOnly? ActivityFrom(JsonObject root) =>
        root["progressUpdatedOn"]?.GetValue<string>() is { } text
            ? DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                ? date
                : throw new DataFileException($"progressUpdatedOn '{text}' is not a date; use yyyy-MM-dd")
            : null;

    private static void StampActivity(JsonObject root, DateOnly? on)
    {
        if (on is { } date)
            root["progressUpdatedOn"] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    // ---- changing -------------------------------------------------------------------------------------------------

    public static void SetSkyDarkness(string dataFolder, string siteFileName, SkyDarknessKind kind, double value)
    {
        CheckSkyDarkness(kind, value);
        var path = SitePath(dataFolder, siteFileName);
        var root = Read(path) ?? new JsonObject();
        root["skyDarkness"] = new JsonObject
        {
            ["kind"] = Kinds.First(k => k.Value == kind).Key,
            ["value"] = value,
        };
        Write(path, root);
    }

    public static void ResetSkyDarkness(string dataFolder, string siteFileName)
    {
        var path = SitePath(dataFolder, siteFileName);
        if (Read(path) is not { } root)
            return;

        root.Remove("skyDarkness");
        WriteOrDelete(path, root);
    }

    public static void SetProgress(string dataFolder, string projectName, string filter, double hours, DateOnly? on = null)
    {
        if (string.IsNullOrWhiteSpace(filter))
            throw new DataFileException("progress needs a filter name");
        CheckHours(hours);

        var path = ProjectPath(dataFolder, projectName);
        var root = Read(path) ?? new JsonObject();
        var items = root["progress"] as JsonArray ?? new JsonArray();
        var existing = items.OfType<JsonObject>().FirstOrDefault(i => i["filter"]?.GetValue<string>() == filter);
        if (existing is null)
            items.Add(new JsonObject { ["filter"] = filter, ["hours"] = hours });
        else
            existing["hours"] = hours;

        root["progress"] = items;
        StampActivity(root, on);
        Write(path, root);
    }

    public static void ResetProgress(string dataFolder, string projectName, string filter, DateOnly? on = null)
    {
        var path = ProjectPath(dataFolder, projectName);
        if (Read(path) is not { } root || root["progress"] is not JsonArray items)
            return;

        foreach (var item in items.OfType<JsonObject>().Where(i => i["filter"]?.GetValue<string>() == filter).ToList())
            items.Remove(item);
        if (items.Count == 0)
            root.Remove("progress");

        StampActivity(root, on);
        WriteOrDelete(path, root);
    }

    /// <summary>
    /// Keeps a frame placed by hand (FRAME-007): the centre's offset from the target and NINA's camera angle. It replaces any
    /// placement stored before; the computed framing comes back with ResetFramePlacement.
    /// </summary>
    public static void SetFramePlacement(string dataFolder, string projectName, FramePlacement placement)
    {
        CheckPlacement(placement);
        var path = ProjectPath(dataFolder, projectName);
        var root = Read(path) ?? new JsonObject();
        root["framing"] = new JsonObject
        {
            ["offsetEastArcmin"] = placement.OffsetEastArcmin,
            ["offsetNorthArcmin"] = placement.OffsetNorthArcmin,
            ["cameraAngleDeg"] = FramePlacement.NormaliseAngle(placement.CameraAngleDeg),
        };
        Write(path, root);
    }

    public static void ResetFramePlacement(string dataFolder, string projectName)
    {
        var path = ProjectPath(dataFolder, projectName);
        if (Read(path) is not { } root)
            return;

        root.Remove("framing");
        WriteOrDelete(path, root);
    }

    // ---- reading and writing --------------------------------------------------------------------------------------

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

    private static T Guarded<T>(string path, Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is DataFileException or InvalidOperationException or FormatException)
        {
            throw new DataFileException($"{path}: {ex.Message}");
        }
    }

    private static void Write(string path, JsonObject root)
    {
        SchemaVersion.KeepNewer(path);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            root["schemaVersion"] = SchemaVersion.Supported;
            File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
            DataWrites.Report(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DataFileException($"{path}: {ex.Message}");
        }
    }

    /// <summary>An override file with nothing left in it but its schema version is removed.</summary>
    private static void WriteOrDelete(string path, JsonObject root)
    {
        if (root.All(p => p.Key == "schemaVersion"))
        {
            SchemaVersion.KeepNewer(path);
            try
            {
                File.Delete(path);
                DataWrites.Report(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new DataFileException($"{path}: {ex.Message}");
            }

            return;
        }

        Write(path, root);
    }

    private static SkyDarknessKind KindFrom(JsonObject section) =>
        section["kind"]?.GetValue<string>() is { } name && Kinds.TryGetValue(name, out var kind)
            ? kind
            : throw new DataFileException("sky darkness kind must be measuredSqm, modelledSqm or manualBortle");

    private static double ValueFrom(JsonObject section, SkyDarknessKind kind)
    {
        var value = section["value"]?.GetValue<double>() ?? throw new DataFileException("sky darkness needs a value");
        CheckSkyDarkness(kind, value);
        return value;
    }

    private static double HoursFrom(JsonObject item)
    {
        var hours = item["hours"]?.GetValue<double>() ?? throw new DataFileException("progress needs hours");
        CheckHours(hours);
        return hours;
    }

    private static void CheckSkyDarkness(SkyDarknessKind kind, double value)
    {
        var (min, max, what) = kind == SkyDarknessKind.ManualBortle
            ? (BortleMin, BortleMax, "Bortle class")
            : (0.0, SqmMax, "SQM reading");
        if (double.IsNaN(value) || value < min || value > max)
            throw new DataFileException(
                $"sky darkness: a {what} must be between {min.ToString("0", CultureInfo.InvariantCulture)} and {max.ToString("0", CultureInfo.InvariantCulture)}");
    }

    private static FramePlacement PlacementFrom(JsonObject framing)
    {
        double Number(string name) => framing[name]?.GetValue<double>() ?? throw new DataFileException($"framing needs {name}");
        var placement = new FramePlacement(Number("offsetEastArcmin"), Number("offsetNorthArcmin"), Number("cameraAngleDeg"));
        CheckPlacement(placement);
        return placement with { CameraAngleDeg = FramePlacement.NormaliseAngle(placement.CameraAngleDeg) };
    }

    private static void CheckPlacement(FramePlacement placement)
    {
        var limit = OffsetMaxArcmin.ToString("0", CultureInfo.InvariantCulture);
        if (!double.IsFinite(placement.OffsetEastArcmin) || Math.Abs(placement.OffsetEastArcmin) > OffsetMaxArcmin
            || !double.IsFinite(placement.OffsetNorthArcmin) || Math.Abs(placement.OffsetNorthArcmin) > OffsetMaxArcmin)
            throw new DataFileException($"frame placement: the centre must be within {limit} arcmin of the target east-west and north-south");
        if (!double.IsFinite(placement.CameraAngleDeg))
            throw new DataFileException("frame placement: the camera angle must be a number of degrees");
    }

    private static void CheckHours(double hours)
    {
        if (double.IsNaN(hours) || hours < 0 || hours > HoursMax)
            throw new DataFileException($"progress: hours must be between 0 and {HoursMax.ToString("0", CultureInfo.InvariantCulture)}");
    }

    private static string SitePath(string dataFolder, string name) => PathFor(dataFolder, "sites", name, "Site");

    private static string ProjectPath(string dataFolder, string name) => PathFor(dataFolder, "projects", name, "Project");

    private static string PathFor(string dataFolder, string kind, string name, string what)
    {
        if (!PlainName().IsMatch(name))
            throw new DataFileException($"{what} name '{name}' cannot be used for an override file; use letters, digits, '-' and '_'.");

        return Path.Combine(dataFolder, "overrides", kind, name + ".json");
    }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_-]*$")]
    private static partial Regex PlainName();
}
