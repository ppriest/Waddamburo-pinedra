using System.Runtime.InteropServices;

namespace Waddamburo.Platform.Sdl;

/// <summary>The C library calls behind the MiSTer's input and its mapped files (Linux only).</summary>
internal static unsafe partial class Libc
{
    public const int ReadOnly = 0, Sync = 0x101000, CloseOnExec = 0x80000; // O_*
    public const int ProtRead = 1, MapShared = 1;

    [LibraryImport("libc", EntryPoint = "open", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    public static partial int Open(string path, int flags);

    [LibraryImport("libc", EntryPoint = "read", SetLastError = true)]
    public static partial nint Read(int fd, byte* buffer, nint count);

    [LibraryImport("libc", EntryPoint = "close")]
    public static partial int Close(int fd);

    // off_t is the word size on armhf and x64 (no _FILE_OFFSET_BITS=64 in libc's own mmap).
    [LibraryImport("libc", EntryPoint = "mmap", SetLastError = true)]
    public static partial nint Map(nint address, nint length, int protection, int flags, int fd, nint offset);

    [LibraryImport("libc", EntryPoint = "munmap")]
    public static partial int Unmap(nint address, nint length);

    [LibraryImport("libc", EntryPoint = "usleep")]
    public static partial int Sleep(uint microseconds);

    [LibraryImport("libc", EntryPoint = "madvise")]
    private static partial int Advise(nint address, nint length, int advice);

    /// <summary>Mapped bytes will be read soon, all of them (MADV_WILLNEED), or here and there (MADV_RANDOM).</summary>
    public static void AdviseReading(nint address, nint length, bool soon)
    {
        var inPage = address & (Environment.SystemPageSize - 1);
        _ = Advise(address - inPage, length + inPage, soon ? 3 : 1); // (a hint: refused, all works as before)
    }
}
