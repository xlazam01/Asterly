using System.Text.Json.Nodes;

namespace Planner.Data;

/// <summary>
/// Renaming a Rig (#330): the file name is the Rig's name, so the file is renamed, its own "name" is rewritten, and every reference in the
/// data folder is rewritten in the same step. <see cref="Plan"/> lists what would change without touching anything; <see cref="Apply"/> does
/// it, and puts everything back if a write fails. A reference that cannot be rewritten safely (a file that cannot be read, so a reference in
/// it cannot be ruled out) makes the plan refuse and say which. Only the rigs, projects and sites folders of the given data folder are read or written.
/// </summary>
public sealed class RigRename
{
    private readonly List<(string Path, string Text)> _edits = new();
    private string _oldPath = "", _newPath = "", _newText = "";

    private RigRename(string oldName, string newName)
    {
        Old = oldName;
        New = newName;
    }

    public string Old { get; }

    public string New { get; }

    /// <summary>What would change, one line each, to show before it applies.</summary>
    public IReadOnlyList<string> Changes { get; private set; } = Array.Empty<string>();

    /// <summary>Why the rename cannot be done, or null when it can.</summary>
    public string? Refusal { get; private set; }

    public bool CanApply => Refusal is null;

    /// <summary>The folders whose JSON files may hold a reference to a Rig by name.</summary>
    private static readonly string[] ReferenceFolders = { "projects", "sites" };

    public static RigRename Plan(string dataFolder, string oldName, string newName)
    {
        var plan = new RigRename(oldName, newName);
        var changes = new List<string>();
        plan.Changes = changes;
        if (!RigFile.IsValidRigName(oldName))
            return plan.Refuse($"'{oldName}' is not a Rig name.");
        if (!RigFile.IsValidRigName(newName))
            return plan.Refuse($"The name '{newName}' cannot be used: {RigFile.RigNameRule}, up to 64.");
        if (oldName == newName)
            return plan.Refuse("The new name is the same as the old one.");

        plan._oldPath = Path.Combine(dataFolder, "rigs", oldName + ".json");
        plan._newPath = Path.Combine(dataFolder, "rigs", newName + ".json");
        if (!File.Exists(plan._oldPath))
            return plan.Refuse($"The Rig file {plan._oldPath} was not found.");
        if (!string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase) && File.Exists(plan._newPath))
            return plan.Refuse($"There is already a Rig named {newName}.");

        try
        {
            if (JsonNode.Parse(File.ReadAllText(plan._oldPath)) is not JsonObject root)
                return plan.Refuse($"{plan._oldPath} is not a JSON object, so it cannot be rewritten.");
            root["name"] = newName;
            plan._newText = FileText.Json(root) + "\n";
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
        {
            return plan.Refuse($"{plan._oldPath} cannot be read ({ex.Message}).");
        }

        changes.Add($"Rename rigs/{oldName}.json to rigs/{newName}.json and set its name to {newName}");

        foreach (var folder in ReferenceFolders)
        {
            var directory = Path.Combine(dataFolder, folder);
            if (!Directory.Exists(directory))
                continue;

            foreach (var path in Directory.EnumerateFiles(directory, "*.json").OrderBy(p => p, StringComparer.Ordinal))
            {
                var label = $"{folder}/{Path.GetFileName(path)}";
                try
                {
                    var text = File.ReadAllText(path);
                    if (JsonNode.Parse(text) is not { } node)
                        continue;

                    var count = Rewrite(node, oldName, newName);
                    if (count == 0)
                        continue;

                    plan._edits.Add((path, FileText.Json(node) + "\n"));
                    changes.Add($"{label}: {count} reference{(count == 1 ? "" : "s")} to {oldName} become {newName}");
                }
                catch (Exception ex) when (ex is System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
                {
                    return plan.Refuse($"{label} cannot be read ({ex.Message}), so a reference to {oldName} in it cannot be ruled out. Fix or remove that file first.");
                }
            }
        }

        return plan;
    }

    /// <summary>A reference is a string value, under a key that has "rig" in it, that is exactly the old name.</summary>
    private static int Rewrite(JsonNode node, string oldName, string newName)
    {
        var count = 0;
        switch (node)
        {
            case JsonObject obj:
                foreach (var (key, value) in obj.ToList())
                {
                    if (key.Contains("rig", StringComparison.OrdinalIgnoreCase) && value is JsonValue v && v.TryGetValue<string>(out var text) && text == oldName)
                    {
                        obj[key] = newName;
                        count++;
                    }
                    else if (value is not null)
                    {
                        count += Rewrite(value, oldName, newName);
                    }
                }

                break;
            case JsonArray array:
                foreach (var item in array.ToList())
                    if (item is not null)
                        count += Rewrite(item, oldName, newName);
                break;
        }

        return count;
    }

    private RigRename Refuse(string reason)
    {
        Refusal = reason;
        return this;
    }

    /// <summary>Does the rename. Every write is checked; on a failure the files are put back as they were and the error is thrown.</summary>
    public void Apply()
    {
        if (Refusal is not null)
            throw new DataFileException(Refusal);

        var held = _oldPath + ".renaming";
        var originals = _edits.Select(e => (e.Path, Text: File.ReadAllText(e.Path))).ToList();
        var moved = false;
        var written = new List<string>();
        try
        {
            File.Move(_oldPath, held, overwrite: false);
            moved = true;
            FileText.Replace(_newPath, _newText);
            written.Add(_newPath);
            foreach (var (path, text) in _edits)
            {
                FileText.Replace(path, text);
                written.Add(path);
            }

            File.Delete(held);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            foreach (var (path, text) in originals.Where(o => written.Contains(o.Path)))
                File.WriteAllText(path, text);
            if (written.Contains(_newPath) && !string.Equals(_newPath, _oldPath, StringComparison.OrdinalIgnoreCase))
                File.Delete(_newPath);
            if (moved && File.Exists(held))
            {
                if (File.Exists(_oldPath))
                    File.Delete(_oldPath);
                File.Move(held, _oldPath);
            }

            throw new DataFileException($"The rename was not done and nothing was changed: {ex.Message}");
        }
    }
}
