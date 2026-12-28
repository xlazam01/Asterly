# Graphic over text, with traffic-light signalling

The owner's general requirement for every screen: nobody reads text, so show things as graphics first and keep text for the detail. Favourability (weather, seeing, a target's availability through the night, its height above the horizon) is signalled in green, yellow and red, with an NPS-like 0 to 10 score behind each signal.

This is a requirement on all stages, not only Today. Today is the first screen built to it; the rest are retrofitted under the issue "Graphic over text everywhere".

## How it meets the other rules (approved by the owner on 2026-10-22)

- Hue is never the only carrier. Each signal also has a fill level or bar length, a symbol and the number, so it reads for colour blindness and on a washed-out screen. The Pro/Basic split does not change this.
- Night mode stays dark red and must not rely on hue. There the same signals are drawn as brightness steps of red with the same bar length, and green and yellow are not used.
- The engine decides every score. A view only draws what the engine gives it, with a source for each value.
- Text stays for what a graphic cannot say (names, times, reasons), kept short.

## Scoring (approved 2026-10-22; built on Today in `Favourability`, `Tonight.Scores` and `Tonight.Availability`)

Each score is a whole number from 0 to 10 and maps to a colour: 0 to 4 red, 5 to 7 yellow, 8 to 10 green (thresholds approved as given).

- Weather: 10 times the longest clear stretch over 6 hours (capped at 10), minus 1 for each warning (wind, gusts, dew), not below 0. No forecast gives no score (grey), not a guess.
- Seeing: the mean 7Timer! level over the dark hours, (8 minus level) over 7, times 10. Level 1 is 10, level 8 is 0.
- Target availability: usable hours over 6 hours times 10, capped at 10 (the same 6-hour saturation as the Score).
- Score meter (Pick rows, Today's cards; #245, owner, 2026-11-02): the base score (hours and framing) scaled to 10, so its colour says how good the night is for the target. Project and favourite points are a separate "+0.8" mark beside it, not a change of colour; the Score and the order still count them.
- Through the night, per hour: green when the target is usable, yellow when it is above the horizon but not usable (too low, Moon, or twilight), red when it is below the horizon.
