"""Makes the NINA template that ships with the sample data, so a first export on the sample data works (#125).

    python tools/template/make_sample.py

Reads astro-data/nina/template.json (not in the repository), replaces the NINA profile id with zeros, builds the Asterly
template for the four filters of data-samples/rigs/example.json (Dual-band, SII-OIII, L-Pro, UV-IR cut at positions 0 to 3)
and writes data-samples/nina/template.asterly.json. Run it again when the template generator or the sample Rig's filters change.
"""

from __future__ import annotations

import json
import tempfile
from pathlib import Path

import build_asterly_template as build
import nina_template as nt

ROOT = Path(__file__).resolve().parents[2]


def main() -> int:
    rig = json.loads((ROOT / "data-samples" / "rigs" / "example.json").read_text(encoding="utf-8-sig"))
    filters = [{"name": f["name"], "position": i} for i, f in enumerate(rig["filters"])]

    source = nt.load(ROOT / "astro-data" / "nina" / "template.json")
    nt.find_first(source, "SwitchProfile")["SelectedProfileId"] = "00000000-0000-0000-0000-000000000000"

    with tempfile.TemporaryDirectory() as folder:
        path = Path(folder) / "filters.json"
        path.write_text(json.dumps(filters), encoding="utf-8")
        result = build.build(source, path)

    problems = nt.check(result)
    if problems:
        print("id problems:", problems)
        return 1

    target = ROOT / "data-samples" / "nina" / "template.asterly.json"
    target.parent.mkdir(parents=True, exist_ok=True)
    nt.dump(result, target)
    print(f"Wrote {target} ({target.stat().st_size // 1024} KB) for {', '.join(f['name'] for f in filters)}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
