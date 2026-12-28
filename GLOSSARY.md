# Asterly

Asterly is an astrophotography planner. It decides what to image on a given night, how it is framed, whether the rig is ready, and produces an exported sequence for NINA.

## Language

### What is planned

**Project**:
One target (or one mosaic) with hour goals per filter, followed across nights, Sites and seasons. Moves through Idea, Planned, Active, Paused, Complete, Archived.
_Avoid_: Target (when the goals and history are meant), job

**Frame list**:
The light frames a folder scan found for a Project, per remembered folder: start (DATE-OBS), filter, exposure and file. The Project's files-sourced hours are the sum over its unique frames. Sessions may be built from it later.
_Avoid_: Ingest (which moves files; a scan only reads), import

**Night**:
One calendar night at one Site, from astronomical dusk to astronomical dawn, identified by the local date on which it starts. Conditions and Pick are computed for a Night.
_Avoid_: Session (a Night is planned, a Session is recorded), evening

**Session**:
The record of what was actually captured on one Night at one Site with one Rig: rig snapshot, frames per filter, notes and issues.
_Avoid_: Run, log entry

**Plan**:
The engine's output for a Night, plus the exported sequence. It is not stored or managed as an entity.
_Avoid_: Schedule (NINA Target Scheduler owns scheduling)

### Where and with what

**Site**:
A place with coordinates, elevation, an IANA time zone, a minimum altitude or a dated Horizon, and sky darkness. Permanent pier or portable.
_Avoid_: Location (in code and docs), observatory

**Horizon**:
The dated profile of obstructions at a Site. When absent, a Site's flat minimum altitude applies.
_Avoid_: Skyline, obstruction map

**Rig**:
The imaging equipment as one profile: scope, camera, filters, rotator, mount, flats method. v1 is built around one main rig.
_Avoid_: Setup, equipment profile

**Station**:
An imaging station Asterly plans for, exports to and sends to: a NINA with the Advanced API or a Polaris station. Kept in the stations list on this PC, never in the data folder.
_Avoid_: Instance, NINA (when any station is meant), observatory

**Station type**:
What a Station is: NINA (the main type and the default) or Polaris. The type decides the export format, the checks and the names on screen, such as NINA's camera angle or its filter wheel.
_Avoid_: Kind, backend

**Active station**:
The one Station the plan, Preflight, Export and Send use, chosen with the station selector in the top left corner of the main window. Others can be set up and checked, but only one is active.
_Avoid_: Current station, default station

### Deciding

**Usable hours**:
The time within a Night during which a target is above the Site's minimum altitude or Horizon and the Sun is below −18°.
_Avoid_: Visible hours, dark time

**Imaging mode**:
Narrowband or broadband. Each Pick candidate gets a recommended mode from its object type, which a Project can override, or mark as both. The Moon blocks broadband but not narrowband.
_Avoid_: Filter type, band

**Filter segment**:
A stretch of a Night with one recommended filter and the reason for it. A Project marked as both modes splits the Night into narrowband then broadband segments.
_Avoid_: Block, phase

**Framing mode**:
How a Project is framed: single frame, positioned by hand and the default, or mosaic, with panels computed by the engine.
_Avoid_: Layout

**Frame placement**:
A single frame moved and turned by hand: the centre's offset from the target (east and north, arcminutes) and NINA's camera angle. A manual value kept with the Project; without one the frame is the computed framing, on the target with the long side along its major axis.
_Avoid_: Composition, custom framing

**Verdict**:
The Go, Marginal or No-go call for a Night from cloud cover, with its reasons. It never changes the ranking. A forecast that is too old gives none.
_Avoid_: Status, grade

**Outlook**:
A Night whose dusk is more than a set number of days (Expert, "Outlook after") past the Conditions snapshot's issue time. Its Verdict is still given, with less weight in the week strip.
_Avoid_: Uncertain, long-range forecast

**Score**:
A single number from 0 to 100 that ranks a Pick candidate for a Night, with a templated "why" line. Weights are fixed in v1.
_Avoid_: Rating, priority

**Conditions snapshot**:
The weather values (hourly cloud cover, temperature, humidity, wind) handed to the engine for a Night. When absent, the engine plans on astronomy alone and marks weather as not available.
_Avoid_: Forecast (the snapshot is the engine's input, not the provider's product)

**Provenance source**:
The tag every value carries saying where it came from: computed, files, station or manual. A station value was read from the active Station (its type and name are given in the detail). A manual value is never silently overwritten and can be reset.
_Avoid_: Origin, tag
