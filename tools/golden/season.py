"""Generate golden data for Season (#111): usable hours and Moon-free dark hours for every night of a year, with Astropy.

Each Night is searched from a fixed UTC instant (11:00 UTC on its date) for 24 h, so the data does not depend on a tz database;
the .NET test builds its Nights from the same instants. Per night:
  - dusk / dawn: the Sun centre through -18 deg (geometric), 1-minute grid, interpolated (as night_summary.py);
  - usable hours per target: at or above 30 deg between dusk and dawn, broadband targets minus the time the Moon blocks them (the Moon avoidance
    angle of the night, #250, taken at the middle of the dusk-to-dawn span),
    windows of at least 60 minutes (as target_windows.py);
  - Moon-free dark hours: the minutes of the dark when the Moon is below the horizon (geometric centre) or less than 15 % lit.

The engine samples Season every 5 minutes, so a night whose usable pieces come within 10 minutes of the 60-minute rule is marked
nearLimit for that target: there the two sides may keep or drop a piece differently, and the test skips it.

Output: tools/golden/data/season.json
"""
import json
import pathlib
from datetime import datetime, timedelta, timezone

import astropy.units as u
import numpy as np
from astropy.coordinates import AltAz, EarthLocation, SkyCoord, get_body, get_sun
from astropy.time import Time
from astropy.utils import iers

from target_windows import blocked_intervals, keep_long, moon_avoidance_deg, moon_track, subtract, windows_for

iers.conf.auto_download = False

SITES = [
    {"name": "prague", "lat": 50.0755, "lon": 14.4378, "elev": 250.0},
    {"name": "tenerife", "lat": 28.3, "lon": -16.5, "elev": 2300.0},
]
TARGETS = [
    {"id": "M31", "raHours": 0.712306, "decDeg": 41.2689, "mode": "broadband"},
    {"id": "M42", "raHours": 5.58814, "decDeg": -5.3911, "mode": "broadband"},
    {"id": "M13", "raHours": 16.6949, "decDeg": 36.4613, "mode": "broadband"},
    {"id": "NGC7000", "raHours": 20.9797, "decDeg": 44.3167, "mode": "narrowband"},
]
FIRST_NIGHT = "2026-01-01"
NIGHTS = 365
SEARCH_START_HOUR_UTC = 11
MIN_ALTITUDE_DEG = 30.0
MOON_MIN_ILLUMINATION_PERCENT = 15.0
NEAR_LIMIT_MINUTES = (50.0, 70.0)


def iso(t):
    return t.strftime("%Y-%m-%dT%H:%M:%SZ")


def crossing(times, values, level, rising):
    d = values - level
    for i in range(len(d) - 1):
        if (not rising and d[i] > 0 >= d[i + 1]) or (rising and d[i] < 0 <= d[i + 1]):
            frac = d[i] / (d[i] - d[i + 1])
            return times[i] + (times[i + 1] - times[i]) * frac
    return None


def night(site, loc, start):
    day = [start + timedelta(minutes=m) for m in range(24 * 60 + 1)]
    t = Time(day, scale="utc")
    sun = get_sun(t).transform_to(AltAz(obstime=t, location=loc)).alt.deg
    dusk = crossing(day, sun, -18.0, rising=False)
    if dusk is None:
        return None
    later = [x for x in day if x > dusk]
    dawn = crossing(later, sun[len(day) - len(later):], -18.0, rising=True)
    if dawn is None:
        return None

    grid = [dusk + timedelta(minutes=m) for m in range(int((dawn - dusk).total_seconds() // 60) + 1)]
    if grid[-1] < dawn:
        grid.append(dawn)
    times = Time(grid, scale="utc")
    frame = AltAz(obstime=times, location=loc)
    moon_altaz, illumination = moon_track(times, loc, frame)
    moon_up_and_bright = (moon_altaz.alt.deg > 0.0) & (illumination >= MOON_MIN_ILLUMINATION_PERCENT)
    free = ~moon_up_and_bright
    middle = Time(dusk + (dawn - dusk) / 2, scale="utc")
    avoidance = float(moon_avoidance_deg(get_body("moon", middle).separation(get_sun(middle)).deg))
    # Each interval between samples counts when its first sample is Moon-free, as the engine does.
    moon_free_hours = sum((grid[i + 1] - grid[i]).total_seconds() for i in range(len(grid) - 1) if free[i]) / 3600.0

    usable, near = {}, {}
    for target in TARGETS:
        coord = SkyCoord(ra=target["raHours"] * u.hourangle, dec=target["decDeg"] * u.deg, frame="icrs")
        altaz = coord.transform_to(frame)
        spans = windows_for(altaz.alt.deg, grid, MIN_ALTITUDE_DEG)
        if target["mode"] == "broadband":
            separation = moon_altaz.separation(altaz).deg
            spans = subtract(spans, blocked_intervals(moon_up_and_bright & (separation < avoidance), grid))
        kept = keep_long(spans)
        usable[target["id"]] = round(sum((b - a).total_seconds() for a, b in kept) / 3600.0, 4)
        near[target["id"]] = any(NEAR_LIMIT_MINUTES[0] <= (b - a).total_seconds() / 60.0 <= NEAR_LIMIT_MINUTES[1] for a, b in spans)

    return {
        "duskUtc": iso(dusk),
        "dawnUtc": iso(dawn),
        "moonFreeHours": round(moon_free_hours, 4),
        "usableHours": usable,
        "nearLimit": near,
    }


def main():
    first = datetime.strptime(FIRST_NIGHT, "%Y-%m-%d").replace(tzinfo=timezone.utc)
    cases = []
    for site in SITES:
        loc = EarthLocation(lat=site["lat"] * u.deg, lon=site["lon"] * u.deg, height=site["elev"] * u.m)
        for n in range(NIGHTS):
            date = first + timedelta(days=n)
            start = date.replace(hour=SEARCH_START_HOUR_UTC)
            case = night(site, loc, start)
            cases.append({"site": site["name"], "localDate": date.strftime("%Y-%m-%d"), "searchStartUtc": iso(start), **(case or {"duskUtc": None})})
        print(site["name"], "done")

    out = {
        "generator": "tools/golden/season.py (Astropy %s)" % __import__("astropy").__version__,
        "sites": SITES,
        "targets": TARGETS,
        "cases": cases,
    }
    path = pathlib.Path(__file__).parent / "data" / "season.json"
    path.write_text(json.dumps(out, indent=1) + "\n", encoding="utf-8")
    skipped = sum(v for c in cases if c.get("nearLimit") for v in c["nearLimit"].values())
    print("wrote", path, len(cases), "nights;", skipped, "target nights near the 60-minute rule")


if __name__ == "__main__":
    main()
