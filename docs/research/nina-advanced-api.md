# NINA Advanced API plugin (ninaAPI): findings for Jasno

Researched 2026-10-21 from primary sources only (GitHub API and raw files). No binaries were downloaded or run, and no NINA instance was called. Short quotes are under 15 words; the rest is paraphrase.

## 0. Read this first: which branch is "3.0.0.x-beta"

The brief named branch `dev`. The 3.0.0.x betas are not on `dev`.

- `dev` is the 2.x line. Its `AssemblyInfo.cs` says `2.2.15.2`, it serves only `/v2/api`, and it uses the EmbedIO web server.
- The `v3` branch holds the betas. Its `AssemblyInfo.cs` says `3.0.0.4`, and it serves both `/v2/api` and `/v3/api` on the SimpleW web server.
- GitHub releases `3.0.0.0-b.1` to `3.0.0.4-b.5` are all marked prerelease. The latest is b.5, published 2026-10-17.
- The git ref for tag `3.0.0.4-b.5` resolves to commit `353a853` ("update changelog", the `dev` head). The `v3` head is `0b79cbb` ("LastExposureStartTime"), which matches the b.5 release notes. I could not tell why the tag points at the `dev` commit. This is minor, but a build by tag would not match the release notes.

This document therefore uses the `v3` branch (v3 API) as the primary source and the `dev` branch (v2 API, 2.2.15.2) as the stable fallback.

Sources used:
- S1: `ninaAPI/WebService/API.cs`, `ninaAPI/AdvancedAPI.cs`, `ninaAPI/Settings.cs`, `ninaAPI/Properties/Settings.settings`, `ninaAPI/Properties/AssemblyInfo.cs`, branch `v3`
- S2: `ninaAPI/WebService/V3/**` (controllers, watchers, models), branch `v3`
- S3: `doc/api_spec_v3.yaml`, `doc/WebsocketV3.md`, `Changelog.md`, `README.md`, branch `v3`
- S4: `ninaAPI/WebService/V2/**` and `Changelog.md`, branch `dev` (v2, 2.2.15.2)
- S5: GitHub release notes for tags 3.0.0.0-b.1 to 3.0.0.4-b.5
- S6: https://github.com/christian-photo/ninaAPI/wiki/Websocket-V2 (raw wiki markdown)
- S7: https://christian-photo.github.io/github-page/projects/ninaAPI/v3/doc/api and `.../v2/doc/api`. Both return a JS shell of about 168 bytes. I could not read rendered docs, so I read the OpenAPI YAML in the repo (S3). The v3 YAML is stale in places (see "Not confirmed"), so where code and YAML disagree, I trust the code.

## 1. Port, base path, enabling, bind address, auth, CORS

- **Default port: 1888** (S1, `Settings.settings`: `Port` = 1888). If the port is busy the plugin picks the nearest free one and shows a NINA notification (S1, `NetworkUtility.GetNearestAvailablePort`, `ShowNotificationIfPortChanged`). Jasno must not hard-code 1888. There is also an option `ProfileDependentPort` (default false) that stores the port per NINA profile.
- **Base paths** (S1, S2):
  - v3 REST: `/v3/api` (for example `/v3/api/equipment/filterwheel`)
  - v3 websockets: `/v3/ws/events` and `/v3/ws/mount-control`
  - v2 REST: `/v2/api`
  - v2 websockets: `/v2/socket`, `/v2/tppa`, `/v2/mount`, `/v2/filterwheel`, `/v2/rotator`
- **Enabling:**
  - The plugin is a normal NINA plugin and must be installed.
  - A single setting `SelectedApiOption` chooses `Both`, `V2`, `V3` or `Off`. The default is `Both` (S1, `Settings.settings`, `AdvancedAPI.ApiOptions`).
  - The server starts at plugin load when the option is not `Off` (S1: `if (APIEnabled) RunApi()` in the constructor).
  - Changing the option in the plugin options page stops the server and starts a new one without restarting NINA (S1, `SelectedApiOption` setter). A port change takes effect through the same restart path via `UpdateDefaultPortCommand` and the options page. I did not trace that command fully.
- **Bind address:** all interfaces. v3 uses `new SimpleWServer(System.Net.IPAddress.Any, Port)` (S1, `API.cs`). v2 on `dev` used `http://*:{Port}`. The server is not localhost-only, so on a LAN anything can reach it unless auth is on.
- **Authentication (new in 3.0.0.0, S5):**
  - HTTP Basic, off by default (`UseAuth` = false). The default username is `admin` and the password is empty (S1).
  - If auth is enabled but the username or password is empty, the plugin disables auth and warns (S1, `API.cs`).
  - v3 controllers carry `[BasicAuth]`. The v3 event websocket closes anonymous connections with code 1008 when auth is on (S2, `EventWebSocket.OnClientConnectedAsync`). The doc says websockets also need Basic auth (S3, `WebsocketV3.md`).
  - `ControllerV2` on `v3` also has `[BasicAuth]` (S1/S2 grep).
  - The v2 websockets on the `v3` branch were not traced.
- **SSL:** optional (`UseSSL` = false by default), PKCS#12 certificate path plus password (S1). URLs become `https://` and `wss://`.
- **CORS:** `UseAccessControlHeader` defaults to true. v3 allows any origin, no credentials, methods `GET, POST, PUT, DELETE, OPTIONS` (S1, `UseCorsModule`). Release 3.0.0.2-b.3 was "Fixes CORS issues" (S5).
- **Telemetry:** `EnableTelemetry` defaults to true and calls `Server.ConfigureTelemetry(...)` on the SimpleW server (S1). I could not tell whether this sends anything off the machine (see "Not confirmed"). Jasno's own app has no telemetry in v1, and this setting is inside the plugin, not Jasno.
- **Privacy note:** the 3.0.0.0 release notes say auth is a good idea if the API is exposed because it exposes "private profile data (api keys, file paths, ...)" (S5).

## 2. Read-only endpoints Jasno could use

All paths below are v3, relative to `http://<host>:<port>/v3/api`. Errors return `{"Error": "<status name>", "Message": "..."}` (S5, S1 `HandleHttpException`). The v3 response wrapper (`Response`, `Success`, `StatusCode`) was removed: bodies are bare objects (S5).

### 2.1 Plugin / NINA version

- `GET /version` returns `{"Version":"3.0.0.4"}` (S2, `ControllerV3.GetVersion`: assembly version of the plugin).
- `GET /version/nina?friendly=bool` returns `{"Version": "<NINA version>"}` (S2).
- `GET /time` returns `{"Time": <local DateTime>}`. `GET /time/application-start` returns `{"Time": ...}`.
- v2 equivalents (S4): `GET /v2/api/version`, `/version/nina`, `/time`, `/application-start`. The v2 body is the old wrapper (`Response`, `Error`, `StatusCode`, `Success`, `Type`).

### 2.2 Active profile and filter list

- `GET /profile` returns the active `ProfileMeta`: `Id`, `LastUsed`, `Name`, `Description`, `Location`, `IsActive` (S2 `ProfileController.GetActiveProfileMeta`; fields per S3 schema `ProfileMeta`).
- `GET /profile/list` returns all profiles' metadata.
- **Filter list: use `GET /equipment/filterwheel`** (S2, `FilterWheelController.FilterWheelInfo` and `FilterWheelInfoResponse`).
  - The response is the NINA `FilterWheelInfo` fields (`Connected`, `Name`, `DisplayName`, `Description`, `DriverInfo`, `DriverVersion`, `DeviceId`, `IsMoving`, `SupportedActions`) plus `CurrentFilter` (`FilterData` or null) and `AvailableFilters` (list of `FilterData`).
  - `FilterData` fields: `Name`, `FocusOffset`, `Position`, `AutoFocusExposureTime`, `AutoFocusFilter`, `AutoFocusBinning`, `AutoFocusGain`, `AutoFocusOffset`.
  - `AvailableFilters` is built from `profile.FilterWheelSettings.FilterWheelFilters` of the active profile, not from the device. It is null if the profile has no filters.
  - In the code path there is no "connected" check for this GET, so the list should come back with the wheel disconnected (`Connected: false`). **This is inferred from code and not tested against a running NINA.**
- `GET /profile/settings` returns the whole active profile (`ProfileDTO`) but sets `FilterWheelSettings.FilterWheelFilters = null` (S2, `ProfileDTO.cs`). Do not use it for the filter list.
- v2 on `dev` (S4):
  - `GET /v2/api/equipment/filterwheel/info` returns only `{Name, Id}` per filter (position), with no focus offsets.
  - `GET /v2/api/equipment/filterwheel/filter-info?filterId=n` returns the full `FilterInfo` (including focus offset) but answers 409 "Filterwheel not connected" when the wheel is not connected. In v2 the full list with offsets needs the wheel connected, or `profile/show?active=true`.

### 2.3 Planning data: focal length, pixel size, sensor size, site, horizon

- **`GET /profile/settings`** returns profile settings. The v3 OpenAPI schema `ProfileInfo` (S3) lists:
  - `TelescopeSettings.FocalLength`, `FocalRatio`, `Name`
  - `CameraSettings.PixelSize` (plus about 50 other camera settings)
  - `AstrometrySettings.Latitude`, `Longitude`, `Elevation`, `HorizonFilePath`, `Site`, `Observer`, `Observatory`
- **Sensitive content:** the same response includes `PlateSolveSettings` with `AstrometryAPIKey` per the YAML (S3), and many file paths (`ImageFileSettings`, and others). **Jasno should treat this payload as sensitive: never log it and never copy it into the data repo.** I found no field-selection query parameter on this endpoint.
- **`GET /equipment/camera`** (connected camera only): `XSize`, `YSize`, `PixelSize` (microns), `Gain`, `Offset`, `BinX/BinY`, `CameraState`, `LastExposureStartTime` and more (S3 camera model, S2 `CameraInfoResponse`). If the camera is not connected the values are device-default, not profile data.
- **`GET /equipment/mount`** (connected mount only): `SiteLatitude`, `SiteLongitude`, `SiteElevation`, `Coordinates`, `Altitude`, `Azimuth`, `SideOfPier`, `TimeToMeridianFlip`, `AtPark`, `TrackingEnabled`, `Slewing`, `UTCDate`, `Connected` (S3 `MountInfo`; S2 `MountInfoResponse` adds `TrackingMode`). This is the driver's site, which can differ from the profile site.
- **`GET /equipment`** returns every device info object in one call (`Camera`, `Dome`, `FilterWheel`, `FlatDevice`, `Focuser`, `Guider`, `Mount`, `Rotator`, `SafetyMonitor`, `Switch`, `Weather`) (S2 `DeviceController.GetEquipmentBundleInfo`).
- **`GET /profile/horizon`** returns `{"Altitudes":[...],"Azimuths":[...]}`. Both arrays are empty when the profile has no custom horizon (S2 `HorizonResponse`). Horizon presence is therefore: arrays non-empty, or `AstrometrySettings.HorizonFilePath` non-empty.
- **Rotator:** `GET /equipment/rotator` exists. I did not read its fields.
- v2 equivalents (S4): `GET /v2/api/profile/show?active=true` (full profile, same sensitivity, includes `FilterWheelSettings` with the filter list), `GET /v2/api/profile/horizon`.

### 2.4 Image history (progress hours)

- **`GET /image/history?imageType=LIGHT&page=0&page-size=20`** (S2 `ImageController.GetImageHistory`, `Pager`).
  - `imageType` is one of `LIGHT`, `FLAT`, `BIAS`, `DARK`, `SNAPSHOT`.
  - `page` starts at 0 (default 0). `page-size` defaults to 20, and `-1` returns everything.
  - Out-of-range pages return `[]`.
  - If there are no images at all, the endpoint returns **404 "No images available"**, not an empty list.
- **Response item (`ImageResponse`):** `ExposureTime` (seconds), `ImageType`, `Filter`, `RmsText`, `Temperature`, `CameraName`, `TargetName`, `Gain`, `Offset`, `ExposureSave` (DateTime), `TelescopeName`, `FocalLength`, `StDev`, `Mean`, `Median`, `Min`, `Max`, `Stars`, `HFR`, `HFRStDev`, `IsBayered`, `BitDepth`, `Filename` (file name only, no folder).
- **Critical limit:** the history is an in-memory list filled by NINA's `ImageSaved` event while the plugin is loaded (S2 `ImageWatcher.history`). It is lost when NINA restarts. It holds no frames from earlier sessions, no RA/Dec, no rejected-frame flag, and no frame index. `ExposureSave` is `DateTime.Now` at the time the event is handled, not the exposure start.
- **Consequence for the issue "progress hours read directly from NINA":** summing `ExposureTime` for `ImageType == LIGHT` grouped by `TargetName` and `Filter` gives only the current NINA session. Hours across nights must come from Jasno's own accumulation (for example the ingest manifests or FITS headers), with NINA as a cross-check for tonight. Target names are whatever the sequence put in NINA metadata, so matching needs normalization.
- v2 (S4): `GET /v2/api/image-history?all=true` returns the same kind of in-memory list (`?count=true` returns the count, `?index=n` one item, `imageType=` filters). Fields include `Index`, `Date`, `Filename`, `TargetName`, `HFRStDev`, `Min`, `Max` (S6, S4 changelog 2.2.11.0 and 2.2.13.0).

## 3. Sequence endpoints (v3)

| Method and path | Effect on NINA | Notes (S2 `SequenceController`) |
|---|---|---|
| `GET /sequence` | read | Live tree serialized by the plugin. Items carry `IsContainer`, `Status`, `Items`, `Conditions`, `Triggers`, `ErrorBehavior`, `Attempts`. |
| `GET /sequence?base=true` | read (writes a temp file) | Calls NINA's own `SaveContainer` to a temp file `sequence.json` in the plugin temp folder, reads it, deletes it. |
| `GET /sequence/available` | read | Names (without `.json`, with sub-folders, relative to `SequenceSettings.DefaultSequenceFolder`). |
| `GET /sequence/running-items` | read | 409 if sequencer not initialized. |
| `GET /sequence/target` | read | One `SequenceTarget` per DSO container. |
| `PUT /sequence?name=<n>` | **write** | Replaces the loaded advanced sequence. Reads `<DefaultSequenceFolder>/<n>.json`. 409 if running or not initialized. |
| `PUT /sequence` with JSON body | **write** | Intended to load JSON from the body. See the bug note below. |
| `PATCH /sequence` | **write** | Edits a value by path (`PathDescription`, `Value`), by reflection. |
| `PATCH /sequence/target?target=<i>` | **write** | Changes target name, coordinates or position angle. |
| `POST /sequence/start?validate=bool` | **write, starts imaging and hardware actions** | Code calls `StartAdvancedSequence(!validate)`. With the default `validate=false` this passes skip-validation = true, so validation is skipped unless the caller sets `validate=true`. |
| `POST /sequence/stop` | **write** | Cancels the running sequence. |
| `POST /sequence/reset` | **write** | `ResetAll()` clears progress counters. |
| `POST /sequence/skip` | **write** | Body `{SkipType: SkipCurrentItems / SkipToImaging / SkipToEnd}`. Only while running. |

- **Load from JSON:** yes in intent. The comment in code says "Loads the sequence either from a file (if name is provided) or from the request body", and the YAML says `name` is `required: false` (S3). The body may be a root container or a single DSO container, which is wrapped into a full sequence. Parsing uses NINA's `SequenceJsonConverter`, so the body must be NINA's saved-file JSON format.
- **Probable bug in 3.0.0.4:** the code declares `new QueryParameter<string>("name", string.Empty, true)`, where the third argument is `required = true`. `QueryParameter.Evaluate` throws `ParameterMissing` when a required parameter is absent (S2 `HttpUtility.cs`). By reading the code, a body-only `PUT /sequence` would return 400. I have **not** run it. Treat body upload as unconfirmed on v3, and keep the v2 `POST /v2/api/sequence/load` path in mind.
- **Is `GET /sequence/?base=true` the saved-file format?** The YAML description says it is "the format you get when saving the sequence to the disk" and can be edited and loaded back (S3). The code uses NINA's own `SaveContainer`, which supports that claim. Without `base=true` the output is the plugin's own serialization, not the saved-file format. I did not diff real output.
- v2 on `dev` (S4): every v2 endpoint is HTTP GET, including writes.
  - `GET /v2/api/sequence/json` returns a list of hashtables (`GlobalTriggers` first, then a recursive item list). This is a custom shape, not the saved-file format.
  - `POST /v2/api/sequence/load` takes saved-format JSON in the body and casts it to a root container. It fails for a bare DSO container.
  - `GET /v2/api/sequence/load?sequenceName=`, `/sequence/start?skipValidation=`, `/sequence/stop`, `/sequence/reset`, `/sequence/skip`, `/sequence/edit`, `/sequence/set-target` all change state through GET.
  - `GET /v2/api/sequence/state` is a read-only detailed state (S4 changelog 2.2.0.0).

## 4. Websocket events

- **v3 URL:** `ws://<host>:<port>/v3/ws/events` (`wss://` with SSL; Basic auth if enabled) (S3 `WebsocketV3.md`, S2).
- **Server message:** `{"Event":"<Name>","Data":{...}}`. `Data` is optional. The channel is not serialized (`[JsonIgnore]`).
- **Client messages:** `{"Action":"Subscribe|Unsubscribe|AvailableChannels|SubscribedChannels","RequestId":"<id>","Data":["Sequence","Image"]}`. Both `Action` and `RequestId` are required. The reply echoes `Action` and `RequestId` with `Data` (S2 `EventWebSocket`).
- **Channels:** 21 in total. A new client is subscribed to all except the eleven `<Device>InfoUpdate` channels (S2 `ClientConfiguration`).
- Events are sent only while at least one client is connected. Events stored through `SubmitAndStoreEvent` are also kept for `GET /events?page=&page-size=` (S2 `EventWatcher`, `ControllerV3.GetEventHistory`). `ImageSaved` is sent with `SubmitEvent` only, so it is not kept in that history (S2 `ImageWatcher`).

Events relevant to a live sequence:

| Event | Channel | Data |
|---|---|---|
| `ImageSaved` | `Image` | Full `ImageResponse` (section 2.4): `ExposureTime`, `Filter`, `TargetName`, `ImageType`, `HFR`, `Stars`, `Filename`, `ExposureSave`, and others |
| `SequenceStarted` | `Sequence` | none |
| `SequenceFinished` | `Sequence` | none |
| `SequenceEntityFailed` | `Sequence` | `Entity`, `Error` |
| `SequenceCustomEvent` | `Sequence` | string set by the plugin's "Send WebSocket Event" instruction |
| `CameraExposureStarted` / `CameraExposureEnded` | `Equipment` | none (added in 3.0.0.4-b.5; the b.5 release note says "Camera channel", but code leaves the default `Equipment` channel; the docs table omits them) |
| `FilterwheelFilterChanged` | `Equipment` | `From`, `To` (`FilterData`) |
| `MountSlewed`, `MountFlipStarted`, `MountFlipFinished`, `MountParked`, `MountUnparked` | `Equipment` | `From`/`To` or `TargetCoordinates`, `Success` |
| `AutofocusStarted`, `AutofocusEnded` | `Autofocus` | `Filter`, `Timestamp`, `Temperature`, `Position` on end |
| `ProfileChanged`, `ProfileAdded`, `ProfileRemoved` | `Profile` | `ProfileMeta` |
| `ProcessStarted`, `ProcessFinished` | `Process` | `ProcessId` |
| `TsWaitStarted`, `TsNewtargetStarted`, `TsTargetStarted`, `TsTargetComplete`, `TsContainerStopped` | `TargetScheduler` | Target Scheduler plugin payload (see its pub-sub docs). Only if that plugin is used. |

- **No event for target change in NINA's own advanced sequencer.** The target comes from `ImageSaved.TargetName`, or by polling `GET /sequence/target` and `GET /sequence/running-items`.
- **v2:** `ws://<host>:<port>/v2/socket` with the old envelope `{"Response":{"Event":"IMAGE-SAVE","ImageStatistics":{...}},"Error":"","StatusCode":200,"Success":true,"Type":"Socket"}` (S6). Event names there are upper-case with dashes (`IMAGE-SAVE`, `SEQUENCE-STARTING`, `SEQUENCE-FINISHED`, `FILTERWHEEL-CONNECTED`, ...). The wiki page header still says 2.2.13.0, so it may lag behind 2.2.15.x.
- **Mount control websocket:** `/v3/ws/mount-control` (and `/v2/mount`) accept axis-move commands. Jasno must not connect to them.

## 5. Beta / unstable status, changes, minimum NINA version

- **All 3.0.0.x releases are GitHub prereleases** (S5):
  - b.1 (3.0.0.0, 2026-06-16): the v3 API introduced; SimpleW web server; Basic auth and SSL; process model (`ProcessId`); channels on the event websocket. In the v2 API, base64 image support was removed.
  - b.2 (3.0.0.1, 2026-06-17): "Fixed Connection and disconnection".
  - b.3 (3.0.0.2, 2026-06-26): CORS fixes.
  - b.4 (3.0.0.3, 2026-08-04): updated NINA dependencies; "Removed RAW converter options".
  - b.5 (3.0.0.4, 2026-10-17): `LastExposureStartTime` in camera info; `CameraExposureStarted` and `CameraExposureEnded` events.
- `Changelog.md` on `v3` lists "3.0.0.0" as a normal entry, but the releases are marked as betas. It covers only fully released versions by its own header.
- **Breaking changes relative to v2** (S5): the response wrapper is gone; HTTP verbs are used properly (v2 used GET for everything); sequence containers use `IsContainer: true`; image history is paged. The README versioning section says breaking changes bump the second number.
- **Self-declared incomplete in source (v3 branch):**
  - `V3Api.cs` has a TODO listing "Networked filterwheel" and "Networked rotator" as missing.
  - `SequenceController.GetSequence` is marked `// TODO: Improve`.
  - `WebsocketV3.md` has "TODO" for the `TppaAlignmentError` payload.
- **Stable fallback:** 2.2.15.2 (2026-06-21) is the last non-beta release. v2 releases before 2.2.0.0 had breaking changes, and `sequence/edit` was labelled **experimental** (S4 changelog 2.2.0.0).
- **Minimum NINA version:**
  - 3.0.0.x on `v3`: `MinimumApplicationVersion` = `3.3.0.1066` (S1 `AssemblyInfo.cs`).
  - 2.2.15.2 on `dev`: `3.2.0.9001` (S4 `AssemblyInfo.cs`; raised to NINA 3.2 in 2.2.12.0 per the changelog).
  - I did not check the `.csproj` package versions on `v3`.

## 6. Safety: calls Jasno must never make during a planning read

Rule for Jasno: use an allowlist of exact method and path pairs (the table in section 7), never a verb-based rule.

- **Do not trust HTTP verbs on v2.** Every v2 route in the files I read is `HttpVerbs.Get`, including `sequence/start`, `sequence/stop`, `sequence/reset`, `sequence/load`, `sequence/edit`, `profile/switch`, `profile/change-value`, `equipment/filterwheel/change-filter`, `add-filter`, `remove-filter`. On v3 reads are GET and changes use POST, PUT, PATCH or DELETE. The v3 YAML still lists some GET routes that the code serves as POST (for example dome `home`, guider `connect`), so a GET-only filter is not proof of safety.
- **Hardware motion or power on v3** (S2, S3 YAML):
  - Mount: `POST /equipment/mount/home`, `park`, `unpark`, `flip`, `slew`; `PATCH /equipment/mount/tracking`, `park` (sets the park position), `sync`. Only `POST /equipment/mount/slew/stop` is a stop.
  - Camera: `POST /equipment/camera/cool`, `warm`, `capture`, `abort-exposure`; `PUT /equipment/camera/dew-heater`, `binning`, `usb-limit`, `readout*`.
  - Filter wheel: `PUT /equipment/filterwheel/filter?position=n` moves the wheel. `POST` and `DELETE /equipment/filterwheel/filter` edit the profile's filter list.
  - Focuser: `POST /equipment/focuser/move`, `auto-focus`; `PATCH /equipment/focuser/temp-comp`.
  - Rotator: `POST /equipment/rotator/move`; `PATCH /equipment/rotator/sync`.
  - Dome: `POST /equipment/dome/shutter/open`, `shutter/close`, `slew`, `park`, `home`, `sync`, `stop-movement`; `PUT /equipment/dome/follow`; `PATCH /equipment/dome/park`.
  - Flat device: `PATCH /equipment/flatdevice/light`, `brightness`; `POST .../cover/open`, `cover/close`.
  - Switch: `PATCH /equipment/switch` (can toggle power outputs).
  - Guider: `POST /equipment/guider/guiding/start`, `stop`, `dither`; `DELETE .../guiding/calibration`.
  - Other motion or exposure routines: `POST /flats/*`, `POST /tppa/*`, `POST /livestack/start|stop`.
  - Every device: `POST /equipment/{device}/connect`, `disconnect`, `rescan`, and `POST /equipment/{device}/action` (runs an arbitrary driver action).
- **State changes in NINA:** `PUT /profile` (switch profile; may drop device connections), `POST /profile` (create), `POST /profile/clone`, `DELETE /profile`, `PATCH /profile/settings`, all sequence writes in section 3, `PATCH /framing`, `PUT /application/tab`, `DELETE /process/{id}` (aborts a running process), `DELETE /equipment/camera/capture/{id}`, `PATCH /image/{index}/prefix` (renames a file on disk).
- **Reads with side effects to avoid:** `GET /sequence?base=true` writes and deletes a temp file. `GET /application/screenshot` captures NINA's window. `GET /application/log` returns log text. `GET /profile/settings` and v2 `profile/show?active=true` return secrets (section 2.3). `GET /image/{index}/solve` and `/image/solve` run plate solving; plate solving and image routes have a body or load an image and do real work.
- **Websockets:** never connect to `/v3/ws/mount-control` or `/v2/mount`.

## 7. Summary table

Paths are v3 under `/v3/api` unless noted. "R" means read, "W" means writes NINA state or hardware.

| Purpose | Method + path | R/W | Response fields |
|---|---|---|---|
| Plugin version | `GET /version` | R | `Version` |
| NINA version | `GET /version/nina?friendly=` | R | `Version` |
| Active profile meta | `GET /profile` | R | `Id`, `Name`, `Description`, `Location`, `LastUsed`, `IsActive` |
| Filter list (name, position, focus offset) | `GET /equipment/filterwheel` | R | `Connected`, `CurrentFilter`, `AvailableFilters[]` = `Name`, `Position`, `FocusOffset`, `AutoFocus*` |
| Focal length, pixel size, site lat/lon/elevation, horizon file | `GET /profile/settings` | R, but contains secrets | `TelescopeSettings.FocalLength`, `CameraSettings.PixelSize`, `AstrometrySettings.Latitude/Longitude/Elevation/HorizonFilePath` |
| Horizon profile | `GET /profile/horizon` | R | `Altitudes[]`, `Azimuths[]` |
| Camera sensor size and pixel size (connected) | `GET /equipment/camera` | R | `XSize`, `YSize`, `PixelSize`, `Connected`, `LastExposureStartTime` |
| Mount site and state (connected) | `GET /equipment/mount` | R | `SiteLatitude`, `SiteLongitude`, `SiteElevation`, `Altitude`, `Azimuth`, `AtPark`, `Slewing` |
| All device infos in one call | `GET /equipment` | R | one object per device |
| Captured frames (session only) | `GET /image/history?imageType=LIGHT&page=&page-size=` | R | `ExposureTime`, `Filter`, `TargetName`, `ImageType`, `ExposureSave`, `Filename`, `HFR`, `Stars` |
| Current sequence tree | `GET /sequence` | R | tree with `Name`, `IsContainer`, `Status`, `Items[]` |
| Sequence in saved-file format | `GET /sequence?base=true` | R (temp file) | NINA sequence JSON |
| Saved sequence names | `GET /sequence/available` | R | string array |
| Targets in loaded sequence | `GET /sequence/target` | R | `SequenceTarget[]` |
| Running items | `GET /sequence/running-items` | R | item array |
| Load saved sequence by name | `PUT /sequence?name=` | W | `StringResponse` |
| Load sequence from body | `PUT /sequence` (body) | W, unconfirmed | `StringResponse` |
| Start / stop / reset / skip | `POST /sequence/start`, `stop`, `reset`, `skip` | W | `StringResponse` |
| Event history | `GET /events?page=&page-size=` | R | `Event`, `Data`, `Timestamp` |
| Live events | `WS /v3/ws/events` | R | `Event`, `Data` |
| v2 filter list (fallback) | `GET /v2/api/equipment/filterwheel/info` | R | `Name`, `Id` per filter |
| v2 full profile (fallback) | `GET /v2/api/profile/show?active=true` | R, secrets | same profile blocks |
| v2 image history (fallback) | `GET /v2/api/image-history?all=true` | R | image stats incl. `TargetName`, `Filename` |
| v2 live events (fallback) | `WS /v2/socket` | R | `Response.Event` (`IMAGE-SAVE`, `SEQUENCE-STARTING`, `SEQUENCE-FINISHED`) |

## 8. Not confirmed

- Whether `GET /equipment/filterwheel` returns `AvailableFilters` with the wheel disconnected. The code path has no connected check, but I did not run it.
- Whether body-only `PUT /sequence` works on 3.0.0.4. The code appears to require `name`, the YAML says it is optional.
- The exact JSON of `GET /sequence` and `GET /sequence?base=true` on a real sequence, and whether the `base=true` output matches a file saved by NINA byte for byte in structure.
- The rotator, focuser and safety-monitor info fields, and the `LivestackImageInfo` and `SequenceTarget` shapes. Not read.
- The v3 YAML (S3) is stale or wrong for `CameraInfo` and `FWInfo` (still `{Response: object}`), dome `home` (YAML GET, code POST) and guider `connect` (YAML GET). Field lists for camera and filter wheel come from code and the other YAML sections.
- Whether `EnableTelemetry` sends data off the machine. Only the SimpleW `ConfigureTelemetry` call was seen.
- Whether the v2 websockets on the `v3` branch honour Basic auth.
- Whether the 3.0.0.4-b.5 release binary was built from `v3` head `0b79cbb` or from the tagged commit `353a853`.
- Whether a rejected frame (deleted in NINA's image history) is ever removed from the plugin's history. No code path found that removes entries.
- Rendered API docs at the GitHub Pages URLs. They are a JS shell I could not read, so nothing here is based on the rendered site.

## Verified on the owner's NINA (2026-10-21)

NINA 3.2.0.9001 with Advanced API 2.2.15.2 (the v2 line), server on port 1888, listening on all interfaces, no credentials needed. Read-only calls made, nothing else:

| Call | Result |
|---|---|
| `GET /v2/api/version` | `2.2.15.2` |
| `GET /v2/api/time` | the PC's local time with offset |
| `GET /v2/api/equipment/filterwheel/info` | works with the wheel **not connected**: `AvailableFilters` = IR Cut 0, L-Pro 1, L-Extreme 2, Empty 3 (name and id only, no focus offsets) |
| `GET /v2/api/profile/show?active=true` | the full profile; `FilterWheelSettings.FilterWheelFilters` has name, position and focus offset. Also holds planning data (focal length, pixel size, latitude, longitude) and secrets, so it must not be logged or stored |
| `GET /v2/api/profile/horizon` | empty `Altitudes` and `Azimuths` (the profile has no horizon file) |
| `GET /v2/api/image-history?count=true` | `0` (the history is in memory and starts empty after a NINA restart) |
| `GET /v2/api/sequence/state` and `/sequence/json` | the three empty area containers with `Status` `CREATED` |

Every v2 route is a GET, including the ones that change state, so Jasno must use an exact allowlist of paths, never a verb rule. The allowlist for planning reads is the table above (without `profile/show` unless the secrets are dropped at once).
