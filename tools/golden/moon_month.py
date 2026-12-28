"""Generate golden data for the Moon's month on Sky and Moon (#205, #206) with Astropy.

Output: tools/golden/data/moon_month.json, committed. The .NET tests read it; they never run Python.

Definitions (shared with the engine, Planner.Engine.MoonMonth):
  - All values are geocentric: the phases and the apsides are the same from every Site.
  - A phase is when the Moon's apparent geocentric ecliptic longitude (true equinox of date) is 0, 90, 180 or 270 degrees ahead of
    the Sun's: new, first quarter, full, last quarter.
  - The Moon's age is the time since the last new Moon.
  - Distance is from the Earth's centre to the Moon's centre, in km; the apparent diameter is 2 asin(1737.4 km / distance).
  - Perigee and apogee are the least and the greatest distance of the Moon's orbit.
"""
import json
import pathlib
from datetime import datetime, timedelta, timezone

import astropy.units as u
import numpy as np
from astropy.coordinates import GeocentricTrueEcliptic, get_body, get_sun
from astropy.time import Time
from astropy.utils import iers

iers.conf.auto_download = False

# Local midnights of the night_summary dates in Prague (UTC), and a few more spread over the lunar month.
INSTANTS = [
    "2026-01-14T23:00:00Z", "2026-03-19T23:00:00Z", "2026-06-20T22:00:00Z", "2026-10-20T22:00:00Z", "2026-12-20T23:00:00Z",
    "2026-10-31T23:00:00Z", "2026-11-05T23:00:00Z", "2026-11-12T23:00:00Z", "2027-02-01T00:00:00Z",
]
MOON_RADIUS_KM = 1737.4
STEP_MIN = 10


def iso(t):
    return t.strftime("%Y-%m-%dT%H:%M:%SZ")


def parse(s):
    return datetime.strptime(s, "%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=timezone.utc)


def elongation(times):
    """The Moon's apparent ecliptic longitude minus the Sun's, 0 to 360 degrees."""
    t = Time(times, scale="utc")
    frame = GeocentricTrueEcliptic(equinox=t, obstime=t)
    moon = get_body("moon", t).transform_to(frame).lon.deg
    sun = get_sun(t).transform_to(frame).lon.deg
    return np.mod(moon - sun, 360.0)


def distance_km(times):
    return get_body("moon", Time(times, scale="utc")).distance.to(u.km).value


def refine(f, a, b, level):
    """Bisect f(t) - level between datetimes a and b (f increasing through level) to one second."""
    for _ in range(40):
        m = a + (b - a) / 2
        if (f([m])[0] - level + 540.0) % 360.0 - 180.0 < 0:
            a = m
        else:
            b = m
        if (b - a).total_seconds() < 1:
            break
    return a + (b - a) / 2


def phases(start, days=40):
    """Every phase from start for the given days, as (quarter 0 to 3, datetime)."""
    times = [start + timedelta(minutes=STEP_MIN * i) for i in range(days * 24 * 60 // STEP_MIN + 1)]
    e = elongation(times)
    found = []
    for q in range(4):
        level = 90.0 * q
        d = (e - level + 540.0) % 360.0 - 180.0
        for i in range(len(d) - 1):
            if d[i] < 0 <= d[i + 1] and d[i + 1] - d[i] < 90:
                found.append((q, refine(elongation, times[i], times[i + 1], level)))
    return sorted(found, key=lambda x: x[1])


def apsides(start, days=32):
    """The extremes of the distance from start, as (perigee?, datetime, km), refined by a parabola through three samples a minute apart."""
    times = [start + timedelta(minutes=STEP_MIN * i) for i in range(days * 24 * 60 // STEP_MIN + 1)]
    d = distance_km(times)
    found = []
    for i in range(1, len(d) - 1):
        perigee = d[i] < d[i - 1] and d[i] <= d[i + 1]
        apogee = d[i] > d[i - 1] and d[i] >= d[i + 1]
        if not (perigee or apogee):
            continue
        fine = [times[i] + timedelta(minutes=k) for k in range(-STEP_MIN, STEP_MIN + 1)]
        fd = distance_km(fine)
        j = int(np.argmin(fd) if perigee else np.argmax(fd))
        j = min(max(j, 1), len(fd) - 2)
        a, b, c = fd[j - 1], fd[j], fd[j + 1]
        shift = 0.5 * (a - c) / (a - 2 * b + c)
        found.append((perigee, fine[j] + timedelta(minutes=shift), float(b - 0.25 * (a - c) * shift)))
    return found


def case(instant):
    t = parse(instant)
    before = [p for p in phases(t - timedelta(days=31), 31) if p[0] == 0 and p[1] <= t]
    last_new = before[-1][1]
    upcoming = [p for p in phases(t, 32) if p[1] > t][:4]
    dist = float(distance_km([t])[0])
    apsis = apsides(t)
    perigee = next(a for a in apsis if a[0])
    apogee = next(a for a in apsis if not a[0])
    return {
        "utc": instant,
        "lastNewUtc": iso(last_new),
        "ageDays": round((t - last_new).total_seconds() / 86400.0, 4),
        "nextPhases": [{"quarter": q, "utc": iso(when)} for q, when in upcoming],
        "distanceKm": round(dist, 1),
        "diameterDeg": round(float(np.degrees(2 * np.arcsin(MOON_RADIUS_KM / dist))), 5),
        "nextPerigee": {"utc": iso(perigee[1]), "distanceKm": round(perigee[2], 1)},
        "nextApogee": {"utc": iso(apogee[1]), "distanceKm": round(apogee[2], 1)},
    }


def main():
    out = {
        "generator": "tools/golden/moon_month.py (Astropy %s)" % __import__("astropy").__version__,
        "cases": [case(i) for i in INSTANTS],
    }
    path = pathlib.Path(__file__).parent / "data" / "moon_month.json"
    path.write_text(json.dumps(out, indent=2) + "\n", encoding="utf-8")
    print("wrote", path)


if __name__ == "__main__":
    main()
