# Satellite loop and the forecast check (#457)

Decided by the owner on 2026-11-28: build the loop and the forecast check. Research and the source comparison are in issue #457 (sat24, ČHMÚ, RainViewer and NASA GIBS were set aside there).

## Source
EUMETSAT's EUMETView WMS (`https://view.eumetsat.int/geoserver`). The EUMETSAT Data Policy (read 2026-11-23 and 2026-11-28) puts WMS visualisations and RGBs ("Advanced Image Products") and Derived Products such as the cloud mask in the Core class: CC BY 4.0, free for any use, with attribution. The licensed class (fees for use under one hour old) covers Level 1 numerical data only, which Asterly never asks for. The credit "Contains modified EUMETSAT Meteosat data <year>" is on the picture and on About. No fair-use limit is stated, so Asterly asks little: see SAT-001.

| Use | Layer | Step |
|---|---|---|
| The loop shown first | `mtg_fd:rgb_geocolour` (MTG GeoColour: true colour by day, infrared cloud over city lights by night) | 10 min |
| The second loop, for winter inversions | `mtg_fd:rgb_fog` (MTG fog / low cloud RGB) | 10 min |
| The forecast check | `msg_fes:clm` (MSG cloud mask: white cloud, green clear land, blue clear sea) | 15 min |
| Over the loop | `backgrounds:ne_boundary_lines_land`, `backgrounds:ne_10m_coastline` | fetched once per box |

The newest frame of a layer is about 20 to 30 minutes old when EUMETView offers it.

## Requirements
- **SAT-001** Pictures come from EUMETView only. Each is one GetMap in EPSG:3857 for a box round the Site: the loop's box is ±3.2° latitude and ±5.5° longitude (about 700 × 800 km, 640 × 520 px), and the check's spot is ±0.18° and ±0.28° (about 40 km, 24 × 24 px). The newest time is read from the layer's own capabilities (a few kilobytes), and the loop is every step back from it for three hours (the check: one hour). Requests go one at a time with the identifying User-Agent, newest frame first, and stop at the first failure. A frame is named by its layer, box and time and is never asked again once kept. Pictures live in `%LOCALAPPDATA%\Asterly\sat-frames`, never the data folder, and frames older than 24 h are removed (the borders stay).
- **SAT-002** Today has a Satellite card (`today.satellite`) in its right panel, first, above The night (the favourability with its Sky now chip is in the top bar since 2026-11-29) (owner, 2026-11-29: it tells what the sky is doing now, so it sits with tonight's answer; it was on Weather first, which is the outlook, then briefly in Today's main area under the dial): GeoColour or Low cloud and fog, Play / Pause (the choices wrap in the narrow panel), a slider over the frames on a row of its own, and the frame's local time with its age ("15:30 · 30 min ago"). The loop plays one frame every half second and holds the newest. The picture keeps its proportions, with the borders over it, a ring on the Site, and the credit bottom right. The loop is fetched only while Today is shown and the MET Norway forecast is on (Settings, Basic), and another loop only when it is chosen. The satellite is weather data, so it follows the forecast's switch, not Sky pictures (owner, 2026-11-28: Sky pictures stays about survey cutouts, which the owner keeps Offline). A refresh every five minutes looks for a newer frame while the page is shown. With the forecast off, it shows the frames already kept, or says none is kept. In night mode the picture is its brightness in red, dimmed, as the Site map.
- **SAT-003** The cloud mask is read round the Site: the share of cloudy pixels in the circle that fits the spot (radius about 20 km). Near-white is cloud, a strong green or blue is clear, and dark pixels (no data) are left out.
- **SAT-004** The forecast check compares the newest cloud mask frame with MET Norway's cloud for the same hour. MET Norway's answer starts at the hour it was asked in and the satellite is 20 to 30 min behind, so a frame less than an hour before the first forecast hour is compared with that hour, and the text names it ("Forecast 10 % for 22:00"). The satellite says clear at a cloud share of 30 % or less, as the forecast's clear limit does for its cloud cover. The check says whether the two agree, and gives the trend over the last hour: "clouding over" or "clearing" for a change of a quarter of the spot or more, else "steady". It is shown under the loop on Today. **Display only**, as the other models (#237): it never changes the verdict, the Score, a level or a recommendation.
- **SAT-005** Today's favourability (since 2026-11-29 chips in the top bar, right after the title) gets a "Sky now" signal, scored 0 to 10 by the clear share of the spot, with the satellite's cloud, its age, the trend, and "forecast said clear" or "forecast said cloud" when they disagree. It is shown only while the newest frame is at most 90 minutes old and the plan is the night under way or the next one. The cloud mask is fetched while Today is shown and the MET Norway forecast is on; Weather asks nothing.

## Not built
- No mark on the keogram: the keogram shows the night ahead, and the satellite tells only the last hour.
- No motion arrow (cloud drift from the last frames). It could come later.
- No other area than the box round the Site: the box follows the Site chosen in the sidebar.
