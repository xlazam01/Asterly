# The NINA templates

Two templates exist: the simple one that ships with Asterly and works for any Rig, and the Asterly version of your own template, which keeps your equipment's own steps. Yours always wins when it is there.

## The simple template

`nina/simple.template.json` in this repository, copied beside the exe. Asterly uses it when the data folder has no `nina/template.asterly.json`, `template.jasno.json` or `template.json` and none was chosen. `python tools/template/build_simple_template.py` writes it again; edit the script, not the file.

| Area | Steps |
|---|---|
| Start | Cool Camera (-10, together with Unpark Scope). An uncooled camera in the Rig drops the cooling. |
| Target | Slew and center (with rotate only when the Rig has a rotator), autofocus, start guiding, then one stretch per filter with a 3-frame dither, meridian flip and autofocus triggers. |
| Flats | The panel sets of the export's choice, or none. |
| End | Stop guiding, then warm the camera and park the mount together. |

- Filters: one group named `Asterly: segment *` (and one `Asterly: flats after capture *`, one flat set for `*`) stands for every filter. The export makes one per filter and writes the name, which must match your NINA profile. NINA skips a filter name it does not know and goes on with the filter that is in place. The file gives position -1, so NINA never takes another filter by its position. A Rig with one filter gets no filter change at all, so it needs no filter wheel.
- No rotator: the export says which camera angle to set by hand.
- A Rig with several broadband filters and no role set (L, R, G, B) images its broadband stretches through the first one in its list. Asterly does not share a Night between L, R, G and B.
- When your own template cannot build the sequence (an ordinary NINA sequence, a missing file, or no group for one of the Rig's filters) and the simple one can, Export says what is missing and offers "Use Asterly's simple template". The choice is kept as the NINA template in Settings; empty the field there to go back.
- Not in it: connecting equipment, choosing a NINA profile, focuser start positions, safety and weather. To add steps, copy the file into the data folder as `nina/template.asterly.json` and change the copy in NINA; keep the group names.
- Remove Run Autofocus and the two autofocus triggers without a motor focuser, and Start Guiding without a guider.

Checked 2026-12-28 against NINA 3.2.0.9001: two exports (rotator, cooled, two filters and a backup; no rotator, uncooled, one filter) were read by NINA's own `SequenceJsonConverter` with empty stand-ins for every device. All 70 and 46 parts were recognised, a filter name NINA does not know became no filter, and a step broken on purpose was reported as unknown. The first was then loaded in the Advanced Sequencer of the owner's NINA: every step was there with its values, and the filter his profile lacks showed as "Current". Neither has been run.

# The Asterly version of your own template

Asterly's export clones your own NINA Advanced Sequencer template (ADR 0002). To make that safe, the export fills only groups it can find by name, and builds only from items that are in the template. This note describes the generated template, why each part is there, and what to test in NINA. The NINA facts come from `docs/research/nina-advanced-sequencer.md` (read from NINA's source, version 3.2, which your template matches: no expression properties, `SwitchFilter` has a `Filter`).

## Generate it

```
python tools/template/build_asterly_template.py
python tools/template/test_asterly_template.py
```

- Reads `astro-data/nina/template.json` (your file, never changed) and writes `astro-data/nina/template.asterly.json` next to it.
- `astro-data/nina/filters.json` (yours; the generator reads it if it exists, with or without a UTF-8 byte order mark) lists your filters exactly as named in the NINA profile: `[{"name": "L-Pro", "position": 3}, ...]`. NINA finds the filter in your profile by name, then by position; if neither matches, the step is skipped silently at run time, so names matter. Without the file the template has the one filter your own file contains (L-Extreme).
- The test regenerates the file and checks it against your original: your Start and End steps and profile id are untouched, ids are unique, every Parent points at its container, every `SwitchFilter` has a filter, flats sets have Asterly's frame count, and the only item types that are not already in your template are the three listed below.
- `astro-data/` is not in the repository, so the generated file is not committed.

## What is in it, and why

Every group Asterly fills has a stable name starting with `Asterly:`. NINA's own *Annotation* item (it does nothing at run time) explains each group inside the file. The Target area runs in this order:

| Group | Why it is there |
|---|---|
| Start and End areas | Yours, kept exactly as they were. The export never edits them. |
| `Asterly: flats at start of night` | Asterly's default when the flats method is a panel and the target is not usable yet (EXP-003). One Auto Exposure Flat per filter, 30 frames per set (your own count, now also Asterly's default). Your panel brightness and exposure limits are unchanged. |
| `Asterly: wait for target` | A *Wait for time* until the primary becomes usable. It sits outside the target container on purpose: NINA checks a container's conditions before its first item, so a container whose target is still below the horizon would be skipped at once instead of waiting. |
| `Asterly: target` | The export writes name, RA/Dec (J2000) and sky position angle. Everything inside inherits them when NINA loads the file; Center and Rotate is on *Inherited*. It runs once and only while the target is above your NINA profile's horizon. |
| `Target Imaging Instructions` | Yours; its triggers (meridian flip, autofocus on HFR rise or filter change) keep running during every segment. |
| `Asterly: segment <filter>` | One per stretch of the Night and filter, so a target imaged in both modes switches filter when the Moon blocks broadband (PICK-005). A *Wait for time* holds until the stretch starts. |
| `Asterly: segment run <filter>` | The Smart Exposure with a *Loop until time* condition: NINA repeats the exposure round until the stretch ends. Dither every 3 frames is yours. |
| `Asterly: flats after capture <filter>` | The other flats placement (EXP-003): after the lights, for the filter just used. The export keeps either this or the start-of-night group, or neither. |
| `Asterly: wait for backup`, `Asterly: backup target` | The backup (EXP-004), a copy of the target group with its own gate. See the next section. |

## The backup target, honestly

NINA 3.2 has no condition that tests a different target, and it never skips a target container by itself. So "primary target not available" means what the sequence can see: the primary is below your horizon when its container is reached (it is skipped and the backup runs), or it has finished because its segment times passed. The backup then waits for its own start time and stops at its own cut-off. If the primary finishes early, the backup also runs; its times bound it. An exact "this specific condition fails" test needs NINA 3.3's conditional container with variables, which your version may not have and which I would not rely on yet.

## What I changed from your file

- Names and annotations; NINA's three sample annotation texts in the target container were replaced by Asterly's.
- Flats keep your 30 frames per set (Asterly's default is now 30 as well); lights were 0.0 s and are now 300 s x 20 per round, from your "20x300s" group name. Asterly does not plan exposure length in v1, and the export will not touch it.
- The start-of-night flats had an empty filter, which would fail at run time; it now uses the filters above.
- Three item shapes that are not in your file: `TimeCondition`, `AboveHorizonCondition` and its `WaitLoopData`. They follow NINA 3.2's own golden test file as read in the research note. They have **not** been loaded in NINA.

## The angle in the file

NINA's own Framing Assistant saved a position angle of 125 for M31 framed along the galaxy; Asterly's long-side angle for it is 35. NINA's angle is the camera's up direction, so the export writes the long side's angle plus 90 (and the flats sets use the same number).

## Not in the template

- A rotator move for flats on the other side of a flip: NINA's flat routines contain none, and Asterly keeps no mechanical angle (ADR 0002). Place a Move Rotator Mechanical item yourself if you want it.
- Park scope, stop guiding and weather or safety handling in the End block (your End block is kept as it is; NINA's shipped end template warms the camera and parks in parallel).
- Clock times are the PC's local time. The PC has to be on the Site's time zone for the segment times to mean what Asterly planned.
- Horizon: the gate uses your NINA profile's horizon, not the one in Asterly's Site file. Keep them the same.

## First test in NINA (2026-10-21)

The owner loaded part 2 and saved it again as `template.asterly.reuplaod.json`. Comparing the two files showed:

- NINA accepted, with the same properties, the two item shapes that were not in the owner's own file: `LoopCondition` (gate) and `AboveHorizonCondition` with its `WaitLoopData`. NINA kept `Comparator` 3 and `Offset` 0 as written.
- NINA turned seven items into empty `UnknownSequenceItem` placeholders: every Wait For Time except the first, and both `segment run` sets (they hold the new `TimeCondition`). Cause: NINA keeps one object per date-time provider, written once and referred to afterwards by `$ref`. The generator had written a full provider in each item, which Json.NET refuses when the object is already known. Fixed: the generator now writes the first provider in full and a `$ref` in all later ones, and the test requires it.
- So the `TimeCondition` shape itself is still unconfirmed until the fixed file is loaded.
- NINA renamed the root to the file name (`template.asterly`) and dropped nothing else.

## To test in NINA

1. Advanced Sequencer, load `astro-data/nina/template.asterly.json` as a template. It should open with no error and show the tree above. A group shown as an unknown or empty item means NINA did not accept that shape: tell me which.
2. Check the three new shapes: open a `segment run` group (the *Loop until time* condition), and the target group (*Loop for iterations* 1 and *Loop while above horizon*).
3. With simulator equipment and the clock before 23:00, run one `segment run` group and confirm it takes frames until the time and then ends; set the time to the past and confirm it does nothing.
4. Save the sequence again from NINA and send me the file; the difference to mine shows what the export must tolerate.
5. Read the annotations and tell me if any is wrong about how you work.
