using Bgfx;
using static SDL.SDL3;

namespace Waddamburo.Platform.Sdl.Rendering;

// What bgfx says of itself, for logs, reports and the recorder.
internal sealed unsafe partial class RenderDevice
{
    public string Name => BgfxSupport.RendererName;

    public string TextureUsage => BgfxSupport.TextureUsage;

    public void SetVsync(bool vsync) => BgfxSupport.SetVsync(vsync);

    public IReadOnlyList<string> Describe()
    {
        var caps = bgfx.get_caps();
        var renderer = $"renderer\t{BgfxSupport.RendererName}, GPU {SystemInfo.Vendor(caps->vendorId.ToString(System.Globalization.CultureInfo.InvariantCulture))} "
            + $"{caps->vendorId:x4}:{caps->deviceId:x4}";
        var stats = bgfx.get_stats();
        var mode = SDL_GetCurrentDisplayMode(SDL_GetDisplayForWindow(_window));
        return [renderer, $"display\tbackbuffer {stats->width}x{stats->height}, display mode "
            + (mode is null ? "?" : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{mode->w}x{mode->h} @ {mode->refresh_rate:F1} Hz"))];
    }

    // The last presented frame as bgfx saw it: GPU-bound, submit-bound or waiting on the swapchain.
    public string Stats()
    {
        var stats = bgfx.get_stats();
        double ms(long ticks, long frequency) => frequency == 0 ? 0 : ticks * 1000.0 / frequency;
        // Reports are read by scripts: decimal points whatever the player's locale.
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"; bgfx {stats->numDraw} draws, gpu {ms(stats->gpuTimeEnd - stats->gpuTimeBegin, stats->gpuTimerFreq):F1} ms, "
            + $"submit {ms(stats->cpuTimeEnd - stats->cpuTimeBegin, stats->cpuTimerFreq):F1} ms, "
            + $"wait render {ms(stats->waitRender, stats->cpuTimerFreq):F1} ms; "
            + $"{stats->width}x{stats->height}, textures {stats->textureMemoryUsed / 1048576}, targets {stats->rtMemoryUsed / 1048576} MiB; ")
            + string.Join(", ", Enumerable.Range(0, stats->numViews).Select(index =>
            {
                var view = stats->viewStats[index];
                return string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"view {view.view} {ms(view.gpuTimeEnd - view.gpuTimeBegin, stats->gpuTimerFreq):F1} ms");
            }));
    }
}
