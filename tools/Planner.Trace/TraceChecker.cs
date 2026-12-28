namespace Planner.Trace;

public enum RequirementStatus { Planned, Active }

public sealed record Requirement(string Id, RequirementStatus Status);

public static class TraceChecker
{
    public static IReadOnlyList<string> Check(IEnumerable<Requirement> requirementSequence, IEnumerable<string> testedIds)
    {
        var requirements = requirementSequence.ToList();
        var tested = new HashSet<string>(testedIds);
        var known = new HashSet<string>(requirements.Select(r => r.Id));
        var problems = new List<string>();

        foreach (var id in tested.Where(id => !known.Contains(id)).OrderBy(id => id))
            problems.Add($"{id}: test is tagged with a requirement that is not listed");

        foreach (var requirement in requirements)
        {
            if (requirement.Status == RequirementStatus.Active && !tested.Contains(requirement.Id))
                problems.Add($"{requirement.Id}: active requirement has no tagged test");
        }

        return problems;
    }
}
