using System.Runtime.InteropServices;

namespace Waddamburo.Platform.Sdl.Media;

/// <summary>
/// Samples outside the managed heap: an array of this size is a large object there, and those bring on full collections.
/// Freed when disposed, or once nothing refers to it: keep it alive (<see cref="GC.KeepAlive"/>) while its span is in use.
/// </summary>
internal sealed unsafe class SampleMemory<T> : IDisposable where T : unmanaged
{
    private T* _samples;

    public SampleMemory(int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        _samples = (T*)NativeMemory.Alloc((nuint)Math.Max(1, length), (nuint)sizeof(T));
        Length = length;
    }

    ~SampleMemory() => free();

    public int Length { get; private set; }

    /// <summary>Whatever was there before until written.</summary>
    public Span<T> Span => new(_samples, Length);

    /// <summary>A copy of another length: longer ones keep the end unwritten.</summary>
    public SampleMemory<T> Resized(int length)
    {
        var other = new SampleMemory<T>(length);
        Span[..Math.Min(length, Length)].CopyTo(other.Span);
        GC.KeepAlive(this);
        return other;
    }

    public void Dispose()
    {
        free();
        GC.SuppressFinalize(this);
    }

    private void free()
    {
        NativeMemory.Free(_samples);
        _samples = null;
        Length = 0;
    }
}
