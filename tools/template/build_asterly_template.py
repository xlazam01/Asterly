"""Builds the Asterly version of the owner's NINA template (3.2 shape).

    python tools/template/build_asterly_template.py [source] [output]

source  default astro-data/nina/template.json        (the owner's own file; never modified)
output  default astro-data/nina/template.asterly.json

Optional: astro-data/nina/filters.json, a list like [{"name": "L-Pro", "position": 3}, ...], the filter names exactly as
they are in the NINA profile. Without it the template has the one filter the owner's file already contains.

Every group Asterly fills is a container with a stable name starting with "Asterly:", so the export finds it by name and
clones it. NINA's own "Annotation" item (it does nothing at run time) says why each group is there.

Item shapes: everything except TimeCondition, AboveHorizonCondition and WaitLoopData is cloned from the owner's file.
Those three come from NINA 3.2's own golden file as described in docs/research/nina-advanced-sequencer.md (D.2, D.6) and
have not been loaded in NINA yet.
"""

from __future__ import annotations

import json
import sys
from pathlib import Path

import nina_template as nt

ROOT = Path(__file__).resolve().parents[2]
FLATS_FRAMES = 30          # FlatsRules.FramesPerSet in Planner.Engine
LIGHT_EXPOSURE_SEC = 300   # the "20x300s" the owner's template names; the owner's to change, Asterly does not plan it in v1
LIGHT_COUNT = 20

# Shapes that are not in the owner's file (research note D.2, golden file of NINA 3.2).
NEW_TYPES = {"TimeCondition", "AboveHorizonCondition", "WaitLoopData"}

ANNOTATION = {
    "$id": "0",
    "$type": "NINA.Sequencer.SequenceItem.Utility.Annotation, NINA.Sequencer",
    "Text": "",
    "Parent": {"$ref": "0"},
    "ErrorBehavior": 0,
    "Attempts": 1,
}


def annotation(text: str) -> nt.Node:
    node = nt.clone(ANNOTATION)
    node["Text"] = text
    return node


def rename(container: nt.Node, name: str) -> nt.Node:
    container["Name"] = name
    return container


def loop_of(container: nt.Node) -> nt.Node:
    return next(c for c in nt.walk(container) if "$type" in c and nt.short_type(c) == "LoopCondition")


def set_loop(container: nt.Node, iterations: int) -> None:
    loop = loop_of(container)
    loop["Iterations"] = iterations
    loop["CompletedIterations"] = 0


def set_filter(item: nt.Node, filter_info: nt.Node) -> None:
    for switch in nt.find_all(item, "SwitchFilter"):
        switch["Filter"] = nt.clone(filter_info)


def time_condition(provider: nt.Node, hours: int, minutes: int) -> nt.Node:
    return {
        "$id": "0",
        "$type": "NINA.Sequencer.Conditions.TimeCondition, NINA.Sequencer",
        "Hours": hours,
        "Minutes": minutes,
        "Seconds": 0,
        "MinutesOffset": 0,
        "SelectedProvider": nt.clone(provider),
        "Parent": {"$ref": "0"},
    }


def above_horizon(coordinates: nt.Node) -> nt.Node:
    return {
        "$id": "0",
        "$type": "NINA.Sequencer.Conditions.AboveHorizonCondition, NINA.Sequencer",
        "HasDsoParent": True,
        "Data": {
            "$id": "0",
            "$type": "NINA.Sequencer.SequenceItem.Utility.WaitLoopData, NINA.Sequencer",
            "Coordinates": nt.clone(coordinates),
            "Offset": 0.0,
            "Comparator": 3,
        },
        "Parent": {"$ref": "0"},
    }


def filters_from(path: Path, template_filter: nt.Node) -> list[nt.Node]:
    """FilterInfo objects for the filters Asterly will use: the owner's own one, or the list in filters.json."""
    if not path.exists():
        return [template_filter]
    infos = []
    for entry in json.loads(path.read_text(encoding="utf-8-sig")):
        info = nt.clone(template_filter)
        info["_name"] = entry["name"]
        info["_position"] = entry["position"]
        infos.append(info)
    if not infos:
        raise ValueError(f"{path} lists no filters")
    return infos


def build(source: nt.Node, filters_path: Path | None = None) -> nt.Node:
    result = nt.clone(source)
    start, targets, end = nt.items_of(result)

    # ---- the pieces the owner's template already proves ------------------------------------------------------------
    flats_set = nt.items_of(targets)[0]                      # "Sequential Instruction Set": the start-of-night flats
    dso = nt.items_of(targets)[1]                            # "Basic Sequence Target"
    imaging = nt.find_first(dso, "SequentialContainer", lambda n: n.get("Name") == "Target Imaging Instructions")
    empty_set = nt.find_first(dso, "SequentialContainer", lambda n: n.get("Name") == "20x300s")
    smart = nt.find_first(imaging, "SmartExposure")
    flats = nt.find_first(imaging, "AutoExposureFlat")
    wait = nt.find_first(dso, "WaitForTime")
    loop = loop_of(flats)
    coordinates = dso["Target"]["InputCoordinates"]
    provider = wait["SelectedProvider"]
    template_filter = next(
        sw["Filter"] for sw in nt.find_all(imaging, "SwitchFilter") if sw["Filter"] is not None and "_name" in sw["Filter"])
    filters = filters_from(filters_path or ROOT / "astro-data" / "nina" / "filters.json", template_filter)
    close_cover = next(i for i in nt.items_of(imaging) if "CloseCover" in i["$type"])
    open_cover = next(i for i in reversed(nt.items_of(imaging)) if "OpenCover" in i["$type"])
    switch_item = next(i for i in nt.items_of(imaging) if nt.short_type(i) == "SwitchFilter")

    def flats_for(info: nt.Node) -> nt.Node:
        copy = nt.clone(flats)
        set_filter(copy, info)
        set_loop(copy, FLATS_FRAMES)
        return copy

    def wait_group(name: str, text: str) -> nt.Node:
        group = rename(nt.clone(empty_set), name)
        nt.items_of(group).extend([annotation(text), nt.clone(wait)])
        return group

    # ---- Start and End: the owner's equipment steps stay exactly as they are ---------------------------------------
    nt.items_of(start).insert(0, annotation(
        "Asterly: this Start block is yours and is kept as it is: profile, connect, cooling, focuser. "
        "The export never edits it, so your equipment set-up always runs the way you built it."))
    nt.items_of(end).insert(0, annotation(
        "Asterly: this End block is yours and is kept as it is: switches off, warm the camera, find home. The export never "
        "edits it. Consider adding Park Scope (NINA's shipped end template warms the camera and parks the mount in parallel)."))

    # ---- flats at the start of the night -------------------------------------------------------------------------------
    start_items = nt.items_of(flats_set)
    first_flats = next(i for i in start_items if nt.short_type(i) == "AutoExposureFlat")
    index = start_items.index(first_flats)
    start_items[index:index + 1] = [flats_for(info) for info in filters]
    rename(flats_set, "Asterly: flats at start of night")
    start_items.insert(0, annotation(
        "Asterly: flats at the start of the night, before the target is imaged. Asterly's default when the Rig's flats method is "
        "a panel and the target is not yet usable (EXP-003): the sky is bright enough for panel flats while it is too bright "
        "to image. One Auto Exposure Flat per filter the plan needs; the frame count is Asterly's frames-per-set default "
        f"({FLATS_FRAMES}) and the export writes the plan's count. Panel brightness and exposure limits are yours."))
    start_items.insert(1, annotation(
        "Asterly: not here: a rotator move. NINA's flat routines contain none, and Asterly keeps no mechanical angle (ADR 0002). "
        "Flats for the other side of a meridian flip are yours to place (a Move Rotator Mechanical item before the set)."))

    # ---- the target, primary and backup --------------------------------------------------------------------------------
    rename(dso, "Asterly: target")
    dso_items = nt.items_of(dso)
    for old in [i for i in dso_items if nt.short_type(i) == "Annotation"]:
        dso_items.remove(old)
    dso_items.insert(0, annotation(
        "Asterly: the export fills this container's target: name, RA/Dec (J2000) and the sky position angle (FRAME-005). Every "
        "item below inherits them when NINA loads the file: Center and Rotate is 'Inherited', so it centres on this target and "
        "turns the camera to the position angle; plate solving corrects the rotation, so Asterly exports only the sky angle and "
        "keeps no rotator offset (ADR 0002)."))
    dso_items.insert(1, annotation(
        "Asterly: this container only runs while the target is above your NINA profile's horizon (the condition on it), once. "
        "If the target is not up when the container is reached it is skipped, and the next one runs: that is how the backup "
        "target takes over. The owner's steps below stay as they are."))

    segments, flats_after = [], []
    for info in filters:
        name = info["_name"]
        run = rename(nt.clone(empty_set), f"Asterly: segment run {name}")
        smart_copy = nt.clone(smart)
        set_filter(smart_copy, info)
        nt.find_first(smart_copy, "TakeExposure")["ExposureTime"] = LIGHT_EXPOSURE_SEC
        set_loop(smart_copy, LIGHT_COUNT)
        nt.items_of(run).append(smart_copy)
        nt.conditions_of(run).append(time_condition(provider, 23, 0))

        segment = rename(nt.clone(empty_set), f"Asterly: segment {name}")
        nt.items_of(segment).extend([
            annotation(
                f"Asterly: a filter segment. A target imaged in both modes (narrowband while the Moon blocks broadband, "
                f"broadband when it does not; PICK-005) gets one of these per stretch of the Night. 'Wait for time' holds until "
                f"the stretch starts; the 'Loop until time' condition on the run set ends it, and repeats the Smart Exposure "
                f"until then. Times are clock times on this PC, so the PC must be on the Site's time zone. Exposure "
                f"({LIGHT_EXPOSURE_SEC} s) and frames per round ({LIGHT_COUNT}) are yours: Asterly does not plan them in v1."),
            nt.clone(wait),
            run,
        ])
        segments.append(segment)

        after = rename(nt.clone(empty_set), f"Asterly: flats after capture {name}")
        nt.items_of(after).extend([
            annotation(
                "Asterly: flats after capture, for the filter just used, while the camera is still at the angle of the last "
                "light frames. The export keeps these groups when the owner chose 'after capture', and drops them otherwise (EXP-003)."),
            nt.clone(switch_item), nt.clone(close_cover), flats_for(info), nt.clone(open_cover),
        ])
        for switch in nt.find_all(after, "SwitchFilter"):
            switch["Filter"] = nt.clone(info)
        flats_after.append(after)

    nt.items_of(imaging)[:] = [
        annotation(
            "Asterly: the imaging instructions. The triggers on this group (meridian flip, autofocus after an HFR rise or a filter "
            "change) are yours and keep running during every segment. Segments run top to bottom; the export clones one "
            "segment group per planned stretch and filter."),
        *segments,
        *flats_after,
    ]

    def gate(container: nt.Node) -> None:
        conditions = nt.conditions_of(container)
        gate_loop = nt.clone(loop)
        gate_loop["Iterations"] = 1
        gate_loop["CompletedIterations"] = 0
        conditions[:] = [gate_loop, above_horizon(coordinates)]

    gate(dso)
    backup = nt.clone(dso)
    rename(backup, "Asterly: backup target")
    nt.items_of(backup)[0] = annotation(
        "Asterly: the backup target (EXP-004): the highest-ranked other target with an hour of Usable time at the start of the "
        "Night, at least 30 degrees from the primary. NINA 3.2 has no condition that tests another target, so 'primary target "
        "not available' means what the sequence can see: the primary is below your horizon when reached, or it has finished "
        "(its time cut-offs passed). The backup then runs inside its own time cut-off. If the primary finishes early the "
        "backup also runs: bound it with its segment times.")

    wait_primary = wait_group(
        "Asterly: wait for target",
        "Asterly: waits for the clock time at which the primary target becomes usable. The export keeps this group only when the "
        "target is not usable at the start of the Night; it is outside the target container because that container is "
        "skipped at once if its target is still below the horizon when it is reached.")
    wait_backup = wait_group(
        "Asterly: wait for backup",
        "Asterly: the same for the backup target; the export drops it when the backup is already up.")

    targets_items = nt.items_of(targets)
    targets_items[:] = [
        annotation(
            "Asterly: the Target area, in the order the sequence runs: flats at the start of the night, wait for the primary "
            "target, the primary target, wait for the backup, the backup target. The export keeps, fills or drops each group."),
        flats_set, wait_primary, dso, wait_backup, backup,
    ]

    nt.clear_parent_refs(result)
    nt.renumber(result)
    nt.share_providers(result)
    nt.renumber(result)
    nt.set_parent_refs(result)
    return result


def main() -> int:
    source_path = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "astro-data" / "nina" / "template.json"
    output_path = Path(sys.argv[2]) if len(sys.argv) > 2 else ROOT / "astro-data" / "nina" / "template.asterly.json"
    result = build(nt.load(source_path))

    problems = nt.check(result)
    if problems:
        print("The generated template has id problems:", problems)
        return 1

    nt.dump(result, output_path)
    print(f"Wrote {output_path}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
