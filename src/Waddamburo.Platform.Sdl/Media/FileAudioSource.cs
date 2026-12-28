namespace Waddamburo.Platform.Sdl.Media;

/// <summary>
/// A file decoded as it plays, opened on another thread: nothing until it is open, so for device voices only (see
/// <see cref="DecodingClipSource.ReadAhead"/>). Where a clip of the whole file would take too much memory.
/// </summary>
public sealed class FileAudioSource : IAudioStreamSource
{
    private readonly Task<BufferedAudioSource> _opening;

    public FileAudioSource(string path, SdlAudioFormat format, bool loop)
    {
        Format = format;
        _opening = Task.Run(() => new BufferedAudioSource(path, format, loop));
        _ = _opening.ContinueWith(task => Console.Error.WriteLine($"{Path.GetFileName(path)} is unavailable: {task.Exception!.InnerException!.Message}"),
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }

    public SdlAudioFormat Format { get; }

    public bool IsCompleted => _opening.IsFaulted || _opening.IsCompletedSuccessfully && _opening.Result.IsCompleted;

    public Exception? Failure => _opening.IsFaulted ? _opening.Exception!.InnerException
        : _opening.IsCompletedSuccessfully ? _opening.Result.Failure : null;

    public int Read(Span<float> interleavedDestination) =>
        _opening.IsCompletedSuccessfully ? _opening.Result.Read(interleavedDestination) : 0;

    // Closing waits for the block being decoded: not on the caller's time.
    public void Dispose() =>
        _opening.ContinueWith(static task => task.Result.Dispose(), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
}
