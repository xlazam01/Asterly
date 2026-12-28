using System.Globalization;

namespace Planner.Engine;

/// <summary>
/// One stretch of a Night for a Project that uses both modes: narrowband while the Moon blocks broadband, broadband
/// when it does not. Role names the kind of filter; FilterName is the Rig's own filter, or null when there is no Rig or
/// no filter of that kind. Reason says why the mode and the filter were chosen.
/// </summary>
public sealed record FilterSegment(
    ImagingMode Mode,
    DateTime StartUtc,
    DateTime EndUtc,
    FilterRole Role,
    string? FilterName,
    string Reason);

/// <summary>How sky darkness picks the broadband filter (docs/v1-thresholds.md). Not user-editable in v1.</summary>
public static class SkyDarknessRules
{
    /// <summary>Bortle class 4 or darker counts as a dark sky.</summary>
    public const double DarkBortleMax = 4.0;

    /// <summary>An SQM reading of 21.0 magnitudes per square arcsecond or better counts as a dark sky.</summary>
    public const double DarkSqmMin = 21.0;

    /// <summary>True for a dark sky, false for a bright one, null when no sky darkness is known.</summary>
    public static bool? IsDark(Sourced<SkyDarkness>? darkness) => darkness?.Value switch
    {
        null => null,
        { Kind: SkyDarknessKind.ManualBortle } d => d.Value <= DarkBortleMax,
        { } d => d.Value >= DarkSqmMin,
    };
}

internal static class FilterSegments
{
    private sealed record Piece(DateTime Start, DateTime End, ImagingMode Mode);

    /// <summary>A narrowband stretch of twilight shorter than this gets no segment of its own (#243).</summary>
    private static readonly TimeSpan ShortestTwilightStretch = TimeSpan.FromMinutes(1);

    /// <param name="twilight">The parts of the night outside the astronomical dark, which broadband may not use (#243).</param>
    public static List<FilterSegment> Build(
        IReadOnlyList<UsableWindow> windows, IReadOnlyList<UsableWindow> blockedRuns, Target target, Site site, Rig? rig, Thresholds? thresholds = null,
        Func<DateTime, DateTime, double?>? closestBlockingMoonDeg = null, IReadOnlyList<UsableWindow>? twilight = null,
        double? moonAvoidanceDeg = null)
    {
        var limits = thresholds ?? Thresholds.Default;
        var minimum = limits.MinimumWindow;
        var twilightRuns = twilight ?? Array.Empty<UsableWindow>();
        var notBroadband = UsableWindows.Union(blockedRuns.Concat(twilightRuns));
        var pieces = new List<Piece>();
        foreach (var window in windows)
            pieces.AddRange(Split(window, notBroadband));

        // A stretch of broadband too short to be worth a filter change is kept on narrowband, as for usable windows.
        pieces = pieces
            .Select(p => p.Mode == ImagingMode.Broadband && p.End - p.Start < minimum
                ? p with { Mode = ImagingMode.Narrowband }
                : p)
            .ToList();

        // A stretch of twilight under a minute (a target that sets seconds after astronomical dawn) is not worth a filter change
        // either: it goes with the segment next to it in the same window (owner, 2026-11-15, #243).
        for (var i = 0; i < pieces.Count; i++)
        {
            var p = pieces[i];
            if (p.Mode != ImagingMode.Narrowband || p.End - p.Start >= ShortestTwilightStretch
                || !twilightRuns.Any(r => r.StartUtc <= p.Start && p.End <= r.EndUtc))
                continue;

            var before = i > 0 && pieces[i - 1].End == p.Start ? pieces[i - 1] : null;
            var after = i + 1 < pieces.Count && pieces[i + 1].Start == p.End ? pieces[i + 1] : null;
            if ((before ?? after) is { } neighbour)
                pieces[i] = p with { Mode = neighbour.Mode };
        }

        var dark = SkyDarknessRules.IsDark(site.SkyDarkness);
        var avoidance = moonAvoidanceDeg ?? limits.MoonAvoidanceAtFullDeg;
        return Merge(pieces)
            .Select(p => Describe(p, target, dark, rig, limits, avoidance, closestBlockingMoonDeg?.Invoke(p.Start, p.End),
                inTwilight: twilightRuns.Any(r => r.StartUtc <= p.Start && p.End <= r.EndUtc)))
            .ToList();
    }

    private static IEnumerable<Piece> Split(UsableWindow window, IReadOnlyList<UsableWindow> blockedRuns)
    {
        var cursor = window.StartUtc;
        foreach (var run in blockedRuns.Where(r => r.EndUtc > window.StartUtc && r.StartUtc < window.EndUtc).OrderBy(r => r.StartUtc))
        {
            var start = run.StartUtc > window.StartUtc ? run.StartUtc : window.StartUtc;
            var end = run.EndUtc < window.EndUtc ? run.EndUtc : window.EndUtc;
            if (start > cursor)
                yield return new Piece(cursor, start, ImagingMode.Broadband);
            if (end > start)
                yield return new Piece(start, end, ImagingMode.Narrowband);
            cursor = end > cursor ? end : cursor;
        }

        if (window.EndUtc > cursor)
            yield return new Piece(cursor, window.EndUtc, ImagingMode.Broadband);
    }

    private static IEnumerable<Piece> Merge(List<Piece> pieces)
    {
        Piece? open = null;
        foreach (var piece in pieces.OrderBy(p => p.Start))
        {
            if (open is not null && open.Mode == piece.Mode && open.End == piece.Start)
            {
                open = open with { End = piece.End };
                continue;
            }

            if (open is not null)
                yield return open;
            open = piece;
        }

        if (open is not null)
            yield return open;
    }

    /// <summary>
    /// The segment with its reason. A broadband reason says why the Moon does not block it (#76): its least distance while it could,
    /// against the limit, or that it is down or too dim for the whole stretch.
    /// </summary>
    private static FilterSegment Describe(Piece piece, Target target, bool? dark, Rig? rig, Thresholds limits, double avoidanceDeg, double? closestMoonDeg, bool inTwilight)
    {
        var number = CultureInfo.InvariantCulture;
        if (piece.Mode == ImagingMode.Narrowband)
        {
            var role = target.NarrowbandFilter;
            var because = $"{FilterRoles.DisplayName(role)} for this target";
            var (name, rigNote) = Choose(rig, role, FilterKind.Narrowband);
            // In the nautical twilight broadband has no astronomical dark, whatever the Moon does (#243).
            var cause = inTwilight
                ? "no astronomical dark for broadband (Sun above -18°)"
                : $"Moon blocks broadband (up, {limits.MoonMinIlluminationPercent.ToString("0", number)}% "
                    + $"or more lit, within {avoidanceDeg.ToString("0", number)}° of the target)";
            var reason = $"{cause}; " + because + rigNote;
            return new FilterSegment(ImagingMode.Narrowband, piece.Start, piece.End, role, name, reason);
        }
        else
        {
            var role = dark == true ? FilterRole.UvIrCut : FilterRole.LightPollution;
            var sky = dark switch { true => "dark sky", false => "bright sky", _ => "sky darkness unknown, assuming a bright sky" };
            var (name, rigNote) = Choose(rig, role, FilterKind.Broadband);
            var moon = target.Kind == TargetKind.Moon ? "the Moon is the target"
                : closestMoonDeg is { } closest
                    ? $"Moon {Math.Floor(closest).ToString("0", number)}° away (limit {avoidanceDeg.ToString("0", number)}°)"
                    : $"Moon down or under {limits.MoonMinIlluminationPercent.ToString("0", number)}% lit";
            var reason = $"{moon}; {FilterRoles.DisplayName(role)} ({sky})" + rigNote;
            return new FilterSegment(ImagingMode.Broadband, piece.Start, piece.End, role, name, reason);
        }
    }

    /// <summary>The kind of filter a mode uses: the target's narrowband filter, or by sky darkness for broadband.</summary>
    internal static FilterRole RoleFor(ImagingMode mode, Target target, Site site) =>
        mode == ImagingMode.Narrowband
            ? target.NarrowbandFilter
            : SkyDarknessRules.IsDark(site.SkyDarkness) == true ? FilterRole.UvIrCut : FilterRole.LightPollution;

    /// <summary>The Rig's filter with the wanted role, else its first filter of the right kind, else none.</summary>
    internal static (string? Name, string Note) Choose(Rig? rig, FilterRole role, FilterKind kind) =>
        Find(rig, role, kind) is { } found
            ? found.Role == role ? (found.SequenceName, $" - {found.Name}") : (found.SequenceName, $" - no filter with that role in the Rig, using {found.Name}")
            : (null, rig is null ? "" : $" - the Rig has no {(kind == FilterKind.Narrowband ? "narrowband" : "broadband")} filter");

    /// <summary>The kind of filter the target needs for its mode, or for one of its segments, that the Rig does not have (#487); null when none is missing.</summary>
    internal static FilterKind? Missing(Rig? rig, Target target, Site site, IReadOnlyList<FilterSegment> segments)
    {
        if (rig is null)
            return null;
        var mode = segments.Count > 0 ? segments.FirstOrDefault(s => s.FilterName is null)?.Mode : target.Mode;
        var kind = mode == ImagingMode.Narrowband ? FilterKind.Narrowband : FilterKind.Broadband;
        return mode is { } needed && Find(rig, RoleFor(needed, target, site), kind) is null ? kind : null;
    }

    internal static Filter? Find(Rig? rig, FilterRole role, FilterKind kind) =>
        rig is null ? null : rig.Filters.FirstOrDefault(f => f.Role == role) ?? rig.Filters.FirstOrDefault(f => f.Kind == kind);
}

