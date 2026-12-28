using Planner.Engine;

namespace Planner.Engine.Tests;

public class FlatsPlanTests
{
    private static Filter Dual(double? exposure = 2.0) => new("Dual-band", FilterKind.Narrowband, FilterRole.DualBand, exposure);
    private static Filter Sii(double? exposure = 2.0) => new("SII-OIII", FilterKind.Narrowband, FilterRole.SiiOiii, exposure);
    private static Filter LPro(double? exposure = 1.0) => new("L-Pro", FilterKind.Broadband, FilterRole.LightPollution, exposure);
    private static Filter UvIr(double? exposure = 1.0) => new("UV-IR cut", FilterKind.Broadband, FilterRole.UvIrCut, exposure);

    private static Rig RigWith(
        IReadOnlyList<Filter> filters, DarksSetting darks = DarksSetting.None, double flatDarkMin = 10,
        FlatOffsetCorrection offset = FlatOffsetCorrection.Synthetic, FlatsMethod method = FlatsMethod.Panel,
        bool cooled = true, AmpGlow ampGlow = AmpGlow.None) =>
        new("main", new Scope("Refractor", 900, null),
            new Camera("Colour camera", 23.5, 15.7, 3.76, cooled, darks, flatDarkMin, offset, ampGlow),
            filters, HasRotator: true, Mount: null, method);

    private static Pick PickFor(string site, string date, Target target, Rig rig, Project? project = null)
    {
        var night = GoldenNightSummary.CaseFor(site, date);
        return NightPlanner.Plan(
            GoldenNightSummary.SiteFor(night), GoldenNightSummary.NightFor(night), new[] { target }, rig: rig,
            projects: project is null ? Array.Empty<Project>() : new[] { project }).Picks[0];
    }

    private static FlatsPlan PlanFor(string site, string date, Target target, Rig rig, Project? project = null) =>
        FlatsPlanner.For(PickFor(site, date, target, rig, project), GoldenNightSummary.SiteFor(GoldenNightSummary.CaseFor(site, date)), rig);

    // M81 from Prague on 2026-01-15: usable all night, crosses the meridian at 01:18Z inside it (golden data), so it is
    // imaged on both sides of the flip. M31 on 2026-12-21 crosses at 17:45Z, after dusk at 17:01Z, also both sides.
    private static readonly Target M81 = new("M81", 9.9258, 69.0653, Mode: ImagingMode.Narrowband, PositionAngleDeg: 157);

    // ---- sets: per filter and per orientation --------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "PREF-002")]
    public void A_target_imaged_on_both_sides_of_the_flip_needs_a_set_for_each_orientation()
    {
        var plan = PlanFor("prague", "2026-01-15", M81, RigWith(new[] { Dual(), LPro() }));

        var sets = plan.Sets;
        Assert.Equal(2, sets.Count);
        Assert.All(sets, s => Assert.Equal("Dual-band", s.FilterName));
        Assert.Equal(new[] { FlatOrientation.BeforeFlip, FlatOrientation.AfterFlip }, sets.Select(s => s.Orientation));
        Assert.Equal(new[] { 247.0, 67.0 }, sets.Select(s => s.PositionAngleDeg));   // NINA's camera angle: 157 + 90; the camera turns 180 degrees at the flip
        Assert.All(sets, s => Assert.Equal(FlatsRules.FramesPerSet, s.Frames));
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public void A_frame_turned_by_hand_gives_its_flats_the_chosen_camera_angle()
    {
        var project = new Project("p", M81.Id, ProjectState.Active, null, FramingMode.SingleFrame, Array.Empty<HourGoal>(),
            Array.Empty<ProgressHours>(), Placement: new FramePlacement(0, 0, 300));

        var plan = PlanFor("prague", "2026-01-15", M81, RigWith(new[] { Dual(), LPro() }), project);

        Assert.Equal(new[] { 300.0, 120.0 }, plan.Sets.Select(s => s.PositionAngleDeg));
    }

    [Fact]
    [Trait("Requirement", "PREF-002")]
    public void A_target_imaged_only_east_of_the_meridian_needs_the_before_flip_orientation_only()
    {
        // M13 from Prague on 2026-01-15 rises in the east and is still east of the meridian at dawn (golden data: usable
        // 2.6 h, no crossing in the Night).
        var m13 = new Target("M13", 16.6949, 36.4613, Mode: ImagingMode.Narrowband);

        var plan = PlanFor("prague", "2026-01-15", m13, RigWith(new[] { Dual() }));

        var set = Assert.Single(plan.Sets);
        Assert.Equal(FlatOrientation.BeforeFlip, set.Orientation);
        Assert.Equal(180.0, set.PositionAngleDeg);  // no catalogue angle: long side east-west (#295), camera angle 180
    }

    [Fact]
    [Trait("Requirement", "PREF-002")]
    public void A_target_already_west_of_the_meridian_when_imaged_needs_the_after_flip_orientation_only()
    {
        // NGC7000 from Prague on 2026-01-15 crossed the meridian hours before dusk (golden data: no crossing in the Night),
        // so every frame of the Night is taken after the flip.
        var ngc7000 = new Target("NGC7000", 20.9797, 44.3167, Mode: ImagingMode.Narrowband, PositionAngleDeg: 30);

        var pick = PickFor("prague", "2026-01-15", ngc7000, RigWith(new[] { Dual() }));
        var plan = FlatsPlanner.For(pick, GoldenNightSummary.SiteFor(GoldenNightSummary.CaseFor("prague", "2026-01-15")),
            RigWith(new[] { Dual() }));

        Assert.NotEmpty(pick.Windows);
        Assert.Null(pick.MeridianCrossingUtc);
        var set = Assert.Single(plan.Sets);
        Assert.Equal(FlatOrientation.AfterFlip, set.Orientation);
        Assert.Equal(300.0, set.PositionAngleDeg);   // 30 + 90 for the camera angle, + 180 after the flip
    }

    [Fact]
    [Trait("Requirement", "PREF-002")]
    public void A_target_far_west_at_dusk_on_another_night_is_after_flip_only()
    {
        // RA 22h at Dec +41: it crossed the meridian about three hours before dusk on 2026-12-21.
        var west = new Target("WEST", 22.0, 41.0, Mode: ImagingMode.Narrowband, PositionAngleDeg: 30);

        var plan = PlanFor("prague", "2026-12-21", west, RigWith(new[] { Dual() }));

        Assert.Equal(FlatOrientation.AfterFlip, Assert.Single(plan.Sets).Orientation);
    }

    [Fact]
    [Trait("Requirement", "PREF-002")]
    public void The_filter_follows_the_targets_mode_and_the_sky()
    {
        var narrowband = PlanFor("prague", "2026-01-15", M81 with { NarrowbandFilter = FilterRole.SiiOiii }, RigWith(new[] { Dual(), Sii(), LPro() }));
        var broadband = PlanFor("prague", "2026-01-15", M81 with { Mode = ImagingMode.Broadband }, RigWith(new[] { Dual(), LPro(), UvIr() }));

        Assert.All(narrowband.Sets, s => Assert.Equal("SII-OIII", s.FilterName));
        Assert.All(broadband.Sets, s => Assert.Equal("L-Pro", s.FilterName));   // a Site with no sky darkness: bright sky
    }

    [Fact]
    [Trait("Requirement", "PREF-002")]
    public void A_project_using_both_modes_needs_flats_for_every_filter_it_uses_in_each_orientation_it_uses_it()
    {
        // Astropy golden: M31 from Prague on 2026-10-28 is narrowband from 16:58Z, in the nautical twilight (#243) and then while the
        // Moon blocks broadband (within the night's 50° avoidance, #250) until 19:35Z, broadband after until it drops under 30° at
        // 03:20Z; it crosses the meridian at 21:18Z, so the narrowband filter is used before the flip and the broadband one on both sides.
        var m31 = new Target("M31", 0.712306, 41.2689, Mode: ImagingMode.Broadband, PositionAngleDeg: 35);
        var project = new Project("p", "M31", ProjectState.Active, ImagingModeChoice.Both, FramingMode.SingleFrame,
            Array.Empty<HourGoal>(), Array.Empty<ProgressHours>());

        var plan = PlanFor("prague", "2026-10-28", m31, RigWith(new[] { Dual(), LPro() }), project);

        Assert.Equal(
            new[]
            {
                ("Dual-band", FlatOrientation.BeforeFlip),
                ("L-Pro", FlatOrientation.BeforeFlip), ("L-Pro", FlatOrientation.AfterFlip),
            },
            plan.Sets.Select(s => (s.FilterName!, s.Orientation)));
    }

    [Fact]
    [Trait("Requirement", "PREF-002")]
    public void A_filter_the_rig_does_not_have_gives_a_set_without_a_filter_and_a_warning()
    {
        var plan = PlanFor("prague", "2026-01-15", M81 with { Mode = ImagingMode.Broadband }, RigWith(new[] { Dual() }));

        Assert.All(plan.Sets, s => Assert.Null(s.FilterName));
        Assert.Contains(plan.Warnings, w => w.Contains("no broadband filter"));
    }

    // ---- time budget ---------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "PREF-002")]
    public void The_time_budget_is_frames_times_exposure_plus_overhead_plus_the_set_change()
    {
        // 30 x (2.0 s + 2 s per frame) + 30 s = 150 s per set; two sets.
        var plan = PlanFor("prague", "2026-01-15", M81, RigWith(new[] { Dual(2.0) }));

        Assert.All(plan.Sets, s => Assert.Equal(150.0, s.BudgetSeconds));
        Assert.Equal(300.0, plan.TotalSeconds);
        Assert.True(plan.BudgetComplete);
    }

    [Fact]
    [Trait("Requirement", "PREF-002")]
    public void A_filter_with_no_typical_flat_exposure_leaves_the_budget_incomplete_and_warns()
    {
        var plan = PlanFor("prague", "2026-01-15", M81, RigWith(new[] { Dual(null) }));

        Assert.All(plan.Sets, s => Assert.Null(s.ExposureSec));
        Assert.All(plan.Sets, s => Assert.Null(s.BudgetSeconds));
        Assert.Equal(0.0, plan.TotalSeconds);
        Assert.False(plan.BudgetComplete);
        Assert.Contains(plan.Warnings, w => w.Contains("Dual-band") && w.Contains("flatExposureSec"));
    }

    // ---- dark flats or offset correction -------------------------------------------------------------------------

    [Theory]
    [InlineData(DarksSetting.Shared, 12.0, 10.0, true)]       // enabled and long enough
    [InlineData(DarksSetting.PerSession, 10.0, 10.0, true)]   // exactly the minimum counts
    [InlineData(DarksSetting.Shared, 9.9, 10.0, false)]       // too short
    [InlineData(DarksSetting.None, 30.0, 10.0, false)]        // darks not enabled for this camera
    [InlineData(DarksSetting.Shared, 3.0, 3.0, true)]         // the minimum is the Rig's setting
    [Trait("Requirement", "PREF-003")]
    public void Dark_flats_only_when_darks_are_enabled_and_the_flat_is_at_least_the_minimum(
        DarksSetting darks, double exposure, double minimum, bool darkFlats)
    {
        var plan = PlanFor("prague", "2026-01-15", M81, RigWith(new[] { Dual(exposure) }, darks, minimum));

        Assert.All(plan.Sets, s => Assert.Equal(darkFlats, s.Calibration.DarkFlats));
    }

    [Theory]
    [InlineData(FlatOffsetCorrection.Synthetic)]
    [InlineData(FlatOffsetCorrection.BiasFrames)]
    [InlineData(FlatOffsetCorrection.None)]
    [Trait("Requirement", "PREF-003")]
    public void Otherwise_the_rigs_offset_correction_applies(FlatOffsetCorrection offset)
    {
        var plan = PlanFor("prague", "2026-01-15", M81, RigWith(new[] { Dual(2.0) }, offset: offset));

        Assert.All(plan.Sets, s => Assert.False(s.Calibration.DarkFlats));
        Assert.All(plan.Sets, s => Assert.Equal(offset, s.Calibration.OffsetCorrection));
    }

    [Fact]
    [Trait("Requirement", "PREF-003")]
    public void The_default_offset_correction_is_synthetic()
    {
        var plan = PlanFor("prague", "2026-01-15", M81, RigWith(new[] { Dual(2.0) }));

        Assert.All(plan.Sets, s => Assert.Equal(FlatOffsetCorrection.Synthetic, s.Calibration.OffsetCorrection));
    }

    [Fact]
    [Trait("Requirement", "PREF-003")]
    public void Dark_flats_add_the_same_number_of_frames_at_the_flat_exposure_to_the_budget()
    {
        // 30 x (12 s + 2 s) = 420 s of flats, the same of dark flats, plus 30 s for the set = 870 s.
        var plan = PlanFor("prague", "2026-01-15", M81, RigWith(new[] { Dual(12.0) }, DarksSetting.Shared));

        Assert.All(plan.Sets, s => Assert.Equal(870.0, s.BudgetSeconds));
    }

    [Fact]
    [Trait("Requirement", "PREF-003")]
    public void Sky_flats_cannot_have_dark_flats_and_say_so()
    {
        var plan = PlanFor("prague", "2026-01-15", M81, RigWith(new[] { Dual(30.0) }, DarksSetting.Shared, method: FlatsMethod.Sky));

        Assert.All(plan.Sets, s => Assert.False(s.Calibration.DarkFlats));
        Assert.Contains(plan.Warnings, w => w.Contains("Sky flats") && w.Contains("dark flats cannot be taken"));
    }

    // ---- warnings ------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "PREF-003")]
    public void A_cooled_camera_with_panel_flats_and_known_exposures_has_no_warnings()
    {
        Assert.Empty(PlanFor("prague", "2026-01-15", M81, RigWith(new[] { Dual() })).Warnings);
    }

    [Fact]
    [Trait("Requirement", "PREF-003")]
    public void Strong_amp_glow_and_an_uncooled_sensor_each_warn()
    {
        var glow = PlanFor("prague", "2026-01-15", M81, RigWith(new[] { Dual() }, ampGlow: AmpGlow.Strong));
        var warm = PlanFor("prague", "2026-01-15", M81, RigWith(new[] { Dual() }, cooled: false));
        var mild = PlanFor("prague", "2026-01-15", M81, RigWith(new[] { Dual() }, ampGlow: AmpGlow.Mild));

        Assert.Contains(glow.Warnings, w => w.Contains("amp glow") && w.Contains("dark flats"));
        Assert.Contains(warm.Warnings, w => w.Contains("Uncooled") && w.Contains("dark flats"));
        Assert.Empty(mild.Warnings);
    }
}
