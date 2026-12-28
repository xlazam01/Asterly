# Imaging stations (issue #309)

Decided 2026-11-14 by Martin. Background: `docs/nina-connection.md` (#54, #308), `docs/polaris-export.md`, `docs/research/polaris-api.md`.

## Decisions

- The scope is the full automated flow in the app: plan, export for the chosen station, send, and see the station's state. The free/paid split is still open and nothing here is gated.
- Light exposure, gain, offset and binning live in the Rig, for NINA and Polaris alike (STN-003). Each field is optional. A Project or one export can override each field; the override wins field by field.

## Light frames (STN-003)

- Rig file: an optional `lightFrames` section with `exposureSec` (0.1 to 3600), `gain` and `offset` (whole numbers, 0 to 10000) and `binning` (1 to 4). A field that is absent is not set. The Rig editor shows the four fields; empty means not set, and saving all four empty removes the section.
- Polaris: a field that is not set falls back to 180 s, the camera's own gain and offset, binning 1.
- NINA: a field that is set is written into every light `TakeExposure` of the exported segments (exposure, gain, offset, binning X and Y). A field that is not set leaves the owner's template value alone, so a Rig without the section exports exactly as before.
- Override: `ExportFlow.Run` and `ExportFlow.RunPolaris` take a `LightFrames` override; the CLI passes `--exposure`, `--gain`, `--offset`, `--binning` for both targets. A per-Project override is not stored yet: the Project file has no such field, and the Export screen will pass one when it gets an override input.

## The stations list (STN-001)

- One list of imaging stations, each NINA (v2 or v3) or Polaris, in `stations.json` under `%LOCALAPPDATA%\Asterly` (never the data folder or the data repo). NINA: name, host, port (default 1888), API version, optional Basic-auth user. Polaris: name, host, port (default 5000), pinned certificate SHA-256 (optional until the first check shows it).
- Passwords are only in the credential store: `Asterly NINA <name>` (as before, only when a user is set) and `Asterly Polaris <name>` (always; a Polaris station cannot be added without one). The file holds no password.
- Migration: when there is no `stations.json` and an older `nina-instances.json` exists, its instances become NINA stations, `stations.json` is written once, and the old file is left where it is and no longer read. The credential keys do not change, so stored NINA passwords keep working. A first start still has "This PC" (localhost:1888, v2) switched off.
- The Settings tab "NINA" is now "Stations" (`StationsView`); the type chooses which form fields apply and the port default follows the type.

## Status bar and the check (STN-002)

- The status bar shows the active station: `○ Station: not set up`, `○ <type>: <name> off`, `not checked yet`, `● NINA: <name>, NINA <version>`, `● Polaris: <name>, sequencer <state>`, or why it failed (`not reachable`, `login refused`, `certificate not pinned`). The tooltip and the panel give the facts and the full reason. Clicking opens Settings, Stations.
- NINA: read-only routes, every 60 s while on, as in `docs/nina-connection.md`.
- Polaris: login, read the loaded document, logout (`PolarisApiClient.ReadAsync`, POL-003), on demand and at most every 10 minutes on its own. Each login counts toward the station's lockout of 5 per minute, so a refused password or an unpinned certificate stops the timer until the owner presses Check now.
- Certificate: the station's is self-signed. A check that meets a certificate other than the pinned one fails with `certificate not pinned`, shows the fingerprint, and the panel offers "Pin this certificate". Pinning is the owner's click after seeing the fingerprint; nothing is trusted silently.

## Export for a station (STN-004)

- The Export screen has a Station choice (the stations of the list; it starts on the active one in Settings). The station's type decides the format: a NINA station gets the NINA sequence filled into the owner's template (Choose template stays, and a missing template still blocks the export); a Polaris station gets the Polaris document built from the plan, with no template (`ExportFlow.RunPolaris`). Without any station the screen is as before: the NINA sequence, no Send.
- The Polaris document is written to `<date>-<target>-polaris.json`, so it never replaces the NINA file of the same night and target. The CLI's `export --polaris` uses the same name. The NINA read-back check of the written file does not apply to it; the station checks the document itself when it is loaded.

## Send (STN-005)

- Send on the Export screen writes the file, then reads the chosen station (reads only: a Polaris login, read and logout; a NINA `sequence/state` or v3 `sequence`, NINA-005) and shows a panel: what is sent, what it replaces, and that the sequencer is idle. Nothing is loaded until the owner presses "Replace and load".
- It refuses unless the sequencer is idle (Polaris `Idle`; NINA: nothing in the tree is `RUNNING`), when the station cannot be read, and when a Polaris password is missing or refused. A refusal sends nothing.
- It never starts a sequence. After the load it shows the station's own validation: Polaris returns a list (shown line by line, or "reported nothing"); NINA gives none over its API, and the panel says to look at its Sequencer tab. `PolarisApiClient.LoadAsync` and `NinaApiClient.UploadSequenceAsync` are the only writes, each asked for once per confirm.
- A question about an earlier export is dropped when the export changes (target, flats, backup, station). A load that is out cannot be cancelled; its result is shown.
- Checked with fakes only (`IStationSender`): the real Polaris station needs the owner's password and a NINA upload replaces the loaded sequence, so neither was run from the app. Not built: a per-Project override of the light frames, flats panel brightness and cover, the rotator move.

## One active station, Station everywhere (issue #340)

Decided 2026-11-15 by Martin.

- NINA stays the main station: the default type of a new station, the first start's "This PC" (localhost:1888), and the full feature set (template, Advanced Sequencer file, filter wheel names, sky map cache; a Polaris station also lists its filter wheel names). Everywhere else the app speaks of the Station, and the station type decides the details.
- Exactly one station is the active station (STN-006): the plan, Preflight, Export and Send use it. Several can be set up, and the selector shows what each one's last check found, but only the active one is checked on its own.
- The station selector sits at the top of the sidebar, on its own "Station" row under the Asterly name and above Site and Rig (2026-11-16). It shows the active station's type, name and state (a mark with a fill, not hue alone) and lists the others with their last known state; choosing one makes it active on every screen. It replaces the active-station choice in Settings, Stations, which now edits the active station. With no station set up the selector says so and opens Settings, Stations.
- The Export screen's own Station choice (STN-004) is dropped: Export and Send always use the active station and name it ("Send to Polaris: Home"). Without any station the screen is as before: the NINA sequence, no Send.
- Value sources: `computed / files / station / manual`. The source `station` replaces `NINA`; the detail names the station's type and name where it is known. Files write `station`; an older file with `nina` still loads, as `station`.
- File fields are renamed, with a migration: a Rig's or a filter set's filter `ninaName` becomes `stationName` (its name on the active station's filter wheel), and the app setting `ninaSkyCacheFolder` becomes `skyMapCacheFolder`. The old names are still read when the new one is absent; a save writes the new name and drops the old one. Nothing is rewritten until the owner saves that file.
- The NINA sky map cache is a picture source for the Frame picture that happens to come from NINA, not a feature of the active station; its texts keep the name "NINA sky map cache".
- The frame's angle (decided by Martin the same day): the camera angle, the direction the camera's up side points east of north (the long side's angle plus 90), is the station-neutral angle of the engine. Both exports write that same number, NINA as its camera angle and Polaris as its `rotation`, so the "+90" stays in the engine's framing rules and no export output changes. The angle field on Frame is named for the active station: "NINA camera angle" or "Polaris rotation"; texts that do not know the station say "camera angle". Stored placements keep `cameraAngleDeg`.
- Preflight follows the active station: the filter check is named after its type ("NINA filters", "Polaris filters", or "Station filters" with none) and names the station; the NINA template check is left out for a Polaris station, which builds its document from the plan.
