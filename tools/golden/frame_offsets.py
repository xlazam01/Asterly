"""Generate golden data for a frame centre placed by hand (FRAME-007, issue #58) with Astropy.

A placed frame's centre is an offset from the target, east and north in arcminutes, on the plane tangent to the sky at
the target (the gnomonic projection, as the mosaic panels use). Astropy's WCS with a TAN projection turns that plane
point back into J2000 right ascension and declination. The intermediate x axis of RA---TAN grows to the east.

Output: tools/golden/data/frame_offsets.json
"""
import json
import pathlib

from astropy.wcs import WCS

# J2000 right ascension (hours) and declination (degrees) of the targets, offsets east and north in arcminutes.
CASES = [
    {"id": "M31", "raHours": 0.712306, "decDeg": 41.2689, "eastArcmin": 30.0, "northArcmin": 0.0},
    {"id": "M31", "raHours": 0.712306, "decDeg": 41.2689, "eastArcmin": -12.5, "northArcmin": 20.0},
    {"id": "M42", "raHours": 5.58814, "decDeg": -5.3911, "eastArcmin": 0.0, "northArcmin": -45.0},
    {"id": "Polaris", "raHours": 2.530301, "decDeg": 89.2641, "eastArcmin": 20.0, "northArcmin": 10.0},
    {"id": "RA0", "raHours": 0.01, "decDeg": 10.0, "eastArcmin": -60.0, "northArcmin": 5.0},
]


def centre(case):
    wcs = WCS(naxis=2)
    wcs.wcs.ctype = ["RA---TAN", "DEC--TAN"]
    wcs.wcs.crval = [case["raHours"] * 15.0, case["decDeg"]]
    # FITS pixels count from 1: the reference pixel 1 is pixel 0 when converting with origin 0 below.
    wcs.wcs.crpix = [1.0, 1.0]
    # One pixel is one arcminute; RA grows to the east, so a negative step puts east at negative pixel x.
    wcs.wcs.cdelt = [-1.0 / 60.0, 1.0 / 60.0]
    ra, dec = wcs.wcs_pix2world([[-case["eastArcmin"], case["northArcmin"]]], 0)[0]
    return {**case, "centreRaHours": float(ra % 360.0) / 15.0, "centreDecDeg": float(dec)}


def main():
    out = pathlib.Path(__file__).parent / "data" / "frame_offsets.json"
    out.write_text(json.dumps([centre(c) for c in CASES], indent=2) + "\n", encoding="utf-8")
    print(f"wrote {out}")


if __name__ == "__main__":
    main()
