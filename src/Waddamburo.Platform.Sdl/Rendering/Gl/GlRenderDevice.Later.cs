using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Waddamburo.Platform.Sdl.Rendering;

// Textures whose pixels come while the game goes on: a thread of their own reads and unpacks them in the order they were
// asked for, and each frame sends a few to the GPU. One that is drawn before its turn is made then.
internal sealed unsafe partial class GlRenderDevice
{
    // Unpacked and waiting for a frame to take them, at most (one more may be over it).
    private const long MadeAhead = 4 << 20;
    private static readonly TimeSpan MovingBudget = TimeSpan.FromMilliseconds(2), StillBudget = TimeSpan.FromMilliseconds(12);

    internal enum LaterState { Waiting, Making, Made, Taken }

    internal sealed class LaterPixels(GlTexture texture, TexturePixels pixels)
    {
        public GlTexture Texture { get; } = texture;
        public TexturePixels Pixels { get; } = pixels;
        public int Size { get; } = checked((int)(texture.Width * texture.Height * 4));
        public LaterState State { get; set; }
        public nint Made { get; set; }
    }

    private readonly object _laterLock = new();
    private readonly Queue<LaterPixels> _laterWaiting = new(), _laterMade = new();
    private long _laterMadeBytes;
    private Thread? _laterThread;
    private bool _laterStop;
    private int _laterCount, _madeInFrame;

    public bool Still { get; set; }

    public int TexturesToCome => _laterCount;

    public RenderTextureId UploadRgba8Later(uint width, uint height, TexturePixels pixels)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(pixels);
        ArgumentOutOfRangeException.ThrowIfZero(width);
        ArgumentOutOfRangeException.ThrowIfZero(height);
        var texture = create();
        size(texture, width, height);
        var later = texture.Later = new LaterPixels(texture, pixels);
        _laterCount++;
        lock (_laterLock)
        {
            _laterWaiting.Enqueue(later);
            Monitor.PulseAll(_laterLock);
        }
        if (_laterThread is null)
        {
            _laterThread = new Thread(makeLater) { IsBackground = true, Name = "Textures" };
            _laterThread.Start();
        }
        return add(texture);
    }

    private void makeLater()
    {
        while (true)
        {
            LaterPixels? later;
            lock (_laterLock)
            {
                while (!_laterStop && (_laterWaiting.Count == 0 || _laterMadeBytes >= MadeAhead))
                    Monitor.Wait(_laterLock);
                if (_laterStop)
                    return;
                later = _laterWaiting.Dequeue();
                if (later.State != LaterState.Waiting)
                    continue;
                later.State = LaterState.Making;
            }
            var made = make(later);
            lock (_laterLock)
            {
                later.Made = made;
                later.State = LaterState.Made;
                _laterMade.Enqueue(later);
                _laterMadeBytes += later.Size;
                Monitor.PulseAll(_laterLock);
            }
        }
    }

    private static nint make(LaterPixels later)
    {
        var made = (nint)NativeMemory.Alloc((nuint)later.Size);
        later.Pixels(new Span<byte>((void*)made, later.Size));
        return made;
    }

    // The pixels, for the caller to free: the thread's, or made here when it has not begun them (0: they are not wanted).
    private nint take(LaterPixels later, bool wanted = true)
    {
        lock (_laterLock)
        {
            while (later.State == LaterState.Making)
                Monitor.Wait(_laterLock);
            var state = later.State;
            later.State = LaterState.Taken;
            if (state == LaterState.Made)
            {
                _laterMadeBytes -= later.Size;
                Monitor.PulseAll(_laterLock);
                return later.Made;
            }
        }
        return wanted ? make(later) : 0;
    }

    // Main thread, each frame: what the thread has made goes to the GPU, for as long as the budget lasts. While nothing
    // moves, this thread makes some itself once those are gone: it would only wait for the screen.
    private void uploadLater()
    {
        if (_laterCount == 0)
            return;
        var start = Stopwatch.GetTimestamp();
        do
        {
            LaterPixels? later;
            lock (_laterLock)
                do
                    if (!_laterMade.TryDequeue(out later) && !(Still && _laterWaiting.TryDequeue(out later)))
                        return;
                while (later.State is not (LaterState.Made or LaterState.Waiting));
            defineLater(later.Texture);
        }
        while (Stopwatch.GetElapsedTime(start) < (Still ? StillBudget : MovingBudget));
    }

    private void defineLater(GlTexture texture)
    {
        var later = texture.Later!;
        var made = take(later);
        texture.Later = null;
        _laterCount--;
        bind(texture.Name);
        define(texture, texture.Width, texture.Height, new ReadOnlySpan<byte>((void*)made, later.Size));
        NativeMemory.Free((void*)made);
    }

    // The texture goes, or gets other pixels, before its own came.
    private void forgetLater(GlTexture texture)
    {
        if (texture.Later is not { } later)
            return;
        texture.Later = null;
        _laterCount--;
        NativeMemory.Free((void*)take(later, wanted: false));
    }

    private void stopLater()
    {
        lock (_laterLock)
        {
            _laterStop = true;
            Monitor.PulseAll(_laterLock);
        }
        _laterThread?.Join();
    }
}
