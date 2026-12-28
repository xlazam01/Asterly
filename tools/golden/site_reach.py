"""Generate golden data for the Site page's declination reach with Astropy.

Output: tools/golden/data/site_reach.json, committed. The .NET tests read it; they never run Python.

Definitions (shared with the engine, Planner.Engine.SiteSky.Reach):
  - For a declination, the hour angle runs once round the sky; altitude and azimuth (north through east) come from Astropy's
    HADec -> AltAz transform at the Site, with no atmosphere (geometric, no refraction).
  - The limit is the dated Horizon of target_windows.py (interpolated, wrapping at 360) raised to the 20 degree floor where it
    dips below it (#244), or a flat 30 degrees.
  - The reach is the longest continuous stretch with altitude at or above the limit, crossings interpolated, in hours of clock
    time (sidereal hours times 0.99726957). A declination that never goes under the limit reaches the whole turn.
"""
import json
import pathlib

import astropy.units as u
import numpy as np
from astropy.coordinates import AltAz, EarthLocation, HADec
from astropy.time import Time
from astropy.utils import iers

iers.conf.auto_download = False

SITE = {"latitudeDeg": 50.0755, "longitudeDeg": 14.4378, "elevationM": 250.0}  # Prague, as in night_summary.py
HORIZON_POINTS = [(0.0, 10.0), (90.0, 20.0), (150.0, 20.0), (165.0, 60.0), (195.0, 60.0), (210.0, 20.0), (270.0, 15.0)]
FLOOR_DEG = 20.0
FLAT_DEG = 30.0
DECLINATIONS = [-40.0, -30.0, -20.0, -10.0, 0.0, 10.0, 25.0, 40.0, 55.0, 70.0, 85.0]
SIDEREAL_TO_CLOCK = 0.99726957
SAMPLES = 8640  # every 10 sidereal seconds


def horizon_limit(az_deg):
    xs = [p[0] for p in HORIZON_POINTS]
    ys = [p[1] for p in HORIZON_POINTS]
    return np.interp(az_deg, xs, ys, period=360.0)


def usable_limit(az_deg):
    return np.maximum(horizon_limit(az_deg), FLOOR_DEG)


def longest_run_hours(d):
    """d: altitude minus limit on a circular grid of SAMPLES over 24 sidereal hours. Interpolated longest run with d >= 0."""
    if np.all(d >= 0):
        return 24.0 * SIDEREAL_TO_CLOCK
    step = 24.0 / SAMPLES
    start = int(np.argmin(d >= 0))  # a sample under the limit
    d = np.roll(d, -start)
    d = np.append(d, d[0])
    longest, run_start = 0.0, None
    for i in range(len(d) - 1):
        if d[i] < 0 <= d[i + 1]:
            run_start = (i + (-d[i]) / (d[i + 1] - d[i])) * step
        elif d[i] >= 0 > d[i + 1] and run_start is not None:
            end = (i + d[i] / (d[i] - d[i + 1])) * step
            longest = max(longest, end - run_start)
            run_start = None
    return longest * SIDEREAL_TO_CLOCK


def main():
    location = EarthLocation(lat=SITE["latitudeDeg"] * u.deg, lon=SITE["longitudeDeg"] * u.deg, height=SITE["elevationM"] * u.m)
    time = Time("2026-03-01T00:00:00", scale="utc")
    hour_angles = np.arange(SAMPLES) * 24.0 / SAMPLES - 12.0
    cases = []
    for dec in DECLINATIONS:
        hadec = HADec(ha=hour_angles * u.hourangle, dec=np.full(SAMPLES, dec) * u.deg, location=location, obstime=time)
        altaz = hadec.transform_to(AltAz(location=location, obstime=time, pressure=0 * u.hPa))
        alt = altaz.alt.deg
        az = altaz.az.deg
        cases.append({
            "declinationDeg": dec,
            "horizonHours": round(longest_run_hours(alt - usable_limit(az)), 4),
            "flatHours": round(longest_run_hours(alt - FLAT_DEG), 4),
        })

    out = {
        "site": SITE,
        "horizon": {"effectiveFrom": "2026-02-01", "points": [{"azimuthDeg": a, "altitudeDeg": h} for a, h in HORIZON_POINTS],
                    "floorDeg": FLOOR_DEG},
        "flatDeg": FLAT_DEG,
        "cases": cases,
    }
    path = pathlib.Path(__file__).parent / "data" / "site_reach.json"
    path.write_text(json.dumps(out, indent=2) + "\n", encoding="utf-8")
    print(f"wrote {path}")


if __name__ == "__main__":
    main()
