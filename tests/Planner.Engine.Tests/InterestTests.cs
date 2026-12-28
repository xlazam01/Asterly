using Planner.Engine;

namespace Planner.Engine.Tests;

/// <summary>Favourites, recent projects, the mosaic factor and the urgency tie-break (SCORE-007, issue #64).</summary>
public class InterestTests
{
    private static readonly DateOnly NightDate = new(2026, 1, 15);

    private static Plan PlanWith(IReadOnlyList<Project>? projects = null, IReadOnlySet<string>? favourites = null)
    {
        var night = GoldenNightSummary.CaseFor("prague", "2026-01-15");
        return NightPlanner.Plan(
            GoldenNightSummary.SiteFor(night), GoldenNightSummary.NightFor(night), GoldenTargetWindows.AllTargets(),
            projects: projects, favourites: favourites);
    }

    private static Project Project(string target, ProjectState state, DateOnly? last, string name = "p") =>
        new(name, target, state, null, FramingMode.SingleFrame, Array.Empty<HourGoal>(), Array.Empty<ProgressHours>(), LastActivity: last);

    private static Pick PickFor(Plan plan, string id) => plan.Picks.Single(p => p.Target.Id == id);

    [Fact]
    [Trait("Requirement", "SCORE-007")]
    public void A_favourite_adds_six_points_to_that_target_only()
    {
        var plain = PlanWith();
        var starred = PlanWith(favourites: new HashSet<string> { "M31" });

        Assert.Equal(PickFor(plain, "M31").Score + 6.0, PickFor(starred, "M31").Score, 6);
        Assert.Equal(6.0, PickFor(starred, "M31").Breakdown!.FavouritePoints);
        Assert.Equal(PickFor(plain, "M42").Score, PickFor(starred, "M42").Score, 6);
    }

    [Theory]
    [InlineData(0, 4.0)]      // worked on that night
    [InlineData(15, 2.0)]     // half way through the thirty days
    [InlineData(30, 0.0)]     // thirty days ago counts for nothing
    [InlineData(90, 0.0)]
    [Trait("Requirement", "SCORE-007")]
    public void A_recent_project_adds_up_to_four_points_falling_to_nothing_over_thirty_days(int daysAgo, double expected)
    {
        var plain = PlanWith();
        var plan = PlanWith(new[] { Project("M31", ProjectState.Paused, NightDate.AddDays(-daysAgo)) });

        Assert.Equal(PickFor(plain, "M31").Score + expected, PickFor(plan, "M31").Score, 6);
        Assert.Equal(expected, PickFor(plan, "M31").Breakdown!.RecentPoints, 6);
    }

    [Fact]
    [Trait("Requirement", "SCORE-007")]
    public void An_archived_project_or_one_without_a_date_adds_nothing()
    {
        var plain = PickFor(PlanWith(), "M31").Score;

        Assert.Equal(plain, PickFor(PlanWith(new[] { Project("M31", ProjectState.Archived, NightDate) }), "M31").Score, 6);
        Assert.Equal(plain, PickFor(PlanWith(new[] { Project("M31", ProjectState.Active, null) }), "M31").Score, 6);
    }

    [Fact]
    [Trait("Requirement", "SCORE-007")]
    public void A_favourite_that_is_also_a_recent_active_project_gets_everything_it_is_due()
    {
        var plain = PickFor(PlanWith(), "M31").Score;
        var project = new Project("p", "M31", ProjectState.Active, null, FramingMode.SingleFrame,
            new[] { new HourGoal("Dual-band", 10) }, Array.Empty<ProgressHours>(), LastActivity: NightDate);

        var score = PickFor(PlanWith(new[] { project }, new HashSet<string> { "M31" }), "M31").Score;

        Assert.Equal(plain + 10.0 + 6.0 + 4.0, score, 6);       // progress boost, favourite and a project worked on today
    }

    [Fact]
    [Trait("Requirement", "PICK-009")]
    public void Urgency_is_the_usable_hours_a_target_loses_over_the_next_thirty_nights()
    {
        var night = GoldenNightSummary.CaseFor("prague", "2026-01-15");
        var site = GoldenNightSummary.SiteFor(night);
        var today = GoldenNightSummary.NightFor(night);
        var later = new Night(today.LocalDate.AddDays(30), today.SearchStartUtc.AddDays(30));
        var plan = NightPlanner.Plan(site, today, GoldenTargetWindows.AllTargets());
        var laterPlan = NightPlanner.Plan(site, later, GoldenTargetWindows.AllTargets());

        var checkedAny = false;
        foreach (var pick in plan.Picks.Where(p => p.UrgencyHours is not null && p.UsableHours > 0))
        {
            var laterHours = laterPlan.Picks.Single(p => p.Target.Id == pick.Target.Id).UsableHours;
            Assert.Equal(pick.UsableHours - laterHours, pick.UrgencyHours!.Value, 1);     // a separate plan of the later night agrees
            checkedAny = true;
        }

        Assert.True(checkedAny);
    }
}
