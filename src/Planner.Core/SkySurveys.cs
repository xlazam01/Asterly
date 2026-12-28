namespace Planner.Core;

/// <summary>
/// One survey the framing picture can be drawn from (#326): its CDS HiPS ID (what hips2fits is asked for and what a local HiPS
/// folder names in its properties), a short name for the picker and the caption, the credit shown under every picture of it, and
/// the declinations it covers. Credits are taken from each survey's own acknowledgement page and its HiPS properties
/// (docs/research/more-image-sources.md). Pictures are fetched by the user's own app into the user's own cache; Asterly never
/// bundles or redistributes them.
/// </summary>
/// <param name="SourceCredit">The survey's own credit; <see cref="Credit"/> adds the cutout service, <see cref="LocalCredit"/> a local copy.</param>
/// <param name="ServiceUrl">The CDS HiPS server of the survey, where region packs fetch their tiles (its mirror is alaskybis).</param>
/// <param name="MaxOrder">The deepest HiPS order (hips_order), and TileWidth its tiles' side in pixels.</param>
/// <param name="TileBytes">About how much a JPEG tile weighs, for a region pack's estimate (measured, docs/research/more-image-sources.md).</param>
public sealed record SkySurvey(string Id, string Name, string SourceCredit, string ServiceUrl, int MaxOrder, int TileWidth, int TileBytes,
    double MinDecDeg = -90, double MaxDecDeg = 90)
{
    /// <summary>The line under a picture hips2fits drew.</summary>
    public string Credit => SourceCredit + " " + SkySurveys.Hips2FitsCredit;

    /// <summary>#326: the line under a picture cut from a HiPS on disk (a region pack or the owner's own copy).</summary>
    public string LocalCredit => SourceCredit + " " + SkySurveys.LocalHipsCredit;

    /// <summary>True when the survey covers the declination; hips2fits draws an empty sky elsewhere.</summary>
    public bool Covers(double decDeg) => decDeg >= MinDecDeg && decDeg <= MaxDecDeg;

    /// <summary>The CDS HiPS ID as an IVOA identifier, as a HiPS properties file gives it in <c>creator_did</c>.</summary>
    public string CreatorDid => "ivo://" + Id;
}

/// <summary>The surveys of the Framing picker, DSS2 colour first (the default and the only one N.I.N.A.'s cache and SkyView also hold).</summary>
public static class SkySurveys
{
    public const string Hips2FitsCredit = "Cutout via hips2fits, CDS Strasbourg.";

    public const string LocalHipsCredit = "Cut by Asterly from a local copy of the HiPS.";

    public static readonly SkySurvey Dss2Colour = new(
        "CDS/P/DSS2/color", "DSS2 colour",
        "Digitized Sky Survey, STScI/NASA. Colored and HEALPixed by CDS (CDS/P/DSS2/color).",
        "https://alasky.cds.unistra.fr/DSS/DSSColor", MaxOrder: 9, TileWidth: 512, TileBytes: 100_000);

    /// <summary>PS1 colour from the z and g bands, as Aladin shows it by default. PS1 observed from Hawaii: nothing south of -30 degrees.</summary>
    public static readonly SkySurvey PanStarrs = new(
        "CDS/P/PanSTARRS/DR1/color-z-zg-g", "Pan-STARRS",
        "Pan-STARRS1 Surveys (PS1), PS1 Science Consortium; Chambers et al. 2016. Data from MAST at STScI. "
        + "Colored and HEALPixed by CDS (CDS/P/PanSTARRS/DR1/color-z-zg-g).",
        "https://alasky.cds.unistra.fr/Pan-STARRS/DR1/color-z-zg-g", MaxOrder: 11, TileWidth: 512, TileBytes: 100_000, MinDecDeg: -30);

    public static readonly SkySurvey TwoMass = new(
        "CDS/P/2MASS/color", "2MASS",
        "Atlas Image courtesy of 2MASS/UMass/IPAC-Caltech/NASA/NSF. Colored and HEALPixed by CDS (CDS/P/2MASS/color).",
        "https://alasky.cds.unistra.fr/2MASS/Color", MaxOrder: 9, TileWidth: 512, TileBytes: 120_000);

    /// <summary>The whole-sky H-alpha composite; about 6 arcmin resolution, so it shows where the nebulae are, not their detail.</summary>
    public static readonly SkySurvey HAlpha = new(
        "CDS/P/Finkbeiner", "H-alpha (Finkbeiner)",
        "H-alpha composite map by Douglas Finkbeiner (Finkbeiner 2003, ApJS 146, 407). HEALPixed by CDS (CDS/P/Finkbeiner).",
        "https://alasky.cds.unistra.fr/FinkbeinerHalpha", MaxOrder: 3, TileWidth: 128, TileBytes: 3_000);

    public static readonly IReadOnlyList<SkySurvey> All = new[] { Dss2Colour, PanStarrs, TwoMass, HAlpha };

    /// <summary>The survey with this ID or name, DSS2 colour when it is unknown (an old or edited settings file).</summary>
    public static SkySurvey For(string? idOrName) =>
        All.FirstOrDefault(s => string.Equals(s.Id, idOrName, StringComparison.OrdinalIgnoreCase)
                                || string.Equals(s.Name, idOrName, StringComparison.OrdinalIgnoreCase))
        ?? Dss2Colour;

    /// <summary>The known survey a HiPS folder holds, by its <c>creator_did</c> or <c>ID</c>, or null.</summary>
    public static SkySurvey? ForHipsId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;
        var bare = id.StartsWith("ivo://", StringComparison.OrdinalIgnoreCase) ? id[6..] : id;
        return All.FirstOrDefault(s => string.Equals(s.Id, bare, StringComparison.OrdinalIgnoreCase));
    }
}
