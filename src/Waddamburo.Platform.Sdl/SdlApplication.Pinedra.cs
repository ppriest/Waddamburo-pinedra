using SDL;
using Waddamburo.Formats.IO;
using Waddamburo.Platform.Sdl.Rendering;
using static SDL.SDL3;

namespace Waddamburo.Platform.Sdl;

// The MiSTer: Pinedra's GPU, its input ring (SDL sees no keyboard or pad there) and the core being left.
public sealed unsafe partial class SdlApplication
{
    private PinedraInput? _pinedraInput;
    private PinedraGlContext? _pinedra;
    private PinedraThreadPlacer? _threadPlacer;
    private bool _pinedraLeft;

    // WADDAMBURO_RENDERER=pinedra: OpenGL 1.x, on Pinedra's GPU where its libGL.so.1 is the one found (SDL then has its
    // dummy video only, for input and timing, at the GPU's size), else in an SDL OpenGL window.
    private PinedraGlContext? loadPinedra(ref int width, ref int height)
    {
        var (pinedraWidth, pinedraHeight) = PinedraGlContext.RequestedSize();
        if (PinedraGlContext.TryLoad(pinedraWidth, pinedraHeight) is not { } pinedra)
            return null;
        (width, height) = (pinedraWidth, pinedraHeight);
        if (OperatingSystem.IsLinux())
            MappedFileMemory.Advise = Libc.AdviseReading;
        if (Environment.GetEnvironmentVariable("SDL_VIDEO_DRIVER") is null)
            SDL_SetHint("SDL_VIDEO_DRIVER", "dummy");
        _pinedraInput = PinedraInput.TryOpen();
        Console.WriteLine(_pinedraInput is not null ? "Input: the Pinedra core's input ring."
            : "Input: no Pinedra input ring (a core before block version 3, or /dev/mem closed): keyboard and pads unread.");
        return pinedra;
    }

    private PinedraGlContext openPinedra(PinedraGlContext pinedra)
    {
        _pinedra = pinedra.Open();
        _threadPlacer = new PinedraThreadPlacer(Libc.CurrentThreadId());
        return _pinedra;
    }

    /// <summary>Whether the main thread only waits for work of other threads (a load): on the MiSTer they have its core too.</summary>
    public void ShareMainCore(bool share) => _threadPlacer?.Share(share);

    /// <summary>Whether a song plays: on the MiSTer its drum hits then come before the runtime's compiler.</summary>
    public void SongPlaying(bool playing) => _threadPlacer?.Playing(playing);

    // As closing the window: the player left for another core from MiSTer's menu.
    private bool pinedraCoreGone()
    {
        if (_pinedra?.CoreGone != true)
            return false;
        if (!_pinedraLeft)
            Console.WriteLine("Pinedra: another core was loaded; leaving.");
        _pinedraLeft = true;
        return true;
    }

    private void takePinedraInput(Action<SdlInput, ulong> press)
    {
        if (_pinedraInput is null)
            return;
        while (_pinedraInput.TryTake(out var input))
            if (input.Pressed)
                press(input.Input, input.TimestampNs);
            else
                inputUp(input.Input);
    }

    // The boot screens: only Escape counts.
    private bool pinedraEscape()
    {
        var escape = false;
        while (_pinedraInput is not null && _pinedraInput.TryTake(out var input))
            escape |= input.Pressed && input.Input == new SdlInput(SdlInputKind.Key, (int)SDL_Scancode.SDL_SCANCODE_ESCAPE);
        return escape;
    }
}
