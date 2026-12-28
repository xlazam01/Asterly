# Startup screen and first start wizard (issues #338, #339)

Decided 2026-11-15 by Martin: the checks and the wizard steps below were proposed after a survey of how the app started, and approved as proposed ("Build as proposed").

Before this, the app opened the main window at once and planned behind it, so a missing or unreadable source only showed later as an empty Today page (#70) or an error line.

## Startup screen (#338)

A separate small window (`StartupWindow`, `StartupViewModel`) is shown before the main window. The checks themselves are UI-free: `Planner.Core.StartupCheck` (tests in `tests/Planner.Core.Tests/StartupCheckTests.cs`).

Each line has a mark and a word, so the state never rests on colour alone: filled circle and "ready" (green), triangle and "partly" or "missing" (yellow, for an optional source), square and "failed" or "missing" (red, for a required source), and a hollow ring with "off" for a source that is switched off. These are the same marks as the other signals (`SignalMark`, docs/adr/0005). In night mode they are red brightness steps, with heavier text and no sub-pixel text, as in the main window.

| Order | Check | Required | What it tests |
|---|---|---|---|
| 1 | Data folder | yes | The folder from `--data` or `paths.json` exists and takes a file. The probe file is deleted as it closes. |
| 2 | Site | yes | At least one Site file. The default Site (or the first one) and its horizons load. Another Site that cannot be read makes the line yellow and is named. |
| 3 | Star catalogue | yes | The OpenNGC folder loads; the line shows its count of objects. With none set, it is the one shipped beside the exe, then `catalogue/openngc` in the working folder. |
| 4 | Rig | no | The default Rig loads. Without one the plan uses the sky alone, as before (#70). |
| 5 | NINA template | no | Found in `<data>/nina` or given with `--template`; without one, Asterly's simple template is used (`docs/nina-template.md`). Left out when the active station is a Polaris station, which needs no template (#340). |
| 6 | NINA sky cache | no | Off when not set; otherwise its index reads and it has plates. |
| 7 | Survey images | no | The setting only: online or offline, the one choice of #334 (online needs the survey consent and offline off). |
| 8 | Tonight's plan | yes | The first plan is made while the screen is open, so the main window never opens empty. |
| 9, 10 | MET Norway, 7Timer | no | Taken from that plan: off, ready with the issue time, the last good forecast kept, or not available. No request is made for the screen alone. |
| 11 | Station | no | One check of the active station through the existing `StationsViewModel`, waited for at most 6 s. A slower answer finishes in the background and shows in the status bar. |

| 12 | Site devices (#448) | no | One line per device place of the active Site (power, light, site camera, all-sky camera), or one "not configured" line for a Site without devices. Read once, all at once, in parallel with the checks above, each with its own 6 s cap (`StartupDevices`, `StartupDeviceReads`). Each line carries the device chip of #379 (● answering, ✕ no answer, ○ no power or not configured) beside the mark. |

Device reads only read, so nothing changes at the pier when Asterly starts:

- **Power and light:** the switch's state (Shelly `Switch.GetStatus` or `/relay/0`, zigbee2mqtt `<topic>/get`). Nothing is switched.
- **Site camera:** one TCP connect to its RTSP port (554, or the port in its feed) or, for ONVIF, its device service port (80), closed
  at once with nothing sent. No stream is started; the stream starts on the Site page as before (a stream at start was suspected
  behind the Windows Firewall prompt of #438; the cause was VLC's UDP ports on all addresses, now kept on 127.0.0.1, `VlcLoopbackUdp`).
- **All-sky camera:** one picture from its feed.
- A device whose login has no password stored is not called (a wrong login counts toward a lockout). A light behind the pier power
  (#429) says "no power", hollow, not a problem, as soon as that power answers "off": it is not waited for to its cap.

**Pace (#448):** the screen stays at least 3 s (`StartupPace.Default`), so the lines can be read; each line shows as its check
finishes (the file checks one by one, the device lines as each read answers). The time is used for the real checks; the bar beside
the headline only says that checks are running and shows no fake progress. The main window opens when the required checks passed,
the minimum has passed and the device reads have answered or reached their 6 s cap, whichever comes first: a device that does not
answer never holds the start longer than the cap. The main window's Site page shows the same device chips once it is opened.

**Ko-fi (#448, docs/adr/0012):** below the lines, the motto "Asterly is free. A coffee keeps the skies clear." and Ko-fi's official
dark button open the Ko-fi page (`About.SupportLink`) in the default browser. It is clickable also while a problem stops the start.
In night mode the plain "Support Asterly on Ko-fi" link replaces the button, whose cup has colour.

- **All required lines pass:** the main window opens and the startup window closes.
- **A required line is missing or failed:** the screen stays with "Asterly cannot start: <source> <state>" and these buttons:
  - Check again.
  - Choose data folder (saved to `paths.json`).
  - Open folder (the folder of a Site or Rig file that cannot be read).
  - Start the first start wizard.
  - Open Settings (the main window at Settings, Basic, on the owner's choice).
  - Quit.
- **The checks themselves fail in a way nobody foresaw (#482):** the line "Startup failed" names the log file, with Check again, Open
  Settings and Quit (docs/error-handling.md).
- **An optional line is not ready:** the app continues. The main window's status bar and the Frame picture status already show the forecast, the seeing, the station and the picture source, so the main window is not changed here.
- **The astro data share is not checked:** Asterly does not read it in v1, and the first step there is a read-only survey.

## Default data folder

`Documents\Asterly` replaces `astro-data` in the working folder as the default (`StartupOptions.DefaultDataFolder`). The order of precedence is unchanged: `--data` first, then the folder saved in Settings (`paths.json`), then the default. `tools/run-app.ps1` still passes `--data`.

## First start wizard (#339)

The wizard opens when the data folder does not exist, or when it holds no Site and no Rig. It runs in the startup window (`WizardView`, `WizardViewModel`). What it writes is UI-free in `Planner.Core.FirstStart` (tests in `FirstStartTests.cs`); the flow is tested headless in `tests/Planner.App.Tests/StartupAppTests.cs`.

1. **Data folder:** typed or browsed. The note under it says whether the folder holds a profile already (for example a synced data repo). It cannot be skipped.
2. **Site:** name, latitude, longitude, elevation, and time zone (IANA name, defaulting to this computer's). The horizon is flat with the 30° minimum; a measured horizon is added in Settings, Sites. Required while the folder has no Site.
3. **Rig:** name, telescope and focal length, reducer factor (optional), camera, sensor width and height, pixel size, cooled, and the filters ticked from L, R, G, B, Ha, OIII and SII. The aperture in the issue's draft was dropped because the engine does not use it. With no filter ticked, one broadband filter "No filter" is written, because a Rig lists at least one. Required while the folder has no Rig. *From the catalogue* (#342, CAT-007) searches the parts catalogue as you type: a telescope, reducer, camera or sensor fills its fields, and a smart telescope fills the telescope and camera at once. A picked telescope, camera or smart telescope is written as a part that remembers its catalogue entry (`docs/parts-catalogue.md`); a value changed in the wizard shows as manual.
4. **Online or offline:** forecast (MET Norway) and seeing (7Timer) on or off; sky pictures online or offline (#334).
5. **Sky pictures:** the NINA sky cache folder (optional). The star catalogue folder is shown with its check and is changed only when it is not found.
6. **NINA on this PC:** optional. It switches on the first-start station "This PC" (localhost:1888) through `StationsFile`; other stations are added in Settings, Stations.
7. **Summary:** each line with its mark and "Open in Settings". That link finishes the wizard and opens the main window at the matching tab.

Each step's values are checked when Next is pressed, with the same loaders the app uses (`SiteFile.Parse`, `RigFile.Parse`), so a value the app would refuse is refused there with the loader's message. Nothing is written before Finish. Finish then:

- writes the new Site and Rig with the writers the Settings editors use (`SiteFile.Write`, `RigFile.Write`, never over an existing file);
- saves the online/offline and sky-cache choices and the default Site and Rig in `app-settings.json`;
- saves the data and catalogue folders in `paths.json`;
- switches on NINA on this PC when ticked.

It then runs the startup checks again on the chosen folder, so finishing gives a plan for tonight without opening Settings.

The Site and Rig values are the owner's own typed values, written to the profile files as the Settings editors write them. They are not computed or read from NINA, and nothing overwrites them later.

**Running it again:** Settings, Basic has "Run the first start wizard". It opens on the data folder in use, and its Site and Rig steps can be skipped because the folder has them; a new Site or Rig takes a name that is not taken (home2). Finish starts Asterly again on what was written: a new main window replaces the old one. Known gap: the old window's station timer is not stopped. It only repeats the read-only station check until the app is closed.
