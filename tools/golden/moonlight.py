"""Generate golden data for moonlight through the night on Sky and Moon (#209).

Output: tools/golden/data/moonlight.json, committed. The .NET tests read it; they never run Python.

Reference (owner, 2026-11-16): the geometry from Astropy, the brightness from DESI specsim's `krisciunas_schaefer` (BSD), an
implementation the engine's code did not come from. Model: Krisciunas and Schaefer (1991), PASP 103, 1033, V band.

Definitions (shared with the engine, Planner.Engine.Moonlight):
  - Topocentric altitudes without refraction (pressure 0) at the night_summary Sites; the Moon's phase angle is geocentric.
  - The sky point is a target (ICRS right ascension and declination) or the zenith.
  - Only instants with the Moon and the sky point above 0° are written; the Moon adds nothing while it is down.
  - moonMag is the Moon's added light as a V surface brightness in mag/arcsec² (specsim's result).

Run: python tools/golden/moonlight.py   (needs astropy, numpy and specsim)
"""
import json
import pathlib
from datetime import datetime, timedelta

import astropy.units as u
import numpy as np
import specsim
from astropy.coordinates import AltAz, EarthLocation, SkyCoord, get_body, get_sun
from astropy.time import Time
from astropy.utils import iers
from specsim.atmosphere import krisciunas_schaefer

iers.conf.auto_download = False
# The bundled IERS table predicts UT1 far enough ahead for these dates (the shift is under a second of UT1).
iers.conf.auto_max_age = None

SITES = [
    {"name": "prague", "lat": 50.0755, "lon": 14.4378, "elev": 250.0},
    {"name": "tenerife", "lat": 28.3, "lon": -16.5, "elev": 2300.0},
    {"name": "sydney", "lat": -33.87, "lon": 151.21, "elev": 20.0},
]

# Targets the catalogue tests use, and the zenith (None).
TARGETS = [
    None,
    {"id": "M31", "raHours": 0.712314, "decDeg": 41.26875},
    {"id": "M42", "raHours": 5.588139, "decDeg": -5.391111},
    {"id": "M8", "raHours": 18.060278, "decDeg": -24.386667},
]

EXTINCTION = 0.20

# Every 7 days and 5 hours through 2026, so the Moon is seen at every phase, high and low.
FIRST = datetime(2026, 1, 2, 20, 0)
COUNT = 60


def phase_angle(t):
    """The Moon's geocentric phase angle in degrees, the Sun-Moon-Earth angle."""
    moon = get_body("moon", t)
    sun = get_sun(t)
    elongation = moon.separation(sun).rad
    sun_d = sun.distance.to(u.km).value
    moon_d = moon.distance.to(u.km).value
    return np.degrees(np.arctan2(sun_d * np.sin(elongation), moon_d - sun_d * np.cos(elongation)))


def case(site, when, target):
    location = EarthLocation(lat=site["lat"] * u.deg, lon=site["lon"] * u.deg, height=site["elev"] * u.m)
    t = Time(when, scale="utc")
    frame = AltAz(obstime=t, location=location, pressure=0 * u.hPa)
    moon = get_body("moon", t, location).transform_to(frame)
    if target is None:
        sky = SkyCoord(alt=90 * u.deg, az=0 * u.deg, frame=frame)
    else:
        sky = SkyCoord(ra=target["raHours"] * 15 * u.deg, dec=target["decDeg"] * u.deg, frame="icrs").transform_to(frame)
    if moon.alt.deg <= 0 or sky.alt.deg <= 0:
        return None
    separation = moon.separation(sky).deg
    alpha = float(phase_angle(t))
    # specsim's moon_phase is the phase angle over 180 degrees (0 full, 1 new).
    mag = krisciunas_schaefer(
        (90 - sky.alt.deg) * u.deg, (90 - moon.alt.deg) * u.deg, separation * u.deg, alpha / 180.0, EXTINCTION)
    return {
        "site": site["name"],
        "utc": when.strftime("%Y-%m-%dT%H:%M:%SZ"),
        "target": None if target is None else target["id"],
        "raHours": None if target is None else target["raHours"],
        "decDeg": None if target is None else target["decDeg"],
        "moonAltitudeDeg": round(float(moon.alt.deg), 4),
        "skyAltitudeDeg": round(float(sky.alt.deg), 4),
        "separationDeg": round(float(separation), 4),
        "phaseAngleDeg": round(alpha, 4),
        "moonMag": round(float(getattr(mag, "value", mag)), 4),   # mag/arcsec²
    }


def main():
    instants = [FIRST + timedelta(days=7 * i, hours=(5 * i) % 10) for i in range(COUNT)]
    cases = [c for s in SITES for w in instants for tgt in TARGETS if (c := case(s, w, tgt)) is not None]
    out = {
        "generator": "tools/golden/moonlight.py (Astropy %s, specsim %s)" % (__import__("astropy").__version__, specsim.__version__),
        "extinction": EXTINCTION,
        "sites": SITES,
        "cases": cases,
    }
    path = pathlib.Path(__file__).parent / "data" / "moonlight.json"
    path.write_text(json.dumps(out, indent=2) + "\n", encoding="utf-8")
    print("wrote", path, len(cases), "cases")


if __name__ == "__main__":
    main()
