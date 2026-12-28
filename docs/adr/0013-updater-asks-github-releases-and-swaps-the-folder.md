# The updater asks GitHub Releases and swaps the app folder with a PowerShell script

Decided by the owner on 2026-11-21 (ticket #447).

## Decision

- **Where the latest version comes from**: GitHub's REST API, `GET https://api.github.com/repos/xlazam01/Asterly/releases/latest`,
  unauthenticated. It is called once per start and once per Check now, never in a loop. GitHub's docs, read 2026-11-21, say:
  - 60 unauthenticated requests per hour per IP address, shared by everyone behind one NAT.
  - A User-Agent is required.
  - Calling on while rate-limited (403 or 429) can get an integration banned.
  - Terms of Service section H forbids only abuse and excessively frequent requests.
  - `releases/latest` leaves out drafts and pre-releases.
  A 403 or 429, an error or no answer skips the check silently until the next start. With "Include pre-releases" on, the list
  `/releases?per_page=20` is read instead. The zip and its `.sha256` come from the release's `browser_download_url`s on github.com,
  which are not API calls. A static `latest.json` on GitHub Pages was not chosen: it would add a publish step to every release, and
  Pages would need setting up.
- **Code signing**: none for v1. Asterly's own updater downloads with HttpClient, which adds no Mark-of-the-Web, so an update installed
  from inside Asterly shows no SmartScreen warning. Only the first zip downloaded in a browser shows "unknown publisher". Revisit free OSS
  signing (SignPath Foundation) once the repo is public.
- **The swap**: Asterly writes a short PowerShell script to `%TEMP%\Asterly-update` and starts it hidden, as
  `powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File …`. The relaxed execution policy holds
  for that one process only. Then Asterly closes its window. The script:
  1. Waits up to two minutes for Asterly to exit.
  2. Removes the older `<folder>.previous`.
  3. Renames the app folder to `<folder>.previous`, which keeps one rollback.
  4. Renames `<folder>.update` into place and starts the same exe with the same arguments.

  The new build was unpacked to `<folder>.update` next to the app folder, so the swap is two renames on one drive, never a copy across
  drives. Any failure puts the old folder back and starts it. The script writes `ok <version>` or `failed: …` to
  `%LOCALAPPDATA%\Asterly\update-result.txt` and logs to `update.log` there. The next start shows that result once. A second helper exe was
  not chosen: self-contained, it adds about 60 to 70 MB to the zip; framework-dependent, it would need the app's runtime from outside
  the folder it replaces.
- **Only Asterly's own files are moved or deleted** (#481, 2026-12-28). Before this, a zip unzipped straight into Downloads made Downloads
  the app folder: the first update renamed it, the second deleted it.
  - Every build carries `asterly-files.txt`, the list of its files, written by `tools/publish.ps1`. A file that is not on it is foreign,
    except `desktop.ini` and `Thumbs.db`, which Windows makes. A link to another folder is always foreign.
  - The app folder, `<folder>.previous` and `<folder>.update` are checked before the download, and the first two once more by the script
    right before it acts. A foreign file, or an app folder without the list, stops the update. Nothing is moved, and the message names
    the file.
  - The new build must match its own list too, or the update after it would be refused.
  - Moving only the listed files, and leaving the foreign ones, was not chosen: it is hundreds of moves instead of two renames, and one
    that fails halfway leaves a mixed folder.
  - The zip holds one folder, `Asterly`, so unzipping it into Downloads no longer mixes the files. The updater takes both layouts.
- **Not telemetry**: the update check is not telemetry. It is one GET per start (and per Check now) to api.github.com, carrying only
  the User-Agent `Asterly/<version>`. There is no id, no cookie, and nothing about the user or the night. GitHub sees the IP address, as
  with any request. The check is off in Settings and never runs offline.

## Consequences

- Before the download, the update stops if the data folder, the catalogue folder (not the shipped one, which each release brings again), the NINA template, the sky map cache folder or the
  HiPS folder exists inside the app folder: the swap would move it into `.previous`. It says which one is inside and asks to move it in
  Settings first. The settings, the credential store and `paths.json` live elsewhere (data folder, system store, `%LOCALAPPDATA%`), and
  nothing touches them.
- Unzipping a newer release over an older one by hand leaves old files that are not on the new list, so the next update is refused.
  README.md says to use a new folder.
- An empty folder of the user's is not noticed: it holds no file to lose.
- A running night holds the restart until it is done: unsaved framing, a sequence being sent to a station, or data sync at work. The
  download is kept, and "Restart and update" goes on when it is done.
- A group policy that blocks PowerShell stops the swap. The old version keeps working, and the question says to download the release
  from its page.
- A build without `Asterly.exe` beside it (a dev build in `bin/`) opens the release page instead of installing.
- Releases attach `Asterly-<version>-win-x64.zip` and `Asterly-<version>-win-x64.zip.sha256`, both written by `tools/publish.ps1`, under the
  tag `v<version>` (`docs/releasing.md`).
