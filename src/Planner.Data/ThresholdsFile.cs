using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Planner.Engine;

namespace Planner.Data;

/// <summary>
/// The owner's changes to the engine's thresholds, in <c>thresholds.json</c> in the data folder (a flat object: key and number).
/// A key that is not there keeps the built-in value, so the file holds only what was changed and a changed default in a later
/// version still reaches everything the owner left alone. The command line and the app read the same file.
/// </summary>
public static class ThresholdsFile
{
    public const string FileName = "thresholds.json";

    public static string PathIn(string dataFolder) => Path.Combine(dataFolder, FileName);

    /// <summary>The thresholds in force: the defaults with the file's values put over them. A value out of range is an error naming the key.</summary>
    public static Thresholds Load(string dataFolder)
    {
        var path = PathIn(dataFolder);
        if (!File.Exists(path))
            return Thresholds.Default;

        try
        {
            using var document = JsonFields.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new DataFileException("must be a JSON object");

            var thresholds = Thresholds.Default;
            foreach (var spec in ThresholdCatalogue.All)
            {
                if (!root.TryGetProperty(spec.Key, out var value))
                    continue;

                if (value.ValueKind != JsonValueKind.Number || value.GetDouble() < spec.Min || value.GetDouble() > spec.Max)
                    throw new DataFileException(
                        $"{spec.Key} must be a number from {spec.Min.ToString(CultureInfo.InvariantCulture)} to {spec.Max.ToString(CultureInfo.InvariantCulture)}");

                thresholds = spec.With(thresholds, value.GetDouble());
            }

            if (thresholds.Problems() is { Count: > 0 } problems)
                throw new DataFileException(string.Join(" ", problems));

            return thresholds;
        }
        catch (DataFileException ex)
        {
            throw new DataFileException($"{FileName}: {ex.Message}");
        }
        catch (IOException ex)
        {
            throw new DataFileException($"{FileName}: {ex.Message}");
        }
    }

    /// <summary>Writes only the values that differ from the defaults (other keys already in the file are kept); removes the file when nothing differs.</summary>
    public static void Save(string dataFolder, Thresholds thresholds)
    {
        var path = PathIn(dataFolder);
        JsonObject root;
        try
        {
            root = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? new JsonObject() : new JsonObject();
        }
        catch (JsonException)
        {
            root = new JsonObject();
        }

        foreach (var spec in ThresholdCatalogue.All)
        {
            var value = spec.Get(thresholds);
            if (value == spec.DefaultValue)
                root.Remove(spec.Key);
            else
                root[spec.Key] = value;
        }

        SchemaVersion.KeepNewer(path);
        if (root.Count == 0)
        {
            if (File.Exists(path))
                File.Delete(path);
            DataWrites.Report(path);
            return;
        }

        Directory.CreateDirectory(dataFolder);
        var temp = path + ".tmp";
        File.WriteAllText(temp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, overwrite: true);
        DataWrites.Report(path);
    }
}
