# End-to-end check of the updater (#447, docs/releasing.md) with two local builds and a fake release server on 127.0.0.1.
#   powershell -File tools/publish.ps1 -NoSmoke -Version 0.1.0
#   powershell -File tools/publish.ps1 -NoSmoke -Version 0.1.1
#   powershell -File tools/update-e2e.ps1 -Old 0.1.0 -New 0.1.1 -Work <empty scratch folder>
# Run 1 (wrong checksum): 0.1.0 offers 0.1.1, Update now refuses the download and the folder is unchanged.
# Run 2: Update now downloads, checks, swaps and restarts into 0.1.1. The data folder and its settings must come through, and
# <folder>.previous must hold 0.1.0.
# Run 3 (#481): a file of the user's in the app folder. Update now refuses, names the file, and nothing is moved.
# Buttons are pressed through UI Automation (InvokePattern): no mouse and no keys, so other windows are not disturbed.
# The Asterly windows it opens show on the desktop. ASTERLY_LOCAL_FOLDER puts what is otherwise in %LOCALAPPDATA%\Asterly into the work
# folder, so this PC's own settings play no part: the catalogue is the shipped one, which the swap replaces with the app.
param(
    [Parameter(Mandatory)][string]$Old,
    [Parameter(Mandatory)][string]$New,
    [Parameter(Mandatory)][string]$Work,
    [int]$Port = 8765
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$ua = [System.Windows.Automation.AutomationElement]

$app = Join-Path $Work "Asterly"
$data = Join-Path $Work "data"
$local = Join-Path $Work "local"
$zipNew = Join-Path $root "artifacts/Asterly-$New-win-x64.zip"
foreach ($zip in @((Join-Path $root "artifacts/Asterly-$Old-win-x64.zip"), $zipNew)) {
    if (-not (Test-Path $zip)) { throw "Missing $zip; run tools/publish.ps1 -NoSmoke -Version <version> first" }
}

function Fresh {
    foreach ($f in @($app, "$app.previous", "$app.update", $data, $local)) { if (Test-Path $f) { Remove-Item -Recurse -Force $f } }
    Expand-Archive -Path (Join-Path $root "artifacts/Asterly-$Old-win-x64.zip") -DestinationPath $Work   # the zip's one folder is $app
    New-Item -ItemType Directory -Force $data | Out-Null
    Copy-Item -Recurse -Path (Join-Path $root "data-samples/*") -Destination $data
    # The forecast off, so the first plan asks no weather service; checking for updates stays on (its default).
    '{ "settingsVersion": 2, "weatherOnStart": false, "seeingOnStart": false, "modelsOnStart": false, "e2eMarker": "kept" }' |
        Set-Content -Encoding ascii (Join-Path $data "app-settings.json")
}

function Server([switch]$Bad) {
    $serverArgs = @((Join-Path $root "tools/fake-release-server.py"), $zipNew, "--port", $Port)
    if ($Bad) { $serverArgs += "--bad-checksum" }
    $log = Join-Path $Work ("server-" + ($(if ($Bad) { "bad" } else { "good" })) + ".log")
    Start-Process python -ArgumentList (@("-I") + $serverArgs) -NoNewWindow -PassThru -RedirectStandardOutput $log
}

function AsterlyProcesses { Get-Process -Name Asterly -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq (Join-Path $app "Asterly.exe") } }

function Find([int]$processId, [string]$name, [int]$seconds = 90) {
    $condition = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition($ua::ProcessIdProperty, $processId)),
        (New-Object System.Windows.Automation.PropertyCondition($ua::NameProperty, $name)))
    for ($i = 0; $i -lt $seconds * 2; $i++) {
        $found = $ua::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
        if ($found -and -not $found.Current.IsOffscreen) { return $found }
        Start-Sleep -Milliseconds 500
    }
    throw "'$name' did not show in process $processId within $seconds s"
}

function Press($element) {
    $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function StartOld {
    $env:ASTERLY_UPDATE_API = "http://127.0.0.1:$Port/"
    $env:ASTERLY_LOCAL_FOLDER = $local
    try { Start-Process (Join-Path $app "Asterly.exe") -ArgumentList '--data', "`"$data`"" -WorkingDirectory $app -PassThru }
    finally { Remove-Item Env:ASTERLY_UPDATE_API, Env:ASTERLY_LOCAL_FOLDER }
}

$version = { param($folder) (Get-Item (Join-Path $folder "Planner.App.dll")).VersionInfo.ProductVersion.Split('+')[0] }

# --- Run 1: a wrong checksum ---
Fresh
$server = Server -Bad
try {
    $asterly = StartOld
    Press (Find $asterly.Id "Update now")
    Find $asterly.Id "Asterly $New was not installed" | Out-Null
    $why = $ua::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition($ua::AutomationIdProperty, "UpdatePromptMessage"))).Current.Name
    if ($why -notmatch "does not match its checksum") { throw "Run 1: the message was '$why'" }
    if ((& $version $app) -ne $Old) { throw "Run 1: the app folder changed" }
    if ((Test-Path "$app.update") -or (Test-Path "$app.previous")) { throw "Run 1: the download was not cleaned up" }
    "Run 1 passed: $why"
    $asterly.CloseMainWindow() | Out-Null
    $asterly.WaitForExit(30000) | Out-Null
} finally {
    Stop-Process -Id $server.Id -ErrorAction SilentlyContinue
}

# --- Run 2: the update goes through ---
Fresh
$dataBefore = Get-ChildItem -Recurse -File $data | Where-Object Name -ne "app-settings.json" | Get-FileHash | ForEach-Object { "$($_.Hash) $($_.Path)" }
$server = Server
try {
    $asterly = StartOld
    Press (Find $asterly.Id "Update now")
    if (-not $asterly.WaitForExit(120000)) { throw "Run 2: Asterly $Old did not exit" }
    $restarted = $null
    for ($i = 0; $i -lt 120 -and -not $restarted; $i++) { Start-Sleep -Milliseconds 500; $restarted = AsterlyProcesses | Select-Object -First 1 }
    if (-not $restarted) { throw "Run 2: no Asterly started from $app after the swap" }
    Find $restarted.Id "Asterly is updated to $New" | Out-Null
    if ((& $version $app) -ne $New) { throw "Run 2: $app holds $(& $version $app), not $New" }
    if ((& $version "$app.previous") -ne $Old) { throw "Run 2: $app.previous does not hold $Old" }
    if (Test-Path "$app.update") { throw "Run 2: $app.update was left behind" }
    $dataAfter = Get-ChildItem -Recurse -File $data | Where-Object Name -ne "app-settings.json" | Get-FileHash | ForEach-Object { "$($_.Hash) $($_.Path)" }
    if (Compare-Object $dataBefore $dataAfter) { throw "Run 2: the data folder changed" }
    $settings = Get-Content -Raw (Join-Path $data "app-settings.json") | ConvertFrom-Json
    if ($settings.e2eMarker -ne "kept" -or $settings.latestKnownVersion -ne $New) { throw "Run 2: the settings were not kept" }
    $commandLine = (Get-CimInstance Win32_Process -Filter "ProcessId = $($restarted.Id)").CommandLine
    if ($commandLine -notlike "*--data*") { throw "Run 2: the new Asterly lost its arguments ($commandLine)" }
    "Run 2 passed: $app holds $New, $app.previous holds $Old, the data folder is unchanged, the settings kept, started as: $commandLine"
    $restarted.CloseMainWindow() | Out-Null
    $restarted.WaitForExit(30000) | Out-Null
} finally {
    Stop-Process -Id $server.Id -ErrorAction SilentlyContinue
}
Get-Content (Join-Path $local "update.log") -Tail 8

# --- Run 3: a file that is not Asterly's ---
Fresh
$mine = Join-Path $app "holiday.jpg"
Set-Content -Encoding ascii $mine "mine"
$server = Server
try {
    $asterly = StartOld
    Press (Find $asterly.Id "Update now")
    Find $asterly.Id "Asterly $New was not installed" | Out-Null
    $why = $ua::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        (New-Object System.Windows.Automation.PropertyCondition($ua::AutomationIdProperty, "UpdatePromptMessage"))).Current.Name
    if ($why -notmatch "holiday.jpg") { throw "Run 3: the message was '$why'" }
    if ((& $version $app) -ne $Old -or (Get-Content $mine) -ne "mine") { throw "Run 3: the app folder changed" }
    if ((Test-Path "$app.update") -or (Test-Path "$app.previous")) { throw "Run 3: a folder was made beside the app" }
    "Run 3 passed: $why"
    $asterly.CloseMainWindow() | Out-Null
    $asterly.WaitForExit(30000) | Out-Null
} finally {
    Stop-Process -Id $server.Id -ErrorAction SilentlyContinue
}

