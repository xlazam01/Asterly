using Planner.Engine;

namespace Planner.Data;

/// <summary>
/// The owner's per-object corrections to the recommended mode, one row per object: <c>id,mode,note</c>.
/// Object types such as Neb and Cl+N lump emission and reflection nebulae together, so a few need correcting.
/// </summary>
public static class ModeOverrides
{
    private const string Header = "id,mode,note";

    public static IReadOnlyDictionary<string, ImagingMode> Parse(IEnumerable<string> lines)
    {
        var all = lines.ToList();
        if (all.Count == 0 || !all[0].Trim().StartsWith(Header, StringComparison.OrdinalIgnoreCase))
            throw new DataFileException($"first line must be the header '{Header}'");

        var overrides = new Dictionary<string, ImagingMode>(StringComparer.Ordinal);
        foreach (var line in all.Skip(1).Where(l => !string.IsNullOrWhiteSpace(l)))
        {
            var parts = line.Split(',');
            var id = parts[0].Trim();
            if (id.Length == 0)
                throw new DataFileException($"a row has no id: '{line}'");

            var mode = parts.Length > 1 ? parts[1].Trim().ToLowerInvariant() : "";
            var parsed = mode switch
            {
                "narrowband" => ImagingMode.Narrowband,
                "broadband" => ImagingMode.Broadband,
                _ => throw new DataFileException($"{id}: mode '{mode}' is not known (use narrowband or broadband)"),
            };
            if (!overrides.TryAdd(id, parsed))
                throw new DataFileException($"{id}: listed more than once");
        }

        return overrides;
    }
}
