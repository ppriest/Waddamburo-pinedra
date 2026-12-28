using System.Buffers;
using System.IO.MemoryMappedFiles;

namespace Waddamburo.Formats.IO;

/// <summary>
/// A file mapped read-only into memory. Its pages belong to the file, not to the process: the OS reads them on
/// first use, can drop the ones not in use under memory pressure (a later read brings them back), and shares them
/// between every mapping of the file. A slice of <see cref="Map"/>'s result keeps the whole mapping alive, and the
/// mapping goes once no slice is left (there is no explicit release: a slice could still be reading it).
/// </summary>
public sealed unsafe class MappedFileMemory : MemoryManager<byte>
{
    private readonly MemoryMappedViewAccessor _view;
    private readonly byte* _pointer;
    private readonly int _length;

    private MappedFileMemory(MemoryMappedViewAccessor view, int length)
    {
        _view = view;
        _length = length;
        byte* pointer = null;
        view.SafeMemoryMappedViewHandle.AcquirePointer(ref pointer);
        _pointer = pointer + view.PointerOffset;
    }

    // Ordinary finalizers run before the view handle's critical one, which then unmaps the view. A span does not
    // keep this alive: read a slice's span only while its holder (archive, movie view, texture) is still referenced.
#pragma warning disable CA2015
    ~MappedFileMemory() => _view.SafeMemoryMappedViewHandle.ReleasePointer();
#pragma warning restore CA2015

    /// <summary>The file's bytes, mapped (empty for an empty file).</summary>
    public static ReadOnlyMemory<byte> Map(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var length = stream.Length;
        if (length == 0)
            return ReadOnlyMemory<byte>.Empty;
        if (length > int.MaxValue)
            throw new InvalidDataException($"{path} is too large to map ({length} bytes).");
        // The view outlives the file object and its stream (a mapping keeps its file open).
        using var file = MemoryMappedFile.CreateFromFile(stream, null, 0, MemoryMappedFileAccess.Read,
            HandleInheritability.None, leaveOpen: false);
        return new MappedFileMemory(file.CreateViewAccessor(0, length, MemoryMappedFileAccess.Read), (int)length).Memory;
    }

    /// <summary>
    /// Tells the OS how mapped bytes (address, length) will be read: all of them soon, or here and there. Set where the files
    /// are on a slow disk (the MiSTer's SD card); without it the OS reads ahead as it sees fit.
    /// </summary>
    public static Action<nint, nint, bool>? Advise { get; set; }

    /// <summary>Bytes of a mapped file that will be read soon: the OS starts reading them, and only them, in the background.</summary>
    public static void WillNeed(ReadOnlyMemory<byte> bytes) => advise(bytes, soon: true);

    /// <summary>
    /// Mapped bytes read here and there from now on: a read that finds its page missing brings in that page, not the 128 KiB
    /// around it.
    /// </summary>
    public static void ReadsSparsely(ReadOnlyMemory<byte> bytes) => advise(bytes, soon: false);

    private static void advise(ReadOnlyMemory<byte> bytes, bool soon)
    {
        if (Advise is null || bytes.IsEmpty)
            return;
        using var pinned = bytes.Pin();
        Advise((nint)pinned.Pointer, bytes.Length, soon);
    }

    public override Span<byte> GetSpan() => new(_pointer, _length);

    public override MemoryHandle Pin(int elementIndex = 0) => new(_pointer + elementIndex);

    public override void Unpin()
    {
    }

    // Unmapped by the finalizer only: disposing would unmap memory a slice may still read.
    protected override void Dispose(bool disposing)
    {
    }
}
