#!/bin/sh
# Copies Debian 12's armhf libraries that the game needs beside it, and their licences, out of the eng/mister container:
# package.ps1 runs it. /o: the package's games/waddamburo.
set -eu
from=/usr/lib/arm-linux-gnueabihf
cp -pL $from/ld-linux-armhf.so.3 /o/app/
for name in libc.so.6 libm.so.6 libdl.so.2 libpthread.so.0 librt.so.1 libgcc_s.so.1 libstdc++.so.6 \
    libicudata.so.72 libicui18n.so.72 libicuuc.so.72; do
  cp -pL "$from/$name" /o/lib/
done
cp -pL /usr/arm-linux-gnueabihf/lib/libatomic.so.1 /o/lib/
to=/o/licenses/Debian
mkdir -p "$to"
for package in libc6 gcc-12-base libicu72; do cp -pL "/usr/share/doc/$package/copyright" "$to/$package.txt"; done
cp -pL /usr/share/common-licenses/GPL-3 /usr/share/common-licenses/LGPL-3 /usr/share/common-licenses/LGPL-2.1 /o/licenses/
{
  echo "From Debian 12, unchanged. Sources: https://snapshot.debian.org, by package and version."
  dpkg-query -W libc6:armhf libgcc-s1:armhf libstdc++6:armhf libicu72:armhf libatomic1-armhf-cross
} > "$to/VERSIONS.txt"
