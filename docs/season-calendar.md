# Season: best nights as a calendar file (#143)

Decisions made on 2026-10-30 when the `.ics` export was built.

## What goes in the file
- The 14 nights with the most usable hours for the selected project or favourite, from the chosen night to the end of its calendar year (the Season panel covers one calendar year). Ties go to the earlier night. Nights with no usable time are left out, so late in the year the file can hold fewer than 14 nights, or none (the button is then disabled and the note says so).
- One event per usable window. Most nights have one window; a night split by the Moon or the horizon gets one event per stretch.
- The windows are the Season's own: the same rules as the night's plan (minimum altitude or the dated horizon, astronomical darkness, the Moon rule for broadband, the Project's mode, the minimum window), except that the Season keeps narrowband to the astronomical darkness too, where the night's plan gives it the nautical dark (#243), sampled every five minutes. No weather.
- Each event says it is by geometry and Moon only, with no weather, and gives the local times, the Site's time zone, the night's date and the Site.

## Format
- RFC 5545: CRLF lines folded at 75 octets, TEXT values escaped, `VERSION`, `PRODID`, and `UID` plus `DTSTAMP` on every event. Events are `TRANSP:TRANSPARENT` so they do not mark the owner busy.
- Times are written in UTC (`DTSTART:20261024T220000Z`), rounded to the minute. A calendar app shows them in its own zone, so no `VTIMEZONE` block is needed and Prague's clock changes cannot be got wrong in the file. The summary and description give the local clock from the Site's time zone, checked by tests across the October change.
- The `UID` is built from the night, the window number, the target and the Site, so importing the file again updates the events instead of adding copies.
- Generated in `Planner.Core` (`SeasonCalendar`), outside the views, next to the NINA export flow. No new project or package.

## Where it is saved
Like the NINA export (#126): `<data>\exports\<first night>-<target>-best-nights.ics`, with the full path shown before writing, an "Open folder" action, and the button and note saying when the file will be replaced.

## Where the action is
In the Season panel of the Pick detail, which shows for projects and favourites. The project rows above the Projects list do not get their own button.
