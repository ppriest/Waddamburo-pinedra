# Builds the game for the MiSTer as one native program (.NET's NativeAOT) and puts what app/ holds on the card in
# out/mister/app, but for the native libraries (build-native.sh) and Debian 12's loader. The program's symbols are in
# out/mister/obj/Waddamburo.App.dbg.
# The .NET SDK builds no such program for 32-bit ARM on a PC, so its steps are run here: the publish for linux-arm, the
# ahead-of-time compiler with the switches in app.rsp, and the link in the eng/mister container.
# See docs/development/mister.md.
# usage: ./eng/mister/build-app.ps1 [-AotVersion 10.0.5] [-Version 0.39.0-mister]
#   -AotVersion: the version of .NET's NativeAOT packages; dotnet restore downloads them the first time
#   -Version: the game's; without it a development build (0.0.0-dev)
[CmdletBinding()]
param([string] $AotVersion = '10.0.5', [string] $Version = '0.0.0-dev')

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$app = Join-Path $root 'out/mister/app'
$obj = Join-Path $root 'out/mister/obj'
New-Item -ItemType Directory -Force $obj | Out-Null
foreach ($made in $app, (Join-Path $obj 'il')) { if (Test-Path $made) { Remove-Item -Recurse -Force $made } }

dotnet restore (Join-Path $PSScriptRoot 'aot-packages.csproj') "-p:AotVersion=$AotVersion" "-p:BaseIntermediateOutputPath=$obj/packages/"
if ($LASTEXITCODE) { exit $LASTEXITCODE }
$packages = ((dotnet nuget locals global-packages --list) -replace '^global-packages: ', '').Trim()
$compiler = Join-Path $packages "runtime.win-x64.microsoft.dotnet.ilcompiler/$AotVersion/tools/ilc.exe"
$pack = Join-Path $packages "microsoft.netcore.app.runtime.nativeaot.linux-arm/$AotVersion/runtimes/linux-arm"

# Its own intermediate folder: the program is compiled from plain IL, a normal publish has precompiled code in it.
dotnet publish (Join-Path $root 'src/Waddamburo.App') -c Release -r linux-arm --self-contained -p:PublishReadyToRun=false `
    "-p:IntermediateOutputPath=$obj/il/" "-p:Version=$Version" -o $app
if ($LASTEXITCODE) { exit $LASTEXITCODE }

$framework = @(Get-ChildItem "$pack/lib/net10.0", "$pack/native" -Filter *.dll)
$own = @(Get-ChildItem $app -Filter *.dll | Where-Object { $_.Name -notin $framework.Name -and $_.Name -ne 'Waddamburo.App.dll' })
$arguments = @("$app/Waddamburo.App.dll", "-o:$obj/Waddamburo.App.o") + (Get-Content (Join-Path $PSScriptRoot 'app.rsp')) +
    @(($framework + $own) | ForEach-Object { "-r:$($_.FullName)" })
Set-Content (Join-Path $obj 'app.rsp') $arguments
& $compiler "@$obj/app.rsp"
if ($LASTEXITCODE) { exit $LASTEXITCODE }

docker run --rm --network none -v "${obj}:/o" -v "$pack/native:/p:ro" -v "${PSScriptRoot}:/s:ro" waddamburo-mister sh /s/link-app.sh
if ($LASTEXITCODE) { exit $LASTEXITCODE }

# The program holds the managed code and the runtime.
Remove-Item "$app/*.dll", "$app/*.pdb", "$app/*.xml", "$app/*.json", "$app/libcoreclr*.so", "$app/libclr*.so", "$app/libhost*.so", "$app/libmscor*.so", "$app/createdump" -ErrorAction Ignore
Copy-Item "$obj/Waddamburo.App" $app -Force
'{0}: {1:N0} MiB' -f $app, ((Get-ChildItem $app -Recurse -File | Measure-Object Length -Sum).Sum / 1MB)
