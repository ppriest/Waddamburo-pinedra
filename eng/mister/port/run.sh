#!/bin/sh
# Starts Waddamburo on the Pinedra core. The Pinedra SDK's launcher.sh runs it when MiSTer loads the core under the
# name Waddamburo (launcher.txt), and loads MiSTer's menu again when the game quits. The folder holds app/ (the
# game, a native program, and Debian 12's loader), lib/ (Debian 12's glibc and the SDK's lib/), core/, gl/ (the texture
# pack) and usrdir/ (the game's data; its settings and logs go to usrdir/waddamburo). See docs/development/mister.md.
D=$(cd "$(dirname "$0")" && pwd)
# Yours: variables that replace the ones below, and arguments for the game (set -- --benchmark).
[ -f "$D/debug.env" ] && . "$D/debug.env"
# 640x360 fills a 16:9 TV on HDMI; 640x480 shows on every TV and 15 kHz CRT, the stage letterboxed.
export WADDAMBURO_RENDERER=pinedra WADDAMBURO_PINEDRA_SIZE="${WADDAMBURO_PINEDRA_SIZE:-640x360}" WADDAMBURO_GL_PACK="$D/gl"
# The ARM's clock while the game runs, an overclock: Pinedra's driver sets it and puts the old one back at the end. A
# board that freezes with it needs export PND_CPU_MHZ=800 in debug.env.
export PND_CPU_MHZ="${PND_CPU_MHZ:-1000}"
# The game works one frame ahead of the driver, so a single long frame does not show: the picture comes a frame later.
export PND_FRAMES_AHEAD="${PND_FRAMES_AHEAD:-1}"
# The first core for the game's main thread alone: SDL's sound and the USB interrupt (9 % of a core) stay on the second,
# where the driver moves them from the first only once it is full. Song Select ran at 41 frames a second instead of 35.
export PND_AUDIO_CORE="${PND_AUDIO_CORE:-1}" PND_USB_IRQ="${PND_USB_IRQ:-1}"
# 32 MiB for new objects (hexadecimal, in segments of 64): a song allocates about 15 MiB a minute, and every collection
# stops the game.
export DOTNET_GCgen0size="${DOTNET_GCgen0size:-2000000}" DOTNET_GCSegmentSize="${DOTNET_GCSegmentSize:-4000000}"
# MiSTer's root filesystem, and with it ~/.cache, is read-only.
export XDG_CACHE_HOME="$D/cache"
# Out of memory, the kernel ends the game rather than MiSTer's own programs (the board has no swap).
echo 1000 > /proc/self/oom_score_adj
# The launcher runs on the second core only, as MiSTer's main program does, and the game would inherit that (.NET then
# counts one processor). Both cores: Pinedra's driver puts the drawing thread on the first, the game the rest on the second.
python3 -c "import os; os.sched_setaffinity($$, {0, 1})" 2> /dev/null
cd "$D/app" || exit 1
exec "$D/app/ld-linux-armhf.so.3" --library-path "$D/lib:$D/app" "$D/app/Waddamburo.App" "--game-data=$D/usrdir" "$@"
