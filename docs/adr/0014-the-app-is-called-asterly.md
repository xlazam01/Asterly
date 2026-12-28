# The app is called Asterly

Decided by the owner on 2026-12-04, before the public launch (ticket #16). Supersedes the 2026-11-16 decision to keep the name Jasno
while the app was a free personal tool.

## Context

Jasno International B.V. (Dutch window blinds) holds the EU word mark JASNO (EUTM 017881123, to 2028-03-27) and UK marks, with
"Computer software" in class 9; a USPTO JASNO application in class 9 was filed 2026-04-17. jasno.com, .eu, .cz, .app, .io and .dev
are taken. A public release, even a free one funded by donations (docs/adr/0012), can count as use in the course of trade, and a
forced rename after people have installed the app costs far more than one before.

## Decision

- The app is called **Asterly**. Of about forty names checked on 2026-12-04, it is one of
  four with no identical mark in software and the one that reads best in English. The nearest marks are CASTERLY (UK, class 9/42)
  and THE ASTERLY (US, jewellery). No GitHub project, NuGet package, Microsoft Store, Google Play or App Store app uses the name.
  asterly.com is taken; asterly.app and asterly.io had no DNS delegation.
- Everything says Asterly: the window, the exe (`Asterly.exe`), the release zip, the solution (`Asterly.sln`), the CLI usage, the
  theme resources, the credential keys (`Asterly <kind> <name>`), the per-user folder (`%LOCALAPPDATA%\Asterly`), the suggested data
  folder (`Documents\Asterly`), the template groups (`Asterly: target`) and file (`nina/template.asterly.json`), the environment
  variables (`ASTERLY_*`) and the User-Agent (`Asterly/<version>`). The project folders stay `Planner.*`.
- A machine set up as Jasno keeps working without a step by hand (`LegacyName.cs`):
  - `%LOCALAPPDATA%\Jasno` is renamed to `%LOCALAPPDATA%\Asterly` at the first start, when only the old one exists. If the move fails
    (a Jasno still running), the old folder is used and the move is tried at the next start.
  - On Windows a secret missing under its `Asterly ...` key is read from the `Jasno ...` key, written under the new key and removed
    from the old. A removal takes both keys. macOS and Linux stores have never held a secret (v2, #355), so they have no migration.
  - A template whose groups are named `Jasno: ...` is read as `Asterly: ...` in memory; the file is not changed. `template.jasno.json`
    is used when there is no `template.asterly.json`, and the data repo's ignore rules keep both.
  - A region pack's `jasno-pack.json` is renamed to `asterly-pack.json` when the pack is listed.
- Done by the owner on GitHub on 2026-12-05: the repository `xlazam01/Jasno` is `xlazam01/Asterly` (GitHub redirects the old
  address for signed-in requests; the repo is private, so the unauthenticated update check needs it public and a first release), and
  the GitHub App `Jasno Sync` is `Asterly Sync`. Its slug changed with its name to `asterly-sync` (the old page answers 404); the
  Client ID did not change, so existing sign-ins keep working.

## Consequences

- Not cleared by a trademark attorney; the bar for a free app is lower than for a paid one, and the search is recorded so it can be
  repeated before any store listing.
- docs/research keeps the name Jasno as it was when they were written.
