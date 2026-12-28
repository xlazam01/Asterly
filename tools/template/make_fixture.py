"""Makes the template the export tests use, from the owner's own template with the personal parts replaced.

    python tools/template/make_fixture.py

Reads astro-data/nina/template.json (not in the repository), replaces the NINA profile id with zeros, builds the Asterly
template for three filters (IR Cut, L-Pro, L-Extreme at positions 0, 1, 2) and writes
tests/Planner.Export.Nina.Tests/Fixtures/template.asterly.json. Run it again only when the template generator changes.
"""

from __future__ import annotations

import json
import tempfile
from pathlib import Path

import build_asterly_template as build
import nina_template as nt

ROOT = Path(__file__).resolve().parents[2]
FILTERS = [{"name": "IR Cut", "position": 0}, {"name": "L-Pro", "position": 1}, {"name": "L-Extreme", "position": 2}]


def main() -> int:
    source = nt.load(ROOT / "astro-data" / "nina" / "template.json")
    nt.find_first(source, "SwitchProfile")["SelectedProfileId"] = "00000000-0000-0000-0000-000000000000"

    with tempfile.TemporaryDirectory() as folder:
        filters = Path(folder) / "filters.json"
        filters.write_text(json.dumps(FILTERS), encoding="utf-8")
        result = build.build(source, filters)

    problems = nt.check(result)
    if problems:
        print("id problems:", problems)
        return 1

    target = ROOT / "tests" / "Planner.Export.Nina.Tests" / "Fixtures" / "template.asterly.json"
    target.parent.mkdir(parents=True, exist_ok=True)
    nt.dump(result, target)
    print(f"Wrote {target} ({target.stat().st_size // 1024} KB)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
