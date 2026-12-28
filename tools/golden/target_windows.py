"""Generate golden data for Usable windows of fixed targets (PICK-003, PICK-006) with Astropy.

Reads the dusk / dawn instants from data/night_summary.json (same sites and dates) and, for each target,
finds the continuous windows between dusk and dawn where the target is at or above the minimum altitude,
keeping only windows of at least 60 minutes. Dusk and dawn are nautical (Sun at -12 deg): narrowband and the
Moon use the whole of it; broadband only its astronomical part, between astronomical dusk and dawn (#243). Crossing times are linearly interpolated on a 1-minute grid.
Altitude is geometric (no refraction), ICRS coordinates.

Output: tools/golden/data/target_windows.json
"""
import json
import pathlib
from datetime import datetime, timedelta, timezone

import astropy.units as u
import numpy as np
from astropy.coordinates import AltAz, EarthLocation, HADec, SkyCoord, get_body, get_sun
from astropy.time import Time
from astropy.utils import iers

iers.conf.auto_download = False
# Offline, the bundled IERS predictions age past Astropy's 30-day limit; UT1-UTC stays under a second.
iers.conf.auto_max_age = None

MIN_ALTITUDE_DEG = 30.0
MIN_WINDOW_MINUTES = 60.0

# J2000 right ascension (hours) and declination (degrees), written out here so the engine tests share them.
TARGETS = [
    {"id": "M31", "raHours": 0.712306, "decDeg": 41.2689},
    {"id": "M42", "raHours": 5.58814, "decDeg": -5.3911},
    {"id": "M45", "raHours": 3.7914, "decDeg": 24.1167},
    {"id": "M13", "raHours": 16.6949, "decDeg": 36.4613},
    {"id": "M81", "raHours": 9.9258, "decDeg": 69.0653},
    {"id": "NGC7000", "raHours": 20.9797, "decDeg": 44.3167},
    {"id": "M8", "raHours": 18.0639, "decDeg": -24.3833},
    {"id": "NGC5139", "raHours": 13.4472, "decDeg": -47.4797},  # never rises at Prague
    {"id": "NGC188", "raHours": 0.8, "decDeg": 85.25},  # circumpolar at Prague
]


# A dated Horizon (azimuth from north through east, altitude), effective from this local date. Before it,
# the flat minimum altitude applies. The profile has a tall obstruction to the south (azimuth 165-195).
HORIZON_EFFECTIVE_FROM = "2026-02-01"
HORIZON_POINTS = [(0.0, 10.0), (90.0, 20.0), (150.0, 20.0), (165.0, 60.0), (195.0, 60.0), (210.0, 20.0), (270.0, 15.0)]
# With a Horizon the usable limit is the higher of the Horizon and this floor (#244, Thresholds.HorizonFloorDeg default).
HORIZON_FLOOR_DEG = 20.0


def horizon_limit(az_deg):
    xs = [p[0] for p in HORIZON_POINTS]
    ys = [p[1] for p in HORIZON_POINTS]
    return np.interp(az_deg, xs, ys, period=360.0)


def usable_limit(az_deg):
    """The limit a target must clear while the Horizon applies: the Horizon, raised to the floor where it dips below it."""
    return np.maximum(horizon_limit(az_deg), HORIZON_FLOOR_DEG)


def parse(text):
    return datetime.strptime(text, "%Y-%m-%dT%H:%M:%SZ").replace(tzinfo=timezone.utc)


def iso(t):
    return t.strftime("%Y-%m-%dT%H:%M:%SZ")


def windows_for(alt, grid, level):
    """Continuous spans where alt >= level, with interpolated edges. grid: list of datetimes."""
    d = alt - level
    spans = []
    start = grid[0] if d[0] >= 0 else None
    for i in range(len(d) - 1):
        if d[i] < 0 <= d[i + 1]:
            frac = -d[i] / (d[i + 1] - d[i])
            start = grid[i] + (grid[i + 1] - grid[i]) * frac
        elif d[i] >= 0 > d[i + 1]:
            frac = d[i] / (d[i] - d[i + 1])
            spans.append((start, grid[i] + (grid[i + 1] - grid[i]) * frac))
            start = None
    if start is not None:
        spans.append((start, grid[-1]))
    return spans


# Broadband targets lose the time the Moon blocks them (#250): Moon above the horizon (geometric centre altitude above 0, or
# above the Site's Horizon profile at the Moon's azimuth while a Horizon applies; the floor plays no part), at least 15 percent
# lit, and closer to the target than the Moon avoidance angle. The blocked time is taken per 1-minute sample: a run of blocked
# samples runs from the first blocked sample to the first unblocked one after it.
#
# Moon avoidance is the Lorentzian used by ACP and NINA Target Scheduler: the full distance at full Moon, half of it `width` days
# before or after. Days from full come from the geocentric Sun-Moon elongation: (180 - elongation) / 360 * synodic month. The
# angle is taken once per Night, at the middle of the dusk-to-dawn span.
MOON_MIN_ILLUMINATION_PERCENT = 15.0
MOON_AVOIDANCE_AT_FULL_DEG = 60.0
MOON_AVOIDANCE_WIDTH_DAYS = 7.0
SYNODIC_MONTH_DAYS = 29.530589


def moon_avoidance_deg(elongation_deg):
    days_from_full = (180.0 - elongation_deg) / 360.0 * SYNODIC_MONTH_DAYS
    return MOON_AVOIDANCE_AT_FULL_DEG / (1.0 + (days_from_full / MOON_AVOIDANCE_WIDTH_DAYS) ** 2)


def blocked_intervals(mask, grid):
    spans, i, n = [], 0, len(mask)
    while i < n:
        if mask[i]:
            j = i
            while j < n and mask[j]:
                j += 1
            spans.append((grid[i], grid[j] if j < n else grid[-1]))
            i = j
        else:
            i += 1
    return spans


def subtract(spans, blocked):
    result = []
    for a, b in spans:
        pieces = [(a, b)]
        for x, y in blocked:
            nxt = []
            for p, q in pieces:
                if y <= p or x >= q:
                    nxt.append((p, q))
                    continue
                if x > p:
                    nxt.append((p, x))
                if y < q:
                    nxt.append((y, q))
            pieces = nxt
        result.extend(pieces)
    return result


def keep_long(spans):
    return [(a, b) for a, b in spans if (b - a).total_seconds() / 60.0 >= MIN_WINDOW_MINUTES]


def as_json(spans):
    return [{"startUtc": iso(a), "endUtc": iso(b)} for a, b in spans]


def moon_track(times, loc, frame):
    moon_altaz = get_body("moon", times, loc).transform_to(frame)
    moon_geo = get_body("moon", times)
    sun = get_sun(times)
    elong = moon_geo.separation(sun)
    inc = np.arctan2(
        sun.distance.to(u.km).value * np.sin(elong.rad),
        moon_geo.distance.to(u.km).value - sun.distance.to(u.km).value * np.cos(elong.rad),
    )
    illumination = (1 + np.cos(inc)) / 2 * 100
    return moon_altaz, illumination


def meridian_crossing(ha_deg, alt, grid, min_altitude):
    """Time the hour angle rises through zero (upper culmination), if it is inside the Night and the body is then at or
    above the minimum altitude. Returns (time or None, altitude at the crossing or None)."""
    for i in range(len(ha_deg) - 1):
        if ha_deg[i] < 0 <= ha_deg[i + 1] and ha_deg[i + 1] - ha_deg[i] < 90.0:
            frac = -ha_deg[i] / (ha_deg[i + 1] - ha_deg[i])
            when = grid[i] + (grid[i + 1] - grid[i]) * frac
            altitude = float(alt[i] + (alt[i + 1] - alt[i]) * frac)
            return (when if altitude >= min_altitude else None), altitude
    return None, None


def main():
    root = pathlib.Path(__file__).parent / "data"
    nights = json.loads((root / "night_summary.json").read_text(encoding="utf-8"))
    sites = {s["name"]: s for s in nights["sites"]}
    cases = []
    moon_cases = []

    for night in nights["cases"]:
        if night["duskUtc"] is None:
            continue
        site = sites[night["site"]]
        loc = EarthLocation(lat=site["lat"] * u.deg, lon=site["lon"] * u.deg, height=site["elev"] * u.m)
        dusk, dawn = parse(night["duskUtc"]), parse(night["dawnUtc"])
        # Broadband may not use the twilight between nautical and astronomical dusk (and dawn), nor a night without -18.
        if night["astronomicalDuskUtc"] is None:
            twilight = [(dusk, dawn)]
        else:
            twilight = [(dusk, parse(night["astronomicalDuskUtc"])), (parse(night["astronomicalDawnUtc"]), dawn)]
        minutes = int((dawn - dusk).total_seconds() // 60)
        grid = [dusk + timedelta(minutes=m) for m in range(minutes + 1)]
        grid.append(dawn) if grid[-1] < dawn else None
        times = Time(grid, scale="utc")
        if night["astronomicalDuskUtc"] is None:
            astro = np.zeros(len(grid), dtype=bool)
        else:
            a_from, a_to = parse(night["astronomicalDuskUtc"]), parse(night["astronomicalDawnUtc"])
            astro = np.array([a_from <= g <= a_to for g in grid])
        frame = AltAz(obstime=times, location=loc)
        moon_altaz, illumination = moon_track(times, loc, frame)
        bright = illumination >= MOON_MIN_ILLUMINATION_PERCENT
        moon_up_and_bright = (moon_altaz.alt.deg > 0.0) & bright
        moon_over_horizon_and_bright = (moon_altaz.alt.deg > horizon_limit(moon_altaz.az.deg)) & bright
        middle = Time(dusk + (dawn - dusk) / 2, scale="utc")
        avoidance = float(moon_avoidance_deg(get_body("moon", middle).separation(get_sun(middle)).deg))

        # The Moon as a target: usable above the minimum altitude, never blocked by itself.
        moon_spans = keep_long(windows_for(moon_altaz.alt.deg, grid, MIN_ALTITUDE_DEG))
        hadec = HADec(obstime=times, location=loc)
        moon_ha = get_body("moon", times, loc).transform_to(hadec).ha.wrap_at(180 * u.deg).deg
        moon_cross, moon_cross_alt = meridian_crossing(moon_ha, moon_altaz.alt.deg, grid, MIN_ALTITUDE_DEG)
        moon_cases.append({
            "site": night["site"],
            "localDate": night["localDate"],
            "windows": as_json(moon_spans),
            "meridianCrossingUtc": iso(moon_cross) if moon_cross else None,
            "altitudeAtCrossingDeg": moon_cross_alt,
            # The Moon's path for charts: geometric altitude and azimuth (north through east) every hour from dusk, and the
            # horizon profile at that azimuth, where the keogram cuts its path (#192 review).
            "track": [
                {
                    "utc": iso(grid[i]),
                    "altitudeDeg": round(float(moon_altaz.alt.deg[i]), 4),
                    "azimuthDeg": round(float(moon_altaz.az.deg[i]), 4),
                    "horizonDeg": round(float(horizon_limit(moon_altaz.az.deg[i])), 4),
                }
                for i in range(0, len(grid), 60)
            ],
        })

        for target in TARGETS:
            coord = SkyCoord(ra=target["raHours"] * u.hourangle, dec=target["decDeg"] * u.deg, frame="icrs")
            altaz = coord.transform_to(frame)
            alt = altaz.alt.deg
            spans = windows_for(alt, grid, MIN_ALTITUDE_DEG)
            kept = [(a, b) for a, b in spans if (b - a).total_seconds() / 60.0 >= MIN_WINDOW_MINUTES]

            # Horizon variant: altitude minus the usable limit (Horizon or floor) at the target's azimuth, compared with zero.
            h_spans = windows_for(alt - usable_limit(altaz.az.deg), grid, 0.0)
            h_kept = [(a, b) for a, b in h_spans if (b - a).total_seconds() / 60.0 >= MIN_WINDOW_MINUTES]

            # Broadband variant: the same raw windows minus the time the Moon blocks, then the 60-minute rule.
            separation = moon_altaz.separation(altaz).deg
            close = separation < avoidance
            blocked = blocked_intervals(moon_up_and_bright & close, grid)
            b_kept = keep_long(subtract(subtract(spans, twilight), blocked))
            # Broadband with the Horizon: the Horizon windows minus twilight, minus the time the Moon blocks while it is over
            # the Horizon at its own azimuth (#250).
            h_blocked = blocked_intervals(moon_over_horizon_and_bright & close, grid)
            bh_kept = keep_long(subtract(subtract(h_spans, twilight), h_blocked))

            # Meridian crossing: hour angle rising through zero, inside the Night, with the target above the minimum.
            ha = coord.transform_to(hadec).ha.wrap_at(180 * u.deg).deg
            crossing, crossing_alt = meridian_crossing(ha, alt, grid, MIN_ALTITUDE_DEG)
            cases.append({
                "site": night["site"],
                "localDate": night["localDate"],
                "target": target["id"],
                "minAltitudeDeg": MIN_ALTITUDE_DEG,
                "windows": [{"startUtc": iso(a), "endUtc": iso(b)} for a, b in kept],
                "usableHours": round(sum((b - a).total_seconds() for a, b in kept) / 3600.0, 4),
                "horizonWindows": [{"startUtc": iso(a), "endUtc": iso(b)} for a, b in h_kept],
                "broadbandWindows": as_json(b_kept),
                "broadbandHorizonWindows": as_json(bh_kept),
                "moonAvoidanceDeg": round(avoidance, 4),
                # Minutes the Moon would block the target over a flat 0 degrees but is behind the Horizon (guards the test, #250).
                "horizonHidesMoonMinutes": int(np.sum(moon_up_and_bright & close & ~moon_over_horizon_and_bright)),
                "meridianCrossingUtc": iso(crossing) if crossing else None,
                "altitudeAtCrossingDeg": crossing_alt,
                "shortestRawWindowMinutes": round(min([(b - a).total_seconds() / 60.0 for a, b in spans], default=0), 2),
                # The least angle between the Moon (topocentric) and the target over the dark, wherever the Moon is (#109);
                # over the astronomical dark, broadband's, when the night has one (#243).
                "closestMoonDeg": round(float(separation[astro].min() if astro.any() else separation.min()), 3),
            })

    out = {
        "generator": "tools/golden/target_windows.py (Astropy %s)" % __import__("astropy").__version__,
        "targets": TARGETS,
        "horizon": {
            "effectiveFrom": HORIZON_EFFECTIVE_FROM,
            "points": [{"azimuthDeg": a, "altitudeDeg": h} for a, h in HORIZON_POINTS],
            "floorDeg": HORIZON_FLOOR_DEG,
        },
        "moonTarget": moon_cases,
        "cases": cases,
    }
    (root / "target_windows.json").write_text(json.dumps(out, indent=2) + "\n", encoding="utf-8")
    near = [c for c in cases if any(59 <= (parse(w["endUtc"]) - parse(w["startUtc"])).total_seconds() / 60 <= 61 for w in c["windows"])]
    print("wrote", len(cases), "cases; windows within a minute of the 60-minute limit:", len(near))


if __name__ == "__main__":
    main()
