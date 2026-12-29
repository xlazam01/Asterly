# Trying Asterly

A walk through the app for a first evening: what to do on each page, what to compare it with, and how to report what is wrong.
Download, the Windows warning, known limits and what goes over the network are in the [README](../README.md).

## First start

1. Download the zip from [Releases](https://github.com/xlazam01/Asterly/releases), unpack it and start `Asterly.exe` in the `Asterly`
   folder. Windows warns about an unknown publisher, because the app is not signed: choose **More info**, then **Run anyway**.
2. The wizard asks for a data folder, your Site, your Rig, which online sources you want, the NINA sky cache (optional) and NINA on this PC
   (optional). Nothing is written before Finish.
   - West longitudes are negative, and so are south latitudes.
   - Tick the filters you have. If your NINA profile names them differently (for example `Ha 7nm`), enter those names after the first
     start: in **Settings > Rigs** press **Convert to parts** and **Save**, then in **Settings > Parts > Filter set** fill in **Name on the
     station** and press **Save part**. The export then uses the names NINA knows. In 0.1.0, press **Convert to parts** a second time if
     **Save** stays grey.
3. A small window then checks the data folder, the Site, the star catalogue and the sources you switched on, and opens the main window. If
   something required is missing, it says what and offers a way to fix it.

You can run the wizard again from **Settings > Basic**.

## Around the window

- **Left, top:** the station, the Site, the Rig, the night and the chosen target. The arrows step through the nights and **Tonight** comes back.
- **Left, below:** the pages, then the targets you worked on recently. The gear at the bottom opens Settings.
- **Top right:** the look, **Night mode** (everything in dark red) and **Pro** (more detail; it never changes a recommendation).
- **Bottom:** whether the station and the forecasts answered, and when the plan was made.

The plan is made again by itself when you change the Site, the Rig or the night, and every 30 minutes while a forecast is on. **F5** plans at
once, for example after you edited a file in the data folder.

**No target tonight?** On a cloudy night, or one without a clear window, there is nothing to pick, frame or export. Press **Go to** (the next
good night) on Today, or step to another night with the arrows. If no night of the week is good, untick **MET Norway forecast** in
**Settings > Basic** and save: the plan then uses darkness, the Moon and the targets alone.

## Page by page

| Page | Try this | Compare it with |
|---|---|---|
| Today | Read the verdict and its hours, choose one of the best targets, look at the week | The sky you get, and your usual forecast |
| Weather | Compare the forecast sources with each other | What you see outside |
| Sky and Moon | Dark hours, moonlight, the Moon's path | A planetarium app |
| Site | The sky dome and the limit; add a horizon in **Settings > Sites** if you have one | Your real trees and roofs |
| Targets, Situation | The order, the score, the usable hours, the Moon warning | What you would have picked |
| Targets, Project | Start a project with hour goals, change the hours done | Your own notes |
| Targets, Framing | Field of view, angle, mosaic. Pictures start **Offline**: choose **Online** or **Cached** to download them | NINA's framing assistant, or an old picture of yours |
| Projects | The order, the hours left | Your own plans |
| Preflight | The checks, the flats plan | The state of your rig |
| Export | **Export file**, then load the sequence in NINA | The next section |

Tell us also when a word is unclear, or when something is missing from a page. In Night mode, say what was not red.

## Try the export safely

No exported sequence has run through a whole night yet, so do not start with your own equipment.

1. In NINA, choose a profile with the simulators for the camera, mount, filter wheel and focuser.
2. In Asterly choose a target, open Export, read the warnings and press **Export file**. The file is in `exports` in your data folder.
3. Load it in NINA's Advanced Sequencer. Check that every step is there, and the target's coordinates, filters, exposures and times.
4. Run it with the simulators.

Without a template of your own, Asterly fills a simple built-in one. How to use yours is in [nina-template.md](nina-template.md).

## Where your data is

| What | Where |
|---|---|
| Sites, Rigs, Projects, favourites | your data folder, by default `Documents\Asterly`, as plain JSON files |
| Values you set by hand over a computed or filed one | `overrides` in the data folder; each can be reset |
| Exported sequences | `exports` in the data folder |
| App settings | `app-settings.json` in the data folder |
| Which data folder is used, stations, saved pictures and forecasts, the log | `%LOCALAPPDATA%\Asterly` |

Keep your own files out of the `Asterly` program folder: an update replaces it as a whole.

## Report a problem

Open a [bug report](https://github.com/xlazam01/Asterly/issues/new/choose): what you did, what you expected, what you saw, and the text from
**Settings > Basic > Diagnostics**. Issues are public, so leave out coordinates, addresses and passwords, also in screenshots. The
[open issues](https://github.com/xlazam01/Asterly/issues) show what is known already.

## From the source

You need Windows and the .NET 8 SDK. This starts the app with a copy of the sample data (a made-up Site in Prague, a Rig and a few
Projects) in `artifacts/try-data`, which you can edit freely:

```powershell
powershell -File tools/run-app.ps1
```

- Your own data folder: add `-Data <folder>`. A folder with no Site and no Rig opens the wizard.
- Your own NINA template: add `-Template <file>`.

The same plan on the command line, once the app was started that way:

```powershell
dotnet run --project src/Planner.Cli -- plan --site example --rig example --data artifacts/try-data --top 5
```

How the zip is built and checked is in [releasing.md](releasing.md).
