using Planner.Engine;

namespace Planner.Data;

/// <summary>
/// The recommended imaging mode for each OpenNGC object type (docs/imaging-modes.md). A type that is not in the
/// table is not an imaging candidate (stars, duplicates, non-existent objects, novae, other).
/// </summary>
public static class ImagingModeTable
{
    private static readonly Dictionary<string, ImagingMode> Modes = new(StringComparer.Ordinal)
    {
        ["G"] = ImagingMode.Broadband, ["GPair"] = ImagingMode.Broadband, ["GTrpl"] = ImagingMode.Broadband,
        ["GGroup"] = ImagingMode.Broadband, ["OCl"] = ImagingMode.Broadband, ["GCl"] = ImagingMode.Broadband,
        ["*Ass"] = ImagingMode.Broadband, ["RfN"] = ImagingMode.Broadband, ["DrkN"] = ImagingMode.Broadband,
        ["HII"] = ImagingMode.Narrowband, ["EmN"] = ImagingMode.Narrowband, ["SNR"] = ImagingMode.Narrowband,
        ["PN"] = ImagingMode.Narrowband, ["Neb"] = ImagingMode.Narrowband, ["Cl+N"] = ImagingMode.Narrowband,
    };

    public static ImagingMode? For(string openNgcType) =>
        Modes.TryGetValue(openNgcType, out var mode) ? mode : null;

    /// <summary>
    /// The narrowband filter a target of this type suits when it is imaged in narrowband: SII-OIII for supernova
    /// remnants, dual-band (Ha + OIII) for everything else (docs/imaging-modes.md).
    /// </summary>
    public static FilterRole NarrowbandFilterFor(string openNgcType) =>
        openNgcType == "SNR" ? FilterRole.SiiOiii : FilterRole.DualBand;
}
