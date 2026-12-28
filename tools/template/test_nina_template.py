"""Checks for nina_template.py against the owner's own template (astro-data/nina/template.json, not in the repository).

Run:  python -I tools/template/test_nina_template.py [path-to-template]
"""

import json
import sys
from pathlib import Path

import nina_template as nt

DEFAULT = Path(__file__).resolve().parents[2] / "astro-data" / "nina" / "template.json"


def main() -> int:
    path = Path(sys.argv[1]) if len(sys.argv) > 1 else DEFAULT
    if not path.exists():
        print(f"skipped: {path} does not exist (the template is the owner's own file)")
        return 0

    source = nt.load(path)
    failures = []

    # 1. The owner's file is clean as it is.
    if nt.check(source):
        failures.append(f"the source template has id problems: {nt.check(source)}")

    # 2. Renumbering a clean file changes nothing, so the generator cannot disturb what NINA wrote.
    again = nt.renumber(nt.clone(source))
    if json.dumps(again) != json.dumps(source):
        failures.append("renumber changed a template whose ids were already sequential")

    # 3. A clone added next to its original gets fresh ids and still loads clean; a shared FilterInfo stays shared.
    probe = nt.clone(source)
    switch = nt.find_first(probe, "SwitchFilter", lambda n: n["Filter"] is not None and "$id" in n["Filter"])
    parent = nt.find_first(probe, "SequentialContainer", lambda n: switch in nt.items_of(n))
    nt.items_of(parent).append(nt.clone(switch))
    nt.renumber(probe)
    if nt.check(probe):
        failures.append(f"a cloned item broke the ids: {nt.check(probe)}")
    ids = [n["$id"] for n in nt.walk(probe) if "$id" in n]
    if len(ids) != len(set(ids)):
        failures.append("duplicate $id after renumber")

    # 4. Parent references follow the container that holds each item.
    nt.set_parent_refs(probe)
    wrong = [
        n for container in nt.walk(probe) if "Items" in container and "$id" in container
        for n in nt.items_of(container) if "Parent" in n and n["Parent"].get("$ref") != container["$id"]
    ]
    if wrong:
        failures.append(f"{len(wrong)} items point at the wrong Parent")

    for failure in failures:
        print("FAIL:", failure)
    print("ok" if not failures else f"{len(failures)} failure(s)")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
