using System.Security.Cryptography;
using Waddamburo.Formats.IO;

namespace Waddamburo.Formats.Tests;

public sealed class Lz4BlockTests
{
    public static TheoryData<string, byte[]> Pictures()
    {
        var random = new Random(7);
        var noise = new byte[5000];
        random.NextBytes(noise);
        // A picture: transparent, a gradient, a repeated pattern of every period, noise between them.
        var picture = new List<byte>(new byte[40_000]);
        for (var step = 0; step < 3000; step++)
            picture.AddRange([(byte)(step / 12), 40, (byte)step, 255]);
        for (var period = 1; period < 40; period++)
            for (var at = 0; at < 300; at++)
                picture.Add((byte)(at % period * 7));
        picture.AddRange(noise.AsSpan(0, 700));
        picture.AddRange(picture.GetRange(41_000, 9000));
        return new()
        {
            { "one colour", [.. Enumerable.Repeat<byte[]>([10, 20, 30, 40], 70_000).SelectMany(static pixel => pixel)] },
            { "picture", [.. picture] },
            { "short", [.. Enumerable.Repeat((byte)9, 32)] },
            { "half noise", [.. noise, .. noise] },
        };
    }

    [Theory]
    [MemberData(nameof(Pictures))]
    public void WhatIsPackedUnpacksToTheSame(string name, byte[] data)
    {
        var packed = Lz4Block.Pack(data);
        Assert.NotNull(packed);
        Assert.True(packed.Length < data.Length, name);
        var unpacked = new byte[data.Length];
        Assert.True(Lz4Block.TryUnpack(packed, unpacked));
        Assert.Equal(data, unpacked);
    }

    [Fact]
    public void WhatDoesNotShrinkIsNotPacked()
    {
        Assert.Null(Lz4Block.Pack(RandomNumberGenerator.GetBytes(10_000)));
        Assert.Null(Lz4Block.Pack(new byte[8]));
    }

    // The format's own example of a block: "abc" and 17 more of it, then five literals.
    [Fact]
    public void ABlockMadeElsewhereUnpacks()
    {
        byte[] block = [0x3D, (byte)'a', (byte)'b', (byte)'c', 3, 0, 0x50, (byte)'v', (byte)'w', (byte)'x', (byte)'y', (byte)'z'];
        var unpacked = new byte[25];
        Assert.True(Lz4Block.TryUnpack(block, unpacked));
        Assert.Equal("abcabcabcabcabcabcabvwxyz"u8.ToArray(), unpacked);
    }

    [Theory]
    [MemberData(nameof(Pictures))]
    public void ADamagedBlockIsRefusedWithoutHarm(string name, byte[] data)
    {
        var packed = Lz4Block.Pack(data)!;
        var target = new byte[data.Length];
        Assert.False(Lz4Block.TryUnpack(packed, new byte[data.Length - 1]), name);
        Assert.False(Lz4Block.TryUnpack(packed, new byte[data.Length + 1]), name);
        Assert.False(Lz4Block.TryUnpack(packed.AsSpan(0, packed.Length - 1), target), name);
        var random = new Random(3);
        for (var round = 0; round < 2000; round++)
        {
            var damaged = packed.ToArray();
            damaged[random.Next(Math.Min(400, damaged.Length))] ^= (byte)(1 << random.Next(8));
            Lz4Block.TryUnpack(damaged, target); // whatever it answers, it stays inside
        }
    }
}
