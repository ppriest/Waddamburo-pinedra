using Waddamburo.Game;
using Waddamburo.Upscale;

namespace Waddamburo.App.Tests;

/// <summary>Textures made ahead for a renderer: told apart by their picture, found through the pack's index.</summary>
public sealed class PreparedTextureTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("waddamburo-pack-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static LumenTextureContent prepared(byte value, UInt128 hash = default) =>
        new(0, 2, 2, []) { Prepared = Enumerable.Repeat(value, 16).ToArray(), PreparedHash = hash };

    [Fact]
    public void PreparedPicturesOfOneSizeHashApart()
    {
        Assert.NotEqual(LumenMovieContent.Hash(prepared(1)), LumenMovieContent.Hash(prepared(2)));
        Assert.Equal(LumenMovieContent.Hash(prepared(1)), LumenMovieContent.Hash(prepared(1)));
        Assert.Equal((UInt128)77, LumenMovieContent.Hash(prepared(1, 77)));
    }

    [Fact]
    public void APackedPictureUnpacksForItsUploadAndADamagedOneIsLeftOut()
    {
        var pixels = Enumerable.Range(0, 64 * 32 * 4).Select(static at => (byte)(at / 64 * 3)).ToArray();
        var texture = new LumenTextureContent(0, 64, 32, []) { Prepared = Waddamburo.Formats.IO.Lz4Block.Pack(pixels) };
        Assert.True(texture.Prepared.Length < pixels.Length);
        var unpacked = new byte[pixels.Length];
        texture.PreparedPixels(unpacked);
        Assert.Equal(pixels, unpacked);
        Assert.Equal(pixels, texture.Pixels());
        (texture with { Prepared = texture.Prepared[..^4] }).PreparedPixels(unpacked);
        Assert.Equal(new byte[pixels.Length], unpacked);
    }

    [Fact]
    public void AnIndexGivesTheEntriesAndTheirHashesUntilTheTarChanges()
    {
        var path = Path.Combine(_folder, "pack.tar");
        byte[] index;
        using (var written = new UpscaleCache(path))
        {
            written.Write("one.rgba", [1, 2, 3]);
            written.Write("two.rgba", [4, 5]);
            index = written.Index(static entry => (UInt128)entry.Span[0] << 100 | (UInt128)entry.Length);
        }
        using (var indexed = new UpscaleCache(path, index))
        {
            Assert.Equal([1, 2, 3], indexed.Read("one.rgba", out var hash).ToArray());
            Assert.Equal((UInt128)1 << 100 | 3, hash);
            Assert.True(indexed.Read("none", out hash).IsEmpty);
            Assert.Equal(UInt128.Zero, hash);
            indexed.Write("three.rgba", [6]);
        }
        using var grown = new UpscaleCache(path, index);
        Assert.Equal(3, grown.Count);
        Assert.Equal([4, 5], grown.Read("two.rgba", out var unknown).ToArray());
        Assert.Equal(UInt128.Zero, unknown);
    }

    [Fact]
    public void ACutShortIndexIsIgnored()
    {
        var path = Path.Combine(_folder, "pack.tar");
        byte[] index;
        using (var written = new UpscaleCache(path))
        {
            written.Write("one.rgba", [1, 2, 3]);
            index = written.Index(static _ => 5);
        }
        using var read = new UpscaleCache(path, index.AsMemory(0, index.Length - 9));
        Assert.Equal([1, 2, 3], read.Read("one.rgba", out var hash).ToArray());
        Assert.Equal(UInt128.Zero, hash);
    }

    [Fact]
    public void ADeferredTextureDecodesToTheSamePixels()
    {
        var texture = new LumenTextureContent(3, 1, 1, []) { Later = static () => [9, 8, 7, 6] };
        Assert.Equal([9, 8, 7, 6], texture.Pixels());
        Assert.Equal(LumenMovieContent.Hash(new LumenTextureContent(3, 1, 1, [9, 8, 7, 6])), LumenMovieContent.Hash(texture));
    }
}
