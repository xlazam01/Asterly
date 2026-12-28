using Planner.Data;
using Planner.Engine;

namespace Planner.Core.Tests;

public sealed class ProjectServiceTests : IDisposable
{
    private readonly TestData _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private DateOnly _today = new(2026, 10, 22);

    private ProjectService Service() =>
        new(_fixture.Folder, PlanService.Catalogue(_fixture.WriteCatalogue(), out _, out _), () => _today);

    private string ProjectPath(string name) => Path.Combine(_fixture.Folder, "projects", name + ".json");

    private static readonly IReadOnlyList<HourGoal> LPro10 = new[] { new HourGoal("L-Pro", 10) };

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void Starting_a_project_writes_a_new_file_named_after_the_target_with_the_chosen_fields()
    {
        var outcome = Service().Start("ngc0224", state: ProjectState.Active, goals: LPro10, mode: ImagingModeChoice.Both, framing: FramingMode.Mosaic);

        Assert.Equal("ngc0224", outcome.Name);
        Assert.Equal(ProjectPath("ngc0224"), outcome.Path);
        var project = ProjectFile.Load(_fixture.Folder, "ngc0224");
        Assert.Equal(("NGC0224", ProjectState.Active, ImagingModeChoice.Both, FramingMode.Mosaic), (project.TargetId, project.State, project.ModeOverride, project.FramingMode));
        Assert.Equal(new[] { ("L-Pro", 10.0) }, project.Goals.Select(g => (g.Filter, g.Hours)));
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void A_target_that_is_not_a_candidate_and_an_existing_name_are_refused()
    {
        var service = Service();

        var unknown = Assert.Throws<DataFileException>(() => service.Start("NGC9999"));
        Assert.Equal("NGC9999 is not a candidate: it is not in the catalogue (and is not MOON).", unknown.Message);

        service.Start("NGC0224");
        var again = Assert.Throws<DataFileException>(() => service.Start("NGC0224"));
        Assert.Contains("already exists", again.Message);
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void Only_one_project_per_target_can_be_active_and_the_refusal_names_the_other()
    {
        var service = Service();
        service.Start("NGC0224", state: ProjectState.Active, goals: LPro10);

        var second = Assert.Throws<DataFileException>(() => service.Start("NGC0224", name: "m31-ha", state: ProjectState.Active));
        Assert.Contains("ngc0224", second.Message);
        Assert.Contains("already Active", second.Message);

        service.Start("NGC0224", name: "m31-ha", state: ProjectState.Planned);           // other states are fine
        var activate = Assert.Throws<DataFileException>(() => service.Change("m31-ha", new ProjectChange(State: ProjectState.Active)));
        Assert.Contains("ngc0224", activate.Message);

        service.Change("ngc0224", new ProjectChange(State: ProjectState.Paused));          // once the first is paused the second may go Active
        service.Change("m31-ha", new ProjectChange(State: ProjectState.Active));
        Assert.Equal(ProjectState.Active, ProjectFile.Load(_fixture.Folder, "m31-ha").State);
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void A_goal_for_a_filter_the_rig_does_not_have_is_a_warning_not_a_refusal()
    {
        var service = Service();

        var outcome = service.Start("NGC0224", goals: new[] { new HourGoal("L-Pro", 10), new HourGoal("Ha", 5) }, rigName: "main");

        Assert.Equal("Filter 'Ha' is not a filter of rig main (L-Pro).", Assert.Single(outcome.Warnings));
        Assert.Equal(2, ProjectFile.Load(_fixture.Folder, "ngc0224").Goals.Count);        // written all the same

        var changed = service.Change("ngc0224", new ProjectChange(Goals: new[] { new HourGoal("L-Pro", 12) }), rigName: "main");
        Assert.Empty(changed.Warnings);
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void Archiving_sets_the_state_and_never_removes_the_file()
    {
        var service = Service();
        service.Start("NGC0224", goals: LPro10);

        var outcome = service.Archive("ngc0224");

        Assert.Equal(ProjectPath("ngc0224"), outcome.Path);
        Assert.True(File.Exists(ProjectPath("ngc0224")));
        Assert.Equal(ProjectState.Archived, ProjectFile.Load(_fixture.Folder, "ngc0224").State);
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void The_list_gives_each_project_with_its_progress_and_suggests_complete_when_every_goal_is_reached()
    {
        var service = Service();
        service.Start("NGC0224", goals: new[] { new HourGoal("L-Pro", 10) }, state: ProjectState.Active);
        service.Start("NGC3031", goals: new[] { new HourGoal("L-Pro", 4) }, state: ProjectState.Active);
        service.SetProgress("ngc0224", "L-Pro", 4);
        service.SetProgress("ngc3031", "L-Pro", 4);

        var list = service.List();

        Assert.Equal(new[] { "ngc0224", "ngc3031" }, list.Select(p => p.Name));
        var m31 = list[0];
        Assert.Equal("M31 Andromeda Galaxy", m31.TargetName);
        Assert.Equal(0.4, m31.DoneFraction, 6);
        Assert.False(m31.CompleteSuggested);
        Assert.Equal(("L-Pro", 10.0, 4.0, true), (m31.Goals[0].Filter, m31.Goals[0].GoalHours, m31.Goals[0].Hours, m31.Goals[0].Manual));
        Assert.True(list[1].CompleteSuggested);                                               // 4 of 4 h
        Assert.Equal(ProjectState.Active, list[1].State);                                     // suggested, never set
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void Progress_is_set_and_reset_through_the_overrides_for_a_filter_that_has_a_goal()
    {
        var service = Service();
        service.Start("NGC0224", goals: LPro10);

        service.SetProgress("ngc0224", "L-Pro", 3.5);
        Assert.Equal(3.5, service.List()[0].Goals[0].Hours);
        Assert.False(File.ReadAllText(ProjectPath("ngc0224")).Contains("3.5"));               // the owner's file is not touched

        service.ResetProgress("ngc0224", "L-Pro");
        Assert.Equal(0.0, service.List()[0].Goals[0].Hours);

        var noGoal = Assert.Throws<DataFileException>(() => service.SetProgress("ngc0224", "Ha", 1));
        Assert.Contains("no goal for filter 'Ha'", noGoal.Message);
        Assert.Throws<DataFileException>(() => service.SetProgress("ngc0224", "L-Pro", -1));
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void Saving_a_mosaic_framing_sets_the_mode_and_locks_the_computed_panels_once()
    {
        var service = Service();
        service.Start("NGC0224");

        var first = service.SaveFraming("ngc0224", FramingMode.Mosaic, "main", new DateOnly(2026, 10, 21));

        var project = ProjectFile.Load(_fixture.Folder, "ngc0224");
        Assert.Equal(FramingMode.Mosaic, project.FramingMode);
        var locked = project.FramingLock!;
        Assert.Equal(new DateOnly(2026, 10, 21), locked.LockedOn);
        Assert.True(locked.Columns * locked.Rows > 1);                       // M31 is 177.8 arcmin: several panels on this rig
        Assert.Contains(first.Notes!, n => n.StartsWith($"Locked a {locked.Columns} x {locked.Rows} mosaic"));

        var again = service.SaveFraming("ngc0224", FramingMode.Mosaic, "main", new DateOnly(2026, 10, 25));
        Assert.Equal(new DateOnly(2026, 10, 21), ProjectFile.Load(_fixture.Folder, "ngc0224").FramingLock!.LockedOn);    // the first lock is kept
        Assert.Contains(again.Notes!, n => n.StartsWith("The mosaic is already locked"));
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void Saving_a_single_frame_removes_a_lock_and_says_so()
    {
        var service = Service();
        service.Start("NGC0224", framing: FramingMode.Mosaic);
        service.SaveFraming("ngc0224", FramingMode.Mosaic, "main", new DateOnly(2026, 10, 21));

        var outcome = service.SaveFraming("ngc0224", FramingMode.SingleFrame, "main", new DateOnly(2026, 10, 22));

        var project = ProjectFile.Load(_fixture.Folder, "ngc0224");
        Assert.Equal(FramingMode.SingleFrame, project.FramingMode);
        Assert.Null(project.FramingLock);
        Assert.Contains("Removed the framing lock; a mosaic would be computed afresh.", outcome.Notes!);
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void A_mosaic_set_by_hand_is_kept_as_the_lock_where_the_old_one_was_centred_and_reset_brings_back_the_computed_one()
    {
        var service = Service();
        service.Start("NGC0224", framing: FramingMode.Mosaic);
        service.SaveFraming("ngc0224", FramingMode.Mosaic, "main", new DateOnly(2026, 10, 21));
        var computed = ProjectFile.Load(_fixture.Folder, "ngc0224").FramingLock!;

        // #303: 2 across, 3 down, 30 % overlap, NINA camera angle 0 (the long side east-west, kept as 90).
        var outcome = service.SaveMosaic("ngc0224", "main", new MosaicSettings(2, 3, 0.30, 0), new DateOnly(2026, 11, 4));

        var set = ProjectFile.Load(_fixture.Folder, "ngc0224").FramingLock!;
        Assert.Equal((2, 3, 0.30, 90.0), (set.Columns, set.Rows, set.OverlapFraction, set.PositionAngleDeg));
        Assert.Equal((computed.CenterRaHours, computed.CenterDecDeg), (set.CenterRaHours, set.CenterDecDeg));
        Assert.Equal((computed.PanelWidthDeg, computed.PanelHeightDeg), (set.PanelWidthDeg, set.PanelHeightDeg));
        Assert.Equal(new DateOnly(2026, 11, 4), set.LockedOn);
        Assert.Contains("Locked a 2 x 3 mosaic (6 panels) set by hand on project 'ngc0224'.", outcome.Notes!);

        // #306: dragged on the picture, it is kept where it was dropped.
        service.SaveMosaic("ngc0224", "main", new MosaicSettings(2, 3, 0.30, 0), new DateOnly(2026, 11, 4), (0.75, 41.5));
        var moved = ProjectFile.Load(_fixture.Folder, "ngc0224").FramingLock!;
        Assert.Equal((0.75, 41.5), (moved.CenterRaHours, moved.CenterDecDeg));

        service.ResetMosaic("ngc0224", "main", new DateOnly(2026, 11, 5));
        var reset = ProjectFile.Load(_fixture.Folder, "ngc0224").FramingLock!;
        Assert.Equal(computed with { LockedOn = new DateOnly(2026, 11, 5) }, reset);
    }

    [Theory]
    [Trait("Requirement", "FRAME-004")]
    [InlineData(0, 1, 0.2)]
    [InlineData(11, 1, 0.2)]
    [InlineData(2, 2, 0.6)]
    [InlineData(2, 2, -0.1)]
    public void A_mosaic_out_of_range_is_refused_and_the_lock_is_left_alone(int columns, int rows, double overlap)
    {
        var service = Service();
        service.Start("NGC0224", framing: FramingMode.Mosaic);
        service.SaveFraming("ngc0224", FramingMode.Mosaic, "main", new DateOnly(2026, 10, 21));
        var before = ProjectFile.Load(_fixture.Folder, "ngc0224").FramingLock;

        Assert.Throws<DataFileException>(() => service.SaveMosaic("ngc0224", "main", new MosaicSettings(columns, rows, overlap, 0), new DateOnly(2026, 11, 4)));
        Assert.Equal(before, ProjectFile.Load(_fixture.Folder, "ngc0224").FramingLock);
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void Saving_a_framing_needs_an_existing_project_and_a_rig()
    {
        var service = Service();

        Assert.Contains("Project file not found", Assert.Throws<DataFileException>(() => service.SaveFraming("nope", FramingMode.Mosaic, "main", new DateOnly(2026, 10, 21))).Message);
        service.Start("NGC0224");
        Assert.Contains("rigs", Assert.Throws<DataFileException>(() => service.SaveFraming("ngc0224", FramingMode.Mosaic, "missing-rig", new DateOnly(2026, 10, 21))).Message);
    }
    [Fact]
    [Trait("Requirement", "SCORE-007")]
    public void Every_write_of_the_app_records_the_date_of_the_activity()
    {
        var service = Service();
        service.Start("NGC0224", goals: LPro10);
        Assert.Equal(new DateOnly(2026, 10, 22), ProjectFile.Load(_fixture.Folder, "ngc0224").LastActivity);

        _today = new DateOnly(2026, 10, 25);
        service.Change("ngc0224", new ProjectChange(State: ProjectState.Active));
        Assert.Equal(new DateOnly(2026, 10, 25), ProjectFile.Load(_fixture.Folder, "ngc0224").LastActivity);

        _today = new DateOnly(2026, 10, 27);
        service.SaveFraming("ngc0224", FramingMode.Mosaic, "main", _today);
        Assert.Equal(new DateOnly(2026, 10, 27), ProjectFile.Load(_fixture.Folder, "ngc0224").LastActivity);

        _today = new DateOnly(2026, 11, 2);
        service.SetProgress("ngc0224", "L-Pro", 1);                                           // progress is in the overrides
        Assert.Equal(new DateOnly(2026, 11, 2), service.List()[0].LastActivity);
        Assert.Equal(new DateOnly(2026, 10, 27), ProjectFile.Load(_fixture.Folder, "ngc0224").LastActivity);    // the owner's file is not touched

        _today = new DateOnly(2026, 11, 5);
        service.Archive("ngc0224");
        Assert.Equal(new DateOnly(2026, 11, 5), service.List()[0].LastActivity);              // the later date wins
    }}
