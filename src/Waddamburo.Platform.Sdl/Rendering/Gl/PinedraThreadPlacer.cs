namespace Waddamburo.Platform.Sdl.Rendering;

/// <summary>
/// Pinedra's driver pins the thread that opens its context (the main thread) to the first core, and threads started
/// from it afterwards inherit that core: the runtime's own (its compiler, the thread pool, the collector's) would share
/// the main thread's core. The driver's model is the main thread alone there, everything else on the second core
/// (Pinedra SDK, docs/07-debugging.md, "Threads and cores"). This moves the game's other threads to the second core as
/// they appear, once a second; SDL's audio and timer threads (by name) are left to the driver, which places them.
/// While the main thread only waits for the others (<see cref="Share"/>) they have the first core too: MiSTer's main
/// program keeps the second one busy and takes half of it from them.
/// That program also hands on the drum hits, and waits for its turn behind the game's threads. In a song
/// (<see cref="Playing"/>) the runtime's compiler comes after it: MiSTer waited 0.8 ms at a time, 1.8 to 3.2 ms with all
/// at one level. The sound comes before both.
/// The main thread comes before everything else on its core: MiSTer's other programs run there too, and at one level with
/// them it waited for its turn a fifth of the time in a song. A thread started from it inherits that and is put back.
/// </summary>
internal sealed class PinedraThreadPlacer : IDisposable
{
    private const uint SecondCore = 0b10, BothCores = 0b11;
    private const int MainNice = -15;
    private readonly int _main;
    private readonly HashSet<int> _placed = [];
    private readonly ManualResetEventSlim _stop = new();
    private uint _cores = BothCores;
    private bool _playing;

    public PinedraThreadPlacer(int mainThreadId)
    {
        _main = mainThreadId;
        Libc.SetNice(_main, MainNice);
        new Thread(run) { IsBackground = true, Name = "Thread placer" }.Start();
    }

    private void run()
    {
        do
            place();
        while (!_stop.Wait(1000));
    }

    /// <summary>Whether the other threads may run on the main thread's core too, from now on. They may at first.</summary>
    public void Share(bool share)
    {
        var cores = share ? BothCores : SecondCore;
        if (cores == _cores)
            return; // (asked every frame, and the lock is held for as long as a look at every thread takes)
        lock (_placed)
        {
            _cores = cores;
            _placed.Clear();
            place();
        }
    }

    /// <summary>Whether a song plays: the drums come before the compiler.</summary>
    public void Playing(bool playing)
    {
        if (playing == _playing)
            return;
        lock (_placed)
        {
            _playing = playing;
            _placed.Clear();
            place();
        }
    }

    private void place()
    {
        lock (_placed)
            try
            {
                foreach (var task in Directory.EnumerateDirectories("/proc/self/task"))
                    place(task);
            }
            catch (IOException)
            {
            }
    }

    private void place(string task)
    {
        if (!int.TryParse(Path.GetFileName(task), out var id) || id == _main || !_placed.Add(id))
            return;
        string name;
        try
        {
            name = File.ReadAllText(Path.Combine(task, "comm"));
        }
        catch (IOException)
        {
            return; // ended meanwhile
        }
        if (Libc.Nice(id) == MainNice)
            Libc.SetNice(id, 0);
        if (name.StartsWith("SDLAudio", StringComparison.Ordinal))
            Libc.SetNice(id, -10); // as the driver's own thread
        else if (!name.StartsWith("SDLTimer", StringComparison.Ordinal))
            Libc.SetCores(id, _cores);
        if (name.StartsWith(".NET Tiered", StringComparison.Ordinal)) // (another one after each rest)
            Libc.SetNice(id, _playing ? 10 : 0);
    }

    public void Dispose() => _stop.Set();
}
