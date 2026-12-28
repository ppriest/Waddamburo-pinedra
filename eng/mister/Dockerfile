# Build environment for the MiSTer probe (eng/mister/build-native.sh): Debian 12's armhf cross
# compiler for the linux-arm-package preset, and its native compiler for linux-package (the headless
# Linux x64 baseline). The MiSTer runs the app on Debian 12's glibc carried beside it, so libraries
# built here load there.
FROM debian:bookworm-slim
RUN dpkg --add-architecture armhf \
    && apt-get update \
    && apt-get install -y --no-install-recommends \
        build-essential cmake ninja-build make pkg-config curl ca-certificates xz-utils python3 file \
        gcc-arm-linux-gnueabihf g++-arm-linux-gnueabihf \
        libx11-dev libgl-dev libwayland-dev libx11-dev:armhf libgl-dev:armhf libwayland-dev:armhf \
        strace libicu72 libssl3 \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /w
