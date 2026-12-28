using System.Runtime.InteropServices;

namespace Waddamburo.Platform.Sdl;

/// <summary>The C library calls behind the MiSTer's input and the placing of threads (Linux only).</summary>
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

    [LibraryImport("libc", EntryPoint = "sched_setaffinity")]
    private static partial int SetAffinity(int pid, nint size, nuint* mask);

    [LibraryImport("libc", EntryPoint = "setpriority")]
    private static partial int SetPriority(int which, int id, int nice);

    /// <summary>Thread <paramref name="threadId"/>'s nice level (-20 first, 19 last; below its own only for root).</summary>
    public static void SetNice(int threadId, int nice) => _ = SetPriority(0, threadId, nice);

    [LibraryImport("libc", EntryPoint = "getpriority")]
    private static partial int GetPriority(int which, int id);

    /// <summary>Thread <paramref name="threadId"/>'s nice level (-1 also for a thread that ended).</summary>
    public static int Nice(int threadId) => GetPriority(0, threadId);

    [LibraryImport("libc", EntryPoint = "gettid")]
    private static partial int ThreadId();

    /// <summary>Thread <paramref name="threadId"/> runs on <paramref name="cores"/> (a bit each) only.</summary>
    public static void SetCores(int threadId, uint cores)
    {
        nuint mask = cores;
        _ = SetAffinity(threadId, sizeof(nuint), &mask);
    }

    /// <summary>The calling thread's id in the kernel (/proc/self/task).</summary>
    public static int CurrentThreadId() => ThreadId();
}
