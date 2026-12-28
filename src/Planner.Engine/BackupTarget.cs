namespace Planner.Engine;

/// <summary>How a backup target is chosen (EXP-004, docs/v1-thresholds.md). Not user-editable in v1.</summary>
public static class BackupRules
{
    /// <summary>Usable time the backup needs at the start of the Night.</summary>
    public const double MinStartMinutes = 60.0;

    /// <summary>The least angle on the sky between the backup and the primary.</summary>
    public const double MinSeparationDeg = 30.0;

    /// <summary>A window that begins this close to dusk, or earlier, counts as usable at the start of the Night.</summary>
    public const double StartToleranceMinutes = 2.0;
}

public static class BackupTarget
{
    /// <summary>
    /// The highest-ranked target other than the primary that has at least an hour of Usable time starting at dusk and is at
    /// least 30 degrees from the primary; null when none qualifies. <paramref name="ranked"/> is the plan's order.
    /// </summary>
    public static Pick? Choose(IReadOnlyList<Pick> ranked, Pick primary, DateTime duskUtc, Thresholds? thresholds = null)
    {
        var t = thresholds ?? Thresholds.Default;
        return ranked.FirstOrDefault(candidate =>
            !ReferenceEquals(candidate, primary)
            && candidate.Target.Id != primary.Target.Id
            && UsableAtStart(candidate, duskUtc, t)
            && SeparationDeg(candidate.Target, primary.Target) >= t.BackupMinSeparationDeg - 1e-9);
    }   // exactly 30 degrees may come out as 29.999999999999996

    private static bool UsableAtStart(Pick pick, DateTime duskUtc, Thresholds t) =>
        pick.Windows.Any(w =>
            w.StartUtc <= duskUtc.AddMinutes(BackupRules.StartToleranceMinutes)
            && w.EndUtc - (w.StartUtc > duskUtc ? w.StartUtc : duskUtc) >= TimeSpan.FromMinutes(t.BackupMinStartMinutes));

    /// <summary>The great-circle angle between two targets, from their J2000 positions.</summary>
    public static double SeparationDeg(Target a, Target b)
    {
        const double Degrees = Math.PI / 180.0;
        double ra1 = a.RaHours * 15.0 * Degrees, ra2 = b.RaHours * 15.0 * Degrees, dec1 = a.DecDeg * Degrees, dec2 = b.DecDeg * Degrees;
        var cosine = Math.Sin(dec1) * Math.Sin(dec2) + Math.Cos(dec1) * Math.Cos(dec2) * Math.Cos(ra1 - ra2);
        return Math.Acos(Math.Clamp(cosine, -1.0, 1.0)) / Degrees;
    }
}
