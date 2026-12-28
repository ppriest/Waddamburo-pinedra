# Makes the OpenGL 1.x renderer's texture pack (GlTexturePack) from this PC's game data, for the MiSTer:
# out/mister/gl/<size>/pack.tar and pack.index, copied to the board as they are (nothing is unpacked onto its card). Run again, it adds only what is missing. The pack is the game's art: make it from your own copy,
# never ship it.
# See docs/development/mister.md.
# usage: ./eng/mister/bake-gl-pack.ps1 -GameData <folder> [-Size half|full]
#   <folder>: the game's folder, the one holding data/lumendata/packed (the default is half)
[CmdletBinding()]
param([Parameter(Mandatory)] [string] $GameData, [ValidateSet('half', 'full')] [string] $Size = 'half')

$ErrorActionPreference = 'Stop'
$GameData = (Resolve-Path $GameData).Path
if (-not (Test-Path (Join-Path $GameData 'data/lumendata/packed'))) {
    throw "$GameData holds no data/lumendata/packed: pass the game's folder."
}

$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$out = Join-Path $root 'out/mister'
$app = Join-Path $root 'src/Waddamburo.App'
New-Item -ItemType Directory -Force $out | Out-Null

dotnet build $app -c Release
if ($LASTEXITCODE) { exit $LASTEXITCODE }
$env:WADDAMBURO_GL_PACK = Join-Path $out 'gl'
dotnet run --project $app -c Release --no-build -- "--bake-gl-textures=$Size" "--game-data=$GameData"
if ($LASTEXITCODE) { exit $LASTEXITCODE }
$files = Get-ChildItem (Join-Path $out "gl/$Size") -Filter pack.*
"{0}: {1} files, {2:N0} MiB" -f (Join-Path $out "gl/$Size"), $files.Count, (($files | Measure-Object Length -Sum).Sum / 1MB)
