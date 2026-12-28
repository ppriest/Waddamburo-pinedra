using Waddamburo.Platform.Sdl.Media;

namespace Waddamburo.App.Tests;

/// <summary>A clip kept in 16 bits plays as one kept in floats does.</summary>
public sealed class Pcm16ClipTests
{
    private static readonly float[] Tone = [.. Enumerable.Range(0, 2000).Select(static at => 0.9f * MathF.Sin(at * 0.07f) * (at % 2 == 0 ? 1 : 0.4f))];

    [Theory]
    [InlineData(1f, 0f, 0)]
    [InlineData(0.5f, 0f, 0)]
    [InlineData(1.7f, 0f, 3)]
    [InlineData(1f, -90f, 0)]
    [InlineData(1f, 90f, 0)]
    [InlineData(0.8f, 35f, 5)]
    public void ItsGainPanAndDelayMatch(float gain, float pan, int delay)
    {
        var format = new SdlAudioFormat(1000, 2);
        AudioClip changed(SdlAudioFormat format) => new AudioClip(format, Tone, new AudioLoopRegion(10, 900))
            .WithPan(pan).WithLeadingSilence(TimeSpan.FromMilliseconds(delay)).WithGain(gain);
        var (wanted, clip) = (changed(format), changed(format with { Pcm16Clips = true }));
        Assert.Equal(wanted.FrameCount, clip.FrameCount);
        Assert.Equal(wanted.LoopRegion, clip.LoopRegion);
        Assert.Equal(wanted.Pan, clip.Pan);
        var (expected, actual) = (wanted.Samples.ToArray(), clip.Samples.ToArray());
        for (var index = 0; index < expected.Length; index++)
            Assert.InRange(actual[index] - expected[index], -2f / 32768 * MathF.Max(1, gain), 2f / 32768 * MathF.Max(1, gain));
    }
}
