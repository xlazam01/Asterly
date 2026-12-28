# NINA connection (ticket #54)

Decided 2026-10-22.

- (Since #309 the list holds Polaris stations too and the tab is "Stations": see docs/stations.md.) The status bar shows the NINA state (not set up, off, checked, or why it failed). Clicking it opens the NINA tab of Settings (#95,
  2026-10-23; before, a flyout over the status bar): choose an instance, switch the connection on, check now, add or remove an instance.
- A first start (no instance file yet) has one instance ready, "This PC" on localhost:1888 with API v2, switched off, so the common case
  needs only "Connection on". A file the owner emptied stays empty: removing This PC is not undone at the next start.
- An instance is a name, a host (localhost or a network name or address), a port (default 1888), the API version (v2 for the Advanced API
  2.2.x, v3 for the betas) and an optional Basic-auth user. Instances are kept in `nina-instances.json` under the user's local application
  data (`%LOCALAPPDATA%\Asterly`), not in the data folder, so nothing about them reaches the data repo. The file never holds a password.
- Passwords are kept in the system's credential store (`Asterly NINA <name>`, see `docs/credentials.md`) and read only for a check. An
  instance with a user whose password is missing, or whose store is unavailable, is not called and says why [CRED-005].
- Nothing is called until an instance exists and the connection is on. It is checked when switched on, on demand, and every 60 s while on.
  The timeout is 5 s. A check that comes back after the connection was switched off or changed is dropped.
- Only a fixed list of read-only routes is requested (`version`, `version/nina`, and the filter wheel info). Routes that return secrets
  (profile settings), change state (sequence control) or do work (plate solving, mount control) are not on the list and cannot be requested.
  There is no write in this ticket; loading a sequence into NINA would ask first and is a later ticket.
- An instance on the network without a login gets a warning: the Advanced API has no login unless it was turned on in NINA.
- Preflight gets a check "NINA filters" [NINA-003]: the Rig's filter names against the wheel's, or "not checked" when no NINA is connected.
- Requirements: NINA-001 (client and allowlist), NINA-002 (instances, status, panel), NINA-003 (Preflight check).
- The view model is checked against fakes only. The real Windows credential store has its own tests since 2026-11-14 (`docs/credentials.md`);
  a live NINA is not exercised by tests.

## Upload of the exported sequence (#308, 2026-11-13)

- `NinaApiClient.UploadSequenceAsync` loads an exported sequence into NINA's Advanced Sequencer: v2 `POST /v2/api/sequence/load` with the saved-sequence JSON as the body, v3 `PUT /v3/api/sequence` with the same body. It replaces the loaded sequence and never starts it. It is the one write Asterly makes and is not on the read-only list; the caller asks the user first. CLI: `asterly nina-upload --file <sequence.json> [--host] [--port] [--api]`. A button in the app is a later step.
- v2 answers HTTP 200 with `Success:false` and `Error` for a refusal (for example a running sequence); that is reported as not loaded.
- Requirement NINA-004. Checked with fakes (v2 load, v2 refusal in a 200, v3 error status).
- Live: the Asterly sample export loaded into NINA 3.2 with Advanced API 2.2.15.2 on localhost:1888 (v2). Read back with `sequence/state`: Start, Targets (flats, wait for target, M81, backup Pacman Nebula) and End containers present, nothing started.
- Not yet live: v3 `PUT /sequence` with a body (the research notes a probable bug in 3.0.0.4 that wants `name`), and Polaris (NINA on Linux, `https://<host>:5000`), which does not serve the Advanced API: it has its own `/api` behind a login (`/api/sequence`, `/api/editor/load`) and needs its own client.

