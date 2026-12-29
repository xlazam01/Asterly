# Releasing Asterly

The updater (#447, `docs/adr/0013-updater-asks-github-releases-and-swaps-the-folder.md`) finds a release by its tag and its two
assets, so every release follows these steps:

1. Set `<Version>` in `src/Planner.App/Planner.App.csproj` (semver, for example `0.2.0`). A pre-release has a suffix (`0.3.0-beta.1`).
   Mark it as a pre-release on GitHub too. Only users who tick "Include pre-releases" are offered it.
2. Run `powershell -File tools/publish.ps1`. It writes `artifacts/Asterly-<version>-win-x64.zip` and
   `artifacts/Asterly-<version>-win-x64.zip.sha256`, in sha256sum's form: `<hex>  <file name>`. It then runs
   `tools/first-start-e2e.ps1` on the zip: a new user's first start through the wizard to the main window, with none of this PC's
   settings (`ASTERLY_LOCAL_FOLDER`). A zip that fails is removed.
3. Create the GitHub release with the tag `v<version>`, a few lines of release notes (the first eight lines show in the app's question),
   and both files attached under exactly those names. A release without the `.sha256` file is offered with its page only, never
   installed. The app is not signed, so Windows warns about an unknown publisher at the first start. Say so in the notes, with the way
   past it: **More info**, then **Run anyway**. The zip's `README.txt` and the README say the same.

The zip holds one folder, `Asterly`, with `Asterly.exe`, `Planner.App.exe`, the runtime, `catalogue/`, `licences/`, `README.txt` and
`asterly-files.txt`, the list of all these files. The updater moves or deletes a folder only when it holds nothing that is not on its
list (#481), and refuses a release whose files and list differ, so never add a file to a finished zip. `tools/publish.ps1` checks both
the zip and, after the first start, that Asterly wrote nothing into its own folder. The updater also checks that `Asterly.exe` (or the exe
Asterly was started as) is in the zip before it swaps.

## Checking an update locally

Tests never call GitHub. An end-to-end check of the swap uses two local builds and a fake release server on loopback:

```
powershell -File tools/publish.ps1 -NoSmoke -Version 0.1.0
powershell -File tools/publish.ps1 -NoSmoke -Version 0.1.1
```

Then run `powershell -File tools/update-e2e.ps1 -Old 0.1.0 -New 0.1.1 -Work <empty scratch folder>`: a wrong checksum, an update that goes
through, and an app folder with a file of the user's in it. By hand: serve the 0.1.1 zip and its `.sha256` from a server bound to 127.0.0.1. Start the unzipped 0.1.0 with
`ASTERLY_UPDATE_API=http://127.0.0.1:<port>/` set. The variable is honoured only for a loopback `http` address, so it can never point the
updater at another host. Answer `/repos/xlazam01/Asterly/releases/latest` with a release whose asset links point at that server.
