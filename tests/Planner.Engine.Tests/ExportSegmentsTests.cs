using Planner.Engine;

namespace Planner.Engine.Tests;

public class ExportSegmentsTests
{
    private static readonly Filter DualBand = new("Dual-band", FilterKind.Narrowband, FilterRole.DualBand);
    private static readonly Filter LPro = new("L-Pro", FilterKind.Broadband, FilterRole.LightPollution);
    private static readonly Filter UvIr = new("UV-IR cut", FilterKind.Broadband, FilterRole.UvIrCut);

    private static Rig RigWith(params Filter[] filters) =>
        new("main", new Scope("Refractor", 900, null),
            new Camera("Colour camera", 23.5, 15.7, 3.76, true, DarksSetting.None, 10, FlatOffsetCorrection.Synthetic),
            filters, HasRotator: true, Mount: null, FlatsMethod.Panel);

    private static GoldenWindowCase Golden() =>
        ((IEnumerable<object[]>)GoldenTargetWindows.Cases()).Select(c => (GoldenWindowCase)c[0]).First(c => c.Windows.Length > 0);

    private static (Pick Pick, Site Site) PickFor(ImagingMode mode, Rig? rig, Project? project = null, Func<Site, Site>? site = null)
    {
        var golden = Golden();
        var night = GoldenNightSummary.CaseFor(golden.Site, golden.LocalDate);
        var theSite = site?.Invoke(GoldenNightSummary.SiteFor(night)) ?? GoldenNightSummary.SiteFor(night);
        var target = GoldenTargetWindows.TargetFor(golden, mode);
        var plan = NightPlanner.Plan(theSite, GoldenNightSummary.NightFor(night), new[] { target }, rig: rig,
            projects: project is null ? null : new[] { project with { TargetId = target.Id } });
        return (plan.Picks[0], theSite);
    }

    [Fact]
    [Trait("Requirement", "EXP-002")]
    public void A_broadband_pick_gets_one_segment_per_usable_window_in_the_sky_darkness_filter()
    {
        var (pick, site) = PickFor(ImagingMode.Broadband, RigWith(DualBand, LPro, UvIr));

        var segments = ExportSegments.For(pick, site, RigWith(DualBand, LPro, UvIr));

        Assert.Equal(pick.Windows.Count, segments.Count);
        for (var i = 0; i < segments.Count; i++)
        {
            Assert.Equal((pick.Windows[i].StartUtc, pick.Windows[i].EndUtc), (segments[i].StartUtc, segments[i].EndUtc));
            Assert.Equal(ImagingMode.Broadband, segments[i].Mode);
            Assert.Equal((FilterRole.LightPollution, "L-Pro"), (segments[i].Role, segments[i].FilterName));   // unknown sky counts as bright
            Assert.Contains("broadband target", segments[i].Reason);
        }
    }

    [Fact]
    [Trait("Requirement", "EXP-002")]
    public void A_dark_sky_changes_the_broadband_filter()
    {
        var rig = RigWith(DualBand, LPro, UvIr);
        var (pick, site) = PickFor(ImagingMode.Broadband, rig,
            site: s => s with { SkyDarkness = new Sourced<SkyDarkness>(new SkyDarkness(SkyDarknessKind.ManualBortle, 3), Source.Manual) });

        Assert.All(ExportSegments.For(pick, site, rig), s => Assert.Equal("UV-IR cut", s.FilterName));
    }

    [Fact]
    [Trait("Requirement", "EXP-002")]
    public void A_narrowband_pick_uses_the_targets_narrowband_filter()
    {
        var rig = RigWith(DualBand, LPro);
        var (pick, site) = PickFor(ImagingMode.Narrowband, rig);

        var segments = ExportSegments.For(pick, site, rig);

        Assert.All(segments, s => Assert.Equal((ImagingMode.Narrowband, FilterRole.DualBand, "Dual-band"), (s.Mode, s.Role, s.FilterName)));
        Assert.Equal(pick.Windows.Count, segments.Count);
    }

    [Fact]
    [Trait("Requirement", "EXP-002")]
    public void A_project_using_both_modes_keeps_the_engines_own_segments()
    {
        var rig = RigWith(DualBand, LPro);
        var both = new Project("p", "x", ProjectState.Active, ImagingModeChoice.Both, FramingMode.SingleFrame,
            Array.Empty<HourGoal>(), Array.Empty<ProgressHours>());
        var (pick, site) = PickFor(ImagingMode.Broadband, rig, both);

        Assert.NotEmpty(pick.Segments);
        Assert.Same(pick.Segments, ExportSegments.For(pick, site, rig));
    }

    [Fact]
    [Trait("Requirement", "EXP-002")]
    public void Without_a_rig_the_segments_have_no_filter_name()
    {
        var (pick, site) = PickFor(ImagingMode.Narrowband, null);

        Assert.All(ExportSegments.For(pick, site, null), s => Assert.Null(s.FilterName));
    }
}
