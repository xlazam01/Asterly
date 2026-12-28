using Planner.Engine;

namespace Planner.Core;

/// <summary>Which rows the Pick list shows by their mode tag. It hides rows and changes nothing else (UI-001: a view choice, not a recommendation).</summary>
public enum ModeFilter { All, Narrowband, Broadband, Both }

public static class ModeFilters
{
    /// <summary>
    /// By the mode the target is imaged in (#255): Narrowband shows NB and NB+BB, Broadband shows BB and NB+BB, Both modes only NB+BB,
    /// since a project that uses both modes is imaged in each.
    /// </summary>
    public static bool Matches(ModeFilter filter, Pick pick) => filter switch
    {
        ModeFilter.Narrowband => pick.Both || pick.Mode == ImagingMode.Narrowband,
        ModeFilter.Broadband => pick.Both || pick.Mode == ImagingMode.Broadband,
        ModeFilter.Both => pick.Both,
        _ => true,
    };

    public static string Label(ModeFilter filter) => filter switch
    {
        ModeFilter.Narrowband => "Narrowband",
        ModeFilter.Broadband => "Broadband",
        ModeFilter.Both => "Both modes",
        _ => "All",
    };

    /// <summary>What the list says when the filter leaves nothing.</summary>
    public static string EmptyText(ModeFilter filter) => filter switch
    {
        ModeFilter.Narrowband => "No narrowband targets on this night.",
        ModeFilter.Broadband => "No broadband targets on this night.",
        ModeFilter.Both => "No targets using both modes on this night.",
        _ => "No target can be imaged on this night.",
    };

    public static bool TryParse(string? text, out ModeFilter filter)
    {
        switch (text?.Trim().ToLowerInvariant())
        {
            case "all": filter = ModeFilter.All; return true;
            case "nb" or "narrowband": filter = ModeFilter.Narrowband; return true;
            case "bb" or "broadband": filter = ModeFilter.Broadband; return true;
            case "both": filter = ModeFilter.Both; return true;
            default: filter = ModeFilter.All; return false;
        }
    }

    /// <summary>The label back to the filter ("Both modes" or "both"); anything unknown is All.</summary>
    public static ModeFilter FromLabel(string? label) =>
        label?.Trim().ToLowerInvariant() switch
        {
            "narrowband" => ModeFilter.Narrowband,
            "broadband" => ModeFilter.Broadband,
            "both modes" or "both" => ModeFilter.Both,
            _ => ModeFilter.All,
        };
}
