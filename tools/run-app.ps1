# Starts the Asterly app for trying it out (docs/try-v1.md).
#   powershell -File tools/run-app.ps1                 sample data copied to artifacts/try-data (edit it freely)
#   powershell -File tools/run-app.ps1 -Data astro-data  your own data folder instead
#   -Template <file> names a NINA template; otherwise nina/template.asterly.json (then template.json) in the data folder is used
param(
    [string]$Data = "",
    [string]$Template = ""
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root

if ($Data -eq "" -and (Test-Path "astro-data/sites") -and (Get-ChildItem "astro-data/sites" -Filter *.json -ErrorAction SilentlyContinue)) {
    # Your own data (with its horizon files) is used when it is there; pass -Data to choose another folder.
    $Data = "astro-data"
}

if ($Data -eq "") {
    # A scratch copy, so what you change while trying things never lands in the repository.
    $Data = "artifacts/try-data"
    if (-not (Test-Path $Data)) {
        New-Item -ItemType Directory -Force $Data | Out-Null
        Copy-Item -Recurse -Path "data-samples/*" -Destination $Data
        Write-Host "Copied the sample data to $Data (sites, rigs, projects). Edit the files there."
    }
}

$arguments = @('--data', $Data)
# Without -Template the app looks for template.asterly.json, then template.json, in <data>/nina.
if ($Template -ne "") { $arguments += @('--template', $Template) }

Write-Host "Starting Asterly with data folder '$Data'" + $(if ($Template -ne "") { " and template '$Template'" } else { " (template: nina/template.asterly.json or nina/template.json in the data folder)" })
dotnet run --project src/Planner.App --configuration Release -- @arguments
