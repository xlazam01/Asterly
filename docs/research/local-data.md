# Local data: what Jasno could download once and keep

Researched 2026-10-30 for issue #55. Research only. Nothing large was downloaded. The only measurement is the size of the eight cutouts already in Jasno's own cache folder. Short quotes are under 15 words; the rest is paraphrase. Builds on [hips2fits.md](hips2fits.md) and [weather-extras.md](weather-extras.md).

## Recommendation

1. **Do not pre-download a survey or a whole catalogue.** The full DSS2 colour HiPS is about 277 GB as JPEG (S3), and a cutout for every one of the 13,969 OpenNGC rows would be about 5.6 GB and 14,000 requests to a free service. Neither pays off for one user who images a few dozen targets a season.
2. **Keep the per-target cache and prefetch only the user's own shortlist.** A cutout is 0.4 MB measured (average of 8 files, range 0.15 to 0.57 MB). 100 targets are about 40 MB. Prefetch means one request every 1 to 2 seconds, in order, started by adding a target to a project or shortlist. This changes the "no background prefetch" line in hips2fits.md, so it needs the owner's decision.
3. **Fetch one unrotated master image per target and rotate and crop it locally.** A 2.0 degree square at about 3 arcsec/px (2400 x 2400) covers any position angle of a 1.5 x 1.0 degree field and costs about 1 MB (estimate, not measured). Then frame placement, rotation and mosaic panels work offline, with one fetch per target instead of one per rotation value. This is the best gain per megabyte in this note.
4. **Add Hα (Finkbeiner) as a second, optional layer, per target, same cache.** The whole HiPS is about 1.1 GB (see table) but a cutout of a 1.5 degree field is only a few tens of KB because the survey is coarse. Fetch per target. Pan-STARRS and 2MASS: later, per target, only if the owner wants them.
5. **Bundle only what is small and licensed for it.** OpenNGC is already bundled (3.9 MB, 0.9 MB gzipped, CC BY-SA 4.0). Ephemerides need no download (Astronomy Engine computes them).
6. **Sky darkness (#9): do not ship the atlas.** The World Atlas GeoTIFF is 2.9 GB and licensed CC BY-NC 4.0. Let the user point Jasno at a copy they downloaded themselves, read one value per Location, and store only that value and its source in the profile.
7. **Optional, opt-in, per Site, a few kB each:** PVGIS terrain horizon as a starting point for the horizon editor, and Open-Meteo climatology for "typical clear nights this month". Both send the Site's coordinates to a third party.
8. **Stay online:** forecasts (MET Norway, 7Timer), live NINA state, satellite element sets (they age in days), Kp and solar-wind data.
9. **Cache hygiene** (needed whichever of the above is chosen): a size cap, a "clear cache" action, a "last fetched" source line per image. `Cutouts.cs` has a hash-named folder under `%LOCALAPPDATA%\Jasno\cutouts` but I found no size cap or clear action in it.

## Table

Size column: **measured** = from files on this machine, **source** = stated by the provider, **estimate** = my arithmetic, labelled.

| Data | Source | Licence / rules (as read) | Size | Update rate | Offline value | Effort | Recommendation |
|---|---|---|---|---|---|---|---|
| DSS2 colour cutout, 1.5 x 1.0 deg, 1800 x 1200 jpg | CDS hips2fits (S1) | HiPS packaged ODbL-1.0; images © STScI/Caltech/AAO/AURA, credit line required (S2, hips2fits.md); no stated rate limit or caching rule | **0.4 MB measured** (0.15 to 0.57) | Static (last HiPS release 2019) | High: framing offline | Done (v1) | Keep, per target |
| DSS2 colour master for local rotate/crop, 2.0 deg square, 2400 x 2400 | same | same | about 1 MB (estimate, 0.186 B/px from the measured files) | Static | High: any angle, mosaic panels, no re-fetch | Small | **Yes** (needs owner OK, see below) |
| DSS2 colour, whole survey | CDS HiPS, mirrors | same | **277 GB** JPEG, 85 GB WebP, order not stated (S3) | Static | Low | Large | **No** |
| DSS2 colour at 3 arcsec/px, whole sky as own tiles | derived | same | about 11 GB (estimate: 59 Gpx x 0.186 B/px, star density varies) | Static | Low | Large | **No** |
| Pan-STARRS1 colour cutout | STScI PS1 cutout service (S5), or CDS HiPS | Cutout cap 6000 px, at most 10 threads, "excessive rates" may be blocked; no licence or acknowledgement text on the service page read (S5). Credit text exists in the PS1 papers and archive (S6, partial) | Not measured. FITS is full 0.25 arcsec/px, so a 1.5 deg field is about 21,600 px wide and over the cap; use JPEG with a display size | Static (DR2 2019) | Medium: deeper, sharper than DSS2, no Hα | Medium | Later, per target. Declination coverage (north of about -30) not confirmed in the pages read |
| 2MASS colour (near-IR) | CDS HiPS `CDS/P/2MASS/color` (S7) | Copyright CNRS/Unistra; data rights point to the IPAC 2MASS page (not read) | Whole survey: order 9, 998 Gpix per the HiPS list (S7); cutout not measured | Static | Low for imaging | Small | Skip for now |
| H-alpha, Finkbeiner composite (WHAM + VTSS + SHASSA) | CDS HiPS `CDS/P/Finkbeiner` (S8) | ODbL by Unistra/CNRS; obs_copyright "Composite map by Douglas Finkbeiner (2004)" | Whole HiPS `hips_estsize = 1112337` (kB per the HiPS spec, so about 1.1 GB; unit not restated on the page read). Cutout of a 1.5 deg field: tens of KB (estimate; pixel scale 0.01431 deg, about 105 px across) | Static | Medium: shows emission nebulosity for narrowband choice | Small | Yes, optional layer, per target |
| H-alpha, SHASSA (south, dec below +15) | CDS HiPS `CDS/P/SHASSA/*` (S8) | not read in this pass | not read | Static | Same as above but Finkbeiner already includes it | Small | Skip; Finkbeiner covers it |
| Catalogue (names, sizes, magnitudes, surface brightness) | OpenNGC (already bundled) | CC BY-SA 4.0, keep attribution and share-alike (repo README) | **3.9 MB csv, 0.9 MB gzip, 13,969 rows (measured)** | Release-based | Already offline | Done | Keep. Check on each release |
| Per-object extras (distance, other names, alternative sizes) | SIMBAD / VizieR TAP | CDS asks for an acknowledgement line (S9); no rate limit text found | Bytes per object | Rolling | Low | Medium | On demand only, cache the answer. Not needed for v1 |
| Finder charts | None needed | n/a | n/a | n/a | The DSS cutout plus the frame outline is the finder chart | Done | No separate download |
| Thumbnails of finished photographs | Various | Third-party copyright, no common licence | n/a | n/a | Low | Not worth it | **No** (rights risk) |
| Moon and planet ephemerides for a season | Astronomy Engine (MIT), computed in the engine | MIT | 0 (computed) | Never | Already offline | Done | No download. JPL Horizons has no usage terms on its API page (S10) and is not needed |
| Terrain horizon for a Site | PVGIS `printhorizon` (EU JRC) (S11) | GET only, no AJAX/CORS, 30 calls/s per IP; licence not stated on the page read | Under 10 kB per Site (estimate) | Static | Medium: starting horizon for a new Location in the editor (#145). Terrain only, no trees or buildings | Small | Yes, opt-in, once per Location. Read the JRC data policy first |
| Sky darkness: World Atlas 2015 (Falchi et al.) | GFZ Data Services | **CC BY-NC 4.0** (changed Nov 2019), 2.9 GB GeoTIFF, 30 arcsec grid, artificial light only (S12) | 2.9 GB for the file; **a few bytes** once a Site value is read | Static (2015 data) | High for #9 | Medium | User downloads it themselves, Jasno reads one value. Non-commercial licence matters for the later paid split |
| Sky darkness: VIIRS annual night lights | Earth Observation Group, Mines (S13) | "Many" products CC BY 4.0, details in a linked document; registration not stated | Not listed on the page read | Yearly | Same use, newer than the Atlas | Medium | Alternative for #9; confirm product, size and licence before choosing |
| Weather climatology for a Site | Open-Meteo historical API (S14) | Data CC BY 4.0. Free tier is non-commercial: under 10,000 calls/day, 5,000/hour, 600/minute, per IP. The terms page does not address caching | Estimate: ten years of hourly cloud cover about 1 MB raw, a 12 x 24 table about 3 kB | Yearly | Medium: season outlook ("typical clear fraction for this month") | Medium | Optional, opt-in, store the aggregate only. Commercial use needs a paid plan |
| Satellite and ISS pass tables | CelesTrak GP (S15) | One download per data update (every 2 hours); repeats get HTTP 403; over 50 errors in 2 hours gets the IP firewalled; cache locally | Active list covers over 10,000 satellites, size not stated | Every 2 hours, 2 to 3 sets a day | Low: element sets age in days | Medium | Stay online, not v1. If added, fetch only the stations group |
| Kp and solar indices | NOAA SWPC JSON, NCEI archive (S16) | No usage text on the page read | Small | Not stated | Low | Small | Stay online, not v1 |
| Forecasts, live NINA state | MET Norway, 7Timer, NINA API | See weather-extras.md | n/a | Hours | None | n/a | **Online only** |

## Politeness rules if any bulk pull is approved

- Sequential requests, one every 1 to 2 seconds, a hard cap per session, identifying `User-Agent: Jasno/<version> (+https://github.com/xlazam01/Jasno)`.
- Resume: skip any key that is already in the cache; write to a temp file and rename; stop on the first non-200 and do not retry in a loop (CelesTrak shows what happens otherwise).
- Cache folder outside the repo, a user-set size limit (default suggestion 500 MB), least recently used first, a "clear cache" action, and a source and date per file.
- Credit lines stay next to every image (hips2fits.md).
- Ask the owner before the first large pull: filename or key list, source and size stated first.

## Corrections and open points

- **Pixel scale in hips2fits.md is probably wrong.** It says `hips_pixel_scale = 0.229` arcsec/pixel. The properties file (read through the ESAC mirror, S2) says `2.236E-4`, which is degrees, so about 0.805 arcsec/px. A 1.5 degree field at native scale is then about 6,700 x 4,500 px (30 MP), under the 50 MP limit, not 370 MP. The 1800 x 1200 recommendation still holds because plate resolution is about 1 arcsec. I did not edit hips2fits.md in this change.
- `alasky.cds.unistra.fr` and its mirrors refused connections from this machine during this pass, so no new cutout was requested and no per-target size for Hα or Pan-STARRS was measured. Figures from the HiPS properties were read through the ESAC mirror or from search snippets.
- Not confirmed from a primary source: PS1 declination coverage and acknowledgement text, 2MASS data rights, SHASSA properties, whether CDS accepts bulk pulls of cutouts, the PVGIS data licence, SWPC usage terms, whether a point value can be read from the Falchi file without downloading all of it, the VIIRS file sizes and any registration.
- The DSS copyright page is only quoted second-hand here (S4). The existing position stands: treat the images as copyrighted and for personal planning only. A free-use reading found on a Wikimedia thread is not an STScI statement and was not relied on.
- Decisions for the owner: (a) allow shortlist prefetch, (b) allow the 2.0 degree master image, (c) which optional sources to add (Hα, climatology, PVGIS horizon), (d) how to get the sky-darkness value given the non-commercial licence.

## Sources

- S1: https://alasky.cds.unistra.fr/hips-image-services/hips2fits (read 2026-10-21, see hips2fits.md)
- S2: https://skies.esac.esa.int/DSSColor/properties (DSS2 colour HiPS properties: order 9, 512 px JPEG tiles, release 2019-05-07, pixel scale 2.236E-4)
- S3: Boch, IVOA Interop May 2023, https://wiki.ivoa.net/internal/IVOA/InterOpMay2023Apps/IVOABologna2023-TBoch-Apps1.pdf (277 GB JPEG and 85 GB WebP test on DSS2 colour; via search snippet)
- S4: https://archive.stsci.edu/dss/copyright.html and mirrors such as https://ned.ipac.caltech.edu/help/dss_copyright.html
- S5: https://outerspace.stsci.edu/spaces/PANSTARRS/pages/298812251/PS1+Image+Cutout+Service
- S6: https://panstarrs.stsci.edu and the Chambers et al. 2016 paper, https://arxiv.org/abs/1612.05560 (via search snippet)
- S7: https://aladin.cds.unistra.fr/hips/list and https://ftp.ias.u-psud.fr/CDS_P_2MASS_color/properties (via search snippet; properties file not opened)
- S8: https://alasky.cds.unistra.fr/FinkbeinerHalpha/properties and https://dc.g-vo.org/rr/q/lp/custom/CDS/P/Finkbeiner (via search snippet)
- S9: https://cds.unistra.fr/help/acknowledgement
- S10: https://ssd-api.jpl.nasa.gov/doc/horizons.html
- S11: https://joint-research-centre.ec.europa.eu/pvgis-photovoltaic-geographical-information-system/getting-started-pvgis/api-non-interactive-service_en
- S12: GFZ Data Services record for Falchi et al. (via search snippet), paper at https://arxiv.org/abs/1609.01041
- S13: https://eogdata.mines.edu/products/vnl/
- S14: https://open-meteo.com/en/terms
- S15: https://celestrak.org/NORAD/documentation/gp-data-formats.php
- S16: https://www.spaceweather.gov/content/data-access
- Local measurement: `%LOCALAPPDATA%\Jasno\cutouts`, 8 files, 3.14 MB, 2026-10-30. OpenNGC size from `catalogue/openngc/NGC.csv`.
