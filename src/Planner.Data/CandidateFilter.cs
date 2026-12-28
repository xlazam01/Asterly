using Planner.Engine;

namespace Planner.Data;

/// <summary>What the candidate filter reads from an OpenNGC row beyond the Target: its type, a magnitude and whether a well-known list has it.</summary>
internal sealed record CatalogueFacts(string Type, double? Magnitude, bool Listed);

/// <summary>
/// Which catalogue objects are Pick candidates (#246, DATA-012, docs/imaging-modes.md). An object is a candidate when it is named,
/// in a well-known list (Messier, Caldwell, Sharpless, Lynds Bright Nebulae of class 1 to 3) or brighter than <see cref="MagnitudeLimit"/>. Two
/// kinds are left out even then, so one object is not listed twice: a part listed in <c>catalogue/part-of.csv</c>, and an object
/// that sits inside a galaxy (an HII region or star cloud) and is neither named nor listed (#242). Favourites and Project targets
/// always stay. The Score is unchanged.
/// </summary>
public static class CandidateFilter
{
    /// <summary>
    /// V magnitude (B where OpenNGC has no V) an unnamed, unlisted object must reach. 11 keeps the bright galaxies a 100 mm
    /// refractor frames well (NGC 4088, NGC 3079, NGC 5907) and drops stars caught in faint nebulae (IC 2067 at 11.5).
    /// </summary>
    public const double MagnitudeLimit = 11.0;

    /// <summary>
    /// The faintest Lynds (1965) brightness class (1 brightest to 6 faintest) for which an LBN nebula counts as listed. Class 4 and
    /// fainter are the faint dust and cloud patches (IC 360 is LBN 786, class 4); a named one such as NGC 7000 (class 4) stays by its name.
    /// </summary>
    public const int LbnBrightnessLimit = 3;

    private static readonly HashSet<string> GalaxyTypes = new(StringComparer.Ordinal) { "G", "GPair", "GTrpl", "GGroup" };

    internal static IReadOnlyList<Target> Select(IReadOnlyList<Target> targets, IReadOnlyDictionary<string, CatalogueFacts> facts,
        IReadOnlyDictionary<string, string> partOf, IReadOnlySet<string> brightLbn, IReadOnlySet<string> keep)
    {
        var galaxies = targets.Where(t => GalaxyTypes.Contains(facts[t.Id].Type) && t.MajorAxisArcmin > 0).ToList();

        bool Candidate(Target t)
        {
            if (keep.Contains(t.Id))
                return true;
            if (partOf.ContainsKey(t.Id))
                return false;

            var fact = facts[t.Id];
            if (t.Name is not null || fact.Listed || brightLbn.Contains(t.Id))
                return true;
            if (fact.Magnitude is not { } magnitude || magnitude > MagnitudeLimit)
                return false;

            return GalaxyTypes.Contains(fact.Type) || !galaxies.Any(g => g.Id != t.Id && Inside(t, g));
        }

        return targets.Where(Candidate).ToList();
    }

    /// <summary>Whether the object's centre lies within half the galaxy's major axis.</summary>
    private static bool Inside(Target t, Target galaxy)
    {
        const double rad = Math.PI / 180.0;
        double ra1 = t.RaHours * 15 * rad, dec1 = t.DecDeg * rad, ra2 = galaxy.RaHours * 15 * rad, dec2 = galaxy.DecDeg * rad;
        var h = Math.Pow(Math.Sin((dec2 - dec1) / 2), 2) + Math.Cos(dec1) * Math.Cos(dec2) * Math.Pow(Math.Sin((ra2 - ra1) / 2), 2);
        var arcmin = 2 * Math.Asin(Math.Sqrt(Math.Min(1, h))) / rad * 60;
        return arcmin < galaxy.MajorAxisArcmin!.Value / 2;
    }
}
