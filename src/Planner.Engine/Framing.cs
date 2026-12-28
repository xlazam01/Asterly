namespace Planner.Engine;

public enum FramingHint { None, TooSmall, MosaicAvailable }

/// <summary>
/// How a target sits in the sensor for a single frame. SizeRatio is the target's major axis over the sensor's short
/// side; Fit is 0 to 1 and feeds the Score. PositionAngleDeg is the sky position angle (north through east, folded
/// into 0 to 180) of the sensor's long side so that it lies along the target's major axis. There is no rotator offset
/// or mechanical angle here: plate solving on the station handles the rotator (ADR 0002).
/// </summary>
public sealed record FramingInfo(
    double FovWidthDeg,
    double FovHeightDeg,
    double SizeRatio,
    double Fit,
    FramingHint Hint,
    double PositionAngleDeg);

/// <summary>The v1 framing thresholds, kept in one place (docs/v1-thresholds.md). Not user-editable in v1.</summary>
public static class FramingRules
{
    /// <summary>At or above this share of the short side the fit is full; it falls linearly to 0 at TooSmallBelow.</summary>
    public const double BestFitFrom = 0.40;

    /// <summary>
    /// The camera angle, the station-neutral angle of a frame (#340): the direction the camera's up side points, east of north,
    /// 0 up to 360; with the long side horizontal at angle 0 it lies east-west. Asterly's framing angle is that of the long side, so
    /// the camera angle is a quarter turn on from it. NINA writes it as its camera angle (its own Framing Assistant saved 125 for
    /// M31 framed along its major axis at about 35) and Polaris as its rotation, so both exports take this number as it is.
    /// </summary>
    public static double CameraAngleDeg(double longSidePositionAngleDeg) =>
        (((longSidePositionAngleDeg + 90.0) % 360.0) + 360.0) % 360.0;

    /// <summary>
    /// #295: the long side's angle when the catalogue gives none (the California Nebula in OpenNGC): east-west, the frame NINA's
    /// Framing Assistant starts from, rather than north-south. Asterly writes its camera angle as 180 (the long side's 90 plus 90),
    /// the same frame as NINA's 0 turned half a turn, so the flip orientations for flats stay as they were.
    /// </summary>
    public const double UnknownLongSideDeg = 90.0;

    /// <summary>The long side's angle (0 up to 180) for a camera angle: the reverse of CameraAngleDeg, a half turn being the same frame.</summary>
    public static double LongSideDeg(double cameraAngleDeg) => (((cameraAngleDeg - 90.0) % 180.0) + 180.0) % 180.0;

    /// <summary>Under this share of the short side a target is "too small" (and the fit is 0 at or below it).</summary>
    public const double TooSmallBelow = 0.15;

    /// <summary>Over this share of the short side a single frame is not enough: a mosaic is available.</summary>
    public const double MosaicAbove = 1.0;

    /// <summary>
    /// The fit given to a target whose size is not in the catalogue when a Rig is in use, so that it is scored on the
    /// same scale as the rest instead of tying with a perfectly framed target.
    /// </summary>
    public const double UnknownSizeFit = 0.5;
}

public static class FieldOfView
{
    private const double Degrees = Math.PI / 180.0;

    /// <summary>The sky covered by the sensor, in degrees: 2 atan(side / 2f) with f the focal length after any reducer.</summary>
    public static (double WidthDeg, double HeightDeg) For(Rig rig)
    {
        var focalLength = rig.Scope.FocalLengthMm * (rig.Scope.ReducerFactor ?? 1.0);
        return (Side(rig.Camera.SensorWidthMm, focalLength), Side(rig.Camera.SensorHeightMm, focalLength));
    }

    /// <summary>The sky one sensor side covers, in degrees, behind the given focal length (after any reducer).</summary>
    public static double Side(double sensorMm, double focalLengthMm) =>
        2.0 * Math.Atan(sensorMm / (2.0 * focalLengthMm)) / Degrees;
}

public enum SamplingVerdict
{
    Oversampled,
    Matched,
    Undersampled,
}

/// <summary>
/// How finely the Rig's pixels cut the sky (#137): the pixel scale in arcseconds per pixel, and a rule of thumb against typical seeing,
/// not tonight's measured seeing. Pixels finer than a third of the best typical seeing are oversampled; coarser than half of the worst
/// are undersampled (docs/v1-thresholds.md, Framing).
/// </summary>
public static class Sampling
{
    /// <summary>The seeing a site in central Europe usually has, in arcseconds (full width at half maximum of a star).</summary>
    public const double TypicalSeeingBestArcsec = 2.0, TypicalSeeingWorstArcsec = 3.0;

    private const double ArcsecPerRadian = 206_264.806;

    /// <summary>Arcseconds of sky per pixel: pixel size over the focal length after any reducer.</summary>
    public static double ArcsecPerPixel(double pixelSizeUm, double focalLengthMm, double? reducerFactor = null) =>
        ArcsecPerRadian * (pixelSizeUm / 1000.0) / (focalLengthMm * (reducerFactor ?? 1.0));

    public static double ArcsecPerPixel(Rig rig) => ArcsecPerPixel(rig.Camera.PixelSizeUm, rig.Scope.FocalLengthMm, rig.Scope.ReducerFactor);

    public static SamplingVerdict Verdict(double arcsecPerPixel) =>
        arcsecPerPixel < TypicalSeeingBestArcsec / 3.0 ? SamplingVerdict.Oversampled
        : arcsecPerPixel > TypicalSeeingWorstArcsec / 2.0 ? SamplingVerdict.Undersampled
        : SamplingVerdict.Matched;

    /// <summary>"0.86″/px, matched to typical seeing of 2″ to 3″": the line Frame and the Rig editor show.</summary>
    public static string Line(double arcsecPerPixel)
    {
        var scale = arcsecPerPixel.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
        var seeing = $"typical seeing of {TypicalSeeingBestArcsec:0}″ to {TypicalSeeingWorstArcsec:0}″";
        return Verdict(arcsecPerPixel) switch
        {
            SamplingVerdict.Oversampled => $"{scale}″/px, oversampled for {seeing}: finer pixels than the seeing resolves (binning 2x2 helps)",
            SamplingVerdict.Undersampled => $"{scale}″/px, undersampled for {seeing}: stars may look square; dithering helps",
            _ => $"{scale}″/px, matched to {seeing}",
        };
    }
}

internal static class Framing
{
    /// <summary>Null when the target's size is not known: it then neither gains nor loses Score.</summary>
    public static FramingInfo? For(Rig rig, Target target, Thresholds? thresholds = null)
    {
        var t = thresholds ?? Thresholds.Default;
        if (target.MajorAxisArcmin is not { } majorArcmin || majorArcmin <= 0)
            return null;

        var (width, height) = FieldOfView.For(rig);

        var shortSideArcmin = Math.Min(width, height) * 60.0;
        var ratio = majorArcmin / shortSideArcmin;

        var fit = Math.Clamp(
            (ratio - t.TooSmallBelow) / (t.BestFitFrom - t.TooSmallBelow), 0.0, 1.0);
        var hint = ratio < t.TooSmallBelow ? FramingHint.TooSmall
            : ratio > t.MosaicAbove ? FramingHint.MosaicAvailable
            : FramingHint.None;

        return new FramingInfo(width, height, ratio, fit, hint, FoldedAngle(target.PositionAngleDeg ?? FramingRules.UnknownLongSideDeg));
    }

    private static double FoldedAngle(double degrees) => ((degrees % 180.0) + 180.0) % 180.0;
}

