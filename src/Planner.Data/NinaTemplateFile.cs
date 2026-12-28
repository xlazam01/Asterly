using System.Text.Json;
using Planner.Engine;

namespace Planner.Data;

/// <summary>
/// Looks at the owner's NINA Advanced Sequencer template: where it is expected, and whether it can be read at all.
/// Whether it holds a sequence the export can fill in is the export's own check.
/// </summary>
public static class NinaTemplateFile
{
    public static string DefaultPath(string dataFolder) => Path.Combine(dataFolder, "nina", "template.json");

    /// <summary>The Asterly version of the template (docs/nina-template.md), used in preference to the default when it is there.</summary>
    public static string AsterlyPath(string dataFolder) => Path.Combine(dataFolder, "nina", "template.asterly.json");

    /// <summary>The same file under its name before the rename (docs/adr/0014), read when there is no template.asterly.json.</summary>
    public static string LegacyPath(string dataFolder) => Path.Combine(dataFolder, "nina", "template.jasno.json");

    /// <summary>Asterly's own simple template, beside the exe: any Rig can export with it (docs/nina-template.md).</summary>
    public static string SimplePath(string? appFolder = null) => Path.Combine(appFolder ?? AppContext.BaseDirectory, "nina", "simple.template.json");

    /// <summary>Whether this path is Asterly's own simple template rather than one of the owner's.</summary>
    public static bool IsSimple(string path) => string.Equals(Path.GetFullPath(path), Path.GetFullPath(SimplePath()), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The template at an explicit path, else the Asterly version in the data folder, else the default place there, else Asterly's simple one.
    /// </summary>
    public static (TemplateState State, string Path) Inspect(string dataFolder, string? explicitPath, string? appFolder = null)
    {
        var path = explicitPath
            ?? (File.Exists(AsterlyPath(dataFolder)) ? AsterlyPath(dataFolder)
                : File.Exists(LegacyPath(dataFolder)) ? LegacyPath(dataFolder)
                : File.Exists(DefaultPath(dataFolder)) || !File.Exists(SimplePath(appFolder)) ? DefaultPath(dataFolder)
                : SimplePath(appFolder));
        // The simple template chosen by hand is kept with its full path; an Asterly moved or unpacked elsewhere uses its own copy (#486).
        if (explicitPath is not null && !File.Exists(path) && Path.GetFileName(path) == Path.GetFileName(SimplePath(appFolder)) && File.Exists(SimplePath(appFolder)))
            path = SimplePath(appFolder);
        if (!File.Exists(path))
            return (explicitPath is null ? TemplateState.NotProvided : TemplateState.NotFound, path);

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            return (document.RootElement.ValueKind == JsonValueKind.Object ? TemplateState.Valid : TemplateState.Invalid, path);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return (TemplateState.Invalid, path);
        }
    }
}
