using Planner.Engine;

namespace Planner.Engine.Tests;

/// <summary>The usable limit (#244): the higher of the Site's Horizon and the floor; the flat minimum altitude without a Horizon.</summary>
public class UsableLimitTests
{
    private static readonly DateOnly Night = new(2026, 3, 1);

    private static Site Prague(double minimum = 30, params Horizon[] horizons) =>
        new("prague", 50.0755, 14.4378, 250, "Europe/Prague", minimum, Horizons: horizons.Length == 0 ? null : horizons);

    private static Horizon Low => new(new DateOnly(2026, 1, 1), new[] { new HorizonPoint(0, 3), new HorizonPoint(180, 40) });

    [Fact]
    [Trait("Requirement", "PICK-006")]
    public void The_limit_is_the_higher_of_the_horizon_and_the_floor()
    {
        var limit = UsableLimit.For(Prague(30, Low), Night, Thresholds.Default);

        Assert.Equal(20, Thresholds.Default.HorizonFloorDeg);
        Assert.Equal(20, limit.AltitudeAt(0));          // the Horizon is 3 degrees there: the floor wins
        Assert.Equal(40, limit.AltitudeAt(180));        // the Horizon is higher: it wins
        Assert.Equal(21.5, limit.AltitudeAt(90));       // the Horizon interpolates to 21.5 here, over the floor
        Assert.False(limit.IsFlat);
    }

    [Fact]
    [Trait("Requirement", "PICK-006")]
    public void The_floor_comes_from_the_thresholds()
    {
        var limit = UsableLimit.For(Prague(30, Low), Night, Thresholds.Default with { HorizonFloorDeg = 10 });

        Assert.Equal(10, limit.AltitudeAt(0));
    }

    [Fact]
    [Trait("Requirement", "PICK-006")]
    public void Without_a_horizon_the_flat_minimum_is_the_limit_and_the_floor_does_not_apply()
    {
        var limit = UsableLimit.For(Prague(10), Night, Thresholds.Default);

        Assert.True(limit.IsFlat);
        Assert.Equal(10, limit.AltitudeAt(0));
        Assert.Equal(10, limit.AltitudeAt(200));
    }

    [Fact]
    [Trait("Requirement", "PICK-006")]
    public void Before_the_horizon_takes_effect_the_flat_minimum_is_the_limit()
    {
        var limit = UsableLimit.For(Prague(30, Low), new DateOnly(2025, 12, 31), Thresholds.Default);

        Assert.True(limit.IsFlat);
        Assert.Equal(30, limit.AltitudeAt(0));
    }

    [Fact]
    [Trait("Requirement", "PICK-006")]
    public void The_floor_is_a_setting_with_a_range()
    {
        var spec = ThresholdCatalogue.All.Single(s => s.Key == "horizonFloorDeg");

        Assert.Equal(20, spec.DefaultValue);
        Assert.Equal(0, spec.Min);
        Assert.Equal(60, spec.Max);
        Assert.Equal(15, spec.Get(spec.With(Thresholds.Default, 15)));
    }

    [Fact]
    [Trait("Requirement", "PICK-006")]
    public void A_low_horizon_counts_no_hours_under_the_floor()
    {
        var nightCase = GoldenNightSummary.CaseFor("tenerife", "2026-03-20");
        var m13 = GoldenTargetWindows.AllTargets().Single(t => t.Id == "M13");
        var site = GoldenNightSummary.SiteFor(nightCase);
        var night = GoldenNightSummary.NightFor(nightCase);
        var constant3 = new Horizon(new DateOnly(2026, 1, 1), new[] { new HorizonPoint(0, 3), new HorizonPoint(180, 3) });

        var withLowHorizon = NightPlanner.Plan(site with { Horizons = new[] { constant3 } }, night, new[] { m13 }).Picks.Single();
        var withFlat20 = NightPlanner.Plan(site with { MinAltitudeDeg = 20 }, night, new[] { m13 }).Picks.Single();
        var withNoFloor = NightPlanner.Plan(site with { Horizons = new[] { constant3 } }, night, new[] { m13 },
            thresholds: Thresholds.Default with { HorizonFloorDeg = 0 }).Picks.Single();
        var withFlat3 = NightPlanner.Plan(site with { MinAltitudeDeg = 3 }, night, new[] { m13 }).Picks.Single();

        Assert.Equal(withFlat20.UsableHours, withLowHorizon.UsableHours, 6);
        Assert.Equal(withFlat3.UsableHours, withNoFloor.UsableHours, 6);
        Assert.True(withNoFloor.UsableHours > withLowHorizon.UsableHours);
        // The chart's limit line is the limit in effect, never under the floor.
        Assert.All(withLowHorizon.Sky!.LimitDeg, l => Assert.Equal(20, l, 6));
    }

    [Fact]
    [Trait("Requirement", "PICK-006")]
    public void The_site_page_limit_follows_the_floor()
    {
        var site = Prague(30, Low);

        Assert.Equal(20, SiteSky.LimitAt(site, Night, 0, Thresholds.Default));
        Assert.Equal(3, SiteSky.LimitAt(site, Night, 0, Thresholds.Default with { HorizonFloorDeg = 0 }));
        Assert.True(SiteSky.OpenFraction(site, Night, Thresholds.Default) < SiteSky.OpenFraction(site, Night, Thresholds.Default with { HorizonFloorDeg = 0 }));
    }

    [Fact]
    [Trait("Requirement", "CAT-006")]
    public void A_smart_telescopes_minimum_altitude_raises_the_limit_everywhere_while_its_Rig_is_in_use()
    {
        var device = new Rig("seestar", new Scope("S", 250, null), new Camera("S", 5.6, 3.2, 2.9, false, DarksSetting.None, 10, FlatOffsetCorrection.Synthetic),
            new[] { new Filter("No filter", FilterKind.Broadband) }, false, null, FlatsMethod.Sky, Device: new SmartTelescope("S", 35, SmartMount.AltAz));
        var plain = device with { Device = null };

        Assert.Equal(35, UsableLimit.For(Prague(30).For(device), Night).AltitudeAt(0));
        Assert.Equal(30, UsableLimit.For(Prague(30).For(plain), Night).AltitudeAt(0));
        Assert.Equal(40, UsableLimit.For(Prague(40).For(device), Night).AltitudeAt(0));   // the higher of the two wins
        var withHorizon = UsableLimit.For(Prague(30, Low).For(device), Night, Thresholds.Default);
        Assert.Equal(35, withHorizon.AltitudeAt(0));     // over the floor of 20
        Assert.Equal(40, withHorizon.AltitudeAt(180));   // the Horizon is higher there
        Assert.Null(Prague(30).For(device with { Device = new SmartTelescope("S", null, SmartMount.AltAz) }).EquipmentMinAltitudeDeg);   // none stated: the Site's own
    }
}
