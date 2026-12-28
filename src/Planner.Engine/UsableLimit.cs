namespace Planner.Engine;

/// <summary>
/// The altitude a target must clear on a Night (PICK-006, #244): the Site's Horizon in effect on the date, raised to the floor
/// (<see cref="Thresholds.HorizonFloorDeg"/>) wherever it dips below it, or the Site's flat minimum altitude when no Horizon applies.
/// The floor keeps a low Horizon from counting a target usable a few degrees up; it does not apply to the flat minimum, which is
/// already the owner's own number for the Site. Every place that uses or draws the limit takes it from here, so they agree.
/// </summary>
/// A smart telescope's own minimum altitude (<see cref="EquipmentDeg"/>, CAT-006) raises the limit everywhere, Horizon or not.
public sealed record UsableLimit(Horizon? Horizon, double MinAltitudeDeg, double FloorDeg, double EquipmentDeg = 0)
{
    public static UsableLimit For(Site site, DateOnly localDate, Thresholds? thresholds = null) =>
        new(site.HorizonFor(localDate), Math.Max(site.MinAltitudeDeg, site.EquipmentMinAltitudeDeg ?? 0),
            (thresholds ?? Thresholds.Default).HorizonFloorDeg, site.EquipmentMinAltitudeDeg ?? 0);

    /// <summary>True when no Horizon applies: the limit is the same at every azimuth.</summary>
    public bool IsFlat => Horizon is null;

    /// <summary>The limit at an azimuth (north through east).</summary>
    public double AltitudeAt(double azimuthDeg) =>
        Horizon is null ? MinAltitudeDeg : Math.Max(Math.Max(Horizon.AltitudeAt(azimuthDeg), FloorDeg), EquipmentDeg);

    /// <summary>The limit at each of <paramref name="count"/> samples; the azimuths are needed only when a Horizon applies.</summary>
    public double[] Along(int count, IReadOnlyList<double>? azimuthsDeg) =>
        Horizon is null
            ? Enumerable.Repeat(MinAltitudeDeg, count).ToArray()
            : azimuthsDeg!.Select(AltitudeAt).ToArray();
}
