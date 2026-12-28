#!/usr/bin/env bash
# Makes the OpenGL 1.x renderer's texture pack (GlTexturePack) from this machine's game data, for the MiSTer:
# out/mister/gl/<size>/pack.tar and pack.index, copied to the board as they are (nothing is unpacked onto its card). Run again, it adds only what is missing. The pack is the game's art: make it from your own copy,
# never ship it.
# See docs/development/mister.md.
# usage: eng/mister/bake-gl-pack.sh <game folder> [half|full]
#   <game folder>: the one holding data/lumendata/packed (the default is half)
set -euo pipefail

game_data=$(cd "${1:?usage: $0 <game folder> [half|full]}" && pwd)
size=${2:-half}
[[ -d $game_data/data/lumendata/packed ]] || { echo "$game_data holds no data/lumendata/packed: pass the game's folder." >&2; exit 2; }
root=$(cd "$(dirname "$0")/../.." && pwd)
out=$root/out/mister
mkdir -p "$out"

dotnet build "$root/src/Waddamburo.App" -c Release
WADDAMBURO_GL_PACK=$out/gl dotnet run --project "$root/src/Waddamburo.App" -c Release --no-build -- \
  "--bake-gl-textures=$size" "--game-data=$game_data"
echo "$out/gl/$size: $(du -cm "$out/gl/$size"/pack.* | tail -1 | cut -f1) MiB"
