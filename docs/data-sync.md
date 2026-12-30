# Data sync (ticket #305)

Decided 2026-11-14. The decision and its reasons are in `docs/adr/0010-data-folder-syncs-through-git-to-the-users-own-repo.md`.

**Status: the git part is built, nothing of it is in the app yet.** `Planner.Sync` (`DataSync.cs`) is a library that no page calls;
the sign-in, the Sync card and the screens are the next slices. A slice moves its requirements from `planned` to `active` in
`specs/requirements.csv` when their tagged tests exist.

| Slice | State | Requirements |
| --- | --- | --- |
| #312 git sync | built, tested against a local bare repo | SYNC-002 to SYNC-006, SYNC-008, SYNC-009, SYNC-011, SYNC-012, SYNC-024 active. The git half of SYNC-010 and SYNC-013 is built and tested; both stay planned until their screens exist |
| #313 GitHub sign-in | built, tested against a fake network | SYNC-017, SYNC-018 active. The part of SYNC-014, SYNC-015, SYNC-016 and SYNC-019 that needs no screen is built and tested; they stay planned until the Sync card exists (#314) |
| #314 Sync card, rhythm, status mark | built, tested against a fake GitHub and a local bare repo; the round trip against GitHub is the owner's checklist below | SYNC-001, SYNC-007, SYNC-014, SYNC-015, SYNC-016, SYNC-019, SYNC-022, SYNC-023 active |
| #315 first-connect and conflict screens | built, tested against a fake GitHub and a local bare repo; not yet run against GitHub by the owner | SYNC-010, SYNC-013, SYNC-020, SYNC-021 active. Every SYNC requirement is now active |

## What leaves the machine

- Only the files listed under "What is synced", and only after the user has signed in and picked a repo.
- They go from this machine straight to the user's own private GitHub repo. There is no Asterly server, and Asterly never receives the
  files or the tokens.
- A Site file holds coordinates, which are in effect a home address. This is why a public repo is refused.
- GitHub receives what any git client sends: the files, the commit messages (which name the machine), the account's no-reply address
  as author, and the machine's IP address.

## What is synced

| Synced | Not synced |
| --- | --- |
| `sites/`, `rigs/`, `equipment/`, `horizons/`, `projects/`, `checklists/`, `overrides/` | `fits/`, `exports/` |
| `nina/template.json`, `nina/template.asterly.json`, `nina/templates.json` and the `nina/templates/` folder (labelled templates, #139) | every other file in `nina/` |
| `favourites.json`, `thresholds.json` (added with #314: both are the owner's own choices and were missing from the first list) | `app-settings.json` (differs per machine) |
| manifests and logs, when they exist | |
| `.gitignore`, `.gitattributes` (written by Asterly) | anything else, including `horizon/` (ticket #316) |

## Behaviour

### Off by default

- [SYNC-001] Until the user sets sync up, Asterly makes no sync call, creates no git repo in the data folder and shows no sync mark.
  Everything else works the same with sync off, signed out, offline or failing.

### The git part

- [SYNC-002] Only the synced set above is committed. Asterly writes a `.gitignore` that ignores everything and then admits the synced
  set, so a new folder is left out until it is added here.
- [SYNC-003] A file over 1 MB, or a FITS or XISF file (`.fits`, `.fit`, `.fts`, `.xisf`), is never committed, wherever it lies. The
  Sync card names the file that was left out.
- [SYNC-004] A Save is one commit. The message says what was saved and where, for example `Rig Esprit100: edited on STATION`. The
  author is the signed-in account's name with its GitHub no-reply address, so no real e-mail address enters the history.
- [SYNC-005] A Save that changes nothing makes no commit. Text files are stored with LF line endings (`.gitattributes`), so a file
  written on Windows and the same file written on macOS are the same file.
- [SYNC-006] A file of the synced set that was changed or deleted outside Asterly is committed at the next sync as
  `edited outside Asterly on <machine>`. A deletion reaches the other machines and stays recoverable from the history.
- [SYNC-008] Offline, or when the remote fails, a Save still commits locally. The status is "waiting to sync", and Asterly tries again
  on a timer and at the next start. A sync failure never blocks or delays a Save.
- [SYNC-009] Changes from another machine to files that were not changed here are taken without asking.
- [SYNC-010] When the same file was changed here and on another machine, Asterly does not merge it. It keeps both versions and asks.
  The user sees both with their date and machine name and picks one whole file. The other version stays in the history. Unsaved
  edits in an open page are kept until the pick.
- [SYNC-025] When a sync changes the file open in an editor that holds unsaved edits, the edits stay. Save from that editor writes
  nothing and asks, as for SYNC-010: this computer's unsaved edits, or the repo's version with its date and the commit that names
  the machine. One whole version is kept; the other stays in the history. An editor without unsaved edits shows the new file.
- [SYNC-011] Asterly uses the repo's default branch only. It never force-pushes and never rewrites history. A rejected push is
  followed by a pull, a merge and one more push.
- [SYNC-012] When the repo is in a state Asterly does not understand (a detached HEAD, a rebase or merge in progress that it did not
  start, a missing remote), sync stops and the Sync card says so. Asterly does not try to repair it.
- [SYNC-013] A file with a newer `schemaVersion` than this Asterly supports is kept as it came and never rewritten. Its item is
  read-only and says "written by a newer Asterly, update this computer". A pull upgrades no file; an older file is upgraded only when
  the user saves that item.
- [SYNC-024] The git part works against any HTTPS remote that takes a token and holds nothing specific to GitHub. Its tests run
  against a local bare repo.

How the git part behaves where the list above leaves a choice (`src/Planner.Sync/DataSync.cs`):

- `Connect` makes the folder a repo, sets the remote and reads the remote's default branch. It commits and pushes nothing. An empty
  remote names no branch, so `main` is used.
- `Save` commits what a Save changed. `Sync` commits outside changes, fetches, takes the remote's commits and pushes.
- The folder is brought to a new commit with a checkout that refuses to overwrite a file changed since the last commit. Then the
  sync waits, and the next one commits that change first. A synced file that grew over 1 MB is left out the same way and is never
  overwritten.
- A folder without commits and without files of the synced set takes the remote's history as it is.
- A folder and a remote that both have files and share no history are joined like two machines that started from nothing: a file on
  one side only is kept, on both sides, and a file that differs waits for a pick. When no file differs, the two are joined without
  asking, since nothing is overwritten. The two files Asterly writes itself (`.gitignore`, `.gitattributes`) are never asked about.
- A conflict is found by comparing whole files against the last shared commit, so two changes far apart in one file are still a
  conflict. Nothing is merged until `Sync` is given a pick for each conflicting file.
- The token is asked for at each call and handed to git as a password. It is not written to the remote address or to `.git/config`.
  This path is not exercised yet: a local remote asks for no login. It is checked with #313.

### Rhythm

- [SYNC-007] Asterly pulls at start, pushes after each Save, and checks the remote every 5 minutes while it is open. "Sync now" does
  all three at once. After a pull that changed files, open pages show the new data.

### GitHub sign-in

- [SYNC-014] Sign-in is GitHub's device flow. Asterly shows the one-time code with a Copy button and opens
  `https://github.com/login/device` in the system browser, and opens no other address. Asterly never asks for or sees the password.
  When the code expires (15 minutes) the card offers "Try again".
- [SYNC-015] After sign-in Asterly lists only the repos the user has granted to the Asterly Sync app. With none, it shows a button to
  the app's install page on GitHub and checks again afterwards. With several, the user picks one.
- [SYNC-016] A public repo is refused, with the reason. Visibility is checked again at each start, and sync pauses when the repo has
  become public.
- [SYNC-017] A repo that has files but is not Asterly data (no `sites/` or `rigs/` file with a `schemaVersion`) is refused. An empty
  repo is accepted.
- [SYNC-018] The refresh token is kept only in the credential store (`docs/credentials.md` on ticket #234), the access token only in
  memory. A refresh stores the new refresh token before the new access token is used, and refreshes run one at a time. When a refresh
  fails, the card says "Sign in again" and saving goes on. No token is written to a file, the remote address, `.git/config`, a log
  or diagnostics.
- [SYNC-019] Sign out removes the token from the store and stops sync. The data folder, its files and its history stay. Signing in
  again to the same repo carries on.

How the GitHub part behaves where the list above leaves a choice (`src/Planner.Core/GitHubSignIn.cs`):

- It does no git and is called by nothing yet. `Planner.Sync` and this class meet in the Sync card (#314): the card hands
  `AccessTokenAsync` to `DataSync` as its token source.
- The sign-in page is a constant in the code. The address GitHub sends back with the code is not used.
- The login is kept under the store key `Asterly GitHub <account>`. An access token is replaced 5 minutes before its end.
- A refresh that GitHub refuses (the token was revoked, or not used for 6 months) removes the dead entry and answers "sign in
  again". GitHub being out of reach answers "unreachable" and keeps the login.
- When the store cannot keep the login, the sign-in still works and says so; the login then lasts until Asterly closes.
- GitHub refusing the sign-in for a reason that trying again does not fix (Device Flow off for the app, a wrong client id) ends
  it as refused with GitHub's own words.
- A repo is checked with three kinds of read: the repo itself for its visibility, the top folder, and the first `.json` file of
  `sites/` or `rigs/`. A public repo is refused before anything in it is read.
- The repo list reads up to 100 installations and 100 repos of each. More than that is not paged.
- Commits are written under the account's name (its login when it has none) and `<id>+<login>@users.noreply.github.com`.

### First connect

- [SYNC-020] An empty repo receives the local files. An empty data folder receives the repo. When both have files, Asterly shows both
  sides (files here, files in the repo, how many differ) and the user chooses: this computer's, the repo's, or file by file. Nothing
  is overwritten without that choice.
- [SYNC-021] Before a first connect with files on both sides, Asterly writes a zip of the synced set to
  `%LOCALAPPDATA%\Asterly\backups\`, dated, and keeps the last 3. The screen shows the path.

### Status

- [SYNC-022] Once sync is set up, the rail carries a sync mark on every page: synced, waiting, offline, conflict or signed out. It
  is told by shape and fill, not by hue alone, and by brightness steps in night mode. A click opens the Sync card, which names the
  state in words.
- [SYNC-023] Copy diagnostics adds one line: the sync state and the last error. It names no repo, no account and no token.

How the app part behaves where the list above leaves a choice (`src/Planner.App/ViewModels/SyncViewModel.cs`):

- Settings has a Sync tab with four faces: signed out, the code, the repo list, connected. The mark sits in the rail beside the
  Settings button and opens that tab.
- The mark has four shapes: a disc (synced), a triangle (waiting to sync, or offline), a square (needs attention) and an empty ring
  (signed out). The word is the mark's name and stands beside it on the Sync tab. "Needs attention" covers a conflict, a repo that
  became public, and a folder Asterly does not understand; the card says which. A file that cannot be written is one too (#483); a
  GitHub that does not answer in time, or answers with something else, is "offline" (docs/error-handling.md).
- A Save is heard through `DataWrites` in `Planner.Data`, which every writer of the data folder reports to. Two seconds later the
  files written since go into one commit named after the first of them ("Site home: edited, and 1 more"), and a sync follows. A
  write that is not reported is still synced, as "edited outside Asterly".
- The first connect commits what is in the folder as "First sync on <machine>".
- Before the first fetch or push of each run, Asterly asks GitHub whether the repo is still private. A public repo pauses sync until
  the next start or a new connect.
- The remote is asked every 5 minutes through the app's one-minute tick. After a sync that changed files, the plan is refreshed, as
  the Refresh button does. An open editor with unsaved changes keeps them.
- A conflict, and a first connect with files that differ, show "needs attention" and a list on the Sync tab: one entry per file,
  named as the app names it ("Site home"), with this computer's version and the repo's, each with its date and the commit that
  names the machine. One of the two is chosen per file, or for all at once. Apply is enabled when every file has a choice. Until
  then nothing in the folder changes, and sync does not fetch or push further.
- At a first connect the list is headed by the count: files here, files in the repo, how many differ. Before the list is shown,
  the synced files of this computer are zipped to `backups` under `%LOCALAPPDATA%\Asterly`, the three newest zips are kept, and the
  path is shown.
- "This computer's" and "the repo's" decide only the files that differ. Neither removes a file that exists on one side only.
- A file written by a newer Asterly: reading it says "written by a newer Asterly … update this computer", and every writer in
  `Planner.Data` refuses to write over it or remove it, so a Save answers "Nothing was saved" with that reason. The item is not
  greyed out in the list; it cannot be changed, and the message says why.

- An editor whose file a sync changed under unsaved edits (SYNC-025, #325, decided with #305 question 23): the Rigs and Sites
  editors hear the changed files from the sync (`SyncViewModel.Received`). The Rig editor watches `rigs/<name>.json`, the Site
  editor `sites/<name>.json` and `horizons/<name>.json`. A Save then answers in the Save bar "Rigs: not saved. Rig main was changed
  on another computer since you opened it; choose a version on the Rigs tab.", and the tab shows both versions with "Keep this
  computer's" and "Take the repo's". Keeping this computer's writes the whole form (for a Site, its horizons too) as a new change;
  taking the repo's shows the file and drops the edits. Either result is reported in the Save bar. The Parts
  editor does not hear the sync; it compares the part's file with what it opened, so its Save asks too, in the words for a file changed
  outside Settings (docs/settings.md). Projects (edited in place) are not covered.
- The signed-in account (its number, login and name) and the repo's name are kept in `app-settings.json`. No token is.
- Sign out removes the login from the store and keeps the folder and its link to the repo. A later sign-in that is granted the
  same repo carries on without asking.
- A login that no longer works shows "Sign in again"; the Save that led to it is still committed in the folder.
- The diagnostics line takes out the repo's name, the account, every address and the data folder's path.

## Where things are kept

| What | Where |
| --- | --- |
| The link to the repo | the data folder's own `.git/config` (the remote address, without a token) |
| The signed-in account's name | `app-settings.json`, which is not synced |
| The refresh token | the credential store of this machine |
| The backup zips | `%LOCALAPPDATA%\Asterly\backups\` |

One account at a time. A different data folder with its own remote works with the same account.

## Registering the GitHub App (owner, once)

Needed before #313 can run against GitHub. The app can be renamed or moved to an organisation later without breaking sign-ins.

1. GitHub, Settings, Developer settings, GitHub Apps, New GitHub App.
2. Name: `Asterly Sync` (`Jasno Sync` until 2026-12-05, docs/adr/0014). Homepage URL: the Asterly repo or site.
3. Callback URL: leave empty. Tick "Enable Device Flow".
4. "Expire user authorization tokens": leave on. Untick "Request user authorization (OAuth) during installation".
5. Webhook: untick Active.
6. Repository permissions: Contents, Read and write. Metadata, Read-only (set by GitHub). Nothing else.
7. "Where can this GitHub App be installed?": Any account.
8. Create. Do not generate a client secret; the device flow needs none.
9. Hand over the Client ID (starts with `Iv`) and the app's public address (`https://github.com/apps/<slug>`). Both go into the
   source; neither is a secret.

Done by the owner on 2026-11-14 as `jasno-sync`, renamed by the owner on 2026-12-05: the app is `asterly-sync` (the old slug's page
answers 404), and its Client ID, unchanged by the rename, is `GitHubApp.AsterlySync` in `GitHubSignIn.cs`. Checked
the same day: GitHub answers a device-code request for this Client ID with a code and `https://github.com/login/device`, so Device
Flow is on. The app's page answered 404 from outside, so it is probably installable on the owner's account only; other users need
it made public (app settings, Advanced).

## Manual round trip (owner, once, against GitHub)

Run the app from the branch with the real data folder. A second "machine" is a plain `git clone` of the repo in another folder.

1. Settings, Sync, "Sign in with GitHub". The browser opens `github.com/login/device`; type the code. Expect the repo list.
2. "Use this repo" on the private repo. Expect "Synced", the mark in the rail, and on GitHub one commit "First sync on <machine>"
   with `sites/`, `rigs/`, `horizons/`, `projects/` and no `fits/`, `exports/` or `app-settings.json`.
3. Edit a Rig or Site in Settings and save. Within a few seconds expect a commit "Rig <name>: edited on <machine>" on GitHub.
4. In the clone: change a file, commit and push. In Asterly press "Sync now" (or wait 5 minutes). Expect the change in the app.
5. Close Asterly and start it again. Expect "Synced" with no sign-in.
6. Windows Credential Manager shows one entry `Asterly GitHub <account>`. The Credentials tab does not list it as not expected.
7. Disconnect the network and save something. Expect "Offline" and the triangle; reconnect and press "Sync now".
8. Sign out. Expect the ring in the rail, the files still in the folder. Sign in again: it carries on with the same repo.
9. Copy diagnostics: one "Data sync:" line without the repo or the account.

Run on 2026-11-14 on the Windows station against the owner's private repo: steps 1 to 6, 8 and 9 passed. A change pushed from
a plain clone arrived within the 5-minute check, a restarted Asterly synced with no sign-in, the store held one `Asterly GitHub` entry,
and the diagnostics line named no repo or account. Step 7 (offline) was not run, because the station was reached remotely; it is
covered only by the tests against a remote that disappears. The run found one fault, fixed the same day: a commit was named
"…, and 1 more" for a write that changed nothing.

## Tests and what they will not cover

- The git part runs against a local bare repo in a temp folder, with two clones as two machines. The sign-in runs against a fake
  HTTP server and the in-memory credential store. No test touches the network or a real data folder.
- A remote given as a folder path is stored as a `file://` URL. Git reads `C:\...` as the ssh host `C` once that folder is
  missing, and the call then waits on ssh instead of failing. The test projects also set `GIT_SSH_COMMAND` to a program that does
  not exist, so no test can start ssh at all.
- The real round trip against GitHub (sign in, connect, a change crossing two machines, a conflict) is a manual checklist walked
  through with the owner on a throwaway private repo, at the end of #314 and #315.
- First version: Windows only. macOS waits for its credential store to be verified.
