# Puts the licence text of every library that ships into a published build (called by tools/publish.ps1).
#   powershell -File tools/licences.ps1 -App <published folder>
# What ships is read from the build itself (Planner.App.deps.json), so a new or updated package cannot be forgotten: the texts come from
# the NuGet package of the exact version, or from licences/ in this repository for a package that carries none. Anything without a text,
# and any program file that belongs to no known library, stops the build. It writes <App>/licences/libraries.txt, the list with versions,
# licences and source links.
param([Parameter(Mandatory = $true)][string]$App)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$own = Join-Path $root "licences"
$target = Join-Path $App "licences"
New-Item -ItemType Directory -Force $target | Out-Null

$packages = ((dotnet nuget locals global-packages --list) -replace '^global-packages:\s*', '' | Select-Object -Last 1).Trim()
if (-not (Test-Path $packages)) { throw "The NuGet package folder was not found: $packages" }

# Packages whose own build step copies the files, so deps.json names the package but no file: package name = folder in the build.
$copiedByBuild = @{ 'VideoLAN.LibVLC.Windows' = 'libvlc' }

# Where the package does not say it, or not precisely enough. {0} is the version.
$sources = @{
    'VideoLAN.LibVLC.Windows'  = 'https://download.videolan.org/pub/videolan/vlc/{0}/vlc-{0}.tar.xz; the libraries inside its plugins: https://code.videolan.org/videolan/vlc/-/tree/{0}/contrib/src'
    'CosineKitty.AstronomyEngine' = 'https://github.com/cosinekitty/astronomy/tree/v{0}'
}
$licenceNames = @{
    'VideoLAN.LibVLC.Windows'     = 'LGPL-2.1-or-later; some of its plugins are GPL-2.0-or-later'
    'LibGit2Sharp'                = 'MIT'
    'LibGit2Sharp.NativeBinaries' = 'GPL-2.0-only with a linking exception (libgit2)'
    'Avalonia.Angle.Windows.Natives' = 'BSD-3-Clause (ANGLE)'
}

$deps = Get-Content -Raw -Encoding UTF8 (Join-Path $App "Planner.App.deps.json") | ConvertFrom-Json
$libraries = $deps.targets.($deps.runtimeTarget.name).PSObject.Properties
$known = @{}
$lines = @()

foreach ($library in $libraries) {
    $name, $version = $library.Name -split '/', 2
    $files = @(foreach ($kind in 'runtime', 'native') {
        if ($library.Value.$kind) { $library.Value.$kind.PSObject.Properties | ForEach-Object { Split-Path $_.Name -Leaf } }
    })
    foreach ($file in $files) { $known[$file] = $true }
    if ($name -like 'Planner.*') { continue }

    $name = $name -replace '^runtimepack\.', ''
    $folder = $copiedByBuild[$name]
    if ($folder -and -not (Test-Path (Join-Path $App $folder))) { $folder = $null }
    if (-not $files -and -not $folder) { continue }   # a package for another system, or for building only

    $package = Join-Path $packages "$name/$version".ToLowerInvariant()
    if (-not (Test-Path $package)) { throw "The package of $name $version is not in $packages" }

    $texts = @(Get-ChildItem -Recurse -File $package |
        Where-Object { $_.Name -match '^(licen[cs]e|copying|notice|third-party-notices|.*\.license)(\.(txt|md))?$' })
    if ($texts) {
        $written = @(foreach ($text in $texts) {
            $file = "$name-$($text.BaseName).txt"
            Copy-Item $text.FullName (Join-Path $target $file)
            $file
        })
    }
    else {
        # licences/<package>.txt and licences/<package>-*.txt; Avalonia.Desktop and the like share the text of Avalonia.
        $family = $name
        do {
            $texts = @(Get-ChildItem -File $own | Where-Object { $_.Name -eq "$family.txt" -or $_.Name -like "$family-*.txt" })
            $family = if ($family.Contains('.')) { $family.Substring(0, $family.LastIndexOf('.')) } else { $null }
        } while (-not $texts -and $family)
        if (-not $texts) { throw "$name $version ships, but there is no licence text for it: add licences/$name.txt" }
        $texts | Copy-Item -Destination $target
        $written = @($texts | ForEach-Object { $_.Name })
    }

    $nuspec = [xml](Get-Content -Raw -Encoding UTF8 (Get-ChildItem $package -Filter *.nuspec | Select-Object -First 1).FullName)
    $metadata = $nuspec.package.metadata
    $licence = $licenceNames[$name]
    if (-not $licence) { $licence = if ($metadata.license.type -eq 'expression') { $metadata.license.'#text' } else { 'see its licence text' } }
    if ($sources[$name]) { $source = $sources[$name] -f $version }
    else {
        $url = "$($metadata.repository.url)".TrimEnd('/') -replace '\.git$', ''
        # HarfBuzzSharp names its repository by a Microsoft short link; it is built from SkiaSharp's.
        if ($name -like 'HarfBuzzSharp*') { $url = 'https://github.com/mono/SkiaSharp' }
        if (-not $url) { throw "$name $version names no source: add it to `$sources in tools/licences.ps1" }
        $source = $url
        if ($metadata.repository.commit) { $source += ", commit $($metadata.repository.commit)" }
    }
    $lines += "$name $version", "  Licence: $licence", "  Source:  $source", "  Text:    $($written -join ', ')", ""
}

# Every program file must come from a library above, from a folder of $copiedByBuild, or be Asterly's own.
$folders = @($copiedByBuild.Values | ForEach-Object { (Join-Path $App $_) + [IO.Path]::DirectorySeparatorChar })
$unknown = @(Get-ChildItem -Recurse -File $App | Where-Object { $_.Extension -in '.dll', '.exe' } | Where-Object {
    $path = $_.FullName
    -not $known[$_.Name] -and $_.Name -notin 'Asterly.exe', 'Planner.App.exe' -and -not ($folders | Where-Object { $path.StartsWith($_) })
})
if ($unknown) { throw "No library is known for: $(($unknown | ForEach-Object { $_.Name }) -join ', ')" }

$head = "Libraries in this build of Asterly, each with its licence, the source of this exact version, and its licence text in this folder.",
    "Asterly itself is GPL-3.0-or-later (LICENSE.txt, one folder up). Data, maps and pictures: third-party.md.", ""
[IO.File]::WriteAllLines((Join-Path $target "libraries.txt"), [string[]]($head + $lines))
Write-Host "Licences: $($lines.Count / 5) libraries, $(@(Get-ChildItem -File $target).Count) files"
