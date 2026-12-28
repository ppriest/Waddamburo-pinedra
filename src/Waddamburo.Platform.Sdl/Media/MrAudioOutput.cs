using System.Runtime.InteropServices;

namespace Waddamburo.Platform.Sdl.Media;

/// <summary>
/// The MiSTer's sound (/dev/MrAudio, 16-bit stereo at 48 kHz) through the native waddamburo_mister library
/// (native/mister): its own thread mixes the streams and the direct voices into the device.
/// </summary>
public sealed unsafe partial class MrAudioOutput : IVoiceAudioOutput
{
    public const string DevicePath = "/dev/MrAudio";
    private const string Library = "waddamburo_mister";
    private const int Rate = 48000, Channels = 2, Period = 512;

    private readonly object _gate = new();
    private nint _sound;

    private MrAudioOutput(nint sound, int devicePeriods)
    {
        _sound = sound;
        DeviceQueuedFrames = devicePeriods * Period;
    }

    /// <summary>The device, or null off the MiSTer.</summary>
    public static MrAudioOutput? TryOpen()
    {
        if (!OperatingSystem.IsLinux() || !File.Exists(DevicePath))
            return null;
        // Pinedra's libGL.so.1 is loaded already (the renderer); elsewhere it has no such call.
        delegate* unmanaged<int> coreGone = null;
        if (NativeLibrary.TryLoad("libGL.so.1", out var library) && NativeLibrary.TryGetExport(library, "pnd_gl_core_gone", out var address))
            coreGone = (delegate* unmanaged<int>)address;
        var periods = MrAudioOutput.periods();
        var sound = open(DevicePath, periods * Period, coreGone);
        return sound == 0 ? null : new MrAudioOutput(sound, periods);
    }

    // PND_AUDIO_MS rounded to whole periods, 2 to 24 (21 to 256 ms), as Pinedra's driver takes it.
    private static int periods()
    {
        const int fallback = 2;
        if (Environment.GetEnvironmentVariable("PND_AUDIO_MS") is not { Length: > 0 } text)
            return fallback;
        var periods = int.TryParse(text, out var ms) && ms is > 0 and < 10000 ? (ms * (Rate / 1000) + Period / 2) / Period : 0;
        if (periods is >= 2 and <= 24)
            return periods;
        Console.Error.WriteLine($"Audio: PND_AUDIO_MS={text} not taken (2 to 24 periods of {Period} frames, about 21 to 256 ms).");
        return fallback;
    }

    // The board has under 500 MiB for everything.
    public SdlAudioFormat Format { get; } = new(Rate, Channels, Pcm16Clips: true);
    public SdlAudioFormat HardwareFormat => Format;
    public int HardwareBufferFrames => Period;
    public string Driver => DevicePath;

    /// <summary>What the device itself is kept filled to: the delay of a direct voice (a drum hit).</summary>
    public int DeviceQueuedFrames { get; }

    /// <summary>A blocking collection of the whole heap took up to 1.7 s.</summary>
    public TimeSpan StreamAhead => TimeSpan.FromSeconds(2);

    // The streams count their own frames.
    public ulong SubmittedFrames => 0;
    public ulong QueuedFrames => 0;

    public IDirectVoice CreateDirectVoice() => new Voice(this);

    public IVoiceChannel CreateVoiceStream()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_sound == 0, this);
            return new Channel(this, stream(_sound));
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_sound == 0)
                return;
            close(_sound);
            _sound = 0;
        }
    }

    // The library keeps a copy of the voice's clip (sent with its first hit): a hit sends no samples.
    private sealed class Voice(MrAudioOutput output) : IDirectVoice
    {
        private int? _id;

        public bool IsPlaying
        {
            get
            {
                lock (output._gate)
                    return output._sound != 0 && _id is { } id && playing(output._sound, id) != 0;
            }
        }

        public void Play(ReadOnlySpan<float> samples, float gain)
        {
            lock (output._gate)
            {
                if (output._sound == 0)
                    return;
                if (_id is null)
                    fixed (float* source = samples)
                        _id = voice(output._sound, source, samples.Length / Channels);
                play(output._sound, _id.Value, gain);
            }
        }

        // A clip kept in 16 bits is turned into floats for the first hit only.
        public void Play(AudioClip clip, float gain)
        {
            if (_id is not null)
            {
                Play(default(ReadOnlySpan<float>), gain);
                return;
            }
            using var samples = new SampleMemory<float>(clip.FrameCount * Channels);
            Play(clip.Frames(0, clip.FrameCount, samples.Span), gain);
        }

        public void FadeOut(int fadeFrames)
        {
            lock (output._gate)
                if (output._sound != 0 && _id is { } id)
                    stop(output._sound, id, fadeFrames);
        }
    }

    // id -1: no room for another stream. It takes nothing and is over at once.
    private sealed class Channel(MrAudioOutput output, int id) : IVoiceChannel
    {
        private float _gain = 1f;
        private bool _paused;

        public ulong SubmittedFrames { get; private set; }

        public ulong QueuedFrames
        {
            get
            {
                lock (output._gate)
                    return output._sound == 0 ? 0 : (ulong)queued(output._sound, id);
            }
        }

        public void Put(ReadOnlySpan<float> interleavedSamples)
        {
            lock (output._gate)
            {
                if (output._sound == 0)
                    return;
                fixed (float* samples = interleavedSamples)
                    SubmittedFrames += (ulong)put(output._sound, id, samples, interleavedSamples.Length / Channels);
            }
        }

        public void Put(ReadOnlySpan<short> interleavedSamples, float scale)
        {
            lock (output._gate)
            {
                if (output._sound == 0)
                    return;
                fixed (short* samples = interleavedSamples)
                    SubmittedFrames += (ulong)putPcm(output._sound, id, samples, interleavedSamples.Length / Channels, scale);
            }
        }

        public float Gain
        {
            get => _gain;
            set
            {
                if (value == _gain)
                    return;
                _gain = value;
                lock (output._gate)
                    if (output._sound != 0)
                        gain(output._sound, id, value);
            }
        }

        public bool Paused
        {
            get => _paused;
            set
            {
                if (value == _paused)
                    return;
                _paused = value;
                lock (output._gate)
                    if (output._sound != 0)
                        bind(output._sound, id, value ? 0 : 1);
            }
        }

        public void Destroy()
        {
            lock (output._gate)
                if (output._sound != 0)
                    free(output._sound, id);
        }
    }

    [LibraryImport(Library, EntryPoint = "waddamburo_sound_open", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint open(string path, int deviceFrames, delegate* unmanaged<int> gone);

    [LibraryImport(Library, EntryPoint = "waddamburo_sound_close")]
    private static partial void close(nint sound);

    [LibraryImport(Library, EntryPoint = "waddamburo_sound_stream")]
    private static partial int stream(nint sound);

    [LibraryImport(Library, EntryPoint = "waddamburo_sound_free")]
    private static partial void free(nint sound, int stream);

    [LibraryImport(Library, EntryPoint = "waddamburo_sound_put")]
    private static partial int put(nint sound, int stream, float* samples, int frames);

    [LibraryImport(Library, EntryPoint = "waddamburo_sound_put_pcm")]
    private static partial int putPcm(nint sound, int stream, short* samples, int frames, float scale);

    [LibraryImport(Library, EntryPoint = "waddamburo_sound_queued")]
    private static partial int queued(nint sound, int stream);

    [LibraryImport(Library, EntryPoint = "waddamburo_sound_gain")]
    private static partial void gain(nint sound, int stream, float gain);

    [LibraryImport(Library, EntryPoint = "waddamburo_sound_bind")]
    private static partial void bind(nint sound, int stream, int bound);

    [LibraryImport(Library, EntryPoint = "waddamburo_sound_voice")]
    private static partial int voice(nint sound, float* samples, int frames);

    [LibraryImport(Library, EntryPoint = "waddamburo_sound_play")]
    private static partial void play(nint sound, int voice, float gain);

    [LibraryImport(Library, EntryPoint = "waddamburo_sound_stop")]
    private static partial void stop(nint sound, int voice, int fadeFrames);

    [LibraryImport(Library, EntryPoint = "waddamburo_sound_playing")]
    private static partial int playing(nint sound, int voice);
}
