using Planner.Data;
using Planner.Engine;

namespace Planner.Data.Tests;

public class ProjectFileTests
{
    private const string Valid = """
        {
          "schemaVersion": 1,
          "name": "andromeda",
          "target": "NGC0224",
          "state": "active",
          "mode": "both",
          "framing": "mosaic",
          "goals": [ { "filter": "Dual-band", "hours": 10 }, { "filter": "L-Pro", "hours": 6.5 } ],
          "progress": [ { "filter": "Dual-band", "hours": 3.5, "source": "manual" }, { "filter": "L-Pro", "hours": 1 } ]
        }
        """;

    /// <summary>Records hold lists, so compare a project by its content.</summary>
    private static string Describe(Project p) =>
        string.Join("|", p.Name, p.TargetId, p.State, p.ModeOverride, p.FramingMode,
            string.Join(",", p.Goals.Select(g => $"{g.Filter}={g.Hours}")),
            string.Join(",", p.Progress.Select(x => $"{x.Filter}={x.Hours.Value}/{x.Hours.Source}")),
            p.FramingLock is null ? "no lock" : string.Join(",", p.FramingLock));

    private const string Locked = """
        {
          "schemaVersion": 1, "name": "andromeda", "target": "NGC0224", "state": "active", "framing": "mosaic",
          "framingLock": {
            "lockedOn": "2026-10-21", "centerRaHours": 0.712306, "centerDecDeg": 41.2689, "positionAngleDeg": 35,
            "overlap": 0.2, "columns": 3, "rows": 2, "panelWidthDeg": 1.496, "panelHeightDeg": 0.9995
          }
        }
        """;

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void The_framing_lock_is_stored_on_the_project()
    {
        var project = ProjectFile.Parse(Locked);

        var framingLock = project.FramingLock!;
        Assert.Equal(new DateOnly(2026, 10, 21), framingLock.LockedOn);
        Assert.Equal(0.712306, framingLock.CenterRaHours);
        Assert.Equal(41.2689, framingLock.CenterDecDeg);
        Assert.Equal(35.0, framingLock.PositionAngleDeg);
        Assert.Equal(0.2, framingLock.OverlapFraction);
        Assert.Equal((3, 2), (framingLock.Columns, framingLock.Rows));
        Assert.Equal(1.496, framingLock.PanelWidthDeg);
        Assert.Equal(0.9995, framingLock.PanelHeightDeg);
        Assert.Null(ProjectFile.Parse(Valid).FramingLock);
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void A_locked_project_survives_being_written_and_read_back()
    {
        var project = ProjectFile.Parse(Locked);

        var again = ProjectFile.Parse(ProjectFile.Serialize(project));

        Assert.Equal(Describe(project), Describe(again));
        Assert.DoesNotContain("framingLock", ProjectFile.Serialize(ProjectFile.Parse(Valid)));
    }

    [Theory]
    [InlineData("\"columns\": 3", "\"columns\": 0", "columns")]
    [InlineData("\"columns\": 3", "\"columns\": 2.5", "columns")]
    [InlineData("\"rows\": 2", "\"rows\": 200", "rows")]
    [InlineData("\"overlap\": 0.2", "\"overlap\": 1", "overlap")]
    [InlineData("\"centerDecDeg\": 41.2689", "\"centerDecDeg\": 91", "centerDecDeg")]
    [InlineData("\"centerRaHours\": 0.712306", "\"centerRaHours\": 24", "centerRaHours")]
    [InlineData("\"positionAngleDeg\": 35", "\"positionAngleDeg\": 200", "positionAngleDeg")]
    [InlineData("\"panelWidthDeg\": 1.496", "\"panelWidthDeg\": 0", "panelWidthDeg")]
    [InlineData("\"lockedOn\": \"2026-10-21\"", "\"lockedOn\": \"yesterday\"", "lockedOn")]
    [InlineData("\"rows\": 2,", "", "rows")]
    [Trait("Requirement", "FRAME-004")]
    public void A_damaged_framing_lock_is_rejected_naming_the_field(string from, string to, string mentioned)
    {
        var ex = Assert.Throws<DataFileException>(() => ProjectFile.Parse(Locked.Replace(from, to)));

        Assert.Contains(mentioned, ex.Message);
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void The_lock_can_be_set_and_removed_in_place_and_nothing_else_in_the_file_changes()
    {
        var data = Path.Combine(Path.GetTempPath(), "asterly-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(data, "projects"));
        var path = Path.Combine(data, "projects", "andromeda.json");
        try
        {
            // The owner has added a field of their own, which Asterly does not know about.
            File.WriteAllText(path, Valid.Replace("\"state\": \"active\",", "\"state\": \"active\", \"notes\": \"keep me\","));
            var framingLock = ProjectFile.Parse(Locked).FramingLock!;

            ProjectFile.SetFramingLock(data, "andromeda", framingLock);

            var locked = File.ReadAllText(path);
            Assert.Contains("keep me", locked);
            Assert.Equal(framingLock, ProjectFile.Load(data, "andromeda").FramingLock);
            Assert.Equal(Describe(ProjectFile.Parse(Valid)), Describe(ProjectFile.Load(data, "andromeda") with { FramingLock = null }));
            Assert.Single(Directory.GetFiles(Path.Combine(data, "projects")));   // no leftovers beside it

            ProjectFile.SetFramingLock(data, "andromeda", null);

            Assert.Contains("keep me", File.ReadAllText(path));
            Assert.DoesNotContain("framingLock", File.ReadAllText(path));
            Assert.Null(ProjectFile.Load(data, "andromeda").FramingLock);
        }
        finally
        {
            Directory.Delete(data, recursive: true);
        }
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void Setting_a_lock_needs_an_existing_valid_project_file()
    {
        var data = Path.Combine(Path.GetTempPath(), "asterly-test-" + Guid.NewGuid().ToString("N"));
        var framingLock = ProjectFile.Parse(Locked).FramingLock!;
        try
        {
            var missing = Assert.Throws<DataFileException>(() => ProjectFile.SetFramingLock(data, "other", framingLock));
            Assert.Contains("other.json", missing.Message);
            var bad = Assert.Throws<DataFileException>(() => ProjectFile.SetFramingLock(data, "../escape", framingLock));
            Assert.Contains("name", bad.Message);

            Directory.CreateDirectory(Path.Combine(data, "projects"));
            File.WriteAllText(Path.Combine(data, "projects", "junk.json"), "not json at all");
            var junk = Assert.Throws<DataFileException>(() => ProjectFile.SetFramingLock(data, "junk", framingLock));
            Assert.Contains("junk.json", junk.Message);
            Assert.Equal("not json at all", File.ReadAllText(Path.Combine(data, "projects", "junk.json")));
        }
        finally
        {
            if (Directory.Exists(data))
                Directory.Delete(data, recursive: true);
        }
    }

    [Fact]
    [Trait("Requirement", "DATA-006")]
    public void Project_file_holds_target_state_mode_framing_goals_and_manual_progress()
    {
        var project = ProjectFile.Parse(Valid);

        Assert.Equal("andromeda", project.Name);
        Assert.Equal("NGC0224", project.TargetId);
        Assert.Equal(ProjectState.Active, project.State);
        Assert.Equal(ImagingModeChoice.Both, project.ModeOverride);
        Assert.Equal(FramingMode.Mosaic, project.FramingMode);
        Assert.Equal(new[] { ("Dual-band", 10.0), ("L-Pro", 6.5) }, project.Goals.Select(g => (g.Filter, g.Hours)));
        Assert.Equal(3.5, project.Progress[0].Hours.Value);
        Assert.Equal(Source.Manual, project.Progress[0].Hours.Source);
        Assert.Equal(Source.Manual, project.Progress[1].Hours.Source);   // progress is entered by hand: the default source
        Assert.Equal(1 - (3.5 + 1.0) / 16.5, project.RemainingFraction, 9);
    }

    [Fact]
    [Trait("Requirement", "DATA-006")]
    public void Optional_settings_take_their_defaults()
    {
        var json = """{ "schemaVersion": 1, "name": "m81", "target": "NGC3031", "state": "planned" }""";

        var project = ProjectFile.Parse(json);

        Assert.Null(project.ModeOverride);
        Assert.Equal(FramingMode.SingleFrame, project.FramingMode);
        Assert.Empty(project.Goals);
        Assert.Empty(project.Progress);
    }

    [Theory]
    [InlineData("\"state\": \"active\"", "\"state\": \"busy\"", "busy")]
    [InlineData("\"mode\": \"both\"", "\"mode\": \"infrared\"", "infrared")]
    [InlineData("\"framing\": \"mosaic\"", "\"framing\": \"panorama\"", "panorama")]
    [InlineData("\"hours\": 10", "\"hours\": -1", "hours")]
    [InlineData("\"name\": \"andromeda\"", "\"name\": \"../andromeda\"", "name")]
    [InlineData("\"name\": \"andromeda\"", "\"name\": \"Andromeda Galaxy\"", "name")]
    [InlineData("\"target\": \"NGC0224\"", "\"target\": \"\"", "target")]
    [InlineData("{ \"filter\": \"L-Pro\", \"hours\": 6.5 }", "{ \"filter\": \"Dual-band\", \"hours\": 6.5 }", "Dual-band")]   // duplicate goal
    [InlineData("\"progress\": [ { \"filter\": \"Dual-band\"", "\"progress\": [ { \"filter\": \"UV-IR cut\"", "UV-IR cut")] // progress with no goal
    [InlineData("\"schemaVersion\": 1", "\"schemaVersion\": 4", "newer")]
    [Trait("Requirement", "DATA-006")]
    public void Invalid_values_are_rejected_naming_the_problem(string from, string to, string mentioned)
    {
        var ex = Assert.Throws<DataFileException>(() => ProjectFile.Parse(Valid.Replace(from, to)));

        Assert.Contains(mentioned, ex.Message);
    }

    [Fact]
    [Trait("Requirement", "DATA-006")]
    public void A_project_survives_being_written_and_read_back()
    {
        var project = ProjectFile.Parse(Valid);

        var again = ProjectFile.Parse(ProjectFile.Serialize(project));

        Assert.Equal(Describe(project), Describe(again));
    }

    [Fact]
    [Trait("Requirement", "PICK-007")]
    public void A_candidate_becomes_a_planned_project_named_after_its_identifier()
    {
        var m81 = new Target("NGC3031", 9.9258, 69.0653, "M81 Bode's Galaxy", ImagingMode.Broadband);

        var project = ProjectFile.Create(m81);

        Assert.Equal("ngc3031", project.Name);
        Assert.Equal("NGC3031", project.TargetId);
        Assert.Equal(ProjectState.Planned, project.State);
        Assert.Null(project.ModeOverride);
        Assert.Equal(FramingMode.SingleFrame, project.FramingMode);
        Assert.Empty(project.Goals);
    }

    [Fact]
    [Trait("Requirement", "PICK-007")]
    public void The_moon_can_become_a_project()
    {
        var project = ProjectFile.Create(Target.Moon);

        Assert.Equal("moon", project.Name);
        Assert.Equal("MOON", project.TargetId);
        Assert.Equal(Describe(project), Describe(ProjectFile.Parse(ProjectFile.Serialize(project))));
    }

    [Fact]
    [Trait("Requirement", "PICK-007")]
    public void Any_catalogue_candidate_can_become_a_project_that_reads_back_the_same()
    {
        var catalogue = OpenNgcCatalogue.Load(Path.Combine(AppContext.BaseDirectory, "catalogue", "openngc"));

        var sample = catalogue.Where((_, i) => i % 97 == 0).ToList();

        Assert.True(sample.Count > 100);
        foreach (var target in sample)
        {
            var project = ProjectFile.Create(target, goals: new[] { new HourGoal("L-Pro", 5) });
            Assert.Equal(Describe(project), Describe(ProjectFile.Parse(ProjectFile.Serialize(project))));
        }
    }

    [Fact]
    [Trait("Requirement", "PICK-007")]
    public void Create_takes_a_name_state_and_goals_when_given()
    {
        var project = ProjectFile.Create(
            Target.Moon, "full-moon", ProjectState.Active, new[] { new HourGoal("L-Pro", 2) });

        Assert.Equal("full-moon", project.Name);
        Assert.Equal(ProjectState.Active, project.State);
        Assert.Equal(2, project.Goals.Single().Hours);
    }

    [Fact]
    [Trait("Requirement", "DATA-001")]
    public void Projects_are_saved_under_the_projects_folder_and_never_overwritten()
    {
        var data = Path.Combine(Path.GetTempPath(), "asterly-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var project = ProjectFile.Create(Target.Moon);

            var path = ProjectFile.Save(data, project);

            Assert.Equal(Path.Combine(data, "projects", "moon.json"), path);
            Assert.Equal(Describe(project), Describe(ProjectFile.Load(data, "moon")));

            var ex = Assert.Throws<DataFileException>(() => ProjectFile.Save(data, project));
            Assert.Contains("moon.json", ex.Message);
            Assert.Contains("already exists", ex.Message);
        }
        finally
        {
            if (Directory.Exists(data))
                Directory.Delete(data, recursive: true);
        }
    }

    [Fact]
    [Trait("Requirement", "DATA-001")]
    public void All_projects_are_read_in_name_order_and_a_missing_folder_is_just_empty()
    {
        var data = Path.Combine(Path.GetTempPath(), "asterly-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.Empty(ProjectFile.LoadAll(data));

            ProjectFile.Save(data, ProjectFile.Create(new Target("NGC3031", 0, 0), "zebra"));
            ProjectFile.Save(data, ProjectFile.Create(new Target("NGC0224", 0, 0), "alpha"));

            Assert.Equal(new[] { "alpha", "zebra" }, ProjectFile.LoadAll(data).Select(p => p.Name));
        }
        finally
        {
            if (Directory.Exists(data))
                Directory.Delete(data, recursive: true);
        }
    }

    [Fact]
    [Trait("Requirement", "DATA-001")]
    public void A_bad_project_file_is_reported_with_its_path_and_duplicate_names_are_refused()
    {
        var data = Path.Combine(Path.GetTempPath(), "asterly-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(data, "projects"));
        try
        {
            File.WriteAllText(Path.Combine(data, "projects", "good.json"), Valid);
            File.WriteAllText(Path.Combine(data, "projects", "broken.json"), Valid.Replace("\"state\": \"active\"", "\"state\": 5"));

            var ex = Assert.Throws<DataFileException>(() => ProjectFile.LoadAll(data));
            Assert.Contains("broken.json", ex.Message);

            File.Delete(Path.Combine(data, "projects", "broken.json"));
            File.WriteAllText(Path.Combine(data, "projects", "copy.json"), Valid);   // same name inside as good.json
            var duplicate = Assert.Throws<DataFileException>(() => ProjectFile.LoadAll(data));
            Assert.Contains("andromeda", duplicate.Message);
        }
        finally
        {
            Directory.Delete(data, recursive: true);
        }
    }
}
