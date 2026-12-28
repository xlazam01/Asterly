namespace Planner.Engine;

/// <summary>
/// A mosaic fixed for good: where it is centred, how it is turned, and the grid and panel size, so every night uses
/// the same panels even if the Rig or the catalogue changes. Stored on the Project (FRAME-004).
/// </summary>
public sealed record FramingLock(
    DateOnly LockedOn,
    double CenterRaHours,
    double CenterDecDeg,
    double PositionAngleDeg,
    double OverlapFraction,
    int Columns,
    int Rows,
    double PanelWidthDeg,
    double PanelHeightDeg);

/// <summary>
/// One frame of a mosaic. Index counts from 1 in snake order; Column (along the target's major axis, from its east end) and
/// Row (across it) count from 0. PositionAngleDeg is the grid's angle at its centre: panels away from it differ by a few hundredths
/// of a degree (meridians converge), which plate solving on the station absorbs.
/// </summary>
public sealed record MosaicPanel(int Index, int Column, int Row, double RaHours, double DecDeg, double PositionAngleDeg);

public sealed record MosaicPlan(
    DateOnly? LockedOn,
    int Columns,
    int Rows,
    double OverlapFraction,
    double PanelWidthDeg,
    double PanelHeightDeg,
    double CenterRaHours,
    double CenterDecDeg,
    double PositionAngleDeg,
    IReadOnlyList<MosaicPanel> Panels)
{
    /// <summary>True when the panels come from a stored framing lock rather than being computed afresh.</summary>
    public bool Locked => LockedOn is not null;

    public FramingLock ToLock(DateOnly lockedOn) =>
        new(lockedOn, CenterRaHours, CenterDecDeg, PositionAngleDeg, OverlapFraction, Columns, Rows, PanelWidthDeg, PanelHeightDeg);
}

/// <summary>
/// A mosaic set by hand on the Framing tab (#303), as NINA's Framing Assistant sets one: panels across (along the sensor's long
/// side) and down, the overlap, and the camera angle. Saved, it becomes the project's framing lock.
/// </summary>
public sealed record MosaicSettings(int Columns, int Rows, double OverlapFraction, double CameraAngleDeg)
{
    public const int MaxPanels = 10;
    public const double MaxOverlap = 0.5;

    public static MosaicSettings From(MosaicPlan plan) =>
        new(plan.Columns, plan.Rows, plan.OverlapFraction, FramingRules.CameraAngleDeg(plan.PositionAngleDeg));

    /// <summary>Why the settings cannot make a mosaic, or null when they can.</summary>
    public string? Problem =>
        Columns is < 1 or > MaxPanels || Rows is < 1 or > MaxPanels ? $"a mosaic has 1 to {MaxPanels} panels across and down"
        : !double.IsFinite(OverlapFraction) || OverlapFraction < 0 || OverlapFraction > MaxOverlap ? "the overlap must be 0 to 50 %"
        : !double.IsFinite(CameraAngleDeg) ? "the camera angle must be a number of degrees"
        : null;
}

public static class MosaicRules
{
    /// <summary>Neighbouring panels overlap by this share of a panel side (docs/v1-thresholds.md).</summary>
    public const double OverlapFraction = 0.20;
}

public static class Mosaic
{
    private const double Degrees = Math.PI / 180.0;

    /// <summary>
    /// The panels needed to cover a target: the sensor's long side runs along the target's major axis, panels are
    /// 80% of a side apart, and the grid is centred on the target. Null when the target's size is not known.
    /// </summary>
    public static MosaicPlan? For(Rig rig, Target target, Thresholds? thresholds = null)
    {
        var overlap = (thresholds ?? Thresholds.Default).MosaicOverlapFraction;
        if (target.MajorAxisArcmin is not { } majorArcmin || majorArcmin <= 0)
            return null;

        var (width, height) = FieldOfView.For(rig);
        double longSide = Math.Max(width, height), shortSide = Math.Min(width, height);

        // A missing minor axis is taken as the target being as wide as it is long: more panels, never gaps.
        var minorArcmin = target.MinorAxisArcmin is > 0 ? target.MinorAxisArcmin.Value : majorArcmin;
        double lengthDeg = Math.Max(majorArcmin, minorArcmin) / 60.0, breadthDeg = Math.Min(majorArcmin, minorArcmin) / 60.0;

        var positionAngle = (((target.PositionAngleDeg ?? FramingRules.UnknownLongSideDeg) % 180.0) + 180.0) % 180.0;
        return Layout(
            lockedOn: null, target.RaHours, target.DecDeg, positionAngle, overlap,
            PanelsNeeded(lengthDeg, longSide, overlap), PanelsNeeded(breadthDeg, shortSide, overlap), longSide, shortSide);
    }

    /// <summary>The lock for a mosaic set by hand: its grid, overlap and angle, panels the Rig's field, centred where asked.</summary>
    public static FramingLock LockFor(Rig rig, double centerRaHours, double centerDecDeg, MosaicSettings settings, DateOnly lockedOn)
    {
        if (settings.Problem is { } problem)
            throw new ArgumentException(problem, nameof(settings));

        var (width, height) = FieldOfView.For(rig);
        return new FramingLock(
            lockedOn, centerRaHours, centerDecDeg, FramingRules.LongSideDeg(settings.CameraAngleDeg), settings.OverlapFraction,
            settings.Columns, settings.Rows, Math.Max(width, height), Math.Min(width, height));
    }

    public static MosaicPlan FromLock(FramingLock framingLock) =>
        Layout(
            framingLock.LockedOn, framingLock.CenterRaHours, framingLock.CenterDecDeg, framingLock.PositionAngleDeg,
            framingLock.OverlapFraction, framingLock.Columns, framingLock.Rows, framingLock.PanelWidthDeg, framingLock.PanelHeightDeg);

    private static int PanelsNeeded(double extentDeg, double panelDeg, double overlap) =>
        extentDeg <= panelDeg ? 1 : (int)Math.Ceiling((extentDeg - panelDeg) / (panelDeg * (1.0 - overlap))) + 1;

    private static MosaicPlan Layout(
        DateOnly? lockedOn, double centerRaHours, double centerDecDeg, double positionAngleDeg, double overlap,
        int columns, int rows, double panelWidthDeg, double panelHeightDeg)
    {
        double stepU = panelWidthDeg * (1.0 - overlap), stepV = panelHeightDeg * (1.0 - overlap);
        double sinPa = Math.Sin(positionAngleDeg * Degrees), cosPa = Math.Cos(positionAngleDeg * Degrees);

        var panels = new List<MosaicPanel>();
        for (var row = 0; row < rows; row++)
        {
            // A snake: the next row is walked the other way, so each panel is next to the one before it.
            for (var step = 0; step < columns; step++)
            {
                var column = row % 2 == 0 ? step : columns - 1 - step;
                double u = (column - (columns - 1) / 2.0) * stepU, v = (row - (rows - 1) / 2.0) * stepV;

                // u runs against the position angle (north through east) and v a quarter turn on from it, so column 0 is at the
                // east end and row 0 at the north end: panel 1 is the upper left on a north-up picture, as NINA numbers it (#295).
                double east = -u * sinPa + v * cosPa, north = -u * cosPa - v * sinPa;
                var (ra, dec) = FromTangentPlane(centerRaHours, centerDecDeg, east * Degrees, north * Degrees);
                panels.Add(new MosaicPanel(panels.Count + 1, column, row, ra, dec, positionAngleDeg));
            }
        }

        return new MosaicPlan(
            lockedOn, columns, rows, overlap, panelWidthDeg, panelHeightDeg, centerRaHours, centerDecDeg, positionAngleDeg, panels);
    }

    /// <summary>Inverse gnomonic projection: the sky position of a point on the plane tangent at the centre.</summary>
    internal static (double RaHours, double DecDeg) FromTangentPlane(double centerRaHours, double centerDecDeg, double xi, double eta)
    {
        var rho = Math.Sqrt(xi * xi + eta * eta);
        if (rho == 0.0)
            return (centerRaHours, centerDecDeg);

        double ra0 = centerRaHours * 15.0 * Degrees, dec0 = centerDecDeg * Degrees;
        var c = Math.Atan(rho);
        double sinC = Math.Sin(c), cosC = Math.Cos(c);

        var dec = Math.Asin(Math.Clamp(cosC * Math.Sin(dec0) + eta * sinC * Math.Cos(dec0) / rho, -1.0, 1.0));
        var ra = ra0 + Math.Atan2(xi * sinC, rho * Math.Cos(dec0) * cosC - eta * Math.Sin(dec0) * sinC);

        var raHours = (ra / Degrees / 15.0) % 24.0;
        return (raHours < 0 ? raHours + 24.0 : raHours, dec / Degrees);
    }
}

