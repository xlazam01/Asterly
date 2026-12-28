# Asterly is funded by donations only

Decided by the owner on 2026-11-21 (ticket #428).

## Decision

- Asterly takes donations through Ko-fi (`https://ko-fi.com/curlycz`), as OpenWheel does. There are no prepaid or paid Pro parts,
  no billing, no licence keys and no capability flags for a paid tier. Every feature is in the one free Asterly.
- Pro stays what it was: a detail level of the same engine. It never changes a recommendation and is never sold.
- The README carries the Ko-fi badge at the top and a short Support section. In the app, "Support Asterly on Ko-fi" is a link in
  Settings, About, and a small cup icon in the rail's bottom row beside the gear (owner, 2026-11-21: visible in the app itself), both
  opening the default browser. The cup sits with the account, sync and Settings, not in the top strip (crowded with Look, Night mode
  and Pro, and read on every stage) or the status bar (the forecast credits it must keep). It has a tooltip with its name, as an icon
  alone does not say what it opens.
- No banner on the planning pages, no reminder or nag, no tracking or referral parameters on the link, and nothing in night mode
  beyond the plain link and the cup.

## Amendment 2026-11-21: the startup screen (#448)

Decided by the owner on 2026-11-21.

- The motto is **"Asterly is free. A coffee keeps the skies clear."** (asterly means clear). It is the Ko-fi page headline and the
  README Support line.
- The startup screen carries the motto and Ko-fi's official dark button ("Support me on Ko-fi", black background, from the Ko-fi
  Creator kit, unaltered) below its check lines, once per start. The button opens `About.SupportLink` in the default browser. It is
  clickable also while a problem stops the start: it only opens the browser and sits below the ways to fix the problem.
- In night mode the button's coloured cup is left out: the startup screen shows the plain "Support Asterly on Ko-fi" link instead.
- The planning pages still carry no banner, and there is still no reminder or nag beyond this one line per start.

## Why

Asterly is built for the owner first. A paid tier would need billing, licence checks and a split of features nobody asked to have
withheld, and would bring commercial terms into play for the free data sources and the name (#16, #237). Donations keep
the app whole and the code simple, as on OpenWheel.

## Consequences

- The earlier list of free and paid features is withdrawn.
- Whether donations alone count as commercial use under the non-commercial terms of Open-Meteo or 7Timer! is not settled by this
  decision; read their current terms before relying on it.
