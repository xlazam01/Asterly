# Two-level rail: Today and Pick get sub-pages

The rail gets a second level under Today and Pick. Today is a home page with detail pages under it, and Pick splits into two ways of getting to a capture: start from the night (Targets) or start from the goal (Projects). Preflight and Export stay as they are, and Frame stays a tab of the Pick detail. Both Pick paths end in the same place, a target and a night, so nothing after Pick changes.

## The rail (approved by the owner on 2026-10-23)

- **Today** (home): the verdict, the favourability signals, best for tonight and a compact week strip.
  - **Weather**: cloud, wind, gusts, dew and humidity hour by hour, seeing, the forecast sources and their age. The home page keeps the keogram only, so cloud is not shown twice (#105). Since #112 (owner's choice of three proposals, 2026-10-23) the page is the night told in chapters (stretches of one cloud level, each with what it means at the telescope), a night meteogram from sunset to sunrise (cloud layers, total cloud against the clear limit, rain, air and dew point, wind arrows, seeing, the Moon's altitude; hovering an hour reads out all of it), and how far each factor's worst dark hour is from the verdict's limit. This page may say more in words than the others.
  - **Sky and Moon**: twilight phases, the dark window, Moon phase, when the Moon is up and how close it comes to the selected target over the dark (checked against Astropy), sky darkness for the night.
  - **Week**: the night-by-night strip as a full page. Removed on 2026-10-24 (#130): it repeated the week strip on Today, which is the home of the week.
  - **Site**: the horizon mask, coordinates, elevation, time zone and the sky darkness in use. The sky darkness editor stays in Settings, Sites, where #107 put it; Site links to it, so there is one editor (owner's decision, 2026-10-23).
- **Pick**
  - **Targets**: night first. The catalogue ranked by Score for the chosen night, as before. Favourites stay here (the star) and are not listed on Projects.
  - **Projects**: goal first. The projects with their progress per filter, the hours still needed and the next good nights. This replaces the Targets/Projects switch in the sidebar (#68).
- **Preflight**
- **Export**

Ctrl+1 to Ctrl+9 follow the rail's lines in order (Pick is a label, not a line). The right panel (favourability, the night's tiles, outputs) shows on the Today home page. Amended 2026-11-01 (owner): Site has a right panel of its own, the site right now: the pier power and the site camera (live), Open sky, Sky darkness, tonight (Moon-free dark and the current target's hours clear of the limit) and the Site's facts with its map. Weather and Sky and Moon keep the whole width.

## Season is a panel, not a page

Season (usable hours across the year, Moon-free stretches, one row per location) is computed only for projects and favourites, because the whole catalogue is too costly to compute for every night of a year. It is therefore a panel and not a rail entry:

- On Projects, on each project card: that project's year, in card order (#259, 2026-11-02; until then one row per project above the list).
- In a project's detail: that project's year.
- In a favourite target's detail on Targets: that target's year.

The chosen night is drawn as a marker on the year, so the night picker keeps its meaning. The panel is collapsed in Basic and open in Pro. Pro still changes no recommendation (#108). Night mode draws the year as brightness steps of red (ADR 0005), and the yearly figures are checked against Astropy golden data like every other altitude calculation.

Decided with the owner on 2026-10-23 (#111):

- The year is the calendar year of the chosen night, every night of it, with the sky sampled every five minutes (a year for all projects and favourites takes well under a second). The golden data (tools/golden/season.py) is sampled every minute; nights whose usable pieces come within ten minutes of the 60-minute rule are left out of the per-night comparison.
- One row per target for the location chosen in the sidebar only; projects carry no location, and every filed site would multiply the rows. Choosing another location redraws the panel.
- The hours are by the astronomy alone (no forecast reaches that far), with the night's rules: the minimum altitude or the Horizon in effect, the Moon for broadband, the project's mode and the minimum window. Each night's bar is as high as its usable hours, up to the hours the score saturates at, in the colour of the same availability score as tonight's Target signal. A second bar shows the share of each night's dark that the Moon cannot spoil (below the horizon or under the blocking illumination).
- The panel opens with Pro and closes with Basic; the owner can open or close it either way.

## Alternatives

Tab strips on each page with the rail unchanged were cheaper, but Pick would carry two rows of tabs (sub-page and detail) and the sidebar switch would stay. Making Projects a top-level hub and grouping Preflight and Export as a Session was clearer but reworked the stage rail more than the problem needs.
