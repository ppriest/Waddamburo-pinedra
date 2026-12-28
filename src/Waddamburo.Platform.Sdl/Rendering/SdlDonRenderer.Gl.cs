using System.Numerics;
using System.Runtime.InteropServices;
using Bgfx;
using Waddamburo.Formats.Nud;

namespace Waddamburo.Platform.Sdl.Rendering;

// Green's Don-chan on OpenGL 1.x (the MiSTer). No shaders there: the CPU poses his vertices (DonPosing), his body's colours
// are put into a copy of its texture for each player, and the outline's far side is chosen by triangle, not by pixel.
// The handles of GpuMesh are places in the lists here.
public sealed unsafe partial class SdlDonRenderer
{
    private readonly GlRenderDevice? _gl; // null: bgfx
    private readonly List<GlMesh> _glMeshes = [];
    private readonly List<GlPicture> _glPictures = [];
    // The posed vertices of the meshes being drawn (and their outlines'), and the triangles of one material.
    private DonCorner* _corners;
    private float* _facing;
    private ushort* _shown;
    private int _cornerCapacity, _shownCapacity;
    private readonly Matrix4x4[] _palette = new Matrix4x4[PaletteSize];
    private byte[]? _capturedPreview;

    private readonly struct GlMesh(DonVertex* vertices, int vertexCount, ushort* indices, int indexCount)
    {
        public readonly DonVertex* Vertices = vertices;
        public readonly int VertexCount = vertexCount;
        public readonly ushort* Indices = indices;
        public readonly int IndexCount = indexCount;
    }

    // A texture as the files have it (powers of two, native memory), and as each player's colours make it.
    private sealed class GlPicture(byte* pixels, int width, int height)
    {
        public readonly byte* Pixels = pixels;
        public readonly int Width = width, Height = height;
        public uint Plain;
        public readonly uint[] Coloured = new uint[5];
        public readonly (uint Body, uint Face, uint Limb)[] Colours = new (uint, uint, uint)[5];
    }

    /// <summary>Whether a data folder holds Nijiiro's model, which OpenGL 1.x has no drawing for.</summary>
    internal static bool IsNijiiro(string assetRoot) => File.Exists(Path.Combine(assetRoot, NijiiroMotions, "don_norm_loop.nuanmb"));

    private GpuMesh glMesh(ReadOnlySpan<GpuVertex> vertices, NudPolygon polygon, Dictionary<uint, bgfx.TextureHandle> textures)
    {
        var copy = (DonVertex*)NativeMemory.AlignedAlloc((nuint)(vertices.Length * sizeof(DonVertex)), 64);
        Span<int> order = stackalloc int[4];
        for (var index = 0; index < vertices.Length; index++)
        {
            ref readonly var vertex = ref vertices[index];
            var weights = vertex.Weights;
            (order[0], order[1], order[2], order[3]) = (0, 1, 2, 3);
            for (var next = 1; next < 4; next++) // the heaviest first
                for (var at = next; at > 0 && weights[order[at]] > weights[order[at - 1]]; at--)
                    (order[at], order[at - 1]) = (order[at - 1], order[at]);
            copy[index] = new DonVertex
            {
                Position = vertex.Position, Outline = vertex.Color.Y, Normal = vertex.Normal, TextureCoordinate = vertex.TextureCoordinate,
            };
            for (var slot = 0; slot < 4; slot++)
            {
                copy[index].Bones[slot] = (byte)Math.Clamp((int)vertex.BoneIndices[order[slot]], 0, PaletteSize - 1);
                copy[index].Weights[slot] = Math.Max(0, weights[order[slot]]);
            }
        }
        var indices = (ushort*)NativeMemory.Alloc((nuint)polygon.TriangleIndices.Length, sizeof(ushort));
        polygon.TriangleIndices.AsSpan().CopyTo(new Span<ushort>(indices, polygon.TriangleIndices.Length));
        _glMeshes.Add(new GlMesh(copy, vertices.Length, indices, polygon.TriangleIndices.Length));
        return new GpuMesh(new() { idx = checked((ushort)(_glMeshes.Count - 1)) }, default, polygon.Materials, textures, null);
    }

    // Powers of two; art sized for 720 lines at half that where the stage is shown at 360 or fewer (as the game's other art).
    private bgfx.TextureHandle glPicture(uint width, uint height, ReadOnlySpan<byte> pixels)
    {
        var (toWidth, toHeight) = GlTextureImage.ArtSize(width, height, _gl!.HalvesArt && Math.Min(width, height) >= 128);
        var size = checked((int)(toWidth * toHeight * 4));
        var copy = (byte*)NativeMemory.Alloc((nuint)size);
        var target = new Span<byte>(copy, size);
        if (toWidth == width && toHeight == height)
            pixels.CopyTo(target);
        else
            GlTextureImage.Resample(pixels, (int)width, (int)height, target, (int)toWidth, (int)toHeight);
        _glPictures.Add(new GlPicture(copy, (int)toWidth, (int)toHeight));
        return new() { idx = checked((ushort)(_glPictures.Count - 1)) };
    }

    private uint plain(GlPicture picture)
    {
        if (picture.Plain == 0)
            picture.Plain = _gl!.CreateDonTexture(picture.Width, picture.Height, new(picture.Pixels, picture.Width * picture.Height * 4));
        return picture.Plain;
    }

    // The body's texture says how much of each of the player's colours a texel has: red the body's, green the face's,
    // blue the limbs'.
    private uint coloured(GlPicture picture, int playerIndex, (uint Body, uint Face, uint Limb) colours)
    {
        ref var name = ref picture.Coloured[playerIndex];
        if (name != 0 && picture.Colours[playerIndex] == colours)
            return name;
        var size = picture.Width * picture.Height * 4;
        var made = (byte*)NativeMemory.Alloc((nuint)size);
        for (var channel = 0; channel < 3; channel++)
        {
            var shift = 16 - channel * 8;
            var (body, face, limb) = ((int)(colours.Body >> shift & 255), (int)(colours.Face >> shift & 255), (int)(colours.Limb >> shift & 255));
            for (var at = 0; at < size; at += 4)
                made[at + channel] = (byte)Math.Min(255, (picture.Pixels[at] * body + picture.Pixels[at + 1] * face + picture.Pixels[at + 2] * limb) / 255);
        }
        for (var at = 3; at < size; at += 4)
            made[at] = picture.Pixels[at];
        if (name == 0)
            name = _gl!.CreateDonTexture(picture.Width, picture.Height, new(made, size));
        else
            _gl!.UpdateDonTexture(name, picture.Width, picture.Height, new(made, size));
        NativeMemory.Free(made);
        picture.Colours[playerIndex] = colours;
        return name;
    }

    // recordPlayer's drawing: the pose is in _poseUniforms, the puchi's in _accessoryUniforms.
    private void drawGl(int playerIndex, int expression, bool mirrored, List<GpuMesh>? accessory)
    {
        var gl = _gl!;
        var target = _targets[playerIndex].Gl!;
        var size = _targetSizes[playerIndex];
        var face = _faceTextures[playerIndex].TryGetValue((uint)expression, out var picture) ? picture : _whiteTexture;
        var second = playerIndex == 1;
        var colours = _colors[playerIndex] is { } own ? (own.Body, own.Face, own.Limb)
            : second ? (0xF94C2Cu, 0x6CC3C6u, 0xF8F0DCu) : (0x6CC3C6u, 0xF94C2Cu, 0xF8F0DCu);

        gl.BeginDon(target);
        var bounds = draw(_meshes[playerIndex], _poseUniforms, overlay: false);
        // The ring (3 units) and the hull's line (3), and a pixel for the filter.
        var margin = new Vector2(6 / size.Width + 1f / target.Pixels.Width, 6 / size.Height + 1f / target.Pixels.Height) * 2;
        var least = Vector2.Clamp(new Vector2(bounds.X, bounds.Y) - margin, -Vector2.One, Vector2.One);
        var most = Vector2.Clamp(new Vector2(bounds.Z, bounds.W) + margin, -Vector2.One, Vector2.One);
        var region = bounds.X > bounds.Z ? default : new RenderRectangle((least.X + 1) / 2, (least.Y + 1) / 2, (most.X - least.X) / 2, (most.Y - least.Y) / 2);
        gl.OutlineDon(target, region, 3f * target.Pixels.Width / size.Width);
        if (accessory is not null)
            draw(accessory, _accessoryUniforms, overlay: true);
        if (playerIndex == PreviewSlot && (PreviewActive || _captureOnce is not null))
            _capturedPreview = gl.ReadDon(target);
        gl.EndDon();

        Vector4 draw(List<GpuMesh> meshes, float[] uniforms, bool overlay)
        {
            var matrices = MemoryMarshal.Cast<float, Matrix4x4>(uniforms.AsSpan());
            var camera = matrices[0];
            // GL's depth goes from -1 to 1, and a texture's first row, the picture's top one, is drawn at y -1.
            (camera.M12, camera.M22, camera.M32, camera.M42) = (-camera.M12, -camera.M22, -camera.M32, -camera.M42);
            (camera.M13, camera.M23, camera.M33, camera.M43) = (2 * camera.M13 - camera.M14, 2 * camera.M23 - camera.M24,
                2 * camera.M33 - camera.M34, 2 * camera.M43 - camera.M44);
            DonPosing.Palette(matrices.Slice(1, PaletteSize), camera, _palette);
            var outline = new DonOutline(camera, size.Width / 2, size.Height / 2, 3);
            var (vertices, longest) = (0, 0);
            foreach (var mesh in meshes)
            {
                vertices += _glMeshes[mesh.VertexBuffer.idx].VertexCount;
                longest = Math.Max(longest, _glMeshes[mesh.VertexBuffer.idx].IndexCount);
            }
            reserve(vertices, longest);
            var (least, most) = (new Vector2(float.MaxValue), new Vector2(float.MinValue));
            var first = 0;
            foreach (var mesh in meshes)
            {
                var posed = _glMeshes[mesh.VertexBuffer.idx];
                var lined = false;
                foreach (var material in mesh.Materials)
                    lined |= material.ShaderKind == 3;
                var span = DonPosing.Pose(posed.Vertices, posed.VertexCount, _palette, lined ? &outline : null, _corners + first,
                    _corners + _cornerCapacity + first, _facing + first);
                (least, most) = (Vector2.Min(least, new(span.X, span.Y)), Vector2.Max(most, new(span.Z, span.W)));
                first += posed.VertexCount;
            }
            for (var pass = 0; pass < 2; pass++) // opaque, then blended
            {
                first = 0;
                foreach (var mesh in meshes)
                {
                    var posed = _glMeshes[mesh.VertexBuffer.idx];
                    foreach (var material in mesh.Materials)
                    {
                        var kind = material.ShaderKind;
                        if (kind == 8 || (material.SourceBlend != 0) != (pass == 1))
                            continue;
                        var corners = _corners + first + (kind == 3 ? _cornerCapacity : 0);
                        // Left out by their winding here (as drawn, upside down), so the GPU sees fewer.
                        var cull = material.CullMode switch { 0x405 => mirrored ? -1 : 1, 0x404 => mirrored ? 1 : -1, _ => 0 };
                        var count = DonPosing.Triangles(corners, posed.Indices, posed.IndexCount, cull, kind == 3 ? _facing + first : null, .3f, _shown);
                        var handle = kind == 2 ? face
                            : material.TextureIds.Length > 0 && mesh.Textures.TryGetValue(material.TextureIds[0], out var texture) ? texture : _whiteTexture;
                        var source = _glPictures[handle.idx];
                        gl.DrawDon(corners, _shown, count, new GlDonMaterial(
                            kind == 1 ? coloured(source, playerIndex, colours) : plain(source),
                            wrap(material.WrapS), wrap(material.WrapT), material.MinFilter is 1 or 3 || material.MagFilter == 1,
                            material.AlphaFunction != 0 ? Math.Max(material.AlphaReference, (byte)6) / 255f : 0,
                            Blended: pass == 1, WritesDepth: !overlay && (pass == 0 || material.AlphaFunction != 0), Black: kind == 3));
                    }
                    first += posed.VertexCount;
                }
            }
            return new Vector4(least, most.X, most.Y);
        }

        static int wrap(byte mode) => mode switch { 3 => Gl.ClampToEdge, 2 => Gl.MirroredRepeat, _ => Gl.Repeat };
    }

    private void reserve(int vertices, int indices)
    {
        if (vertices > _cornerCapacity)
        {
            _cornerCapacity = Math.Max(vertices, 4096);
            _corners = (DonCorner*)NativeMemory.Realloc(_corners, (nuint)(_cornerCapacity * 2 * sizeof(DonCorner)));
            _facing = (float*)NativeMemory.Realloc(_facing, (nuint)(_cornerCapacity * sizeof(float)));
        }
        if (indices > _shownCapacity)
        {
            _shownCapacity = Math.Max(indices, 8192);
            _shown = (ushort*)NativeMemory.Realloc(_shown, (nuint)(_shownCapacity * sizeof(ushort)));
        }
    }

    // The picture is read back at once (saving one, or an online page watching).
    private void previewGl()
    {
        if (!PreviewShown && System.Diagnostics.Stopwatch.GetElapsedTime(_previewDrawn) < TimeSpan.FromSeconds(1 / 30.0))
            return;
        _previewDrawn = System.Diagnostics.Stopwatch.GetTimestamp();
        var side = !PreviewActive && _captureOnce is null ? _previewPixels : PreviewPixels;
        resizeTarget(PreviewSlot, (side, side));
        recordPlayer(PreviewSlot);
        if (_capturedPreview is not { } pixels)
            return;
        _capturedPreview = null;
        PreviewCaptured?.Invoke(pixels, (int)PreviewPixels, (int)PreviewPixels);
        var once = _captureOnce;
        _captureOnce = null;
        once?.Invoke(pixels, (int)PreviewPixels, (int)PreviewPixels);
    }

    private void releaseGl()
    {
        var gl = _gl!;
        gl.RemovePrepass(this);
        foreach (var target in _targets)
            if (target.Gl is { } drawn)
                gl.ReleaseDonTarget(drawn);
        foreach (var picture in _glPictures)
        {
            foreach (var name in picture.Coloured.Append(picture.Plain))
                if (name != 0)
                    gl.DeleteDonTexture(name, picture.Width, picture.Height);
            NativeMemory.Free(picture.Pixels);
        }
        foreach (var mesh in _glMeshes)
        {
            NativeMemory.AlignedFree(mesh.Vertices);
            NativeMemory.Free(mesh.Indices);
        }
        NativeMemory.Free(_corners);
        NativeMemory.Free(_facing);
        NativeMemory.Free(_shown);
    }
}
