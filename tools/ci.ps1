# Local CI: the same steps as .github/workflows/ci.yml (see docs/adr/0004).
# Ends with one English line: "CI PASS  <project> <passed>/<total> ..., trace ok", or "CI FAIL at <step>" plus the failed tests.
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
# dotnet otherwise prints in the system language (Czech here), which makes the results hard to read and to grep.
$env:DOTNET_CLI_UI_LANGUAGE = 'en'

function Finish([string]$verdict, [int]$code) {
    Write-Host ""
    Write-Host $verdict
    exit $code
}

dotnet build Asterly.sln --configuration Release
if ($LASTEXITCODE) { Finish "CI FAIL at build" $LASTEXITCODE }

$testLines = New-Object System.Collections.Generic.List[string]
# Windows PowerShell turns a native program's stderr lines into errors; with 'Stop' one such line would end the run.
$ErrorActionPreference = 'Continue'
dotnet test Asterly.sln --configuration Release --no-build 2>&1 | ForEach-Object {
    $line = "$_"
    Write-Host $line
    $testLines.Add($line)
}
$testExit = $LASTEXITCODE
$ErrorActionPreference = 'Stop'

# "Passed!  - Failed: 0, Passed: 516, Skipped: 0, Total: 516, Duration: 2 m 33 s - Planner.App.Tests.dll (net8.0)"
$counts = foreach ($l in $testLines) {
    if ($l -match '(Passed|Failed)!\s+-\s+Failed:\s+(\d+),\s+Passed:\s+(\d+),\s+Skipped:\s+(\d+),\s+Total:\s+(\d+).*?- (Planner\.[\w\.]+?)\.Tests\.dll') {
        "$($Matches[6]) $($Matches[3])/$($Matches[5])" + $(if ([int]$Matches[2] -gt 0) { " ($($Matches[2]) failed)" } else { "" })
    }
}
$failed = $testLines | Where-Object { $_ -match '^\s+Failed\s+(\S+)\s+\[' } | ForEach-Object { ($_ -replace '^\s+Failed\s+(\S+).*', '$1') } | Sort-Object -Unique
$summary = ($counts -join ', ')
if ($testExit) {
    $list = if ($failed) { "`n  " + ($failed -join "`n  ") } else { "" }
    Finish "CI FAIL at tests: $summary$list" $testExit
}

dotnet run --project tools/Planner.Trace --configuration Release --no-build
if ($LASTEXITCODE) { Finish "CI FAIL at trace check: $summary" $LASTEXITCODE }
Finish "CI PASS  $summary, trace ok" 0
