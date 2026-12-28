using Planner.Engine;

namespace Planner.Engine.Tests;

public class MosaicTests
{
    // Sensor 23.5 x 15.7 mm behind 900 mm: a panel is 1.4960 x 0.9995 degrees (89.76 x 59.97 arcminutes). With 20%
    // overlap neighbouring panels are 80% of a side apart: 71.81 arcminutes along the long side, 47.98 along the short.
    private static Rig RigWith(double focalLengthMm) =>
        new("main", new Scope("Refractor", focalLengthMm, null),
            new Camera("Colour camera", 23.5, 15.7, 3.76, true, DarksSetting.None, 10, FlatOffsetCorrection.Synthetic),
            new[] { new Filter("L-Pro", FilterKind.Broadband) },
            HasRotator: true, Mount: null, FlatsMethod.Panel);

    private static readonly Target Andromeda = new(
        "NGC0224", 0.712306, 41.2689, "M31", ImagingMode.Broadband,
        MajorAxisArcmin: 177.83, MinorAxisArcmin: 69.66, PositionAngleDeg: 35);

    private static Project MosaicProject(string targetId, FramingLock? lockOn = null, FramingMode mode = FramingMode.Mosaic) =>
        new("p", targetId, ProjectState.Active, null, mode, Array.Empty<HourGoal>(), Array.Empty<ProgressHours>(), lockOn);

    private static Pick PickFor(Target target, Rig? rig, Project? project)
    {
        var night = GoldenNightSummary.CaseFor("prague", "2026-10-21");
        return NightPlanner.Plan(
            GoldenNightSummary.SiteFor(night), GoldenNightSummary.NightFor(night), new[] { target },
            rig: rig, projects: project is null ? Array.Empty<Project>() : new[] { project }).Picks[0];
    }

    /// <summary>Great-circle distance between two panel centres, by the haversine formula.</summary>
    private static double SeparationDeg(MosaicPanel a, MosaicPanel b)
    {
        const double Rad = Math.PI / 180.0;
        double ra1 = a.RaHours * 15 * Rad, ra2 = b.RaHours * 15 * Rad, d1 = a.DecDeg * Rad, d2 = b.DecDeg * Rad;
        var h = Math.Pow(Math.Sin((d2 - d1) / 2), 2) + Math.Cos(d1) * Math.Cos(d2) * Math.Pow(Math.Sin((ra2 - ra1) / 2), 2);
        return 2 * Math.Asin(Math.Sqrt(h)) / Rad;
    }

    // ---- the panels ----------------------------------------------------------------------------------------------

    [Theory]
    //  major  minor   columns rows
    [InlineData(177.83, 69.66, 3, 2)]    // Andromeda: ceil((177.83 - 89.76) / 71.81) + 1 = 3, ceil((69.66 - 59.97) / 47.98) + 1 = 2
    [InlineData(200.0, 20.0, 3, 1)]
    [InlineData(95.0, 40.0, 2, 1)]       // just wider than one panel
    [InlineData(89.0, 59.0, 1, 1)]       // fits in one
    [InlineData(20.0, 15.0, 1, 1)]
    [InlineData(100.0, null, 2, 2)]      // no minor axis: assume the target is as wide as it is long
    [Trait("Requirement", "FRAME-004")]
    public void A_mosaic_has_enough_panels_to_cover_the_target(double major, double? minor, int columns, int rows)
    {
        var target = Andromeda with { MajorAxisArcmin = major, MinorAxisArcmin = minor };

        var mosaic = PickFor(target, RigWith(900), MosaicProject(target.Id)).Mosaic!;

        Assert.Equal(columns, mosaic.Columns);
        Assert.Equal(rows, mosaic.Rows);
        Assert.Equal(columns * rows, mosaic.Panels.Count);
        Assert.False(mosaic.Locked);
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void Neighbouring_panels_overlap_by_20_percent()
    {
        var mosaic = PickFor(Andromeda, RigWith(900), MosaicProject(Andromeda.Id)).Mosaic!;

        Assert.Equal(0.20, mosaic.OverlapFraction);
        Assert.InRange(mosaic.PanelWidthDeg, 1.4955, 1.4965);     // the literals are rounded to four decimals
        Assert.InRange(mosaic.PanelHeightDeg, 0.9990, 1.0000);
        var panel = (int column, int row) => mosaic.Panels.Single(p => p.Column == column && p.Row == row);

        // Along the long side: 80% of 1.4960 degrees; along the short side: 80% of 0.9995 degrees.
        Assert.Equal(0.8 * 1.4960, SeparationDeg(panel(0, 0), panel(1, 0)), 2);
        Assert.Equal(0.8 * 1.4960, SeparationDeg(panel(1, 1), panel(2, 1)), 2);
        Assert.Equal(0.8 * 0.9995, SeparationDeg(panel(0, 0), panel(0, 1)), 2);
        Assert.Equal(0.8 * 0.9995, SeparationDeg(panel(2, 0), panel(2, 1)), 2);
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void The_panels_cover_the_whole_target()
    {
        var mosaic = PickFor(Andromeda, RigWith(900), MosaicProject(Andromeda.Id)).Mosaic!;

        // Panel centres relative to the target centre, on the sky plane, then turned onto the target's own axes
        // (u along the major axis at position angle 35 degrees, v across it).
        const double Rad = Math.PI / 180.0;
        var pa = 35.0 * Rad;
        var offsets = mosaic.Panels.Select(p =>
        {
            var east = (p.RaHours - Andromeda.RaHours) * 15 * Math.Cos(Andromeda.DecDeg * Rad);
            var north = p.DecDeg - Andromeda.DecDeg;
            return (U: east * Math.Sin(pa) + north * Math.Cos(pa), V: east * Math.Cos(pa) - north * Math.Sin(pa));
        }).ToList();

        var halfMajor = 177.83 / 60 / 2;
        var halfMinor = 69.66 / 60 / 2;
        Assert.True(offsets.Min(o => o.U) - 1.4960 / 2 <= -halfMajor, "the first column reaches past one end");
        Assert.True(offsets.Max(o => o.U) + 1.4960 / 2 >= halfMajor, "the last column reaches past the other end");
        Assert.True(offsets.Min(o => o.V) - 0.9995 / 2 <= -halfMinor);
        Assert.True(offsets.Max(o => o.V) + 0.9995 / 2 >= halfMinor);

        // The grid is centred on the target. This test turns RA/Dec into east/north offsets with the flat-sky shortcut
        // (RA difference times cos Dec), which is off by a few hundredths of a degree this far from the centre.
        Assert.InRange(offsets.Average(o => o.U), -0.02, 0.02);
        Assert.InRange(offsets.Average(o => o.V), -0.02, 0.02);
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void A_target_that_fits_one_frame_gets_one_panel_centred_on_it()
    {
        var target = Andromeda with { MajorAxisArcmin = 20, MinorAxisArcmin = 15 };

        var panel = Assert.Single(PickFor(target, RigWith(900), MosaicProject(target.Id)).Mosaic!.Panels);

        Assert.Equal(target.RaHours, panel.RaHours, 9);
        Assert.Equal(target.DecDeg, panel.DecDeg, 9);
        Assert.Equal(35.0, panel.PositionAngleDeg, 9);
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void A_target_without_an_angle_is_framed_east_west_and_numbered_from_the_east_as_nina_does()
    {
        // NINA's Framing Assistant (owner's screenshot, 2026-11-03): 6252 x 4176 px of 3.76 um at 550 mm, 2 x 1 panels, 20 %
        // overlap, rotation 0, centred on 04:03:18 +36 24 56: panel 1 at 04:08:10 and panel 2 at 03:58:26, both at +36 24 56.
        var rig = new Rig("ed100", new Scope("Refractor", 550, null),
            new Camera("Mono camera", 6252 * 0.00376, 4176 * 0.00376, 3.76, false, DarksSetting.None, 10, FlatOffsetCorrection.Synthetic),
            new[] { new Filter("L-Extreme", FilterKind.Narrowband) }, HasRotator: false, Mount: null, FlatsMethod.Panel);
        var california = new Target("NGC1499", 4 + 3 / 60.0 + 18 / 3600.0, 36 + 24 / 60.0 + 56 / 3600.0, "California Nebula",
            ImagingMode.Narrowband, MajorAxisArcmin: 160, MinorAxisArcmin: 40);   // OpenNGC gives no position angle

        var mosaic = Mosaic.For(rig, california)!;

        Assert.Equal((2, 1), (mosaic.Columns, mosaic.Rows));
        Assert.Equal(90.0, mosaic.PositionAngleDeg, 9);                       // long side east-west, the frame of NINA's 0
        Assert.Equal(180.0, FramingRules.CameraAngleDeg(mosaic.PositionAngleDeg), 9);   // the same frame, half a turn on
        var hms = 1 / 3600.0;
        Assert.Equal(4 + 8 / 60.0 + 10 * hms, mosaic.Panels[0].RaHours, 3 * hms);    // panel 1 east, within 3 s of RA
        Assert.Equal(3 + 58 / 60.0 + 26 * hms, mosaic.Panels[1].RaHours, 3 * hms);   // panel 2 west
        // NINA keeps both on the centre's declination; the tangent plane puts them 22 arcseconds south of it, well inside a plate solve.
        Assert.All(mosaic.Panels, p => Assert.Equal(california.DecDeg, p.DecDeg, 30 / 3600.0));
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void Panels_are_numbered_in_a_snake_so_each_next_panel_is_a_neighbour()
    {
        var mosaic = PickFor(Andromeda, RigWith(900), MosaicProject(Andromeda.Id)).Mosaic!;

        Assert.Equal(Enumerable.Range(1, 6), mosaic.Panels.Select(p => p.Index));
        for (var i = 1; i < mosaic.Panels.Count; i++)
        {
            var step = Math.Abs(mosaic.Panels[i].Column - mosaic.Panels[i - 1].Column) + Math.Abs(mosaic.Panels[i].Row - mosaic.Panels[i - 1].Row);
            Assert.Equal(1, step);
        }

        Assert.Equal(new[] { 0, 1, 2 }, mosaic.Panels.Where(p => p.Row == 0).Select(p => p.Column));
        Assert.Equal(new[] { 2, 1, 0 }, mosaic.Panels.Where(p => p.Row == 1).Select(p => p.Column));
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void Every_panel_carries_the_targets_sky_position_angle()
    {
        var mosaic = PickFor(Andromeda, RigWith(900), MosaicProject(Andromeda.Id)).Mosaic!;

        Assert.Equal(35.0, mosaic.PositionAngleDeg);
        Assert.All(mosaic.Panels, p => Assert.Equal(35.0, p.PositionAngleDeg));
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void There_is_no_mosaic_without_the_mosaic_mode_a_rig_or_a_known_size()
    {
        Assert.Null(PickFor(Andromeda, RigWith(900), MosaicProject(Andromeda.Id, mode: FramingMode.SingleFrame)).Mosaic);
        Assert.Null(PickFor(Andromeda, RigWith(900), project: null).Mosaic);
        Assert.Null(PickFor(Andromeda, rig: null, MosaicProject(Andromeda.Id)).Mosaic);
        Assert.Null(PickFor(Andromeda with { MajorAxisArcmin = null }, RigWith(900), MosaicProject(Andromeda.Id)).Mosaic);
    }

    // ---- the framing lock ----------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void A_mosaic_can_be_locked_and_the_lock_keeps_its_panels_when_the_rig_changes()
    {
        var computed = PickFor(Andromeda, RigWith(900), MosaicProject(Andromeda.Id)).Mosaic!;
        var lockOn = computed.ToLock(new DateOnly(2026, 10, 21));

        // A shorter focal length would give bigger panels and a different grid, but the lock stands.
        var locked = PickFor(Andromeda, RigWith(500), MosaicProject(Andromeda.Id, lockOn)).Mosaic!;

        Assert.True(locked.Locked);
        Assert.Equal(computed.Columns, locked.Columns);
        Assert.Equal(computed.Rows, locked.Rows);
        Assert.Equal(computed.PanelWidthDeg, locked.PanelWidthDeg, 9);
        Assert.Equal(
            computed.Panels.Select(p => (p.Index, p.Column, p.Row, Math.Round(p.RaHours, 9), Math.Round(p.DecDeg, 9))),
            locked.Panels.Select(p => (p.Index, p.Column, p.Row, Math.Round(p.RaHours, 9), Math.Round(p.DecDeg, 9))));
        Assert.NotEqual(computed.Columns * computed.Rows,
            PickFor(Andromeda, RigWith(500), MosaicProject(Andromeda.Id)).Mosaic!.Panels.Count);   // unlocked it does change
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void A_lock_holds_the_centre_angle_overlap_grid_and_panel_size()
    {
        var computed = PickFor(Andromeda, RigWith(900), MosaicProject(Andromeda.Id)).Mosaic!;

        var lockOn = computed.ToLock(new DateOnly(2026, 10, 21));

        Assert.Equal(new DateOnly(2026, 10, 21), lockOn.LockedOn);
        Assert.Equal(Andromeda.RaHours, lockOn.CenterRaHours, 9);
        Assert.Equal(Andromeda.DecDeg, lockOn.CenterDecDeg, 9);
        Assert.Equal(35.0, lockOn.PositionAngleDeg);
        Assert.Equal((3, 2), (lockOn.Columns, lockOn.Rows));
        Assert.Equal(0.20, lockOn.OverlapFraction);
        Assert.Equal(computed.PanelWidthDeg, lockOn.PanelWidthDeg, 9);
        Assert.Equal(computed.PanelHeightDeg, lockOn.PanelHeightDeg, 9);
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void A_lock_on_a_single_frame_project_is_ignored()
    {
        var lockOn = PickFor(Andromeda, RigWith(900), MosaicProject(Andromeda.Id)).Mosaic!.ToLock(new DateOnly(2026, 10, 21));

        Assert.Null(PickFor(Andromeda, RigWith(900), MosaicProject(Andromeda.Id, lockOn, FramingMode.SingleFrame)).Mosaic);
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void A_locked_mosaic_needs_neither_a_rig_nor_the_catalogue_size()
    {
        var lockOn = PickFor(Andromeda, RigWith(900), MosaicProject(Andromeda.Id)).Mosaic!.ToLock(new DateOnly(2026, 10, 21));
        var unsized = Andromeda with { MajorAxisArcmin = null, MinorAxisArcmin = null };

        var mosaic = PickFor(unsized, rig: null, MosaicProject(Andromeda.Id, lockOn)).Mosaic!;

        Assert.True(mosaic.Locked);
        Assert.Equal(6, mosaic.Panels.Count);
    }
}
