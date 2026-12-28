using Planner.Trace;

namespace Planner.Trace.Tests;

public class TraceCheckerTests
{
    [Fact]
    public void Active_requirement_without_a_tagged_test_is_reported()
    {
        var requirements = new[] { new Requirement("SCORE-003", RequirementStatus.Active) };

        var problems = TraceChecker.Check(requirements, testedIds: Array.Empty<string>());

        var problem = Assert.Single(problems);
        Assert.Contains("SCORE-003", problem);
    }

    [Fact]
    public void Tagged_test_for_an_unknown_requirement_is_reported()
    {
        var requirements = new[] { new Requirement("SCORE-003", RequirementStatus.Planned) };

        var problems = TraceChecker.Check(requirements, testedIds: new[] { "SCORE-999" });

        var problem = Assert.Single(problems);
        Assert.Contains("SCORE-999", problem);
    }

    [Fact]
    public void Requirement_list_is_read_from_csv_lines()
    {
        var lines = new[] { "id,status", "ENG-002,active", "", "SCORE-003,planned" };

        var requirements = RequirementList.Parse(lines);

        Assert.Equal(
            new[]
            {
                new Requirement("ENG-002", RequirementStatus.Active),
                new Requirement("SCORE-003", RequirementStatus.Planned),
            },
            requirements);
    }

    [Fact]
    public void Requirement_list_rejects_an_unknown_status()
    {
        var ex = Assert.Throws<FormatException>(() => RequirementList.Parse(new[] { "id,status", "ENG-002,done" }));

        Assert.Contains("ENG-002", ex.Message);
    }

    [Fact]
    public void Requirement_list_without_a_header_line_is_rejected()
    {
        var ex = Assert.Throws<FormatException>(() => RequirementList.Parse(new[] { "ENG-002,active" }));

        Assert.Contains("header", ex.Message);
    }

    [Theory]
    [InlineData("SCORE-03,planned", "SCORE-03")]
    [InlineData("score-003,planned", "score-003")]
    public void Requirement_list_rejects_a_malformed_id(string row, string id)
    {
        var ex = Assert.Throws<FormatException>(() => RequirementList.Parse(new[] { "id,status", row }));

        Assert.Contains(id, ex.Message);
    }

    [Fact]
    public void Requirement_list_rejects_a_duplicate_id()
    {
        var ex = Assert.Throws<FormatException>(
            () => RequirementList.Parse(new[] { "id,status", "ENG-002,planned", "ENG-002,active" }));

        Assert.Contains("ENG-002", ex.Message);
    }

    [Fact]
    public void Requirement_ids_are_found_in_test_source_traits()
    {
        // The fixture is assembled from pieces so this file never contains a literal trait,
        // which the trace scan would otherwise count as real coverage.
        var trait = "Trait" + "(";
        var source = string.Join("\n",
            "[Fact]",
            $"[{trait}\"Requirement\", \"{"AAA"}-001\")]",
            $"[{trait} \"Requirement\" , \"{"BBB"}-002\" )]",
            $"[{trait}\"Category\", \"{"CCC"}-003\")]");

        var ids = TestScanner.FindRequirementIds(source);

        Assert.Equal(new[] { "AAA-001", "BBB-002" }, ids);
    }

    [Fact]
    public void Covered_active_and_untested_planned_requirements_pass()
    {
        var requirements = new[]
        {
            new Requirement("ENG-002", RequirementStatus.Active),
            new Requirement("SCORE-003", RequirementStatus.Planned),
        };

        var problems = TraceChecker.Check(requirements, testedIds: new[] { "ENG-002" });

        Assert.Empty(problems);
    }
}
