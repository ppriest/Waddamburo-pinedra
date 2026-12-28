using System.Diagnostics;
using Waddamburo.Platform.Sdl.Timing;

namespace Waddamburo.Architecture.Tests;

public sealed class FramePacerTests
{
    private static readonly long s_ms = Stopwatch.Frequency / 1000;
    private static readonly long s_refresh = Stopwatch.Frequency / 60;

    private static double[] steps(FramePacer pacer, IEnumerable<long> starts)
    {
        var due = starts.Select(pacer.Start).ToArray();
        return [.. due.Zip(due.Skip(1), static (from, to) => (to - from) * 1000d / Stopwatch.Frequency)];
    }

    // Frames on a 60 Hz beat, each late by what the pattern says.
    private static IEnumerable<long> frames(int count, params double[] lateMs) =>
        Enumerable.Range(0, count).Select(frame => Stopwatch.Frequency + frame * s_refresh + (long)(lateMs[frame % lateMs.Length] * s_ms));

    [Fact]
    public void UnevenStartsMakeEvenSteps()
    {
        var made = steps(new FramePacer(TimeSpan.FromSeconds(1 / 60d)), frames(400, 0, 5, 1, 0, 6, 0, 2));
        Assert.All(made.Skip(60), static step => Assert.InRange(step, 16.2, 17.2));
    }

    [Fact]
    public void ARefreshOffTheNominalOneIsFollowed()
    {
        var pacer = new FramePacer(TimeSpan.FromSeconds(1 / 60d));
        var start = 0L;
        var due = 0L;
        for (var frame = 0; frame < 6000; frame++)
            due = pacer.Start(start = Stopwatch.Frequency + (long)(frame * Stopwatch.Frequency / 59.97));
        Assert.InRange((start - due) * 1000d / Stopwatch.Frequency, -.5, .5);
    }

    [Fact]
    public void AMissedRefreshIsMadeUpForInSmallSteps()
    {
        var starts = frames(100, 0).Concat(frames(200, 0).Skip(100).Select(static start => start + s_refresh)).ToArray();
        var pacer = new FramePacer(TimeSpan.FromSeconds(1 / 60d));
        Assert.All(steps(pacer, starts).Skip(30), static step => Assert.InRange(step, 16.5, 17.8));
        Assert.InRange((pacer.Start(starts[^1] + s_refresh) - starts[^1] - s_refresh) * 1000d / Stopwatch.Frequency, -.5, .5);
    }

    [Fact]
    public void FramesSlowerThanTheScreenAreDueWhenTheyStart()
    {
        var pacer = new FramePacer(TimeSpan.FromSeconds(1 / 60d));
        foreach (var start in frames(60, 0))
            pacer.Start(start);
        var last = Stopwatch.Frequency + 59 * s_refresh;
        var behind = Enumerable.Range(1, 100).Select(frame => last + frame * s_refresh * 5 / 3).Select(start => start - pacer.Start(start)).ToArray();
        Assert.All(behind.Skip(3), static late => Assert.Equal(0, late));
    }

    [Fact]
    public void TimeNeverGoesBack()
    {
        var random = new Random(1);
        var pacer = new FramePacer(TimeSpan.FromSeconds(1 / 60d));
        long start = Stopwatch.Frequency, before = 0;
        for (var frame = 0; frame < 20_000; frame++)
        {
            start += (long)(random.NextDouble() * random.NextDouble() * 60 * s_ms);
            var due = pacer.Start(start);
            Assert.True(due >= before);
            before = due;
        }
    }
}
