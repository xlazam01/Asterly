using Planner.Core;
using Planner.Engine;

namespace Planner.Core.Tests;

public sealed class PickGroupsTests : IDisposable
{
    private readonly TestData _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private async Task<PickScreen> PicksAsync()
    {
        var request = new PlanRequest(_fixture.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue());
        return PickScreen.From(await new PlanService().RunAsync(request));
    }

    private void Project(string name, string target, string state)
    {
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "projects"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "projects", name + ".json"),
            $$"""{ "schemaVersion": 1, "name": "{{name}}", "target": "{{target}}", "state": "{{state}}", "goals": [ { "filter": "L-Pro", "hours": 10 } ] }""");
    }

    [Fact]
    [Trait("Requirement", "PICK-007")]
    public async Task Without_projects_the_list_is_one_group_in_score_order_with_no_headers()
    {
        var rows = (await PicksAsync()).Rows;

        Assert.Equal(new[] { "NGC0224", "NGC3031" }, rows.Select(r => r.Id));
        Assert.All(rows, r => Assert.Null(r.GroupHeader));
        Assert.All(rows, r => Assert.Null(r.ProjectState));
    }

    [Fact]
    [Trait("Requirement", "PICK-007")]
    public async Task A_planned_project_is_listed_with_the_projects_after_the_active_ones_and_keeps_its_score_rank()
    {
        // #396: a Planned project is in the Projects group (Active first, then Planned) above Other targets, so it does not vanish
        // among them after Start project. #249 stands for Today and the rank: only an Active project with hours to do is lifted there.
        Project("m81", "NGC3031", "planned");

        var screen = await PicksAsync();

        Assert.Equal(new[] { "NGC3031", "NGC0224" }, screen.Rows.Select(r => r.Id));
        Assert.Equal(new[] { "Projects", "Other targets" }, screen.Rows.Select(r => r.GroupHeader));
        Assert.Equal(new[] { "planned", null }, screen.Rows.Select(r => r.ProjectState));
        Assert.Equal(new[] { 2, 1 }, screen.Rows.Select(r => r.Rank));                    // the Score rank is unchanged
    }

    [Fact]
    [Trait("Requirement", "PICK-007")]
    public async Task Active_projects_come_before_planned_ones_in_the_projects_group()
    {
        Project("m31", "NGC0224", "planned");
        Project("m81", "NGC3031", "active");

        var rows = (await PicksAsync()).Rows;

        Assert.Equal(new[] { "NGC3031", "NGC0224" }, rows.Select(r => r.Id));
        Assert.Equal(new[] { "Projects", null }, rows.Select(r => r.GroupHeader));        // one group, one header
    }

    [Fact]
    [Trait("Requirement", "PICK-007")]
    public async Task An_active_project_without_goals_is_lifted_above_a_better_target_and_keeps_its_score_rank()
    {
        // No goals: no progress boost, so M81 stays second by Score but is lifted.
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "projects"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "projects", "m81.json"),
            """{ "schemaVersion": 1, "name": "m81", "target": "NGC3031", "state": "active" }""");

        var screen = await PicksAsync();

        Assert.Equal(new[] { "NGC3031", "NGC0224" }, screen.Rows.Select(r => r.Id));
        Assert.Equal(new[] { "Projects", "Other targets" }, screen.Rows.Select(r => r.GroupHeader));
        Assert.Equal(new[] { 2, 1 }, screen.Rows.Select(r => r.Rank));                    // the Score rank, not the place in the list
        Assert.Equal(new[] { 1, 2 }, screen.Rows.Select(r => r.Place));
        Assert.StartsWith("Projects first (Active with hours to do, then Planned), then the other targets, each by Score", screen.Heading);
    }

    [Theory]
    [InlineData("paused")]
    [InlineData("complete")]
    [InlineData("idea")]
    [Trait("Requirement", "PICK-007")]
    public async Task A_paused_complete_or_idea_project_is_not_lifted_and_sits_among_the_other_targets(string state)
    {
        Project("m31", "NGC0224", state);
        Project("m81", "NGC3031", "active");

        var rows = (await PicksAsync()).Rows;

        Assert.Equal(new[] { "NGC3031", "NGC0224" }, rows.Select(r => r.Id));
        Assert.Equal(new[] { "Projects", "Other targets" }, rows.Select(r => r.GroupHeader));
        Assert.Equal(new[] { "active", state }, rows.Select(r => r.ProjectState));
    }

    [Fact]
    [Trait("Requirement", "PICK-007")]
    public async Task An_active_project_with_every_goal_reached_is_not_lifted()
    {
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "projects"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "projects", "m81.json"), """
            { "schemaVersion": 1, "name": "m81", "target": "NGC3031", "state": "active",
              "goals": [ { "filter": "L-Pro", "hours": 2 } ], "progress": [ { "filter": "L-Pro", "hours": 2 } ] }
            """);

        var rows = (await PicksAsync()).Rows;

        Assert.Equal(new[] { "NGC0224", "NGC3031" }, rows.Select(r => r.Id));
        Assert.All(rows, r => Assert.Null(r.GroupHeader));
        Assert.Equal("active", rows[1].ProjectState);
    }

    [Fact]
    [Trait("Requirement", "PICK-007")]
    public async Task A_project_past_the_list_length_is_still_listed()
    {
        Project("m81", "NGC3031", "paused");

        var request = new PlanRequest(_fixture.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue());
        var rows = PickScreen.From(await new PlanService().RunAsync(request), top: 1).Rows;

        Assert.Equal(new[] { "NGC0224", "NGC3031" }, rows.Select(r => r.Id));
    }

    [Fact]
    [Trait("Requirement", "PICK-007")]
    public async Task An_archived_project_does_not_make_its_target_a_project_in_the_list()
    {
        Project("m81", "NGC3031", "archived");

        var rows = (await PicksAsync()).Rows;

        Assert.Equal(new[] { "NGC0224", "NGC3031" }, rows.Select(r => r.Id));
        Assert.All(rows, r => Assert.Null(r.GroupHeader));
        Assert.All(rows, r => Assert.Null(r.ProjectState));
    }

    [Fact]
    [Trait("Requirement", "PICK-007")]
    public async Task A_row_with_a_project_carries_its_goals_as_text_and_whether_every_goal_is_reached()
    {
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "projects"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "projects", "m81.json"), """
            { "schemaVersion": 1, "name": "m81", "target": "NGC3031", "state": "active",
              "goals": [ { "filter": "L-Pro", "hours": 10 }, { "filter": "Ha", "hours": 2.5 } ],
              "progress": [ { "filter": "L-Pro", "hours": 10 }, { "filter": "Ha", "hours": 2.5 } ] }
            """);
        File.WriteAllText(Path.Combine(_fixture.Folder, "projects", "m31.json"), """
            { "schemaVersion": 1, "name": "m31", "target": "NGC0224", "state": "active", "goals": [ { "filter": "L-Pro", "hours": 8 } ] }
            """);

        var rows = (await PicksAsync()).Rows;

        var m81 = rows.Single(r => r.Id == "NGC3031");
        Assert.Equal(("m81", "L-Pro=10,Ha=2.5", true), (m81.ProjectName, m81.ProjectGoals, m81.ProjectCompleteSuggested));
        var m31 = rows.Single(r => r.Id == "NGC0224");
        Assert.Equal(("L-Pro=8", false), (m31.ProjectGoals, m31.ProjectCompleteSuggested));
    }

    [Fact]
    [Trait("Requirement", "PICK-007")]
    public async Task A_project_without_goals_has_empty_goal_text_and_no_complete_hint()
    {
        Project("m81", "NGC3031", "planned");
        File.WriteAllText(Path.Combine(_fixture.Folder, "projects", "m81.json"), """
            { "schemaVersion": 1, "name": "m81", "target": "NGC3031", "state": "active" }
            """);

        var row = (await PicksAsync()).Rows.Single(r => r.Id == "NGC3031");

        Assert.Equal(("m81", "", false), (row.ProjectName, row.ProjectGoals, row.ProjectCompleteSuggested));
    }
    [Fact]
    [Trait("Requirement", "SCORE-007")]
    public async Task A_favourite_from_the_data_folder_raises_the_score_of_that_target_and_is_marked_on_its_row()
    {
        var before = (await PicksAsync()).Rows.Single(r => r.Id == "NGC3031");
        Planner.Data.FavouritesFile.Set(_fixture.Folder, "NGC3031", true);

        var after = (await PicksAsync()).Rows.Single(r => r.Id == "NGC3031");

        Assert.Equal(double.Parse(before.Score, System.Globalization.CultureInfo.InvariantCulture) + 6.0, double.Parse(after.Score, System.Globalization.CultureInfo.InvariantCulture), 1);
        Assert.False(before.IsFavourite);
        Assert.True(after.IsFavourite);
    }}
