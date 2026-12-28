# Drives the running Asterly window through Windows UI Automation, for UI reviews (.claude/skills/ui-review).
#   powershell -File tools/ui-drive.ps1 start                      build Release, copy the sample data to artifacts/try-data if missing, launch
#   powershell -File tools/ui-drive.ps1 shot -Out today.png        screenshot of the window (half size by default; -Scale 1 for full)
#   powershell -File tools/ui-drive.ps1 shot -Out cards.png -Region 1040,300,300,900   a full-size crop, in window pixels
#   powershell -File tools/ui-drive.ps1 tree [-Filter Button]      visible controls: type, [x,y w x h] in window pixels, name
#   powershell -File tools/ui-drive.ps1 click -Name Refresh        click a control by its automation name (exact, then contains)
#   powershell -File tools/ui-drive.ps1 click -At 1161,480         click at window pixels (the full-size frame, not the scaled image)
#   powershell -File tools/ui-drive.ps1 hover -At 700,400          move the pointer there without clicking (tooltips, hover cards)
#   powershell -File tools/ui-drive.ps1 wheel -At 1700,800 -Clicks 10    scroll down (negative scrolls up)
#   powershell -File tools/ui-drive.ps1 keys -Text "{F5}"          SendKeys syntax
#   powershell -File tools/ui-drive.ps1 stop
# Coordinates are always window pixels at full size, whatever -Scale a screenshot used. Screenshots go to artifacts/ui-review/
# of the main checkout, also when this runs from a git worktree.
param(
    [Parameter(Position = 0, Mandatory)][ValidateSet('start', 'stop', 'shot', 'tree', 'click', 'hover', 'wheel', 'keys')][string]$Action,
    [string]$Out = "",
    [double]$Scale = 0.5,
    [string]$Region = "",
    [string]$Filter = "",
    [string]$Name = "",
    [string]$At = "",
    [int]$Clicks = 3,
    [string]$Text = "",
    [string]$Data = "artifacts/try-data"
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
# Screenshots go to the main checkout, so a walk run in a git worktree keeps them after the worktree is removed.
$common = git -C $root rev-parse --path-format=absolute --git-common-dir
$shots = Join-Path (Split-Path $common -Parent) "artifacts/ui-review"
$pidFile = Join-Path $shots "asterly.pid"
New-Item -ItemType Directory -Force $shots | Out-Null

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class AsterlyUi {
  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(int f, int x, int y, int d, int e);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
[DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
[StructLayout(LayoutKind.Sequential)] public struct POINT { public int X; public int Y; }
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
}
"@
# Without this, a fresh powershell.exe gets scaled window rectangles while UI Automation reports physical pixels.
[AsterlyUi]::SetProcessDPIAware() | Out-Null
# "x,y" arrives as one string through powershell -File.
$box = @($Region -split ',' | Where-Object { $_ } | ForEach-Object { [int]$_ })
$point = @($At -split ',' | Where-Object { $_ } | ForEach-Object { [int]$_ })

if ($Action -eq 'start') {
    Push-Location $root
    try {
        if (-not (Test-Path $Data)) {
            New-Item -ItemType Directory -Force $Data | Out-Null
            Copy-Item -Recurse -Path "data-samples/*" -Destination $Data
        }
        dotnet build src/Planner.App --configuration Release -v q -nologo | Out-Null
        if ($LASTEXITCODE) { throw "build failed" }
        $exe = Join-Path $root "src/Planner.App/bin/Release/net8.0/Planner.App.exe"
        $p = Start-Process $exe -ArgumentList '--data', $Data -WorkingDirectory $root -PassThru
        $p.Id | Out-File $pidFile
        for ($i = 0; $i -lt 60 -and (Get-Process -Id $p.Id).MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 500 }
        Start-Sleep 3   # the first plan runs after the window opens
        "started pid $($p.Id) with data folder $Data"
    } finally { Pop-Location }
    return
}

if (-not (Test-Path $pidFile)) { throw "Asterly is not running; use: ui-drive.ps1 start" }
$procId = [int](Get-Content $pidFile)
if ($Action -eq 'stop') {
    Stop-Process -Id $procId -ErrorAction SilentlyContinue
    Remove-Item $pidFile
    "stopped"
    return
}

$h = (Get-Process -Id $procId).MainWindowHandle
[AsterlyUi]::SetForegroundWindow($h) | Out-Null
Start-Sleep -Milliseconds 250
$rect = New-Object AsterlyUi+RECT
[AsterlyUi]::GetWindowRect($h, [ref]$rect) | Out-Null
$window = [System.Windows.Automation.AutomationElement]::FromHandle($h)

# Input goes to screen coordinates, so it must only be sent while Asterly is the window in front: Windows may refuse SetForegroundWindow,
# and a click would then land in whatever window is on top. A screenshot would show that window too.
if ($Action -in 'click', 'hover', 'wheel', 'keys', 'shot' -and [AsterlyUi]::GetForegroundWindow() -ne $h) {
    throw "Asterly is not the window in front (Windows did not bring it forward). Nothing was sent. Bring the Asterly window to the front, then run the command again."
}

function AssertAsterlyAt([int]$x, [int]$y) {
    $p = New-Object AsterlyUi+POINT; $p.X = $x; $p.Y = $y
    if ([AsterlyUi]::GetAncestor([AsterlyUi]::WindowFromPoint($p), 2) -ne $h) { throw "another window covers Asterly at $x,$y. Nothing was sent." }
}

function Visible {
    $all = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    foreach ($e in $all) {
        $c = $e.Current
        $b = $c.BoundingRectangle
        if ($c.IsOffscreen -or [double]::IsInfinity($b.Width) -or $b.Width -le 0) { continue }
        $e
    }
}

function ClickScreen([int]$x, [int]$y) {
    AssertAsterlyAt $x $y
    [AsterlyUi]::SetCursorPos($x, $y) | Out-Null
    Start-Sleep -Milliseconds 80
    [AsterlyUi]::mouse_event(2, 0, 0, 0, 0); [AsterlyUi]::mouse_event(4, 0, 0, 0, 0)
}

switch ($Action) {
    'shot' {
        if (-not $Out) { $Out = "shot-$(Get-Date -Format HHmmss).png" }
        $w = $rect.R - $rect.L; $hh = $rect.B - $rect.T
        $full = New-Object System.Drawing.Bitmap $w, $hh
        $g = [System.Drawing.Graphics]::FromImage($full)
        $g.CopyFromScreen($rect.L, $rect.T, 0, 0, $full.Size)
        $g.Dispose()
        if ($box) {
            # A crop is for reading detail, so it stays at full size.
            $crop = New-Object System.Drawing.Rectangle $box[0], $box[1], $box[2], $box[3]
            $image = $full.Clone($crop, $full.PixelFormat)
            $note = "crop $($box -join ',') at full size"
        } else {
            $image = New-Object System.Drawing.Bitmap $full, ([int]($w * $Scale)), ([int]($hh * $Scale))
            $note = "window ${w}x$hh at scale $Scale (multiply image pixels by $([math]::Round(1 / $Scale, 2)) for -At)"
        }
        $path = Join-Path $shots $Out
        $image.Save($path)
        $image.Dispose(); $full.Dispose()
        "$path  $note"
    }
    'tree' {
        foreach ($e in Visible) {
            $c = $e.Current
            $type = $c.ControlType.ProgrammaticName.Replace('ControlType.', '')
            $label = $c.Name
            # Unnamed composite controls report their type name or a record dump; both are noise here (see issue #92).
            if ($label -match '^(Avalonia|Planner)\.' -or $label -match '^\w+ \{ ') { $label = '(unnamed)' }
            if ($label.Length -gt 80) { $label = $label.Substring(0, 77) + '...' }
            $line = "{0,-10} [{1},{2} {3}x{4}] {5}" -f $type, [int]($c.BoundingRectangle.X - $rect.L), [int]($c.BoundingRectangle.Y - $rect.T), [int]$c.BoundingRectangle.Width, [int]$c.BoundingRectangle.Height, $label
            if ((-not $Filter -or $line -match $Filter) -and ($c.Name -or $type -match 'Button|Edit|ComboBox|CheckBox|TabItem|ListItem')) { $line }
        }
    }
    'click' {
        if ($Name) {
            $visible = @(Visible)
            $hit = $visible | Where-Object { $_.Current.Name -eq $Name } | Select-Object -First 1
            if (-not $hit) { $hit = $visible | Where-Object { $_.Current.Name -like "*$Name*" } | Select-Object -First 1 }
            if (-not $hit) { throw "no visible control named '$Name'; run: ui-drive.ps1 tree -Filter '$Name'" }
            $b = $hit.Current.BoundingRectangle
            ClickScreen ([int]($b.X + $b.Width / 2)) ([int]($b.Y + $b.Height / 2))
            "clicked '$($hit.Current.Name)'"
        } elseif ($point) {
            ClickScreen ($rect.L + $point[0]) ($rect.T + $point[1])
            "clicked $($point -join ',')"
        } else { throw "click needs -Name or -At x,y" }
    }
    'hover' {
        if (-not $point) { throw "hover needs -At x,y" }
        AssertAsterlyAt ($rect.L + $point[0]) ($rect.T + $point[1])
        # Two small steps, so the app sees the pointer move onto the spot.
        [AsterlyUi]::SetCursorPos($rect.L + $point[0] - 4, $rect.T + $point[1]) | Out-Null
        Start-Sleep -Milliseconds 60
        [AsterlyUi]::SetCursorPos($rect.L + $point[0], $rect.T + $point[1]) | Out-Null
        "hovering at $($point -join ',')"
    }
    'wheel' {
        if (-not $point) { throw "wheel needs -At x,y" }
        AssertAsterlyAt ($rect.L + $point[0]) ($rect.T + $point[1])
        [AsterlyUi]::SetCursorPos($rect.L + $point[0], $rect.T + $point[1]) | Out-Null
        Start-Sleep -Milliseconds 80
        for ($i = 0; $i -lt [math]::Abs($Clicks); $i++) {
            [AsterlyUi]::mouse_event(0x0800, 0, 0, $(if ($Clicks -lt 0) { 120 } else { -120 }), 0)
            Start-Sleep -Milliseconds 40
        }
        "wheeled $Clicks"
    }
    'keys' { [System.Windows.Forms.SendKeys]::SendWait($Text); "sent $Text" }
}
