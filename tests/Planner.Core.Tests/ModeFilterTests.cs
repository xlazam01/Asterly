using Planner.Core;

namespace Planner.Core.Tests;

public sealed class ModeFilterTests : IDisposable
{
    private readonly TestData _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private async Task<PickScreen> PicksAsync(ModeFilter filter, string? current = null)
    {
        var request = new PlanRequest(_fixture.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue());
        return PickScreen.From(await new PlanService().RunAsync(request), filter: filter, current: current);
    }

    private void Project(string name, string target, string mode, string state = "planned")
    {
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "projects"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "projects", name + ".json"),
            $$"""{ "schemaVersion": 1, "name": "{{name}}", "target": "{{target}}", "state": "{{state}}", "mode": "{{mode}}" }""");
    }

    [Fact]
    [Trait("Requirement", "PICK-010")]
    public async Task Narrowband_and_broadband_include_the_targets_imaged_in_both_modes()
    {
        Project("m31", "NGC0224", "both");            // M31 becomes NB+BB
        Project("m81", "NGC3031", "narrowband");      // M81 becomes NB

        Assert.Equal(new[] { "NGC0224", "NGC3031" }, (await PicksAsync(ModeFilter.All)).Rows.Select(r => r.Id).OrderBy(x => x));
        // #255: an NB+BB target is imaged in narrowband and in broadband, so it shows under each.
        Assert.Equal(new[] { "NGC0224", "NGC3031" }, (await PicksAsync(ModeFilter.Narrowband)).Rows.Select(r => r.Id).OrderBy(x => x));
        Assert.Equal(new[] { "NGC0224" }, (await PicksAsync(ModeFilter.Broadband)).Rows.Select(r => r.Id));
        Assert.Equal(new[] { "NGC0224" }, (await PicksAsync(ModeFilter.Both)).Rows.Select(r => r.Id));
    }

    [Fact]
    [Trait("Requirement", "PICK-010")]
    public async Task A_current_target_the_filter_hides_is_pinned_at_the_top_and_the_rest_are_numbered_from_one()
    {
        Project("m81", "NGC3031", "narrowband");      // M81 NB, M31 BB

        var screen = await PicksAsync(ModeFilter.Broadband, current: "NGC3031");

        Assert.Equal(new[] { "NGC3031", "NGC0224" }, screen.Rows.Select(r => r.Id));
        Assert.Equal(new[] { true, false }, screen.Rows.Select(r => r.IsPinned));
        Assert.Equal("Current target, hidden by the filter", screen.Rows[0].GroupHeader);
        Assert.Equal("", screen.Rows[0].PlaceText);
        Assert.Equal("1", screen.Rows[1].PlaceText);
        Assert.Equal("NGC3031", screen.PinnedId);
    }

    [Fact]
    [Trait("Requirement", "PICK-010")]
    public async Task A_current_target_the_filter_shows_or_the_All_filter_is_not_pinned()
    {
        Project("m81", "NGC3031", "narrowband");

        Assert.All((await PicksAsync(ModeFilter.Narrowband, current: "NGC3031")).Rows, r => Assert.False(r.IsPinned));
        Assert.All((await PicksAsync(ModeFilter.All, current: "NGC3031")).Rows, r => Assert.False(r.IsPinned));
        Assert.Null((await PicksAsync(ModeFilter.All, current: "NGC3031")).PinnedId);
    }

    [Fact]
    [Trait("Requirement", "PICK-010")]
    public async Task A_pinned_row_alone_still_says_the_filter_left_nothing()
    {
        var screen = await PicksAsync(ModeFilter.Narrowband, current: "NGC0224");     // both test targets are broadband

        Assert.Equal(new[] { "NGC0224" }, screen.Rows.Select(r => r.Id));
        Assert.Equal("No narrowband targets on this night.", screen.Empty);
    }

    [Fact]
    [Trait("Requirement", "PICK-010")]
    public async Task Without_projects_the_test_targets_are_broadband()
    {
        Assert.Equal(2, (await PicksAsync(ModeFilter.Broadband)).Rows.Count);
        var narrow = await PicksAsync(ModeFilter.Narrowband);
        Assert.Empty(narrow.Rows);
        Assert.Equal("No narrowband targets on this night.", narrow.Empty);
        Assert.Equal("No targets using both modes on this night.", (await PicksAsync(ModeFilter.Both)).Empty);
    }

    [Fact]
    [Trait("Requirement", "PICK-010")]
    public async Task The_rank_is_the_place_in_the_full_list_so_the_hidden_rows_are_still_accounted_for()
    {
        var all = (await PicksAsync(ModeFilter.All)).Rows;
        Project("m81", "NGC3031", "narrowband");
        var filtered = (await PicksAsync(ModeFilter.Narrowband)).Rows;

        var m81 = Assert.Single(filtered);
        Assert.Equal(all.Single(r => r.Id == "NGC3031").Rank, m81.Rank);          // M81 was second by Score and still is
        Assert.Equal(2, m81.Rank);
    }

    [Fact]
    [Trait("Requirement", "PICK-010")]
    public async Task A_header_goes_with_the_first_visible_row_of_its_group()
    {
        _fixture.AddNarrowbandFilter();
        Project("m81", "NGC3031", "narrowband", "active");    // M81 is an active project (NB), M31 is not (BB)

        var broadband = await PicksAsync(ModeFilter.Broadband);
        Assert.Equal(new[] { "NGC0224" }, broadband.Rows.Select(r => r.Id));
        Assert.Null(broadband.Rows[0].GroupHeader);                               // no project is visible, so there is no "Projects" group

        var narrowband = await PicksAsync(ModeFilter.Narrowband);
        Assert.Equal("Projects", narrowband.Rows.Single().GroupHeader);
    }

    [Theory]
    [InlineData("nb", ModeFilter.Narrowband)]
    [InlineData("BB", ModeFilter.Broadband)]
    [InlineData("both", ModeFilter.Both)]
    [InlineData("all", ModeFilter.All)]
    [Trait("Requirement", "PICK-010")]
    public void The_command_line_words_are_read_in_either_case(string text, ModeFilter expected)
    {
        Assert.True(ModeFilters.TryParse(text, out var filter));
        Assert.Equal(expected, filter);
    }

    [Fact]
    [Trait("Requirement", "PICK-010")]
    public void An_unknown_word_is_not_a_filter()
    {
        Assert.False(ModeFilters.TryParse("everything", out _));
    }
}
