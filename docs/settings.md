# Settings (decided 2026-10-22)

The gear beside the account (bottom left of the sidebar) opens the Settings page in place of the stage; Back or Esc returns. Site and Rig
sit under the Asterly label at the top of the sidebar. Night mode and Pro stay in the top strip; Look is in Settings.

## Basic
What used to be fixed in code or only a start-up argument. Each line shows its default, its source (default or manual) and a Reset.
- Look (Dark, Light), Site and Rig at start. These apply at once.
- Forecast sources: MET Norway forecast and 7Timer seeing, both on by default (#96, 2026-10-23). They are used from the start and
  whenever Asterly plans; switching one plans again at once. They live only in Settings (the toolbar boxes are gone), next to a line saying
  each sends the Site's coordinates (MET Norway rounded to 0.0001 degrees, 7Timer! and Open-Meteo to 0.01 degrees).
  While the app is open, a source that is on is asked again every 30 minutes (#73; not a setting in v1). MET Norway's cached answer is
  used until it expires, as before. The status bar says "updated" (the forecast's issue time) and "checked" (when Asterly last asked). A
  refresh that fails keeps the last good forecast of this session in use and says so; with no earlier answer it is "not available". A
  forecast more than 12 h old no longer rates a night, and the status bar says so, with its date (#485, `docs/v1-thresholds.md`).
- Data folder, catalogue folder, NINA template. Kept in `paths.json` under `%LOCALAPPDATA%\Asterly`; a start argument (`--data`,
  `--catalogue`, `--template`) wins over the saved value, which wins over the default. Only a folder changed on the page is written. The
  two folders apply at the next start; the NINA template applies at once, from this page or from Export's Choose template, which opens
  the system file picker (#85, 2026-10-23). Messages about a missing template name the real full path. Until #85 the app never read or
  wrote `paths.json` at all (the start-up code did not pass it), so values saved here had no effect.
- User-Agent sent to MET Norway and 7Timer! (must not be empty), pick list length (5 to 100, default 25), recent targets kept (1 to 30, default 8).
- Updates (#447, docs/adr/0013): "Check for updates at start" (on by default) and "Include pre-releases" (off). Both apply at once,
  without Save. Check now asks at once, even for a version that was skipped, and shows the result and the last check time. Sky
  pictures set to Offline, or no network, skip the check. Kept in `app-settings.json` (`checkUpdatesAtStart`, `updatePreReleases`,
  `skippedVersion`, `lastUpdateCheck`, `latestKnownVersion`). An update does not run while Asterly's folder holds a file that is not
  Asterly's; it names the file (#481). About shows the latest version known from the last check.
  Saved in `app-settings.json` in the data folder.
- Save checks every line first. When one is wrong nothing at all is saved and the line says why.
- Diagnostics (#71): "Show diagnostics" puts the text on the page; only then is "Copy" offered. It holds the app and .NET versions,
  the OS, the names (not the paths) of the data and catalogue folders and the NINA template, the NINA status line and its last check,
  the saved thresholds that differ from the default, the name of the log file (#482, docs/error-handling.md; the file
  itself is not copied in), and the last five errors the window showed. It never holds a password, a NINA user name, coordinates,
  file contents or credential entries: the text is built only from those listed facts.

## Saving (#129, decided 2026-10-24)
One Save bar for the whole page, shown while anything is unsaved ("Unsaved changes on Basic, Rigs."), with Save and Revert:
Basic and Expert lines, the look, size, default Site and Rig and the forecast switches, the Rig being edited, and the Location's
sky darkness. The data and catalogue folders apply at the next start and say so; everything else applies when saved. The NINA tab
connects and disconnects at once (an action, not a value). Back sits first, at the same place on every tab. Ctrl+Plus and
Ctrl+Minus still change the size at once.

What a Save did is shown in the Save bar, beside the Save button, one line per tab that changed or was refused (#323, decided
2026-11-16) [SET-002]. Each line names the tab and the field: "Rigs: not saved. Name is empty.", "Basic: not saved. Pick list
length: Enter a whole number from 5 to 100.", "Rigs: saved <path>." The signal mark in front tells the outcome by shape as well as
hue: a disc for saved, a triangle for saved with a warning (a Site whose horizons could not be written, folders that could not be
written to the local settings file), a square for refused. Night mode draws the marks in the signal brightness steps. The line is
not repeated on the tab; a tab's own line keeps only what its own actions say (an import, a part loaded, a rename). Revert clears
the result; it stays until the next Save, Revert, Reset or Restore previous.

## Cards (#430, decided 2026-11-21)
The Cards tab (after Expert) lists every card of the app, grouped by page (Today, Weather, Sky and Moon, Site, Targets, Projects,
Framing, Export), each with a three-way switch: Basic (shown in Basic and in Pro), Pro (shown only with Pro on), Off (never).
- Whole cards only, the `CardId`s of the views; no rows or chips inside a card. The list is `CardCatalog` (src/Planner.App/CardLevels.cs);
  a new card is added there with its page and name, and a test fails for a `CardId` the catalogue does not know.
- Display only: a card that is not shown changes no score, verdict or recommendation (ADR 0001).
- Defaults are the views of before: every card Basic, Pro detail (`pick.pro`) Pro.
- Each switch applies and saves at once, like the pages' "Show cards" menus, which write the same store; the Save bar is not involved.
  "Reset cards to defaults" sets every card back to its default; open and closed cards stay as they are.
- Stored on this computer in `app-settings.json` as `cardLevels` (card id to "basic", "pro" or "off"), only for cards that differ from
  their default. The #380 `hiddenCards` list is read once as Off (a level of the card's own wins) and removed on the next save.

## Rigs
The Rigs tab edits the Rig files in `rigs/` of the data folder directly (ticket #53; decided 2026-10-22: files are the one source of truth).
- Shows the file, saves in place: fields Asterly does not know are kept, also on a filter that keeps its name; defaults are not written into the file.
- Every field is checked in the editor before anything is written (#146, DATA-011), in the form's words and against the loader's ranges: names not empty, numbers in range (focal length 1 to 20000 mm, reducer 0.1 to 5, sensor 0.1 to 500 mm, pixel 0.1 to 100 µm, dark-flat threshold 0 to 3600 s, flat exposure 0.001 to 3600 s), at least one filter, each filter name once and a kind chosen for each. All problems are listed in one message. The saved text is then read back with the loader the app uses as the final check. A wrong value saves nothing and the file stays as it was; a damaged file is never overwritten.
- Darks, the dark-flat threshold, the flat offset correction and amp glow have a built-in default when the file names none (none, 10 s, synthetic, none). Each says "default" or "manual" and has a Reset that puts the default back (docs/adr/0007).
- Add filters from the station adds the filters the active station's wheel listed at its last check that the Rig does not have yet, matched by name or by its name on the station, ignoring case (only a NINA lists its wheel today). Their kind is not guessed: it must be chosen before the save. When the station has not listed its wheel the editor says how to connect it.
- New Rig: its name becomes the file name (letters, digits, `-`, `_`) and may not take the name of an existing file. No rename and no delete in the app; the owner removes a file by hand.
- Saving the Rig in use plans again; the Rig dropdowns list a new Rig without a restart.
- A Rig file changed outside Settings (a text editor, for example) is read again when Settings or the Rigs tab opens. With unsaved edits
  in the form, Save writes nothing and asks which version to keep: "Keep my edits" or "Take the file's". The Sites and Parts
  tabs do the same. On the Rigs tab a part file changed outside is shown again but raises no question, as saving a Rig never writes a
  part that exists.
- Each filter may have a "Name on the station" (`stationName` in the file, #125, #340; `ninaName` before, still read and renamed on the next save) when the active station's filter wheel calls it something else. The export, the flats and the station filters check use that name; project goals keep the Rig's name. Empty means the same name.
- Sites and their horizons have their own tab (see Sites below); the shape all profile editors share is docs/adr/0007.

## Sites (#145, 2026-10-30)
The Sites tab edits the Site files in `sites/` and their dated horizons in `horizons/` of the data folder directly, in the same way as Rigs
(docs/adr/0007) [DATA-009, DATA-010].
- At the top, the Site in use and its sky darkness set by hand (#107): a manual value kept beside the file, never written into it, with Reset.
- Below, the Site files: choose one or make a New Site (its name becomes the file name). Fields: latitude and longitude in degrees (north
  and east positive), elevation in metres, time zone (an IANA name such as Europe/Prague, offered while typing), minimum altitude (default
  30, Reset), pier (permanent by default, or portable, Reset) and the sky darkness in the file (measured SQM, modelled SQM, Bortle class or
  not set) with the source the file gives it; changing it makes it "manual", Clear removes it.
- Dated horizons: the list of the Site's horizons, each with the date it applies from, its number of points and its source. Import horizon
  file reads a NINA horizon (`.hrz`, azimuth and altitude) or a Theodolite log with the same rules as `asterly horizon import` and adds it as
  a new horizon, dated from the log or today; New horizon copies the chosen one (or is flat at the minimum altitude); Remove takes one off
  the list. The chosen horizon is drawn as altitude against azimuth, N to N, with the minimum altitude dashed: a click adds a point, a drag
  moves one, a right click removes one, and the azimuth and altitude fields below hold the same points. Editing a point makes the
  horizon's source "manual".
- Light domes (#215): a list under the horizons, each a name (a town), the azimuth of its centre (0 to 360, north through east) and its
  width in degrees (1 to 360), with Add light dome and Remove. They are kept in the Site file as `"lightDomes": [{ "name": "Praha",
  "azimuth": 300, "width": 40 }]` (the field is left out when there are none) and drawn on the Site page only: the plan does not use them.
- Devices (#227): three places under the light domes, Site power, Site camera and All-sky camera, each with a name, a kind (for
  example Shelly, Reolink, indi-allsky), an address (IP or URL) and an optional web page; then the connection (power: Shelly; camera:
  RTSP or ONVIF; all-sky: a picture), a stream or picture address when it is not derived from the address and kind (`rtsp://…`, or
  `https://…/latest.jpg`), the all-sky refresh in seconds (2 to 3600, 30 when empty), "Trust its self-signed certificate (home
  network)", and a user and password. A place is either empty or has a name, a kind and an address. The web page must be `http://` or
  `https://`, a stream or picture address also `rtsp://`; anything else, such as `file://`, is refused when the Site is saved or read and
  is never opened, because a Site file can come from someone else (#488). They are kept in the Site file as
  `"devices": [{ "role": "allSky", "name": "All-sky camera", "kind": "indi-allsky", "address": "192.0.2.58", "protocol": "image",
  "feed": "https://192.0.2.58/indi-allsky/images/latest.jpg", "refreshSeconds": 30, "trustSelfSigned": true, "source": "manual" }]`
  (roles power, camera, allSky, light; protocols shelly, rtsp, onvif, image, zigbee2mqtt; every field after `address` optional; the list
  is left out when all are empty). The Site power is a Shelly or a zigbee2mqtt switch (#429). The light can be marked "Powered through
  the Site power", kept as `"poweredBy": "power"` on the light only: while that power is off the light not answering shows as "no power",
  not as a fault. The all-sky camera has a "Sky circle" row (#449): the circle's centre x (fraction of the picture's width), centre y and
  radius (fractions of its height), kept as `"skyCircle": { "x": 0.5, "y": 0.5, "radius": 0.45 }` on the all-sky camera only; all three
  empty, or "Auto", is the centred square of the picture's height, and the Site page shows only that circle. The web page, when set, is
  what "Open web page" on the Site page opens. The user name is kept with the device as `"user"`. The password goes to this computer's credential store, keyed
  by Site and place, and never to the Site file; once saved it is not shown again, an empty field keeps it and typing replaces it
  (`docs/credentials.md`). The Site page asks the devices only while it is shown.
- Sync tab (#314, `docs/data-sync.md`): sign in with GitHub, choose the private repo, see the sync state, Sync now and Sign out.
  Each action applies at once; the tab has nothing for the Save bar.
- Credentials tab (#234): the credential store of this machine and every login it should hold, with Store, Test and Remove per
  login and the entries nothing expects. See `docs/credentials.md`.
- Photo landscape (Site page, 2026-10-31): there is no field for it. Asterly reads a Stellarium spherical landscape (one 360-degree photo
  with the sky transparent, `landscape.ini` plus its image) from `landscapes/<site>/` in the data folder, or else from the landscapes
  installed in Stellarium (`%APPDATA%\Stellarium\landscapes`) whose location is within 0.01 degrees of the Site. It is only read, never
  written, and it is a picture: the Horizon stays the limit the plan uses.
- Nothing is written until Save, and nothing while a field is wrong: numbers, ranges, the time zone, dates (yyyy-MM-dd), points (azimuth 0
  to 360, altitude 0 to 90), at least one point per horizon and one horizon per date are checked, then the files are read back with the
  loaders. The horizon file is written only when the horizons changed.
- Saving the Site in use plans again; the Site dropdowns list a new Site without a restart.

## Expert (thresholds)
The numbers the engine judges with, grouped Weather, Preflight, Score, Planning, Framing, Flats, Backup target. They are the owner's
changes over the defaults of docs/v1-thresholds.md, kept in `thresholds.json` in the data folder [SET-001].
- Restore previous (#74): after a Save (or Reset) that changed a threshold, the Expert tab offers "Restore previous". It writes back the
  thresholds as saved before that Save, plans again (Today's custom-thresholds note follows), and goes. It is offered once, and goes
  when the Expert tab or the Settings page is left. Other lines of the page are not touched by it.
- The file holds only values that differ from the default. A key that is missing keeps the default, an unknown key is left alone, and the
  file is removed when nothing differs. The command line reads the same file, so the app and `asterly plan` agree.
- A value out of its range is an error that names the file and the key; values that contradict each other (Go clear hours not more than
  Marginal, forecast age that passes not below the age that fails, hours part full not above 0.9, gust warning below wind warning, framing
  sizes out of order) are refused with the reason.
- Saving plans again. Today says "Custom thresholds in use" while any value differs, because the recommendations then differ from the standard rules.
- The engine takes a `Thresholds` value as an argument (defaults are the constants of the `*Rules` classes), never a global, so the same
  inputs and thresholds always give the same plan, and the golden tests run on the defaults.
- Horizon floor (Planning, 20°, 0 to 60, #244): with a horizon profile the usable limit is the higher of the profile and this floor, in
  the plan, the charts, the keogram and the Site page. A Site without a profile keeps its own minimum altitude (Sites tab) as the limit.
- Not editable here: the sky-darkness limits, the number of targets whose urgency is worked out, the Favourability 0 to 10 mapping and the astronomy itself.
