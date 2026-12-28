using System.Numerics;
using System.Runtime.InteropServices;

namespace Waddamburo.Platform.Sdl.Rendering;

// Don-chan (SdlDonRenderer.Gl.cs poses and dresses him): drawn into textures of his own before the frame, as bgfx's
// prepasses do. Pinedra ends a GPU frame at each change of target, and its first clear costs nothing.
internal sealed unsafe partial class GlRenderDevice
{
    private readonly List<IGpuRenderPrepass> _prepasses = [];
    // The textures prepasses draw (few), and those the frame being presented shows.
    private readonly List<uint> _borrowed = [];
    private readonly HashSet<uint> _drawnBorrowed = [];
    private ushort* _ringIndices;

    /// <summary>Whether Don-chan can be drawn (needs drawing into textures).</summary>
    public bool DrawsDon => _gl.HasFramebuffers;

    internal void AddPrepass(IGpuRenderPrepass prepass) => _prepasses.Add(prepass);

    internal void RemovePrepass(IGpuRenderPrepass prepass) => _prepasses.Remove(prepass);

    /// <summary>The frame being presented draws this prepass texture.</summary>
    internal bool Draws(RenderTextureId texture) => _drawnBorrowed.Contains(texture.Value);

    private void recordPrepasses(ReadOnlySpan<RenderQuad> quads)
    {
        if (_prepasses.Count == 0)
            return;
        _drawnBorrowed.Clear();
        if (_borrowed.Count > 0)
        {
            var (last, borrowed) = (0u, false);
            foreach (ref readonly var quad in quads)
            {
                if (quad.Texture.Value != last)
                    borrowed = _borrowed.Contains(last = quad.Texture.Value);
                if (borrowed && !RenderQuadRules.Invisible(quad))
                    _drawnBorrowed.Add(last);
            }
        }
        foreach (var prepass in _prepasses)
            prepass.Record(_size.Width, _size.Height);
    }

    /// <summary>A model's texture; not a power of two is resampled (the model's coordinates go from 0 to 1 and may repeat).</summary>
    internal uint CreateDonTexture(int width, int height, ReadOnlySpan<byte> pixels)
    {
        uint name;
        _gl.GenTextures(1, &name);
        bind(name);
        _gl.TexParameteri(Gl.Texture2D, Gl.TextureMinFilter, Gl.Linear);
        _gl.TexParameteri(Gl.Texture2D, Gl.TextureMagFilter, Gl.Linear);
        image((uint)width, (uint)height, pixels);
        _textureBytes += (long)width * height * 4;
        return name;
    }

    internal void UpdateDonTexture(uint name, int width, int height, ReadOnlySpan<byte> pixels)
    {
        bind(name);
        image((uint)width, (uint)height, pixels);
    }

    internal void DeleteDonTexture(uint name, int width, int height)
    {
        _gl.DeleteTextures(1, &name);
        _textureBytes -= (long)width * height * 4;
        if (_bound == name)
            _bound = 0;
    }

    /// <summary>Two textures to draw Don-chan in, one after the other: his model (with a depth buffer), and with his outline.</summary>
    internal GlDonTarget CreateDonTarget((uint Width, uint Height) pixels, RenderTextureId? reuse = null)
    {
        var (width, height) = (GlTextureImage.PowerOfTwo(pixels.Width), GlTextureImage.PowerOfTwo(pixels.Height));
        var gl = _gl;
        var target = new GlDonTarget { Pixels = pixels, Width = (int)width, Height = (int)height };
        var buffers = stackalloc uint[2];
        gl.GenFramebuffers(2, buffers);
        (target.ModelBuffer, target.FinalBuffer) = (buffers[0], buffers[1]);
        uint depth;
        gl.GenRenderbuffers(1, &depth);
        target.Depth = depth;
        gl.BindRenderbuffer(Gl.Renderbuffer, depth);
        gl.RenderbufferStorage(Gl.Renderbuffer, Gl.DepthComponent24, (int)width, (int)height);
        target.Model = attach(target.ModelBuffer);
        gl.FramebufferRenderbuffer(Gl.Framebuffer, Gl.DepthAttachment, Gl.Renderbuffer, depth);
        var complete = gl.CheckFramebufferStatus(Gl.Framebuffer) == Gl.FramebufferComplete;
        var final = attach(target.FinalBuffer);
        complete &= gl.CheckFramebufferStatus(Gl.Framebuffer) == Gl.FramebufferComplete;
        gl.BindFramebuffer(Gl.Framebuffer, 0);
        if (!complete)
            throw new InvalidOperationException($"OpenGL could not create a {width}x{height} Don target.");
        var texture = new GlTexture(final)
        {
            Width = pixels.Width, Height = pixels.Height,
            ScaleU = (float)pixels.Width / width, ScaleV = (float)pixels.Height / height,
            Bytes = (long)width * height * 4,
        };
        (target.Final, target.Picture) = (final, texture);
        if (reuse is { } id)
            _textures[id.Value] = texture;
        else
            _borrowed.Add((id = add(texture)).Value);
        target.TextureId = id;
        return target;

        uint attach(uint buffer)
        {
            // Without pixels: Pinedra would read them back from the core's memory to make a target of the texture.
            var name = CreateDonTexture((int)width, (int)height, default);
            gl.TexParameteri(Gl.Texture2D, Gl.TextureWrapS, Gl.ClampToEdge);
            gl.TexParameteri(Gl.Texture2D, Gl.TextureWrapT, Gl.ClampToEdge);
            gl.BindFramebuffer(Gl.Framebuffer, buffer);
            gl.FramebufferTexture2D(Gl.Framebuffer, Gl.ColorAttachment0, Gl.Texture2D, name, 0);
            return name;
        }
    }

    /// <summary>
    /// The target at another size: its textures stay where the new size fits them (as powers of two), and otherwise as its
    /// spare. A balloon changes Don's size and back within a song, and making a target took up to 76 ms.
    /// </summary>
    internal GlDonTarget ResizeDonTarget(GlDonTarget target, (uint Width, uint Height) pixels)
    {
        if (pixels == target.Pixels)
            return target;
        if (GlTextureImage.PowerOfTwo(pixels.Width) != target.Width || GlTextureImage.PowerOfTwo(pixels.Height) != target.Height)
        {
            var spare = target.Spare;
            target.Spare = null;
            if (spare is null || GlTextureImage.PowerOfTwo(pixels.Width) != spare.Width || GlTextureImage.PowerOfTwo(pixels.Height) != spare.Height)
            {
                if (spare is not null)
                    deleteDonTarget(spare);
                spare = CreateDonTarget(pixels, target.TextureId);
            }
            spare.Spare = target;
            target = spare;
            _textures[target.TextureId.Value] = target.Picture;
        }
        var texture = target.Picture;
        (texture.Width, texture.Height) = target.Pixels = pixels;
        (texture.ScaleU, texture.ScaleV) = ((float)pixels.Width / target.Width, (float)pixels.Height / target.Height);
        return target;
    }

    internal void ReleaseDonTarget(GlDonTarget target)
    {
        deleteDonTarget(target);
        if (target.Spare is { } spare)
            deleteDonTarget(spare);
        _textures.Remove(target.TextureId.Value);
        _borrowed.Remove(target.TextureId.Value);
    }

    private void deleteDonTarget(GlDonTarget target)
    {
        var buffers = stackalloc uint[2] { target.ModelBuffer, target.FinalBuffer };
        _gl.DeleteFramebuffers(2, buffers);
        var depth = target.Depth;
        _gl.DeleteRenderbuffers(1, &depth);
        DeleteDonTexture(target.Model, target.Width, target.Height);
        DeleteDonTexture(target.Final, target.Width, target.Height);
    }

    /// <summary>
    /// The state of the model's pass: vertices as they are (-1 to 1, the picture's top at y -1, so that a texture's first
    /// row is its top one), depth tested, one texture. <see cref="EndDon"/> puts the frame's own back.
    /// </summary>
    internal void BeginDon(GlDonTarget target)
    {
        var gl = _gl;
        mask(RenderMaskOperation.Draw);
        gl.Disable(Gl.ScissorTest);
        gl.Disable(Gl.StencilTest);
        gl.MatrixMode(Gl.Projection);
        gl.LoadIdentity();
        gl.DisableClientState(Gl.ColorArray);
        gl.ActiveTexture(Gl.Texture1);
        gl.Disable(Gl.Texture2D);
        gl.ActiveTexture(Gl.Texture0);
        gl.BindFramebuffer(Gl.Framebuffer, target.ModelBuffer);
        gl.Viewport(0, 0, (int)target.Pixels.Width, (int)target.Pixels.Height);
        gl.ClearColor(0, 0, 0, 0);
        gl.ClearDepth(1);
        gl.DepthMask(1);
        gl.Clear(Gl.ColorBufferBit | Gl.DepthBufferBit);
        gl.DepthFunc(Gl.Lequal);
        gl.Enable(Gl.DepthTest);
        gl.Enable(Gl.AlphaTest);
    }

    /// <summary>Triangles of one material. Texels of at most its alpha reference are left out.</summary>
    internal void DrawDon(DonCorner* corners, ushort* indices, int count, in GlDonMaterial material)
    {
        if (count == 0)
            return;
        var gl = _gl;
        bind(material.Texture);
        gl.TexParameteri(Gl.Texture2D, Gl.TextureWrapS, material.WrapS);
        gl.TexParameteri(Gl.Texture2D, Gl.TextureWrapT, material.WrapT);
        gl.TexParameteri(Gl.Texture2D, Gl.TextureMinFilter, material.Nearest ? Gl.Nearest : Gl.Linear);
        gl.TexParameteri(Gl.Texture2D, Gl.TextureMagFilter, material.Nearest ? Gl.Nearest : Gl.Linear);
        gl.AlphaFunc(Gl.Greater, material.AlphaReference);
        if (!material.Blended)
            gl.BlendFunc(Gl.One, Gl.Zero);
        else if (gl.BlendFuncSeparate != null)
            gl.BlendFuncSeparate(Gl.SrcAlpha, Gl.OneMinusSrcAlpha, Gl.One, Gl.OneMinusSrcAlpha);
        else
            gl.BlendFunc(Gl.SrcAlpha, Gl.OneMinusSrcAlpha);
        gl.DepthMask(material.WritesDepth ? (byte)1 : (byte)0);
        var light = material.Black ? 0f : 1f;
        gl.Color4f(light, light, light, 1);
        gl.VertexPointer(3, Gl.Float, sizeof(DonCorner), corners);
        gl.TexCoordPointer(2, Gl.Float, sizeof(DonCorner), &corners->TextureCoordinate);
        gl.DrawElements(Gl.Triangles, count, Gl.UnsignedShort, indices);
        _draws++;
    }

    /// <summary>
    /// The second pass: a black ring <paramref name="ring"/> pixels wide about the model (it, black, eight times moved),
    /// then the model. Only <paramref name="region"/> (0..1 from the top left) holds a picture. Without depth from here on.
    /// </summary>
    internal void OutlineDon(GlDonTarget target, RenderRectangle region, float ring)
    {
        var gl = _gl;
        gl.BindFramebuffer(Gl.Framebuffer, target.FinalBuffer);
        gl.Viewport(0, 0, (int)target.Pixels.Width, (int)target.Pixels.Height);
        gl.Disable(Gl.DepthTest);
        gl.DepthMask(0);
        gl.Clear(Gl.ColorBufferBit);
        gl.Disable(Gl.AlphaTest);
        gl.BlendFunc(Gl.One, Gl.OneMinusSrcAlpha);
        bind(target.Model);
        gl.TexParameteri(Gl.Texture2D, Gl.TextureMinFilter, Gl.Linear);
        gl.TexParameteri(Gl.Texture2D, Gl.TextureMagFilter, Gl.Linear);
        const int copies = 8;
        if (_ringIndices == null)
        {
            _ringIndices = (ushort*)NativeMemory.Alloc((copies + 1) * 6 * sizeof(ushort));
            for (var quad = 0; quad <= copies; quad++)
                for (var index = 0; index < 6; index++)
                    _ringIndices[quad * 6 + index] = (ushort)(quad * 4 + index switch { 0 or 3 => 0, 1 => 1, 2 or 4 => 2, _ => 3 });
        }
        var corners = stackalloc DonCorner[(copies + 1) * 4];
        var scale = new Vector2((float)target.Pixels.Width / target.Width, (float)target.Pixels.Height / target.Height);
        for (var quad = 0; quad <= copies; quad++)
        {
            var (sin, cos) = MathF.SinCos(MathF.Tau * (quad + .5f) / copies);
            var move = quad == copies ? Vector2.Zero : new Vector2(cos / target.Pixels.Width, sin / target.Pixels.Height) * ring;
            for (var corner = 0; corner < 4; corner++)
            {
                var at = new Vector2(corner is 1 or 2 ? region.X + region.Width : region.X, corner >= 2 ? region.Y + region.Height : region.Y);
                corners[quad * 4 + corner] = new DonCorner { Position = new(at * 2 - Vector2.One, 0), TextureCoordinate = (at + move) * scale };
            }
        }
        gl.VertexPointer(3, Gl.Float, sizeof(DonCorner), corners);
        gl.TexCoordPointer(2, Gl.Float, sizeof(DonCorner), &corners->TextureCoordinate);
        gl.Color4f(0, 0, 0, 1);
        gl.DrawElements(Gl.Triangles, copies * 6, Gl.UnsignedShort, _ringIndices);
        gl.Color4f(1, 1, 1, 1);
        gl.DrawElements(Gl.Triangles, 6, Gl.UnsignedShort, _ringIndices + copies * 6);
        gl.Enable(Gl.AlphaTest);
        _draws += 2;
    }

    /// <summary>The picture drawn last, top row first.</summary>
    internal byte[] ReadDon(GlDonTarget target)
    {
        var pixels = new byte[target.Pixels.Width * target.Pixels.Height * 4];
        fixed (byte* data = pixels)
        {
            _gl.PixelStorei(Gl.PackAlignment, 1);
            _gl.ReadPixels(0, 0, (int)target.Pixels.Width, (int)target.Pixels.Height, Gl.Rgba, Gl.UnsignedByte, data);
        }
        return pixels;
    }

    internal void EndDon()
    {
        var gl = _gl;
        gl.BindFramebuffer(Gl.Framebuffer, 0);
        gl.Disable(Gl.DepthTest);
        gl.DepthMask(1);
        gl.Disable(Gl.AlphaTest);
        gl.AlphaFunc(Gl.Gequal, .5f);
        gl.Enable(Gl.StencilTest);
        gl.BlendFunc(_blend.Source, _blend.Destination);
        gl.LoadIdentity();
        gl.Ortho(0, 1, 1, 0, -1, 1);
        gl.MatrixMode(Gl.Modelview);
        gl.ActiveTexture(Gl.Texture1);
        gl.Enable(Gl.Texture2D);
        gl.ActiveTexture(Gl.Texture0);
        gl.EnableClientState(Gl.ColorArray);
    }
}

/// <summary>Don-chan's textures: his model's, then with his outline and his puchi (<see cref="TextureId"/>, on the frame).</summary>
internal sealed class GlDonTarget
{
    public uint ModelBuffer, FinalBuffer, Depth, Model, Final;
    // The textures' size, powers of two; the picture's is Pixels, from their first row and column.
    public int Width, Height;
    public (uint Width, uint Height) Pixels;
    public RenderTextureId TextureId;
    // The final texture as the frame draws it, and the target of the size before this one.
    public GlRenderDevice.GlTexture Picture = null!;
    public GlDonTarget? Spare;
}

internal readonly record struct GlDonMaterial(uint Texture, int WrapS, int WrapT, bool Nearest, float AlphaReference, bool Blended,
    bool WritesDepth, bool Black);
