# More survey image sources and offline copies

Researched 2026-11-14 from web search results only; no page was opened in full and nothing was downloaded. Treat figures as search-snippet level until checked on the source page.

## What NINA does (the model the owner pointed to)
- Framing Assistant image sources: online sky surveys (internet needed), an Offline Sky Map (drawn map, no survey pixels) and a local cache of images. [NINA framing docs](https://nighttime-imaging.eu/docs/master/site/tabs/framing)
- A prerendered whole-sky cache is a separate download from the NINA site, about 2 to 3.3 GB depending on version (a 2 GB variant has no thumbnails). Its plates come from hips2fits with the DSS survey. The folder is set in NINA's options ("Sky Survey cache folder"); it must be unpacked at its final location. [download page](https://nighttime-imaging.eu/download/), [AstroWhat note](https://astrowhat.com/articles/setting-up-a-pc-with-n-i-n-a.18/page/offline-cache-for-framing-assistant.173/)
- Every image that was downloaded or plate-solved is cached automatically; a setting turns automatic saving off so the shipped cache stays unchanged. [changelog](https://www.softpedia.com/progChangelog/Nighttime-Imaging-N-Astronomy-Changelog-264150.html)
- Other tools: KStars has disk and memory cache limits for HiPS overlays; Deep-Sky Planner keeps DSS images locally. [KStars HiPS](https://kstars-docs.kde.org/ja/user_manual/hips.html), [DSP help](https://www.knightware.biz/community/public/dsp9/WebHelp/topics/idh-dss.htm)

## Polaris
Nothing found on how Polaris (NINA on Linux, the second Jasno station) fetches or stores target images. Search returned only unrelated apps. Not confirmed; check on the owner's Polaris install (its cache or settings folder) rather than guess.

## What Jasno has now
`CDS/P/DSS2/color` through hips2fits (two hosts), then SkyView DSS2 red; one jpg per request key in `%LOCALAPPDATA%/Jasno/cutouts`, kept for good (`src/Planner.Core/Cutouts.cs`). `docs/research/local-data.md` already gives sizes: about 0.4 MB per cutout, whole DSS2 colour HiPS 277 GB (no), H-alpha Finkbeiner about 1.1 GB.

## Proposed shape (owner's choices, 2026-11-14)
1. A survey list behind one interface: DSS2 colour (today), Pan-STARRS, 2MASS, H-alpha Finkbeiner; each with its own credit line and cache key (the key already includes the survey). A picker on the Framing tab; fallback order stays.
2. Prefetch for the shortlist and projects: one master image per target, rotated and cropped locally (local-data.md, point 3); sequential, 1 to 2 s apart. Decided (owner, 2026-11-15 and 2026-11-16): background downloading is allowed for the shortlist prefetch and for region packs, and hips2fits.md says so.
3. Region packs: pick an area, download the HiPS tiles for it into a local folder, cut frames from them offline. Size grows with area; show the estimate before the download and let the user delete a pack.
4. Local HiPS folder: a setting that points at an on-disk HiPS (a region pack or one the owner already has) and is tried before the network.

## Licences (checked 2026-11-16, search results only; read the linked pages before writing the credit lines)
- **Pan-STARRS (PS1)**: STScI grants a non-exclusive, royalty-free, worldwide licence to use, reproduce and publicly display PS1 survey data ([AWS Open Data entry](https://registry.opendata.aws/panstarrs)). Credit PS1 and cite Chambers et al. 2016; acknowledgement text on the [MAST attribution page](https://archive.stsci.edu/acknowledgments.html). Fine for a credited cutout in the app and for a local cache.
- **2MASS**: images are public domain; the project asks for a credit, short form "courtesy of 2MASS/UMass/IPAC-Caltech/NASA/NSF" ([2MASS gallery note](https://ipac.caltech.edu/2mass/gallery/aboutimages.html), [Explanatory Supplement](https://www.ipac.caltech.edu/2mass/releases/allsky/doc/sec1_8b.html)). Note the IRSA image server gives lossy-compressed images; hips2fits is the route.
- **H-alpha (Finkbeiner 2003)**: distributed by SkyView/HEASARC, HEALPixed by CDS; credit Finkbeiner (2003). No separate licence text found.
- **CDS hips2fits / HiPS**: no terms-of-use page found; CDS asks for the acknowledgement "This research made use of hips2fits, a tool developed at CDS, Strasbourg, France". The CDS HiPS licence is itself still an open question at the IVOA ([2023 talk](https://wiki.ivoa.net/internal/IVOA/InterOpNov2023DCP/IVOATucson2023-TBoch-DCP.pdf)), so survey licences are taken to carry over.
- Rule for Jasno, same as for DSS: pictures and region packs are fetched by the user's own app into the user's own cache, never bundled with Jasno or redistributed; every picture shows its survey's credit line plus the hips2fits credit.

## Built (#326, 2026-11-16)
- Surveys: the Framing picker offers DSS2 colour, Pan-STARRS (`CDS/P/PanSTARRS/DR1/color-z-zg-g`, Aladin's default PS1 colour), 2MASS (`CDS/P/2MASS/color`) and H-alpha (`CDS/P/Finkbeiner`). IDs, coverage and service URLs read from the CDS MocServer records on 2026-11-16: PS1 covers 78 % of the sky (declination -30 and above), order 11; 2MASS order 9; Finkbeiner order 3 with 128 px tiles (about 51 arcsec per pixel), so it shows where the H-alpha is, not its detail.
- Credit lines, read on the source pages on 2026-11-16: MAST acknowledgements (PS1: the long PS1 acknowledgement plus a request to cite Chambers et al. 2016; the app shows a short line naming PS1, the PS1 Science Consortium as in the HiPS `obs_copyright`, Chambers et al. 2016 and MAST); 2MASS image policy (the full acknowledgement is preferred, and the short form "courtesy of 2MASS/UMass/IPAC-Caltech/NASA/NSF" is offered when space is short, which it is under a picture); Finkbeiner: the HiPS properties give `obs_copyright` "Composite map by Douglas Finkbeiner" and `bib_reference` 2003ApJS..146..407F. The hips2fits line is CDS's own acknowledgement, shortened.

- Local HiPS and region packs (built 2026-11-16, second PR of #326): a HiPS folder on disk (the owner's own or a region pack) is tried before the network in Cached and Offline, after the download in Online. Packs are HiPS tiles of the chosen survey around the selected target; the tile layout and the tile sizes behind the estimate were measured on the IRSA and ESA mirrors because CDS was down that day (hips2fits.md, section 6).

## Open
- Polaris behaviour (above).
- Per-cutout size for Pan-STARRS and 2MASS: not measured. Per-tile size for Pan-STARRS: not measured (only CDS serves the colour HiPS Jasno uses); the estimate takes 100 kB.
- Whether to also import NINA's own offline cache folder: answered, it is read in place (`NinaSkyCache`, docs/research/offline-sky-images.md); it is not a HiPS.
- Sky coverage: Pan-STARRS covers dec above about -30; DSS covers the whole sky.
