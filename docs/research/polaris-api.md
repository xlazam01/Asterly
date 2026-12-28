# NINA.Polaris API: findings for Jasno (#308 follow-up)

Researched 2026-11-13 from the public repo `DanWBR/NINA.Polaris` (AGPL-3.0, pushed the same day) through the GitHub API, plus read-only probes of the owner's station. Nothing was downloaded or run, no login was attempted, and no state was changed.

Files read: `docs/api-reference.md`, `docs/user-guide/authentication.md`, `docs/user-guide/adv-sequencer.md`, `src/NINA.Polaris/Endpoints/AdvancedSequenceEndpoints.cs`, `Services/Sequencer/SequenceJson.cs`, `SequenceExamples.cs`.

## 1. What Polaris is

- A separate, cross-platform imaging suite (ASP.NET Kestrel server plus a web UI), not NINA with a plugin. The NINA Advanced API plugin (`/v2/api`, `/v3/api`, port 1888) does not exist there: on the station both return 404.
- The station serves the UI and its own API on **`https://<station>:5000`**. Plain `http://` on 5000 answers 301 to https. The certificate is self-signed (a trust setup is described in `https-setup.md`), so a client needs the cert pinned or trusted.

## 2. Authentication

- A password gate on `/api/*` (except `/api/auth/*` and `/api/system/version`), `/ws/*` and the embedded sub-apps. The station has it configured and enabled (`GET /api/auth/status` answers `configured:true, enabled:true`).
- A session token comes from the login route in `/api/auth/*` (`POST /api/auth/login` with `{"password": "...", "remember": bool}` answers `{"token": "..."}`, or 401 `{error:"invalid password"}`; `POST /api/auth/logout` forgets the token). It is sent as `Authorization: Bearer <token>`, or `?token=`, or the `polaris_session` cookie. It expires after 24 h without use and dies when the server restarts. (Corrected on 2026-11-16, see section 8: the 24 h is idle time and can be changed, and sessions now survive a restart.)
- Five failed logins per IP per minute lock out with growing backoff. A client must not retry blindly. (Section 8: the lockout is answered with 401, not 429.)
- Loopback skips auth. Over an SSH tunnel (`ssh -L`) the API is open without a token.
- Consequence for Jasno: a password is needed, kept in the credential store like the NINA passwords (`Jasno Polaris <name>`), never in a file. Jasno must not log in on its own with a guessed or stored default; there is no default password.

## 3. The sequencer API

Two sequence systems exist:

| System | Routes | Use |
|---|---|---|
| Simple (flat list) | `GET/POST /api/sequence`, `/api/sequence/start`, `pause`, `resume`, `stop`, `status` | A flat list of exposures. Too small for Jasno's tree. |
| Advanced (tree) | `GET/POST /api/sequencer/document`, `GET/POST /api/sequencer/document/json`, `POST /api/sequencer/validate`, `POST /api/sequencer/start`, `POST /api/sequencer/stop`, `GET /api/sequencer/types`, `/templates`, `/progress`, `/examples` | The target. |

- **Load:** `POST /api/sequencer/document/json` with the raw document as the body (same effect as `/document`). It parses, loads into the engine and answers `{loaded:true, validation:[...]}`, or 400 `{error}` on a parse failure. It loads and does not start; start is a separate `POST /api/sequencer/start` (`?resume=1` to continue).
- **Validate without side effects:** `POST /api/sequencer/validate` answers `{errors, warnings}`. Errors block a start.
- **Read back:** `GET /api/sequencer/document` (document plus `state`, `lastError`, `abortReason`) and `GET /api/sequencer/progress`.
- Load while a run is going is not described in the files read; the state shows in `GET .../document`. Check `state` before loading, as with NINA.

## 4. The document format is Polaris's own, not NINA's

- Wrapper `SequenceDocument`: `version` (1), `name`, `createdAt`, `updatedAt`, `description`, `root`. camelCase, string enums, nulls omitted.
- Every node has a `$type` discriminator (unknown types are rejected) and nested `items`, `triggers`, `conditions`.
- Types seen: containers `Sequential`, `Parallel`, `Conditional`, `DeepSkyObject` (`target`, `raHours`, `decDeg`, `rotation`, `centerOnStart`, `windowEndUtc`, ...), `Templated`; instructions such as `SlewToCoordinates`, `CoolCamera`, `TakeExposure`, `SwitchFilter`, `AutoFocus`, `StartGuiding`, `Dither`, `WaitUntilTime`, `WaitForSunBelowHorizon`, `ParkMount`; conditions `LoopUntilTime`, `LoopForNExposures`, ...; triggers `MeridianFlip`, `DitherAfterNExposures`, `AutoFocusOnFilterChange`, ... The exact field names per type come from `GET /api/sequencer/types` (it lists `defaults` and `fields` for each).
- I found no NINA-JSON importer in the sequencer files or routes. The editor toolbar has "Import Template" and "Load JSON", which take Polaris's own format. So the file Jasno exports today (cloned from the owner's NINA template, ADR 0002) will not load as is: it is the NINA saved-sequence format with `$type` names like `NINA.Sequencer.SequenceEntities.SequenceRootContainer`, which Polaris rejects as unknown.
- `POST /api/mosaic/to-sequence` (builds a plan and lowers it to a `SequenceDocument`, `loadIntoEngine=true`) and the editor's PLAN compiler show that Polaris generates documents itself. Their inputs were not read.

## 5. What this means for the upload ticket

1. Uploading needs a **second exporter**: Jasno's plan (targets, windows, filters, flats, flip) to a Polaris `SequenceDocument`, built from Polaris's types rather than by cloning a NINA template. This is a new export target, so it touches scope; ask the owner before building it.
2. The **client** is small once a document exists: login, `POST /api/sequencer/validate`-style dry check, `POST /api/sequencer/document/json`, read back `GET /api/sequencer/document`. Never call `/api/sequencer/start`.
3. The NINA allowlist idea carries over: a fixed list of routes, and the one write (`document/json`) behind an ask.
4. Polaris has an open `/api/...` surface that includes power, factory reset and terminal routes behind the same login, so the allowlist matters more here.
5. Open questions (see section 6): whether load is refused while running; how `DeepSkyObject` plus `TakeExposure` express Jasno's filter segments and flats; whether Polaris has a catalogue of filter and rig names that must match the Rig; the self-signed certificate handling.


## 6. Read on 2026-11-13: login and entity fields

Files: `Endpoints/AuthEndpoints.cs`, `Containers/DeepSkyObjectContainer.cs`, `Instructions/CameraInstructions.cs`, `FilterWheelInstructions.cs`, `SequenceEntityBase.cs`.

- **Login:** as in section 2. `/api/auth/setup` (first run only), `/change-password`, `/disable` and `/enable` also exist; Jasno uses none of them.
- **Common to every node:** `$type`, `id` (a GUID string, generated when absent), `name`, `description`. Containers add `items`, `triggers`, `conditions`, `isLoop`, `attempts`, `errorBehavior` (default `AbortRun`). Instructions add `attempts` and `errorBehavior`.
- **`DeepSkyObject`:** `target` (name), `raHours` (J2000 decimal hours, 0 to <24), `decDeg`, `rotation` (record only today, no rotator move), `centerOnStart` (default true: slew and plate-solve centre before the children), `windowEndUtc` and `nextTargetStartUtc` (`"HH:mm"` UTC), `hasNextTarget`. Validation needs a name and the ranges.
- **`TakeExposure`:** `exposureSeconds`, `count`, `gain?`, `offset?`, `binning`. The source read first showed no filter field; the live type list (section 7) does: `filter?`, `targetName?` and `imageType` exist. A filter segment can be one `TakeExposure` with `filter` set, or `SwitchFilter` before it; which one the engine honours is untested.
- **`CoolCamera`:** `targetTempC`, `toleranceDegC`, `timeoutSeconds`, `rateDegPerMinute?`.
- **Time:** `WaitUntilTime`, `WaitForSunBelowHorizon` (`sunAltitudeDeg`); conditions `LoopUntilTime`, `LoopForNExposures`, `LoopUntilAltitude`; triggers `MeridianFlip`, `DitherAfterNExposures`, `AutoFocusOnFilterChange`. Their exact field names still come from `GET /api/sequencer/types` (needs the login).
- **Mapping sketch from a Jasno Night:** a root `Sequential` with the prologue (`UnparkMount`, `CoolCamera`, `WaitForSunBelowHorizon`, `StartGuiding`, `AutoFocus`), one `DeepSkyObject` per target (primary, then backup) with `windowEndUtc` from the Usable window and `SwitchFilter` plus `TakeExposure` per filter segment, the `MeridianFlip` trigger, the flats as their own blocks (`SetFlatBrightness`, `OpenFlatCover`, `TakeExposure`), and the epilogue (`StopGuiding`, `ParkMount`, `WarmCamera`). `SequenceExamples.cs` shows the order Polaris expects.
- **Still unknown:** whether a load is refused while a run is going; the field names of conditions and triggers; whether `filterName` must equal the wheel's name exactly (assume yes, as the NINA filter check does); the flats instructions. One `GET /api/sequencer/types` and one `GET /api/sequencer/document` on the station, after a login, settle all of these.

## 7. Live type list from the station (2026-11-13)

`GET /api/sequencer/types` on the owner's station (after a login, then logout). The station was Idle with an empty "Untitled Sequence" loaded (`GET /api/sequencer/document`: `state:"Idle"`, `hasResumableProgress:false`). Every type also has `attempts:int` and `errorBehavior` (`AbortRun`, `ContinueOnError`, `SkipBlock`); omitted below. `?` is nullable.

- **Containers:** `Sequential`, `Parallel`, `Conditional` (`isLoop`); `DeepSkyObject` (`target`, `raHours`, `decDeg`, `rotation`, `centerOnStart`, `isLoop`); `Templated` (`templateName`, `isLoop`). The palette does not list `windowEndUtc`, `nextTargetStartUtc` or `hasNextTarget`; they exist on the class and are settable in the JSON.
- **Mount:** `SlewToCoordinates` and `CenterOnCoordinates` (`raHours`, `decDeg`, plus `toleranceArcsec` on Center), `ParkMount`, `HomeMount`, `UnparkMount`, `SetTracking` (`enabled`), `SolveAndSync` (`exposureSeconds`).
- **Camera:** `TakeExposure` (`exposureSeconds`, `count`, `gain?`, `offset?`, `binning`, `filter?`, `targetName?`, `imageType`), `CoolCamera` (`targetTempC`, `toleranceDegC`, `timeoutSeconds`, `rateDegPerMinute?`), `WarmCamera` (`targetTempC`, `rateDegPerMinute`), and aux-camera twins.
- **Focuser:** `MoveFocuser` (`position`, `focuserTarget`), `AutoFocus` (`focuserSource`), `MoveToFilterOffset` (`filterName?`, `offsetSteps`). **Filter wheel:** `SwitchFilter` (`filterName?`, `position?`).
- **Guider:** `StartGuiding` (`settlePixels`, `settleTimeSeconds`, `settleTimeoutSeconds`, `recalibrate`), `StopGuiding`, `Dither` (`pixels`, `raOnly`, settle fields), `AutoSelectStar`, `SetGuiderGain`.
- **Flat panel:** `OpenFlatCover`, `CloseFlatCover`, `SetFlatBrightness` (`brightness:int`), `ToggleFlatLight` (`on`). **Rotator:** `RotateToAngle` (`angleDeg`).
- **Flow:** `WaitForTime` (`seconds`), `WaitUntilTime` (`timeOfDayUtc`, `skipIfPast`), `WaitUntilAltitude` (`raHours`, `decDeg`, `minAltitudeDeg`, `timeoutSeconds`), `WaitForSunBelowHorizon` (`sunAltitudeDeg`, `timeoutSeconds`), `WaitForMoon` (`mode`, `altitudeDeg`, `timeoutSeconds`).
- **Conditions:** `LoopUntilTime` (`timeOfDayUtc`), `LoopUntilAltitude`, `LoopForNExposures` (`targetCount`), `LoopForDuration` (`seconds`), `LoopUntilMoonSets`, `LoopWhileSafe`.
- **Triggers:** `AutoFocusOnTempChange` (`deltaC`), `AutoFocusOnHfrIncrease`, `AutoFocusEveryNMinutes`, `AutoFocusEveryNFrames`, `AutoFocusOnFilterChange`, `MeridianFlip` (`raHours`, `decDeg`), `DitherAfterNExposures` (`everyNFrames`, `pixels`, `raOnly`, settle fields), `CenterAfterDrift`, `Safety`, `RestoreGuiding`, `ReconnectCamera`.
- Also present: `SetPowerOutlet`, `SetDewHeater`, `PowerCycleOutlet`, `SetSwitchValue` (power box), `RunExternalScript`, `SendHttpRequest`, `ShutdownHost`, dome instructions.

Consequences for the exporter: a Jasno filter stretch is `LoopUntilTime` on a container with `TakeExposure(filter=...)`; the meridian flip is the `MeridianFlip` trigger with the target's RA and Dec; flats are `SetFlatBrightness` plus `TakeExposure(imageType=...)`. Times are UTC strings (`timeOfDayUtc`, `windowEndUtc` as `HH:mm`), so a Night that crosses midnight UTC needs care. Still untested: loading while a run is going, and `imageType` values (`Light`, `Flat` ... unconfirmed).


## Client behaviour: timeouts and failures (#332)

- **Budgets.** The first connect and the login get 45 s (`DefaultConnectTimeout`); the document read and the load after it get 15 s (`DefaultTimeout`). A station that wakes slowly or a weak link must not look like a refused password.
- **Failures** (`PolarisFailure`, with a plain sentence each in `PolarisMessages`): timed out (says whether signing in, reading or loading), password refused (401; the sentence also names a lockout, as Polaris answers one with 401, section 8), locked out (429, only from a station or proxy that sends it), certificate changed (a pin exists and the station presents another), certificate not pinned (no pin yet), unreachable (names host and port; the address may have changed), rejected (any other answer). Load and Read classify the same way.
- **No retry on a timer** after a refused password or a lockout. A changed certificate replaces the pin only after a second, explicit press in Stations.
- **Shared vocabulary.** `StatusReport` (`StatusState` Ok, Warning, Failed, plus a reason) in the engine; `PolarisStatus.Report` and `StationStatus.Report` produce it, for the Frame status chip (#333) to reuse. A certificate not pinned yet is a Warning; every other failure is Failed.

## 8. Sessions and lockout, read again on 2026-11-16 (#332)

Read from `src/NINA.Polaris/Services/Auth/AuthService.cs`, `Middleware/AuthMiddleware.cs` and `Endpoints/AuthEndpoints.cs` (upstream as pushed 2026-11-16), plus `GET /api/auth/status` on the station (`sessionTimeoutHours: 24`). No login was made.

- **The 24 h is idle time, not age.** Every request with the token resets its clock (`LastActivityAt`), so a session in use never expires, however long the station runs. The station's profile sets it (`AuthSessionTimeoutHours`, at least 1 h); `/api/auth/status` reports it.
- **"Remember on this device"** (`remember: true`) gives a 30-day sliding session instead.
- **Sessions survive a restart** since upstream's 2026-05-29 change: they are written to disk, and a host clock correction no longer expires them (2026-11-12). A password change drops every other session.
- **Lockout:** more than 5 failed logins from one IP in a minute lock that IP for 1 minute, doubling while failures keep coming in the same minute, capped at 1 h. Attempts during a lockout do not add to it. A server restart clears it.
- **A lockout is answered with 401 `{"error":"invalid password"}`, the same as a wrong password, and the right password is refused while it lasts.** No 429 is sent, despite a comment about Retry-After. Jasno's refused-password sentence therefore names both, and the 429 branch stays only for a station or proxy that sends it.
- **For Jasno:** each check and load logs in with `remember: false`, makes two or three requests and logs out, so it never holds a token and the idle timeout never applies. Options not taken: storing a remembered 30-day token instead of the password (no lockout from a wrong saved password, but a long-lived secret), raising the station's timeout (not needed), an SSH tunnel (loopback skips the password; needs an SSH key on the station), turning the password off (the same API has power, factory reset and terminal routes).
