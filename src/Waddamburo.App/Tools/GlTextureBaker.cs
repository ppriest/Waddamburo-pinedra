using System.Diagnostics;
using Waddamburo.App.Presentation;
using Waddamburo.Formats.Ddp;
using Waddamburo.Game;

namespace Waddamburo.App.Tools;

/// <summary>
/// --bake-gl-textures[=half|full]: the OpenGL 1.x renderer's textures made ahead (<see cref="GlTexturePack"/>), for the
/// movies a texture bake covers (<see cref="TextureBake"/>: those the game has loaded, the fixed scenes and every gameplay
/// part). half (the default) is for a stage of 360 lines or fewer, Pinedra's. Run again, it adds only what is missing.
/// </summary>
internal static class GlTextureBaker
{
    public static int Run(ISkin skin, string cacheRoot, string lumenRoot, string usedListPath, string artSize)
    {
        if (artSize is not ("half" or "full"))
        {
            Console.Error.WriteLine($"--bake-gl-textures takes half or full, not {artSize}.");
            return 2;
        }
        var clock = Stopwatch.StartNew();
        using var pack = GlTexturePack.Create(cacheRoot, artSize, lumenRoot);
        var archives = TextureBake.UsedMovies(usedListPath).Concat(TextureBake.KnownMovies(skin, lumenRoot))
            .Distinct()
            .Where(movie => File.Exists(Path.Combine(lumenRoot, movie.Archive)))
            .GroupBy(static movie => movie.Archive)
            .ToArray();
        Console.WriteLine($"Baking GL textures ({artSize} size) into {pack.Folder}: {archives.Length} archives.");
        var added = 0;
        foreach (var archive in archives)
        {
            var ddp = DdpArchive.OpenFile(Path.Combine(lumenRoot, archive.Key));
            foreach (var (_, movie) in archive)
            {
                LumenMovieContent content;
                try
                {
                    content = LumenMovieContent.Load(ddp.OpenMovie(movie));
                }
                catch (Exception exception) when (exception is KeyNotFoundException or InvalidDataException)
                {
                    continue; // a used.txt entry from another data set
                }
                GameMovieContent.Patch(skin, archive.Key, content);
                added += pack.Add(archive.Key, content);
            }
        }
        pack.WriteIndex();
        var size = Directory.GetFiles(pack.Folder).Sum(static file => new FileInfo(file).Length);
        Console.WriteLine($"Done in {clock.Elapsed:hh\\:mm\\:ss}: {added} textures added; {pack.Count} in all, {size / 1048576d:F0} MiB.");
        return 0;
    }
}
