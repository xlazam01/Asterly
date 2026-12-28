using System.Globalization;

namespace Planner.Engine;

/// <summary>
/// The filter stretches of a Night for an exported sequence. A Project using both modes already has them (PICK-005); any
/// other pick gets one stretch per Usable window in its own mode, with the filter chosen by the same rules.
/// </summary>
public static class ExportSegments
{
    public static IReadOnlyList<FilterSegment> For(Pick pick, Site site, Rig? rig)
    {
        if (pick.Segments.Count > 0 || pick.Both)
            return pick.Segments;

        var role = FilterSegments.RoleFor(pick.Mode, pick.Target, site);
        var kind = pick.Mode == ImagingMode.Narrowband ? FilterKind.Narrowband : FilterKind.Broadband;
        var (name, note) = FilterSegments.Choose(rig, role, kind);
        var reason = pick.Mode == ImagingMode.Narrowband
            ? $"{FilterRoles.DisplayName(role)} for this narrowband target{note}"
            : $"{FilterRoles.DisplayName(role)} for a broadband target ({SkyText(site)}){note}";

        return pick.Windows.Select(w => new FilterSegment(pick.Mode, w.StartUtc, w.EndUtc, role, name, reason)).ToList();
    }

    private static string SkyText(Site site) => SkyDarknessRules.IsDark(site.SkyDarkness) switch
    {
        true => "dark sky",
        false => "bright sky",
        _ => "sky darkness unknown, assuming a bright sky",
    };
}
