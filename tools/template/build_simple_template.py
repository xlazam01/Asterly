"""Builds Asterly's simple NINA template, which works for any Rig and ships with the app (docs/nina-template.md).

    python tools/template/build_simple_template.py

Reads data-samples/nina/template.asterly.json for item shapes NINA 3.2 has saved itself, leaves out everything that belongs to one
rig (profile, focuser moves, the empty focuser group) and writes nina/simple.template.json. Cool, Warm, Unpark and Park are the items of
NINA's own "Basic Sequence Startup" and "Basic Sequence End" examples.

One group stands for every filter: "Asterly: segment *" and "Asterly: flats after capture *". The export clones it per filter of the plan and
writes the filter's name. The filter position is -1, so a name NINA does not know is skipped, never matched to another filter by position.
Center and Center and Rotate are both in the target; the export keeps the one that fits the Rig.
"""

from __future__ import annotations

import sys
from pathlib import Path

import build_asterly_template as build
import nina_template as nt

ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / "data-samples" / "nina" / "template.asterly.json"
OUTPUT = ROOT / "nina" / "simple.template.json"
ANY = "*"
SAMPLE_FILTER = "Dual-band"

note = build.annotation


def item(kind: str, **values) -> nt.Node:
    return {"$id": "0", "$type": f"NINA.Sequencer.SequenceItem.{kind}, NINA.Sequencer", **values,
            "Parent": {"$ref": "0"}, "ErrorBehavior": 0, "Attempts": 1}


def named(container: nt.Node, name: str) -> nt.Node:
    return next(i for i in nt.items_of(container) if i.get("Name") == name)


def simple(source: nt.Node) -> nt.Node:
    result = nt.clone(source)
    result["Name"] = "Asterly simple template"
    start, targets, end = nt.items_of(result)

    def parallel(name: str, *items: nt.Node) -> nt.Node:
        group = nt.clone(named(targets, "Asterly: wait for target"))
        group["$type"] = "NINA.Sequencer.Container.ParallelContainer, NINA.Sequencer"
        group["Strategy"]["$type"] = "NINA.Sequencer.Container.ExecutionStrategy.ParallelStrategy, NINA.Sequencer"
        group["Name"] = name
        nt.items_of(group)[:] = items
        return group

    prepare = parallel("Asterly: prepare", item("Camera.CoolCamera", Temperature=-10.0, Duration=0.0), item("Telescope.UnparkScope"))
    finish = parallel("Asterly: finish", item("Camera.WarmCamera", Duration=0.0), item("Telescope.ParkScope"))
    nt.items_of(start)[:] = [
        note("Asterly: connect your equipment before you start. The camera is cooled to -10 and the mount unparked: change or delete what does "
             "not fit your equipment."),
        prepare,
    ]
    nt.items_of(end)[:] = [
        note("Asterly: guiding stops, the camera warms up and the mount parks. Set the mount's park position first, or delete Park Scope."),
        item("Guider.StopGuiding"), finish,
    ]

    def any_filter(container: nt.Node) -> None:
        for switch in nt.find_all(container, "SwitchFilter"):
            switch["Filter"]["_name"] = ANY
            switch["Filter"]["_position"] = -1

    flats_start = named(targets, "Asterly: flats at start of night")
    flat = next(i for i in nt.items_of(flats_start) if nt.short_type(i) == "AutoExposureFlat")
    any_filter(flat)
    nt.triggers_of(flats_start)[:] = []
    nt.items_of(flats_start)[:] = [
        note("Asterly: panel flats before the target is up, one set per filter. The panel's brightness (50) is a starting value: set yours."),
        flat,
    ]

    def target(container: nt.Node) -> None:
        centre_rotate = nt.find_first(container, "CenterAndRotate")
        centre = item("Platesolving.Center", Inherited=True, Coordinates=nt.clone(centre_rotate["Coordinates"]))
        imaging = named(container, "Target Imaging Instructions")
        segment = named(imaging, f"Asterly: segment {SAMPLE_FILTER}")
        segment["Name"] = f"Asterly: segment {ANY}"
        nt.items_of(segment)[0] = note("Asterly: one filter stretch. It waits for its start and repeats the exposures until its end, by this PC's clock.")
        next(i for i in nt.items_of(segment) if i.get("Name") == f"Asterly: segment run {SAMPLE_FILTER}")["Name"] = f"Asterly: segment run {ANY}"
        after = named(imaging, f"Asterly: flats after capture {SAMPLE_FILTER}")
        after["Name"] = f"Asterly: flats after capture {ANY}"
        nt.items_of(after)[:] = [
            note("Asterly: panel flats for the filter just used, with the camera still at the same angle."),
            next(i for i in nt.items_of(after) if nt.short_type(i) == "AutoExposureFlat"),
        ]
        any_filter(imaging)
        nt.items_of(imaging)[:] = [
            note("Asterly: the triggers here run during every stretch: meridian flip, autofocus after the stars grow or the filter changes. "
                 "Delete the autofocus ones without a motor focuser."),
            segment, after,
        ]
        nt.items_of(container)[:] = [
            note("Asterly: runs once, while the target is above the horizon of your NINA profile. Delete Run Autofocus without a motor focuser, "
                 "and Start Guiding without a guider."),
            centre, centre_rotate, nt.find_first(container, "RunAutofocus"), nt.find_first(container, "StartGuiding"), imaging,
        ]

    target(named(targets, "Asterly: target"))
    target(named(targets, "Asterly: backup target"))
    for name in ("Asterly: wait for target", "Asterly: wait for backup"):
        nt.items_of(named(targets, name))[0] = note("Asterly: waits until the target is up.")
    nt.items_of(targets)[0] = note("Asterly: read this sequence through and try it with NINA's simulators before you trust it with your equipment.")

    nt.clear_parent_refs(result)
    nt.renumber(result)
    nt.share_providers(result)
    nt.renumber(result)
    nt.set_parent_refs(result)
    return result


def main() -> int:
    source = nt.load(SOURCE)
    expanded = nt.expand_refs(source)
    result = simple(expanded)
    problems = nt.check(result)
    if problems:
        print("id problems:", problems)
        return 1
    OUTPUT.parent.mkdir(exist_ok=True)
    nt.dump(result, OUTPUT)
    print(f"Wrote {OUTPUT} ({OUTPUT.stat().st_size // 1024} KB)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
