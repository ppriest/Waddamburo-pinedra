# Roadmap

## 4:3 mode

The stage is authored at 1280 x 720. On a 4:3 screen the game draws it letterboxed, or, in songs only, squeezed: a
player layout with `camera.aspect` 0.75 narrows the whole stage to 4:3 and makes each element 0.75 high to compensate
(`layout-editor-plan.md`; `GameplayFlow` turns the squeeze off for menus). The built-in layout `builtin/4x3`
(`PlayerLayouts.FourThree`) is one, so songs have a 4:3 picture already and the other screens do not. A 4:3 mode would draw a 960 x 720 stage on
every screen and move the elements that fall outside it inward, keeping their shapes.

### To decide

- **The stage:** the middle 960 of the 1280, with positions for the elements near the edges, per Lumen movie. Layouts
  already hold per-element positions in songs (`ChartModFile`, one constant key a track); other screens have no
  equivalent.
- **Backgrounds:** cropped to 960, or scaled to cover.
- **The note lane:** notes run from the stage's right edge to the judge circle, so a 960 stage shortens the lane and
  notes are on screen for less time at the same scroll speed. Either move the left-hand panel to keep the lane's
  length, or accept the shorter lane.
- **Screens:** attract, entry, song select, songs, results, menus. Arcade too? Layouts skip arcade today.
- **The squeeze:** replace `camera.aspect` 0.75 with the 4:3 mode, or keep both.

### Resolution

From Pinedra's docs (`02-the-gpu.md`, `06-environment.md`). The fill times for 480 x 360 and 960 x 720 are scaled
from the docs' 640 x 480 and 1280 x 720 figures by pixel count.

| Window | Shown on | Stage scale | Fill, one full-screen layer |
| --- | --- | --- | --- |
| 640 x 480 | Every TV; 15 kHz CRTs (480i, or 240p with `PND_240P=1`); soft on HDMI (1.5 times at 720p) | 2/3 | about 3 ms |
| 480 x 360 | HDMI, sharp at 720p and 1080p; not CRTs | 1/2 | about 1.7 ms |
| 960 x 720 | HDMI, sharp at 720p | 1 | about 6.8 ms |

640 x 480 is the one to support: CRTs need it, and it is the GL renderer's default window. 480 x 360 is an option for
HDMI: half-size art at 1:1 and less fill than today's 640 x 360. 960 x 720 needs full-size art (below), so it is out.

**Art size.** `GlRenderDevice` uses half-size art when the stage is 360 lines or fewer. A 4:3 stage at 640 x 480 is
480 lines, so that rule would pick full size. Full size does not fit: before the texture pack, one board run's song
held 873 textures, 56 MiB at half size (`Profile scene gameplay`, board log). Full size is up to 4 times that, against
the core's 168 MB or so for textures. So either keep half-size art at 480 lines, magnified by 4/3 (sizes round up to
powers of two, so many textures are already above half), or add a size in between, with its own pack. Keeping half
size means one pack serves both shapes.

### Rendering cost: measure first

No song has been timed on the board yet. The 640 x 480 benchmark (16:9, letterboxed) was stopped by the memory
watchdog on entering the song, before the texture pack existed. Its attract logo ran at about 135 fps (median frame
4.7 to 4.9 ms), but that is a light scene.

1. A baseline: the benchmark's song on the board at 640 x 360, 16:9, with the pack.
2. The same at 640 x 480 under a 4:3 layout. The squeeze fills the whole 640 x 480 window, so this measures the 4:3
   fill cost before any element moves.
3. `PND_STATS=1` for draws and state changes a frame, and the benchmark's `gpu` column.

If a frame does not fit in 16.7 ms (60 Hz), the candidates are:

- Skip layers wholly covered by an opaque one, to cut overdraw.
- `PND_240P=1` on 15 kHz CRTs, which draws half the lines.
- Fewer draws, through more batching (`RenderQuadRules.SameBatch`).
- Smaller art.
