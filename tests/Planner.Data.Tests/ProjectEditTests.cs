using System.Text.Json.Nodes;
using Planner.Data;
using Planner.Engine;

namespace Planner.Data.Tests;

public sealed class ProjectEditTests : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "asterly-pedit-" + Guid.NewGuid().ToString("N"));

    public ProjectEditTests() => Directory.CreateDirectory(Path.Combine(_data, "projects"));

    public void Dispose()
    {
        if (Directory.Exists(_data))
            Directory.Delete(_data, recursive: true);
    }

    private string Write(string json)
    {
        var path = Path.Combine(_data, "projects", "andromeda.json");
        File.WriteAllText(path, json);
        return path;
    }

    private const string Owners = """
        { "schemaVersion": 1, "name": "andromeda", "target": "NGC0224", "state": "active", "notes": "keep me",
          "goals": [ { "filter": "L-Pro", "hours": 10 }, { "filter": "Ha", "hours": 5 } ],
          "progress": [ { "filter": "Ha", "hours": 2, "source": "manual" } ] }
        """;

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void An_edit_changes_only_the_named_fields_and_keeps_what_the_owner_added()
    {
        var path = Write(Owners);

        ProjectFile.Update(_data, "andromeda", new ProjectChange(State: ProjectState.Paused, Framing: FramingMode.Mosaic));

        var root = (JsonObject)JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal("keep me", (string?)root["notes"]);                                // the owner's own field survives
        Assert.Equal("paused", (string?)root["state"]);
        Assert.Equal("mosaic", (string?)root["framing"]);
        Assert.Equal(2, root["goals"]!.AsArray().Count);                                // goals and progress untouched
        Assert.Equal(2.0, (double)root["progress"]![0]!["hours"]!);
        Assert.False(File.Exists(path + ".tmp"));                                       // swapped in, nothing left beside it
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void The_mode_override_is_set_and_cleared()
    {
        var path = Write(Owners);

        ProjectFile.Update(_data, "andromeda", new ProjectChange(Mode: ImagingModeChoice.Both));
        Assert.Equal(ImagingModeChoice.Both, ProjectFile.Load(_data, "andromeda").ModeOverride);

        ProjectFile.Update(_data, "andromeda", new ProjectChange(ClearMode: true));
        Assert.Null(ProjectFile.Load(_data, "andromeda").ModeOverride);
        Assert.DoesNotContain("\"mode\"", File.ReadAllText(path));
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void New_goals_replace_the_list_but_a_goal_that_has_progress_cannot_be_dropped()
    {
        var path = Write(Owners);

        ProjectFile.Update(_data, "andromeda", new ProjectChange(Goals: new[] { new HourGoal("L-Pro", 20), new HourGoal("Ha", 8), new HourGoal("OIII", 4) }));
        Assert.Equal(new[] { ("L-Pro", 20.0), ("Ha", 8.0), ("OIII", 4.0) }, ProjectFile.Load(_data, "andromeda").Goals.Select(g => (g.Filter, g.Hours)));

        var before = File.ReadAllText(path);
        var ex = Assert.Throws<DataFileException>(() =>
            ProjectFile.Update(_data, "andromeda", new ProjectChange(Goals: new[] { new HourGoal("L-Pro", 20) })));
        Assert.Contains("progress for 'Ha'", ex.Message);                               // Ha has 2 h of progress: reset it first
        Assert.Equal(before, File.ReadAllText(path));                                   // refused: the file is as it was
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void An_invalid_change_is_refused_and_leaves_the_file_alone()
    {
        var path = Write(Owners);
        var before = File.ReadAllText(path);

        Assert.Throws<DataFileException>(() =>
            ProjectFile.Update(_data, "andromeda", new ProjectChange(Goals: new[] { new HourGoal("Ha", 3), new HourGoal("Ha", 4) })));
        Assert.Throws<DataFileException>(() =>
            ProjectFile.Update(_data, "andromeda", new ProjectChange(Goals: new[] { new HourGoal("Ha", 5000) })));

        Assert.Equal(before, File.ReadAllText(path));
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void An_edit_never_creates_a_file()
    {
        var ex = Assert.Throws<DataFileException>(() => ProjectFile.Update(_data, "missing", new ProjectChange(State: ProjectState.Active)));

        Assert.StartsWith("Project file not found", ex.Message);
        Assert.False(File.Exists(Path.Combine(_data, "projects", "missing.json")));
    }
}
