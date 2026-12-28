# Trying Asterly v1

How to run the app on the Windows station, what to look at, and how to send feedback.

## Run it

From the Asterly folder:

```
powershell -File tools/run-app.ps1
```

- It builds and starts the app with a scratch copy of the sample data in `artifacts/try-data` (one Site "example" in Prague, one Rig "example", one Project). Edit the JSON files there to match your own Site and Rig, then press Refresh in the app.
- Use your own data folder instead with `powershell -File tools/run-app.ps1 -Data astro-data`. It needs `sites/<name>.json` and `rigs/<name>.json` in the format of `data-samples/`. A folder with neither opens the first start wizard (#339, `docs/startup.md`); with a Site and no Rig, Today says what is missing (#70) and links to Settings, Rigs. The startup screen (#338) names any source it cannot read before the main window opens.
- The NINA template is `astro-data/nina/template.asterly.json` (the Asterly version, made by `python tools/template/build_asterly_template.py`, see `docs/nina-template.md`), or else `template.json` in the same folder. Pass another file with `-Template <path>`. With neither, Asterly's simple template is used. A plain NINA sequence is refused, and Export offers the simple template instead.
- The OpenNGC catalogue (`catalogue/openngc`) is picked up from the Asterly folder.
- The forecast is off until you tick "Use MET Norway forecast"; that sends your Site's coordinates to MET Norway.
- Sky pictures on Frame start Offline: only pictures already on disk (saved, or the NINA cache) are shown, and the chip says Available or Missing. Choose Online above the picture to download one; that sends the target's position to CDS (#334).

The same plan is available on the command line:

```
dotnet run --project src/Planner.Cli -- plan --site example --rig example --data artifacts/try-data --top 5
```

### Without the SDK: the published build (#72)

```
powershell -File tools/publish.ps1
```

- It publishes a self-contained win-x64 build (the .NET runtime included, one folder, not trimmed) to `artifacts/publish/Asterly-<version>-win-x64/Asterly/` and zips it as `artifacts/Asterly-<version>-win-x64.zip`. The version is `<Version>` in `src/Planner.App/Planner.App.csproj`.
- It then unzips the result and goes through a new user's first start (`tools/first-start-e2e.ps1`): the wizard, then the main window, with `DOTNET_ROOT` pointed away from any installed .NET and none of this PC's Asterly settings. It fails, and removes the zip, when the main window does not open (`-NoSmoke` skips this).
- The zip holds the app, `README.txt`, Asterly's `LICENSE.txt` (GPL-3.0-or-later, docs/adr/0015) and the font licences with `third-party.md`. The OpenNGC catalogue is in it too (`catalogue/`), found by itself. The sample data stays outside it.
- CI keeps using the normal build and tests; the script is run by hand.

## What to try

| Stage | Things to check |
|---|---|
| Conditions (Today) | The verdict, six figures (seeing in arcseconds, cloud, rain, wind and gust, dew margin, Moon), the best targets (choose one to open it on Pick), the week strip and the night graphic (twilight, Moon, cloud, and the picked target with its Usable windows); dusk and dawn, Moon, sky darkness with its source; set it by hand and reset it; tick the forecast box |
| Pick | The ranked list and the "why" lines; the Timeline strip; the Detail panel; progress hours of the Project |
| Frame | Field of view, position angle, meridian, mosaic panels; the survey image |
| Preflight | The checks with a 0-10 signal each, the flats plan |
| Export | Not in the app yet: it waits for the NINA export (issue #36) |
| Top bar | Night mode (dark red), Pro (the altitude chart with a compass bar on top replaces the strip) |

Things worth judging while you try it: whether the order of targets matches what you would pick, whether the numbers are right for your Rig, whether any wording is unclear, and whether anything is missing from a screen.

## Where your changes go

- Manual values you set in the app: `overrides/` in the data folder. Your Site and Project files are never rewritten.
- App settings (Night mode, Pro, survey image): `app-settings.json`.
- Survey pictures: `%LOCALAPPDATA%\Asterly\cutouts`. Forecast cache: `%LOCALAPPDATA%\Asterly\weather`.

## Sending feedback

Write each finding as a GitHub issue (`gh issue create`, or the web page). Use the labels `bug` (something is wrong), `idea` (something to add) or `feature`, plus the stage label (`conditions`, `pick`, `frame`, `preflight`, `export`). A line on what you did, what you expected and what you saw is enough; a screenshot helps. Night-mode problems: say what was not red.

## Known gaps in this version

- Export is a placeholder; the NINA export (#36 to #38) is next.
- Mosaic outline orientation on the survey image was not checked on a real mosaic.
- No installer: `tools/publish.ps1` makes a zip to unpack and run (#72); there is no Start menu entry or uninstaller.

## The window (from 2026-10-22)

The window has no system frame. Left: the app name, the Location and the Rig, the rail (Today with Weather, Sky and Moon, Week and Site; Pick with Targets and Projects; Preflight; Export), the recent targets (those exported, made a favourite or worked on in a project; browsing does not reorder them, #82), and at the bottom your name and Settings. Top: the page title and the night, with the forecast, seeing, Night mode and Pro choices, Refresh, and the window buttons; drag the top strip to move the window and double-click it to maximise. Right, on Today only: tonight's favourability, the night's figures and the latest exports. Bottom: a status bar with NINA (not set up yet, #54), the MET Norway forecast and 7Timer seeing, each off, updated at a time, or not available, and the data folder. Recent targets are kept in `app-settings.json`.
