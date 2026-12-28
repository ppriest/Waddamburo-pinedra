using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Waddamburo.Formats.IO;
using Waddamburo.Game;
using Waddamburo.Platform.Sdl.Rendering;
using Waddamburo.Upscale;

namespace Waddamburo.App.Presentation;

/// <summary>
/// The game's movie textures made ahead of time for the OpenGL 1.x renderer (--bake-gl-textures): RGBA of powers of two
/// at its game-art size (<see cref="GlTextureImage.ArtSize"/>), packed (<see cref="Lz4Block"/>: a seventh of the size, and
/// an SD card reads more slowly than the device unpacks). One tar (<see cref="UpscaleCache"/>), mapped into memory. An entry
/// is named by its archive, that one's size, its movie and place in the movie's textures as patched, so finding it reads
/// no pixels; the index beside the tar has where the entries are and their pictures' hashes.
/// Textures it lacks are made at upload as before.
/// </summary>
internal sealed class GlTexturePack : IDisposable
{
    // The images' making: a change names every entry anew.
    private const int Version = 2;
    private const int Header = 8; // entry: width, height (uint32 LE), then the RGBA, packed where that is shorter
    private readonly string _lumenRoot;
    private readonly UpscaleCache _entries;
    private readonly ConcurrentDictionary<string, long> _sizes = new(StringComparer.Ordinal); // the game archives' (0: not there)

    private GlTexturePack(string folder, string lumenRoot, bool halve)
    {
        Folder = folder;
        _lumenRoot = lumenRoot;
        Halve = halve;
        _entries = new UpscaleCache(tar(folder), File.Exists(index(folder)) ? File.ReadAllBytes(index(folder)) : default(ReadOnlyMemory<byte>));
    }

    private static string tar(string folder) => Path.Combine(folder, "pack.tar");

    private static string index(string folder) => Path.Combine(folder, "pack.index");

    /// <summary>The folder of the pack's two files.</summary>
    public string Folder { get; }

    /// <summary>Game art at about half size (the pack for a small stage).</summary>
    public bool Halve { get; }

    /// <summary>
    /// The pack's folder for <paramref name="artSize"/> ("half" or "full"): under the cache folder's "gl", or under
    /// WADDAMBURO_GL_PACK (on the MiSTer the cache folder is in /root; the pack goes on /media/fat).
    /// </summary>
    public static string FolderFor(string cacheRoot, string artSize) =>
        Path.Combine(Environment.GetEnvironmentVariable("WADDAMBURO_GL_PACK") is { Length: > 0 } root ? root : Path.Combine(cacheRoot, "gl"),
            artSize);

    /// <summary>The pack, or null when none has been made.</summary>
    public static GlTexturePack? Open(string cacheRoot, string artSize, string lumenRoot)
    {
        var folder = FolderFor(cacheRoot, artSize);
        return File.Exists(tar(folder)) ? new GlTexturePack(folder, lumenRoot, artSize == "half") : null;
    }

    /// <summary>The pack to fill (made when missing).</summary>
    public static GlTexturePack Create(string cacheRoot, string artSize, string lumenRoot)
    {
        var folder = FolderFor(cacheRoot, artSize);
        Directory.CreateDirectory(folder);
        return new GlTexturePack(folder, lumenRoot, artSize == "half");
    }

    /// <summary>The textures in it.</summary>
    public int Count => _entries.Count;

    /// <summary>Swaps a decoded (and patched) movie's textures for the pack's, where it has them (any thread).</summary>
    public void Apply(string archive, LumenMovieContent content)
    {
        if (sizeOf(archive) is not (> 0 and var size))
            return;
        content.ReplaceTextures((texture, index) =>
        {
            var known = name(archive, size, content.Name, index, texture);
            var entry = _entries.Read(known, out var hash);
            if (entry.Length <= Header)
                return texture;
            // Its size is known without reading it (the OS would read 128 KiB of the file around each one's first bytes).
            var (width, height) = GlTextureImage.ArtSize((uint)texture.Width, (uint)texture.Height, Halve);
            return texture with
            {
                Width = (int)width,
                Height = (int)height,
                Prepared = entry[Header..],
                // Without an index the entry's name stands for its picture: the same one in two movies goes up twice.
                PreparedHash = hash != 0 ? hash : BinaryPrimitives.ReadUInt128BigEndian(Convert.FromHexString(known.AsSpan(0, 32))) | 1,
                Rgba8 = [],
                Blocks = default,
                Bc7 = default,
                Later = null,
            };
        });
    }

    /// <summary>
    /// Has the OS read the pictures a movie will upload while it still decodes (any thread): not those
    /// <paramref name="known"/> says are on the GPU, or were asked for since <see cref="ForgetAsked"/> (movies share many).
    /// </summary>
    public void ReadAhead(string archive, string movie, IEnumerable<LumenTextureContent> textures, Func<UInt128, bool> known)
    {
        if (sizeOf(archive) is not (> 0 and var size))
            return;
        foreach (var texture in textures)
        {
            var entry = _entries.Read(name(archive, size, movie, texture.Index, texture), out var hash);
            if (hash != 0 && !entry.IsEmpty && !known(hash) && _asked.TryAdd(hash, true))
                MappedFileMemory.WillNeed(entry);
        }
    }

    /// <summary>A new scene is loaded ahead: what was read for another may be gone from memory again.</summary>
    public void ForgetAsked() => _asked.Clear();

    private readonly ConcurrentDictionary<UInt128, bool> _asked = new();

    /// <summary>
    /// Adds the textures of a movie (decoded and patched as the game shows them) that the pack lacks: how many (0 when
    /// its archive is gone).
    /// </summary>
    public int Add(string archive, LumenMovieContent content)
    {
        if (sizeOf(archive) is not (> 0 and var size))
            return 0;
        var added = 0;
        // Written in the movie's order: a load reads them all, and a disk reads what lies together in one go.
        foreach (var (entryName, entry) in Enumerable.Range(0, content.Textures.Length).AsParallel().AsOrdered()
            .Select(index => (Name: name(archive, size, content.Name, index, content.Textures[index]), Index: index))
            .Where(texture => !_entries.Contains(texture.Name))
            .Select(texture => (texture.Name, make(content.Textures[texture.Index]))))
        {
            _entries.Write(entryName, entry);
            added++;
        }
        return added;
    }

    private byte[] make(LumenTextureContent texture)
    {
        var (width, height) = ((uint)texture.Width, (uint)texture.Height);
        var (artWidth, artHeight) = GlTextureImage.ArtSize(width, height, Halve);
        var pixels = texture.Pixels();
        if ((artWidth, artHeight) != (width, height))
        {
            var art = new byte[checked((int)(artWidth * artHeight * 4))];
            GlTextureImage.Resample(pixels, (int)width, (int)height, art, (int)artWidth, (int)artHeight);
            pixels = art;
        }
        var packed = Lz4Block.Pack(pixels) ?? pixels;
        var entry = new byte[Header + packed.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(entry, artWidth);
        BinaryPrimitives.WriteUInt32LittleEndian(entry.AsSpan(4), artHeight);
        packed.CopyTo(entry, Header);
        return entry;
    }

    // The hash of an entry's picture, whatever way it is stored.
    private static UInt128 hash(ReadOnlyMemory<byte> entry)
    {
        var (width, height) = ((int)BinaryPrimitives.ReadUInt32LittleEndian(entry.Span), (int)BinaryPrimitives.ReadUInt32LittleEndian(entry.Span[4..]));
        return LumenMovieContent.Hash(width, height, 9, new LumenTextureContent(0, width, height, []) { Prepared = entry[Header..] }.Pixels());
    }

    /// <summary>Writes the index of the pack as it is now (<see cref="UpscaleCache.Index"/>).</summary>
    public void WriteIndex()
    {
        File.WriteAllBytes(index(Folder) + ".partial", _entries.Index(hash));
        File.Move(index(Folder) + ".partial", index(Folder), overwrite: true);
    }

    private long sizeOf(string archive) => _sizes.GetOrAdd(archive, static (archive, root) =>
        new FileInfo(Path.Combine(root, archive)) is { Exists: true } file ? file.Length : 0, _lumenRoot);

    private static string name(string archive, long archiveSize, string movie, int index, LumenTextureContent texture) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{Version}|{archive.Replace('\\', '/')}|{archiveSize}|{movie}|{index}|{texture.Width}x{texture.Height}")))[..32] + ".rgba";

    public void Dispose() => _entries.Dispose();
}
