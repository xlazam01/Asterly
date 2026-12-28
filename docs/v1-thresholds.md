# v1 thresholds

The numbers behind v1 decisions. In code each is a named constant kept in one place (ENG-004); those constants are the defaults. The owner can change many of them on the Settings page (Expert) or in `thresholds.json` in the data folder [SET-001]: the file holds only the values that differ, a key that is missing keeps the default, and a value out of range is an error that names the key. The command line reads the same file, and the app says "Custom thresholds in use" while any value differs. Source in brackets.

## Night and Usable hours
- The night is the nautical dark, Sun below −12° (owner, 2026-11-15, #243, option B; it replaces the summer-only rule of 2026-11-02). Narrowband targets, the narrowband part of a both-modes Project and the Moon use all of it; broadband keeps the astronomical dark, Sun below −18°, inside it [spec COND-001, COND-008]. So narrowband gains the two twilight stretches on every night of the year (about 1.3 h a night at Prague from October to January, from the golden data) and the hours never jump at the edge of summer.
- The night's dusk and dawn are the nautical ones: the dark-time count, the week strip's dark and clear hours, the weather verdict, the keogram, Export's night and the CLI's Dusk and Dawn follow them. Broadband's own figures stay on the astronomical dark: its Usable windows, the Moon-free hours and the Moon's distance on the chips. Export starts the night at the dusk of the primary target's own dark, so a broadband primary keeps its old flats default and backup choice. The Conditions screen, the CLI and the JSON (`astronomicalDuskUtc`, `astronomicalDawnUtc`) list the astronomical dusk and dawn beside the nautical ones.
- In a both-modes Project the twilight is narrowband, and its segments say "no astronomical dark for broadband (Sun above −18°)". A twilight stretch under a minute (a target that sets seconds after astronomical dawn) gets no segment of its own and goes with the segment next to it, so the export has no filter change for it; the windows and hours are unchanged (owner, 2026-11-15).
- Narrowband-only night: when the astronomical dark is missing or shorter than the smallest usable window, broadband has no hours, its reason says "no usable astronomical dark tonight", the headline and the verdict's first reason say "Narrowband only", and the Today sky tile draws the whole night as astronomical twilight. The rule follows `minimumWindow` in Settings. At Prague (50.1 N) this covers about 29 May to 13 July. A night where the Sun stays above −12° has no plan ("No dark").
- The Season, the Moon month and the Site's year of dark hours still count the astronomical dark only.
- Golden data: tools/golden/night_summary.py (nautical dusk and dawn, `astronomicalDuskUtc`, `astronomicalDawnUtc`, `narrowbandOnly`; 2026-06-21 with no −18, 2026-07-12 with 28 min of it, 2026-07-15 with 79 min) and tools/golden/target_windows.py (narrowband windows in the nautical dark, broadband in the astronomical part, the Moon's distance over the astronomical dark)
- Flat minimum altitude: 30°, replaced by a dated Horizon from its date [spec DATA-008, PICK-006]
- Horizon floor: 20°. With a Horizon the usable limit at each moment is the higher of the Horizon at the target's azimuth and the floor, so a Horizon that dips to a few degrees no longer counts a target usable at an airmass of 5 or more (owner, 2026-11-02, #244). Editable in Settings, Expert (`horizonFloorDeg`, 0 to 60). A Site without a Horizon keeps its own flat minimum altitude as the limit, and the floor does not apply there: that minimum is already the owner's number for the Site. One rule (`UsableLimit`) serves the plan, the urgency look-ahead, the week strip, the season, the Pick chart, the keogram and the Site page, and each draws one limit line, the limit in effect (#252). The Moon's own horizon (when it clears trees and roofs) stays the raw Horizon. Golden data: tools/golden/target_windows.py and site_reach.py apply the same floor [spec PICK-006]
- Smallest usable window: 60 minutes [spec PICK-003]
- Altitude is geometric, without refraction [T2/T3 golden data]

## Moon
- Moon blocks broadband when above the horizon, at least 15% lit and closer to the target than the Moon avoidance angle [spec PICK-002]
- Changed 2026-11-16 (owner, #250):
  - "Above the horizon" is above the Site's Horizon profile at the Moon's own azimuth while one applies (the floor plays no part), else above 0° geometric altitude. This applies everywhere the Moon counts as up for blocking: Moon-free hours, the Moon-free stretches, the week strip and the distance chip.
  - The fixed 60° became the Lorentzian Moon avoidance used by ACP and NINA Target Scheduler: `avoidance = atFull / (1 + (daysFromFull / width)²)`, with the full distance at full Moon and half of it `width` days before or after. Defaults (owner, 2026-11-16) are 60° at full Moon and a 7-day width, which gives 30° a week from full, about 28° at first or last quarter, about 16° for a three-day crescent and about 11° at new Moon: never stricter than the old fixed 60°, and looser the further the Moon is from full. Expert settings: `moonAvoidanceAtFullDeg` and `moonAvoidanceWidthDays`.
  - Days from full are `(180 − elongation) / 360 × 29.530589`, from the geocentric Sun-Moon elongation. This is close to ACP's Moon age but not equal to it: the Moon's speed varies, so the two can differ by up to about a day.
  - The angle is taken once per Night, at the middle of its dusk-to-dawn dark, so every place that shows the limit ("limit 43°", "43° limit tonight", the headline) shows the number the engine used.
  - Golden data: `tools/golden/target_windows.py` (`moonAvoidanceDeg`, `broadbandHorizonWindows`, `horizonHidesMoonMinutes`).
  - A saved `moonMaxSeparationDeg` in an owner thresholds file is no longer read. The old key had a different meaning, so it is not carried over into the new ones.
- Below: wherever a section says "60°", read the Night's avoidance angle
- This per-target rule is the only Moon rule (#76, 2026-10-24): the headline, the week strip, the segments and the export follow it. While the Moon is up and lit enough for part of the dark, the headline says "Broadband only for targets more than 60° from the Moon" with its % lit (and the Moon-free hours when there are any); otherwise "Narrowband and broadband possible". It never says "Narrowband only" for the Moon; only a narrowband-only night (above) does
- Moon distance (#113): a chip "☾ 61°" on each Pick row and Today card, the least angle while the Moon could block the target (up and at least 15% lit). Its 0 to 10 signal: 0 to 4 (red) under the 60° limit, 5 to 7 (yellow) from the limit to 90° (one and a half times it), 8 to 10 (green) beyond. No level (an empty ring) when the Moon never could block, or the target is narrowband only. Pick Situation shows the same signal as a strip on the availability axis, with a cell only while the Moon could block. Sky and Moon uses the same figure. The score is unchanged: the Moon still enters only through broadband hours
- Moon frame on Sky and Moon (#207, #208, owner 2026-11-16) [spec COND-009]: libration is the topocentric sub-observer point in the Moon's mean-Earth frame, and the Sun's selenographic colongitude is 90° minus the sub-solar longitude; both within 0.1° of JPL Horizons (`tools/golden/moon_frame.py`). The instant is when the Moon is highest (geometric altitude) between the Night's dusk and dawn, or local midnight when it is not above 0° in that time; the large picture's lit fraction, libration and shadow line are all taken there. A feature is on the terminator when its centre lies 0° to 8° of selenographic longitude into the lit side of the morning (at −colongitude) or evening (at 180° − colongitude) terminator and on the hemisphere turned to the Site; at most six, nearest the line first. Shown only: it changes no rule or score
- Moonlight through the night (#209, owner 2026-11-16) [spec COND-010]: Krisciunas and Schaefer (1991), V band, k = 0.20 mag/airmass, every ten minutes from dusk to dawn toward the picked target (the zenith with none, or the Moon, picked). The Moon adds nothing while under 0° geometric altitude; a target under 0° has no value. The baseline is the Site's SQM, a Bortle class at the middle of its usual SQM step (1: 22.0, 2: 21.94, 3: 21.79, 4: 21.09, 5: 20.0, 6: 19.22, 7: 18.66, 8: 18.09, 9: 17.5; marked manual), or a dark sky of 21.6 mag/arcsec² when the Site has none. Golden data: `tools/golden/moonlight.py` (Astropy geometry, DESI specsim `krisciunas_schaefer`). The page says it is approximate, within about 0.3 mag. Shown only: it changes no rule and no score
- The Moon is a target by design and shows as "Moon" with its % lit, not "MOON Moon". Planets are not in v1 (#133)

## Conditions Verdict (decided 2026-10-21, ticket #29)
- Clear hour: total cloud cover of 30% or less
- Go: a run of at least 4 clear hours in a row between dusk and dawn
- Marginal: longest run of 2 to under 4 clear hours
- No-go: longest run under 2 clear hours, or none
- Hours with no forecast count as not clear; the reasons say how many were missing
- Old forecast (#485, owner 2026-12-28): a forecast issued more than 12 h ago (Expert, "Forecast fails after", the age at which Preflight fails
  it) gives no verdict, no Weather score and no next good night, on any night. Pages say "Old forecast" with its issue date and age.
  Its hours stay on the charts, and its warnings and its not-clear hours still count: it may hold something back, never recommend a night.
  The age is judged at every plan, so a forecast kept while refreshes fail stops rating by itself. An unknown issue time still rates;
  Preflight warns about it
- An issue time that is not from today at the Site is shown with its date ("Fri 25 Dec 16:00")
- The Verdict label itself never changes ranking [spec COND-004], but since #77 (owner's decision, 2026-10-23) the forecast does: a forecast hour that is not clear (cloud over the clear limit, or rain that spoils it) is taken out of every target's Usable windows, after the Moon, so Usable hours, Score and order follow the sky. Hours the forecast does not reach count by the astronomy alone only when it does not reach the night at all; since #178 (owner's decision, 2026-10-31) a forecast that covers part of the night leaves the night's other hours unknown, so they are taken out too (a forecast fetched at 01:30 has no evening hours, and a forecast that ends mid-night has no hours after it). The keogram's readout says "no forecast" for those hours and gives them no go window. The Moon's cost is still counted before the cloud. On an overcast night no target keeps a window, so nothing is recommended and Today names the next good night instead

## Critical warnings (decided 2026-10-21, ticket #29)
- Wind: 8 m/s or more in any hour of the night
- Dew risk: humidity of 95% or more in any hour of the night
- No temperature warning

## Score (decided 2026-10-21, ticket #26)
- Updated 2026-10-22 (ticket #64, approved by the owner): the Score is now 80 base + 10 progress + 10 interest, as below. The older text that follows is kept for history; where it differs, this note wins.
- Hours part: 0 to 0.9 over the first 6 usable hours, then 0.9 to 1.0 up to 12 hours, flat after; the Moon enters only here, through broadband hours [SCORE-005]
- Base score: 80 × (0.70 × hours part + 0.30 × framing part), at most 80. A mosaic (a target over 100% of the short side) counts 0.85 of its fit, whatever its panel count (#248, owner, 2026-11-02); the Pick row shows the panels instead, columns by rows ("2×1", with a small grid), from the project's mosaic or else the panels the target needs on the Rig
- Progress boost: up to 10 for an Active Project with hours remaining [SCORE-003]
- Interest [SCORE-007]: a favourite adds 6 (a star on Pick, kept in `favourites.json`); a project (not Archived) with activity in the last 30 days adds up to 4, falling linearly to 0. Activity is the date the app last wrote to the project (`updatedOn` in the file, `progressUpdatedOn` in the overrides). The total is capped at 100
- A target whose kind of filter (narrowband or broadband) the Rig does not have keeps its Score and stays listed, marked "needs NB filter" or "needs BB filter", in a group after every target the Rig can image (#487, owner, 2026-12-28). It is never Today's best, the first choice, lifted by its project or taken as the backup, and Preflight's Rig check fails for it. A Project that sets the target's mode to one the Rig can image takes the mark away. Without a Rig nothing is marked.
- Order [PICK-009], inside each of the two groups: Score (to 0.1), then mean altitude while usable (within 3 degrees counts as equal), then urgency (the usable hours lost over the next 30 nights, most first, worked out for the first 60), then usable hours, then catalogue ID
- Mode filter [PICK-010]: Pick can list All, Narrowband, Broadband or Both modes. The filter goes by the mode a target is imaged in (#255, 2026-11-02): Narrowband shows NB and NB+BB rows, Broadband shows BB and NB+BB rows, Both modes only NB+BB rows. It applies inside the Projects and Other targets groups and never changes a Score or the order; the app numbers the shown rows from 1 (the number is the place in the list, as without a filter). A current target the filter hides is pinned at the top under "Current target, hidden by the filter", unnumbered and selected, so the list and the detail agree; choosing another row unpins it. Today's best list and the sidebar ignore the filter. The app remembers the choice in `app-settings.json`; the CLI takes `plan --mode nb|bb|both` (and `--json`) with the same rule, and its rank column keeps the place in the full list
- Old text follows -
- Hours part: usable hours divided by 6, capped at 1; the Moon enters only here, through broadband hours [SCORE-005]
- Framing part: 0 to 1 by fit; left out until the framing ticket exists, then the hours part carries the weight
- Base score: 85 × (0.70 × hours part + 0.30 × framing part), at most 85
- Progress boost: up to 15 more for an Active Project with hours remaining [SCORE-003], so only a Project can reach 100
- Order: Score, then usable hours, then catalogue ID [PICK-009]
- "Why" line: templated from these parts, no clock times, never AI-written [SCORE-006]
- Appeal: not a Score input in v1. The handoff names it but never defines it; a manual per-Project priority is the
  candidate if it is wanted later
- Candidates [DATA-012] (owner's decision 2026-11-02, #246; settles #247 and #242): the Score gets no brightness term. Instead only
  named objects, objects in Messier, Caldwell, Sharpless or Lynds Bright Nebulae of class 1 to 3, objects of V magnitude 11.0 or
  brighter (B without V; `CandidateFilter.MagnitudeLimit`, a named constant, not a Threshold), favourites and Project targets are
  candidates, plus the Moon. Listed parts of another object (`catalogue/part-of.csv`) and unnamed regions inside a galaxy are left
  out. 922 of 12 159 catalogue objects remain; details and counts in docs/imaging-modes.md. Unknown-size targets that remain keep
  the neutral fit 0.5

## Projects (ticket #27)
- A Project is one file in `astro-data/projects/`; its name (lower-case letters, digits, '-', '_') is the file name
- Boost: only an Active Project with hour goals; 15 × the share of goal hours still to do, where each filter counts at
  most its own goal [SCORE-003]
- Idea, Planned, Paused, Complete and Archived Projects get no boost but still show in the list
- A mode override applies in every state; "both" keeps the narrowband windows (the narrowband set covers the time the
  Moon blocks broadband) until filter segments exist
- Several Projects on one target: the Active one speaks for it
- `asterly project add --target <id>` turns any candidate (or MOON) into a Planned Project file and never overwrites one
- Pick, Projects page (#259): the cards come first, with no Season panel above them. Each card has a bar per filter (filled to done
  out of goal, "2 / 8 h" beside it), the target's 0 to 10 mark and night strip as on its Pick row while it is usable, "tonight" or
  the night's date ("on Tue 3 Nov") in its words, and the seven nights of Today's week strip as small cells. A cell fills from the
  bottom to the usable share of the night's dark: green on a Go night and yellow on a Marginal one with usable hours, red when
  nothing is usable or the night is No-go (a thin line), and grey past the forecast, with astronomy-only hours. The hours are under
  the cell and the planned night is ringed. Under the cells is the project's year from the Season panel, in card order. A project
  without hour goals says "No hour goals", not "Goals done". A project whose target never clears the Site's limit for 60 minutes in
  one turn of the sky (its declination's reach, as on the Site page) is not possible there (#297): its card is listed after the
  possible ones, dimmed, and says "Never above the limit here" or "At most N min above the limit here" beside a red mark [spec PICK-009]

## Filter segments (decided 2026-10-21, ticket #28)
- Only a Project that uses both modes gets segments. Its usable windows are the narrowband windows; inside them the
  time the Moon blocks broadband is a narrowband segment and the rest is a broadband segment [PICK-005]
- A broadband segment's reason says why the Moon does not block it: its least distance while it could block ("Moon 61° away (limit 60°)", rounded down so it never reads as the limit), or "Moon down or under 15% lit" for the whole stretch (#76)
- A broadband stretch under 60 minutes stays narrowband (not worth a filter change); neighbours of the same mode merge
- Narrowband filter follows the target: SII-OIII for supernova remnants (OpenNGC type SNR), dual-band (Ha + OIII)
  for everything else
- Broadband filter follows sky darkness: UV-IR cut for a dark sky (Bortle 4 or darker, or SQM 21.0 or better),
  light-pollution filter (L-Pro) otherwise and when the darkness is unknown
- The Rig names each filter's role (`dualBand`, `siiOiii`, `lightPollution`, `uvIrCut`, `other`); a segment uses the
  Rig's filter with the wanted role, else its first filter of the right kind (and says so), else none (and says so)

## Flats plan (decided 2026-10-21, ticket #35)
- The plan is for one target: the best pick that can be imaged tonight, or `--target <id>` [PREF-002]
- A set is 30 flat frames [FlatsRules] through one filter in one orientation, for every filter the pick uses (the
  filter segments for a Project using both modes, else the mode's filter)
- Orientation: the camera is in one orientation while the target is east of the meridian and half a revolution
  turned while it is west (after the flip), so a filter needs a set for each orientation it is used in. Orientation B
  is the position angle plus 180 degrees. A target imaged on one side only needs one set per filter
- Time per set: frames x (flat exposure + 2 s) + 30 s for the filter wheel, rotator move and settling. A filter
  without a typical flat exposure (`flatExposureSec` on the filter in the Rig file, no default) is left out of the
  budget, which is then marked incomplete, with a warning
- Dark flats [PREF-003]: only when the camera's darks setting is not none, flats are by panel, and the flat is at least
  the Rig's minimum (default 10 s, inclusive). They add the same number of frames at the flat exposure to the budget.
  Otherwise the Rig's offset correction applies (default synthetic)
- Warnings: sky flats (no dark flats, no rotator-matched flats), strong amp glow (camera field `ampGlow`: none, mild,
  strong; default none), uncooled sensor
- The owner decides when the flats are taken; the plan does not place them

## Preflight (decided 2026-10-21, ticket #34; checklist removed 2026-10-22, ticket #57)
- Preflight reads files and the clock, and never drives equipment [PREF-001]. Only when the owner has connected a NINA (ticket #54)
  does it also use the filter names that NINA's wheel reported, read-only [NINA-003]. Checks, in order: Rig, Site, PC clock, weather
  forecast, NINA template, NINA filters, flats plan. The NINA sequence is checked on Export once the file is written (#254, below)
- Ready means no check failed; warnings and "not checked" do not block the Night
- Tally (#254): a segmented bar of pass, warn, fail and not checked, each part as wide as its count, with each outcome's mark, count
  and name under it; beside it the 0 to 10 of the checks that ran (passes out of the checks run, at most 4 with a failure, 5 to 7 with
  warnings only, at least 8 otherwise). A check not run is left out of the score; with none run there is no score
- Every check passes (#262) when none warns or fails and at least one ran; a check not run (no NINA connected) does not stand in the
  way. A Today card then shows "Export ›", which makes its target current and opens Export
- Rig: Fail when there is none or it lacks focal length, sensor size, pixel size or filters
- Site: Fail on out-of-range coordinates or no time zone; Warn when sky darkness or a horizon profile is missing
- Forecast age: up to 3 h passes, over 3 h to 12 h warns, over 12 h fails (and gives no verdict, #485); no forecast or an unknown issue time warns
- Template: expected at `astro-data/nina/template.json` (or `--template <file>`); Fail when missing or not a JSON
  object. Since #114 (2026-10-24) a readable template is also run through the export for the checked target with the default
  backup and flats, writing nothing; any problem the export finds (a missing group, no flats for a filter) fails the check with
  the export's own words, so Preflight never says ready when Export would refuse
- NINA filters [NINA-003]: not checked without a connected NINA or without a Rig; Pass when every Rig filter name is on the wheel (case ignored);
  Warn naming the missing filters otherwise. A warning never blocks the Night
- Flats plan: "not checked" without a target or with nothing to image
- There is no manual checklist in Asterly (ticket #57, owner decision; requirement PREF-004 removed). Reminders for physical steps
  belong to NINA and its scheduling. A `checklist` field in an old Rig file is ignored, and the `checklists/` folder is no longer read

## Meridian crossing (ticket #33)
- The crossing is when the target's hour angle rises through zero (upper culmination); a German equatorial mount flips
  shortly after, by its own setting
- Shown only when it falls inside the Night and the target is then at or above the altitude it needs to be usable at
  (30 degrees, or the Horizon profile raised to the 20 degree floor); otherwise there is no crossing line [FRAME-006]
- Lower culmination is not a flip. The Moon's crossing uses its own moving position
- The flats counts around the flip (FRAME-006, second half) come with the flats plan ticket

## Mosaic and framing lock (ticket #32)
- Only a Project in mosaic mode gets panels. The sensor's long side runs along the target's major axis (at the
  catalogue position angle) and the grid is centred on the target
- Neighbouring panels are 80% of a side apart: 20% overlap [FRAME-004]
- Panels per axis: one if the target fits, else ceil((extent - panel) / (0.8 x panel)) + 1; a missing minor axis is taken
  as equal to the major axis (more panels, never gaps)
- Panels are numbered in a snake (row by row, alternate rows reversed) so each is next to the one before
- The framing lock stores centre, angle, overlap, grid and panel size on the Project file; it wins over the Rig and
  the catalogue until removed. `asterly project lock --name <n> --rig <r>` stores it (never over an existing lock) and
  `asterly project unlock --name <n>` removes it
- Mosaic and lock are shown by `plan`; they do not change the Score

## Framing (single frame, ticket #31)
- Size ratio: the target's major axis over the sensor's short side (field of view = 2 atan(side / 2f), after any reducer)
- Best fit: ratio 40% or more gives a full fit; under 15% is "too small" [spec FRAME-002/003]
- Between 15% and 40% the fit rises linearly from 0 to 1 (so a small target loses Score and a 15%-or-less one loses all
  of the 30% framing weight); this ramp is a v1 choice, not in the original spec
- Over 80% is not penalised in single-frame mode; over 100% shows "mosaic available"
- One fit everywhere (#115, 2026-10-24): Frame, Detail, Why and Pro all show the framing part the Score used, so a target larger
  than the frame reads "fit 85%" (8 / 10) in every place, not 100% in one and a capped 6 in another. Its Mode reads "Single frame;
  a mosaic is suggested" and its Fill meter is flagged red ("larger than the frame") instead of showing a full, good meter
- Target of unknown size, when a Rig is in use: neutral fit 0.5 (so it is not scored as a perfect fit)
- Sky position angle: the target's catalogue position angle folded into 0 to 180 degrees (north through east), taken as
  the angle of the sensor's long side; 0 when the catalogue has none. No rotator offset or mechanical angle in v1.
  Mapping it to NINA's own angle convention happens with the export ticket.
- Moon as a target: 31.1 arcminutes across
- Mosaic panel overlap: 20% [spec FRAME-004]
- Pixel scale and sampling (#137, 2026-10-30): pixel scale = 206265 x pixel size / focal length after any reducer, in arcsec per
  pixel. Judged against typical seeing of 2 to 3 arcsec (central Europe), not tonight's: finer than 2/3 = 0.67 arcsec/px is
  oversampled, coarser than 3/2 = 1.5 arcsec/px undersampled, in between matched. A rule of thumb shown beside the field of view on
  Frame and live in the Rig editor; it never changes a Score. Not an Expert setting in v1 [spec FRAME-001]

## Export and flats
- Backup target: at least 60 minutes of Usable hours at the start of the Night and at least 30° from the primary [spec EXP-004]
- Dark flats from a flat exposure of 10 s, only when darks are enabled [docs/research/dark-flat-threshold.md]

## App shell (ticket #39)
- The app takes `--data <folder>` (default `astro-data`) and `--catalogue <folder>`; Site, Rig and Night are chosen in the top bar, the forecast is off until ticked [spec UI-001]
- Conditions and Pick show text produced by Planner.Core, the same as the CLI; views hold no logic [spec UI-001]
- The Pick screen lists the top 25 targets with the detail of the selected one; stages not built yet are marked "(later)" and say which CLI command to use [spec UI-003]
- No telemetry or analytics libraries ship with the app [spec UI-006]

## Night mode (ticket #44)
- Night mode is a checkbox in the top bar, off by default; the choice is kept in `app-settings.json` in the data folder [spec UI-004]
- Only red on black: every colour of the Fluent theme is mapped onto red by brightness, three text steps (dim, normal, emphasis), no blue or green [spec UI-004]
- Meaning does not rest on hue: warnings and errors are prefixed "Warning:" and "Error:", the Verdict is written out, and the selected stage and row carry a marker glyph [spec UI-004]
- Tests render the night screens headless and require every pixel to be red or black

- Readability (#128, 2026-10-24): body text at night is pure full red (#FF0000) and SemiBold, because the thin strokes of Medium
  text at 12 and 13 px stayed under half the text step in red on black; a selected row or tab is full red on the selection band.
  Buttons, list rows, tab strips and text boxes have solid dark fills instead of Fluent's translucent white (which mapped to a red
  tint under dim text). No text colour carries green or blue, since those fringe where text is drawn sub-pixel. The week strip
  marks each night's rating with its level mark, so Go and No-go differ by more than the word.
## Pro view and timeline (ticket #43)
- Pro is a checkbox in the top bar, off by default, kept in `app-settings.json` with night mode; turning it on opens every panel [spec UI-001]
- Pro adds detail only: the same ranking, scores and Why lines in Basic and Pro; a test plans the same Night both ways [spec UI-001]
- Panels (Detail, Timeline, Pro detail) open and close on their own [spec UI-002]
- The Timeline strip is one bar from dusk to dawn with Usable windows filled, a second bar for Moon-blocked stretches and a dashed line at the meridian; a caption says the same in words [spec UI-002]
- The Pro chart plots the target altitude against time with one limit line, the limit in effect (the flat minimum altitude, or the Horizon raised to the 20° floor, named "Horizon, at least 20°"; #252: the dashed Site minimum beside a Horizon is gone), the Moon (dotted) and Usable windows shaded, from samples every 10 minutes; it is drawn by the app, no chart library [spec UI-002]
- Pro lines: Score inputs (hours part, framing part, progress boost, total), the Moon's cost, peak altitude [spec UI-002]
- Hourly table (#136, decided 2026-10-30): in the Pro detail panel, one row per whole local hour that touches the dark window (so the first row is the hour dusk falls in, often twilight). Columns: time, altitude, azimuth, airmass, Moon distance, cloud, status. Values are read off the engine's ten-minute sky profile, linearly between the two samples around the hour (azimuth the short way round); nothing is worked out again in the app. Airmass is the secant of the zenith angle, as Astropy's `AltAz.secz`, blank at or below the horizon. Moon distance is shown only while the Moon could block (up and at least 15% lit), as on the Moon chip; cloud is the forecast hour, blank beyond the forecast. The status is the strip's cause at that moment (#135, one shared rule) plus "cloud" where the sky allows the hour but the forecast hour is not clear by the engine's clear rule (cloud at or under 30%, rain under 0.2 mm), or a forecast that reaches the night does not give it (#178, #251). It is drawn as the signal mark (shape plus colour, brightness steps at night) with the word beside it and the full reason in the tooltip. A ◆ marks the hour of the meridian crossing, or of the chart's peak when there is no crossing in the night. Basic shows nothing new [spec UI-002, PICK-002]

## Frame and Preflight screens (ticket #40)
- Pick, Frame and Preflight share one ranked list and one selection; each shows its own detail beside it [spec UI-002]
- Frame detail: field of view, target size, framing fit and hint, single frame or mosaic, meridian and the stretch after the flip, mosaic panels with their lock state [spec UI-002, FRAME-004]
- Preflight detail: the tally bar, the automatic checks with a written status ([pass], [warn], [FAIL], [n/a ]), the flats plan for the selected target [spec PREF-001, PREF-002]
- The app takes `--template <file>` like the command line
- The command line and the app build the Preflight, flats and mosaic text from the same code in Planner.Core
- Export is still a placeholder until the NINA template exists (ticket #36)

## Sources and manual overrides (ticket #42)
- Only two values carry a source and can be set by hand: a Site's sky darkness and a Project's progress hours per filter [spec DATA-002, DATA-003]
- A manual value is written to `overrides/sites/<site>.json` or `overrides/projects/<project>.json` in the data folder. The owner's own Site and Project files are never rewritten; Reset deletes the override and the file's value shows again [spec DATA-003]
- A refresh or a changed file never replaces a manual value; the screen says "manual; the file says X" [spec DATA-003]
- Sky darkness: Bortle class 1 to 9, SQM 0 to 30; progress hours 0 to 10000. Anything else is refused with a message and nothing is written [spec DATA-003]
- Tags in plain words: (computed), (files), (NINA), (manual). Basic tags the sourced values (sky darkness, progress); Pro adds a Sources line for the computed ones [spec UI-005]
- The Conditions screen has the sky darkness editor; the Pick detail has the progress editor for the Project behind the pick [spec UI-005]

## Survey cutouts (ticket #41)
- The Frame screen can show a DSS2 colour picture of the selected target from CDS hips2fits, drawn by the app (no web view). It starts Offline until the owner chooses Online above the picture or in Settings (#334: one Online / Offline choice replaced the "Load survey image" and "Offline" tick boxes); the choice is kept in `app-settings.json` as `surveyImages` and `skyOffline`, Online being both "survey images on" and "offline off". Only the target's position, field of view and angle are sent [spec UI-002]
- The picture is the Rig's field (long side 1800 pixels), centred on the target and turned by `rotation_angle = 90 - position angle` so the Rig's long side is horizontal; checked on two test cutouts of M31 (docs/research/hips2fits.md) [spec UI-002, FRAME-005]. Since #58 a single frame's picture covers twice the field, with the frame outlined on it (see "Placing and turning the frame")
- A mosaic picture covers the whole grid and outlines every panel [spec FRAME-004]
- Each cutout is fetched once and kept in `%LOCALAPPDATA%\Asterly\cutouts`; one request at a time, mirror host as fallback, an identifying User-Agent, answers over 8 MB or not an image refused [spec UI-002]. In the background only the shortlist prefetch (Online or Cached, one request every 1.5 s, stopping at the first failure) and, once the user started one, a region pack (#326)
- Failures are written out on the screen; the plan is never affected. There is no cutout for the Moon or without a Rig
- Survey (#326): a picker beside Online / Cached / Offline draws the picture from DSS2 colour (`CDS/P/DSS2/color`, the default), Pan-STARRS (`CDS/P/PanSTARRS/DR1/color-z-zg-g`), 2MASS (`CDS/P/2MASS/color`) or H-alpha (Finkbeiner, `CDS/P/Finkbeiner`), all through hips2fits; the choice is kept in `app-settings.json` as `skySurvey` and the shortlist prefetch fetches the chosen survey. The survey is part of the cache key, so each survey keeps its own pictures and a DSS2 colour picture saved before is still found. NASA SkyView (DSS2 red) and the NINA cache plates stand in for DSS2 colour only; the other surveys have the two CDS hosts. Pan-STARRS reaches only declination -30 degrees and above: south of it the frame stays on the plain sky, nothing is asked for and the chip says why [spec SKY-001]
- Credit under every picture, the one of the survey and service that drew it (one line under the picture, and in the chip's detail): DSS2 colour "Digitized Sky Survey, STScI/NASA. Colored and HEALPixed by CDS"; Pan-STARRS "Pan-STARRS1 Surveys (PS1), PS1 Science Consortium; Chambers et al. 2016. Data from MAST at STScI" (the MAST acknowledgement page); 2MASS "Atlas Image courtesy of 2MASS/UMass/IPAC-Caltech/NASA/NSF" (the short form the 2MASS image policy allows); H-alpha "H-alpha composite map by Douglas Finkbeiner (Finkbeiner 2003, ApJS 146, 407)"; each followed by "HEALPixed by CDS (<HiPS ID>). Cutout via hips2fits, CDS Strasbourg." About lists all four [spec SKY-001]
- Local HiPS (#326): a HiPS on disk is a picture source, either a region pack or a folder set in Settings, Basic as "Local HiPS folder" (`hipsFolder` in `app-settings.json`; Save refuses a folder with no `properties` file naming a survey of the picker in equatorial coordinates, or with no `Norder` folder). A folder is used only for its own survey and only when its tiles hold the whole field (a 5 x 5 grid of points), at the coarsest order on disk whose pixels are no larger than the picture's. The picture is cut through the tangent projection, north up and east left, and kept as `<key>-hips.jpg` in the cutout cache; the chip says "Local HiPS" and the credit ends "Cut by Asterly from a local copy of the HiPS." Cached and Offline take a saved CDS download first, then a local HiPS, then the NINA cache, then (Cached only) a download; Online downloads first and cuts from a local HiPS only when the download fails [spec SKY-002]
- Region packs (#326): a closed "Region pack" panel under the picture on Framing. The area is a disc around the selected target, radius 0.5 to 30 degrees; the detail is a HiPS order of the chosen survey (from 3 to its deepest), named by its pixel size, and starts at the order whose pixels match the picture shown. Before anything is fetched it says how many tiles, about how many megabytes (tiles x a measured tile size: DSS2 colour 100 kB, 2MASS 120 kB, H-alpha 3 kB, Pan-STARRS taken as 100 kB) and how long at one tile every 1.5 s. More than 5000 tiles is refused (choose a smaller area or less detail); tiles wholly south of Pan-STARRS's -30 degrees are left out. Download fetches the tiles from the survey's CDS HiPS server (the alaskybis mirror when the first host fails), one request at a time with the identifying User-Agent, skips tiles already on disk, and stops at the first tile neither host gives; a stopped pack shows "stopped" and can be continued from its row. Nothing is fetched while Offline (the button is off and the panel says why). Each pack is a HiPS folder (its own `properties` plus `asterly-pack.json`) under `%LOCALAPPDATA%\Asterly\hips-packs`, never in either repo and never bundled or shared; its row shows the tiles on disk, the size and Delete, which removes only that folder [spec SKY-003]
- At night the picture is turned into red by its brightness [spec UI-004]
- The images are third-party copyrighted; use is for personal planning. The commercial-use position is not stated by CDS or STScI and must be settled before any paid split

## Horizon import and the real Site and Rig
- `asterly horizon import --site <name> --from <file> [--effective yyyy-MM-dd] [--replace]` reads a NINA horizon file (azimuth and altitude, with or without a header) or a Theodolite app log and writes a dated Horizon to `horizons/<site>.json`; the owner's other dates and fields are kept, the same date needs `--replace` [spec DATA-008]
- A Theodolite log keeps the highest reading for each whole degree of true-north heading, the safest reading and how the owner's own `.hrz` was made; magnetic headings, fewer than 8 headings and negative angles are refused or reported; a gap wider than 45 degrees is warned about and interpolated [spec DATA-008]
- Effective date: `--effective`, else the day a Theodolite log was measured, else today
- Flats sets are 30 frames, the owner's own count (it was 25 before); the budget is frames x (exposure + 2 s) + 30 s per set [spec PREF-002]

## Backup target (ticket #38)
- The backup is the highest-ranked other target with at least 60 minutes of Usable time starting at dusk (a window that began earlier counts) and at least 30 degrees on the sky from the primary [BackupRules, spec EXP-004]
- Only a target the Rig has a filter for is taken as the backup (#486, #487), so a Rig without a narrowband filter can still export. A backup given with `--backup` is not checked for this first; the export then says which filter is missing.

## NINA export (tickets #36 to #38 and the Export screen of #40)
- `asterly export --site <name> --rig <name> [--date] [--target <id>] [--backup <id> | --no-backup] [--flats start|after|none] [--template <file>] [--out <file>]` and the Export stage of the app build one sequence file per Night, `<data>/exports/<date>-<target>.json` [spec EXP-005]
- The template is the owner's Asterly template (docs/nina-template.md): `template.asterly.json` beside the default `template.json` is used when it exists. The export finds the groups named `Asterly: ...`, clones those the plan needs, writes the target, J2000 position, sky position angle and clock times, and drops the rest; it builds nothing the template does not hold [spec EXP-001, EXP-002]
- Segments: one per Usable window and filter, from the plan (a Project using both modes keeps its own segments); times are clock times on the Site's time zone, and Preflight warns when the PC is on another zone [spec EXP-002, PREF-001]
- Flats: `--flats` or the rule (a panel: start of the night when the target is not usable at dusk, otherwise after capture; sky flats: none); one set per filter of the flats plan, 30 frames; the other side of a meridian flip is not exported and a warning says so [spec EXP-003]
- Backup: the rule above (60 minutes of Usable time at dusk, 30 degrees from the primary), placed after the primary; `--no-backup` leaves it out [spec EXP-004]
- Export page (#258): the can-export mark, "Export file" and "Open folder" in one row at the top, the file note under it and the
  warnings folded into an "N warnings" expander; "Preflight ›" sits in the Pick detail's tab row, so it shows on every tab
- Export page (#261, owner, 2026-11-02): the Target / Backup / Project lines are gone; the target and backup are two labelled lanes on
  the night's axis (sunset to sunrise), each stretch filled and named by its filter, the target's meridian flip a dashed line named
  "Flip 00:05"; an empty backup lane says why (not included, or none qualifies). The file path is said once, in the file note. The
  angle-rule warning (NINA's camera angle is the long side's plus 90, checked on one target) is given only for a turned frame: a
  target or backup whose camera angle is not 90 or 270 degrees (within 0.5), so not for a frame with its long side at 0 [spec EXP-006]
- Preflight page (#261): the heading is "Rig ready" or "Rig not ready" beside the night chip; target, night and Site are the top bar's.
  Each check is one row of a compact grid: its mark, its name and a short value ("ed100", "1.0 h old", "found", "2 sets, 12 min");
  the full detail and the fix button show only under a check that does not pass. The template check names the file it looked for
  only when it fails. The "Flats budget per set" line is gone. The command line keeps its full lines and heading
- Layout (#261): Preflight and Export use the full width, and two columns once the pane is 1000 px or wider (a window of about
  1400 px): checks left and flats right on Preflight, the export and its options left and the lanes and "What goes to NINA" right on
  Export. Pick's Situation goes to two columns at the same pane width (a 2560 px window): the signal, the strips and the panels left,
  the Timeline chart right
- NINA sequence check (#254, moved from Preflight): once the file is written it is read back and checked as NINA loads it (each `$id`
  once, every `$ref` defined before use); Pass or Fail with the problems named, shown under the row on Export and printed by
  `asterly export` (a Fail exits 1). It holds until the plan, target, options or file change [spec EXP-006]
- Refused with each problem named: an empty or non-JSON template, no root container, a missing group, a filter the template does not know (regenerate it with `filters.json`), a Rig without the needed filter, a target with no Usable time; the output is checked for unique ids, references defined before use and one clock provider [spec EXP-006]
- Night mode draws text in grey-scale anti-aliasing, because sub-pixel text has blue and green fringes [spec UI-004]

## Labelled NINA templates (owner, 2026-11-16, #139)
- The owner may keep several NINA Advanced Sequencer templates (LRGB, dual-band, a flats-heavy one). They are listed in `nina/templates.json` in the data folder: `{ "schemaVersion": 1, "templates": [ { "label": "LRGB", "file": "templates/lrgb.json", "defaultFor": ["main"] } ] }`. The file is relative to the `nina` folder, or a full path. Asterly reads the templates and never changes them [spec EXP-007]
- Settings, Stations, NINA templates: add, change and remove entries and name the Rigs each one is the default for. A label is used once, a Rig is the default of one template at most, and a file that is not there is refused with its path. Saving an empty list removes the file [spec EXP-007]
- Export: with a list, a Template choice next to Flats. It starts at the chosen Rig's default, else "Template file in Settings" (the single template as before: the Settings path, else `template.asterly.json`, else `template.json`). Another choice applies to this export only, and choosing a Rig goes back to its default. Choose template… picks a file for the Settings choice. Preflight and the written-file check use the chosen template [spec EXP-007]
- Data sync carries `nina/templates.json` and the `nina/templates/` folder. A labelled template kept elsewhere in `nina/` is not synced, except `template.json` and `template.asterly.json`
- A list that cannot be read is said on the Stations tab, and Export falls back to the Settings template

## Two angles: the long side and NINA's camera angle (issue #59)
- Asterly's position angle is the sky angle of the sensor's long side, north through east, folded into 0 to 180: the framing line, the survey picture (turned by 90 minus it) and the catalogue all use it [spec FRAME-005]
- NINA's position angle is the direction the camera's up side points, so it is the long side's angle plus 90 degrees. Checked on the owner's NINA Framing Assistant (M31: framed along the galaxy it saved 125 where the long side is at about 35). The export, the flats sets (before the flip, plus 180 after) and the Frame screen's "NINA camera angle" line use it [FramingRules.CameraAngleDeg, spec FRAME-005]
- Verified on one target; the first solved frame in NINA still settles the 180 degree choice and the mirrored cases

## Placing and turning the frame (issue #58, 2026-10-30)
- A single-frame Project's frame can be moved and turned on the Frame tab's survey picture: drag on the picture to move the centre, or type the centre's offset from the target (east and north, arcminutes) and NINA's camera angle (0 up to 360 degrees); a slider turns it by whole degrees. Both ways, because dragging is quick and the numbers are exact [spec FRAME-007]
- The angle shown and stored is NINA's camera angle, the number the export writes (the convention of issue #59), so there is one number to read.  The same 180 degree caveat applies: the outline looks the same at an angle and at that angle plus 180, and the first solved frame settles which one the camera means
- The placement is a manual value (DATA-003) kept in `overrides/projects/<project>.json` under `framing` (`offsetEastArcmin`, `offsetNorthArcmin`, `cameraAngleDeg`); the owner's Project file is not touched. The Framing card's one Save / Undo / Reset bar (#260) holds it with the mode: Save writes the placement (and the mode, when it changed), Undo drops the draft of both, Reset deletes the placement and the computed framing (on the target, camera angle from the catalogue) shows again. A refresh never replaces it. The centre must be within 600 arcmin of the target each way; anything else is refused with a message and nothing is written [spec FRAME-007, DATA-003]
- The offset is on the plane tangent to the sky at the target (the gnomonic projection the mosaic panels use), checked against Astropy's TAN projection (`tools/golden/frame_offsets.py`)
- The export writes the frame centre (target, Center and rotate, and the above-horizon gate) and the chosen camera angle; the flats sets use the chosen angle (plus 180 after the flip). A placement never changes a Score, the Usable windows or the ranking; those still use the target's own position
- A single frame's survey picture is now twice the Rig's field, still centred on the target and turned to the computed angle, with the frame drawn as an outline over it and a small cross on the target, so moving or turning the frame fetches nothing new
- Framing tab layout (#260): the Fit, Fill and Mode cards, then the survey picture at the full width of the pane with the outline and drag (its place is held while it loads, #82); the schematic diagram only when there is no picture; then one Framing card with the mode, the centre offset and the camera angle; then the text lines the cards lack (field of view, pixel scale, target size, camera angle, meridian, mosaic panels), without the framing, mode and frame-centre lines. The full list stays for the command line
- Only a single-frame Project has a placement. A mosaic keeps its panels and framing lock (FRAME-004) and ignores a stored placement; a target without a Project shows the computed frame and nothing can be moved until a Project is started. Several targets in one frame, composition on large objects and reading a framing from NINA are later (#148)

## Startup defaults (issues #45 and #47)
- The Night field shows the date of tonight for the selected Site as soon as the app starts (the Night that begins this evening; before local noon it is still the Night that began the evening before, but only until that Night's dawn (nautical since #243), after which the morning looks ahead to the coming Night; a Night without any dark keeps the noon rule; #93, 2026-10-23). A date the owner has not chosen follows the Site; a chosen date stays; clearing it still means tonight [spec UI-003]
- Pro is on for a first run (no settings file, or no Pro choice in it); once the owner turns it off the choice is kept in `app-settings.json` [spec UI-001]
- The window opens where it was closed (#69): size, position and maximised state, the stage and the Pick detail tab are kept in `app-settings.json` when the window closes. A maximised window keeps its normal size for un-maximising. A position whose top strip is not at least 100 pixels on a screen's working area now (a monitor unplugged) is not used; a size under 200 or a stage that is no longer a page of the rail means the default (Today, Situation) [spec UI-003]

## Chart axis and twilight

The Pick chart and strip run from sunset to sunrise (Sun at -0.8333 degrees), with the twilight stages shaded at both ends: civil (to -6), nautical (to -12) and astronomical (to -18), fading toward night. The Night caption uses the night's nautical dusk and dawn (#243); broadband's Usable windows stay inside astronomical dusk and dawn, and the astronomical twilight is shaded between them. The twilight times are checked against Astropy golden data (	ools/golden/night_summary.py).

## Week strip (Conditions)

Seven nights from the planned one. Each night is rated by the same Conditions verdict as tonight (Go, Marginal, No-go from the longest clear stretch, see above), so the strip and the Conditions screen cannot disagree. A night the forecast does not reach at all has no rating. Outlook nights (#138, 2026-10-30): a night whose dusk (nautical since #243) is more than 3 whole days after the forecast was issued (its first hour when the source gives no issue time) is an outlook, not a forecast. The engine decides it (`NightOutlook.IsOutlook`, with the reason as text) and the threshold is the Expert setting "Outlook after" (`outlookAfterDays`, 0 to 10 days). It counts from the forecast's issue rather than from today, so an old forecast turns outlook sooner. It is in days, not derived from the forecast's time step: the MET Norway adapter expands 6-hourly steps into hourly entries before the engine sees them, and day 3 is about where both forecast skill drops and MET Norway thins its steps. An outlook keeps its verdict and score; the card says "Outlook" in words, is faded to 0.75, and its clear bar is drawn at half brightness on top of that, so the weight drops by brightness, never by hue (night mode included); the tooltip gives the reason and Today's "next good night" adds "(outlook)". This replaces the earlier "uncertain" mark, which counted 3 days from today. Wind and dew warnings flag a night but do not change its rating.

Moon: each night shows the Moon's % lit and its Moon-free hours ("Moon 80%, 3.0 h free"; Moon below the horizon, or under 15% lit). The night has no mode of its own: until 2026-10-24 it showed NB or NB+BB from a 2 h Moon-free rule, which contradicted the per-target Moon rule and was removed with its Expert threshold (#76). Moon-free hours come from the Moon track sampled every 10 minutes, so they are good to about 0.2 h. Without a forecast the strip shows only the astronomy (dark and Moon-free hours).

## Rain, gusts and dew (Conditions)

Data: MET Norway locationforecast 2.0 `complete` (see `docs/research/weather-extras.md`). Gust and fog are not forecast beyond about 60 hours.

- Rain: an hour with 0.2 mm or more is not clear, whatever the cloud cover. Six-hour steps are spread evenly over their hours. The reasons say how many hours of the night had rain.
- Gusts: a warning from 12 m/s (the sustained wind warning stays at 8 m/s). Warnings never change the rating.
- Dew: a warning when the air temperature is within 2 degrees C of the dew point. Without a dew point in the data, the earlier rule (humidity 95% or more) is used.
- Seeing: from 7Timer! ASTRO, off until the owner ticks "Use 7Timer seeing" (it sends the Site's coordinates, rounded to 0.001 degrees, over plain HTTP). Levels 1 (best) to 8 (worst) for seeing and for transparency, every 3 hours for about 3 days. Seeing is shown in arcseconds as 7Timer! documents them (under 0.5, 0.5-0.75, 0.75-1, 1-1.25, 1.25-1.5, 1.5-2, 2-2.5, over 2.5); a level is a range, so a night's mean is the range between the mean lower and mean upper edge ("under", "over" or "or more" at the open ends). It is shown as a ring in the keogram and never part of the rating or the ranking. Each point is taken as centred on its time (an assumption, see the research note). Answers are kept for 3 hours. Meteoblue is not used: see the research note.

## Best targets on Today

The three targets shown on Today are the first three rows of Pick's unfiltered list (#249, owner, 2026-11-02): a target with an Active Project that still needs hours (or has no hour goals) comes first, as on Pick. Inside each group the Score order is kept. A paused, finished, planned or idea Project does not move its target up; it ranks with the other targets and keeps its project tag. Each card shows the same 0 to 10 Score meter as its Pick row (#78).

## Score as shown (#78, decided 2026-10-24)

The engine's Score stays 0 to 100; the UI shows it only as 0 to 10. The meter's number and colour on Pick rows and Today's cards come from hours and framing only (#245, owner, 2026-11-02): the base score scaled to 10 against its maximum (`BaseScale`, 80 by default), rounded down, with the usual levels (docs/adr/0005), so a 10.6 h target with a perfect fit (78.7 of 80) reads 9, green. The progress boost and the favourite and recent points are a separate mark beside the meter, in tenths ("+0.8"), shown only when they add at least 0.1. The Score and the order still count them. Until #245 the meter was the whole Score divided by ten, so in practice only projects and favourites reached green. Pro and Detail lines give the parts in tenths of that scale ("progress +0.6", "score 7.3 of 10", "+0.6 to the score"). The Pick list puts the targets of an Active Project with hours still to do (or no hour goals) first under "Projects", then the other targets under "Other targets", each group in Score order, and its header says so (#249, owner, 2026-11-02; until then every project but an Archived one came first). Since #396 (2026-11-16) a Planned project is in the Projects group too, after the Active ones; only the Active ones are lifted on Today. A project in any other state ranks with the other targets, keeps its state tag, and is listed even past the list length. The number on a row is its place in the list, not the overall rank. The command line keeps the 0 to 100 figures.

## Traffic-light scores (Today)

Whole numbers 0 to 10; 0 to 4 red, 5 to 7 yellow, 8 to 10 green (docs/adr/0005). Weather: 10 x the longest clear stretch over 6 hours (at most 10), less 1 per weather warning, not below 0; no forecast, or one that does not reach the night, gives no score. Seeing: by arcseconds, not by level (#102, 2026-10-23; the levels are not evenly spaced in arcseconds, so the level-linear score gave very good 1-1.25 arcsec a yellow 6): each 7Timer! level is read at the middle of its documented range (0.25, 0.625, 0.875, 1.125, 1.375, 1.75, 2.25, and 2.75 for over 2.5), a mean between levels between their middles, and the score is 10 x (2.75 - arcsec) / 1.75, so 10 at 1.0 arcsec or better and 0 from 2.75; green to 1.5 arcsec, yellow 1.5-2, red from 2. The Seeing gauge in "The night" uses the same score. Target: 10 x usable hours over 6 hours, at most 10, for the picked target. Through the night the picked target is green while usable, yellow while up but not usable, red below the horizon. Each stretch also says why (#135, 2026-10-30), in the order the engine rules it out: below the horizon, twilight (Sun not yet 18 degrees down), under the limit (the minimum altitude, or the horizon profile raised to the floor), the Moon (broadband), and otherwise cloud where the forecast rules the hour out (an hour it gives that is not clear, or, when it reaches the night, a dark hour it does not give; #77, #178; owner, 2026-11-02, #251), else a window shorter than the 60 minutes that count (PICK-003). The strip, the keogram's target line and the Pro hourly table share this rule, so they name the same hours cloud. The cause is drawn as a mark over the colour (dots twilight, a line under the limit, slashes the Moon, ticks too short, a wave cloud) and named under its stretch on the strip and in its tooltip, so it does not rest on hue (no caption or key line under the strip, #261). Each signal is drawn as a mark (circle, triangle, square, or an empty ring for no score), ten segments filled up to the score and the number; at night the colours become brightness steps of red.

Week strip (#131): each night shows the same weather score as Today's for its night ("Go · 7/10") beside its rating mark. Preflight's overall meter is the share of checks that pass, held in the band of the night's state: at most 4 (red) with a failure, 5 to 7 (yellow) with warnings only, 8 or more when all pass. Export's can or cannot is a mark and words, not a meter. The keogram dial shows the night from an hour before dusk to an hour after dawn (nautical since #243), clockwise from the lower left over the top, with a gap at the bottom; hour labels every second hour at 13 px, ring names at 12 px, altitude marks at 11 px.

Keogram layout (#168, owner's choice of five prototypes, 2026-10-30): the observer is the centre and the rings go outward by distance: the gust and dew warnings (dots for dew on the inner half, slashes for gusts on the outer half, in the warning colour), cloud, seeing, the Moon, and the target band, where the target's height above the horizon is a curve (horizon at the inner edge, 90 degrees at the outer) over the limit in its direction (the Site's Horizon in effect raised to the floor, which replaces the minimum altitude, or the flat minimum altitude without one, as the pick chart's limit line; PICK-006, #244), drawn as a grey silhouette. The sky (day, twilight stages, night) is the background of the dial, not a ring (#173). Every cell is drawn in its level's colour, faint across the ring and solid up to its fill, where a fuller cell is better (#169): cloud by the cloud gauge's levels (clear up to the clear limit, fair up to twice it, poor above), filled by the clear share of the sky; seeing by the Seeing signal's arcsecond score, filled by score / 10; the Moon good below the horizon, poor where it blocks the picked target (broadband), fair while up otherwise, filled by 1 - altitude / 90; the target band as its availability strip (green usable, yellow up but not usable, red below the horizon). The go windows (#170) are the picked target's Usable windows, which already leave out the hours that are not clear; without a target, the dark hours that are clear by the forecast, or all the dark hours without one. Outside them the rings are dimmed, and each has a stripe outside the rings with its start and end times. The centre writes, as in the prototype, the night's word in capitals (the engine's verdict: GO, MARGINAL or NO-GO in its level's colour; DARK without a forecast), the go windows (the first two, then "and N more"), their hours together ("5.2 h usable"; "clear and dark" without a target, "dark" without a forecast) and, while the present is on the dial, what they mean now ("now: go until 01:00", "now: wait, go at 20:01", "now: no window left"). Today has no headline above the keogram any more (owner, 2026-10-30): the word is in the dial, the plan time in the status bar, the warnings in the warnings ring; only the no-forecast note stays. A checkbox under the readout table draws the keogram as an arch instead (half the dial over a horizon line, dusk at the left, dawn at the right, the ring names standing at the left feet of the rings and the centre's words under the line); the arch takes the whole width, up to 900 px, with the cards and the readout under it, and the choice is remembered in the settings. The readout table keeps one height (one line per row, a long value cut with an ellipsis), so moving over the dial never moves the layout. A spoke marks the present (#172). There is no grid and no ring border: only the clock has hour marks, outside the rings. Pointing at an hour draws a thin spoke there, and a readout table in the right column, under the Best-for-tonight cards, lists every ring at that hour from the observer outward with its level's mark (warnings, cloud with rain, seeing, the Moon, the target and whether it is usable, and whether the hour is in a go window); without a pointer it shows the present while it is on the dial. It replaces the hover tooltip. The prototype is kept on the branch prototype/keogram-168.

Pick: each ranked target shows its own availability signal (the same Target score, from its usable hours) and a slim strip through the night. The selected target's Situation shows one signal, the Target signal, with the night's verdict and Weather score as a chip beside it (the same chip as beside Preflight's heading), and the labelled strip under it (#261, owner, 2026-11-02): Weather and Seeing are the same for every target and live on Today. The ranking and the Score are unchanged.

Frame: the selected target shows the sensor''s field of view and the target to one scale (a target larger than the sensor spills out of the rectangle), the Fit signal (the framing fit, 0 to 1, as 0 to 10 with the usual colours), how much of the short side it fills, whether it is a single frame or a mosaic, and the night strip with the meridian marked. The text lines stay below; the meridian time is not one of them (#261): it is said once, as the flip line named on the Situation chart and strip.

Site page (owner, 2026-10-31; floor 2026-11-02, #244): the limit is the Horizon in effect on the night raised to the floor (20°, Settings, Expert) wherever it dips below it, or the flat minimum altitude without a Horizon; a Horizon replaces the minimum altitude (PICK-006), so the Site page draws one limit line, and the dashed minimum only for a Site without a Horizon. The Horizon line in the facts names the floor. Open sky: the share of the sky above the limit by solid angle, the mean over each degree of azimuth of 1 - sin(limit), so a flat 30 degrees leaves 50 %; the signal is 10 x that share rounded down (green from 8, yellow from 5). The eight compass sectors give the mean limit over 45 degrees round N, NE and so on. Declination reach, open sky, the sectors, the meridian text and tonight's cost all use that limit. Declination reach: for each whole degree of declination, the longest stretch above the limit in one turn of the sky (hour angle on a sidereal-minute grid, geometric altitude, in clock hours: sidereal hours x 0.99726957), coloured by the Target signal's scale (10 x hours / 6), and checked against Astropy (tools/golden/site_reach.py, within 0.05 h). Tonight's cost: for the current target and the recent ones, in astronomical darkness with no weather and no Moon, the hours above the ground (altitude 0) and the hours that also clear the limit; the difference is behind the limit. Sky darkness scale (#214): a Bortle class is shown as it is; an SQM reading is placed by the usual steps (21.99 and up Bortle 1, 21.89 2, 21.69 3, 20.49 4, 19.50 5, 18.94 6, 18.38 7, 17.80 8, below that 9), which are approximate. Green is a sky the engine counts as dark (Bortle 4 or darker, or SQM 21.0 or better, SkyDarknessRules), yellow to Bortle 6, red above. The year (#216): each night's dusk to dawn with the Sun 18 degrees down, searched as for the night's plan (so the night_summary golden data covers it); 0 on a night with no astronomical darkness.
