using Planner.Engine;

namespace Planner.Engine.Tests;

public class SegmentTests
{
    private static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(90);

    private static readonly Filter DualBand = new("Dual-band", FilterKind.Narrowband, FilterRole.DualBand);
    private static readonly Filter SiiOiii = new("SII-OIII", FilterKind.Narrowband, FilterRole.SiiOiii);
    private static readonly Filter LPro = new("L-Pro", FilterKind.Broadband, FilterRole.LightPollution);
    private static readonly Filter UvIr = new("UV-IR cut", FilterKind.Broadband, FilterRole.UvIrCut);

    private static Rig RigWith(params Filter[] filters) =>
        new("main", new Scope("Refractor", 900, null),
            new Camera("Colour camera", 23.5, 15.7, 3.76, true, DarksSetting.None, 10, FlatOffsetCorrection.Synthetic),
            filters, HasRotator: true, Mount: null, FlatsMethod.Panel);

    private static Project BothProject(string targetId) =>
        new("p", targetId, ProjectState.Active, ImagingModeChoice.Both, FramingMode.SingleFrame,
            Array.Empty<HourGoal>(), Array.Empty<ProgressHours>());

    private static IEnumerable<GoldenWindowCase> AllCases() =>
        ((IEnumerable<object[]>)GoldenTargetWindows.Cases()).Select(c => (GoldenWindowCase)c[0]);

    private static bool SameWindows(GoldenWindowCase c) =>
        c.Windows.Select(w => w.StartUtc).SequenceEqual(c.BroadbandWindows.Select(w => w.StartUtc))
        && c.Windows.Select(w => w.EndUtc).SequenceEqual(c.BroadbandWindows.Select(w => w.EndUtc));

    private static Pick PickFor(GoldenWindowCase golden, Rig? rig = null, Func<Site, Site>? site = null, Target? target = null)
    {
        var night = GoldenNightSummary.CaseFor(golden.Site, golden.LocalDate);
        var theSite = GoldenNightSummary.SiteFor(night);
        var t = target ?? GoldenTargetWindows.TargetFor(golden, ImagingMode.Broadband);
        return NightPlanner.Plan(
            site?.Invoke(theSite) ?? theSite, GoldenNightSummary.NightFor(night), new[] { t },
            rig: rig, projects: new[] { BothProject(t.Id) }).Picks[0];
    }

    /// <summary>A case where the Moon cuts broadband: its windows, kept to the astronomical dark, still differ from broadband's (#243).</summary>
    private static GoldenWindowCase Affected() =>
        AllCases().First(c => c.Windows.Length > 0 && c.BroadbandWindows.Length > 0 && MoonCuts(c));

    private static bool MoonCuts(GoldenWindowCase c)
    {
        var night = GoldenNightSummary.CaseFor(c.Site, c.LocalDate);
        if (night is not { AstronomicalDuskUtc: { } from, AstronomicalDawnUtc: { } to })
            return false;

        var astronomical = c.Windows
            .Select(w => (Start: w.StartUtc > from ? w.StartUtc : from, End: w.EndUtc < to ? w.EndUtc : to))
            .Where(w => w.End - w.Start >= TimeSpan.FromMinutes(60))
            .ToList();
        return !astronomical.SequenceEqual(c.BroadbandWindows.Select(w => (w.StartUtc, w.EndUtc)));
    }

    // ---- the split -----------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "PICK-005")]
    public void The_segments_cover_the_usable_windows_exactly()
    {
        foreach (var golden in AllCases().Where(c => c.Windows.Length > 0 && !SameWindows(c)))
        {
            var pick = PickFor(golden);

            Assert.True(pick.Both);
            Assert.NotEmpty(pick.Segments);
            for (var i = 1; i < pick.Segments.Count; i++)
                Assert.True(pick.Segments[i].StartUtc >= pick.Segments[i - 1].EndUtc, $"overlap in {golden}");
            Assert.Equal(pick.UsableHours, pick.Segments.Sum(s => (s.EndUtc - s.StartUtc).TotalHours), 6);
            foreach (var window in pick.Windows)
                Assert.Equal(window.Duration.TotalHours,
                    pick.Segments.Where(s => s.StartUtc >= window.StartUtc && s.EndUtc <= window.EndUtc)
                        .Sum(s => (s.EndUtc - s.StartUtc).TotalHours), 6);
        }
    }

    [Fact]
    [Trait("Requirement", "PICK-005")]
    public void Broadband_segments_are_the_astropy_broadband_windows_and_narrowband_fills_the_rest()
    {
        foreach (var golden in AllCases().Where(c => c.Windows.Length > 0 && !SameWindows(c)))
        {
            var pick = PickFor(golden);

            var broadband = pick.Segments.Where(s => s.Mode == ImagingMode.Broadband).ToList();
            Assert.Equal(golden.BroadbandWindows.Length, broadband.Count);
            for (var i = 0; i < broadband.Count; i++)
            {
                Assert.InRange((broadband[i].StartUtc - golden.BroadbandWindows[i].StartUtc).Duration(), TimeSpan.Zero, Tolerance);
                Assert.InRange((broadband[i].EndUtc - golden.BroadbandWindows[i].EndUtc).Duration(), TimeSpan.Zero, Tolerance);
            }

            var narrowbandHours = pick.Segments.Where(s => s.Mode == ImagingMode.Narrowband).Sum(s => (s.EndUtc - s.StartUtc).TotalHours);
            var broadbandHours = broadband.Sum(s => (s.EndUtc - s.StartUtc).TotalHours);
            Assert.Equal(pick.UsableHours, narrowbandHours + broadbandHours, 6);
        }
    }

    [Fact]
    [Trait("Requirement", "PICK-005")]
    public void Where_the_moon_blocks_nothing_the_whole_window_is_one_broadband_segment()
    {
        var golden = AllCases().First(c => c.Windows.Length > 0 && SameWindows(c));

        var pick = PickFor(golden);

        Assert.All(pick.Segments, s => Assert.Equal(ImagingMode.Broadband, s.Mode));
        Assert.Equal(pick.Windows.Count, pick.Segments.Count);
    }

    [Fact]
    [Trait("Requirement", "PICK-005")]
    public void Where_the_moon_blocks_all_of_it_the_window_is_one_narrowband_segment()
    {
        var golden = AllCases().First(c => c.Windows.Length > 0 && c.BroadbandWindows.Length == 0);

        var pick = PickFor(golden);

        Assert.All(pick.Segments, s => Assert.Equal(ImagingMode.Narrowband, s.Mode));
        Assert.Equal(pick.Windows.Count, pick.Segments.Count);
    }

    [Fact]
    [Trait("Requirement", "PICK-005")]
    public void Only_a_project_using_both_modes_gets_segments()
    {
        var golden = Affected();
        var night = GoldenNightSummary.CaseFor(golden.Site, golden.LocalDate);
        var target = GoldenTargetWindows.TargetFor(golden, ImagingMode.Broadband);
        Pick PickWith(params Project[] projects) => NightPlanner.Plan(
            GoldenNightSummary.SiteFor(night), GoldenNightSummary.NightFor(night), new[] { target }, projects: projects).Picks[0];

        Assert.Empty(PickWith().Segments);
        Assert.Empty(PickWith(BothProject(target.Id) with { ModeOverride = ImagingModeChoice.Broadband }).Segments);
        Assert.Empty(PickWith(BothProject(target.Id) with { ModeOverride = null }).Segments);
        Assert.NotEmpty(PickWith(BothProject(target.Id)).Segments);
    }

    // ---- the filters ---------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "PICK-005")]
    public void The_narrowband_filter_follows_the_target()
    {
        var golden = Affected();
        var rig = RigWith(DualBand, SiiOiii, LPro, UvIr);
        var common = GoldenTargetWindows.TargetFor(golden, ImagingMode.Broadband);

        var dualBand = PickFor(golden, rig, target: common).Segments.First(s => s.Mode == ImagingMode.Narrowband);
        var remnant = PickFor(golden, rig, target: common with { NarrowbandFilter = FilterRole.SiiOiii })
            .Segments.First(s => s.Mode == ImagingMode.Narrowband);

        Assert.Equal((FilterRole.DualBand, "Dual-band"), (dualBand.Role, dualBand.FilterName));
        Assert.Equal((FilterRole.SiiOiii, "SII-OIII"), (remnant.Role, remnant.FilterName));
    }

    [Theory]
    [InlineData(SkyDarknessKind.ManualBortle, 3.0, FilterRole.UvIrCut)]
    [InlineData(SkyDarknessKind.ManualBortle, 4.0, FilterRole.UvIrCut)]        // Bortle 4 is dark enough
    [InlineData(SkyDarknessKind.ManualBortle, 5.0, FilterRole.LightPollution)]
    [InlineData(SkyDarknessKind.ManualBortle, 8.0, FilterRole.LightPollution)]
    [InlineData(SkyDarknessKind.MeasuredSqm, 21.0, FilterRole.UvIrCut)]        // SQM 21.0 is dark enough
    [InlineData(SkyDarknessKind.MeasuredSqm, 20.99, FilterRole.LightPollution)]
    [InlineData(SkyDarknessKind.ModelledSqm, 21.6, FilterRole.UvIrCut)]
    [InlineData(SkyDarknessKind.ModelledSqm, 19.2, FilterRole.LightPollution)]
    [Trait("Requirement", "PICK-005")]
    public void The_broadband_filter_follows_the_sky_darkness(SkyDarknessKind kind, double value, FilterRole expected)
    {
        var golden = Affected();

        var pick = PickFor(golden, RigWith(DualBand, LPro, UvIr),
            site: s => s with { SkyDarkness = new Sourced<SkyDarkness>(new SkyDarkness(kind, value), Source.Manual) });

        var segment = pick.Segments.First(s => s.Mode == ImagingMode.Broadband);
        Assert.Equal(expected, segment.Role);
        Assert.Equal(expected == FilterRole.UvIrCut ? "UV-IR cut" : "L-Pro", segment.FilterName);
    }

    [Fact]
    [Trait("Requirement", "PICK-005")]
    public void An_unknown_sky_darkness_means_the_light_pollution_filter()
    {
        var pick = PickFor(Affected(), RigWith(DualBand, LPro, UvIr), site: s => s with { SkyDarkness = null });

        var segment = pick.Segments.First(s => s.Mode == ImagingMode.Broadband);
        Assert.Equal(FilterRole.LightPollution, segment.Role);
        Assert.Contains("unknown", segment.Reason);
    }

    [Fact]
    [Trait("Requirement", "PICK-005")]
    public void Without_a_rig_the_role_is_still_named_but_no_filter_is()
    {
        var pick = PickFor(Affected(), rig: null);

        Assert.All(pick.Segments, s => Assert.Null(s.FilterName));
        Assert.Contains(pick.Segments, s => s.Role == FilterRole.DualBand);
    }

    [Fact]
    [Trait("Requirement", "PICK-005")]
    public void A_rig_without_the_wanted_role_falls_back_to_a_filter_of_the_same_kind_and_says_so()
    {
        // The Rig has one narrowband and one broadband filter, neither with a role.
        var rig = RigWith(new Filter("Ha-OIII", FilterKind.Narrowband), new Filter("Luminance", FilterKind.Broadband));

        var pick = PickFor(Affected(), rig);

        var narrowband = pick.Segments.First(s => s.Mode == ImagingMode.Narrowband);
        var broadband = pick.Segments.First(s => s.Mode == ImagingMode.Broadband);
        Assert.Equal("Ha-OIII", narrowband.FilterName);
        Assert.Contains("no filter with that role", narrowband.Reason);
        Assert.Equal("Luminance", broadband.FilterName);
    }

    [Fact]
    [Trait("Requirement", "PICK-005")]
    public void A_rig_with_no_filter_of_the_kind_gives_no_filter_and_says_so()
    {
        var pick = PickFor(Affected(), RigWith(DualBand));   // narrowband only

        var broadband = pick.Segments.First(s => s.Mode == ImagingMode.Broadband);
        Assert.Null(broadband.FilterName);
        Assert.Contains("no broadband filter", broadband.Reason);
    }

    // ---- the reasons ---------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "PICK-005")]
    public void Each_segment_says_why_it_is_narrowband_or_broadband()
    {
        // The twilight at the ends of the night is narrowband for its own reason (#243), on a night where it is a segment of its own.
        const string TwilightReason = "no astronomical dark for broadband (Sun above -18°); ";
        var twilight = AllCases().Where(c => c.Windows.Length > 0 && !SameWindows(c))
            .SelectMany(c => PickFor(c, RigWith(DualBand, LPro)).Segments)
            .First(s => s.Reason.StartsWith(TwilightReason));
        Assert.Equal(ImagingMode.Narrowband, twilight.Mode);

        // The Moon's narrowband stretch says so, on a night where the Moon cuts broadband for part of it.
        var golden = Affected();
        var pick = PickFor(golden, RigWith(DualBand, LPro));
        var narrowband = pick.Segments.First(s => s.Mode == ImagingMode.Narrowband && s.Reason.Contains("Moon blocks broadband"));
        var broadband = pick.Segments.First(s => s.Mode == ImagingMode.Broadband);
        Assert.Contains("Moon blocks broadband", narrowband.Reason);
        Assert.Contains("15%", narrowband.Reason);
        // The broadband reason says why the Moon does not block it (#76): its distance against the limit, or that it is down or dim.
        // The limit is the night's Moon avoidance angle (#250), the same number the engine blocked with.
        Assert.Matches(@"^Moon (\d+° away \(limit \d+°\)|down or under 15% lit); ", broadband.Reason);
        var avoidance = Math.Floor(golden.MoonAvoidanceDeg + 0.5).ToString("0", System.Globalization.CultureInfo.InvariantCulture);
        if (broadband.Reason.Contains("away"))
            Assert.Contains($"(limit {avoidance}°)", broadband.Reason);
        Assert.Contains($"within {avoidance}° of the target", narrowband.Reason);
        Assert.Contains("Dual-band", narrowband.Reason);
        Assert.Contains("L-Pro", broadband.Reason);
    }

    [Fact]
    [Trait("Requirement", "PICK-005")]
    public void The_roles_have_plain_names()
    {
        Assert.Equal("dual-band", FilterRoles.DisplayName(FilterRole.DualBand));
        Assert.Equal("SII-OIII", FilterRoles.DisplayName(FilterRole.SiiOiii));
        Assert.Equal("light-pollution filter", FilterRoles.DisplayName(FilterRole.LightPollution));
        Assert.Equal("UV-IR cut", FilterRoles.DisplayName(FilterRole.UvIrCut));
    }
}
