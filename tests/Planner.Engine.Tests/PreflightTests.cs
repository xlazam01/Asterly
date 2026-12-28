using Planner.Engine;

namespace Planner.Engine.Tests;

public class PreflightTests
{
    private static readonly DateTime Now = new(2026, 10, 21, 15, 0, 0, DateTimeKind.Utc);

    private static Rig GoodRig() =>
        new("main", new Scope("Refractor", 900, null),
            new Camera("Colour camera", 23.5, 15.7, 3.76, true, DarksSetting.None, 10, FlatOffsetCorrection.Synthetic),
            new[] { new Filter("L-Pro", FilterKind.Broadband) },
            HasRotator: true, Mount: null, FlatsMethod.Panel);

    private static readonly Site GoodSite = new("home", 50.0755, 14.4378, 250, "Europe/Prague");

    private static ConditionsSnapshot SnapshotIssued(double hoursAgo) =>
        new(Array.Empty<HourlyConditions>(), Now.AddHours(-hoursAgo));

    private static PreflightReport Run(
        Rig? rig = null, Site? site = null, ConditionsSnapshot? snapshot = null,
        TemplateState template = TemplateState.Valid, bool useDefaultRig = true, IReadOnlyList<string>? ninaFilters = null, StationInfo? station = null) =>
        Preflight.Run(new PreflightInputs(
            site ?? GoodSite, rig ?? (useDefaultRig ? GoodRig() : null), snapshot ?? SnapshotIssued(1), Now, template, StationFilters: ninaFilters, Station: station));

    private static PreflightCheck Check(PreflightReport report, string id) => report.Checks.Single(c => c.Id == id);

    // ---- the checks ----------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void The_report_has_its_checks_in_a_fixed_order()
    {
        var report = Run();

        // #254: the NINA sequence is checked on Export, after the file is written, so it is not one of Preflight's checks.
        Assert.Equal(new[] { "rig", "site", "clock", "forecast", "template", "stationfilters", "flats" }, report.Checks.Select(c => c.Id));
    }

    [Fact]
    [Trait("Requirement", "NINA-003")]
    public void The_NINA_filters_check_is_not_checked_without_a_connection_passes_when_all_filters_are_there_and_warns_on_a_missing_one()
    {
        Assert.Equal(CheckStatus.NotChecked, Check(Run(), "stationfilters").Status);

        var pass = Check(Run(ninaFilters: new[] { "l-pro", "Ha" }), "stationfilters");     // names are compared without regard to case
        Assert.Equal(CheckStatus.Pass, pass.Status);

        var warn = Check(Run(ninaFilters: new[] { "Ha", "OIII" }), "stationfilters");
        Assert.Equal(CheckStatus.Warn, warn.Status);
        Assert.Contains("no filter named L-Pro", warn.Detail);
        Assert.True(Run(ninaFilters: new[] { "Ha" }).Ready);                              // a warning never blocks the Night

        Assert.Equal(CheckStatus.NotChecked, Check(Run(useDefaultRig: false, ninaFilters: new[] { "Ha" }), "stationfilters").Status);

        // #125: a filter whose NINA name is given is checked by that name, so a Rig name that differs need not be renamed.
        var mapped = GoodRig() with { Filters = GoodRig().Filters.Select(f => f.Name == "L-Pro" ? f with { StationName = "Optolong L-Pro" } : f).ToList() };
        Assert.Equal(CheckStatus.Pass, Check(Run(rig: mapped, ninaFilters: new[] { "Optolong L-Pro", "Ha" }), "stationfilters").Status);
        Assert.Contains("Settings, Rigs", Check(Run(rig: mapped, ninaFilters: new[] { "L-Pro", "Ha" }), "stationfilters").Detail);
    }

    [Fact]
    [Trait("Requirement", "STN-006")]
    public void The_checks_follow_the_active_station_a_Polaris_station_has_no_NINA_template_check_and_its_filters_are_named_after_it()
    {
        // #340: a NINA station keeps the template check and names the wheel after the station.
        var nina = Run(ninaFilters: new[] { "L-Pro", "Ha" }, station: new StationInfo(StationType.Nina, "AstroPC"));
        Assert.Contains(nina.Checks, c => c.Id == "template");
        Assert.Equal("NINA filters", Check(nina, "stationfilters").Title);
        Assert.Contains("the filter wheel of NINA: AstroPC", Check(nina, "stationfilters").Detail);

        // A Polaris station builds its document from the plan: no template check, even with no template at all, and no word of NINA.
        var polaris = Run(template: TemplateState.NotProvided, station: new StationInfo(StationType.Polaris, "Home"));
        Assert.DoesNotContain(polaris.Checks, c => c.Id == "template");
        Assert.True(polaris.Ready);
        Assert.Equal("Polaris filters", Check(polaris, "stationfilters").Title);
        Assert.Contains("Polaris: Home is not connected", Check(polaris, "stationfilters").Detail);
        Assert.All(polaris.Checks, c => Assert.DoesNotContain("NINA", c.Title + c.Detail));

        // Without any station: the NINA template as before, and the filters say no station is set up.
        Assert.Equal("Station filters", Check(Run(), "stationfilters").Title);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void A_complete_rig_passes_and_no_rig_fails()
    {
        Assert.Equal(CheckStatus.Pass, Check(Run(), "rig").Status);
        Assert.Contains("main", Check(Run(), "rig").Detail);

        var none = Check(Run(useDefaultRig: false), "rig");
        Assert.Equal(CheckStatus.Fail, none.Status);
        Assert.Contains("No Rig", none.Detail);
    }

    [Theory]
    [InlineData("focal length")]
    [InlineData("sensor width")]
    [InlineData("sensor height")]
    [InlineData("pixel size")]
    [InlineData("filters")]
    [Trait("Requirement", "PREF-001")]
    public void An_incomplete_rig_fails_and_names_what_is_missing(string missing)
    {
        var rig = missing switch
        {
            "focal length" => GoodRig() with { Scope = new Scope("S", 0, null) },
            "sensor width" => GoodRig() with { Camera = GoodRig().Camera with { SensorWidthMm = 0 } },
            "sensor height" => GoodRig() with { Camera = GoodRig().Camera with { SensorHeightMm = 0 } },
            "pixel size" => GoodRig() with { Camera = GoodRig().Camera with { PixelSizeUm = 0 } },
            _ => GoodRig() with { Filters = Array.Empty<Filter>() },
        };

        var check = Check(Run(rig), "rig");

        Assert.Equal(CheckStatus.Fail, check.Status);
        Assert.Contains(missing, check.Detail);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void A_site_with_coordinates_and_a_time_zone_passes_and_missing_extras_are_only_a_warning()
    {
        var full = GoodSite with
        {
            SkyDarkness = new Sourced<SkyDarkness>(new SkyDarkness(SkyDarknessKind.ManualBortle, 6), Source.Manual),
            Horizons = new[] { new Horizon(new DateOnly(2026, 1, 1), new[] { new HorizonPoint(0, 10) }) },
        };

        Assert.Equal(CheckStatus.Pass, Check(Run(site: full), "site").Status);

        var bare = Check(Run(), "site");
        Assert.Equal(CheckStatus.Warn, bare.Status);
        Assert.Contains("sky darkness", bare.Detail);
        Assert.Contains("horizon", bare.Detail);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void The_horizon_warning_quotes_the_sites_own_minimum_altitude()
    {
        var site = GoodSite with { MinAltitudeDeg = 25 };

        var detail = Check(Run(site: site), "site").Detail;

        Assert.Contains("25 degree", detail);
        Assert.DoesNotContain("30 degree", detail);
    }

    [Theory]
    [InlineData(91, 14, "Europe/Prague", "latitude")]
    [InlineData(50, 181, "Europe/Prague", "longitude")]
    [InlineData(50, 14, "", "time zone")]
    [Trait("Requirement", "PREF-001")]
    public void A_site_with_unusable_coordinates_or_no_time_zone_fails(double lat, double lon, string zone, string mentioned)
    {
        var check = Check(Run(site: new Site("odd", lat, lon, 0, zone)), "site");

        Assert.Equal(CheckStatus.Fail, check.Status);
        Assert.Contains(mentioned, check.Detail);
    }

    // ---- the forecast age ----------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0.5, CheckStatus.Pass)]
    [InlineData(3.0, CheckStatus.Pass)]      // up to 3 hours is current
    [InlineData(3.1, CheckStatus.Warn)]
    [InlineData(12.0, CheckStatus.Warn)]     // up to 12 hours is a warning
    [InlineData(12.1, CheckStatus.Fail)]
    [InlineData(40.0, CheckStatus.Fail)]
    [Trait("Requirement", "PREF-001")]
    public void The_forecast_age_decides_the_status(double hoursOld, CheckStatus expected)
    {
        var check = Check(Run(snapshot: SnapshotIssued(hoursOld)), "forecast");

        Assert.Equal(expected, check.Status);
        Assert.Contains("h old", check.Detail);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void No_forecast_or_an_unknown_issue_time_is_a_warning()
    {
        var none = Preflight.Run(new PreflightInputs(GoodSite, GoodRig(), null, Now, TemplateState.Valid));
        var unknown = Check(Run(snapshot: new ConditionsSnapshot(Array.Empty<HourlyConditions>())), "forecast");

        Assert.Equal(CheckStatus.Warn, Check(none, "forecast").Status);
        Assert.Contains("astronomy alone", Check(none, "forecast").Detail);
        Assert.Equal(CheckStatus.Warn, unknown.Status);
        Assert.Contains("age is unknown", unknown.Detail);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void A_forecast_issued_in_the_future_is_a_warning_about_the_clock()
    {
        var check = Check(Run(snapshot: SnapshotIssued(-3)), "forecast");

        Assert.Equal(CheckStatus.Warn, check.Status);
        Assert.Contains("future", check.Detail);
    }

    // ---- the template, the sequence and the flats plan -----------------------------------------------------------

    [Theory]
    [InlineData(TemplateState.Valid, CheckStatus.Pass)]
    [InlineData(TemplateState.NotProvided, CheckStatus.Fail)]
    [InlineData(TemplateState.NotFound, CheckStatus.Fail)]
    [InlineData(TemplateState.Invalid, CheckStatus.Fail)]
    [Trait("Requirement", "PREF-001")]
    public void The_template_must_be_present_and_valid(TemplateState state, CheckStatus expected)
    {
        Assert.Equal(expected, Check(Run(template: state), "template").Status);
    }

    private static FlatSet SetOf(double? budget = 130, FlatOrientation orientation = FlatOrientation.BeforeFlip) =>
        new("Dual-band", FilterRole.DualBand, orientation, 35, 25, 2.0,
            new FlatCalibration(false, FlatOffsetCorrection.Synthetic), budget);

    private static PreflightReport RunWithFlats(FlatsPlan? flats) => Preflight.Run(
        new PreflightInputs(GoodSite, GoodRig(), SnapshotIssued(1), Now, TemplateState.Valid, flats));

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void Without_a_target_the_flats_plan_is_not_checked()
    {
        var report = Run();

        Assert.Equal(CheckStatus.NotChecked, Check(report, "flats").Status);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    [Trait("Requirement", "PREF-002")]
    public void A_computed_flats_plan_passes_and_says_how_many_sets_and_how_long()
    {
        var plan = new FlatsPlan("M81", new[] { SetOf(130), SetOf(130, FlatOrientation.AfterFlip) }, 260, true, Array.Empty<string>());

        var check = Check(RunWithFlats(plan), "flats");

        Assert.Equal(CheckStatus.Pass, check.Status);
        Assert.Contains("2 sets", check.Detail);
        Assert.Contains("M81", check.Detail);
        Assert.Contains("4 min", check.Detail);   // 260 s
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    [Trait("Requirement", "PREF-002")]
    public void A_flats_plan_with_warnings_or_an_incomplete_budget_is_a_warning_not_a_failure()
    {
        var warned = new FlatsPlan("M81", new[] { SetOf(130) }, 130, true, new[] { "Uncooled sensor: dark flats may be needed." });
        var incomplete = new FlatsPlan("M81", new[] { SetOf(null) }, 0, false, Array.Empty<string>());

        var warnedCheck = Check(RunWithFlats(warned), "flats");
        var incompleteCheck = Check(RunWithFlats(incomplete), "flats");

        Assert.Equal(CheckStatus.Warn, warnedCheck.Status);
        Assert.Contains("1 warning", warnedCheck.Detail);
        Assert.Equal(CheckStatus.Warn, incompleteCheck.Status);
        Assert.Contains("budget is incomplete", incompleteCheck.Detail);
        Assert.True(RunWithFlats(warned).Ready);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void A_target_with_nothing_to_image_has_a_flats_plan_with_no_sets_and_says_so()
    {
        var check = Check(RunWithFlats(new FlatsPlan("M81", Array.Empty<FlatSet>(), 0, true, Array.Empty<string>())), "flats");

        Assert.Equal(CheckStatus.NotChecked, check.Status);
        Assert.Contains("nothing to image", check.Detail);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void The_night_is_ready_unless_a_check_fails_and_warnings_do_not_block_it()
    {
        Assert.True(Run().Ready);                                            // warnings (site extras) and not-checked items
        Assert.False(Run(template: TemplateState.NotProvided).Ready);
        Assert.False(Run(useDefaultRig: false).Ready);
        Assert.False(Run(snapshot: SnapshotIssued(30)).Ready);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void Nothing_in_preflight_needs_live_equipment()
    {
        // The inputs are files and the clock (the last list is what the export found wrong with the template file, #114), plus (only when the owner connected a station, issues #54, #340, #378) the filter names its wheel reported, the active station's type and name, and whether it answered its last check. The last one is the kind of filter the target needs and the Rig file lacks (#487).
        // Nothing here drives equipment: a connection is read-only and optional.
        var inputs = typeof(PreflightInputs).GetProperties().Select(p => p.PropertyType.Name).ToList();

        Assert.DoesNotContain(inputs, n => n.Contains("Camera") && n != "Rig");
        Assert.Equal(new[] { "Site", "Rig", "ConditionsSnapshot", "DateTime", "TemplateState", "FlatsPlan", "ClockOffsets", "IReadOnlyList`1", "Thresholds", "IReadOnlyList`1", "StationInfo", "StationReach", "Nullable`1" }, inputs);
    }
}
