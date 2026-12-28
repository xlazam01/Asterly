namespace Planner.Engine;

/// <summary>
/// A single frame placed and turned by hand (#58, FRAME-007). The centre is an offset from the target, east and north in
/// arcminutes on the plane tangent to the sky at the target; CameraAngleDeg is the camera angle (the direction the
/// camera's up side points, east of north, 0 up to 360; see FramingRules.CameraAngleDeg), the number either station's export writes.
/// Stored with the Project as a manual value (DATA-003); it never changes a Score.
/// </summary>
public sealed record FramePlacement(double OffsetEastArcmin, double OffsetNorthArcmin, double CameraAngleDeg)
{
    public static double NormaliseAngle(double degrees) => ((degrees % 360.0) + 360.0) % 360.0;
}

/// <summary>
/// Where a pick's frame points and how it is turned: the owner's placement when the Project has one, else the computed
/// framing (centred on the target, the long side along its major axis).
/// </summary>
public static class FrameAim
{
    private const double Degrees = Math.PI / 180.0;

    /// <summary>The sky position angle of the sensor's long side as computed (north through east, 0 up to 180).</summary>
    public static double ComputedLongSideDeg(Pick pick) =>
        pick.Framing?.PositionAngleDeg ?? (((pick.Target.PositionAngleDeg ?? FramingRules.UnknownLongSideDeg) % 180.0) + 180.0) % 180.0;

    public static double ComputedCameraAngleDeg(Pick pick) => FramingRules.CameraAngleDeg(ComputedLongSideDeg(pick));

    /// <summary>The camera angle for the frame (NINA's camera angle, Polaris's rotation): the placed one, else the computed one.</summary>
    public static double CameraAngleDeg(Pick pick) => pick.Placement?.CameraAngleDeg ?? ComputedCameraAngleDeg(pick);

    /// <summary>The J2000 centre of the frame: the target moved by the placement's offset, or the target itself.</summary>
    public static (double RaHours, double DecDeg) Centre(Pick pick) =>
        pick.Placement is { } placement
            ? Offset(pick.Target, placement.OffsetEastArcmin, placement.OffsetNorthArcmin)
            : (pick.Target.RaHours, pick.Target.DecDeg);

    /// <summary>The sky position a given offset (east and north, arcminutes, on the tangent plane) away from the target.</summary>
    public static (double RaHours, double DecDeg) Offset(Target target, double eastArcmin, double northArcmin) =>
        Mosaic.FromTangentPlane(target.RaHours, target.DecDeg, eastArcmin / 60.0 * Degrees, northArcmin / 60.0 * Degrees);
}
