using System.Text.Json;

namespace Planner.Data;

internal static class SchemaVersion
{
    public const int Supported = 1;

    public static void Check(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("schemaVersion", out var version))
            throw new DataFileException("schemaVersion is missing");
        if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number))
            throw new DataFileException("schemaVersion must be a whole number");

        if (number > Supported)
            throw new DataFileException(
                $"written by a newer Asterly (schemaVersion {number}, this one reads {Supported}); update this computer");
        if (number < 1)
            throw new DataFileException($"schemaVersion {number} is not valid");
    }

    /// <summary>
    /// Refuses to write over, or remove, a file that a newer Asterly wrote (docs/data-sync.md, SYNC-013): with sync, another machine may
    /// run a newer version, and this one must never rewrite its file in the older shape. A file that is missing, unreadable or
    /// without a version is not held back.
    /// </summary>
    public static void KeepNewer(string path)
    {
        int number;
        try
        {
            if (!File.Exists(path))
                return;
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("schemaVersion", out var version)
                || !version.TryGetInt32(out number))
                return;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return;
        }

        if (number > Supported)
            throw new DataFileException($"{path}: written by a newer Asterly, update this computer. The file was not changed.");
    }
}
