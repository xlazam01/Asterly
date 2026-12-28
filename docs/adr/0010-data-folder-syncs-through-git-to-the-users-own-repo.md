# The data folder syncs through git to the user's own private repo

Decided with the owner on 2026-11-14 (ticket #305). The behaviour, with requirement IDs, is in `docs/data-sync.md`.

## Decision

- The data folder stays the store (ADR 0003, ADR 0007). Sync is optional and off until the user sets it up. Without it Asterly makes
  no sync call and shows nothing about sync.
- Sync is git. The data folder is a git repo, and its remote is one private repo that belongs to the user. Asterly runs no server, and
  the data goes from the user's machine straight to their own account.
- The work is two pieces. The git piece commits, pulls, merges and pushes against any HTTPS remote with a token and knows nothing
  about GitHub. The GitHub piece signs the user in and yields a remote and a token.
- GitHub sign-in is a GitHub App ("Asterly Sync", Contents read and write, Metadata read) with the device flow and expiring tokens.
  The user grants the app one repo on GitHub's own page. Asterly ships the `client_id` only and holds no client secret.
- The refresh token lives in the credential store of the machine (ADR 0009). The access token lives in memory.
- Git runs through LibGit2Sharp, bundled with the app. The user needs no installed git and never sees git words.
- Only what the app reads is synced, by an allow-list. FITS files, exports, machine settings and anything over 1 MB never are.
- Sync is two-way and automatic: pull on start, push after each Save, a check every 5 minutes.
- A conflict is settled per file by the user, who picks one of two whole versions. Asterly never merges inside a file, never
  force-pushes and never rewrites history.
- A public repo is refused, because a Site's coordinates are the user's home address.
- This ships in v1 on the Windows desktop app. It is a v1 scope change: ticket #305 first proposed a seam only.

## Why

- Git gives history, offline work and a merge of unrelated changes for free, and the owner's data repo was meant to be a git repo from
  the start (ADR 0003).
- Any git remote can follow (Gitea or Forgejo on a home server, GitLab, a bare repo on a NAS), so the user is not tied to GitHub. The
  format stays plain JSON in a folder, so leaving sync is a copy of the folder.
- No Asterly server means Asterly never receives or processes the user's data or tokens.
- A GitHub App is limited to the repos the user picks. A classic OAuth App's `repo` scope opens every private repo of the user.
- The device flow needs no client secret and no redirect address, and the same flow serves a later Linux or phone head.
- Expiring tokens limit the harm of a leaked token to 8 hours, and the user still signs in once: the refresh token lasts 6 months
  and is replaced on each use.
- A bundled library, because a normal user has no git installed.
- A whole-file pick, because a merged JSON file can be valid and wrong, and manual values are never silently overwritten.

## Verified on 2026-11-14

- GitHub's documentation ("Refreshing user access tokens"): the access token lasts 8 hours, the refresh token 6 months, a refresh
  replaces both, and a refresh needs no client secret when the token came from the device flow. GitHub calls expiring tokens an
  optional feature that is subject to change.
- libgit2's `COPYING`: GPL version 2 with a linking exception that gives "unlimited permission to link the compiled version of this
  library into combinations with other programs, and to distribute those combinations without any restriction". LibGit2Sharp itself
  is MIT. Asterly links the unmodified library, which the exception covers. Aladin Lite was turned down for its GPL; this
  case differs by the exception, and the owner should know the licence is GPL-based all the same.
- The JSON writers in `Planner.Data` use the system's line ending, so the same file is CRLF from Windows and LF from macOS. The repo
  therefore stores LF through `.gitattributes`.

Checked in the first code slice (ticket #312, 2026-11-14): LibGit2Sharp 0.32 applies the line-ending attribute. A file written with
CRLF is stored with LF, the same text written with LF makes no new commit, and a pulled file arrives with LF on Windows. Not checked:
that every writer in `Planner.Data` gives the same key order and indentation for the same content on both systems.

## Considered and not chosen

- A seam only in v1, with sync later (ticket #305 as first written): the owner works on two machines now.
- The GitHub REST API on a plain folder, without git: no git library, and it would serve a phone. But it is tied to GitHub, needs its
  own offline queue, and a Save of several files is not one step. It may return for a phone or web head.
- The installed `git` command: users do not have it.
- Pasting a personal access token by hand: it would do for the owner alone, not for other users, and it expires after a year at most.
- Creating the repo from the app: needs the Administration permission, which widens what the token can do, for a step done once.
- Merging JSON inside a file, or last-writer-wins: either can lose a manual value without the user seeing it.
- An override for a public repo: a user who wants public data can push by hand.
- Other backends now (WebDAV, OneDrive, Google Drive, iCloud, S3-compatible stores): listed in ticket #305. A folder synced by any of
  their own clients keeps working with no code in Asterly.

## Later, not built now

- Other git remotes in the UI (Gitea first).
- macOS, once its credential store is verified. Until then the MacBook works on the repo with plain git, which Asterly treats like
  another machine.
- Sites in their own folder or repo, so Rigs and Projects can be shared without the location.
- More than one account.
