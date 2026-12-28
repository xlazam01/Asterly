# hips2fits and CDS/P/DSS2/color: findings

Researched 2026-10-21 from primary sources only. No images were downloaded; only the service page, the HiPS properties file and the STScI pages were read. Short quotes are under 15 words; the rest is paraphrase.

Sources used:
- S1: https://alasky.cds.unistra.fr/hips-image-services/hips2fits (service page, parameters, limits)
- S2: https://alasky.cds.unistra.fr/DSS/DSSColor/properties (HiPS properties for CDS/P/DSS2/color)
- S3: https://archive.stsci.edu/dss/acknowledging.html (STScI DSS acknowledgement)
- S4: https://archive.stsci.edu/dss/copyright.html (STScI DSS copyright)
- S5: https://cds.unistra.fr/legals/ (CDS terms)
- S6: https://cds.unistra.fr/help/acknowledgement/ (CDS acknowledgement)
- S7: https://raw.githubusercontent.com/astropy/astroquery/main/astroquery/hips2fits/core.py (reference client)

## 1. hips2fits GET URL format and parameters

Endpoints (S1): `https://alasky.cds.unistra.fr/hips-image-services/hips2fits` and a mirror `https://alaskybis.cds.unistra.fr/hips-image-services/hips2fits`. The service allows GET and OPTIONS (observed in the HTTP `allow` header). No OpenAPI page was found at `.../api-docs` (404); S1 is the only parameter reference.

Parameters (S1):

| Parameter | Meaning |
|---|---|
| `hips` | HiPS ID or keyword. Required. If several match, one is picked at random, so use the full ID `CDS/P/DSS2/color`. |
| `width`, `height` | Output size in pixels. Required. |
| `projection` | e.g. SIN, TAN, MOL, AIT, CAR, CEA, STG. Required unless `wcs` is given. |
| `fov` | Sky size in decimal degrees, applied to the largest image dimension. Required unless `wcs` is given. |
| `ra`, `dec` | Centre in decimal degrees. Required unless `wcs` or `object` is given. |
| `coordsys` | `icrs` (default) or `galactic`. |
| `rotation_angle` | Decimal degrees, default 0 (see section 4). |
| `object` | Sesame-resolved name instead of ra/dec. |
| `wcs` | Alternative: full WCS as JSON string. |
| `format` | `fits` (default), `jpg` or `png`. |
| `min_cut`, `max_cut`, `stretch`, `cmap` | Contrast options, jpg/png only. Defaults 0.5%, 99.5%, `linear`, `Greys_r`. Their effect on a colour HiPS was not tested (no images fetched). |

Limits (S1): "Dimension (width x height) of the cutout can not exceed 50 million pixels." No rate limit, per-IP quota or fair-use text is given on S1 or S5. The reference client (S7) sets no User-Agent and states no rate limit.

Example URL (constructed from S1, not requested):

```
https://alasky.cds.unistra.fr/hips-image-services/hips2fits?hips=CDS%2FP%2FDSS2%2Fcolor&width=1800&height=1200&projection=TAN&coordsys=icrs&ra=83.82&dec=-5.39&fov=1.5&rotation_angle=0&format=jpg
```

## 2. Terms of use and usage policy

- S1 has no formal terms. Its only request is a citation line: "This research made use of hips2fits" plus the service URL, noting the service is provided by CDS.
- S5 (CDS legal terms): use of CDS web services is free with no registration. Users should cite the data source (and DOI if any) and name the CDS service that supplied it. Each dataset carries its own licence. Logo use needs credit to CDS; other (especially commercial) logo use needs written consent. CDS may change or suspend services without notice. Automated access through APIs is acknowledged as a normal mode; no bulk-access limits are stated.
- S6 asks for Aladin acknowledgement (Bonnarel et al. 2000 and the Aladin Lite papers). It says nothing on HiPS or hips2fits.
- No requirement for an identifying User-Agent was found in any CDS source. No non-commercial clause was found for the service itself; the DSS data carry their own copyright (section 3).
- Caching: nothing in the sources read forbids it. A desktop app that requests one cutout per target and keeps it locally is consistent with the stated terms and is light load, but explicit CDS approval of this pattern is not documented.

## 3. Survey CDS/P/DSS2/color: licence and credit

From the properties file (S2):
- `hips_license = ODbL-1.0` (HiPS packaging licence).
- `obs_copyright = Digitized Sky Survey - STScI/NASA, Colored & Healpixed by CDS`, with `obs_copyright_url = http://archive.stsci.edu/dss/copyright.html`.
- `hips_copyright = CNRS/Unistra`.
- `creator_did = ivo://CDS/P/DSS2/color`, `hips_doi = 10.26093/cds/aladin/ht9n-7r`, `bib_reference = 1996ASPC..101...88L`.
- `obs_ack` is a long text beginning "The Digitized Sky Surveys were produced at the Space Telescope Science Institute under U.S. Government grant NAG W-2166." It matches the STScI acknowledgement (S3) plus a closing sentence saying ESO provides supplemental funding for the STScI sky-survey work.
- Other properties: `hips_pixel_scale = 0.229` (arcsec/pixel at order 9), `hips_tile_format = jpeg`, `obs_title = DSS colored`, epoch 1975-1999.

STScI (S3): investigators are "requested to include these acknowledgments" in publications. The text covers STScI production under grant NAG W-2166, the Oschin Schmidt (Palomar) and UK Schmidt plate sources, the POSS-I and POSS-II funders, and the UK Schmidt operators. S4: the images are copyright of Caltech, the AAO Board, UK SERC/PPARC or AURA depending on the plate; plate-specific notice is in FITS headers (not available via jpg). S3 says all data are subject to that copyright. Neither S3 nor S4 explicitly grants or forbids commercial use; treat the images as copyrighted and shown for personal planning only.

Short credit string (derived from `obs_copyright`, S2): "Digitized Sky Survey, STScI/NASA. Colored and HEALPixed by CDS. Image service: hips2fits, CDS Strasbourg."

## 4. Meaning of rotation_angle

S1 says only: "Angle value (in decimal degrees) to be applied to the projection". astroquery (S7) documents it the same way and just forwards degrees. Neither source defines the sign or the reference. This is NOT confirmed from a primary source.

Practical inference only: with 0 the cutout is the standard sky view (north up, east left, presumably). Matching a sensor position angle (PA, degrees east of north, counter-clockwise on sky) therefore needs either `rotation_angle = PA` or `rotation_angle = -PA`; the sign must be determined by one test request (an asymmetric star pattern at rotation 30, compared with the unrotated image). Do this once during implementation and record the result here.

**Result (2026-10-21, two test cutouts of M31, 600 x 400, fov 1.5, rotation 0 and 30, requested with the owner's approval and not kept in the repo):** rotation 0 is north up and east left (M110 upper right, M32 below the centre). At rotation +30 M32 moved from straight below the centre to below and to the right (about 31 degrees) and the major axis of M31 turned from about 35 to about 65 degrees away from vertical. So **+rotation_angle turns the picture counter-clockwise on the screen**. Jasno's position angle is that of the sensor's long side (north through east), so `rotation_angle = 90 - PA` puts that side horizontal. The 90 - PA value itself was not requested; it follows from the two images.

## 5. Pixel size for a 1.5 x 1.0 degree field

- `fov` applies to the largest dimension (S1), so use `fov=1.5` with width:height = 3:2.
- Native DSS2 sampling is 0.229 arcsec/pixel (S2); 1.5 deg would be about 23,600 x 15,700 px at native scale (about 370 MP), over the 50 MP limit and pointless since plate resolution is about 1 arcsec.
- Recommended: `width=1800&height=1200` (3.0 arcsec/px, 2.16 MP, jpg), far under 50 MP. For a sharper preview use 2400 x 1600 (2.25 arcsec/px, 3.84 MP). Larger gives no real detail gain.
- For other sensor aspect ratios keep `fov` equal to the long side of the field.

## Recommendation for Jasno

- URL template: `https://alasky.cds.unistra.fr/hips-image-services/hips2fits?hips=CDS%2FP%2FDSS2%2Fcolor&width={w}&height={h}&projection=TAN&coordsys=icrs&ra={raDeg}&dec={decDeg}&fov={longSideDeg}&rotation_angle={rot}&format=jpg`, with w=1800, h=1200 for a 1.5 x 1.0 deg field. Fall back to `alaskybis` on failure.
- Credit line next to the image (always visible in the UI and in any export that embeds it): "Digitized Sky Survey, STScI/NASA. Colored and HEALPixed by CDS (CDS/P/DSS2/color). Cutout via hips2fits, CDS Strasbourg." Offer the full `obs_ack` text in an About or Credits view.
- User-Agent: not required by CDS, but send an identifying one anyway, e.g. `Jasno/<version> (+https://github.com/xlazam01/Jasno)`. This is a courtesy, not a documented rule.
- Caching rule: one request per (target, centre, fov, size, rotation) key; store the jpg in a local cache folder keyed that way and reuse it indefinitely (DSS is static; last HiPS release 2019); no automatic refresh; sequential requests with a short delay if several are needed. **Changed 2026-11-15 (owner's yes, #326):** with the survey image on, the shortlist (favourites and Project targets, single-frame only) is prefetched in the background, one request every 1.5 s, stopping at the first failure; pictures already cached are not asked for again (`SurveyPrefetch`). **Changed 2026-11-16 (owner, #326):** region packs may also download in the background, once the user picked the area and saw the size estimate, at the same pace and with the same stop on failure; nothing else downloads unasked. Built the same day: a pack fetches HiPS tiles (not hips2fits cutouts) from the survey's CDS HiPS server, its mirror on failure, one tile every 1.5 s, and is refused above 5000 tiles (section 6, `RegionPackDownload`). Cache stays local, is not committed to either repo and is not redistributed.
- Personal planning use only; treat the images as third-party copyrighted (S4).

## 6. HiPS tiles on disk (#326, checked 2026-11-16)

Region packs and a local HiPS folder cut the picture from HiPS tiles instead of asking hips2fits, so Jasno reads the HEALPix nested scheme itself (`Healpix`, `HipsFolder`). The layout of the pixels inside a tile is not spelt out in the sources read, so it was measured: on 2026-11-16 CDS (alasky) answered 404 "Page unavailable" to every request and alaskybis timed out, so the tiles came from the IRSA mirror of `CDS/P/DSS2/color` (`irsa.ipac.caltech.edu/data/hips/CDS/DSS2/color`, order 6) and the reference from SkyView (DSS2 red, 600 x 400, 1 degree, linear). Of the eight ways to lay a tile's HEALPix (x, y) into its image, one matched in all four fields, on three different faces: the pixel at (x, y) in the tile is the image's column y and row x, counted from the top left. Correlation with the SkyView picture: M31 (north polar face) 0.958, M42 (equatorial) 0.966, the Tarantula (south polar, saturated in DSS2 red) 0.780, near the pole (dec 89.3) 0.932; every other layout scored 0.61 or less. 20 tiles and 4 SkyView pictures were fetched (2 MB in all), one request every 1.5 s, and not kept in the repo. Tile sizes measured the same day: DSS2 colour order 6, 58 to 214 kB (about 100 kB); 2MASS order 6 and 9, 117 to 121 kB; Finkbeiner order 3 (128 px), 2 to 4 kB; Pan-STARRS not measured (CDS only).

## Not confirmed

- Sign and reference of `rotation_angle` (needs one test request).
- Any rate limit, quota or fair-use statement for hips2fits; none published on the pages read.
- Whether CDS prefers a particular User-Agent.
- Whether caching or local retention of cutouts is explicitly allowed; only the absence of a prohibition was verified.
- Commercial-use position for DSS images and hips2fits output; none stated (matters for the later paid split).
- Behaviour of `cmap` and cuts for the colour HiPS in jpg output.
- OpenAPI document location (`/api-docs` returned 404).
