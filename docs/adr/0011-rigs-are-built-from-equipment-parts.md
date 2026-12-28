# A Rig is built from equipment parts kept once

Decided with the owner on 2026-11-14 (ticket #322).

## Decision

- Telescope, camera, filter set (wheel or drawer), mount and rotator are parts. Each is a file in
  `<data folder>/equipment/<kind>/<name>.json` (`scopes`, `cameras`, `filtersets`, `mounts`, `rotators`), so one piece of
  equipment is typed once and many Rigs use it.
- A Rig file names a part as `{ "part": "file-name" }` where the section was. The part file holds what the inline section held
  (a filter set holds `name` and `filters`; a mount and a rotator hold `name`). Derived values (field of view, pixel scale) stay
  computed from the parts. The engine's `Rig` is unchanged.
- Rigs written inline still load and are not rewritten in bulk. A section becomes a part when the owner converts the Rig to parts in the
  Rig editor, and goes back to inline by choosing "This Rig only".
- The fields of a section that uses a part show the part. Saving the Rig writes them back into the part file, so every Rig that uses
  the part changes with it. The editor says which other Rigs share a part. Keeping a section under a name that is taken is refused,
  so a shared part is never overwritten by accident.
- The loader's own checks run on the Rig as it will be after the save, parts included; a refusal changes no file. A missing part
  file is reported with its name.
- `equipment/` is in the sync allow-list (ADR 0010), because a Rig that refers to a part is unreadable on a machine without it.
- More parts, added 2026-11-15 with the Rig page rebuild: reducer or flattener (`reducers`, factor and backfocus), guide scope or OAG
  (`guidescopes`), guide camera (`guidecameras`), focuser (`focusers`), flat panel (`flatpanels`) and power box with dew heaters
  (`powerboxes`). Each is optional: a Rig that has none has no key. They are checked by the loader (ranges in `ExtraFields`) but the
  engine's `Rig` does not read them, except a reducer's factor, which replaces the telescope's own `reducer` number (a Rig written the
  old way still loads and moves to the reducer section at its next save). The guide scope and camera give a guiding scale in the editor.
- Parts have their own tab (2026-11-15, issue "Parts tab"): Settings, Parts, with a sub-tab per category (optics: telescope, reducer
  or flattener, filter set, camera; guiding: guide scope, guide camera; support: mount, rotator, focuser, flat panel, power box) and the
  kinds inside it. Each kind has its list of part files and the editor of the chosen part, written in place through the loader's
  checks. This is the only place a part's values are typed.
- The Rig editor only picks parts, and so Rigs are assembled from parts. The telescope, camera and filter set are mandatory (the engine
  reads them); a reducer changes the optical path but is optional, as is everything else. A Rig saved from the editor never rewrites a
  part file that exists, so a stale copy cannot overwrite an edit made on the Parts tab. Camera calibration (darks, dark-flat threshold,
  flat offset, amp glow) is a field of the camera part; the flats method and the light frame defaults stay with the Rig.
- A Rig that holds a section in its own file (an older Rig) still loads. The editor offers "Convert to parts", which makes one part of
  each such section, named from it (a taken name gets -2, -3), and writes them with the Rig. "This Rig only" is no longer a choice.
- A part is deleted on the Parts tab, and refused while any saved Rig refers to it, naming those Rigs; the part editor shows which Rigs
  use the part. Deleting removes the part's file only.
- Not built: using the optional parts in the NINA or Polaris export or in Preflight, and the guiding scale as a signal.
- Not decided here: per-Rig data that belongs to a combination of parts (backfocus, calibration frames), and renaming a part (its file
  name is its name, as for a Rig, ADR 0007).
