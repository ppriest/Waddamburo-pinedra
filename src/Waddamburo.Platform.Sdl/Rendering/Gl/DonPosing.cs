using System.Numerics;
using System.Runtime.InteropServices;

namespace Waddamburo.Platform.Sdl.Rendering;

/// <summary>A vertex of Don-chan's model at rest, as native/mister's don.h has it. The weights fall: the first 0 ends them.</summary>
[StructLayout(LayoutKind.Sequential, Size = 64)]
internal unsafe struct DonVertex
{
    public Vector3 Position;
    public float Outline;
    public Vector3 Normal;
    public fixed byte Bones[4];
    public fixed float Weights[4];
    public Vector2 TextureCoordinate;
}

/// <summary>A posed one, -1 to 1 on the target.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct DonCorner
{
    public Vector3 Position;
    public Vector2 TextureCoordinate;
}

/// <summary>The black outline's width, in the unit <see cref="HalfWidth"/> and <see cref="HalfHeight"/> count half the target in.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct DonOutline(Matrix4x4 camera, float halfWidth, float halfHeight, float width)
{
    public float HalfWidth = halfWidth;
    public float HalfHeight = halfHeight;
    public float Width = width;
    // One over the lengths of the camera's x, y and w columns: they are square to each other.
    public float AxisX = 1 / new Vector3(camera.M11, camera.M21, camera.M31).Length();
    public float AxisY = 1 / new Vector3(camera.M12, camera.M22, camera.M32).Length();
    public float AxisW = 1 / new Vector3(camera.M14, camera.M24, camera.M34).Length();
}

/// <summary>
/// Poses Don-chan's vertices on the CPU, which OpenGL 1.x has no other place for: native/mister's NEON code on the
/// MiSTer (.NET has no vector instructions on 32-bit ARM), the same here where that library is not (a PC's test window).
/// </summary>
internal static unsafe partial class DonPosing
{
    private const string Library = "waddamburo_mister";

    private static readonly bool s_native = OperatingSystem.IsLinux()
        && NativeLibrary.TryLoad(Library, typeof(DonPosing).Assembly, null, out var library)
        && NativeLibrary.TryGetExport(library, "waddamburo_don_pose", out _);

    /// <summary>Each bone's matrix, then the camera's.</summary>
    public static void Palette(ReadOnlySpan<Matrix4x4> bones, Matrix4x4 camera, Span<Matrix4x4> palette)
    {
        if (s_native)
        {
            fixed (Matrix4x4* from = bones, to = palette)
                nativePalette(from, bones.Length, &camera, to);
            return;
        }
        for (var bone = 0; bone < bones.Length; bone++)
            palette[bone] = bones[bone] * camera;
    }

    /// <summary>
    /// Poses the vertices; with an outline also into <paramref name="hull"/>, moved outward along their normals, with how
    /// far each looks at the camera (1: straight). Returns the least (X, Y) and the most (Z, W) of what was posed.
    /// </summary>
    public static Vector4 Pose(DonVertex* vertices, int count, ReadOnlySpan<Matrix4x4> palette, DonOutline* outline, DonCorner* corners,
        DonCorner* hull, float* facing)
    {
        if (s_native)
        {
            Vector4 bounds;
            fixed (Matrix4x4* bones = palette)
                nativePose(vertices, count, bones, outline, corners, hull, facing, &bounds);
            return bounds;
        }
        var (least, most) = (new Vector2(float.MaxValue), new Vector2(float.MinValue));
        for (var index = 0; index < count; index++)
        {
            ref readonly var vertex = ref vertices[index];
            var (clip, normal) = (Vector4.Zero, Vector4.Zero);
            for (var k = 0; k < 4 && vertices[index].Weights[k] is var weight && weight != 0; k++)
            {
                ref readonly var bone = ref palette[vertices[index].Bones[k]];
                clip += Vector4.Transform(vertex.Position, bone) * weight;
                normal += Vector4.Transform(new Vector4(vertex.Normal, 0), bone) * weight;
            }
            var at = new Vector3(clip.X, clip.Y, clip.Z) / clip.W;
            corners[index] = new DonCorner { Position = at, TextureCoordinate = vertex.TextureCoordinate };
            (least, most) = (Vector2.Min(least, new(at.X, at.Y)), Vector2.Max(most, new(at.X, at.Y)));
            if (outline == null)
                continue;
            var flat = new Vector2(normal.X * outline->HalfWidth, normal.Y * outline->HalfHeight).Length() + 1e-10f;
            var looks = new Vector3(normal.X * outline->AxisX, normal.Y * outline->AxisY, normal.W * outline->AxisW);
            at += new Vector3(normal.X, normal.Y, 0) * (outline->Width * vertex.Outline / flat);
            hull[index] = new DonCorner { Position = at, TextureCoordinate = vertex.TextureCoordinate };
            facing[index] = -looks.Z / (looks.Length() + 1e-10f);
        }
        return new Vector4(least, most.X, most.Y);
    }

    /// <summary>
    /// The indices of the triangles that show, and how many: not those wound counter-clockwise (y up; cull 1) or clockwise
    /// (cull -1), and with <paramref name="facing"/> not those that look at the camera by more than <paramref name="limit"/>.
    /// </summary>
    public static int Triangles(DonCorner* corners, ushort* indices, int count, int cull, float* facing, float limit, ushort* shown)
    {
        if (s_native)
            return nativeTriangles(corners, indices, count, cull, facing, limit, shown);
        var next = 0;
        for (var index = 0; index + 2 < count; index += 3)
        {
            var (i, j, k) = (indices[index], indices[index + 1], indices[index + 2]);
            if (facing != null && facing[i] + facing[j] + facing[k] > 3 * limit)
                continue;
            var (a, b, c) = (corners[i].Position, corners[j].Position, corners[k].Position);
            var area = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
            if (area * cull > 0 || area == 0)
                continue;
            (shown[next], shown[next + 1], shown[next + 2]) = (i, j, k);
            next += 3;
        }
        return next;
    }

    [LibraryImport(Library, EntryPoint = "waddamburo_don_palette")]
    private static partial void nativePalette(Matrix4x4* bones, int count, Matrix4x4* camera, Matrix4x4* palette);

    [LibraryImport(Library, EntryPoint = "waddamburo_don_pose")]
    private static partial void nativePose(DonVertex* vertices, int count, Matrix4x4* palette, DonOutline* outline, DonCorner* corners,
        DonCorner* hull, float* facing, Vector4* bounds);

    [LibraryImport(Library, EntryPoint = "waddamburo_don_triangles")]
    private static partial int nativeTriangles(DonCorner* corners, ushort* indices, int count, int cull, float* facing, float limit,
        ushort* shown);
}
