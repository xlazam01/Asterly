"""Generate golden data for the Moon's body-fixed frame on Sky and Moon (#207, #208) from JPL Horizons.

Output: tools/golden/data/moon_frame.json, committed. The .NET tests read it; they never run Python and never call the network.
This is the only golden script that needs the network (owner, 2026-11-16): Astropy has no lunar rotation model, so the reference is
JPL Horizons (DE441, Moon mean-Earth frame MOON_ME, east longitude positive), asked once per Site through its public API.

Definitions (shared with the engine, Planner.Engine.MoonFrame):
  - Topocentric: seen from the Site (Horizons CENTER coord@399, geodetic longitude, latitude, height in km).
  - Libration is the sub-observer point, Horizons quantity 14 (ObsSub-LON, ObsSub-LAT): the selenographic longitude and latitude of
    the centre of the disc as seen from the Site, longitude in -180 to 180.
  - The sub-solar point is quantity 15 (SunSub-LON, SunSub-LAT). The Sun's selenographic colongitude is 90 minus the sub-solar
    longitude, in 0 to 360 (#208).
  - The lit fraction is quantity 10 (Illu%), seen from the Site.

Run: python tools/golden/moon_frame.py   (needs only the Python standard library and the network)
"""
import json
import pathlib
import urllib.parse
import urllib.request
from datetime import datetime, timedelta, timezone

API = "https://ssd.jpl.nasa.gov/api/horizons.api"

# The night_summary Sites (public places, not the owner's).
SITES = [
    {"name": "prague", "lat": 50.0755, "lon": 14.4378, "elev": 250.0},
    {"name": "tenerife", "lat": 28.3, "lon": -16.5, "elev": 2300.0},
    {"name": "sydney", "lat": -33.87, "lon": 151.21, "elev": 20.0},
]

# Instants spread over 2026 and early 2027: every 9 days, the hour moving by 7 each time, so the Moon is seen high, low and under
# the horizon (the diurnal libration is largest near the horizon) at every phase and both extremes of the monthly libration.
FIRST = datetime(2026, 1, 3, 0, 0)
COUNT = 48


def instants():
    return [FIRST + timedelta(days=9 * i, hours=(7 * i) % 24) for i in range(COUNT)]


def ask(site, times):
    params = {
        "format": "json",
        "COMMAND": "'301'",
        "EPHEM_TYPE": "'OBSERVER'",
        "CENTER": "'coord@399'",
        "COORD_TYPE": "'GEODETIC'",
        "SITE_COORD": "'%.4f,%.4f,%.4f'" % (site["lon"], site["lat"], site["elev"] / 1000.0),
        "TLIST": "'" + "','".join(t.strftime("%Y-%m-%d %H:%M") for t in times) + "'",
        "TIME_TYPE": "'UT'",
        "QUANTITIES": "'4,10,14,15'",
        "ANG_FORMAT": "'DEG'",
        "CSV_FORMAT": "'YES'",
        "EXTRA_PREC": "'YES'",
        "OBJ_DATA": "'NO'",
    }
    url = API + "?" + urllib.parse.urlencode(params)
    with urllib.request.urlopen(url, timeout=60) as response:
        body = json.load(response)
    text = body["result"]
    if "$$SOE" not in text:
        raise RuntimeError(text)
    header = text.split("$$SOE")[0]
    if "MOON_ME" not in header or "East-longitude positive" not in header:
        raise RuntimeError("unexpected Moon frame in the Horizons header")
    source = header.split("Target body name:")[1].split("{source:")[1].split("}")[0].strip()
    rows = text.split("$$SOE")[1].split("$$EOE")[0].strip().splitlines()
    out = []
    for t, row in zip(times, rows):
        cells = [c.strip() for c in row.split(",")]
        # Date, solar presence, lunar presence, azimuth, elevation, illumination, ObsSub lon, lat, SunSub lon, lat.
        azimuth, elevation, lit, obs_lon, obs_lat, sun_lon, sun_lat = (float(c) for c in cells[3:10])
        lon = (obs_lon + 180.0) % 360.0 - 180.0
        out.append({
            "site": site["name"],
            "utc": t.strftime("%Y-%m-%dT%H:%M:%SZ"),
            "moonAltitudeDeg": round(elevation, 4),
            "litPercent": round(lit, 4),
            "librationLonDeg": round(lon, 5),
            "librationLatDeg": round(obs_lat, 5),
            "subSolarLonDeg": round((sun_lon + 180.0) % 360.0 - 180.0, 5),
            "subSolarLatDeg": round(sun_lat, 5),
            "colongitudeDeg": round((90.0 - sun_lon) % 360.0, 5),
        })
    return source, out


def main():
    cases = []
    sources = set()
    for site in SITES:
        source, rows = ask(site, instants())
        sources.add(source)
        cases.extend(rows)
    out = {
        "generator": "tools/golden/moon_frame.py (JPL Horizons API, %s, MOON_ME, generated %s)"
        % ("/".join(sorted(sources)), datetime.now(timezone.utc).strftime("%Y-%m-%d")),
        "sites": SITES,
        "cases": cases,
    }
    path = pathlib.Path(__file__).parent / "data" / "moon_frame.json"
    path.write_text(json.dumps(out, indent=2) + "\n", encoding="utf-8")
    print("wrote", path, len(cases), "cases")


if __name__ == "__main__":
    main()
