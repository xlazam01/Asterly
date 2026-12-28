# Third-party material

## Fonts (bundled in the app)

| Font | Use | Licence | Source |
|---|---|---|---|
| Source Sans 3 (`SourceSans3-Regular`, `-Medium`, `-Semibold`, `-Bold.ttf`) | the interface text and chart labels | SIL Open Font License 1.1 | github.com/adobe-fonts/source-sans, `release` branch, `TTF/` |
| Source Serif 4 (`SourceSerif4-Regular`, `-Semibold.ttf`) | page headings | SIL Open Font License 1.1 | github.com/adobe-fonts/source-serif, `release` branch, `TTF/` |

The files and their licence texts are in `src/Planner.App/Assets/Fonts/` (`OFL-SourceSans3.txt`, `OFL-SourceSerif4.txt`). They were
downloaded on 2026-10-31 after the owner chose them (docs/adr/0008); they replace DM Sans and Newsreader, used from 2026-10-22. A glyph these fonts lack (the status-bar dots, the favourite star) is taken from the Windows system
fonts (`AsterlyFonts.WithAsterlyFonts` in `Program.cs`). Claude's own fonts (Styrene, Tiempos) are commercial and are not used.

## Data sources and libraries (shown in Settings, About, #141)

| Source | Use | Licence | Credit shown |
|---|---|---|---|
| MET Norway Locationforecast | cloud, temperature, humidity, wind, dew point, rain | CC BY 4.0 and NLOD | `MetNorwayClient.Attribution`: a short credit in the status bar beside the forecast status (full text in its tooltip) and on About |
| 7Timer! ASTRO | seeing and transparency | free for non-commercial use, no warranty | `SevenTimerClient.Attribution`: status bar credit and About, as above |
| Open-Meteo free forecast API (`api.open-meteo.com/v1/forecast`): ECMWF IFS 9 km (`ecmwf_ifs`), DWD ICON-D2 and ICON-EU (`dwd_icon_d2_native`, `dwd_icon_eu_native`), CHMI Aladin CZ (`chmi_aladin_cz_1km`) | hourly total, low, mid and high cloud of the other models, shown only as their agreement with MET Norway on the Weather meteogram and the week-ahead rows (#237); never part of a verdict, score or level. Off in Settings, Basic (Other models) and asked only while MET Norway is on; coordinates rounded to 0.01 degrees, an identifying User-Agent, one call for all four models, kept an hour in `%LOCALAPPDATA%\Asterly\weather`, an answer up to a day old used when offline | data CC BY 4.0; the free API is for non-commercial use only (a paid Asterly needs Open-Meteo's commercial plan) | `OpenMeteoClient.Attribution` ("Weather data by Open-Meteo.com"), linked to open-meteo.com under the meteogram and under the week-ahead rows whenever the models are shown, and on About |
| OpenNGC (Mattia Verga) | the NGC and IC catalogue | CC BY-SA 4.0 | on About |
| CDS hips2fits, DSS2 colour | the survey picture on Framing (Online or Cached only) | credit required; personal planning use (commercial use not settled) | `SkySurveys.Dss2Colour.Credit`, under every picture |
| CDS hips2fits, Pan-STARRS1 (`CDS/P/PanSTARRS/DR1/color-z-zg-g`) | the survey picture on Framing when chosen (#326) | STScI non-exclusive royalty-free licence to use, reproduce and display; credit PS1 and cite Chambers et al. 2016 | `SkySurveys.PanStarrs.Credit`, under every picture |
| CDS hips2fits, 2MASS (`CDS/P/2MASS/color`) | the survey picture on Framing when chosen (#326) | public domain; credit asked (short form allowed) | `SkySurveys.TwoMass.Credit`, under every picture |
| CDS hips2fits, Finkbeiner H-alpha (`CDS/P/Finkbeiner`) | the survey picture on Framing when chosen (#326) | credit Finkbeiner (2003); no separate licence text found | `SkySurveys.HAlpha.Credit`, under every picture |
| CDS HiPS tiles of the four surveys above (alasky, alaskybis mirror) | region packs on Framing, downloaded only when the user starts one (#326); kept in the user's own `%LOCALAPPDATA%` folder, never bundled or shared | the survey's own licence and credit, as for its cutouts | `SkySurvey.LocalCredit` under a picture cut from a pack or a local HiPS |
| N.I.N.A. offline sky map cache (nighttime-imaging.eu, Full download; DSS plates made with hips2fits) | framing pictures cut from the folder the owner unpacked in Settings (#326); Asterly never copies or redistributes the zip | DSS: STScI gave NINA distribution permission (NINA download page); DSS itself is CC BY-NC-SA 4.0 per STScI | `NinaSkyCache.Credit`, under every picture cut from it. Not on About yet |
| SkiaSharp with Skia, HarfBuzzSharp with HarfBuzz (through Avalonia) | drawing the window and its text; decoding the cache plates and encoding the cut picture | SkiaSharp and HarfBuzzSharp: MIT. Skia: BSD 3-Clause. HarfBuzz: MIT (Old Style) | on About |
| ANGLE (`Avalonia.Angle.Windows.Natives`) | drawing through Direct3D on Windows | BSD 3-Clause | on About |
| LibVLC (`VideoLAN.LibVLC.Windows`) with LibVLCSharp | the site camera's live stream (#227) | LibVLC and LibVLCSharp: LGPL 2.1 or later. Some of VLC's plugins, and libraries inside them, are GPL 2 or later, which Asterly's GPL-3.0-or-later allows | on About |
| MicroCom, Tmds.DBus (through Avalonia) | Avalonia's calls to Windows and Linux | MIT | in `licences/libraries.txt` of the zip |
| OpenStreetMap standard tiles (`tile.openstreetmap.org`) | the map on the Site page (#218): only the 3 x 3 tiles in view at the zoom shown, while the page is shown and Asterly is online, one request at a time; kept in `%LOCALAPPDATA%\Asterly\map-tiles` (not the synced data folder) by their caching headers, at least 7 days, then asked conditionally; Reload map in Settings › Sites asks again for kept tiles only; Offline asks nothing | ODbL data; the tile usage policy (read 2026-11-16: an identifying User-Agent, attribution on the map, viewport only, no pre-seeding or offline download, honour Cache-Control / Expires / ETag with a 7-day floor, conditional requests, no no-cache headers) | `SiteMap.Attribution` ("© OpenStreetMap contributors") on the map and on About |
| EUMETSAT EUMETView WMS (`view.eumetsat.int/geoserver`): MTG GeoColour (`mtg_fd:rgb_geocolour`), MTG fog / low cloud RGB (`mtg_fd:rgb_fog`), MSG cloud mask (`msg_fes:clm`), Natural Earth borders and coastlines (`backgrounds:ne_boundary_lines_land`, `backgrounds:ne_10m_coastline`) | the satellite loop on Today and the cloud check behind its "Sky now" signal (#457): one picture per frame for a box round the Site (EPSG:3857), the newest time read from the layer's own capabilities; asked only while Today is shown and the MET Norway forecast is on, one request at a time, an identifying User-Agent, at most every five minutes; kept in `%LOCALAPPDATA%\Asterly\sat-frames`, frames removed after 24 h | EUMETSAT Data Policy (read 2026-11-23 and 2026-11-28): Advanced Image Products (WMS visualisations, RGBs) and Derived Products (cloud mask) are Core data, CC BY 4.0, free for any use with attribution; the licensed class covers Level 1 numerical data only, which Asterly never asks for. No fair-use limit is stated for the WMS | `SatelliteWms.Attribution` ("Contains modified EUMETSAT Meteosat data <year>") on the picture and on About |
| Stellarium spherical landscape (the owner's own photo, xlazam01/stellarium-home-landscape) | the photo behind the Site page's dome and horizon strip | the owner's own | the landscape's name on the Site page |
| Astronomy Engine (Don Cross, `CosineKitty.AstronomyEngine`) | Sun, Moon and target positions | MIT | on About |
| Avalonia | the window and controls | MIT | on About |
| .NET | the runtime (bundled in the published zip, #72) | MIT | on About |
| LibGit2Sharp 0.32 with libgit2 (`LibGit2Sharp.NativeBinaries`) | git for data sync (`Planner.Sync`, #312, docs/adr/0010) | LibGit2Sharp: MIT. libgit2: GPL version 2 with a linking exception that allows linking the unmodified library into another program and distributing the result | on About |
| Ko-fi "Support me on Ko-fi" dark button (`support_me_on_kofi_dark.png` from the Ko-fi Creator kit, `storage.ko-fi.com/cdn/brandasset/v2/kofi_brandasset.zip`, more.ko-fi.com/brand-assets; downloaded 2026-11-21, unaltered) | the link to Asterly's Ko-fi page on the startup screen, by day (#448, docs/adr/0012); bundled in `src/Planner.App/Assets/kofi/` | Ko-fi brand asset offered to creators to link to their page; the kit holds no licence or readme, and the page asks only to follow Ko-fi's content guidelines | the button is Ko-fi's own mark; on About |
| MQTTnet 4.3 | MQTT for the pier light through zigbee2mqtt (`Planner.Core`, `Zigbee2MqttClient`, #233) | MIT | on About |

The published zip has a `licences` folder: `libraries.txt` lists every library that ships, with its exact version, licence and source, and
the licence texts are beside it. `tools/licences.ps1` writes it from the build itself and stops the build when a library has no text. The
texts come from the NuGet packages; `licences/` in the repository holds those that a package does not carry. When VLC, Avalonia or another
library with a text there is updated, check that its text is still the same.

About takes the weather and survey credits from the same constants the pages show, so the two cannot drift. A new source is added
here and to `About.Sources` (src/Planner.App/About.cs) in the same change.
