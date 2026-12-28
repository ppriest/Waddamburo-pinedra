using Waddamburo.Platform.Sdl;

namespace Waddamburo.App.Tests;

public sealed class PinedraInputTests
{
    [Theory]
    [InlineData(5u, 5u, 5u)] // nothing new
    [InlineData(5u, 7u, 5u)]
    [InlineData(5u, 1000u, 744u)] // more came than the ring holds
    [InlineData(5u, 1u, 0u)] // a core loaded since, whatever the last one left as its count
    [InlineData(0x7FFFFF00u, 1u, 0u)]
    [InlineData(0x90000000u, 1u, 0u)]
    [InlineData(0xFFFFFFFFu, 2u, 0u)]
    public void TheRingIsReadFromTheOldestEventNotYetTaken(uint next, uint count, uint expected) =>
        Assert.Equal(expected, PinedraInput.Next(next, count));
}
