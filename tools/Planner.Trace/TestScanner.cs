using System.Text.RegularExpressions;

namespace Planner.Trace;

public static partial class TestScanner
{
    public static IReadOnlyList<string> FindRequirementIds(string source) =>
        TraitPattern().Matches(source).Select(m => m.Groups[1].Value).Distinct().OrderBy(id => id).ToList();

    [GeneratedRegex("""Trait\(\s*"Requirement"\s*,\s*"([A-Z]+-\d{3})"\s*\)""")]
    private static partial Regex TraitPattern();
}
