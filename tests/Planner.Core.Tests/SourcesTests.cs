using Planner.Data;
using Planner.Engine;

namespace Planner.Core.Tests;

public sealed class SourcesTests : IDisposable
{
    private readonly TestData _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private const string SiteWithDarkness = """
        { "schemaVersion": 1, "name": "home", "latitude": 50.0755, "longitude": 14.4378,
          "elevationM": 250, "timeZone": "Europe/Prague",
          "skyDarkness": { "kind": "modelledSqm", "value": 20.1, "source": "files" } }
        """;

    private const string AndromedaProject = """
        { "schemaVersion": 1, "name": "andromeda", "target": "NGC0224", "state": "active",
          "goals": [ { "filter": "L-Pro", "hours": 10 } ],
          "progress": [ { "filter": "L-Pro", "hours": 4, "source": "manual" } ] }
        """;

    private async Task<PlanResult> PlanAsync(string? rig = "main")
    {
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "projects"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "projects", "andromeda.json"), AndromedaProject);
        var request = new PlanRequest(
            _fixture.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), rig, _fixture.WriteCatalogue());
        return await new PlanService().RunAsync(request);
    }

    // ---- the plan uses the manual values and keeps the file's ------------------------------------------------------

    [Fact]
    [Trait("Requirement", "DATA-003")]
    public async Task The_plan_uses_a_manual_sky_darkness_and_keeps_what_the_file_says()
    {
        File.WriteAllText(Path.Combine(_fixture.Folder, "sites", "home.json"), SiteWithDarkness);
        OverrideFile.SetSkyDarkness(_fixture.Folder, "home", SkyDarknessKind.ManualBortle, 6);

        var result = await PlanAsync();

        Assert.Equal(Source.Manual, result.Site.SkyDarkness!.Source);
        Assert.Equal(6, result.Site.SkyDarkness.Value.Value);
        Assert.Equal(Source.Files, result.SiteAsFiled.SkyDarkness!.Source);
        Assert.Equal(20.1, result.SiteAsFiled.SkyDarkness.Value.Value);
    }

    [Fact]
    [Trait("Requirement", "DATA-003")]
    public async Task A_manual_progress_changes_the_score_boost_and_reset_changes_it_back()
    {
        string Line(PlanResult r) => PickScreen.From(r).Rows.Single(x => x.Id == "NGC0224").Detail.Single(l => l.StartsWith("Project: "));

        var before = Line(await PlanAsync());
        Assert.Equal("Project: active, 60% of the hours still needed, +0.6 to the score", before);  // 10 x 0.6 points, 0.6 of 10

        OverrideFile.SetProgress(_fixture.Folder, "andromeda", "L-Pro", 10);
        Assert.Equal("Project: active, all goal hours done", Line(await PlanAsync()));

        OverrideFile.ResetProgress(_fixture.Folder, "andromeda", "L-Pro");
        Assert.Equal(before, Line(await PlanAsync()));
    }

    // ---- what the screens say ---------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "UI-005")]
    public async Task Conditions_shows_the_sky_darkness_with_its_source()
    {
        File.WriteAllText(Path.Combine(_fixture.Folder, "sites", "home.json"), SiteWithDarkness);
        string Value(ConditionsScreen s) => s.Lines.Single(l => l.Label == "Sky darkness").Value;

        var fromFile = ConditionsScreen.From(await PlanAsync());
        Assert.Equal("modelled SQM 20.1 (files)", Value(fromFile));
        Assert.False(fromFile.SkyDarknessIsManual);

        OverrideFile.SetSkyDarkness(_fixture.Folder, "home", SkyDarknessKind.ManualBortle, 6);
        var manual = ConditionsScreen.From(await PlanAsync());
        Assert.Equal("Bortle 6 (manual); the file says modelled SQM 20.1", Value(manual));
        Assert.True(manual.SkyDarknessIsManual);
    }

    [Fact]
    [Trait("Requirement", "UI-005")]
    public async Task Conditions_says_when_no_sky_darkness_is_set_and_when_only_a_manual_one_is()
    {
        string Value(ConditionsScreen s) => s.Lines.Single(l => l.Label == "Sky darkness").Value;

        Assert.Equal("not set", Value(ConditionsScreen.From(await PlanAsync())));

        OverrideFile.SetSkyDarkness(_fixture.Folder, "home", SkyDarknessKind.MeasuredSqm, 21.4);
        Assert.Equal("measured SQM 21.4 (manual); the file has none", Value(ConditionsScreen.From(await PlanAsync())));
    }

    [Fact]
    [Trait("Requirement", "UI-005")]
    public async Task The_pick_shows_progress_per_filter_with_its_source_and_what_the_file_says()
    {
        var row = PickScreen.From(await PlanAsync()).Rows.Single(r => r.Id == "NGC0224");

        Assert.Contains("Progress L-Pro: 4 h of 10 h (manual)", row.Detail);
        var edit = row.Project!;
        Assert.Equal("andromeda", edit.Name);
        var line = Assert.Single(edit.Rows);
        Assert.Equal(("L-Pro", 10.0, 4.0, false), (line.Filter, line.GoalHours, line.Hours, line.IsOverridden));

        OverrideFile.SetProgress(_fixture.Folder, "andromeda", "L-Pro", 7.5);
        var overridden = PickScreen.From(await PlanAsync()).Rows.Single(r => r.Id == "NGC0224");

        Assert.Contains("Progress L-Pro: 7.5 h of 10 h (manual); the file says 4 h", overridden.Detail);
        Assert.True(overridden.Project!.Rows[0].IsOverridden);
    }

    [Fact]
    [Trait("Requirement", "UI-005")]
    public async Task A_pick_without_a_project_has_nothing_to_edit()
    {
        var row = PickScreen.From(await PlanAsync()).Rows.Single(r => r.Id == "NGC3031");

        Assert.Null(row.Project);
        Assert.DoesNotContain(row.Detail, l => l.StartsWith("Progress"));
    }

    [Fact]
    [Trait("Requirement", "UI-005")]
    public async Task Pro_lists_where_each_computed_value_comes_from()
    {
        var row = PickScreen.From(await PlanAsync()).Rows[0];

        Assert.Equal(
            "Sources: Score computed, Usable windows computed, field of view computed from the Rig (files), target size files (OpenNGC catalogue)",
            row.ProDetail.Single(l => l.StartsWith("Sources: ")));
    }

    [Theory]
    [Trait("Requirement", "UI-005")]
    [InlineData(Source.Computed, "(computed)")]
    [InlineData(Source.Files, "(files)")]
    [InlineData(Source.Station, "(station)")]
    [InlineData(Source.Manual, "(manual)")]
    public void Every_source_has_a_plain_word_tag(Source source, string tag)
    {
        Assert.Equal(tag, SourceText.Tag(source));
    }
}
