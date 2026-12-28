using System.Text.Json.Nodes;
using Planner.Data;
using Planner.Engine;

namespace Planner.Data.Tests;

public sealed class ProjectActivityTests : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "asterly-act-" + Guid.NewGuid().ToString("N"));

    public ProjectActivityTests() => Directory.CreateDirectory(Path.Combine(_data, "projects"));

    public void Dispose()
    {
        if (Directory.Exists(_data))
            Directory.Delete(_data, recursive: true);
    }

    private const string Minimal = """{ "schemaVersion": 1, "name": "andromeda", "target": "NGC0224", "state": "active", "goals": [ { "filter": "Ha", "hours": 5 } ] }""";

    private string Write(string json)
    {
        var path = Path.Combine(_data, "projects", "andromeda.json");
        File.WriteAllText(path, json);
        return path;
    }

    [Fact]
    [Trait("Requirement", "SCORE-007")]
    public void A_project_file_may_carry_the_date_of_its_last_activity()
    {
        var project = ProjectFile.Parse(Minimal.Replace("\"state\"", "\"updatedOn\": \"2026-10-20\", \"state\""));

        Assert.Equal(new DateOnly(2026, 10, 20), project.LastActivity);
        Assert.Null(ProjectFile.Parse(Minimal).LastActivity);
        Assert.Equal(new DateOnly(2026, 10, 20), ProjectFile.Parse(ProjectFile.Serialize(project)).LastActivity);
        Assert.DoesNotContain("updatedOn", ProjectFile.Serialize(ProjectFile.Parse(Minimal)));
    }

    [Fact]
    [Trait("Requirement", "SCORE-007")]
    public void A_date_that_is_not_a_date_is_an_error()
    {
        var ex = Assert.Throws<DataFileException>(() => ProjectFile.Parse(Minimal.Replace("\"state\"", "\"updatedOn\": \"yesterday\", \"state\"")));

        Assert.Contains("updatedOn 'yesterday' is not a date", ex.Message);
    }

    [Fact]
    [Trait("Requirement", "SCORE-007")]
    public void An_edit_can_stamp_the_date_and_keeps_everything_else()
    {
        var path = Write(Minimal.Replace("\"state\"", "\"notes\": \"keep\", \"state\""));

        ProjectFile.Update(_data, "andromeda", new ProjectChange(State: ProjectState.Paused, UpdatedOn: new DateOnly(2026, 10, 22)));

        var root = (JsonObject)JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal("2026-10-22", (string?)root["updatedOn"]);
        Assert.Equal("keep", (string?)root["notes"]);
        Assert.Equal(new DateOnly(2026, 10, 22), ProjectFile.Load(_data, "andromeda").LastActivity);
    }

    [Fact]
    [Trait("Requirement", "SCORE-007")]
    public void Setting_progress_records_the_date_in_the_overrides_and_the_later_date_wins()
    {
        Write(Minimal.Replace("\"state\"", "\"updatedOn\": \"2026-10-01\", \"state\""));

        OverrideFile.SetProgress(_data, "andromeda", "Ha", 2.0, new DateOnly(2026, 10, 20));

        var applied = OverrideFile.ApplyToProject(_data, ProjectFile.Load(_data, "andromeda"));
        Assert.Equal(new DateOnly(2026, 10, 20), applied.LastActivity);           // the progress was changed after the file was
        Assert.Equal(2.0, applied.Progress.Single().Hours.Value);

        Write(Minimal.Replace("\"state\"", "\"updatedOn\": \"2026-10-25\", \"state\""));
        Assert.Equal(new DateOnly(2026, 10, 25), OverrideFile.ApplyToProject(_data, ProjectFile.Load(_data, "andromeda")).LastActivity);
    }

    [Fact]
    [Trait("Requirement", "SCORE-007")]
    public void A_reset_of_progress_is_activity_too_and_without_a_date_nothing_is_recorded()
    {
        Write(Minimal);
        OverrideFile.SetProgress(_data, "andromeda", "Ha", 2.0);                        // no date given: none recorded
        Assert.Null(OverrideFile.ApplyToProject(_data, ProjectFile.Load(_data, "andromeda")).LastActivity);

        OverrideFile.ResetProgress(_data, "andromeda", "Ha", new DateOnly(2026, 10, 22));
        var applied = OverrideFile.ApplyToProject(_data, ProjectFile.Load(_data, "andromeda"));
        Assert.Equal(new DateOnly(2026, 10, 22), applied.LastActivity);
        Assert.Empty(applied.Progress);
    }
}
