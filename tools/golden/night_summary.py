"""Generate golden data for the Night summary (COND-001, COND-002) with Astropy.

Output: tools/golden/data/night_summary.json, committed. The .NET tests read it; they never run Python.

Definitions (shared with the engine, see issue #23):
  - A Night is searched from local noon of its local date for 24 h.
  - Dusk / dawn, the dark the Night is planned in (#243, option B): Sun centre crosses -12 deg (nautical; geometric, no
    refraction): first descending / next ascending crossing. Narrowband and the Moon use all of it.
  - Astronomical dusk / dawn: the same crossings of -18 deg, inside it; broadband uses only these. Null without them.
  - narrowbandOnly: the astronomical dark is missing or shorter than the smallest usable window (60 min, PICK-003).
  - Twilight (UI-002, the chart axis): the Sun centre crosses -0.8333 (sunset / sunrise: refraction and the Sun's radius),
    -6 (civil) and -12 (nautical): the first descending crossing from the search start on the dusk side, the first ascending
    crossing after dusk on the dawn side. Null when the night has no dusk (the Sun stays above -12 deg).
  - Moon rise / set: Moon centre altitude crosses -(0.5667 deg refraction + semidiameter), upper limb on the horizon.
  - Moon illumination: Meeus 48.3 illuminated fraction at local midnight (search start + 12 h), in percent.
"""
import json
import pathlib
from datetime import datetime, timedelta, timezone

import astropy.units as u
import numpy as np
from astropy.coordinates import AltAz, EarthLocation, get_body, get_sun
from astropy.time import Time
from astropy.utils import iers

iers.conf.auto_download = False
# Offline, the bundled IERS predictions age past Astropy's 30-day limit; UT1-UTC stays under a second, far inside the
# minute tolerance of the tests.
iers.conf.auto_max_age = None

SITES = [
    {"name": "prague", "lat": 50.0755, "lon": 14.4378, "elev": 250.0, "tz": "Europe/Prague"},
    {"name": "tenerife", "lat": 28.3, "lon": -16.5, "elev": 2300.0, "tz": "Atlantic/Canary"},
    {"name": "sydney", "lat": -33.87, "lon": 151.21, "elev": 20.0, "tz": "Australia/Sydney"},
]
# 2026-07-12: 28 min of astronomical dark at Prague, a narrowband-only night; 2026-07-15: 79 min, an ordinary one.
# 2026-10-28: a waning Moon (89 %) that rises in the dark, so it cuts M31 at Prague for part of the night only (#250).
DATES = ["2026-01-15", "2026-03-20", "2026-06-21", "2026-07-12", "2026-07-15", "2026-10-21", "2026-10-28", "2026-12-21"]
# Local UTC offsets (hours) on those dates, from the 2026 daylight-saving rules of each zone. Written out here
# so the golden data does not depend on a tz database; the .NET side must reproduce them from IANA ids.
UTC_OFFSETS = {
    "prague": {"2026-01-15": 1, "2026-03-20": 1, "2026-06-21": 2, "2026-07-12": 2, "2026-07-15": 2, "2026-10-21": 2, "2026-10-28": 1, "2026-12-21": 1},
    "tenerife": {"2026-01-15": 0, "2026-03-20": 0, "2026-06-21": 1, "2026-07-12": 1, "2026-07-15": 1, "2026-10-21": 1, "2026-10-28": 0, "2026-12-21": 0},
    "sydney": {"2026-01-15": 11, "2026-03-20": 11, "2026-06-21": 10, "2026-07-12": 10, "2026-07-15": 10, "2026-10-21": 11, "2026-10-28": 11, "2026-12-21": 11},
}
STEP_MIN = 1
MINIMUM_WINDOW_MIN = 60
REFRACTION_DEG = 0.5667
MOON_RADIUS_KM = 1737.4


def iso(t):
    return t.strftime("%Y-%m-%dT%H:%M:%SZ")


def crossings(times, values, level):
    """Return (descending, ascending) crossing datetimes of values through level, linearly interpolated."""
    down, up = [], []
    d = values - level
    for i in range(len(d) - 1):
        if d[i] > 0 >= d[i + 1] or d[i] >= 0 > d[i + 1]:
            kind = down
        elif d[i] < 0 <= d[i + 1] or d[i] <= 0 < d[i + 1]:
            kind = up
        else:
            continue
        frac = d[i] / (d[i] - d[i + 1])
        kind.append(times[i] + (times[i + 1] - times[i]) * frac)
    return down, up


def case(site, date_str):
    loc = EarthLocation(lat=site["lat"] * u.deg, lon=site["lon"] * u.deg, height=site["elev"] * u.m)
    y, m, d = map(int, date_str.split("-"))
    offset = timezone(timedelta(hours=UTC_OFFSETS[site["name"]][date_str]))
    start = datetime(y, m, d, 12, 0, tzinfo=offset).astimezone(timezone.utc)
    n = 24 * 60 // STEP_MIN + 1
    py_times = [start + timedelta(minutes=STEP_MIN * i) for i in range(n)]
    t = Time(py_times, scale="utc")
    frame = AltAz(obstime=t, location=loc)  # no pressure given -> no refraction

    sun = get_sun(t).transform_to(frame)
    sun_alt = sun.alt.deg
    a_down, a_up = crossings(py_times, sun_alt, -18.0)
    has_astro = bool(a_down and a_up and a_up[0] > a_down[0])
    astro_dusk = iso(a_down[0]) if has_astro else None
    astro_dawn = iso(a_up[0]) if has_astro else None

    down, up = crossings(py_times, sun_alt, -12.0)
    dusk = iso(down[0]) if down else None
    dawn = iso(up[0]) if up and down and up[0] > down[0] else None
    if dusk is None or dawn is None:
        dusk = dawn = None
    narrowband_only = dusk is not None and not (has_astro and a_up[0] - a_down[0] >= timedelta(minutes=MINIMUM_WINDOW_MIN))

    twilight = {}
    if dusk is not None:
        for key, level in (("sunset", -0.8333), ("civilDusk", -6.0), ("nauticalDusk", -12.0)):
            twilight[key + "Utc"] = iso(crossings(py_times, sun_alt, level)[0][0])
        dusk_dt = down[0]
        for key, level in (("nauticalDawn", -12.0), ("civilDawn", -6.0), ("sunrise", -0.8333)):
            later = [x for x in crossings(py_times, sun_alt, level)[1] if x > dusk_dt]
            twilight[key + "Utc"] = iso(later[0]) if later else None
    else:
        twilight = {k + "Utc": None for k in ("sunset", "civilDusk", "nauticalDusk", "nauticalDawn", "civilDawn", "sunrise")}

    moon = get_body("moon", t, loc).transform_to(frame)
    moon_dist_km = moon.distance.to(u.km).value
    semidiameter = np.degrees(np.arcsin(MOON_RADIUS_KM / moon_dist_km))
    horizon_level = -(REFRACTION_DEG + semidiameter)
    # the horizon level varies per sample (Moon distance), so compare the shifted altitude with zero
    m_alt_rel = moon.alt.deg - horizon_level
    m_down, m_up = crossings(py_times, m_alt_rel, 0.0)

    mid = start + timedelta(hours=12)
    tm = Time(mid, scale="utc")
    moon_c = get_body("moon", tm)  # geocentric, as in Meeus 48.3
    sun_c = get_sun(tm)
    elong = moon_c.separation(sun_c)
    sun_dist = sun_c.distance.to(u.km).value
    moon_d = moon_c.distance.to(u.km).value
    inc = np.arctan2(sun_dist * np.sin(elong.rad), moon_d - sun_dist * np.cos(elong.rad))
    illumination = float((1 + np.cos(inc)) / 2 * 100)

    return {
        "site": site["name"],
        "localDate": date_str,
        "searchStartUtc": iso(start),
        "minSunAltitudeDeg": round(float(sun_alt.min()), 3),
        "duskUtc": dusk,
        "dawnUtc": dawn,
        "astronomicalDuskUtc": astro_dusk,
        "astronomicalDawnUtc": astro_dawn,
        "narrowbandOnly": narrowband_only,
        **twilight,
        "moonRiseUtc": [iso(x) for x in m_up],
        "moonSetUtc": [iso(x) for x in m_down],
        "moonIlluminationPercentAtLocalMidnight": round(illumination, 2),
    }


def main():
    out = {
        "generator": "tools/golden/night_summary.py (Astropy %s)" % __import__("astropy").__version__,
        "sites": SITES,
        "cases": [case(s, d) for s in SITES for d in DATES],
    }
    path = pathlib.Path(__file__).parent / "data" / "night_summary.json"
    path.parent.mkdir(exist_ok=True)
    path.write_text(json.dumps(out, indent=2) + "\n", encoding="utf-8")
    print("wrote", path, len(out["cases"]), "cases")


if __name__ == "__main__":
    main()
