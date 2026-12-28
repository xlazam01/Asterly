using System.Text.Json;
using Planner.Engine;

namespace Planner.Engine.Tests;

public sealed record GoldenFrameOffset(
    string Id, double RaHours, double DecDeg, double EastArcmin, double NorthArcmin, double CentreRaHours, double CentreDecDeg)
{
    public override string ToString() => $"{Id} {EastArcmin}E {NorthArcmin}N";
}

public class FramePlacementTests
{
    private static readonly Rig Rig =
        new("main", new Scope("Refractor", 900, null),
            new Camera("Colour camera", 23.5, 15.7, 3.76, true, DarksSetting.None, 10, FlatOffsetCorrection.Synthetic),
            new[] { new Filter("L-Pro", FilterKind.Broadband) },
            HasRotator: true, Mount: null, FlatsMethod.Panel);

    private static readonly Target Andromeda = new(
        "NGC0224", 0.712306, 41.2689, "M31", ImagingMode.Broadband,
        MajorAxisArcmin: 177.83, MinorAxisArcmin: 69.66, PositionAngleDeg: 35);

    private static Project ProjectWith(FramePlacement? placement, FramingMode mode = FramingMode.SingleFrame) =>
        new("p", Andromeda.Id, ProjectState.Active, null, mode, Array.Empty<HourGoal>(), Array.Empty<ProgressHours>(), Placement: placement);

    private static Pick PickFor(Project? project)
    {
        var night = GoldenNightSummary.CaseFor("prague", "2026-10-21");
        return NightPlanner.Plan(
            GoldenNightSummary.SiteFor(night), GoldenNightSummary.NightFor(night), new[] { Andromeda },
            rig: Rig, projects: project is null ? Array.Empty<Project>() : new[] { project }).Picks[0];
    }

    public static IEnumerable<object[]> Offsets() =>
        JsonSerializer.Deserialize<GoldenFrameOffset[]>(
                File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "golden", "frame_offsets.json")),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!
            .Select(c => new object[] { c });

    [Theory]
    [MemberData(nameof(Offsets))]
    [Trait("Requirement", "FRAME-007")]
    public void A_centre_offset_lands_where_Astropy_puts_it(GoldenFrameOffset golden)
    {
        var target = new Target(golden.Id, golden.RaHours, golden.DecDeg, golden.Id, ImagingMode.Broadband);

        var (ra, dec) = FrameAim.Offset(target, golden.EastArcmin, golden.NorthArcmin);

        // A thousandth of an arcsecond in declination, and the same on the sky in right ascension.
        Assert.Equal(golden.CentreDecDeg, dec, 1e-6);
        var raDiff = (ra - golden.CentreRaHours + 12.0) % 24.0 - 12.0;
        Assert.InRange(Math.Abs(raDiff * 15.0 * Math.Cos(golden.CentreDecDeg * Math.PI / 180.0)), 0.0, 1e-6);
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public void Without_a_placement_the_frame_is_the_computed_one()
    {
        var pick = PickFor(ProjectWith(null));

        Assert.Null(pick.Placement);
        Assert.Equal((Andromeda.RaHours, Andromeda.DecDeg), FrameAim.Centre(pick));
        // The catalogue's 35 degrees for the long side: NINA's camera angle is a quarter turn on (#59).
        Assert.Equal(125.0, FrameAim.CameraAngleDeg(pick), 9);
        Assert.Equal(125.0, FrameAim.ComputedCameraAngleDeg(pick), 9);
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public void A_placement_on_a_single_frame_project_moves_and_turns_the_frame()
    {
        var placement = new FramePlacement(-12.5, 20.0, 300.0);

        var pick = PickFor(ProjectWith(placement));

        Assert.Equal(placement, pick.Placement);
        Assert.Equal(FrameAim.Offset(Andromeda, -12.5, 20.0), FrameAim.Centre(pick));
        Assert.Equal(300.0, FrameAim.CameraAngleDeg(pick), 9);
        // The computed angle stays known, so the screen can offer to go back to it.
        Assert.Equal(125.0, FrameAim.ComputedCameraAngleDeg(pick), 9);
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public void A_placement_never_changes_the_score()
    {
        var plain = PickFor(ProjectWith(null));
        var placed = PickFor(ProjectWith(new FramePlacement(40.0, -30.0, 10.0)));

        Assert.Equal(plain.Score, placed.Score);
        Assert.Equal(plain.Framing, placed.Framing);
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public void A_mosaic_project_keeps_its_panels_and_ignores_a_placement()
    {
        var pick = PickFor(ProjectWith(new FramePlacement(40.0, -30.0, 10.0), FramingMode.Mosaic));

        Assert.Null(pick.Placement);
        Assert.NotNull(pick.Mosaic);
    }

    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(359.6, 359.6)]
    [InlineData(360.0, 0.0)]
    [InlineData(-90.0, 270.0)]
    [InlineData(725.0, 5.0)]
    [Trait("Requirement", "FRAME-007")]
    public void A_camera_angle_is_kept_from_0_up_to_360(double given, double kept) =>
        Assert.Equal(kept, FramePlacement.NormaliseAngle(given), 9);
}
