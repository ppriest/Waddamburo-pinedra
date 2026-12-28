using System.Numerics;
using System.Runtime.InteropServices;

namespace Waddamburo.Platform.Sdl.Rendering;

/// <summary>
/// Texture images for OpenGL 1.x on Pinedra, whose driver writes an image of powers of two straight into the core's
/// memory but keeps any other on the CPU as well (gl_tex.c, upload) and pads or stretches it to powers of two anyway.
/// Game art is resampled to powers of two (half size or so for a small stage: <see cref="ArtSize"/>), ahead of time by
/// the bake or at upload; anything else is padded (<see cref="Pad"/>), its UVs scaled to match.
/// </summary>
public static class GlTextureImage
{
    /// <summary>The next power of two (1 for 1).</summary>
    public static uint PowerOfTwo(uint value) => value <= 1 ? 1 : BitOperations.RoundUpToPowerOf2(value);

    /// <summary>
    /// Game art's size: powers of two, at most the next above half of each side when <paramref name="halve"/> (so never
    /// larger than the art itself), the next above each side otherwise.
    /// </summary>
    public static (uint Width, uint Height) ArtSize(uint width, uint height, bool halve) => halve
        ? (PowerOfTwo((width + 1) / 2), PowerOfTwo((height + 1) / 2))
        : (PowerOfTwo(width), PowerOfTwo(height));

    /// <summary>
    /// Alpha-weighted bilinear at each target texel's centre: at exactly half size the average of two by two, and
    /// transparent texels lend no colour to an edge. Every target byte is written.
    /// </summary>
    public static void Resample(ReadOnlySpan<byte> source, int width, int height, Span<byte> target, int targetWidth, int targetHeight)
    {
        if (source.Length != width * height * 4 || target.Length != targetWidth * targetHeight * 4)
            throw new ArgumentException("RGBA images must hold width * height * 4 bytes.");
        // 7-bit weights a side: four taps of alpha times colour stay within an int.
        const int one = 128;
        var (left, right, across) = columnTaps(width, targetWidth);
        var (top, bottom, down) = taps(height, targetHeight);
        var stride = width * 4;
        for (var y = 0; y < targetHeight; y++)
        {
            var upper = source.Slice(top[y] * stride, stride);
            var lower = source.Slice(bottom[y] * stride, stride);
            var fy = down[y];
            var output = target.Slice(y * targetWidth * 4, targetWidth * 4);
            for (var x = 0; x < targetWidth; x++)
            {
                int l = left[x], r = right[x], fx = across[x];
                var a00 = upper[l + 3] * (one - fx) * (one - fy);
                var a01 = upper[r + 3] * fx * (one - fy);
                var a10 = lower[l + 3] * (one - fx) * fy;
                var a11 = lower[r + 3] * fx * fy;
                var alpha = a00 + a01 + a10 + a11;
                var texel = output.Slice(x * 4, 4);
                if (alpha == 0)
                {
                    texel.Clear();
                    continue;
                }
                var half = alpha / 2;
                texel[0] = (byte)((upper[l] * a00 + upper[r] * a01 + lower[l] * a10 + lower[r] * a11 + half) / alpha);
                texel[1] = (byte)((upper[l + 1] * a00 + upper[r + 1] * a01 + lower[l + 1] * a10 + lower[r + 1] * a11 + half) / alpha);
                texel[2] = (byte)((upper[l + 2] * a00 + upper[r + 2] * a01 + lower[l + 2] * a10 + lower[r + 2] * a11 + half) / alpha);
                texel[3] = (byte)((alpha + one * one / 2) / (one * one));
            }
        }
    }

    // For each target texel along a side: its two source texels and the second one's weight, 0..128.
    private static (int[] First, int[] Second, int[] Weight) taps(int length, int targetLength)
    {
        var (first, second, weight) = (new int[targetLength], new int[targetLength], new int[targetLength]);
        for (var index = 0; index < targetLength; index++)
        {
            // The target texel's centre in source texels, less a half (texel centres), in 128ths.
            var position = (2L * index + 1) * length * 128 / (2L * targetLength) - 64;
            var near = position < 0 ? 0 : (int)(position >> 7);
            first[index] = near;
            second[index] = Math.Min(near + 1, length - 1);
            weight[index] = position < 0 ? 0 : (int)(position & 127);
        }
        return (first, second, weight);
    }

    /// <summary>Column taps as byte offsets within a row (see <see cref="Resample"/>).</summary>
    private static (int[] First, int[] Second, int[] Weight) columnTaps(int width, int targetWidth)
    {
        var result = taps(width, targetWidth);
        for (var index = 0; index < targetWidth; index++)
        {
            result.First[index] *= 4;
            result.Second[index] *= 4;
        }
        return result;
    }

    /// <summary>
    /// <paramref name="pixels"/> in the top-left corner of a <paramref name="targetWidth"/> x <paramref name="targetHeight"/>
    /// image, the last column and row repeated across the rest (what a clamped bilinear tap at the edge reads).
    /// </summary>
    public static void Pad(ReadOnlySpan<byte> pixels, int width, int height, Span<byte> target, int targetWidth, int targetHeight)
    {
        if (pixels.Length != width * height * 4 || target.Length != targetWidth * targetHeight * 4
            || targetWidth < width || targetHeight < height)
            throw new ArgumentException("Padding needs a target at least as large as the image.");
        var rows = MemoryMarshal.Cast<byte, uint>(target);
        for (var y = 0; y < height; y++)
        {
            var row = rows.Slice(y * targetWidth, targetWidth);
            pixels.Slice(y * width * 4, width * 4).CopyTo(target.Slice(y * targetWidth * 4));
            row[width..].Fill(row[width - 1]);
        }
        var last = rows.Slice((height - 1) * targetWidth, targetWidth);
        for (var y = height; y < targetHeight; y++)
            last.CopyTo(rows.Slice(y * targetWidth, targetWidth));
    }
}
