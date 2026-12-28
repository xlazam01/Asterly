"""Checks the generated Asterly template against the owner's own template.

Run:  python tools/template/test_asterly_template.py [source] [generated]
Both files live in astro-data/nina (not in the repository); the check is skipped when they are missing.
"""

import json
import sys
import tempfile
from pathlib import Path

import build_asterly_template as build
import nina_template as nt

ROOT = Path(__file__).resolve().parents[2]


def group_names(node):
    return [n["Name"] for n in nt.walk(node) if "$type" in n and n.get("Name") and "Container" in n["$type"]]


def condition_types(container):
    return [nt.short_type(c) for c in nt.conditions_of(container)]


def check_structure(generated, source, filter_names, failures, label):
    if nt.check(generated):
        failures.append(f"{label}: id problems: {nt.check(generated)}")

    # The owner's equipment steps are untouched: same items in the same order, apart from our annotation.
    start_src, _, end_src = nt.items_of(source)
    start, targets, end = nt.items_of(generated)
    for area, src, new in (("Start", start_src, start), ("End", end_src, end)):
        kept = [nt.short_type(i) for i in nt.items_of(new) if nt.short_type(i) != "Annotation"]
        if kept != [nt.short_type(i) for i in nt.items_of(src)]:
            failures.append(f"{label}: {area} area items changed")
    if nt.find_first(generated, "SwitchProfile")["SelectedProfileId"] != nt.find_first(source, "SwitchProfile")["SelectedProfileId"]:
        failures.append(f"{label}: the profile id changed")

    # The groups the export looks for, each exactly once, and the Target area in the order the sequence runs.
    wanted = ["Asterly: flats at start of night", "Asterly: wait for target", "Asterly: target", "Asterly: wait for backup", "Asterly: backup target"]
    for name in filter_names:
        wanted += [f"Asterly: segment {name}", f"Asterly: segment run {name}", f"Asterly: flats after capture {name}"]
    names = group_names(generated)
    for name in wanted:
        # the backup is a copy of the target, so its filter groups appear twice
        expected = 2 if any(name.endswith(f) for f in filter_names) and not name.startswith("Asterly: flats at") else 1
        if names.count(name) != expected:
            failures.append(f"{label}: group '{name}' found {names.count(name)} times, expected {expected}")
    order = [i["Name"] for i in nt.items_of(targets) if i.get("Name")]
    if order != wanted[:5]:
        failures.append(f"{label}: the Target area runs in the order {order}")

    # Gates: the primary and the backup run once and only while the target is above the horizon.
    for name in ("Asterly: target", "Asterly: backup target"):
        dso = next(i for i in nt.items_of(targets) if i.get("Name") == name)
        if condition_types(dso) != ["LoopCondition", "AboveHorizonCondition"]:
            failures.append(f"{label}: {name} has conditions {condition_types(dso)}")
        elif nt.conditions_of(dso)[0]["Iterations"] != 1:
            failures.append(f"{label}: the gate on {name} does not run once")
        else:
            above = nt.conditions_of(dso)[1]
            if not above["HasDsoParent"] or above["Data"]["Offset"] != 0.0:
                failures.append(f"{label}: the horizon gate on {name} is not set up to inherit the target at the horizon")

    # Segments: each run set ends on a clock time, uses the same provider type as the owner's Wait For Time, repeats a Smart Exposure.
    for run in [n for n in nt.walk(generated) if (n.get("Name") or "").startswith("Asterly: segment run ")]:
        if condition_types(run) != ["TimeCondition"]:
            failures.append(f"{label}: {run['Name']} has conditions {condition_types(run)}")
            continue
        time = nt.conditions_of(run)[0]
        if sorted(k for k in time if not k.startswith("$") and k != "Parent") != ["Hours", "Minutes", "MinutesOffset", "Seconds", "SelectedProvider"]:
            failures.append(f"{label}: the time condition in {run['Name']} has unexpected properties {sorted(time)}")
        provider = time["SelectedProvider"]
        if "$ref" in provider:
            provider = next(n for n in nt.walk(generated) if n.get("$id") == provider["$ref"] and "$type" in n)
        if "TimeProvider" not in provider["$type"]:
            failures.append(f"{label}: {run['Name']} does not use a manual clock time")
        if [nt.short_type(i) for i in nt.items_of(run)] != ["SmartExposure"]:
            failures.append(f"{label}: {run['Name']} does not hold exactly one Smart Exposure")

    # NINA keeps one object per date-time provider: defined once, referred to afterwards (two definitions load as unknown items).
    defined = [n["$type"] for n in nt.walk(generated) if "$type" in n and "DateTimeProvider." in n["$type"]]
    if len(defined) != len(set(defined)):
        failures.append(f"{label}: a date-time provider is defined more than once: {defined}")
    if not any("$ref" in n.get("SelectedProvider", {}) for n in nt.walk(generated) if isinstance(n.get("SelectedProvider"), dict)):
        failures.append(f"{label}: no item refers to the shared provider")

    # Flats and lights.
    for switch in nt.find_all(generated, "SwitchFilter"):
        if switch["Filter"] is None or switch["Filter"]["_name"] not in filter_names:
            failures.append(f"{label}: a SwitchFilter has no filter or one that is not in {filter_names}")
    for flats in nt.find_all(generated, "AutoExposureFlat"):
        if loop_iterations(flats) != build.FLATS_FRAMES:
            failures.append(f"{label}: a flats set has {loop_iterations(flats)} frames, not {build.FLATS_FRAMES}")
        for take in nt.find_all(flats, "TakeExposure"):
            if take["ImageType"] != "FLAT":
                failures.append(f"{label}: a flats exposure is not of type FLAT")
    for smart in nt.find_all(generated, "SmartExposure"):
        take = nt.find_first(smart, "TakeExposure")
        if take["ImageType"] != "LIGHT" or take["ExposureTime"] <= 0:
            failures.append(f"{label}: a light exposure is not a LIGHT with a positive exposure time")

    notes = [a["Text"] for a in nt.find_all(generated, "Annotation") if a["Text"].startswith("Asterly:")]
    if len(notes) < 12:
        failures.append(f"{label}: only {len(notes)} Asterly annotations")

    # Every item, condition and trigger points at the container that holds it.
    for container in nt.walk(generated):
        if "$id" not in container:
            continue
        for key in ("Items", "Conditions", "Triggers"):
            collection = container.get(key)
            if isinstance(collection, dict) and "$values" in collection:
                for item in collection["$values"]:
                    if isinstance(item, dict) and "Parent" in item and (item["Parent"] or {}).get("$ref") != container["$id"]:
                        failures.append(f"{label}: {item.get('$type')} in {container.get('Name')} has the wrong Parent")

    # Only item types the owner's template contains, plus the three shapes taken from NINA's own golden file.
    known = {nt.short_type(n) for n in nt.walk(source) if "$type" in n}
    new_types = {nt.short_type(n) for n in nt.walk(generated) if "$type" in n} - known
    if new_types != build.NEW_TYPES:
        failures.append(f"{label}: new item types are {sorted(new_types)}, expected {sorted(build.NEW_TYPES)}")


def loop_iterations(container):
    return build.loop_of(container)["Iterations"]


def main() -> int:
    source_path = Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "astro-data" / "nina" / "template.json"
    generated_path = Path(sys.argv[2]) if len(sys.argv) > 2 else ROOT / "astro-data" / "nina" / "template.asterly.json"
    if not source_path.exists() or not generated_path.exists():
        print("skipped: the owner's template or the generated one is missing")
        return 0

    source = nt.load(source_path)
    generated = nt.load(generated_path)
    failures = []

    own_filter = next(sw["Filter"]["_name"] for sw in nt.find_all(source, "SwitchFilter") if sw["Filter"] and "_name" in sw["Filter"])
    filters_file = ROOT / "astro-data" / "nina" / "filters.json"
    # The checked-in generator reads filters.json when it exists, so the stale-file check uses the same input.
    rebuilt = build.build(source)
    if json.dumps(rebuilt) != json.dumps(generated):
        failures.append("the generated file is not what the generator makes from the owner's template (stale?)")
    names = [f["name"] for f in json.loads(filters_file.read_text(encoding="utf-8-sig"))] if filters_file.exists() else [own_filter]
    check_structure(generated, source, names, failures, "generated")

    # A filter list gives every filter its own groups.
    with tempfile.TemporaryDirectory() as folder:
        filters = Path(folder) / "filters.json"
        filters.write_text(json.dumps([
            {"name": "Dual-band", "position": 1}, {"name": "SII-OIII", "position": 2}, {"name": "L-Pro", "position": 3}]))
        many = build.build(source, filters)
        check_structure(many, source, ["Dual-band", "SII-OIII", "L-Pro"], failures, "three filters")
        positions = {sw["Filter"]["_name"]: sw["Filter"]["_position"] for sw in nt.find_all(many, "SwitchFilter")}
        if positions != {"Dual-band": 1, "SII-OIII": 2, "L-Pro": 3}:
            failures.append(f"filter positions are {positions}")

    for failure in failures:
        print("FAIL:", failure)
    print("ok" if not failures else f"{len(failures)} failure(s)")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
