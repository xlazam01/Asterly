# Publishes Asterly as a self-contained Windows build and zips it (#72, docs/releasing.md).
#   powershell -File tools/publish.ps1              publish, zip, then a new user's first start on that zip (tools/first-start-e2e.ps1)
#   powershell -File tools/publish.ps1 -NoSmoke     skip that check (no window is opened)
#   powershell -File tools/publish.ps1 -Version 0.1.1-test   another version than the csproj's (for an updater test, #447)
# The zip lands in artifacts/ as Asterly-<version>-win-x64.zip, with Asterly-<version>-win-x64.zip.sha256 beside it; a release tagged
# v<version> attaches both (docs/releasing.md). It holds the app, the OpenNGC catalogue, the licences and a README; the sample data stays
# outside it.
param(
    [switch]$NoSmoke,
    [string]$Version
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

# PowerShell names are case-insensitive: the -Version parameter and $version are one variable, so the parameter is read first.
$override = $Version
$versionArgs = @()
if ($override) {
    $version = $override
    $versionArgs = @("-p:Version=$override")
}
else {
    [xml]$project = Get-Content "src/Planner.App/Planner.App.csproj"
    $version = ($project.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
    if (-not $version) { throw "No <Version> in src/Planner.App/Planner.App.csproj" }
}

$name = "Asterly-$version-win-x64"
# The zip holds one folder, Asterly, so unzipping it straight into Downloads does not mix its files with the user's (#481).
$build = Join-Path $root "artifacts/publish/$name"
$out = Join-Path $build "Asterly"
$zip = Join-Path $root "artifacts/$name.zip"
$sha = "$zip.sha256"
if (Test-Path $build) { Remove-Item -Recurse -Force $build }
if (Test-Path $zip) { Remove-Item -Force $zip }
if (Test-Path $sha) { Remove-Item -Force $sha }

# Self-contained (the .NET runtime is in the folder, so no SDK or runtime is needed on the PC), one folder, not a single file.
# No trimming: Avalonia's compiled bindings and the JSON readers use reflection, and a trimmed build would fail at run time.
Write-Host "Publishing Asterly $version to $out"
dotnet publish src/Planner.App/Planner.App.csproj --configuration Release --runtime win-x64 --self-contained true `
    -p:PublishSingleFile=false -p:PublishTrimmed=false -p:DebugType=none @versionArgs --output $out
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

# The fonts are embedded in the app; their licences travel with it, with the list of third-party material.
$licences = Join-Path $out "licences"
New-Item -ItemType Directory -Force $licences | Out-Null
Copy-Item "src/Planner.App/Assets/Fonts/OFL-*.txt" $licences
Copy-Item "docs/third-party.md" (Join-Path $licences "third-party.md")
# The libraries: their list with versions and sources, and every licence text. Stops when a library that ships has none.
& (Join-Path $PSScriptRoot "licences.ps1") -App $out
# Asterly itself is GPL-3.0-or-later (docs/adr/0015): the licence text goes with every binary.
Copy-Item "LICENSE" (Join-Path $out "LICENSE.txt")

# The star catalogue beside the exe, where Asterly looks first (PlanService.ShippedCatalogueFolder): OpenNGC with its licence and
# attribution, and Asterly's own corrections one folder up. The parts catalogue is inside the app already.
$catalogue = Join-Path $out "catalogue"
New-Item -ItemType Directory -Force $catalogue | Out-Null
Copy-Item "catalogue/*.csv" $catalogue
Copy-Item -Recurse "catalogue/openngc" $catalogue

@"
Asterly $version for Windows (x64)

Start Asterly.exe, or Planner.App.exe, in this folder. Nothing needs installing: the .NET runtime is included.
Windows warns about an unknown publisher, because the app is not signed: choose "More info", then "Run anyway".

What to try first: https://github.com/xlazam01/Asterly/blob/main/docs/try-v1.md
Report a problem: https://github.com/xlazam01/Asterly/issues/new/choose (public, so leave out coordinates, addresses and passwords)

Data folder: Asterly reads your Sites, Rigs and Projects from a data folder, by default Documents\Asterly; the first start wizard sets
it, or start Asterly with --data <folder>. Keep it, and every other file of yours, outside this folder: an update replaces this folder
as a whole, so it does not run while the folder holds a file that is not on Asterly's list (asterly-files.txt). Example files are in
data-samples/ of the Asterly repository.

Updates: once its window is open, Asterly asks GitHub for a newer release (Settings > Basic > Updates turns this off) and offers to
install it. The previous version is kept next to this folder, as <folder>.previous, for one rollback.

Catalogue: the OpenNGC star catalogue is in the catalogue folder and is found by itself. An update replaces that folder too, so keep
a catalogue of your own elsewhere and set it in Settings > Basic > Catalogue folder.

NINA: the export uses the simple template in the nina folder until you have one of your own. Try the sequence with NINA's simulators first.

Licence: Asterly is free software under the GNU General Public License, version 3 or later (LICENSE.txt). The source is at
https://github.com/xlazam01/Asterly. The OpenNGC catalogue by Mattia Verga is CC BY-SA 4.0 (catalogue\openngc). Third-party material and its licences: see the licences folder;
licences\libraries.txt lists every library with its version, licence and source.
"@ | Set-Content -Encoding utf8 (Join-Path $out "README.txt")

# The simple NINA template comes with the build (Planner.Data.csproj); without it a new user cannot export.
if (-not (Test-Path (Join-Path $out "nina/simple.template.json"))) { throw "nina/simple.template.json is missing from the build" }

# A friendlier name for the exe, next to the one the build makes.
Copy-Item (Join-Path $out "Planner.App.exe") (Join-Path $out "Asterly.exe")

# The list of Asterly's own files (Planner.Core.AppFiles): the updater swaps or deletes a folder only when it holds nothing else. Written last.
$list = "asterly-files.txt"
$files = @(Get-ChildItem -Recurse -File -Force $out | ForEach-Object { $_.FullName.Substring($out.Length + 1).Replace([char]92, [char]47) }) + $list | Sort-Object
[System.IO.File]::WriteAllLines((Join-Path $out $list), [string[]]$files)

Compress-Archive -Path $out -DestinationPath $zip

# A zip that differs from its list could be installed once and never updated, so it is not released.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::OpenRead($zip)
try { $zipped = @($archive.Entries | ForEach-Object { $_.FullName.Replace([char]92, [char]47) } | Where-Object { -not $_.EndsWith("/") }) }
finally { $archive.Dispose() }
$difference = Compare-Object @($files | ForEach-Object { "Asterly/$_" }) $zipped
if ($difference) { Remove-Item -Force $zip; throw "The zip and $list differ: $(($difference | Select-Object -First 5 | ForEach-Object { $_.InputObject }) -join ', ')" }
$size = [math]::Round((Get-Item $zip).Length / 1MB, 1)
Write-Host "Wrote $zip ($size MB)"

if (-not $NoSmoke) {
    # The zip itself is checked, not the folder it was made from. A zip that fails is removed, so it cannot be released by mistake.
    try { & (Join-Path $PSScriptRoot "first-start-e2e.ps1") -Zip $zip }
    catch { Remove-Item -Force $zip; throw "The first start failed, so $zip was removed: $_" }
}

# The checksum the updater checks the download against (#447), in sha256sum's form: "<hex>  <file name>".
$hash = (Get-FileHash -Algorithm SHA256 $zip).Hash.ToLowerInvariant()
Set-Content -Encoding ascii -Path $sha -Value "$hash  $name.zip"
Write-Host "Wrote $sha"
