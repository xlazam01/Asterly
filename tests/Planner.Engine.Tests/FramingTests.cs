using Planner.Engine;

namespace Planner.Engine.Tests;

public class FramingTests
{
    // Sensor 23.5 x 15.7 mm behind 900 mm: field of view 1.4960 x 0.9995 degrees (worked out with 2 atan(side / 2f)).
    // The short side is 0.9995 degrees = 59.97 arcminutes.
    private static Rig RigWith(double focalLengthMm, double? reducer = null) =>
        new("main",
            new Scope("Refractor", focalLengthMm, reducer),
            new Camera("Colour camera", 23.5, 15.7, 3.76, true, DarksSetting.None, 10, FlatOffsetCorrection.Synthetic),
            new[] { new Filter("L-Pro", FilterKind.Broadband) },
            HasRotator: true, Mount: "german-equatorial", FlatsMethod.Panel);

    private static readonly Target M81 = new("M81", 9.9258, 69.0653, Mode: ImagingMode.Narrowband);

    private static Pick PickFor(Target target, Rig? rig)
    {
        var night = GoldenNightSummary.CaseFor("prague", "2026-01-15");   // M81 is up for 11.56 h: the hours part is full
        return NightPlanner.Plan(
            GoldenNightSummary.SiteFor(night), GoldenNightSummary.NightFor(night), new[] { target }, rig: rig).Picks[0];
    }

    [Theory]
    [InlineData(125.0, 35.0)]
    [InlineData(0.0, 90.0)]
    [InlineData(180.0, 90.0)]
    [InlineData(90.0, 0.0)]
    [InlineData(300.0, 30.0)]
    public void The_long_side_angle_for_a_camera_angle_is_the_reverse_folded_into_0_to_180(double camera, double longSide)
    {
        Assert.Equal(longSide, FramingRules.LongSideDeg(camera), 9);
        Assert.Equal(camera % 180.0, FramingRules.CameraAngleDeg(FramingRules.LongSideDeg(camera)) % 180.0, 9);
    }

    [Theory]
    [InlineData(900.0, null, 1.4960, 0.9995)]
    [InlineData(720.0, null, 1.8699, 1.2493)]
    [InlineData(900.0, 0.8, 1.8699, 1.2493)]   // a 0.8 reducer on 900 mm is the same as 720 mm
    [Trait("Requirement", "FRAME-001")]
    public void Field_of_view_is_computed_from_the_rig(double focalLength, double? reducer, double width, double height)
    {
        var framing = PickFor(M81 with { MajorAxisArcmin = 20 }, RigWith(focalLength, reducer)).Framing!;

        // The literals are rounded to four decimals.
        Assert.InRange(framing.FovWidthDeg, width - 0.0006, width + 0.0006);
        Assert.InRange(framing.FovHeightDeg, height - 0.0006, height + 0.0006);
    }

    [Theory]
    //  major axis (arcmin)  ratio to the short side   fit     hint
    [InlineData(6.0, 0.100, 0.00, FramingHint.TooSmall)]        // under 15%: too small, fit 0
    [InlineData(12.0, 0.200, 0.20, FramingHint.None)]           // between 15% and 40%: fit rises with size
    [InlineData(24.0, 0.400, 1.00, FramingHint.None)]           // 40% to 80% is the best fit
    [InlineData(36.0, 0.600, 1.00, FramingHint.None)]
    [InlineData(48.0, 0.800, 1.00, FramingHint.None)]
    [InlineData(54.0, 0.900, 1.00, FramingHint.None)]           // over 80%: not penalised
    [InlineData(72.0, 1.200, 1.00, FramingHint.MosaicAvailable)] // over 100%: single frame is not enough
    [InlineData(177.83, 2.965, 1.00, FramingHint.MosaicAvailable)] // Andromeda Galaxy
    [Trait("Requirement", "FRAME-002")]
    [Trait("Requirement", "FRAME-003")]
    public void Size_against_the_short_side_decides_fit_and_hint(
        double majorAxisArcmin, double expectedRatio, double expectedFit, FramingHint expectedHint)
    {
        var framing = PickFor(M81 with { MajorAxisArcmin = majorAxisArcmin }, RigWith(900)).Framing!;

        Assert.InRange(framing.SizeRatio, expectedRatio - 0.002, expectedRatio + 0.002);
        Assert.Equal(expectedFit, framing.Fit, 2);
        Assert.Equal(expectedHint, framing.Hint);
    }

    [Fact]
    [Trait("Requirement", "FRAME-002")]
    public void A_target_under_15_percent_of_the_short_side_loses_score_and_an_oversize_one_loses_a_little()
    {
        var rig = RigWith(900);
        var wellFramed = PickFor(M81 with { MajorAxisArcmin = 30 }, rig);
        var tooSmall = PickFor(M81 with { MajorAxisArcmin = 5 }, rig);
        var oversize = PickFor(M81 with { MajorAxisArcmin = 178 }, rig);

        // M81 has 12.86 h usable in the nautical dark (golden data, #243): 12 h or more gives the full hours part, 1.
        Assert.Equal(80.0, wellFramed.Score, 1);                         // 80 x (0.70 x 1 + 0.30 x 1)
        Assert.Equal(56.0, tooSmall.Score, 1);                           // fit 0 costs the 30% framing weight: 80 x 0.70 x 1
        Assert.Equal(76.4, oversize.Score, 1);                           // a mosaic counts 0.85 of the fit: 80 x (0.70 x 1 + 0.30 x 0.85)
        Assert.Equal(FramingHint.TooSmall, tooSmall.Framing!.Hint);
    }

    [Fact]
    [Trait("Requirement", "FRAME-002")]
    public void The_why_line_gains_the_framing_fit()
    {
        var pick = PickFor(M81 with { MajorAxisArcmin = 12 }, RigWith(900));

        Assert.Equal("12.9 h usable, narrowband, framing fit 20%", pick.Why);
    }

    [Fact]
    [Trait("Requirement", "FRAME-002")]
    public void A_target_with_no_known_size_has_no_framing_and_a_neutral_fit_of_one_half()
    {
        // Scored on the same scale as the rest: 80 x (0.70 x 1 + 0.30 x 0.5) = 68.0, below a well-framed target's 80.
        var pick = PickFor(M81, RigWith(900));

        Assert.Null(pick.Framing);
        Assert.Equal(68.0, pick.Score, 2);
        Assert.Equal("12.9 h usable, narrowband, size unknown", pick.Why);
    }

    [Fact]
    [Trait("Requirement", "FRAME-001")]
    public void Without_a_rig_there_is_no_framing_and_the_score_rests_on_hours_alone()
    {
        var pick = PickFor(M81 with { MajorAxisArcmin = 20 }, rig: null);

        Assert.Null(pick.Framing);
        Assert.Equal(80.0, pick.Score, 1);                               // 80 x 1
        Assert.Equal("12.9 h usable, narrowband", pick.Why);
    }

    [Theory]
    [InlineData(35.0, 35.0)]
    [InlineData(215.0, 35.0)]   // an axis points both ways: 215 is the same orientation as 35
    [InlineData(180.0, 0.0)]
    [InlineData(0.0, 0.0)]
    [InlineData(null, 90.0)]    // no catalogue angle: long side east-west, the frame NINA starts from (#295)
    [Trait("Requirement", "FRAME-005")]
    public void The_sky_position_angle_is_the_targets_major_axis_angle_folded_into_0_to_180(
        double? targetPositionAngle, double expected)
    {
        var target = M81 with { MajorAxisArcmin = 20, PositionAngleDeg = targetPositionAngle };

        var framing = PickFor(target, RigWith(900)).Framing!;

        Assert.Equal(expected, framing.PositionAngleDeg, 6);
    }

    [Fact]
    [Trait("Requirement", "FRAME-005")]
    public void The_framing_has_no_rotator_offset_or_mechanical_angle_in_v1()
    {
        var names = typeof(FramingInfo).GetProperties().Select(p => p.Name).ToList();

        Assert.DoesNotContain(names, n => n.Contains("Mechanical", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, n => n.Contains("RotatorOffset", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    [Trait("Requirement", "FRAME-002")]
    public void The_moon_itself_is_framed_by_its_average_size()
    {
        var december = GoldenNightSummary.CaseFor("prague", "2026-12-21");
        var plan = NightPlanner.Plan(
            GoldenNightSummary.SiteFor(december), GoldenNightSummary.NightFor(december), new[] { Target.Moon }, rig: RigWith(900));

        var framing = plan.Picks[0].Framing!;
        Assert.Equal(31.1 / 59.97, framing.SizeRatio, 3);   // about half the short side
        Assert.Equal(1.0, framing.Fit, 6);
    }

    [Theory]
    [Trait("Requirement", "FRAME-005")]
    [InlineData(35, 125)]     // M31: NINA's Framing Assistant saved 125 with the long side along the galaxy (owner's check, 2026-10-21)
    [InlineData(0, 90)]
    [InlineData(90, 180)]
    [InlineData(120, 210)]
    [InlineData(179, 269)]
    public void The_camera_angle_NINA_wants_is_the_long_side_angle_plus_a_quarter_turn(double longSide, double expected)
    {
        Assert.Equal(expected, FramingRules.CameraAngleDeg(longSide), 9);
    }

    // Pixel scale = 206264.806 x pixel (mm) / focal length (mm): 3.76 um behind 900 mm is 0.8617 arcsec per pixel; behind 600 mm 1.2926.
    [Theory]
    [InlineData(900.0, null, 0.8617)]
    [InlineData(600.0, null, 1.2926)]
    [InlineData(900.0, 0.8, 1.0772)]   // a 0.8 reducer makes the pixels cover more sky
    [Trait("Requirement", "FRAME-001")]
    public void Pixel_scale_is_computed_from_the_rig(double focalLength, double? reducer, double expected)
    {
        Assert.Equal(expected, Sampling.ArcsecPerPixel(RigWith(focalLength, reducer)), 4);
    }

    // Typical seeing 2 to 3 arcsec: finer than 2/3 = 0.667 arcsec per pixel is oversampled, coarser than 3/2 = 1.5 is undersampled.
    [Theory]
    [InlineData(0.50, SamplingVerdict.Oversampled)]
    [InlineData(0.67, SamplingVerdict.Matched)]
    [InlineData(1.29, SamplingVerdict.Matched)]
    [InlineData(1.50, SamplingVerdict.Matched)]
    [InlineData(1.51, SamplingVerdict.Undersampled)]
    [InlineData(3.50, SamplingVerdict.Undersampled)]
    [Trait("Requirement", "FRAME-001")]
    public void Sampling_is_judged_against_typical_seeing(double arcsecPerPixel, SamplingVerdict expected)
    {
        Assert.Equal(expected, Sampling.Verdict(arcsecPerPixel));
    }

    [Fact]
    [Trait("Requirement", "FRAME-001")]
    public void The_sampling_line_says_the_scale_the_verdict_and_the_seeing_it_assumes()
    {
        Assert.Equal("1.29″/px, matched to typical seeing of 2″ to 3″", Sampling.Line(1.2926));
        Assert.StartsWith("0.40″/px, oversampled for typical seeing of 2″ to 3″", Sampling.Line(0.4));
        Assert.StartsWith("2.10″/px, undersampled for typical seeing of 2″ to 3″", Sampling.Line(2.1));
    }
}