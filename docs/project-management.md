# Project management

Projects are one JSON file each under `<data>/projects/`. `Planner.Core.ProjectService` manages them without a screen; the command line uses it today, and the app and a later interface for other apps (#62) will go through it too (issue #63). The Pick groups, Start project and Save framing screens use it (phase 2, below).

## Rules (approved by the owner on 2026-10-22)

1. An existing file is changed in place, field by field, atomically, and checked as a whole before it is swapped in; fields the owner added stay. A new file is created, never replaced. A change that would make the file invalid is refused and the file is left as it was.
2. A state can change in any direction. Nothing changes it by itself. When every goal hour of an Active project is reached the list says so (`CompleteSuggested`, "consider Complete"); the owner sets Complete.
3. Nothing is deleted. Archived hides a project and the file stays.
4. A name is fixed once its file exists (no rename). Start a new project to change it.
5. At most one Active project per target. Starting or changing a project to Active is refused while another one on the target is Active, and the message names it.
6. A goal for a filter the selected rig does not have is a warning, not a refusal. A goal cannot be dropped while it has progress (reset the progress first).
7. Manual progress hours are kept in `overrides/`, not in the owner's file, and only for a filter that has a goal.

## Command line

```
asterly project add|start --target <id> [--name <n>] [--state <s>] [--goal "Filter=hours,..."] [--mode narrowband|broadband|both] [--framing single|mosaic] [--rig <r>]
asterly project list [--json]
asterly project set --name <n> [--state <s>] [--mode narrowband|broadband|both|none] [--framing single|mosaic] [--goal "Filter=hours,..."] [--rig <r>]
asterly project state --name <n> --state <s>
asterly project archive --name <n>
asterly project progress --name <n> --filter <f> (--hours <h> | --reset)
asterly project lock|unlock ...        (the mosaic lock, as before)
asterly project scan --name <n> [--add <folder>] [--remove <folder>] [--rig <r>] [--apply]   (existing frames, #310)
```

`--goal` on `set` replaces the list of goals. `--data` and `--catalogue` work on all of them. Exit codes: 0 done, 1 a data problem (the message names the file), 2 a bad command line.

## In the app

- Pick lists the targets that have a project (any state except Archived) first, under the header "Projects": an Active project that still needs hours leads, the others follow, each group in Score order. The rest come under "Other targets". Without any project there are no headers. The rank shown is the Score rank. A small tag shows a project's state.
- For a target without a project, the Pick detail has "Start a project for this target": optional hour goals, one number field per filter of the Rig in use (#84; empty or 0 is no goal, and without a Rig goals are added later on the card), a name, a state (Planned or Active), a mode (Automatic, Narrowband, Broadband, Both) and a framing (Single frame or Mosaic). It writes a new file in `projects/` and says what it did; an existing file is never replaced. The rig selected in the top bar is used to warn about filters it does not have.
- For a target with a project, the Pick detail has a project card with one edit model (#84, decided 2026-10-30): the state, and one row per filter (the Rig's filters, then any goal filter the Rig lacks) with its goal hours and its hours done as number fields. Nothing is written until Save; while anything differs the card shows Save, Revert and what is unsaved ("Unsaved changes: state, goals."). Save writes the state and goals into the project file in one change, then hand-set progress as overrides; a refused change writes nothing and stays on the card. Hours done can be set once the filter has a goal. Archive and a progress Reset are actions and happen at once. The card and its messages name the project by its target, never by its file name. A change goes through the same service as the command line, so the rules above hold: one Active project per target, a goal with progress cannot be dropped, a filter the rig lacks is a warning. When every goal hour of an Active project is reached the panel says "consider setting Complete" and does nothing else. Archive hides the project (its file stays) and the target can start a new one: the Start form has an optional name, because the archived file already holds the default one.
- Frame, for a target with a project, has "Save framing to project": the mode is saved, a mosaic locks its computed panels once (an existing lock is kept), and a single frame removes a lock. Without a project it says to start one on Pick. Saving needs a rig.

## Favourites and recent projects (Score, ticket #64)

A favourite target (a star on Pick, "Add to favourites" in the Pick detail) adds 6 points to its Score and is kept in `favourites.json` in the data folder: created when the first target is starred, edited in place afterwards. Every write the app makes to a project (start, state, goals, framing, progress) records its date, so a project worked on in the last 30 days adds up to 4 points (see docs/v1-thresholds.md).

## Renaming a Rig (#330)

A Rig is renamed in the Rig editor on the Rigs tab. The Rig's name is its file name, so the rename moves `rigs/<old>.json` to `rigs/<new>.json`, rewrites the `name` inside it and rewrites every reference in one step: the Rig at start in app settings, the Rig in use, and any string under a key containing "rig" in the JSON files of the `projects` and `sites` folders. The list of changes is shown before it applies. A JSON file in those folders that cannot be read makes the rename refuse and name the file, since a reference in it cannot be ruled out. Exported sequences and anything outside the data folder are not touched. A rename is refused while the Rig has unsaved changes.

## Existing data, by hand or from a folder (#310, decided by the owner 2026-11-16)

Hours captured before a Project existed, or outside Asterly, come in two ways: by hand (the hours-done fields above, source manual) or from folders of frames (source files).

- **Folders are remembered.** A Project keeps a list of scanned folders; Rescan reads all of them again. A folder that cannot be reached on this machine keeps its last result and says so. [PROJ-002]
- **A scan replaces, it never adds.** The files-sourced hours of a filter are the sum over all unique light frames found in all of the Project's folders, recomputed on each scan. A frame is identified by DATE-OBS, filter and exposure, so rescanning a folder or a frame copied into two folders is counted once. [PROJ-003]
- **Totals now, frames kept.** v1 fills per-filter hours. The scan keeps its frame list (DATE-OBS, filter, exposure, file name) with the Project, so Sessions can be built from it later without a rescan. [PROJ-007]
- **Which files.** FITS (`.fits`, `.fit`, `.fts`) and XISF (`.xisf`), header only. Only light frames count (IMAGETYP light); every other file is listed as skipped with the reason. [PROJ-004]
- **Matching the target.** A frame counts when its RA/Dec lies inside the Project's frame (or mosaic); without coordinates, when OBJECT matches the target's name or an alias; otherwise it is skipped with the reason. [PROJ-004]
- **Preview first.** Before anything is applied the scan shows frames and hours per filter and the skipped files with reasons. [PROJ-005]
- **Manual wins, resettable.** A filter with a hand-set value shows that value; the files value is kept and shown beside it, and Reset returns the filter to it. A scan never overwrites a manual value. [PROJ-001]
- **Read-only.** A scan opens files to read headers and nothing else: no move, rename or delete. It is separate from Ingest (v2); Ingest may later feed the same frame list. [PROJ-006]

### As built (2026-11-16)

- **Where it is kept.** The frame list is `projects/frames/<project>.json` in the data folder: the remembered folders, each with the date of its last scan and its light frames (`dateObs` as UTC to the whole second, `filter`, `exposure` in seconds, `file` relative to the folder). It sits in a subfolder of `projects/`, so data sync carries it with the project files, and the project loaders, which read only `projects/*.json`, never see it. Asterly writes it whole and atomically, and only on Apply. The owner's project file is changed only to record the activity date.
- **Hours.** The files hours are worked out from the frame list each time, never stored. Once a Project has a frame list, every goal filter's hours come from it (0 where no frame was found) and replace the hours in the project file, except a value there marked `"source": "manual"`, which stays in use as a manual value. A manual value from the card (in `overrides/`) is on top of both. The card says "3 h of 4 h (manual); the files say 1 h". Reset returns the filter to the files value: it deletes the override and, with a frame list, also takes that filter's manual entry out of the project file (that field only). Without a frame list Reset works as before. Frames of a filter without a goal are kept in the frame list and shown in the preview, but add no progress.
- **The frame's area.** A frame counts when its pointing is inside a circle around the Project's frame centre whose radius is half the diagonal: of a locked mosaic's whole grid; of the Rig's field around the placed centre (or the target) for a single frame; and for a mosaic without a lock, the Rig's field plus half the target's major axis. The Rig is the one in use in the top bar. Without a lock and without a Rig the frame's size is not known, so coordinates cannot be judged and OBJECT decides, as it does for the Moon, which moves.
- **Header fields.** IMAGETYP (or FRAMETYP, FRAME) containing "light"; FILTER; EXPTIME or EXPOSURE; DATE-OBS; OBJECT; RA and DEC in degrees as NINA writes them, else OBJCTRA and OBJCTDEC as text. In XISF the FITS keywords win and the XISF properties (`Instrument:Filter:Name`, `Instrument:ExposureTime`, `Observation:Time:Start`, `Observation:Object:Name`, `:RA`, `:Dec`) fill the rest. A file is opened read-only with others free to read and write it, and only its header is read.
- **Names.** OBJECT is compared with the project's name, the catalogue identifier, the display name and its Messier and common-name parts, ignoring case, spaces, punctuation and leading zeros ("NGC 224" is "NGC0224", "M 31" is "M31").
- **Folders.** Subfolders are read too. Remove takes a folder out in the preview without reading the others again (they keep their last results), and the change is kept on Apply. A folder that cannot be reached and was never scanned is not added.
- **On the Project tab.** Under the filter rows, "Existing frames" lists the folders with what each holds (or that it cannot be reached and keeps its last result), Add folder… (the system folder picker) and Rescan. A scan runs in the background with the count of files read and Stop. The preview shows the folders, one row per filter with a bar of the scan's hours against the goal and the numbers, the skipped files counted by reason, and the first 200 skipped files by name under an expander; Apply and Cancel. Nothing is written before Apply.
- **Command line.** `asterly project scan --name <n> [--add <folder>] [--remove <folder>] [--rig <r>] [--apply]` prints the same preview; `--apply` keeps it.
