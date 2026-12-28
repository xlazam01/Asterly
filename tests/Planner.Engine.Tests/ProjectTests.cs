using Planner.Engine;

namespace Planner.Engine.Tests;

public class ProjectTests
{
    // Prague, night of 2026-01-15, Astropy golden usable hours (narrowband): M31 4.73 h (score 56.75), M42 3.52 h
    // (42.28), M13 2.60 h (31.2). Without a Rig nothing but hours scores.
    private static Plan PlanWith(params Project[] projects)
    {
        var night = GoldenNightSummary.CaseFor("prague", "2026-01-15");
        return NightPlanner.Plan(
            GoldenNightSummary.SiteFor(night), GoldenNightSummary.NightFor(night), GoldenTargetWindows.AllTargets(),
            projects: projects);
    }

    private static Project ProjectOn(string targetId, ProjectState state, double goal = 10, double progress = 0,
        ImagingModeChoice? mode = null, string name = "p", DateOnly? lastActivity = null) =>
        new(name, targetId, state, mode, FramingMode.SingleFrame,
            new[] { new HourGoal("Dual-band", goal) },
            new[] { new Sourced<double>(progress, Source.Manual) }.Select(s => new ProgressHours("Dual-band", s)).ToList(),
            LastActivity: lastActivity);

    private static Pick PickFor(Plan plan, string id) => plan.Picks.Single(p => p.Target.Id == id);

    private static double BaseScore(string id) => PickFor(PlanWith(), id).Score;

    // ---- the boost -----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0.0, 10.0)]     // nothing done: the full 10
    [InlineData(4.0, 6.0)]      // 6 of 10 hours left: 10 x 0.6
    [InlineData(10.0, 0.0)]     // all done
    [InlineData(25.0, 0.0)]     // more than the goal is still "done"
    [Trait("Requirement", "SCORE-003")]
    public void An_active_project_gains_up_to_10_points_in_proportion_to_the_hours_still_to_do(double progress, double boost)
    {
        var plan = PlanWith(ProjectOn("M31", ProjectState.Active, goal: 10, progress: progress));

        Assert.Equal(BaseScore("M31") + boost, PickFor(plan, "M31").Score, 6);
    }

    [Theory]
    [InlineData(ProjectState.Idea)]
    [InlineData(ProjectState.Planned)]
    [InlineData(ProjectState.Paused)]
    [InlineData(ProjectState.Complete)]
    [InlineData(ProjectState.Archived)]
    [Trait("Requirement", "SCORE-003")]
    public void Only_an_active_project_gets_the_boost(ProjectState state)
    {
        var plan = PlanWith(ProjectOn("M31", state, goal: 10, progress: 0));

        Assert.Equal(BaseScore("M31"), PickFor(plan, "M31").Score, 6);
    }

    [Fact]
    [Trait("Requirement", "SCORE-003")]
    public void Progress_beyond_one_filters_goal_does_not_pay_for_another_filters_hours()
    {
        // Goals: A 4 h and B 6 h. A is over-done (6 h), B untouched: only A's 4 of the 10 hours count, 60% remain.
        var project = new Project("p", "M31", ProjectState.Active, null, FramingMode.SingleFrame,
            new[] { new HourGoal("A", 4), new HourGoal("B", 6) },
            new[] { new ProgressHours("A", new Sourced<double>(6, Source.Manual)) });

        var plan = PlanWith(project);

        Assert.Equal(BaseScore("M31") + 6.0, PickFor(plan, "M31").Score, 6);
    }

    [Fact]
    [Trait("Requirement", "SCORE-003")]
    public void A_project_with_no_goals_has_no_hours_to_do_and_gets_no_boost()
    {
        var project = new Project("p", "M31", ProjectState.Active, null, FramingMode.SingleFrame,
            Array.Empty<HourGoal>(), Array.Empty<ProgressHours>());

        Assert.Equal(BaseScore("M31"), PickFor(PlanWith(project), "M31").Score, 6);
    }

    [Fact]
    [Trait("Requirement", "SCORE-003")]
    public void The_boost_can_move_a_project_up_the_ranking()
    {
        var before = PlanWith().Picks.Select(p => p.Target.Id).Take(5).ToList();
        // An Active project with all its hours to do (+10) that was worked on that very night (+4).
        var after = PlanWith(ProjectOn("M13", ProjectState.Active, lastActivity: new DateOnly(2026, 1, 15))).Picks.Select(p => p.Target.Id).Take(5).ToList();

        // M13 (31.2) + 10 + 4 = 45.2 passes M42 (42.28) but not M31 (56.75).
        Assert.Equal(new[] { "M81", "NGC188", "M45", "M31", "M42" }, before);
        Assert.Equal(new[] { "M81", "NGC188", "M45", "M31", "M13" }, after);
    }

    [Fact]
    [Trait("Requirement", "SCORE-003")]
    public void The_why_line_says_how_much_of_an_active_projects_hours_are_still_needed()
    {
        var active = PickFor(PlanWith(ProjectOn("M31", ProjectState.Active, goal: 10, progress: 4)), "M31");
        var paused = PickFor(PlanWith(ProjectOn("M31", ProjectState.Paused, goal: 10, progress: 4)), "M31");

        Assert.Equal("5.4 h usable, narrowband, 60% of the hours still needed", active.Why);
        Assert.DoesNotContain("still needed", paused.Why);
    }

    [Fact]
    [Trait("Requirement", "SCORE-003")]
    public void A_pick_reports_its_project()
    {
        var pick = PickFor(PlanWith(ProjectOn("M31", ProjectState.Active, goal: 10, progress: 4, name: "andromeda")), "M31");

        Assert.Equal("andromeda", pick.Project!.Name);
        Assert.Equal(ProjectState.Active, pick.Project.State);
        Assert.Equal(0.6, pick.Project.RemainingFraction, 6);
        Assert.Equal(6.0, pick.Project.Boost, 6);
        Assert.Null(PickFor(PlanWith(), "M31").Project);
    }

    [Fact]
    [Trait("Requirement", "PICK-007")]
    public void An_active_project_wins_over_a_paused_one_on_the_same_target()
    {
        var plan = PlanWith(
            ProjectOn("M31", ProjectState.Paused, name: "old"),
            ProjectOn("M31", ProjectState.Active, goal: 10, progress: 4, name: "new"));

        var pick = PickFor(plan, "M31");
        Assert.Equal("new", pick.Project!.Name);
        Assert.Equal(BaseScore("M31") + 6.0, pick.Score, 6);
    }

    [Fact]
    [Trait("Requirement", "PICK-007")]
    public void A_project_whose_target_is_not_a_candidate_is_ignored_by_the_plan()
    {
        var plan = PlanWith(ProjectOn("NGC9999", ProjectState.Active));

        Assert.Equal(BaseScore("M31"), PickFor(plan, "M31").Score, 6);
        Assert.All(plan.Picks, p => Assert.Null(p.Project));
    }

    [Fact]
    [Trait("Requirement", "PICK-007")]
    public void The_moon_can_be_a_project_too()
    {
        var december = GoldenNightSummary.CaseFor("prague", "2026-12-21");
        var plan = NightPlanner.Plan(
            GoldenNightSummary.SiteFor(december), GoldenNightSummary.NightFor(december), new[] { Target.Moon },
            projects: new[] { ProjectOn("MOON", ProjectState.Active, goal: 2, progress: 0) });

        Assert.Equal("p", plan.Picks[0].Project!.Name);
        // 9.31 h (golden 16:22:24Z to 01:41:12Z): hours part 0.9 + 0.1 x 3.31 / 6 = 0.9552, so 80 x 0.9552 = 76.4, plus the full
        // 10 for a project with all its hours to do.
        Assert.InRange(plan.Picks[0].Score, 86.3, 86.6);
    }

    // ---- the mode override ---------------------------------------------------------------------------------------

    private static (Plan Plan, GoldenWindowCase Golden) MoonAffectedCase(ProjectState state, ImagingModeChoice? mode, ImagingMode catalogueMode)
    {
        var golden = ((IEnumerable<object[]>)GoldenTargetWindows.Cases()).Select(c => (GoldenWindowCase)c[0])
            .First(c => c.Windows.Length > 0 && !c.Windows.Select(w => w.StartUtc).SequenceEqual(c.BroadbandWindows.Select(w => w.StartUtc)));
        var night = GoldenNightSummary.CaseFor(golden.Site, golden.LocalDate);
        var plan = NightPlanner.Plan(
            GoldenNightSummary.SiteFor(night), GoldenNightSummary.NightFor(night),
            new[] { GoldenTargetWindows.TargetFor(golden, catalogueMode) },
            projects: new[] { ProjectOn(golden.Target, state, mode: mode) });
        return (plan, golden);
    }

    [Theory]
    [InlineData(ProjectState.Active)]
    [InlineData(ProjectState.Paused)]   // an override is the owner's choice for the target, whatever the state
    [Trait("Requirement", "PICK-004")]
    public void A_project_can_override_the_recommended_mode(ProjectState state)
    {
        var (plan, golden) = MoonAffectedCase(state, ImagingModeChoice.Narrowband, ImagingMode.Broadband);

        var pick = plan.Picks[0];
        Assert.Equal(ImagingMode.Narrowband, pick.Mode);
        Assert.Equal(golden.Windows.Length, pick.Windows.Count);   // no Moon time lost any more
    }

    [Fact]
    [Trait("Requirement", "PICK-004")]
    public void A_project_can_make_a_narrowband_target_broadband()
    {
        var (plan, golden) = MoonAffectedCase(ProjectState.Active, ImagingModeChoice.Broadband, ImagingMode.Narrowband);

        Assert.Equal(ImagingMode.Broadband, plan.Picks[0].Mode);
        Assert.True(plan.Picks[0].UsableHours < golden.UsableHours);
    }

    [Fact]
    [Trait("Requirement", "PICK-004")]
    public void A_project_using_both_modes_is_not_held_back_by_the_moon()
    {
        // With both filter sets available, the narrowband set covers the time the Moon blocks broadband.
        var (plan, golden) = MoonAffectedCase(ProjectState.Active, ImagingModeChoice.Both, ImagingMode.Broadband);

        var pick = plan.Picks[0];
        Assert.True(pick.Both);
        Assert.Equal(golden.UsableHours, pick.UsableHours, 1);
        Assert.Equal(0, pick.MoonCostHours, 6);
    }
}
