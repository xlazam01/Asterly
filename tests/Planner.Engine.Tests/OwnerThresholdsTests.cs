using Planner.Engine;

namespace Planner.Engine.Tests;

/// <summary>The owner may change the numbers the engine judges with (Settings, Expert); the defaults are the v1 rules.</summary>
public class OwnerThresholdsTests
{
    private static readonly DateTime FirstHour = new(2026, 1, 15, 17, 0, 0, DateTimeKind.Utc);

    private static Plan PlanWith(ConditionsSnapshot snapshot, Thresholds? thresholds)
    {
        var golden = GoldenNightSummary.CaseFor("prague", "2026-01-15");   // dusk 17:24Z, dawn 04:58Z (Astropy golden data)
        return NightPlanner.Plan(
            GoldenNightSummary.SiteFor(golden), GoldenNightSummary.NightFor(golden), GoldenTargetWindows.AllTargets(), snapshot, thresholds: thresholds);
    }

    private static ConditionsSnapshot Hours(Func<int, double> cloud, Func<int, double>? wind = null) =>
        new(Enumerable.Range(0, 12).Select(h => new HourlyConditions(FirstHour.AddHours(h), cloud(h), -2, 60, wind?.Invoke(h) ?? 3)).ToList());

    [Fact]
    [Trait("Requirement", "SET-001")]
    public void The_defaults_are_the_constants_of_the_v1_rules_and_every_catalogue_entry_reads_and_changes_its_own_value()
    {
        var d = Thresholds.Default;
        Assert.Equal(ConditionsRules.GoClearHours, d.GoClearHours);
        Assert.Equal(ScoreRules.BaseScale, d.BaseScale);
        Assert.Equal(PreflightRules.ForecastUsableHours, d.ForecastUsableHours);
        Assert.Equal(1.0 - ScoreRules.HoursWeight, d.FramingWeight, 12);
        Assert.True(d.IsDefault);
        Assert.Empty(d.Problems());

        foreach (var spec in ThresholdCatalogue.All)
        {
            Assert.InRange(spec.DefaultValue, spec.Min, spec.Max);       // the default is always allowed
            var changed = spec.With(d, spec.Max);
            Assert.Equal(spec.Max, spec.Get(changed));
            Assert.False(changed.IsDefault && spec.Max != spec.DefaultValue);
            Assert.All(ThresholdCatalogue.All.Where(o => o.Key != spec.Key), o => Assert.Equal(o.DefaultValue, o.Get(changed)));   // nothing else moved
        }

        Assert.Equal(ThresholdCatalogue.All.Count, ThresholdCatalogue.All.Select(s => s.Key).Distinct().Count());
    }

    [Fact]
    [Trait("Requirement", "SET-001")]
    public void The_whole_set_is_checked_for_values_that_contradict_each_other()
    {
        Assert.Contains("Go must be more than for Marginal", Assert.Single((Thresholds.Default with { GoClearHours = 2, MarginalClearHours = 2 }).Problems()));
        Assert.Contains("age that passes", Assert.Single((Thresholds.Default with { ForecastCurrentHours = 12 }).Problems()));
        Assert.Contains("full must be more", Assert.Single((Thresholds.Default with { FullHours = 6 }).Problems()));
        Assert.Contains("gust warning", Assert.Single((Thresholds.Default with { GustWarningMs = 5 }).Problems()));
    }

    [Fact]
    [Trait("Requirement", "SET-001")]
    public void Weather_thresholds_change_the_verdict_and_the_warnings_and_the_reasons_say_the_number_in_use()
    {
        // Three clear hours in a row (22:00Z to 01:00Z), cloudy otherwise, with a 6 m/s wind all night.
        var snapshot = Hours(h => h is >= 5 and < 8 ? 10 : 100, _ => 6);

        var standard = PlanWith(snapshot, null).Conditions;
        Assert.Equal(VerdictLevel.Marginal, standard.Verdict!.Level);
        Assert.Empty(standard.Warnings);

        var strict = Thresholds.Default with { GoClearHours = 3, MarginalClearHours = 1, WindWarningMs = 5, ClearCloudMaxPercent = 15 };
        var custom = PlanWith(snapshot, strict).Conditions;
        Assert.Equal(VerdictLevel.Go, custom.Verdict!.Level);                          // three hours are enough for Go now
        Assert.Contains(custom.Warnings, w => w.Kind == WarningKind.Wind && w.Message.Contains("warning from 5.0 m/s"));
        Assert.Contains(custom.Verdict.Reasons, r => r.Contains("cloud 15% or less"));

        var cloudy = PlanWith(Hours(h => h is >= 5 and < 8 ? 25 : 100), Thresholds.Default with { ClearCloudMaxPercent = 20 }).Conditions;
        Assert.Equal(VerdictLevel.NoGo, cloudy.Verdict!.Level);                         // 25% cloud is no longer clear
    }

    [Fact]
    [Trait("Requirement", "SET-001")]
    public void Score_thresholds_change_the_score_and_the_default_is_unchanged()
    {
        var standard = ScoreFormula.Compute(6, 1.0, 0.0);
        Assert.Equal(ScoreFormula.Compute(6, 1.0, 0.0, thresholds: Thresholds.Default).Total, standard.Total);

        // With the hours part reaching 0.9 at 3 h, 6 h is worth more; 6 h is then past saturation.
        var early = Thresholds.Default with { SaturationHours = 3, FullHours = 12 };
        Assert.Equal(0.9 + 0.1 * (6 - 3) / (12 - 3), ScoreRules.HoursPart(6, early), 9);
        Assert.True(ScoreFormula.Compute(6, 1.0, 0.0, thresholds: early).Total > standard.Total);

        var framingHeavy = Thresholds.Default with { HoursWeight = 0.4 };
        Assert.Equal(80 * (0.4 * 0.9 + 0.6 * 0.5), ScoreFormula.Compute(6, 0.5, 0.0, thresholds: framingHeavy).Total, 9);

        var boosted = Thresholds.Default with { FavouritePoints = 10, ProgressBoostMax = 20, RecentPointsMax = 8, MosaicFramingFactor = 0.5, BaseScale = 60 };
        var b = ScoreFormula.Compute(6, 1.0, 1.0, favourite: true, recent: 1.0, mosaic: true, thresholds: boosted);
        Assert.Equal(60 * (0.7 * 0.9 + 0.3 * 0.5) + 20 + 10 + 8, b.Total, 9);
        Assert.Equal(10, b.FavouritePoints);
        Assert.Equal(20, b.ProgressBoost);
        Assert.Equal(8, b.RecentPoints);
    }

    [Fact]
    [Trait("Requirement", "SET-001")]
    public void The_forecast_age_limits_of_Preflight_follow_the_thresholds()
    {
        var site = new Site("home", 50.0755, 14.4378, 250, "Europe/Prague");
        var now = new DateTime(2026, 10, 21, 15, 0, 0, DateTimeKind.Utc);
        var snapshot = new ConditionsSnapshot(Array.Empty<HourlyConditions>(), now.AddHours(-5));

        CheckStatus Forecast(Thresholds? thresholds) =>
            Preflight.Run(new PreflightInputs(site, null, snapshot, now, TemplateState.Valid, Thresholds: thresholds)).Checks.Single(c => c.Id == "forecast").Status;

        Assert.Equal(CheckStatus.Warn, Forecast(null));                                                              // 5 h: over 3, under 12
        Assert.Equal(CheckStatus.Pass, Forecast(Thresholds.Default with { ForecastCurrentHours = 6 }));
        Assert.Equal(CheckStatus.Fail, Forecast(Thresholds.Default with { ForecastCurrentHours = 1, ForecastUsableHours = 4 }));
    }

    // ---- planning, framing, flats and the backup target ----------------------------------------------------------

    private static Plan Everything(Thresholds? thresholds)
    {
        var golden = GoldenNightSummary.CaseFor("prague", "2026-01-15");
        return NightPlanner.Plan(
            GoldenNightSummary.SiteFor(golden), GoldenNightSummary.NightFor(golden), GoldenTargetWindows.AllTargets(), thresholds: thresholds);
    }

    [Fact]
    [Trait("Requirement", "SET-001")]
    public void A_longer_shortest_window_drops_targets_that_are_up_for_less_and_never_adds_any()
    {
        var standard = Everything(null).Picks.ToDictionary(p => p.Target.Id, p => p.UsableHours);
        var strict = Everything(Thresholds.Default with { MinimumWindowMinutes = 600 }).Picks;

        Assert.All(strict, p => Assert.True(p.UsableHours <= standard[p.Target.Id] + 1e-9, p.Target.Id));
        Assert.Contains(strict, p => p.UsableHours == 0 && standard[p.Target.Id] > 0);    // up for less than ten hours: gone
        Assert.Contains(strict, p => p.UsableHours > 10);                                  // M81 is up for 11.56 h on this night and stays
    }

    [Fact]
    [Trait("Requirement", "SET-001")]
    public void The_Moon_thresholds_decide_what_it_blocks_for_broadband_in_both_directions()
    {
        var standard = Everything(null).Picks.ToDictionary(p => p.Target.Id, p => p.UsableHours);
        var never = Everything(Thresholds.Default with { MoonMinIlluminationPercent = 100, MoonAvoidanceAtFullDeg = 5, MoonAvoidanceWidthDays = 1 }).Picks;
        var always = Everything(Thresholds.Default with { MoonMinIlluminationPercent = 0, MoonAvoidanceAtFullDeg = 180, MoonAvoidanceWidthDays = 14 }).Picks;

        Assert.All(never, p => Assert.True(p.UsableHours >= standard[p.Target.Id] - 1e-9, p.Target.Id));
        Assert.All(always, p => Assert.True(p.UsableHours <= standard[p.Target.Id] + 1e-9, p.Target.Id));
        // Whatever the Moon does on this night, "never" costs no more than "always" for every target.
        Assert.All(never.Zip(always.OrderBy(a => never.ToList().FindIndex(n => n.Target.Id == a.Target.Id)), (n, a) => (n, a)).Where(t => t.n.Target.Id == t.a.Target.Id),
            t => Assert.True(t.n.UsableHours >= t.a.UsableHours - 1e-9));
    }

    private static Rig RigNine() =>
        new("main", new Scope("Refractor", 900, null),
            new Camera("Colour camera", 23.5, 15.7, 3.76, true, DarksSetting.None, 10, FlatOffsetCorrection.Synthetic),
            new[] { new Filter("L-Pro", FilterKind.Broadband) },
            HasRotator: true, Mount: "german-equatorial", FlatsMethod.Panel);

    [Fact]
    [Trait("Requirement", "SET-001")]
    public void The_framing_sizes_move_the_fit_and_the_mosaic_hint_and_the_overlap_changes_the_panels()
    {
        var golden = GoldenNightSummary.CaseFor("prague", "2026-01-15");
        FramingInfo Frame(double majorArcmin, Thresholds? t) => NightPlanner.Plan(
            GoldenNightSummary.SiteFor(golden), GoldenNightSummary.NightFor(golden),
            new[] { new Target("M81", 9.9258, 69.0653, Mode: ImagingMode.Narrowband, MajorAxisArcmin: majorArcmin) }, rig: RigNine(), thresholds: t).Picks[0].Framing!;

        // 36 arcmin on a 59.97 arcmin short side is 0.6: the best fit and no mosaic by default.
        Assert.Equal(1.0, Frame(36, null).Fit, 9);
        Assert.Equal(FramingHint.None, Frame(36, null).Hint);
        Assert.Equal(FramingHint.MosaicAvailable, Frame(36, Thresholds.Default with { MosaicAbove = 0.55 }).Hint);
        Assert.Equal((36 / 59.97 - 0.15) / (0.8 - 0.15), Frame(36, Thresholds.Default with { BestFitFrom = 0.8 }).Fit, 3);   // short side 59.97 arcmin (worked out with 2 atan(side / 2f))
        Assert.Equal(FramingHint.TooSmall, Frame(36, Thresholds.Default with { TooSmallBelow = 0.7, BestFitFrom = 0.9 }).Hint);

        var big = new Target("BIG", 1, 20, MajorAxisArcmin: 200);
        var tight = Mosaic.For(RigNine(), big)!;
        var wide = Mosaic.For(RigNine(), big, Thresholds.Default with { MosaicOverlapFraction = 0.5 })!;
        Assert.True(wide.Panels.Count > tight.Panels.Count);
        Assert.Equal(0.5, wide.OverlapFraction, 9);
    }

    [Fact]
    [Trait("Requirement", "SET-001")]
    public void The_backup_thresholds_change_who_qualifies()
    {
        Pick Make(string id, double raHours, double startMinutes, double minutes)
        {
            var dusk = new DateTime(2026, 10, 21, 17, 47, 0, DateTimeKind.Utc);
            var list = new List<UsableWindow> { new(dusk.AddMinutes(startMinutes), dusk.AddMinutes(startMinutes + minutes)) };
            return new Pick(
                new Target(id, raHours, 0), ImagingMode.Narrowband, list, minutes / 60.0, 80, "why", 0,
                null, false, null, Array.Empty<FilterSegment>(), null, null, Array.Empty<UsableWindow>());
        }

        var duskUtc = new DateTime(2026, 10, 21, 17, 47, 0, DateTimeKind.Utc);
        var primary = Make("A", 0, 0, 600);
        var near = Make("NEAR", 1, 0, 600);            // 15 degrees away
        var brief = Make("BRIEF", 6, 0, 45);           // 45 minutes at dusk

        Assert.Null(BackupTarget.Choose(new[] { primary, near }, primary, duskUtc));
        Assert.Equal("NEAR", BackupTarget.Choose(new[] { primary, near }, primary, duskUtc, Thresholds.Default with { BackupMinSeparationDeg = 10 })!.Target.Id);
        Assert.Null(BackupTarget.Choose(new[] { primary, brief }, primary, duskUtc));
        Assert.Equal("BRIEF", BackupTarget.Choose(new[] { primary, brief }, primary, duskUtc, Thresholds.Default with { BackupMinStartMinutes = 30 })!.Target.Id);
    }
}
