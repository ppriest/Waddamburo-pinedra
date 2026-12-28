#!/bin/sh
# Links the game's native program for the MiSTer, in the eng/mister container: build-app.ps1 runs it.
# /o: Waddamburo.App.o, and the program as it comes out; /p: native/ of .NET's NativeAOT package for linux-arm.
set -eu
cd /o
arm-linux-gnueabihf-gcc -o Waddamburo.App.dbg Waddamburo.App.o -fuse-ld=bfd -pthread -pie \
  -Wl,--discard-all -Wl,--gc-sections -Wl,--build-id=sha1 -Wl,--as-needed -Wl,-z,relro -Wl,-z,now -Wl,--eh-frame-hdr \
  /p/libSystem.Native.a /p/libSystem.Globalization.Native.a /p/libSystem.IO.Compression.Native.a /p/libbootstrapper.o \
  /p/libRuntime.WorkstationGC.a /p/libeventpipe-disabled.a /p/libstandalonegc-disabled.a /p/libaotminipal.a \
  /p/libstdc++compat.a /p/libz.a /p/libbrotlienc.a /p/libbrotlidec.a /p/libbrotlicommon.a -ldl -lm
arm-linux-gnueabihf-strip -o Waddamburo.App Waddamburo.App.dbg
