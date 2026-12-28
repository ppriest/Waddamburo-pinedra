using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.CompilerServices;
using Waddamburo.Formats.IO;

namespace Waddamburo.Formats.Don;

public readonly record struct DonBoneChannel(int ValueOffset, int ValueCount, int ParentIndex);

/// <summary>
/// Asset-described Don palette layout and row-vector pose evaluation. The inverse bind pose is
/// kept separate so callers can reuse it for every frame.
/// </summary>
public sealed class DonSkeleton
{
    public const int CharacterValuesPerFrame = 294;
    public const int AccessoryValuesPerFrame = 15;

    private DonSkeleton(ImmutableArray<DonBoneChannel> channels, int? expressionOffset)
    {
        Channels = channels;
        ExpressionOffset = expressionOffset;
    }

    public ImmutableArray<DonBoneChannel> Channels { get; }

    public int? ExpressionOffset { get; }

    public static DonSkeleton ForAnimation(DonAnimationFile animation)
    {
        ArgumentNullException.ThrowIfNull(animation);
        return animation.ValuesPerFrame switch
        {
            CharacterValuesPerFrame => createCharacter(),
            AccessoryValuesPerFrame => new DonSkeleton(
                [new(0, 6, -1), new(6, 9, 0)],
                expressionOffset: null),
            _ => throw new FormatReadException(
                $"Unsupported Don animation stride {animation.ValuesPerFrame}",
                sizeof(float)),
        };
    }

    public ImmutableArray<Matrix4x4> EvaluateWorld(ReadOnlySpan<float> frame)
    {
        var result = new Matrix4x4[Channels.Length];
        EvaluateWorld(frame, result);
        return System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(result);
    }

    /// <summary>The world transforms into <paramref name="destination"/> (one per channel): the per-frame form, no allocation.</summary>
    public void EvaluateWorld(ReadOnlySpan<float> frame, Span<Matrix4x4> destination)
    {
        _required ??= Channels.Where(static channel => channel.ValueOffset >= 0)
            .Max(static channel => channel.ValueOffset + channel.ValueCount);
        if (frame.Length < _required)
            throw new ArgumentException($"Pose requires at least {_required} values.", nameof(frame));
        if (destination.Length < Channels.Length)
            throw new ArgumentException("Too small for every channel's transform.", nameof(destination));
        for (var index = 0; index < Channels.Length; index++)
        {
            var channel = Channels[index];
            if (channel.ParentIndex < 0)
                localTransform(frame, channel, out destination[index]);
            else
            {
                localTransform(frame, channel, out var local);
                Multiply(in local, in destination[channel.ParentIndex], out destination[index]);
            }
        }
    }

    private int? _required;

    public ImmutableArray<Matrix4x4> CreateSkinningPalette(
        ReadOnlySpan<float> bindFrame,
        ReadOnlySpan<float> animatedFrame)
    {
        var bindWorld = EvaluateWorld(bindFrame);
        var animatedWorld = EvaluateWorld(animatedFrame);
        var result = ImmutableArray.CreateBuilder<Matrix4x4>(Channels.Length);
        for (var index = 0; index < Channels.Length; index++)
        {
            if (!Matrix4x4.Invert(bindWorld[index], out var inverseBind))
                throw new InvalidDataException($"Don bind transform {index} is not invertible.");
            result.Add(inverseBind * animatedWorld[index]);
        }
        return result.MoveToImmutable();
    }

    public int GetExpression(ReadOnlySpan<float> frame)
    {
        if (ExpressionOffset is not int offset)
            return 0;
        if ((uint)offset >= (uint)frame.Length)
            throw new ArgumentException("Pose does not contain its expression value.", nameof(frame));
        return Math.Clamp((int)MathF.Round(frame[offset]), 0, 11);
    }

    public static int ExpandCompactPaletteIndex(int index, int modelBoneCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        return modelBoneCount is 25 or 26 && index >= 2
            ? index == 26
                ? 38
                : 2 + 9 * ((index - 2) / 6) + (index - 2) % 6
            : index;
    }

    private static DonSkeleton createCharacter()
    {
        var channels = ImmutableArray.CreateBuilder<DonBoneChannel>(39);
        channels.Add(new(0, 6, -1));
        channels.Add(new(6, 9, 0));
        for (var limb = 0; limb < 4; limb++)
        {
            var valueOffset = 15 + 69 * limb;
            var boneOffset = channels.Count;
            channels.Add(new(valueOffset, 9, 0));
            for (var segment = 1; segment <= 4; segment++)
                channels.Add(new(valueOffset + 9 * segment, 9, boneOffset + segment - 1));
            channels.Add(new(valueOffset + 45, 9, boneOffset + 4));
            channels.Add(new(valueOffset + 54, 6, boneOffset + 4));
            channels.Add(new(valueOffset + 60, 6, 0));
            channels.Add(new(valueOffset + 66, 3, boneOffset + 7));
        }
        channels.Add(new(-1, 0, 1));
        return new DonSkeleton(channels.MoveToImmutable(), 291);
    }

    // Scale, then the turns about X, Y and Z, then the translation, written out: 39 bones a frame, and the matrix type's
    // own products are slow where it has no vector instructions (ARM32).
    private static void localTransform(ReadOnlySpan<float> frame, in DonBoneChannel channel, out Matrix4x4 local)
    {
        local = Matrix4x4.Identity;
        if (channel.ValueOffset < 0)
            return;
        var values = frame.Slice(channel.ValueOffset, channel.ValueCount);
        (local.M41, local.M42, local.M43) = (values[0], values[1], values[2]);
        if (values.Length < 6)
            return;
        var (sinX, cosX) = MathF.SinCos(values[3]);
        var (sinY, cosY) = MathF.SinCos(values[4]);
        var (sinZ, cosZ) = MathF.SinCos(values[5]);
        var (scaleX, scaleY, scaleZ) = values.Length == 9 ? (values[6], values[7], values[8]) : (1f, 1f, 1f);
        var (sinXsinY, cosXsinY) = (sinX * sinY, cosX * sinY);
        local.M11 = scaleX * cosY * cosZ;
        local.M12 = scaleX * cosY * sinZ;
        local.M13 = scaleX * -sinY;
        local.M21 = scaleY * (sinXsinY * cosZ - cosX * sinZ);
        local.M22 = scaleY * (sinXsinY * sinZ + cosX * cosZ);
        local.M23 = scaleY * sinX * cosY;
        local.M31 = scaleZ * (cosXsinY * cosZ + sinX * sinZ);
        local.M32 = scaleZ * (cosXsinY * sinZ - sinX * cosZ);
        local.M33 = scaleZ * cosX * cosY;
    }

    /// <summary>The product of two transforms whose last column is (0, 0, 0, 1), as every bone's is.</summary>
    public static void Multiply(in Matrix4x4 left, in Matrix4x4 right, out Matrix4x4 product)
    {
        Unsafe.SkipInit(out product);
        product.M11 = left.M11 * right.M11 + left.M12 * right.M21 + left.M13 * right.M31;
        product.M12 = left.M11 * right.M12 + left.M12 * right.M22 + left.M13 * right.M32;
        product.M13 = left.M11 * right.M13 + left.M12 * right.M23 + left.M13 * right.M33;
        product.M14 = 0;
        product.M21 = left.M21 * right.M11 + left.M22 * right.M21 + left.M23 * right.M31;
        product.M22 = left.M21 * right.M12 + left.M22 * right.M22 + left.M23 * right.M32;
        product.M23 = left.M21 * right.M13 + left.M22 * right.M23 + left.M23 * right.M33;
        product.M24 = 0;
        product.M31 = left.M31 * right.M11 + left.M32 * right.M21 + left.M33 * right.M31;
        product.M32 = left.M31 * right.M12 + left.M32 * right.M22 + left.M33 * right.M32;
        product.M33 = left.M31 * right.M13 + left.M32 * right.M23 + left.M33 * right.M33;
        product.M34 = 0;
        product.M41 = left.M41 * right.M11 + left.M42 * right.M21 + left.M43 * right.M31 + right.M41;
        product.M42 = left.M41 * right.M12 + left.M42 * right.M22 + left.M43 * right.M32 + right.M42;
        product.M43 = left.M41 * right.M13 + left.M42 * right.M23 + left.M43 * right.M33 + right.M43;
        product.M44 = 1;
    }
}
