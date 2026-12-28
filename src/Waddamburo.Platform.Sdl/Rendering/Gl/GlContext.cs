using System.Runtime.InteropServices;
using SDL;
using static SDL.SDL3;

namespace Waddamburo.Platform.Sdl.Rendering;

/// <summary>Where the OpenGL 1.x compositor draws: Pinedra's GPU, or an SDL OpenGL window.</summary>
internal abstract class GlContext : IDisposable
{
    public abstract string Name { get; }

    /// <summary>A GL function's address, 0 when there is none.</summary>
    public abstract nint Load(string function);

    public abstract (uint Width, uint Height) FramebufferSize();

    public abstract void SwapInterval(int interval);

    /// <summary>With a swap interval of 1, every frame is shown, in order, for one refresh of the screen.</summary>
    public virtual bool KeepsOrder => false;

    public abstract void Swap();

    public abstract void Dispose();
}

/// <summary>
/// Pinedra's GPU on the MiSTer through the SDK's libGL.so.1 (in the program's lib/), opened without SDL: SDL keeps its
/// dummy video driver, for input and timing.
/// </summary>
internal sealed unsafe class PinedraGlContext : GlContext
{
    private readonly nint _library;
    private readonly delegate* unmanaged<void> _swap;
    private readonly delegate* unmanaged<int, void> _swapInterval;
    private readonly delegate* unmanaged<void> _close;
    private readonly delegate* unmanaged<byte*, nint> _getProc;
    private readonly delegate* unmanaged<int> _coreGone;
    private readonly uint _width, _height;

    private PinedraGlContext(nint library, uint width, uint height)
    {
        _library = library;
        _width = width;
        _height = height;
        _swap = (delegate* unmanaged<void>)NativeLibrary.GetExport(library, "pnd_gl_swap");
        _swapInterval = (delegate* unmanaged<int, void>)NativeLibrary.GetExport(library, "pnd_gl_swap_interval");
        _close = (delegate* unmanaged<void>)NativeLibrary.GetExport(library, "pnd_gl_close");
        _getProc = (delegate* unmanaged<byte*, nint>)NativeLibrary.GetExport(library, "pnd_gl_get_proc");
        if (NativeLibrary.TryGetExport(library, "pnd_gl_core_gone", out var coreGone))
            _coreGone = (delegate* unmanaged<int>)coreGone;
    }

    /// <summary>The player loaded another core: nothing drawn reaches a screen any more, and the program should leave.</summary>
    public bool CoreGone => _coreGone != null && _coreGone() != 0;

    /// <summary>
    /// The framebuffer WADDAMBURO_PINEDRA_SIZE asks for ("640x360" fills a 16:9 TV on HDMI); 640 x 480 by default,
    /// which every TV and 15 kHz CRT shows, the 16:9 stage letterboxed in it.
    /// </summary>
    public static (int Width, int Height) RequestedSize()
    {
        if (Environment.GetEnvironmentVariable("WADDAMBURO_PINEDRA_SIZE") is { } size)
        {
            var parts = size.Split('x');
            if (parts.Length == 2 && int.TryParse(parts[0], out var width) && int.TryParse(parts[1], out var height)
                && width is > 0 and <= 2048 && height is > 0 and <= 2048)
                return (width, height);
            Console.Error.WriteLine($"WADDAMBURO_PINEDRA_SIZE '{size}' is not WIDTHxHEIGHT: 640x480.");
        }
        return (640, 480);
    }

    /// <summary>Pinedra's library when it is the one loaded as libGL.so.1 (it has pnd_gl_open); null elsewhere.</summary>
    public static PinedraGlContext? TryLoad(int width, int height)
    {
        if (!OperatingSystem.IsLinux() || !NativeLibrary.TryLoad("libGL.so.1", out var library))
            return null;
        if (NativeLibrary.TryGetExport(library, "pnd_gl_open", out _))
            return new PinedraGlContext(library, (uint)width, (uint)height);
        NativeLibrary.Free(library);
        return null;
    }

    /// <summary>Opens the GPU (the screen's mode follows the size).</summary>
    public PinedraGlContext Open()
    {
        var open = (delegate* unmanaged<int, int, int>)NativeLibrary.GetExport(_library, "pnd_gl_open");
        if (open((int)_width, (int)_height) == 0)
            throw new InvalidOperationException($"Pinedra's GPU did not open at {_width}x{_height}: its core is not loaded, or it cannot show that size.");
        return this;
    }

    public override string Name => "Pinedra";

    // OpenGL's own functions are the library's exports; extensions come from pnd_gl_get_proc.
    public override nint Load(string function)
    {
        if (NativeLibrary.TryGetExport(_library, function, out var address))
            return address;
        var name = System.Text.Encoding.ASCII.GetBytes(function + "\0");
        fixed (byte* bytes = name)
            return _getProc(bytes);
    }

    public override (uint Width, uint Height) FramebufferSize() => (_width, _height);

    public override void SwapInterval(int interval) => _swapInterval(interval);

    public override bool KeepsOrder => true;

    public override void Swap() => _swap();

    public override void Dispose() => _close();
}

/// <summary>An SDL window's OpenGL compatibility context: the fixed-function compositor on a PC, for testing it.</summary>
internal sealed unsafe class SdlGlContext : GlContext
{
    private readonly SDL_Window* _window;
    private SDL_GLContextState* _context;

    /// <summary>Before the window is made (it needs SDL_WINDOW_OPENGL): a context with a stencil, as Pinedra's.</summary>
    public static void RequestAttributes()
    {
        SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_CONTEXT_PROFILE_MASK, (int)SDL_GLProfile.SDL_GL_CONTEXT_PROFILE_COMPATIBILITY);
        SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_DOUBLEBUFFER, 1);
        SDL_GL_SetAttribute(SDL_GLAttr.SDL_GL_STENCIL_SIZE, 8);
    }

    public SdlGlContext(SDL_Window* window)
    {
        _window = window;
        _context = SDL_GL_CreateContext(window);
        if (_context is null)
            throw new InvalidOperationException($"Failed to create an OpenGL context: {SDL_GetError()}");
    }

    public override string Name => "SDL OpenGL";

    public override nint Load(string function) => SDL_GL_GetProcAddress(function);

    public override (uint Width, uint Height) FramebufferSize()
    {
        int width, height;
        SDL_GetWindowSizeInPixels(_window, &width, &height);
        return ((uint)Math.Max(1, width), (uint)Math.Max(1, height));
    }

    public override void SwapInterval(int interval) => SDL_GL_SetSwapInterval(interval);

    public override void Swap() => SDL_GL_SwapWindow(_window);

    public override void Dispose()
    {
        if (_context is null)
            return;
        SDL_GL_DestroyContext(_context);
        _context = null;
    }
}
