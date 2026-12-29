# Puts the MiSTer version together as it lies on the card, in out/mister/package (games/waddamburo and Scripts), and in
# out/mister/Waddamburo-<version>.zip, to be unpacked on a PC. It holds no game data and no texture pack.
# Build the native libraries first (build-native.sh). See docs/development/mister.md.
# usage: ./eng/mister/package.ps1 -Sdk <folder> [-Version 0.39.0-mister] [-Native <folder>] [-Card <folder>] [-NoBuild]
#   -Sdk: the Pinedra SDK (its core, driver and launcher)
#   -Version: by default the last release's, with -mister; no plain X.Y.Z, which is upstream's
#   -Native: what build-native.sh exported for linux-arm-package (its stage/ and licenses/)
#   -Card: the card's root (E:\, or \\mister\sdcard); copies what changed. The game's data, settings, scores, songs and
#          texture pack there stay as they are; app/, lib/, core/ and licenses/ become the package's
#   -NoBuild: take out/mister/app as build-app.ps1 last made it
[CmdletBinding()]
param([Parameter(Mandatory)] [string] $Sdk, [string] $Version, [string] $Native, [string] $Card, [switch] $NoBuild)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$out = Join-Path $root 'out/mister'
$package = Join-Path $out 'package'
$game = Join-Path $package 'games/waddamburo'
if (-not $Native) { $Native = Join-Path $root 'out/build/native/linux-arm/linux-arm-package' }
if (-not $Version) { $Version = (git -C $root describe --tags --abbrev=0 --match 'v[0-9]*').TrimStart('v') + '-mister' }
foreach ($needed in "$Sdk/core/Pinedra SDK.rbf", "$Sdk/lib/libGL.so.1", "$Sdk/standalone/launcher.sh", "$Native/licenses",
    "$Native/stage/Release/lib/libwaddamburo_mister.so", "$root/movies/skin.json") {
    if (-not (Test-Path $needed)) { throw "$needed is missing." }
}
if ($Card -and -not ((Test-Path "$Card/linux") -and (Test-Path "$Card/menu.rbf"))) {
    throw "$Card is not a MiSTer card: it has no linux folder and menu.rbf."
}
if (-not $NoBuild) {
    & (Join-Path $PSScriptRoot 'build-app.ps1') -Version $Version
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
}

if (Test-Path $package) { Remove-Item -Recurse -Force $package }
foreach ($folder in 'lib', 'core', 'licenses/dotnet', 'usrdir/custom_songs') { New-Item -ItemType Directory -Force "$game/$folder" | Out-Null }
New-Item -ItemType Directory -Force "$package/Scripts" | Out-Null

# The program has .NET's own native libraries in it, but for the ones that need OpenSSL and a serial port.
Copy-Item "$out/app" $game -Recurse
Remove-Item "$game/app/libSystem.Native.so", "$game/app/libSystem.Globalization.Native.so", "$game/app/libSystem.IO.Compression.Native.so" -ErrorAction Ignore
Copy-Item "$Native/stage/Release/lib/libwaddamburo_*.so" "$game/app"

# The core and the driver belong together: both from the one SDK.
Copy-Item "$Sdk/core/Pinedra SDK.rbf" "$game/core/Waddamburo.rbf"
Copy-Item "$Sdk/lib/libGL.so.1" "$game/lib"

# Scripts with LF line endings, whatever the checkout has; the source's time, so that -Card sees what changed.
function Copy-Script([string] $from, [string] $to) {
    [IO.File]::WriteAllText($to, [IO.File]::ReadAllText($from).Replace("`r`n", "`n"))
    (Get-Item $to).LastWriteTime = (Get-Item $from).LastWriteTime
}
Copy-Script "$Sdk/standalone/launcher.sh" "$game/launcher.sh"
foreach ($name in 'launcher.txt', 'run.sh', 'README.txt') { Copy-Script "$PSScriptRoot/port/$name" "$game/$name" }
Copy-Script "$PSScriptRoot/port/waddamburo_setup.sh" "$package/Scripts/waddamburo_setup.sh"

# The licences: as eng/package.sh collects them for the other releases.
$licenses = "$game/licenses"
Copy-Item "$root/LICENSE", "$root/NOTICE.md", "$root/THIRD_PARTY_NOTICES.md", "$root/eng/packaging/licenses/*",
    "$root/src/Waddamburo.App/Upscale/Real-ESRGAN.LICENSE.txt", "$root/src/Waddamburo.Game/Gameplay/Data/soul-gauge-rates.LICENSE.txt" $licenses
Copy-Item "$root/native/texture/third_party/bc7enc/LICENSE" "$licenses/bc7enc.LICENSE.txt"
Copy-Item "$Native/licenses/*" $licenses -Recurse
Copy-Item "$Sdk/VERSIONS" "$licenses/Pinedra-VERSIONS.txt"
$packages = ((dotnet nuget locals global-packages --list) -replace '^global-packages: ', '').Trim()
$runtime = Get-ChildItem "$packages/microsoft.netcore.app.runtime.nativeaot.linux-arm" -Directory | Sort-Object { [version] $_.Name } | Select-Object -Last 1
Copy-Item "$($runtime.FullName)/LICENSE.TXT", "$($runtime.FullName)/THIRD-PARTY-NOTICES.TXT" "$licenses/dotnet"
$lock = Get-Content "$root/src/Waddamburo.App/packages.lock.json" -Raw | ConvertFrom-Json -AsHashtable
$used = foreach ($target in $lock.dependencies.Values) {
    foreach ($entry in $target.GetEnumerator()) { if ($entry.Value.type -ne 'Project') { "$($entry.Key) $($entry.Value.resolved)" } }
}
$inventory = foreach ($line in $used | Sort-Object -Unique) {
    $name, $number = $line -split ' '
    $spec = Get-ChildItem "$packages/$($name.ToLowerInvariant())/$number" -Filter *.nuspec -ErrorAction Ignore | Select-Object -First 1
    $text = if ($spec) { Get-Content $spec.FullName -Raw } else { '' }
    $license = if ($text -match '<license[^>]*>([^<]+)</license>' -or $text -match '<licenseUrl>([^<]+)</licenseUrl>') { $Matches[1] }
        else { "see https://www.nuget.org/packages/$name" }
    "${line}: $license"
}
Set-Content "$licenses/nuget-packages.txt" (@('NuGet dependency inventory, including build tools (id, version, license):') + $inventory)

# Debian 12's glibc, C++ runtime and ICU with their licences, from the container they were built against.
docker run --rm --network none -v "${game}:/o" -v "${PSScriptRoot}:/s:ro" waddamburo-mister sh /s/package-libs.sh
if ($LASTEXITCODE) { exit $LASTEXITCODE }

$zip = Join-Path $out "Waddamburo-$Version.zip"
Remove-Item $zip -ErrorAction Ignore
& "$env:SystemRoot/System32/tar.exe" -a -c -f $zip -C $package games Scripts
if ($LASTEXITCODE) { exit $LASTEXITCODE }
$files = Get-ChildItem $package -Recurse -File
'{0}: {1:N0} MiB, {2} files' -f $package, (($files | Measure-Object Length -Sum).Sum / 1MB), $files.Count
'{0}: {1:N0} MiB' -f $zip, ((Get-Item $zip).Length / 1MB)

if ($Card) {
    # /FFT: the card's file system keeps times to two seconds.
    foreach ($folder in 'app', 'lib', 'core', 'licenses') {
        robocopy "$game/$folder" "$Card/games/waddamburo/$folder" /MIR /FFT /NP /NDL /NJH
        if ($LASTEXITCODE -ge 8) { exit $LASTEXITCODE }
    }
    robocopy $package $Card /E /FFT /NP /NDL /NJH /XD (Join-Path $game 'app') (Join-Path $game 'lib') (Join-Path $game 'core') (Join-Path $game 'licenses')
    if ($LASTEXITCODE -ge 8) { exit $LASTEXITCODE }
}
exit 0
