# Offline sky images: tiers, image types, how to get them

Researched 2026-11-15. Research only; no repo file other than this one was changed. Builds on [local-data.md](local-data.md), [hips2fits.md](hips2fits.md) and [more-image-sources.md](more-image-sources.md) and does not repeat them. Primary sources only (S1 to S21). Downloaded for measuring: 24 single DSS tiles (about 1.7 MB in all, S3), the survey list from the CDS MOC server (S2, 5 MB of JSON, no images), and from three NINA cache zips only the file directory, two small text files and one 0.95 MB image (S6, read with HTTP range requests; the zips themselves were not downloaded). Short quotes are under 15 words; the rest is paraphrase. "Estimate" means my arithmetic; "measured" means read from a file this session.

## Recommendation (short)

1. **The DSS colour picture Jasno draws today is already coarse: 6 arcsec/px.** `CutoutPlan` asks for 2.0 x the long side of the frame in 1800 px (`SingleFrameScale`, `LongSidePixels` in `Cutouts.cs`); for a 1.5 degree frame that is 3 degrees in 1800 px = 6.0 arcsec/px. HiPS order 6 is 6.4 arcsec/px (S1 formula), order 7 is 3.2. So **a local HiPS pyramid down to order 6 gives today's picture quality offline**, and order 7 gives twice the sharpness.
2. **Whole sky, DSS2 colour, JPEG tiles (estimates, 67 kB per tile = CDS's own survey average, S2/S3):** order up to 6 about 4.4 GB (65,532 tiles); up to 7 about 18 GB (262,140 tiles); up to 8 about 70 GB (1.05 M tiles); up to 9 is 281 GB (CDS figure, S2). Only the first two are sensible for one user.
3. **A catalogue-wide tier does not exist in practice.** A 2 degree box around each of the 13,308 non-duplicate OpenNGC rows already touches 47% of all order-9 tiles and 57% of all order-7 tiles (computed, section 2). Catalogue-wide collapses into "whole sky up to order 7". Subsets are cheap: the 107 Messier objects need about 0.2 GB at order 7 and 0.6 GB at order 8; the 223 objects larger than 10 arcmin about 0.4 and 1.3 GB.
4. **Build order:** (1) tile reader and cutter for a local HiPS folder, golden-tested against hips2fits; (2) region packs (order 7 default, order 8 optional) with a size estimate before download; (3) an "Offline sky" pack of the whole sky up to order 6 or 7, or an import of NINA's own cache if the owner has it; (4) cheap whole-sky context layers (Finkbeiner Hα, Mellinger) only if wanted. Keep per-target hips2fits for Pan-STARRS and 2MASS.
5. **Licence correction that matters for the free/paid split:** STScI's data-use page now says DSS images and the Guide Star Catalogs are under CC BY-NC-SA 4.0, forbidding for-profit use (S9). local-data.md and hips2fits.md say the licence is unstated. Redistribution of packs by Jasno is out; letting the user fetch their own copy is the safe path. NINA states that STScI gave it permission to distribute its DSS cache (S4), so permission can be had.
6. **Disk budget suggestion:** per-target cache 0.5 GB cap (as now); region packs 5 GB total cap, each pack shown with its estimate; whole-sky pack 5 GB (order 6) or 20 GB (order 7), opt-in; layers (Hα + Mellinger) under 1.2 GB.

## Corrections to the earlier notes

| Earlier statement | Finding | Source |
|---|---|---|
| hips2fits.md: `hips_pixel_scale = 0.229` arcsec/px, 1.5 degree field = 370 MP | The ESAC mirror's properties file says 2.236E-4 and the HiPS standard gives the unit as degrees, so 0.805 arcsec/px at order 9. My own check: sqrt(4 pi / 12) / (512 x 2^9) rad = 0.805 arcsec. The CDS master record in the MOC list does carry `0.229` (and unWISE and VPHAS carry the same number), which looks like a bad entry rather than a unit; the value is not credible as degrees or arcseconds. A 1.5 degree field at native scale is about 6,700 x 4,500 px = 30 MP, under the 50 MP limit. local-data.md already had this right. | S1 (unit), S3, S2 |
| local-data.md: whole DSS2 colour HiPS "277 GB, order not stated" | CDS's record: `hips_estsize = 281238744` (kB per the standard) = 281 GB, order 9, 512 px JPEG tiles. 277 GB (IVOA slide) is within 1.5%. | S1, S2 |
| local-data.md and hips2fits.md: DSS licence unstated, "treat as copyrighted, personal use" | MAST data-use page: DSS and GSC "not in the public domain"; may be used for scientific, educational and non-profit purposes including "software applications, and websites"; covered by CC BY-NC-SA 4.0, which forbids for-profit use. Colour DSS images keep the rights of the plates (Caltech, AAO Board, UK SERC/PPARC/STFC, AURA). The old URL `archive.stsci.edu/dss/copyright.html` now redirects to this page. | S9 |
| local-data.md: Finkbeiner cutout "about 105 px across" for 1.5 degrees | The CDS record is inconsistent: tile width 128 at order 3 means nside 1024 (0.057 degree/px, 26 px across 1.5 degrees), but `hips_pixel_scale = 0.01431` matches nside 4096. The map's own resolution is 6 arcmin FWHM, so either way it is a context layer, not a framing aid. | S2, S16 |
| more-image-sources.md: Pan-STARRS "dec above about -30" | Confirmed by STScI's Quick Facts ("North of declination -30 degree"); CDS sky fraction 0.76 to 0.78. | S10, S2 |

## 1. Tiers of objects

Tile counts, orders and sizes are for DSS2 colour (`CDS/P/DSS2/color`, JPEG, 512 px tiles). Pixel scale at order k is 0.805 arcsec x 2^(9-k): order 9 0.80, 8 1.6, 7 3.2, 6 6.4, 5 12.9, 4 25.8 (S1 formula, S3). Tile side is about 6.9 arcmin at order 9, 27.5 arcmin at order 7, 1.8 degrees at order 5.

Tile size: measured on 24 tiles at 4 places (M31, M42, NGC 7000, a high-latitude field), 12 to 133 kB each, order-wise means 60 (order 4), 73, 92, 87, 69 and 42 kB (order 9). Only 4 places, so treat as +/- 40%. CDS's own survey total divided by total tile count gives 67 kB, which I use for all estimates below.

| Tier | What | Tiles / requests | Size (estimate, 67 kB/tile) | Feasible? |
|---|---|---|---|---|
| (a) Shortlist / projects | one hips2fits JPEG per target (done, #326) | 1 request per target | 0.4 MB measured (local-data.md); 1 MB for a 2400 px master (estimate) | Yes, done. 100 targets about 40 to 100 MB |
| (b) Region pack, 100 deg2 (10 x 10 degrees) | tiles covering the area at one order | order 7: 480; order 8: 1,900; order 9: 7,600 | 32 MB / 128 MB / 510 MB (add about 15% for edge tiles) | Yes. Order 9 is 3 h at 1.5 s per request, so use order 7 or 8 |
| (b) Region pack, Orion (about 594 deg2, area from memory, not checked) | | order 7: 2,800; order 8: 11,300; order 9: 45,000 | 0.19 / 0.76 / 3.0 GB | Order 7 or 8 only |
| (c) Catalogue subset: 107 Messier, 2 degree box each | union of tiles | order 7: 2,979; order 8: 9,448; order 9: 32,904 | 0.20 / 0.63 / 2.2 GB | Yes at order 7 or 8 |
| (c) 223 rows with MajAx 10 arcmin or more | | 6,109 / 19,565 / 68,719 | 0.41 / 1.3 / 4.6 GB | Yes at order 7 or 8 |
| (c) 356 rows with MajAx 5 arcmin or more and max altitude 30 degrees or more at latitude 50.08 | | 8,702 / 28,262 / 99,791 | 0.58 / 1.9 / 6.7 GB | Yes at order 7 or 8 |
| (c) 9,322 non-duplicate rows reaching 30 degrees at latitude 50.08 | | 69,438 / 247,535 / 920,622 | 4.7 / 17 / 62 GB | Order 7 only; this is already most of "whole sky" |
| (c) all 13,308 non-duplicate rows (13,962 rows have coordinates; 651 are `Dup`, 3 `NonEx`) | | 112,356 / 397,836 / 1,474,866 | 7.5 / 27 / 99 GB | No; use (d) |
| (d) Whole sky, orders 0 to 6 | | 65,532 | about 4.4 GB (sample means: 5.6) | Yes, 18 h at 1 request per second, less with a few parallel requests |
| (d) orders 0 to 7 | | 262,140 | about 18 GB (22.7) | Yes if the owner wants it; 3 days at 1 per second, so needs a bulk path (section 3) |
| (d) orders 0 to 8 | | 1,048,572 | about 70 GB (77) | Not recommended |
| (d) orders 0 to 9 | | 4,194,300 | 281 GB (CDS figure) | No |
| (d) sky visible from a site, declination -10 and up (59% of the sphere), orders 0 to 7 | | about 155,000 | about 10 GB | Middle option |

How the (c) numbers were made: OpenNGC `NGC.csv` in this repo, a 2.0 degree square around each row (the size of Jasno's single-frame master) sampled every 0.04 degree, each sample converted to a HEALPix nested index, counted as a set. The altitude cut uses `data-samples/sites/example.json` (latitude 50.0755), not necessarily the owner's site. Counts are for one order; a full pyramid adds about one third. The script was run from the scratchpad and is not in the repo; it can go to `tools/` on request.

Per-target against tiles, for sparse targets: one hips2fits JPEG is 0.4 to 1 MB and one request. The same 2 degree box from order 7 tiles is about 25 to 36 tiles, 2 MB or more. Tiles only win when targets are dense (the union above), when offline use is the point, or when many rotations of one field are needed.

## 2. Image types and sources

Sizes are the CDS record's `hips_estsize` (kB, per S1) for the whole survey in all offered formats, so a JPEG-only copy is smaller. Resolution is from the same record (S2).

| Source | HiPS id and facts (S2) | Whole survey | Usefulness for Jasno | Recommendation |
|---|---|---|---|---|
| DSS2 colour | `CDS/P/DSS2/color`, order 9, 0.8 arcsec/px, JPEG only, all sky (moc 1), release 2019-05-07. Red from the red plates, blue from the blue plates, green their mean (S3) | 281 GB | What Jasno shows today | Local packs, section 1 |
| DSS2 red | `CDS/P/DSS2/red`, order 9, JPEG and FITS, all sky | 2.3 TB with FITS; the JPEG share is not stated (not confirmed) | Cleaner for nebulae than the colour; also Jasno's SkyView fallback | Per target only. No packs until the owner asks |
| DSS2 blue | `CDS/P/DSS2/blue`, 2.3 TB with FITS, 99.7% of sky | | No | Skip |
| Pan-STARRS DR1 colour (z, g-from-z, g) | `CDS/P/PanSTARRS/DR1/color-z-zg-g`, order 11, 0.2 arcsec/px, JPEG, 78% of sky; STScI says north of dec -30 (S10) | 1.2 TB | Deeper and sharper than DSS; no Hα | Per target via hips2fits. Whole-sky no. A region pack would have to stop at order 9 or 10 (not measured) |
| Pan-STARRS other colour | `color-i-r-g`, est 3.8 GB in the record, which is far below the z-zg-g figure; I do not trust it (not confirmed) | | | Do not rely on |
| 2MASS colour | `CDS/P/2MASS/color`, order 9, JPEG, all sky, release 2024-10-09 | 75 GB | Near-IR, shows dust and the Milky Way plane | Per target if wanted. Skip packs |
| Finkbeiner Hα composite | `CDS/P/Finkbeiner`, order 3, 128 px tiles, JPEG and FITS, all sky | 1.1 GB, about 1,020 tiles for orders 0 to 3 | 6 arcmin FWHM (S16): shows where emission is, not a framing aid | Whole-sky pull is cheap (about 1,000 requests); optional layer |
| VTSS Hα (north, dec above about -15) | `CDS/P/VTSS/Ha`, order 3, 1.6 arcmin/px (S14) | 1.1 GB | Part of Finkbeiner already | Skip |
| SHASSA Hα (south, dec below about +15) | `CDS/P/SHASSA/H`, order 4 | 4.5 GB | Part of Finkbeiner already; from latitude 50 it only reaches the southern part of the visible sky | Skip |
| Mellinger colour Milky Way | `CDS/P/Mellinger/color`, order 4, 25.8 arcsec/px, JPEG, all sky | 37 MB, about 4,100 tiles | Wide-field context (the survey's limiting magnitude is about 14) | Optional layer; copyright rules, section 4 |
| Northern Sky Narrowband Survey | simg.de HiPS `simg.de/P/NSNS/DR0_2/ohs8` and others; dec 76 down to about -16; best 6.4 arcsec, about 10 arcsec usable (S17) | not stated | False-colour [OIII]/Hα/[SII] for narrowband planning, which DSS cannot give | Interesting for the owner's narrowband targets; CC BY-NC-SA. Ask (section 5) |
| NINA "Offline Sky Map" (the option) | NINA's own object database drawn as circles, no images; images from the Sky Survey cache show on it (S5) | n/a | Nothing to import | Ignore |
| NINA Offline Sky Map **Cache** (the downloads) | See below | 3.3 GB / 1.4 GB / 471 MB | Whole-sky DSS or narrowband already on disk for NINA users | Optional import |
| Local HiPS folder | Any directory in HiPS layout (section 3) | any | The way to hold packs and mirrors | Build (it is the core) |

**What NINA's cache really is** (S4, S6, measured from the zip directories):

- Three downloads on NINA's download page: Full 3.3 GB (DSS, "distribution permission granted by" STScI, S4), Northern Sky 1.4 GB and starless 471 MB (Northern Sky Narrowband Survey, CC BY-NC-SA 4.0). The page credits hips2fits for the plates.
- Format: plain JPEG files plus one `CacheInfo.xml` index. Nothing proprietary. Full: 2,131 images of 2000 x 2000 px, each 300 arcmin (5 degrees) wide, 0.95 MB for the one I measured, mean 0.98 MB, 2.09 GB in all, so about 9 arcsec/px; each also has 75, 150 and 500 px thumbnails (6,386 files, 1.45 GB). Total 3.54 GB unpacked (the 2 GB variant without thumbnails is mentioned by AstroWhat, not by NINA, not confirmed).
- `CacheInfo.xml` has one `Image` element per file with RA (hours), Dec, Rotation 0, FoVW and FoVH (300), `FileName`, `Source` (`Hips2FitsSurvey` in the Full cache) and `Name`. Centres run on declination rings every 4.5 degrees with RA steps that widen toward the pole. File names are like `06_37_58_76_ 30_ 00__5.jpg` (note the spaces).
- Folder: the NINA Framing docs say solved and downloaded images are cached automatically and that Load Image looks for a cached image by the entered coordinates (S5). The setting name "Sky Survey Cache" folder comes from a forum post, not the docs (not confirmed). A setting to stop automatic saving, so the shipped cache stays unchanged, is mentioned in the changelog (not confirmed from NINA's own page).
- Another app can read it: it is a folder of JPEGs with an XML index, no encryption. Projection is presumably gnomonic (it comes from hips2fits with FoV and rotation 0) but I did not verify that against pixels (not confirmed). At about 9 arcsec/px it is 1.5 times coarser than Jasno's present 6 arcsec/px picture.
- Whether the owner already has this cache on the Windows station, the AstroPC or Polaris is not known (Polaris: see more-image-sources.md).

## 3. How to obtain each

**Directory layout (HiPS 1.0, S1).** `Norder<K>/Dir<D>/Npix<N>.<ext>` with D = floor(N / 10000) x 10000, so tile 10302 at order 6 is `Norder6/Dir10000/Npix10302.jpg`. Extensions `.jpg`, `.png`, `.fits`, lowercase. Root files: `properties` (key = value text), `Moc.fits` (recommended), `index.html`, `preview.jpg` (optional), and for orders 0 to 3 an optional `Allsky.<ext>` (order 3: 27 x 27 grid of reduced tiles). Orders 0 to 2 may be omitted. JPEG and PNG store rows top-down, unlike FITS. Properties used for planning: `hips_order`, `hips_tile_width` (512 here, 128 for Finkbeiner), `hips_tile_format` (space-separated list), `hips_estsize` (kB), `hips_pixel_scale` (degrees), `hips_status`, `hips_release_date`, `obs_copyright`, `obs_ack`, `hips_copyright`, `hips_license`. I checked the layout on the ESAC mirror: the paths I computed returned a tile at every order tried, and the order 7 M31 tile shows M31's disc.

**Hosts.** CDS master `alasky.cds.unistra.fr/DSS/DSSColor` (`hips_status = public master clonableOnce`, S2); ESAC mirror `skies.esac.esa.int/DSSColor` (`public mirror unclonable`, S3); IAS runs a node at `healpix.ias.u-psud.fr` (S7). Mirror rules: a copy is allowed only where copyright and the creator allow it, and only for surveys marked "clonable" (S1, section 5.4). Those rules are written for servers; a desktop app keeping a private cache is not addressed (not confirmed). From this machine the CDS static pages and tile paths answered with a CDS "Page unavailable" 404 while the CDS MOC server and the ESAC mirror answered; I did not find out why (not confirmed, may be this network). Jasno's code already falls back from `alasky` to `alaskybis`; an ESAC (or IAS) tile fallback would be a third host.

**Order choice and size per order.** Section 1 table: order 6 matches today's picture, order 7 doubles it, order 8 is 1.6 arcsec/px. The finest the plates support is about 1 arcsec (hips2fits.md), so order 9 (0.8 arcsec) is oversampling for most uses.

**Bulk-download tools.**

- No wget or rsync recipe for CDS tiles exists in the sources read; the HiPS standard says a mirror "can be done via wget, rsync, Hipsgen or any other method" (S1, section 5.4).
- **Hipsgen** (Aladin's `Hipsgen.jar`, needs Java) has a `MIRROR` action: `java -jar Hipsgen.jar in=<url> out=<dir> MIRROR`. It can be partial by `format=` (fits, png, jpg), `order=` (restricts the order) and `region=` (an inline ASCII MOC such as `order/npix npix-npix`, or a MOC FITS file); `-nice` slows the copy "to avoid overloading (and possibly being banned)"; `-nocheck` speeds up resume; a re-run copies only new tiles and the properties file (S7, S8). The manual was read through a Wayback copy because the CDS page was unreachable (S8). Hipsgen's own licence was not checked.
- Rate limits or fair use for tile access: **none found** at CDS, ESAC or IAS (CDS legals say bulk is not addressed and automated access is a normal mode, S21). The only numbers I found are the Pan-STARRS cutout service's: at most 10 simultaneous threads, and excessive rates may be blocked (S11). Keep the politeness rules in local-data.md (one request per 1 to 2 seconds, stop on the first non-200, no retry loops, identifying User-Agent) and ask CDS before any pull above about 20,000 tiles.
- **hips2fits batch**: one request per target, as now. Limits: 50 million output pixels (hips2fits.md). The astroquery client accepts only HiPS names hosted at CDS (S20); it has no local-HiPS mode. The server's source code is not linked from the docs (S20; the 2019 IVOA slides describe it as Python with a Rust HEALPix library, from a search snippet only, S22). CDS's own tutorial mentions a `hips2fits_cutout.py` for a local HiPS; I could not read the tutorial (CDS pages unreachable), so its existence and licence are not confirmed.

**Partial download by HEALPix cells covering a region.** Compute the cells at the chosen order that cover the region (a disc, a polygon, or a MOC), then fetch each tile at that order, plus the properties file. With Hipsgen this is `region=` plus `order=` and `format=jpg`. In Jasno a native C# downloader is simpler than shipping Java: cell covering by sampling (as in section 1) or with a cone query (cdshealpix has approximate cone, ellipse and exact polygon queries, S18), then `GET`, write temp file, rename. For a pack at order 8 also fetch lower orders only if zoom-out is wanted; otherwise one order is enough for cutting a frame. Mark a local copy `hips_status = ... partial` and adjust `hips_order` and `hips_tile_format` in its `properties` if it should stay valid HiPS (S1, 5.4).

**Cutting a framed picture from local tiles.** For each output pixel: pixel to tangent-plane offset (TAN, with rotation as in `PictureSky`), to RA/Dec, to the HEALPix nested index at the tile order (the cell number gives the tile; the lower 2 x 9 bits, de-interleaved into x and y, give the pixel inside the 512 x 512 tile, rows top-down for JPEG), then bilinear or nearest sampling; read the tile from a small LRU cache. Pixels in missing tiles stay blank. The in-tile bit order and the row flip are not confirmed by me; check them against one hips2fits image of the same field before trusting them (a golden test, like the rotation test in hips2fits.md). Libraries:

- `cdshealpix` (Rust, Apache-2.0 or MIT; Python package on PyPI; a WASM binding "not really maintained"): nested hash, cell vertices, cone and polygon cover (S18). No .NET build.
- NuGet `Healpix` 0.1.0, "C# port of Typescript implementation of HEALPix paper", about 2,700 downloads (S19): small and young; its licence and ang2pix/boundary coverage were not checked.
- The HEALPix project's C code (`healpix_bare`, BSD-3-Clause per a search result, not read) could be ported.
- Writing nested ang2pix directly is about 30 lines (the Python I used to build the tile paths in this note, with NumPy for the (c) counts; it returned existing tiles for every order). No .NET HiPS cutter library was found. Image decoding: ImageSharp or SkiaSharp, already needed for Avalonia bitmaps.

## 4. Licences, credit lines, redistribution

| Survey | Licence or rule as read | Credit line to show | Cache or bulk allowed? | Source |
|---|---|---|---|---|
| DSS (all colours) | CC BY-NC-SA 4.0, no for-profit use; scientific, educational, non-profit use incl. software and websites; rights held by Caltech, AAO Board, UK STFC, AURA by plate. HiPS packaging by CDS is ODbL-1.0 | `obs_ack` text from the properties (S3) plus "Colored and HEALPixed by CDS"; existing `CutoutPlan.Credit` is fine | Caching: nothing forbids it. Bulk from CDS: not addressed. Redistribution to other people: only under NC-SA, so Jasno must not bundle packs; NINA obtained STScI permission for its own cache (S4) | S9, S3, S4 |
| Pan-STARRS1 | No licence or data-use text found on STScI's pages (S10, S11); a suggested acknowledgement exists under "Credit where it is due" (S10), starting "The Pan-STARRS1 Surveys (PS1) and the PS1 public science archive have been made possible"; CDS packaging ODbL | Use that text plus Chambers et al. 2016 | Cutout service: at most 10 threads, no excessive rates (S11); bulk HiPS tiles not addressed | S10, S11, S2 |
| 2MASS | IPAC FAQ: images from the 2MASS galleries are in the public domain; acknowledgement requested "where possible" (S12); CDS record: copyright UMass and IPAC/Caltech, ODbL packaging | "Atlas Image obtained as part of the Two Micron All Sky Survey (2MASS), a joint project of UMass and IPAC/Caltech, funded by NASA and NSF" (paraphrase of S12) | No restriction found beyond credit; bulk not addressed | S12, S2 |
| Finkbeiner Hα | No licence or citation rule found; cite Finkbeiner 2003, ApJS 146, 407 (S16); CDS packaging ODbL | Composite by D. Finkbeiner (2004) per CDS record, plus the three input surveys | Not addressed | S16, S2 |
| SHASSA | Copyright Las Cumbres Observatory; scientific and educational use allowed with acknowledgement; commercial use needs written permission (S13) | "Southern H-Alpha Sky Survey Atlas (SHASSA), supported by the NSF" | Personal and educational yes; commercial no | S13 |
| VTSS | No licence; acknowledgement requested for research or other use, text on a linked page not read (S14) | Virginia Tech Physics, per CDS record | Not addressed | S14 |
| Mellinger | "Copyright 2000-2018 Axel Mellinger. All rights reserved."; download terms on a page not read (S15) | Credit to Mellinger | Do not redistribute; whether a private tile cache is acceptable is not confirmed | S15 |
| Northern Sky Narrowband Survey | CC BY-NC-SA 4.0 (S17); the NINA caches built from it say "freely used and distributed" under the same licence (S6) | Per S17: acknowledge WHAM and PPMXL, cite the RNASS article (DOI 10.3847/2515-5172/adfec7) | Yes within NC-SA | S17, S6 |
| CDS services | Free, no registration; cite data and the CDS service; each dataset has its own licence; bulk and rate limits not stated (S21) | "Cutout via hips2fits, CDS Strasbourg" as now | See above | S21 |

The free/paid split: DSS and NSNBS are non-commercial. A paid Jasno that ships or caches DSS pictures needs STScI's written position first (the data-use page points to the STScI archive help desk, S9). This is more pressing for offline packs than for the per-target cache, because the packs make Jasno a distributor of the data if it ever hosts them; downloading from CDS or ESAC at the user's request does not.

## 5. Ask the owner

1. Is the whole-sky pack wanted, and at which quality: order 6 (about 4.4 GB, same sharpness as today) or order 7 (about 18 GB, twice as sharp)? Or only region packs?
2. Is Jasno allowed to pull on the order of 65,000 tiles (order 6) or 260,000 (order 7) from CDS or ESAC in one go, over many hours, unattended and with a pause button? Or should I first write to CDS (and ask ESAC) about bulk access? Any bulk pull from a free service needs your yes before the first run, with the file list and size stated first.
3. Does NINA's Full offline cache already exist on the Windows station, the AstroPC or Polaris? If yes, an import path (read the folder, no download) may be enough for whole-sky offline framing at 9 arcsec/px.
4. Which extra layers: Finkbeiner Hα, Mellinger Milky Way, Northern Sky Narrowband Survey for narrowband targets, Pan-STARRS or 2MASS per target?
5. Is the NC-SA licence on DSS a problem for the later paid version, so that I should plan the STScI enquiry before building packs, or is the owner content with "private, personal use, user's own downloads"?
6. Which sites and horizon floor should "imageable" use (the 30 degree figure here was an example)?

## Not confirmed

- Any rate limit, fair-use or bulk policy for CDS, ESAC or IAS HiPS tiles; whether a private partial copy by an end-user app counts as mirroring under the HiPS standard.
- Why CDS static pages and tiles answered 404 from this machine while the MOC server and ESAC answered (network on my side, or a block); the hips2fits service page itself also returned a CDS "Page unavailable" page this pass, although hips2fits.md read it on 2026-10-21.
- Tile-size statistics for orders 5 to 9: 4 places only, so +/- 40%; all GB figures except the 281 GB total rest on the 67 kB average.
- Sizes of JPEG-only copies for DSS2 red, 2MASS, Pan-STARRS; the CDS Pan-STARRS `color-i-r-g` size (3.8 GB) looks wrong; Pan-STARRS HiPS tile sizes at orders 9 to 11 were not measured.
- In-tile pixel order and row flip for HiPS JPEG tiles (read from the standard's figures only through my own working check, not tested against pixels); gnomonic projection of the NINA cache images.
- The NINA "Sky Survey Cache" folder setting name and the auto-save toggle (forum and changelog, not NINA docs); NINA cache version numbers; the 2 GB variant.
- Licences of: NuGet `Healpix`, Hipsgen, the CDS `hips2fits_cutout.py`, `healpix_bare`.
- Pan-STARRS licence (none stated); Finkbeiner and VTSS licence (none stated); Mellinger download terms; the VTSS acknowledgement wording.
- Orion's area (594 deg2) is from memory.
- Hipsgen manual read through a Wayback copy (2024); the current CDS version may differ.
- Polaris behaviour (see more-image-sources.md).

## Sources

- S1: IVOA HiPS 1.0 Recommendation, 2017-05-19, https://www.ivoa.net/documents/HiPS/20170519/REC-HIPS-1.0-20170519.pdf (directory layout, properties, tile formats, pixel size formula, section 5.4 mirroring; read as PDF text)
- S2: CDS MOC server, HiPS records for all image surveys, https://alasky.cds.unistra.fr/MocServer/query?hips_service_url=*&dataproduct_type=image&fmt=json&get=record (read 2026-11-15; `hips_estsize`, order, pixel scale, status, copyright per survey)
- S3: ESAC mirror of DSS2 colour, properties https://skies.esac.esa.int/DSSColor/properties and 24 tiles under https://skies.esac.esa.int/DSSColor/Norder<k>/Dir<d>/Npix<n>.jpg
- S4: NINA download page, https://nighttime-imaging.eu/download/ (Misc section, the three cache zips, STScI permission, hips2fits credit)
- S5: NINA Framing docs, https://nighttime-imaging.eu/docs/master/site/tabs/framing (sources, Offline Sky Map, Cache option)
- S6: NINA cache zips, https://nighttime-imaging.eu/downloads/Setup/Releases/FramingAssistantCache_Full.zip, `..._NorthernSkyNarrowbandSurvey_OHS_withStars.zip`, `..._starless.zip` (central directory, `CacheInfo.xml`, `licence.txt`, one image, by HTTP range requests, 2026-11-15)
- S7: IAS HiPS mirror how-to (10 steps), https://idoc-projets.ias.u-psud.fr/redmine/projects/sitools2/wiki/HEALPix
- S8: Hipsgen reference manual, https://aladin.cds.unistra.fr/hips/HipsgenReferenceManual.html (read via a Wayback copy)
- S9: STScI MAST data use page (DSS and GSC licence and copyright holders), https://archive.stsci.edu/publishing/data-use (the old `https://archive.stsci.edu/dss/copyright.html` redirects here)
- S10: Pan-STARRS at STScI, https://outerspace.stsci.edu/display/PANSTARRS/ (Quick Facts, "Credit where it is due")
- S11: PS1 Image Cutout Service, https://outerspace.stsci.edu/spaces/PANSTARRS/pages/298812251/PS1+Image+Cutout+Service
- S12: 2MASS FAQ, https://www.ipac.caltech.edu/2mass/releases/allsky/faq.html
- S13: SHASSA acknowledgement, http://amundsen.astro.swarthmore.edu/SHASSA/ack.html
- S14: VTSS, http://www1.phys.vt.edu/~halpha/
- S15: Mellinger Milky Way panorama, https://www.milkywaysky.com/
- S16: Finkbeiner 2003, https://arxiv.org/abs/astro-ph/0301558 and https://faun.rc.fas.harvard.edu/dfink/skymaps/halpha/processing.html (via search snippets: 6 arcmin FWHM, VTSS, SHASSA, WHAM inputs)
- S17: Northern Sky Narrowband Survey DR0.2, https://www.simg.de/nebulae3/dr0_2
- S18: cdshealpix (Rust), https://github.com/cds-astro/cds-healpix-rust
- S19: NuGet Healpix 0.1.0, https://www.nuget.org/packages/Healpix (from the NuGet search API: description and download count only)
- S20: astroquery hips2fits docs, https://docs.astropy.org/projects/astroquery/en/latest/hips2fits/hips2fits.html
- S21: CDS legal terms, https://cds.unistra.fr/legals/
- S22: Boch et al., IVOA Interop Oct 2019, https://wiki.ivoa.net/internal/IVOA/InterOpOct2019Apps/Apps-TBoch-hips2fits.pdf (search snippet only)
- Local: `src/Planner.Core/Cutouts.cs` (picture scale), `catalogue/openngc/NGC.csv` (union counts), `data-samples/sites/example.json` (latitude 50.0755).

## Decision 2026-11-15 (owner): use NINA's cache
The owner chose to use the data on NINA's download page. Built (#326): Settings has "NINA sky map cache", the folder where the user unpacked the Full zip themselves (Jasno does not download or redistribute it). `NinaSkyCache` reads `CacheInfo.xml`, keeps only `Hips2FitsSurvey` plates with rotation 0, and cuts the requested north-up field through the tangent projection (SkiaSharp decodes and encodes). `NinaCacheCutoutSource` tries it before the network when the plates hold the whole field, saves the result as `<key>-nina.jpg` in the cutout cache, and credits NINA and CDS. A network picture already on disk is preferred (finer: about 6 against 9 arcsec/px). The shortlist prefetch then finds covered targets already cached and fetches nothing. Not checked against a real plate (only synthetic ones in tests): the Full zip was not downloaded. Plate seams are not blended. The narrowband caches are not used (other sources and licence).
