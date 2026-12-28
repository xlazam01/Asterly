using Planner.Engine;

namespace Planner.Engine.Tests;

public class ScoreTests
{
    // Prague, night of 2026-01-15, Astropy golden usable hours (narrowband): M81 and NGC188 11.56 h, M45 6.52 h,
    // M31 4.73 h, M42 3.52 h, M13 2.60 h, NGC7000 1.25 h, M8 and NGC5139 never rise.
    private static Plan PraguePlan(ImagingMode mode = ImagingMode.Narrowband)
    {
        var night = GoldenNightSummary.CaseFor("prague", "2026-01-15");
        return NightPlanner.Plan(
            GoldenNightSummary.SiteFor(night), GoldenNightSummary.NightFor(night), GoldenTargetWindows.AllTargets(mode));
    }

    private static Pick PickFor(Plan plan, string id) => plan.Picks.Single(p => p.Target.Id == id);

    // ---- the plan call -------------------------------------------------------------------------------------------

    [Theory]
    // No rig here, so the hours part carries all the weight: 80 x hours part. The hours part is 0.9 x hours / 6 up to 6 h and then
    // 0.9 + 0.1 x (hours - 6) / 6 up to 12 h.
    [InlineData("M81", 80.0)]      // 12.8553 h: 12 h or more gives the full hours part
    [InlineData("M45", 73.55)]     // 7.1614 h: 80 x (0.9 + 0.1 x 1.1614 / 6)
    [InlineData("M31", 64.50)]     // 5.3754 h: 80 x 0.9 x 5.3754 / 6
    [InlineData("M42", 42.28)]     // 3.5234 h: 80 x 0.9 x 3.5234 / 6
    [InlineData("NGC7000", 22.70)] // 1.8921 h: 80 x 0.9 x 1.8921 / 6
    [InlineData("NGC5139", 0.0)]   // never rises
    [Trait("Requirement", "SCORE-001")]
    [Trait("Requirement", "SCORE-002")]
    public void Score_follows_the_usable_hours_and_keeps_growing_slowly_past_six_hours(string id, double expected)
    {
        var pick = PickFor(PraguePlan(), id);

        // Two window edges, each within a minute, move the hours by up to 0.034 h, which is 0.4 points below 6 h.
        Assert.InRange(pick.Score, expected - 0.6, expected + 0.6);
    }

    [Fact]
    [Trait("Requirement", "SCORE-001")]
    public void Every_score_is_between_0_and_100()
    {
        Assert.All(PraguePlan().Picks, p => Assert.InRange(p.Score, 0.0, 100.0));
    }

    [Fact]
    [Trait("Requirement", "PICK-009")]
    public void Picks_are_ordered_by_score_then_mean_altitude_then_urgency_then_usable_hours_then_identifier()
    {
        var picks = PraguePlan().Picks;

        // Every neighbouring pair obeys the keys in order: Score (to 0.1), mean altitude (within 3 degrees counts as equal), then the
        // later keys. M81 and NGC188 have the same Score and hours; the one that is higher up on average comes first.
        for (var i = 0; i + 1 < picks.Count; i++)
        {
            var (a, b) = (picks[i], picks[i + 1]);
            if (Math.Round(a.Score, 1) != Math.Round(b.Score, 1))
            {
                Assert.True(a.Score > b.Score);
                continue;
            }

            var (altA, altB) = (ScoreRules.AltitudeBucket(a.MeanAltitudeDeg), ScoreRules.AltitudeBucket(b.MeanAltitudeDeg));
            if (altA != altB)
            {
                Assert.True(altA > altB, $"{a.Target.Id} should not be before {b.Target.Id}");
                continue;
            }

            Assert.True(a.UsableHours >= b.UsableHours - 1e-9 || (a.UrgencyHours ?? 0) >= (b.UrgencyHours ?? 0));
        }

        Assert.Equal(new[] { "M81", "NGC188", "M45", "M31", "M42", "M13", "NGC7000" }.OrderBy(x => x).ToArray(), picks.Take(7).Select(p => p.Target.Id).OrderBy(x => x).ToArray());
    }

    [Fact]
    [Trait("Requirement", "PICK-009")]
    public void Mean_altitude_is_the_average_over_the_usable_windows_and_matches_the_astronomy_library()
    {
        var night = GoldenNightSummary.CaseFor("prague", "2026-01-15");
        var site = GoldenNightSummary.SiteFor(night);
        var plan = PraguePlan();
        var m81 = PickFor(plan, "M81");
        var observer = new CosineKitty.Observer(site.LatitudeDeg, site.LongitudeDeg, site.ElevationM);

        // M81 is usable for its whole 11.56 h window: average its altitude over that window with the library, minute by minute.
        var altitudes = new List<double>();
        foreach (var window in m81.Windows)
            for (var t = window.StartUtc; t <= window.EndUtc; t += TimeSpan.FromMinutes(1))
            {
                var time = new CosineKitty.AstroTime(t);
                var j2000 = CosineKitty.Astronomy.VectorFromSphere(new CosineKitty.Spherical(m81.Target.DecDeg, m81.Target.RaHours * 15.0, 1.0), time);
                var ofDate = CosineKitty.Astronomy.EquatorFromVector(CosineKitty.Astronomy.RotateVector(CosineKitty.Astronomy.Rotation_EQJ_EQD(time), j2000));
                altitudes.Add(CosineKitty.Astronomy.Horizon(time, observer, ofDate.ra, ofDate.dec, CosineKitty.Refraction.None).altitude);
            }

        Assert.Equal(altitudes.Average(), m81.MeanAltitudeDeg!.Value, 0);
    }
    [Theory]
    [MemberData(nameof(GoldenTargetWindows.Cases), MemberType = typeof(GoldenTargetWindows))]
    [Trait("Requirement", "SCORE-005")]
    public void The_moon_changes_the_score_only_through_broadband_usable_hours(GoldenWindowCase golden)
    {
        var night = GoldenNightSummary.CaseFor(golden.Site, golden.LocalDate);
        Plan PlanAs(ImagingMode mode) => NightPlanner.Plan(
            GoldenNightSummary.SiteFor(night), GoldenNightSummary.NightFor(night),
            new[] { GoldenTargetWindows.TargetFor(golden, mode) });

        var narrow = PlanAs(ImagingMode.Narrowband).Picks[0];
        var broad = PlanAs(ImagingMode.Broadband).Picks[0];

        Assert.True(broad.Score <= narrow.Score + 1e-9);
        if (Math.Abs(broad.UsableHours - narrow.UsableHours) < 1e-9)
            Assert.Equal(narrow.Score, broad.Score, 9);   // same hours, same score, whatever the Moon is doing
    }

    [Fact]
    [Trait("Requirement", "SCORE-006")]
    [Trait("Requirement", "PICK-008")]
    public void Every_pick_has_a_templated_why_line()
    {
        var plan = PraguePlan();

        Assert.Equal("12.9 h usable, narrowband", PickFor(plan, "M81").Why);
        Assert.Equal("5.4 h usable, narrowband", PickFor(plan, "M31").Why);
        Assert.All(plan.Picks, p => Assert.False(string.IsNullOrWhiteSpace(p.Why)));
    }

    [Fact]
    [Trait("Requirement", "SCORE-006")]
    public void The_why_line_says_what_the_moon_costs_a_broadband_target()
    {
        // Astropy golden data shows the Moon costing some broadband targets hours (broadband windows also lose the nautical
        // twilight since #243, so the Moon's cost is the engine's own figure, not the difference of the golden windows).
        var picks = ((IEnumerable<object[]>)GoldenTargetWindows.Cases()).Select(c => (GoldenWindowCase)c[0])
            .Where(c => c.Windows.Length > 0)
            .Select(golden =>
            {
                var night = GoldenNightSummary.CaseFor(golden.Site, golden.LocalDate);
                return NightPlanner.Plan(
                    GoldenNightSummary.SiteFor(night), GoldenNightSummary.NightFor(night),
                    new[] { GoldenTargetWindows.TargetFor(golden, ImagingMode.Broadband) }).Picks[0];
            })
            .ToList();

        var costly = picks.Where(p => p.MoonCostHours >= 0.05).ToList();
        Assert.NotEmpty(costly);
        Assert.All(costly, p => Assert.Contains("broadband (Moon costs", p.Why));
    }

    [Fact]
    [Trait("Requirement", "SCORE-006")]
    public void A_target_the_moon_does_not_touch_has_no_moon_remark_and_the_moon_itself_says_so()
    {
        var plan = PraguePlan(ImagingMode.Broadband);
        var m81 = PickFor(plan, "M81");
        Assert.DoesNotContain("Moon", m81.Why);
        Assert.Equal(0, m81.MoonCostHours, 6);

        var december = GoldenNightSummary.CaseFor("prague", "2026-12-21");
        var moonPlan = NightPlanner.Plan(
            GoldenNightSummary.SiteFor(december), GoldenNightSummary.NightFor(december), new[] { Target.Moon });
        Assert.Equal("9.3 h usable, the Moon itself", moonPlan.Picks[0].Why);      // golden: 16:22:24Z to 01:41:12Z
    }

    // ---- the formula (framing and progress inputs arrive with their own tickets) ---------------------------------

    [Theory]
    [InlineData(6.0, 1.0, 0.0, 74.4)]    // 80 x (0.70 x 0.9 + 0.30 x 1)
    [InlineData(6.0, 0.0, 0.0, 50.4)]    // 80 x 0.70 x 0.9
    [InlineData(3.0, 0.5, 0.0, 37.2)]    // 80 x (0.70 x 0.45 + 0.30 x 0.5)
    [InlineData(3.0, null, 0.0, 36.0)]   // without a framing part, the hours part carries the whole weight: 80 x 0.45
    [InlineData(0.0, 1.0, 0.0, 24.0)]    // 80 x 0.30
    [InlineData(9.0, null, 0.0, 76.0)]   // hours keep counting past 6 h: 80 x (0.9 + 0.1 x 3 / 6)
    [InlineData(12.0, 1.0, 0.0, 80.0)]   // the hours part is full at 12 h
    [InlineData(20.0, 1.0, 0.0, 80.0)]   // and adds nothing beyond
    [InlineData(6.0, 1.0, 1.0, 84.4)]    // a Project with everything still to do adds up to 10
    [InlineData(3.0, null, 0.5, 41.0)]   // 36 + 10 x 0.5
    [InlineData(12.0, 1.0, 5.0, 90.0)]   // the remaining fraction counts at most 1
    [InlineData(-2.0, null, -1.0, 0.0)]  // never below 0
    [Trait("Requirement", "SCORE-002")]
    [Trait("Requirement", "SCORE-003")]
    [Trait("Requirement", "SCORE-004")]
    public void The_formula_combines_hours_framing_and_progress_with_fixed_weights(
        double hours, double? framing, double progressRemaining, double expected)
    {
        var breakdown = ScoreFormula.Compute(hours, framing, progressRemaining);

        Assert.Equal(expected, breakdown.Total, 6);
    }

    [Theory]
    [InlineData(12.0, 1.0, 0.0, false, 0.0, 80.0)]
    [InlineData(12.0, 1.0, 0.0, true, 0.0, 86.0)]      // a favourite adds 6
    [InlineData(12.0, 1.0, 0.0, false, 1.0, 84.0)]     // a project worked on today adds the full 4
    [InlineData(12.0, 1.0, 0.0, false, 0.5, 82.0)]     // half way through the 30 days: 2
    [InlineData(12.0, 1.0, 1.0, true, 1.0, 100.0)]     // 80 + 10 + 6 + 4: the most there is
    [InlineData(12.0, 1.0, 1.0, true, 2.0, 100.0)]     // the recent fraction counts at most 1, and the total never passes 100
    [Trait("Requirement", "SCORE-007")]
    public void A_favourite_and_a_recent_project_add_interest_points(double hours, double fit, double remaining, bool favourite, double recent, double expected)
    {
        var breakdown = ScoreFormula.Compute(hours, fit, remaining, favourite, recent);

        Assert.Equal(expected, breakdown.Total, 6);
        Assert.Equal((favourite ? 6.0 : 0.0, 4.0 * Math.Clamp(recent, 0, 1)), (breakdown.FavouritePoints, breakdown.RecentPoints));
    }

    [Theory]
    [InlineData(6.0, 1.0, false, 74.4)]
    [InlineData(6.0, 1.0, true, 70.8)]     // a mosaic counts 0.85 of the fit: 80 x (0.70 x 0.9 + 0.30 x 0.85)
    [InlineData(6.0, 0.0, true, 50.4)]     // nothing to reduce when the fit is 0
    [Trait("Requirement", "SCORE-004")]
    public void A_mosaic_counts_a_little_less_than_a_single_frame_because_it_needs_several_nights(double hours, double fit, bool mosaic, double expected)
    {
        Assert.Equal(expected, ScoreFormula.Compute(hours, fit, 0.0, mosaic: mosaic).Total, 6);
    }

    [Fact]
    [Trait("Requirement", "SCORE-004")]
    public void The_weights_are_kept_in_one_place_and_add_up()
    {
        Assert.Equal(1.0, ScoreRules.HoursWeight + ScoreRules.FramingWeight, 9);
        Assert.Equal(100.0, ScoreRules.BaseScale + ScoreRules.ProgressBoostMax + ScoreRules.FavouritePoints + ScoreRules.RecentPointsMax, 9);
        Assert.Equal(80.0, ScoreRules.BaseScale);
        Assert.Equal(10.0, ScoreRules.ProgressBoostMax);
        Assert.Equal((6.0, 4.0, 30), (ScoreRules.FavouritePoints, ScoreRules.RecentPointsMax, ScoreRules.RecentDays));
    }
    [Theory]
    [InlineData(8.4, 0.0, null, null, "8.4 h usable, broadband")]
    [InlineData(8.4, 1.6, null, null, "8.4 h usable, broadband (Moon costs 1.6 h)")]
    [InlineData(8.4, 0.04, null, null, "8.4 h usable, broadband")]
    [InlineData(8.4, 0.0, 0.62, null, "8.4 h usable, broadband, framing fit 62%")]
    [InlineData(8.4, 0.0, null, 0.4, "8.4 h usable, broadband, 40% of the hours still needed")]
    [Trait("Requirement", "SCORE-006")]
    public void The_why_line_is_built_from_a_fixed_template(
        double hours, double moonCost, double? framingFit, double? progressRemaining, string expected)
    {
        Assert.Equal(expected, WhyText.For(new WhyInputs(
            ImagingMode.Broadband, TargetKind.Fixed, hours, moonCost, framingFit, progressRemaining)));
    }

    [Fact]
    [Trait("Requirement", "SCORE-006")]
    public void The_why_line_says_when_the_size_is_unknown()
    {
        Assert.Equal(
            "8.4 h usable, broadband, size unknown",
            WhyText.For(new WhyInputs(ImagingMode.Broadband, TargetKind.Fixed, 8.4, SizeUnknown: true)));
    }

    [Fact]
    [Trait("Requirement", "SCORE-006")]
    public void The_why_line_says_when_both_modes_are_in_use()
    {
        Assert.Equal(
            "8.4 h usable, both modes",
            WhyText.For(new WhyInputs(ImagingMode.Narrowband, TargetKind.Fixed, 8.4, Both: true)));
    }

    [Fact]
    [Trait("Requirement", "SCORE-007")]
    public void The_breakdown_keeps_the_base_points_apart_from_the_project_and_interest_points()
    {
        // #245: the meter is drawn from hours and framing alone. 4 h is 0.6 of the hours part: 80 x (0.7 x 0.6 + 0.3 x 0.8) = 52.8.
        var score = ScoreFormula.Compute(4.0, 0.8, 0.5, favourite: true, recent: 0.5);

        Assert.Equal(52.8, score.BasePoints, 6);
        Assert.Equal(score.BasePoints + score.ProgressBoost + score.FavouritePoints + score.RecentPoints, score.Total, 6);
    }
}
