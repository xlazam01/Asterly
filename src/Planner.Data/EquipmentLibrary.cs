using System.Text.Json.Nodes;

namespace Planner.Data;

/// <summary>The kinds of equipment part a Rig is built from (#322). Each part is a file in &lt;dataFolder&gt;/equipment/&lt;kind&gt;/.</summary>
/// <remarks>A smart telescope (#342, CAT-006) is one part that stands for the telescope, camera and filters at once.</remarks>
public enum PartKind { Scope, Camera, FilterSet, Mount, Rotator, Reducer, GuideScope, GuideCamera, Focuser, FlatPanel, PowerBox, SmartTelescope }

/// <summary>
/// The part files a Rig refers to, by file name; null for a section the Rig keeps inline. A Rig file names a part as
/// <c>{ "part": "file-name" }</c> in the place of the inline value, so one camera, telescope, filter set, mount or rotator is typed once.
/// </summary>
public sealed record RigParts(
    string? Scope = null, string? Camera = null, string? FilterSet = null, string? Mount = null, string? Rotator = null,
    string? Reducer = null, string? GuideScope = null, string? GuideCamera = null, string? Focuser = null, string? FlatPanel = null, string? PowerBox = null,
    string? SmartTelescope = null)
{
    public string? Of(PartKind kind) => kind switch
    {
        PartKind.Scope => Scope, PartKind.Camera => Camera, PartKind.FilterSet => FilterSet, PartKind.Mount => Mount, PartKind.Rotator => Rotator,
        PartKind.Reducer => Reducer, PartKind.GuideScope => GuideScope, PartKind.GuideCamera => GuideCamera, PartKind.Focuser => Focuser,
        PartKind.FlatPanel => FlatPanel, PartKind.SmartTelescope => SmartTelescope, _ => PowerBox,
    };
}

/// <summary>Reading and listing the equipment part files (#322). Writing a part happens through <see cref="RigFile.Write"/>.</summary>
public static class EquipmentLibrary
{
    public static string Subfolder(PartKind kind) => kind switch
    {
        PartKind.Scope => "scopes", PartKind.Camera => "cameras", PartKind.FilterSet => "filtersets", PartKind.Mount => "mounts", PartKind.Rotator => "rotators",
        PartKind.Reducer => "reducers", PartKind.GuideScope => "guidescopes", PartKind.GuideCamera => "guidecameras", PartKind.Focuser => "focusers",
        PartKind.FlatPanel => "flatpanels", PartKind.SmartTelescope => "smarttelescopes", _ => "powerboxes",
    };

    /// <summary>The Rig file's key that holds this kind of part.</summary>
    internal static string RigKey(PartKind kind) => kind switch
    {
        PartKind.Scope => "scope", PartKind.Camera => "camera", PartKind.FilterSet => "filters", PartKind.Mount => "mount", PartKind.Rotator => "rotator",
        PartKind.Reducer => "reducer", PartKind.GuideScope => "guideScope", PartKind.GuideCamera => "guideCamera", PartKind.Focuser => "focuser",
        PartKind.FlatPanel => "flatPanel", PartKind.SmartTelescope => "smartTelescope", _ => "powerBox",
    };

    public static string PathOf(string dataFolder, PartKind kind, string part) =>
        Path.Combine(dataFolder, "equipment", Subfolder(kind), part + ".json");

    public static IReadOnlyList<string> Names(string dataFolder, PartKind kind)
    {
        var folder = Path.Combine(dataFolder, "equipment", Subfolder(kind));
        return !Directory.Exists(folder)
            ? Array.Empty<string>()
            : Directory.EnumerateFiles(folder, "*.json").Select(p => Path.GetFileNameWithoutExtension(p)!).OrderBy(n => n, StringComparer.Ordinal).ToList();
    }

    /// <summary>Throws when the part's file was written by a newer Asterly, which this one never writes over (SYNC-013).</summary>
    public static void RefuseNewer(string dataFolder, PartKind kind, string part) => SchemaVersion.KeepNewer(PathOf(dataFolder, kind, part));

    /// <summary>The text of a part file, or null when there is none.</summary>
    public static string? ReadText(string dataFolder, PartKind kind, string part) =>
        RigFile.IsValidName(part) && File.Exists(PathOf(dataFolder, kind, part)) ? File.ReadAllText(PathOf(dataFolder, kind, part)) : null;

    /// <summary>A file name for a part shown under a name that may hold spaces: other characters become "-".</summary>
    public static string FileName(string displayName)
    {
        var name = new string(displayName.Trim().Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-').ToArray()).Trim('-');
        while (name.Contains("--"))
            name = name.Replace("--", "-");
        return name.Length > 64 ? name[..64] : name;
    }

    /// <summary>
    /// Deletes a part file. Refused, with the Rigs named, while any Rig still refers to it: such a Rig could not be read without it.
    /// Returns the path that was removed.
    /// </summary>
    public static string Delete(string dataFolder, PartKind kind, string part)
    {
        if (!RigFile.IsValidName(part) || !File.Exists(PathOf(dataFolder, kind, part)))
            throw new DataFileException($"There is no {Subfolder(kind)} part named {part}.");

        var users = UsedBy(dataFolder, kind, part);
        if (users.Count > 0)
            throw new DataFileException($"{part} is used by {string.Join(", ", users)}; choose another part or \"This Rig only\" there first.");

        var path = PathOf(dataFolder, kind, part);
        File.Delete(path);
        return path;
    }

    /// <summary>The Rigs that refer to the part, by name; a change to the part changes each of them.</summary>
    public static IReadOnlyList<string> UsedBy(string dataFolder, PartKind kind, string part)
    {
        var folder = Path.Combine(dataFolder, "rigs");
        if (!Directory.Exists(folder))
            return Array.Empty<string>();

        var users = new List<string>();
        foreach (var path in Directory.EnumerateFiles(folder, "*.json").OrderBy(p => p, StringComparer.Ordinal))
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(path)) is JsonObject root
                    && root[RigKey(kind)] is JsonObject section && section["part"]?.GetValue<string>() == part)
                    users.Add(Path.GetFileNameWithoutExtension(path));
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException or InvalidOperationException)
            {
                // a file that cannot be read has no say here; the Rig editor reports it when it is opened
            }
        }

        return users;
    }
}
