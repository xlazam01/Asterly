using System.Text.RegularExpressions;

namespace Planner.Trace;

public static partial class RequirementList
{
    private const string Header = "id,status";

    public static IReadOnlyList<Requirement> Parse(IEnumerable<string> lines)
    {
        var all = lines.ToList();
        if (all.Count == 0 || all[0].Trim() != Header)
            throw new FormatException($"first line must be the header '{Header}'");

        var requirements = new List<Requirement>();
        var seen = new HashSet<string>();

        foreach (var line in all.Skip(1).Where(l => !string.IsNullOrWhiteSpace(l)))
        {
            var parts = line.Split(',');
            var id = parts[0].Trim();
            var status = parts.Length > 1 ? parts[1].Trim() : "";

            if (!IdPattern().IsMatch(id))
                throw new FormatException($"{id}: malformed requirement id (use PREFIX-000, upper case)");
            if (!seen.Add(id))
                throw new FormatException($"{id}: listed more than once");

            requirements.Add(new Requirement(id, status switch
            {
                "active" => RequirementStatus.Active,
                "planned" => RequirementStatus.Planned,
                _ => throw new FormatException($"{id}: unknown status '{status}' (use active or planned)"),
            }));
        }

        return requirements;
    }

    [GeneratedRegex(@"^[A-Z]+-\d{3}$")]
    private static partial Regex IdPattern();
}
