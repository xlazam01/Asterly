using Planner.Core;
using Planner.Weather;

namespace Planner.App;

/// <summary>One piece of third-party material: what it is, what Asterly uses it for, its licence and the credit it asks for.</summary>
public sealed record AboutSource(string Name, string Use, string Licence, string Credit);

/// <summary>
/// The About tab of Settings (#141): the version, every data source and library with its licence and the attribution it requires, and
/// a plain disclaimer. The weather and survey credits are the same constants the pages show beside their data, so they cannot drift.
/// docs/third-party.md is the source of truth for the list.
/// </summary>
public static class About
{
    public static string VersionLine => $"Asterly {Diagnostics.AppVersion}";

    /// <summary>The Ko-fi page for tips (#428, docs/adr/0012): Asterly is funded by donations only. No tracking parameters.</summary>
    public const string SupportText = "Support Asterly on Ko-fi";

    public static Uri SupportLink { get; } = new("https://ko-fi.com/curlycz");

    public const string Disclaimer =
        "Asterly advises; you decide. It plans from forecasts and models that can be wrong: check the sky and the forecast yourself before "
        + "committing a night or a drive to a dark site. Provided as is, without warranty.";

    public static IReadOnlyList<AboutSource> Sources { get; } = new[]
    {
        new AboutSource("MET Norway Locationforecast", "Cloud, temperature, humidity, wind, dew point and rain",
            "CC BY 4.0 and NLOD", MetNorwayClient.Attribution),
        new AboutSource("7Timer! ASTRO", "Seeing and transparency", "Free for non-commercial use, no warranty", SevenTimerClient.Attribution),
        new AboutSource("Open-Meteo (ECMWF IFS, DWD ICON-D2 and ICON-EU, CHMI Aladin CZ)",
            "Other models' cloud, shown only as their agreement with MET Norway", "CC BY 4.0; free API for non-commercial use",
            OpenMeteoClient.Attribution + " (open-meteo.com)"),
        new AboutSource("OpenNGC", "The NGC and IC catalogue of targets", "CC BY-SA 4.0",
            "OpenNGC by Mattia Verga, github.com/mattiaverga/OpenNGC"),
        new AboutSource("CDS hips2fits and DSS2", "The survey picture on Framing (DSS2 colour), fetched only Online or Cached", "Credit required; personal planning use",
            SkySurveys.Dss2Colour.Credit),
        new AboutSource("CDS hips2fits and Pan-STARRS1", "The survey picture on Framing when Pan-STARRS is chosen", "STScI licence to use and display, with credit",
            SkySurveys.PanStarrs.Credit),
        new AboutSource("CDS hips2fits and 2MASS", "The survey picture on Framing when 2MASS is chosen", "Public domain; credit asked",
            SkySurveys.TwoMass.Credit),
        new AboutSource("CDS hips2fits and the Finkbeiner H-alpha map", "The survey picture on Framing when H-alpha is chosen", "Credit required",
            SkySurveys.HAlpha.Credit),
        new AboutSource("NASA SkyView and DSS2", "The survey picture when hips2fits does not answer", "Credit required; public NASA service",
            CutoutPlan.SkyViewCredit),
        new AboutSource("OpenStreetMap", "The map on the Site page: the tiles in view, fetched while the page is shown online, then kept", "ODbL; tiles under the tile usage policy",
            SiteMap.Attribution),
        new AboutSource("EUMETSAT EUMETView (Meteosat)", "The satellite loop and the Sky now signal (cloud mask) on Today",
            "Core data and products, CC BY 4.0 (EUMETSAT Data Policy)", SatelliteWms.Attribution(DateTime.UtcNow.Year)),
        new AboutSource("Astronomy Engine", "Sun, Moon and target positions", "MIT", "Astronomy Engine by Don Cross (CosineKitty)"),
        new AboutSource("Avalonia", "The window and its controls", "MIT", "Avalonia UI, avaloniaui.net"),
        new AboutSource("Skia, HarfBuzz and ANGLE", "Drawing the window, its text and the pictures", "BSD 3-Clause (Skia, ANGLE) and MIT (HarfBuzz, SkiaSharp, HarfBuzzSharp)",
            "Skia and ANGLE by Google and contributors, HarfBuzz by its contributors, SkiaSharp and HarfBuzzSharp by Microsoft and contributors"),
        new AboutSource("LibVLC and LibVLCSharp", "The site camera's live stream on the Site page", "LGPL 2.1 or later; some VLC plugins are GPL 2 or later",
            "VLC and LibVLCSharp by VideoLAN and contributors, videolan.org"),
        new AboutSource("Source Sans 3 and Source Serif 4", "The interface fonts", "SIL Open Font License 1.1",
            "Source Sans 3 and Source Serif 4 by Adobe, Paul D. Hunt and Frank Grießhammer (Google Fonts)"),
        new AboutSource("LibGit2Sharp and libgit2", "Data sync of the data folder, used only when you sign in", "MIT; libgit2 is GPL 2 with a linking exception",
            "LibGit2Sharp and libgit2 by their contributors, libgit2.org"),
        new AboutSource("MQTTnet", "The pier light through zigbee2mqtt, used only when a Site has one", "MIT",
            "MQTTnet by its contributors, github.com/dotnet/MQTTnet"),
        new AboutSource("Ko-fi button", "The \"Support me on Ko-fi\" button on the startup screen", "Ko-fi brand asset from the Creator kit, unaltered",
            "The Ko-fi button is Ko-fi's own mark, ko-fi.com"),
        new AboutSource(".NET", "The runtime", "MIT", ".NET Foundation and contributors"),
    };
}
