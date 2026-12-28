# Parts catalogue (#342)

Asterly ships a read-only catalogue of popular equipment parts. The user picks an entry in the Parts tab or in the first start wizard; Asterly copies it into the user's Parts. From then on it is the user's part. The catalogue holds parts only, no ready-made Rigs. Decided 2026-11-15 and 2026-11-16 (handoff, "Parts catalogue").

## Requirements

- **CAT-001 Catalogue files.** One JSON file per category in `catalogue/parts/`, all with the same `version`. Every entry has a stable id, vendor, model, the data sheet URL it was written from and the date that data sheet was checked (generic entries have neither and say `"generic": true`). The checks below run in CI (`CatalogueFileTests`).
- **CAT-002 Add from catalogue.** The Parts tab has *Add from catalogue* beside *New part*: search as you type (vendor or model), filter by category and vendor, the key values on each row.
- **CAT-003 Picking copies.** Picking an entry opens a new part filled from it; *Save part* writes it to the user's data folder like any new part. It is an ordinary part: editable and deletable, and a Rig picks it like any other. The file remembers the entry's id, the catalogue version and the values as copied. A filter picked while a filter set is open is added to that set as one more line.
- **CAT-004 Catalogue source.** A copied value shows the source `catalogue <version>`. A value the user changes becomes `manual`; *Reset* puts the catalogue value back. A value the data sheet does not give stays empty and is typed by the user (manual). *Unlink from catalogue* (owner, 2026-11-16) makes the whole part the user's own: every value manual with no catalogue source, no *Reset* to a catalogue value and no newer-catalogue updates offered; the saved file no longer names the entry.
- **CAT-005 The engine reads the user's part.** The catalogue fills a part once. The planning engine never reads the catalogue, so a new catalogue never changes a recommendation. When a newer catalogue changed an entry a part was copied from, the part shows the difference with *Apply*; nothing is overwritten without it.
- **CAT-006 Smart telescopes.** A smart telescope (Seestar, Dwarf, Vaonis, Unistellar, Celestron Origin) is one part that fills the telescope, camera and filters of a Rig. In v1 the engine uses its field of view and its minimum altitude only (no zenith keyhole, no field-rotation limit). Export says the device does not run NINA instead of writing a sequence.
- **CAT-007 First start wizard.** The wizard's Rig step offers the catalogue for the telescope and the camera, or one smart telescope.
- **CAT-008 Not listed?** *Request it* opens the GitHub issue form *Catalogue request* in the browser, prefilled with what the user typed. The app sends nothing by itself.

## Where entries come from

Entries are written by us from the vendor's own data sheet or product page: facts only (numbers, sensor names, filter bands), no vendor text or images, nothing copied from third-party databases. Each entry keeps the URL it was written from and the date it was checked. A value the data sheet does not give is left out (missing), never guessed. The catalogue files are published under the app's licence.

## File format

Each file in `catalogue/parts/`:

```json
{
  "version": "2026.11.1",
  "category": "telescope",
  "entries": [
    {
      "id": "askar-fra400",
      "vendor": "Askar",
      "model": "FRA400",
      "dataSheet": "https://...",
      "checked": "2026-11-16",
      "type": "petzval",
      "apertureMm": 72,
      "focalLengthMm": 400
    }
  ]
}
```

Where a value came from a second page of a vendor (a sensor's Bayer pattern from another camera maker's page), that page is listed in `alsoFrom`. Ids are lower case, letters, digits and `-`, unique across all files. A field that is not known is left out. Units are in the key (`Mm`, `Um`, `Nm`, `Kg`, `Sec`, `Deg`, `C`).

| File | `category` | Fields |
|---|---|---|
| `sensors.json` | `sensor` | `colour` (`colour` / `mono`), `bayer` (`RGGB`, `GRBG`, `GBRG`, `BGGR`), `resolutionX`, `resolutionY`, `pixelSizeUm`, `sensorWidthMm`, `sensorHeightMm`, `adcBits` |
| `cameras.json` | `camera` | `kind` (`astro`, `guide`, `planetary`, `dslr`, `mirrorless`), `sensor` (a sensor id), `colour`, `resolutionX`, `resolutionY`, `pixelSizeUm`, `sensorWidthMm`, `sensorHeightMm`, `adcBits`, `cooled`, `coolingDeltaC`, `backfocusMm` |
| `telescopes.json` | `telescope` | `type` (`refractor`, `newtonian`, `sct`, `rasa`, `rc`, `maksutov`, `petzval`, `lens`), `apertureMm`, `focalLengthMm`, `imageCircleMm`, `backfocusMm`, `reducers` (ids) |
| `reducers.json` | `reducer` | `type` (`reducer`, `flattener`, `reducerFlattener`, `comaCorrector`, `corrector`), `factor`, `backfocusMm`, `imageCircleMm`, `fits` (telescope ids) |
| `filters.json` | `filter` | `type` (`uvIrCut`, `lightPollution`, `dualBand`, `triBand`, `quadBand`, `narrowband`, `L`, `R`, `G`, `B`), `bands` (`[{ "line": "Ha", "centreNm": 656.3, "widthNm": 7 }]`), `sizes` (`1.25in`, `2in`, `31mm`, `36mm`, `50mm`, `clipCanonApsc`, `clipCanonFf`, `clipNikonFf`, `clipSonyFf`, ...) |
| `filterwheels.json` | `filterWheel` | `type` (`wheel`, `drawer`), `slots`, `size` |
| `smart-telescopes.json` | `smartTelescope` | `apertureMm`, `focalLengthMm`, `sensor`, `resolutionX`, `resolutionY`, `pixelSizeUm`, `sensorWidthMm`, `sensorHeightMm`, `mount` (`altAz`, `altAzEqMode`, `equatorial`), `filters` (built-in, as `[{ "name": "UV/IR cut", "type": "uvIrCut" }]`), `longestSubSec`, `mosaic`, `fieldOfViewDeg` (`[w, h]`), `minAltitudeDeg` |
| `mounts.json` | `mount` | `type` (`tracker`, `germanEq`, `strainWave`, `altAz`, `altAzEq`), `payloadKg`, `goTo` |
| `guiding.json` | `guiding` | `type` (`guideScope`, `oag`), `apertureMm`, `focalLengthMm` |
| `support.json` | `support` | `type` (`focuser`, `rotator`, `powerBox`, `flatPanel`) |

A camera that names a `sensor` may leave out what the sensor entry gives; where it gives a value, it must match the sensor. A pixel size that is not given is the sensor width over the horizontal resolution (DSLR data sheets give the sensor size and the pixel count, not the pixel pitch). A sensor size that is not given is the resolution times the pixel size, or for a smart telescope `2 · focal length · tan(field of view / 2)` from the stated field of view. These are the only values Asterly derives; everything else is as the data sheet states it.

## Checks (CAT-001)

- Every file parses, has the same `version`, and its `category` is the one of its file name; every entry has id, vendor, model, and either a `dataSheet` URL (`https://`) with a `checked` date, or `"generic": true`.
- Ids are unique across all files; every id a `sensor`, `reducers` or `fits` names exists.
- Ranges: pixel size 1 to 25 µm, focal length 10 to 5000 mm, aperture 10 to 1000 mm, reducer factor 0.2 to 2, band width 1 to 200 nm, centre 300 to 1100 nm.
- Sensor size equals resolution times pixel size within 2 % (data sheets round both); focal ratio, where an entry gives one, equals focal length over aperture within 2 %.
- A camera that names a sensor matches that sensor's colour, pixel size (within 0.05 µm) and resolution (within 2 %: makers crop a few rows differently). A mono camera names the sensor's `-mono` entry.

## What a picked part holds

The part file is the same file the Parts tab writes, plus a `catalogue` block:

```json
{
  "schemaVersion": 1,
  "name": "Askar FRA400",
  "focalLengthMm": 400,
  "apertureMm": 72,
  "catalogue": { "id": "askar-fra400", "version": "2026.11.1", "values": { "focalLengthMm": "400", "apertureMm": "72" } }
}
```

`values` are the part's fields as copied. A field whose value equals its copied value shows `catalogue 2026.11.1`; any other value is `manual`, and *Reset* writes the copied value back. When the shipped catalogue gives other values for the same id, the part shows them beside its own and *Apply* takes them (and the new version). The engine reads `focalLengthMm` and the other fields as before and never the `catalogue` block.

What each category becomes:

| Catalogue | Part kind | Filled |
|---|---|---|
| telescope | Telescope | focal length, aperture |
| reducer | Reducer / flattener | factor, backfocus |
| sensor, camera | Camera (or Guide camera) | sensor width and height, pixel size, cooled; a sensor fills every value but the name |
| filter | a line of the open Filter set (a new set when none is open) | name, kind, role |
| filter wheel | Filter set | the name; the filters are added by the user |
| smart telescope | Smart telescope | focal length, aperture, sensor size, pixel size, mount, minimum altitude, built-in filters |
| mount | Mount | the name |
| guiding | Guide scope or OAG | focal length, aperture (an OAG takes the main telescope's focal length, typed by the user) |
| support | Focuser, Rotator, Power box, Flat panel | the name |

The other catalogue fields (type, image circle, payload, bands, ...) are kept in the part file as written, for later use; nothing in v1 reads them.

## Smart telescopes in a Rig (CAT-006)

A Rig file names one smart telescope part, `"smartTelescope": { "part": "zwo-seestar-s50" }`, instead of `scope`, `camera` and `filters`. The loader builds the Rig's telescope, camera and filters from it. Its `minAltitudeDeg` raises the Site's limit while that Rig is in use (the larger of the two wins, at every azimuth). Export says "<name> is a smart telescope and does not run NINA; there is no sequence to export." A device plan export is a later issue.

## Requests (CAT-008)

`.github/ISSUE_TEMPLATE/catalogue-request.yml` asks for vendor, model, category and the data sheet link and labels the issue `catalogue`. The app opens `https://github.com/xlazam01/Asterly/issues/new?template=catalogue-request.yml` with the vendor and model fields filled from the search text.
