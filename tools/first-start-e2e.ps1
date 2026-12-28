# A new user's first start, on the zip as it is released: unzips it, starts Asterly.exe with nothing set up and goes through the first
# start wizard (docs/startup.md) until the main window opens. tools/publish.ps1 runs it on every zip it makes.
#   powershell -File tools/first-start-e2e.ps1 -Zip artifacts/Asterly-0.1.0-win-x64.zip [-Shot <file>.png]
# Nothing of this PC helps it along or is changed: ASTERLY_LOCAL_FOLDER replaces %LOCALAPPDATA%\Asterly, DOTNET_ROOT hides an installed .NET,
# and Asterly is started from another folder than its own, as a shortcut may do. The forecasts are switched off in the wizard and the update
# check goes to a closed port on loopback, so nothing is asked on the internet.
# Fields and buttons are set through UI Automation: no mouse and no keys, so other windows are not disturbed. The window does show.
param(
    [Parameter(Mandatory)][string]$Zip,
    [string]$Shot
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
$ua = [System.Windows.Automation.AutomationElement]
$descendants = [System.Windows.Automation.TreeScope]::Descendants
$zipPath = (Resolve-Path $Zip).Path

$work = Join-Path ([System.IO.Path]::GetTempPath()) ("asterly-first-start-" + [guid]::NewGuid().ToString("N"))
$app = Join-Path $work "Asterly"   # the zip's one folder
$data = Join-Path $work "data"
$elsewhere = Join-Path $work "elsewhere"
New-Item -ItemType Directory -Force $elsewhere | Out-Null

function Property($property, $value) { New-Object System.Windows.Automation.PropertyCondition($property, $value) }

function Find([string]$id, [int]$seconds = 30) {
    $condition = New-Object System.Windows.Automation.AndCondition(
        (Property $ua::ProcessIdProperty $process.Id), (Property $ua::AutomationIdProperty $id))
    for ($i = 0; $i -lt $seconds * 4; $i++) {
        if ($process.HasExited) { throw "Asterly exited with code $($process.ExitCode) while waiting for '$id'" }
        $found = $ua::RootElement.FindFirst($descendants, $condition)
        if ($found -and -not $found.Current.IsOffscreen) { return $found }
        Start-Sleep -Milliseconds 250
    }
    throw "'$id' did not show within $seconds s. On screen: $((Texts) -join ' | ')"
}

function Texts {
    $all = $ua::RootElement.FindAll($descendants, (New-Object System.Windows.Automation.AndCondition(
        (Property $ua::ProcessIdProperty $process.Id),
        (Property $ua::ControlTypeProperty ([System.Windows.Automation.ControlType]::Text)))))
    $all | Where-Object { -not $_.Current.IsOffscreen } | ForEach-Object { $_.Current.Name } | Where-Object { $_ }
}

function Fill([string]$id, [string]$text) { (Find $id).GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($text) }
function Press([string]$id) { (Find $id).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Untick([string]$id) {
    $toggle = (Find $id).GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    if ($toggle.Current.ToggleState -eq 'On') { $toggle.Toggle() }
}
# Next, then the title of the step it must lead to; a step that refuses says why in WizardProblem, which the error prints.
function NextTo([string]$title) {
    Press "WizardNext"
    for ($i = 0; $i -lt 40; $i++) {
        if ((Find "WizardStepTitle").Current.Name -like "*: $title") { return }
        Start-Sleep -Milliseconds 250
    }
    throw "The wizard did not go on to '$title'. On screen: $((Texts) -join ' | ')"
}

function Save-Window([string]$path) {
    Add-Type @"
using System; using System.Runtime.InteropServices;
public static class FirstStartShot {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
}
"@
    [FirstStartShot]::SetProcessDPIAware() | Out-Null
    $process.Refresh()
    $r = New-Object FirstStartShot+RECT
    [FirstStartShot]::GetWindowRect($process.MainWindowHandle, [ref]$r) | Out-Null
    $bitmap = New-Object System.Drawing.Bitmap(($r.R - $r.L), ($r.B - $r.T))
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $dc = $graphics.GetHdc()
    [FirstStartShot]::PrintWindow($process.MainWindowHandle, $dc, 2) | Out-Null   # 2: the rendered content, also behind other windows
    $graphics.ReleaseHdc($dc)
    $bitmap.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $graphics.Dispose(); $bitmap.Dispose()
}

$process = $null
$saved = @{}
$isolated = @{
    ASTERLY_LOCAL_FOLDER = (Join-Path $work "local")
    ASTERLY_UPDATE_API   = "http://127.0.0.1:9/"
    DOTNET_ROOT          = (Join-Path $work "no-dotnet")
}
try {
    Expand-Archive -Path $zipPath -DestinationPath $work
    foreach ($name in $isolated.Keys) {
        $saved[$name] = [Environment]::GetEnvironmentVariable($name)
        [Environment]::SetEnvironmentVariable($name, $isolated[$name])
    }
    try {
        $process = Start-Process -FilePath (Join-Path $app "Asterly.exe") -ArgumentList @('--data', "`"$data`"") -WorkingDirectory $elsewhere -PassThru
    }
    finally {
        foreach ($name in $isolated.Keys) { [Environment]::SetEnvironmentVariable($name, $saved[$name]) }
    }

    Find "WizardStepTitle" 60 | Out-Null
    NextTo "Site"
    Fill "WizardSiteName" "garden"
    Fill "WizardSiteLatitude" "50.0755"
    Fill "WizardSiteLongitude" "14.4378"
    Fill "WizardSiteElevation" "250"
    NextTo "Rig"
    Fill "WizardRigName" "first"
    Fill "WizardScopeName" "Refractor"
    Fill "WizardFocalLength" "550"
    Fill "WizardCameraName" "Camera"
    Fill "WizardSensorWidth" "23.5"
    Fill "WizardSensorHeight" "15.7"
    Fill "WizardPixelSize" "3.76"
    NextTo "Online or offline"
    foreach ($id in "WizardModels", "WizardSeeing", "WizardForecast") { Untick $id }
    NextTo "Sky pictures"
    $catalogue = (Find "WizardCatalogue").GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
    if ($catalogue -ne (Join-Path $app "catalogue\openngc")) { throw "The wizard found its catalogue at '$catalogue', not beside Asterly.exe" }
    $objects = Texts | Where-Object { $_ -match '^OpenNGC, [\d\s,.]+ objects' } | Select-Object -First 1
    if (-not $objects) { throw "The wizard does not show the catalogue as ready. On screen: $((Texts) -join ' | ')" }
    NextTo "NINA"
    NextTo "Summary"
    Press "WizardFinish"

    # StageRail is the main window's: the startup screen's required checks passed.
    Find "StageRail" 90 | Out-Null
    # Asterly must not write into its own folder: such a file would stop the next update (#481).
    $listed = Get-Content (Join-Path $app "asterly-files.txt")
    $extra = Get-ChildItem -Recurse -File -Force $app | ForEach-Object { $_.FullName.Substring($app.Length + 1).Replace([char]92, [char]47) } | Where-Object { $listed -notcontains $_ }
    if ($extra) { throw "Asterly wrote into its own folder: $($extra -join ', ')" }
    if ($Shot) { Start-Sleep -Seconds 3; Save-Window ([System.IO.Path]::GetFullPath((Join-Path (Get-Location) $Shot))) }
    $savedPaths = Get-Content -Raw (Join-Path $isolated.ASTERLY_LOCAL_FOLDER "paths.json") | ConvertFrom-Json
    if ($savedPaths.catalogueFolder) { throw "The shipped catalogue was saved as a folder of the user's own: $($savedPaths.catalogueFolder)" }
    Write-Host "First start passed: $(Split-Path $zipPath -Leaf), $objects, the wizard finished and the main window opened."
}
finally {
    if ($process -and -not $process.HasExited) { Stop-Process -Id $process.Id -Force; $process.WaitForExit(10000) | Out-Null }
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
