# MiSTer (Pinedra)

The game runs on the MiSTer's ARM (DE10-Nano, `linux-arm`), compiled ahead of time to one native program, and draws
through the Pinedra core's OpenGL 1.x driver (Pinedra SDK). `WADDAMBURO_RENDERER=pinedra` selects it
(`GlRenderDevice`). `eng/mister/build-app.ps1` builds the game, `eng/mister/build-native.sh` the native libraries.

| Variable | Effect |
| --- | --- |
| `WADDAMBURO_PINEDRA_SIZE` | The framebuffer, `WIDTHxHEIGHT`: 640x480 by default; 640x360 fills a 16:9 TV |
| `WADDAMBURO_GL_TEXTURES` | `half` or `full` game art; by default half when the stage is 360 lines or fewer (16:9) |
| `WADDAMBURO_GL_PACK` | The texture pack's folder (below); by default `gl` in the cache folder |
| `PND_AUDIO_MS` | What the sound device is kept filled to, 21 to 256 ms (whole periods of 512 frames); 21 ms by default. A drum hit waits this long |
| `PND_FRAMES_AHEAD` | Frames the game may be ahead of the driver, 1 in `run.sh`: a single long frame does not show, and the picture comes a frame later. 0 shows it sooner |
| `PND_CPU_MHZ` | The ARM's clock while the game runs: `run.sh` asks for 1000, an overclock (the board's own is 800). Pinedra's driver sets it and puts the old one back at the end |
| `WADDAMBURO_SCREENS_AHEAD` | How many screens ahead load in the background; none by default, as texture memory is short (`TextureBudget`) |

`run.sh` reads `debug.env` beside it first, if there is one: variables that replace its own, and arguments for the
game. A board that freezes at 1000 MHz needs `export PND_CPU_MHZ=800` there. The benchmark, recorded:

```sh
export WADDAMBURO_BENCHMARK_ATTRACT=30
set -- --benchmark --benchmark-record
```

## On the card

The game is a standalone Pinedra port (Pinedra SDK, `docs/08-shipping.md`), in `/media/fat/games/waddamburo`:

| Path | What |
| --- | --- |
| `app/` | `out/mister/app` from `eng/mister/build-app.ps1` (below), the native libraries from `eng/mister/build-native.sh`, and Debian 12's `ld-linux-armhf.so.3` |
| `lib/` | Debian 12's glibc and the libraries the MiSTer lacks, and the SDK's `libGL.so.1` |
| `core/Waddamburo.rbf` | A copy of the SDK's `core/Pinedra SDK.rbf`, from the same SDK as `lib/` |
| `gl/half/` | The texture pack (below) |
| `usrdir/data/` | The game's `data` folder; the game writes its settings and logs to `usrdir/waddamburo/` |
| `cache/` | The game's cache: `run.sh` sets `XDG_CACHE_HOME` here, because MiSTer's root filesystem (`~/.cache`) is read-only |
| `launcher.sh` | The SDK's `standalone/launcher.sh`, unchanged, with LF line endings (a Windows checkout of the SDK has CRLF) |
| `launcher.txt`, `run.sh` | From `eng/mister/port/` |

`/media/fat/Scripts/waddamburo_setup.sh` (also from `eng/mister/port/`) is run once, from MiSTer's Scripts menu or
through MiSTer Remote (`POST http://<mister>:8182/api/scripts/launch/waddamburo_setup.sh`). It starts the launcher
at every boot and puts `_Other/Waddamburo.mgl` into MiSTer's menu. Picking that, or launching it through MiSTer
Remote, loads the core under the name `Waddamburo`; the launcher sees the name and starts `run.sh`:

```sh
curl -X POST http://<mister>:8182/api/launch -d '{"path":"/media/fat/_Other/Waddamburo.mgl"}'
```

Quitting the game brings back MiSTer's menu. Loading another core ends it, as closing its window would
(`pnd_gl_core_gone`). MiSTer keeps the OSD settings and controller maps under `Waddamburo`, and a `[Waddamburo]`
section of `MiSTer.ini` applies to it. The launcher logs to `/tmp/pnd-launcher-*.log`, the game to
`usrdir/waddamburo/logs/latest.log`.

Nothing is unpacked on the board: its ARM and SD card are slow at that. Copy the files in place with the card in a
PC, or over the network, and copy only the files that changed (`package.ps1 -Card`, below).

## Package

```powershell
./eng/mister/package.ps1 -Sdk <Pinedra SDK> [-Card E:\]
```

It builds the program and puts everything the card needs, but for the game's data and the texture pack, into
`out/mister/package`, laid out as on the card, and into `out/mister/Waddamburo-<version>.zip`. `lib/` and the
loader come out of the `eng/mister` container, the core and the driver from the one SDK, the native libraries and
their licences from what `build-native.sh` exported. `-Card` then copies to the card (or a network share of it) what
changed: `app/`, `lib/`, `core/` and `licenses/` become the package's, everything else there stays.

The package starts without Green's data, in Waddamburo's own frontend. `port/README.txt` goes with it and says how to
install it.

The version is upstream's last release with `-mister` (`-Version`). `SelfUpdate` never replaces this build: it only
updates an AppImage, a Windows program or the Switch's, and only one whose version is a plain X.Y.Z. An update is a
new package.

Before the package is given to others, `docs/legal/release-content-policy.md` applies as to any release. Open for this
one: FFmpeg's sources and the files to link it again (`eng/package.sh` publishes both for its targets) are not made for
`linux-arm-package`.

## Waddamburo's own frontend

`movies/` (a submodule: `git submodule update --init movies`) goes into `app/` with the build. Settings, General,
Frontend switches; the game starts again in the same process. Its SVG textures are drawn on the ARM as the screens
load, at half size where Green's art is kept at half (`GameMovieContent.PixelsPerUnitFor`); the texture pack holds
Green's art only.

OpenGL 1.x has no shaders. A clip that a skin's shader draws as added light (the menus' `menu_bg`) is left out
(`RenderQuadRules.ShaderLight`), any other is drawn with its texture.

## The native program

```powershell
docker build -t waddamburo-mister eng/mister    # once
./eng/mister/build-app.ps1
```

.NET's NativeAOT needs no compiler on the board. With the runtime's own, compiling took 112 s of processor time up to
the first song, on the cores the game runs on. The .NET SDK does not offer this for 32-bit ARM, so the script runs the
steps itself; `eng/mister/app.rsp` has the compiler's switches. The packages it needs come from nuget.org the first
time.

This runtime has no background collection on 32-bit ARM: a full collection stops every managed thread, for 0.4 to
1.3 s. So large, short-lived data stays off the managed heap (`SampleMemory`, the textures put up as they are
drawn), the setting that compacts the heap to save memory is off (`System.GC.ConserveMemory` in `app.rsp`), and a scene
switch collects while the screen is covered.

## Don-chan

Green's 3D Don is drawn into a texture of his own before each frame, as on the other renderers. The core has no vertex
stage, so the CPU does that work: `native/mister/src/don.c` poses his vertices (NEON), pushes the outline out and picks
the triangles that face the camera; `DonPosing` does the same in plain C# where the library is missing.
`GlRenderDevice.Don.cs` draws the result. His body's colours are painted into a copy of its texture for each player.
Nijiiro's Don needs shaders and is not drawn.

`native/mister/tests/don_test.c` tests the posing without the device.

## Even steps

Pinedra shows every picture for one refresh, in order. The frames themselves start up to 6 ms early or late, and notes
placed by the clock at that moment moved unevenly between pictures that were shown evenly. `FramePacer` places them by
the refresh their picture is for, and follows the clock slowly. Over 45 s of a song their step from picture to picture
varied by 0.3 ms (standard deviation) instead of 2.2 ms. Judgement does not use it: hits carry their own time.
`WADDAMBURO_UNEVEN_FRAMES=1` turns it off.

## Sound

SDL3 has no driver for the MiSTer's sound, so `MrAudioOutput` plays through a small native library (`native/mister`)
that writes to `/dev/MrAudio` as Pinedra's SDL2 driver does (`SDL_mraudio.c`): 16-bit stereo at 48 kHz into the
kernel's ring, which the core plays. The game picks it whenever that device opens (`AudioOutputHost`).

The library's own thread mixes, in NEON where the ARM has it. .NET never runs on it, so a garbage collection, which
stops every managed thread, does not stop the sound. Music and voices are streams the game keeps filled 2 s ahead;
their volume and pausing act at once. Drum hits are clips the library holds, mixed in when hit: they wait only
behind what the device has queued (`PND_AUDIO_MS`). The thread is named as SDL's audio thread, so Pinedra's driver
moves it between the cores as it moves SDL's.

`native/mister/tests/sound_test.c` tests the mixer without the device, on any Linux.

## Input

MiSTer's main program holds every keyboard and pad, so SDL sees none of them. `PinedraInput` reads the Pinedra
core's input ring through `/dev/mem` instead (block version 3 and later; `SDL_pinedrainput.c`). Keys arrive as SDL
scancodes. Pads 1 to 4 arrive as gamepad buttons: A is the bottom button, L2 and R2 are the triggers, and the d-pad
is the d-pad. Sticks are not read, but MiSTer presses the d-pad when the left stick is pushed. A thread polls the
ring every millisecond and stamps each event on SDL's clock, so judgement does not move by the frame. The log names
each pad on its first press (`Controller pad1: MiSTer gamepad 1 (Pinedra)`).

Loading another core from MiSTer's menu ends the game, as closing its window would (`pnd_gl_core_gone`).

## Texture pack

The board has no swap, and its 1 GB is shared with MiSTer's own processes. Making textures at upload costs memory
twice over: decoding BC1/BC3 and resampling leave garbage on the managed heap, and the driver keeps a CPU copy of
any texture that is not a power of two (`gl_tex.c`). The pack holds every texture already decoded, resampled to
powers of two at the stage's art size (`GlTextureImage.ArtSize`), and packed with LZ4 (`Lz4Block`): 175 MiB for
Green at half size, 1,173 MiB as pixels. Each is unpacked in memory as it goes to the core, about 150 MB/s on the
board. A song's load read 138 to 218 MiB from the card with the pack as pixels, and 18 to 38 MiB with it packed.

Make it on a PC from your own copy of the game. The pack is the game's art, resized: it never goes in a release or
in the repository.

```powershell
./eng/mister/bake-gl-pack.ps1 -GameData <game folder> [-Size half|full]
```

```sh
eng/mister/bake-gl-pack.sh <game folder> [half|full]
```

The game folder is the one holding `data/lumendata/packed`. The script builds the app, runs
`--bake-gl-textures=<size>`, and writes `out/mister/gl/<size>/`: `pack.tar`, and `pack.index`, which says where each
texture is and has its picture's hash. The game shares a texture between movies by that hash; without `pack.index` it
reads the tar's headers instead, and shares none. Run again, it adds only the textures that are
missing. It covers the movies the game has loaded on that PC (`used.txt` in the upscale cache), the fixed scenes and
every gameplay part. Anything else is made at upload, as without a pack.

The files are the format the game reads: copy them to the board as they are, into `gl/half/` (`run.sh` sets
`WADDAMBURO_GL_PACK` to `gl`), both after every bake.

```powershell
robocopy out/mister/gl/half <card>/games/waddamburo/gl/half    # the card in a PC
```

The log says `GL textures made ahead: N in <folder>`, or that there are none. Each entry is named by its game
archive and that one's size, its movie, texture index and size, and by `GlTexturePack.Version`. A changed archive or a new
version makes the old entries unreachable. They are not removed: delete the folder and bake again.
