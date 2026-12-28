namespace Planner.Engine;

/// <summary>What an imaging station is (#309, #340): NINA, the main type and the default, or Polaris.</summary>
public enum StationType { Nina, Polaris }

/// <summary>
/// Whether the active station answered its last check (#378). One source for the rail, the status bar, Settings and Preflight: the
/// connection state comes from the station's check, not from whether it listed a filter wheel.
/// </summary>
public enum StationReach { Unknown, NoAnswer, Answering }

/// <summary>
/// The active station as the engine sees it (#340): only its type and name, so a check can name it ("NINA: AstroPC") and leave out what
/// does not apply to its type (the NINA template for a Polaris station). The engine never talks to a station.
/// </summary>
public sealed record StationInfo(StationType Type, string Name)
{
    public static string TypeName(StationType type) => type == StationType.Polaris ? "Polaris" : "NINA";

    /// <summary>"NINA: AstroPC".</summary>
    public string Label => $"{TypeName(Type)}: {Name}";

    /// <summary>Whether the export for this station fills in the owner's NINA template.</summary>
    public bool UsesNinaTemplate => Type == StationType.Nina;
}
