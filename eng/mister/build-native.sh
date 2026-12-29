#!/bin/sh
# Builds native presets inside the eng/mister container, on the container's own disk (a Windows
# bind mount is slow for FFmpeg's many small files), then exports each preset's staged libraries and their
# licences.
#
#     docker build -t waddamburo-mister eng/mister
#     docker run --rm -v <repo>/native:/src/native:ro -v <repo>/eng:/src/eng:ro \
#         -v <repo>/out/downloads:/w/out/downloads -v waddamburo-mister-build:/w/out/build \
#         -v <repo>/out/build/native:/export waddamburo-mister sh /src/eng/mister/build-native.sh \
#         linux-arm-package linux-package
#
# The named volume keeps the build trees between runs (FFmpeg is not rebuilt each time), and the dependencies' sources
# with them: CMake does not unpack again what a build tree is marked as having.
set -eu
mkdir -p /w/native /w/out/build/source
ln -sfn /w/out/build/source /w/out/source
cp -rp /src/native/. /w/native/
cd /w/native
for preset in "$@"; do
  cmake --preset "$preset"
  cmake --build --preset "$preset" -j "$(nproc)"
  case "$preset" in
    linux-arm-package) rid=linux-arm ;;
    *) rid=linux-x64 ;;
  esac
  out=/export/$rid/$preset/stage/Release/lib
  mkdir -p "$out"
  cp /w/out/build/native/$rid/$preset/stage/Release/lib/*.so "$out/"
  file "$out"/*.so
  build=/w/out/build/native/$rid/$preset
  licenses=/export/$rid/$preset/licenses
  mkdir -p "$licenses"
  cp -r "$build"/ffmpeg/prefix/licenses/* "$build"/vgmstream/licenses/* "$build"/freetype/prefix/licenses/* \
    "$build"/bgfx/prefix/licenses/* "$build"/bungee/licenses/* "$licenses/"
done
