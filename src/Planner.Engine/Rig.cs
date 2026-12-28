namespace Planner.Engine;

public enum DarksSetting { None, Shared, PerSession }

/// <summary>How flats are offset-corrected when dark flats are not taken (docs/research/dark-flat-threshold.md).</summary>
public enum FlatOffsetCorrection { Synthetic, BiasFrames, None }

public enum FlatsMethod { Panel, Sky }

public enum FilterKind { Narrowband, Broadband }

/// <summary>
/// What a filter is for, so segments pick filters by role instead of guessing from names. Other filters are still
/// available as a fallback of the right kind.
/// </summary>
public enum FilterRole { Other, DualBand, SiiOiii, LightPollution, UvIrCut }

public static class FilterRoles
{
    public static string KindName(FilterKind kind) => kind == FilterKind.Narrowband ? "narrowband" : "broadband";

    public static string DisplayName(FilterRole role) => role switch
    {
        FilterRole.DualBand => "dual-band",
        FilterRole.SiiOiii => "SII-OIII",
        FilterRole.LightPollution => "light-pollution filter",
        FilterRole.UvIrCut => "UV-IR cut",
        _ => "other",
    };
}

/// <summary>
/// FlatExposureSec is the typical exposure of a flat through this filter with the Rig's panel or sky; null when it is
/// not known yet, in which case the flats time budget leaves the filter out and says so.
/// </summary>
/// <summary>
/// A filter of the Rig. StationName is its name on the station's filter wheel when that differs from the Rig's name (#125, #340;
/// `stationName` in the file, `ninaName` before); the export, the flats and the station filters check use it, while project goals
/// keep the Rig's name.
/// </summary>
public sealed record Filter(string Name, FilterKind Kind, FilterRole Role = FilterRole.Other, double? FlatExposureSec = null, string? StationName = null)
{
    /// <summary>The name an exported sequence uses for this filter: the station's name for it, else the Rig's.</summary>
    public string SequenceName => string.IsNullOrWhiteSpace(StationName) ? Name : StationName;
}

/// <summary>How much of the sensor's amp glow shows in a long exposure; strong glow may call for dark flats.</summary>
public enum AmpGlow { None, Mild, Strong }

public sealed record Scope(string Name, double FocalLengthMm, double? ReducerFactor);

public sealed record Camera(
    string Name,
    double SensorWidthMm,
    double SensorHeightMm,
    double PixelSizeUm,
    bool Cooled,
    DarksSetting Darks,
    double FlatDarkMinExposureSec,
    FlatOffsetCorrection FlatOffsetCorrection,
    AmpGlow AmpGlow = AmpGlow.None);

/// <summary>
/// The light frames a Rig takes (STN-003, decided 2026-11-14): exposure, gain, offset and binning. A field left null is not set:
/// the export then keeps the NINA template's value, or for Polaris uses its default (180 s, the camera's own gain). A Project or one
/// export can override each field with <see cref="Over"/>.
/// </summary>
public sealed record LightFrames(double? ExposureSec = null, int? Gain = null, int? Offset = null, int? Binning = null)
{
    public static readonly LightFrames None = new();

    public bool IsEmpty => ExposureSec is null && Gain is null && Offset is null && Binning is null;

    /// <summary>These settings with every field <paramref name="over"/> sets taken from it.</summary>
    public LightFrames Over(LightFrames? over) => over is null ? this : new LightFrames(
        over.ExposureSec ?? ExposureSec, over.Gain ?? Gain, over.Offset ?? Offset, over.Binning ?? Binning);
}

/// <summary>How a smart telescope is mounted, as its maker states it.</summary>
public enum SmartMount { AltAz, AltAzEqMode, Equatorial }

/// <summary>
/// A smart telescope (Seestar, Dwarf, Vaonis, Unistellar, Origin; #342, CAT-006): one device that is the Rig's telescope, camera and
/// filters. In v1 the engine uses its field of view (through the Rig's Scope and Camera) and its minimum altitude; null when its maker
/// does not state one. The mount type is kept for later (field rotation, longest sub) and read by nothing in v1.
/// </summary>
public sealed record SmartTelescope(string Name, double? MinAltitudeDeg, SmartMount Mount);

/// <summary>The imaging equipment as one profile. v1 is built around one main Rig.</summary>
public sealed record Rig(
    string Name,
    Scope Scope,
    Camera Camera,
    IReadOnlyList<Filter> Filters,
    bool HasRotator,
    string? Mount,
    FlatsMethod FlatsMethod,
    LightFrames? Light = null,
    SmartTelescope? Device = null)
{
    /// <summary>The Rig's light-frame settings with an export's or a Project's overrides on top.</summary>
    public LightFrames LightWith(LightFrames? over) => (Light ?? LightFrames.None).Over(over);
}
