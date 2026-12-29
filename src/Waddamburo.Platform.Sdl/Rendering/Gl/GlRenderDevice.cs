using System.Diagnostics;
using System.Runtime.InteropServices;
using Waddamburo.Formats.Nut;

namespace Waddamburo.Platform.Sdl.Rendering;

/// <summary>
/// The compositor on OpenGL 1.x's fixed-function pipeline, for Pinedra's GPU on the MiSTer (WADDAMBURO_RENDERER=pinedra;
/// elsewhere the same calls go to an SDL OpenGL window, to test them). Every image it gives GL is of powers of two
/// (<see cref="GlTextureImage"/>). The game's BC1/BC3 textures, where the bake has not made them already, are decoded
/// and resampled as they are uploaded (no compressed formats on Pinedra), to about half size where the stage is shown at
/// 360 lines or fewer (Pinedra has about 168 MB for textures; the game's are sized for 720). RGBA textures keep their
/// texels, padded: text is rasterized for the window's own pixels. No frosted backdrop, BC7 or effects editor.
/// </summary>
internal sealed unsafe partial class GlRenderDevice : IRenderDevice
{
    private readonly GlContext _context;
    private readonly Gl _gl;
    private readonly StageLayout _layout = new();
    private readonly Dictionary<uint, GlTexture> _textures = [];
    // Upscaled copies drawn in place of their originals (same id).
    private readonly Dictionary<uint, GlTexture> _replacements = [];
    private readonly Func<RenderTextureId, bool> _known;
    private readonly string _description;
    private readonly uint _white;
    private readonly bool _halve;
    private uint _nextTextureId = 1;
    private long _textureBytes;
    private Vertex* _vertices;
    private uint* _indices;
    private int _capacity; // quads
    private int[] _drawn = []; // the frame's visible quads, by index
    private (uint Width, uint Height) _size;
    private int _draws;
    private int _quads;
    private int _visible;
    private TimeSpan _drawTime, _swapTime;
    private bool _disposed;

    // What is set now, so a batch changes only what differs.
    private uint _bound;
    private (uint Source, uint Destination) _blend;
    private RenderColor _add;
    private RenderMaskOperation _mask;
    private byte _maskDepth;

    /// <summary>WADDAMBURO_RENDERER=pinedra.</summary>
    public static bool Requested => Environment.GetEnvironmentVariable("WADDAMBURO_RENDERER")?.ToLowerInvariant() == "pinedra";

    public GlRenderDevice(GlContext context)
    {
        _context = context;
        _gl = new Gl(context.Load);
        _known = id => _textures.ContainsKey(id.Value);
        var gl = _gl;
        // WADDAMBURO_GL_TEXTURES=full or half overrides the choice by the stage's size.
        var (width, height) = context.FramebufferSize();
        _halve = Environment.GetEnvironmentVariable("WADDAMBURO_GL_TEXTURES") switch
        {
            "full" => false,
            "half" => true,
            _ => Math.Min(height, width * 9 / 16) <= 360,
        };
        _description = $"renderer\tOpenGL 1.x on {context.Name}: {gl.String(Gl.Renderer)}, {gl.String(Gl.Version)}; "
            + $"game art at {(_halve ? "about half" : "full")} size, powers of two";
        gl.Disable(Gl.DepthTest);
        gl.Disable(Gl.CullFace);
        gl.Disable(Gl.Lighting);
        // Positions are normalized to the stage, (0, 0) top-left.
        gl.MatrixMode(Gl.Projection);
        gl.LoadIdentity();
        gl.Ortho(0, 1, 1, 0, -1, 1);
        gl.MatrixMode(Gl.Modelview);
        gl.LoadIdentity();
        gl.Enable(Gl.Blend);
        _blend = (Gl.One, Gl.OneMinusSrcAlpha);
        gl.BlendFunc(_blend.Source, _blend.Destination);
        gl.Enable(Gl.StencilTest);
        gl.StencilFunc(Gl.Equal, 0, 0xff);
        gl.StencilOp(Gl.Keep, Gl.Keep, Gl.Keep);
        // A mask's transparent texels leave the stencil alone.
        gl.AlphaFunc(Gl.Gequal, .5f);

        // Unit 1 finishes each colour (combine): a white texel, so that it runs at all.
        gl.ActiveTexture(Gl.Texture1);
        uint white;
        gl.GenTextures(1, &white);
        _white = white;
        gl.BindTexture(Gl.Texture2D, white);
        gl.TexParameteri(Gl.Texture2D, Gl.TextureMinFilter, Gl.Nearest);
        gl.TexParameteri(Gl.Texture2D, Gl.TextureMagFilter, Gl.Nearest);
        var texel = uint.MaxValue;
        gl.TexImage2D(Gl.Texture2D, 0, (int)Gl.Rgba, 1, 1, 0, Gl.Rgba, Gl.UnsignedByte, &texel);
        gl.Enable(Gl.Texture2D);
        gl.TexEnvi(Gl.TextureEnv, Gl.TextureEnvMode, Gl.Combine);
        combine(default);
        // Unit 0: the texture times the multiply colour (the vertices' colour).
        gl.ActiveTexture(Gl.Texture0);
        gl.Enable(Gl.Texture2D);
        gl.TexEnvi(Gl.TextureEnv, Gl.TextureEnvMode, Gl.Modulate);
        gl.EnableClientState(Gl.VertexArray);
        gl.EnableClientState(Gl.TextureCoordArray);
        gl.EnableClientState(Gl.ColorArray);
        _size = context.FramebufferSize();
        SetVsync(true);
    }

    public string Name => $"OpenGL 1.x ({_context.Name})";

    /// <summary>Game art is kept at about half size (<see cref="GlTextureImage.ArtSize"/>).</summary>
    public bool HalvesArt => _halve;

    public RenderTextureId UploadRgba8(uint width, uint height, ReadOnlySpan<byte> pixels, bool atlas = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        checkRgba(width, height, pixels);
        return add(create(width, height, pixels));
    }

    private RenderTextureId add(GlTexture texture)
    {
        var id = new RenderTextureId(_nextTextureId++);
        _textures.Add(id.Value, texture);
        return id;
    }

    public RenderTextureId[] UploadRgba8Batch(IReadOnlyList<RgbaTextureUpload> uploads)
    {
        ArgumentNullException.ThrowIfNull(uploads);
        var ids = new RenderTextureId[uploads.Count];
        for (var index = 0; index < ids.Length; index++)
            ids[index] = UploadRgba8(uploads[index].Width, uploads[index].Height, uploads[index].Pixels.Span);
        return ids;
    }

    public void UpdateRgba8(RenderTextureId id, uint width, uint height, ReadOnlySpan<byte> pixels)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_textures.TryGetValue(id.Value, out var texture))
            throw new ArgumentException($"Texture {id.Value} is not owned by this render device.", nameof(id));
        checkRgba(width, height, pixels);
        bind(texture.Name);
        // Defined anew, not glTexSubImage2D: Pinedra takes a whole power-of-two image in one pass.
        define(texture, width, height, pixels);
    }

    public bool TryReplaceRgba8(RenderTextureId id, uint width, uint height, ReadOnlySpan<byte> pixels, bool keepOriginal = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        checkRgba(width, height, pixels);
        if (!_textures.TryGetValue(id.Value, out var original))
            return false;
        if (!keepOriginal)
        {
            bind(original.Name);
            define(original, width, height, pixels);
            return true;
        }
        var replacement = create(width, height, pixels);
        if (_replacements.Remove(id.Value, out var previous))
            delete(previous);
        _replacements[id.Value] = replacement;
        return true;
    }

    public bool TryReplaceBc7(RenderTextureId id, uint width, uint height, ReadOnlySpan<byte> blocks) =>
        throw new NotSupportedException("The OpenGL 1.x renderer draws no BC7 textures.");

    public bool SupportsBc7 => false;

    public bool BlursBackdrop => false;

    public RenderTextureId UploadBc7(uint width, uint height, ReadOnlySpan<byte> blocks) =>
        throw new NotSupportedException("The OpenGL 1.x renderer draws no BC7 textures.");

    /// <summary>
    /// BC1 and BC3, decoded one texture at a time here: the game keeps them compressed (slices of its mapped archives)
    /// until then, not a scene's worth of RGBA.
    /// </summary>
    public bool Supports(TextureBlockFormat format) => format is TextureBlockFormat.Bc1 or TextureBlockFormat.Bc3;

    // Decoded and resampled in native memory, freed at once: no garbage for the GC to catch up with.
    public RenderTextureId UploadBlocks(TextureBlockFormat format, uint width, uint height, ReadOnlySpan<byte> blocks, bool atlas = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!Supports(format))
            throw new NotSupportedException($"The OpenGL 1.x renderer draws no {format} textures.");
        var (w, h) = (checked((int)width), checked((int)height));
        var (artWidth, artHeight) = GlTextureImage.ArtSize(width, height, _halve);
        var length = checked(w * h * 4);
        var decoded = (byte*)NativeMemory.Alloc((nuint)length);
        byte* resampled = null;
        try
        {
            var rgba = new Span<byte>(decoded, length);
            if (format == TextureBlockFormat.Bc1)
                BlockCompressionDecoder.DecodeBc1(blocks, w, h, rgba);
            else
                BlockCompressionDecoder.DecodeBc3(blocks, w, h, rgba);
            if (artWidth != width || artHeight != height)
            {
                var size = checked((int)(artWidth * artHeight * 4));
                resampled = (byte*)NativeMemory.Alloc((nuint)size);
                var target = new Span<byte>(resampled, size);
                GlTextureImage.Resample(rgba, w, h, target, (int)artWidth, (int)artHeight);
                rgba = target;
            }
            return add(create(artWidth, artHeight, rgba));
        }
        finally
        {
            NativeMemory.Free(decoded);
            NativeMemory.Free(resampled);
        }
    }

    public bool ShowReplacements { get; set; } = true;

    public void ReleaseTexture(RenderTextureId id)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_textures.Remove(id.Value, out var texture))
            throw new ArgumentException($"Texture {id.Value} is not owned by this render device.", nameof(id));
        delete(texture);
        if (_replacements.Remove(id.Value, out var replacement))
            delete(replacement);
    }

    /// <summary>Always: the swap itself waits when the GPU is behind or for the vertical sync.</summary>
    public bool TryAcquireSwapchain()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return true;
    }

    public RenderViewport StageViewport { get; private set; }

    public RenderRectangle? StageRegion { get => _layout.Region; set => _layout.Region = value; }

    /// <summary>Not used: the layout editor's.</summary>
    public RenderRectangle? StageBox { get; set; }

    public bool Squeeze43 { get => _layout.Squeeze43; set => _layout.Squeeze43 = value; }

    public (float Size, float X, float Y) Letterbox { get => _layout.Letterbox; set => _layout.Letterbox = value; }

    /// <summary>Not used: the framebuffer is already the small one (Pinedra's size).</summary>
    public int RenderHeight { get; set; }

    public void SetVsync(bool vsync)
    {
        vsync &= Environment.GetEnvironmentVariable("WADDAMBURO_PRESENT_MODE") is not ("immediate" or "mailbox");
        _context.SwapInterval(vsync ? 1 : 0);
        ShowsEveryFrame = vsync && _context.KeepsOrder;
    }

    public bool ShowsEveryFrame { get; private set; }

    public RenderCapture? Present(RenderFrame frame, bool capture = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(frame);
        RenderQuadRules.Validate(frame, _known);
        var gl = _gl;
        var start = Stopwatch.GetTimestamp();
        _size = _context.FramebufferSize();
        var (width, height) = _size;
        var viewport = _layout.Fit(frame, width, height);
        StageViewport = viewport;

        // The whole framebuffer (letterbox bars included) takes the clear colour; the stage draws inside.
        gl.Disable(Gl.ScissorTest);
        _draws = _madeInFrame = 0;
        mask(RenderMaskOperation.Draw); // colour writes on, for the clear too
        recordPrepasses(frame.QuadSpan);
        var clear = frame.ClearColor;
        gl.ClearColor(Math.Clamp(clear.Red, 0, 1), Math.Clamp(clear.Green, 0, 1), Math.Clamp(clear.Blue, 0, 1), Math.Clamp(clear.Alpha, 0, 1));
        gl.ClearStencil(0);
        gl.Clear(Gl.ColorBufferBit | Gl.StencilBufferBit);
        // GL counts rows from the bottom.
        var bottom = (int)height - viewport.Y - viewport.Height;
        gl.Viewport(viewport.X, bottom, viewport.Width, viewport.Height);
        gl.Scissor(viewport.X, bottom, viewport.Width, viewport.Height);
        gl.Enable(Gl.ScissorTest);
        var quads = frame.QuadSpan;
        _quads = quads.Length;
        // A frosted backdrop's quads draw as the rest (BlursBackdrop is false: overlays darken instead).
        draw(quads);
        var result = capture ? read(width, height) : null;
        var swap = Stopwatch.GetTimestamp();
        _context.Swap();
        (_drawTime, _swapTime) = (Stopwatch.GetElapsedTime(start, swap), Stopwatch.GetElapsedTime(swap));
        uploadLater();
        return result;
    }

    public IReadOnlyList<string> Describe() => [_description, $"display\tframebuffer {_size.Width}x{_size.Height}"];

    public string Stats() =>
        $"; gl {_draws} draws, {_visible} of {_quads} quads, drawn in {_drawTime.TotalMilliseconds:F1} ms ({_madeInFrame} textures made, {_laterCount} to come), waited {_swapTime.TotalMilliseconds:F1} ms; {_size.Width}x{_size.Height}, textures {_textureBytes / 1048576} MiB";

    public int TextureCount => _textures.Count + _replacements.Count;

    public long TextureBytes => _textureBytes;

    // Pinedra has about 168 MB for textures (its SDK's docs/02-the-gpu.md). Room is left for the ones outside the scenes'
    // accounts (text, art, overlays) and for the driver's own.
    public long? TextureBudget => 128L << 20;

    public string TextureUsage => $"{_textures.Count + _replacements.Count}, {_textureBytes / 1048576} MiB";

    private void draw(ReadOnlySpan<RenderQuad> quads)
    {
        reserve(quads.Length);
        if (_drawn.Length < quads.Length)
            _drawn = new int[_capacity];
        var drawn = _drawn;
        var count = 0;
        GlTexture? texture = null;
        var textureId = 0u;
        for (var index = 0; index < quads.Length; index++)
        {
            ref readonly var quad = ref quads[index];
            if (RenderQuadRules.Invisible(quad) || RenderQuadRules.ShaderLight(quad))
                continue;
            if (texture is null || quad.Texture.Value != textureId)
                (texture, textureId) = (textureOf(quad), quad.Texture.Value);
            var color = pack(quad.MultiplyColor);
            var corners = _vertices + count * 4;
            drawn[count++] = index;
            var (u, v) = (texture.ScaleU, texture.ScaleV);
            corners[0] = new Vertex(quad.TopLeft, color, u, v);
            corners[1] = new Vertex(quad.TopRight, color, u, v);
            corners[2] = new Vertex(quad.BottomRight, color, u, v);
            corners[3] = new Vertex(quad.BottomLeft, color, u, v);
        }
        _visible = count;
        if (count == 0)
            return;
        var gl = _gl;
        var vertices = (byte*)_vertices;
        gl.VertexPointer(2, Gl.Float, sizeof(Vertex), vertices);
        gl.TexCoordPointer(2, Gl.Float, sizeof(Vertex), vertices + 8);
        gl.ColorPointer(4, Gl.UnsignedByte, sizeof(Vertex), vertices + 16);

        // One draw per run of quads that share texture, sampling, blend, stencil state and add colour (unit 1's constant).
        var start = 0;
        for (var index = 1; index <= count; index++)
        {
            ref readonly var first = ref quads[drawn[start]];
            if (index < count && RenderQuadRules.SameBatch(first, quads[drawn[index]]) && first.AddColor == quads[drawn[index]].AddColor)
                continue;
            apply(first);
            gl.DrawElements(Gl.Triangles, (index - start) * 6, Gl.UnsignedInt, _indices + start * 6);
            _draws++;
            start = index;
        }
    }

    private GlTexture textureOf(in RenderQuad quad)
    {
        if (ShowReplacements && _replacements.Count > 0 && _replacements.TryGetValue(quad.Texture.Value, out var replacement))
            return replacement;
        var texture = _textures[quad.Texture.Value];
        if (texture.Later is not null)
        {
            defineLater(texture);
            _madeInFrame++;
        }
        return texture;
    }


    private void apply(in RenderQuad quad)
    {
        var gl = _gl;
        var texture = textureOf(quad);
        bind(texture.Name);
        var filter = quad.Sampling == RenderSampling.Nearest ? Gl.Nearest : Gl.Linear;
        if (texture.Filter != filter)
        {
            gl.TexParameteri(Gl.Texture2D, Gl.TextureMinFilter, filter);
            gl.TexParameteri(Gl.Texture2D, Gl.TextureMagFilter, filter);
            texture.Filter = filter;
        }
        var wrap = RenderQuadRules.Tiles(quad) ? Gl.Repeat : Gl.ClampToEdge;
        if (wrap == Gl.Repeat && texture.ScaleU * texture.ScaleV < 1 && !texture.TiledPadded)
        {
            // GL 1.x repeats the whole image, padding and all: such a texture should come as game art (resampled).
            Console.Error.WriteLine($"Warning GL: texture {quad.Texture.Value} ({texture.Width}x{texture.Height}, padded) tiles; its padding shows.");
            texture.TiledPadded = true;
        }
        if (texture.Wrap != wrap)
        {
            gl.TexParameteri(Gl.Texture2D, Gl.TextureWrapS, wrap);
            gl.TexParameteri(Gl.Texture2D, Gl.TextureWrapT, wrap);
            texture.Wrap = wrap;
        }
        if (quad.AddColor != _add)
        {
            gl.ActiveTexture(Gl.Texture1);
            combine(quad.AddColor);
            gl.ActiveTexture(Gl.Texture0);
        }
        var blend = blendFor(quad.Blend, premultiplied: quad.AddColor == default);
        if (blend != _blend)
        {
            gl.BlendFunc(blend.Source, blend.Destination);
            _blend = blend;
        }
        mask(quad.MaskOperation);
        if (quad.MaskDepth != _maskDepth)
        {
            gl.StencilFunc(Gl.Equal, quad.MaskDepth, 0xff);
            _maskDepth = quad.MaskDepth;
        }
    }

    // Unit 1 (active) finishes the colour the texture and the multiply colour made, straight alpha. Without an add colour
    // it premultiplies, as the blend factors take it (bgfx's shader does the same). With one it adds it, and the blend
    // premultiplies by the source alpha instead. The constant is clamped to 0..1, so a negative add is subtracted, and
    // one of mixed signs takes ADD_SIGNED (prev + c - 0.5: within +-0.5).
    private void combine(RenderColor add)
    {
        var gl = _gl;
        _add = add;
        if (add == default)
        {
            gl.TexEnvi(Gl.TextureEnv, Gl.CombineRgb, Gl.Modulate);
            gl.TexEnvi(Gl.TextureEnv, Gl.Source0Rgb, Gl.Previous);
            gl.TexEnvi(Gl.TextureEnv, Gl.Operand0Rgb, (int)Gl.SrcColor);
            gl.TexEnvi(Gl.TextureEnv, Gl.Source1Rgb, Gl.Previous);
            gl.TexEnvi(Gl.TextureEnv, Gl.Operand1Rgb, (int)Gl.SrcAlpha);
            gl.TexEnvi(Gl.TextureEnv, Gl.CombineAlpha, Gl.Replace);
            gl.TexEnvi(Gl.TextureEnv, Gl.Source0Alpha, Gl.Previous);
            gl.TexEnvi(Gl.TextureEnv, Gl.Operand0Alpha, (int)Gl.SrcAlpha);
            return;
        }
        var (rgb, r, g, b) = (add.Red, add.Green, add.Blue) switch
        {
            var (red, green, blue) when red >= 0 && green >= 0 && blue >= 0 => (Gl.Add, red, green, blue),
            var (red, green, blue) when red <= 0 && green <= 0 && blue <= 0 => (Gl.Subtract, -red, -green, -blue),
            var (red, green, blue) => (Gl.AddSigned, red + .5f, green + .5f, blue + .5f),
        };
        var constant = stackalloc float[4] { r, g, b, Math.Abs(add.Alpha) };
        gl.TexEnvi(Gl.TextureEnv, Gl.CombineRgb, rgb);
        gl.TexEnvi(Gl.TextureEnv, Gl.Source0Rgb, Gl.Previous);
        gl.TexEnvi(Gl.TextureEnv, Gl.Operand0Rgb, (int)Gl.SrcColor);
        gl.TexEnvi(Gl.TextureEnv, Gl.Source1Rgb, Gl.Constant);
        gl.TexEnvi(Gl.TextureEnv, Gl.Operand1Rgb, (int)Gl.SrcColor);
        gl.TexEnvi(Gl.TextureEnv, Gl.CombineAlpha, add.Alpha >= 0 ? Gl.Add : Gl.Subtract);
        gl.TexEnvi(Gl.TextureEnv, Gl.Source0Alpha, Gl.Previous);
        gl.TexEnvi(Gl.TextureEnv, Gl.Operand0Alpha, (int)Gl.SrcAlpha);
        gl.TexEnvi(Gl.TextureEnv, Gl.Source1Alpha, Gl.Constant);
        gl.TexEnvi(Gl.TextureEnv, Gl.Operand1Alpha, (int)Gl.SrcAlpha);
        gl.TexEnvfv(Gl.TextureEnv, Gl.TextureEnvColor, constant);
    }

    // Premultiplied source: normal s + d(1 - sa), add s + d, screen s + d(1 - s), multiply sd + d(1 - sa). A straight one
    // (an add colour) is premultiplied by SRC_ALPHA, where screen's d(1 - s) and multiply's sd then miss the source alpha
    // (exact where it is 1).
    private static (uint Source, uint Destination) blendFor(RenderBlend blend, bool premultiplied) => (
        blend == RenderBlend.Multiply ? Gl.DstColor : premultiplied ? Gl.One : Gl.SrcAlpha,
        blend switch
        {
            RenderBlend.Add => Gl.One,
            RenderBlend.Screen => Gl.OneMinusSrcColor,
            _ => Gl.OneMinusSrcAlpha,
        });

    // A mask operation writes only the stencil (depth + 1 on push, - 1 on pop), where its texels are opaque enough.
    private void mask(RenderMaskOperation operation)
    {
        if (operation == _mask)
            return;
        var gl = _gl;
        var color = operation == RenderMaskOperation.Draw ? (byte)1 : (byte)0;
        gl.ColorMask(color, color, color, color);
        if (operation == RenderMaskOperation.Draw)
            gl.Disable(Gl.AlphaTest);
        else
            gl.Enable(Gl.AlphaTest);
        gl.StencilOp(Gl.Keep, Gl.Keep, operation switch
        {
            RenderMaskOperation.Push => Gl.Incr,
            RenderMaskOperation.Pop => Gl.Decr,
            _ => Gl.Keep,
        });
        _mask = operation;
    }

    private void bind(uint name)
    {
        if (name == _bound)
            return;
        _gl.BindTexture(Gl.Texture2D, name);
        _bound = name;
    }

    private GlTexture create(uint width, uint height, ReadOnlySpan<byte> pixels)
    {
        var texture = create();
        define(texture, width, height, pixels);
        return texture;
    }

    // A texture without its image yet, bound.
    private GlTexture create()
    {
        uint name;
        _gl.GenTextures(1, &name);
        var texture = new GlTexture(name);
        bind(name);
        // The filter before the image: GL's default takes mipmaps, and Pinedra uploads a texture without them in one pass.
        _gl.TexParameteri(Gl.Texture2D, Gl.TextureMinFilter, texture.Filter);
        _gl.TexParameteri(Gl.Texture2D, Gl.TextureMagFilter, texture.Filter);
        _gl.TexParameteri(Gl.Texture2D, Gl.TextureWrapS, texture.Wrap);
        _gl.TexParameteri(Gl.Texture2D, Gl.TextureWrapT, texture.Wrap);
        return texture;
    }

    // The bound texture's image: padded to powers of two where it is not (in native memory, freed at once), its UVs
    // scaled to the part that is the texture.
    private void define(GlTexture texture, uint width, uint height, ReadOnlySpan<byte> pixels)
    {
        forgetLater(texture);
        var (potWidth, potHeight) = (GlTextureImage.PowerOfTwo(width), GlTextureImage.PowerOfTwo(height));
        if (potWidth == width && potHeight == height)
            image(width, height, pixels);
        else
        {
            var size = checked((int)(potWidth * potHeight * 4));
            var padded = (byte*)NativeMemory.Alloc((nuint)size);
            try
            {
                var target = new Span<byte>(padded, size);
                GlTextureImage.Pad(pixels, (int)width, (int)height, target, (int)potWidth, (int)potHeight);
                image(potWidth, potHeight, target);
            }
            finally
            {
                NativeMemory.Free(padded);
            }
        }
        size(texture, width, height);
    }

    private void size(GlTexture texture, uint width, uint height)
    {
        var (potWidth, potHeight) = (GlTextureImage.PowerOfTwo(width), GlTextureImage.PowerOfTwo(height));
        (texture.Width, texture.Height) = (width, height);
        (texture.ScaleU, texture.ScaleV) = ((float)width / potWidth, (float)height / potHeight);
        var bytes = (long)potWidth * potHeight * 4;
        _textureBytes += bytes - texture.Bytes;
        texture.Bytes = bytes;
    }

    private void image(uint width, uint height, ReadOnlySpan<byte> pixels)
    {
        fixed (byte* data = pixels)
            _gl.TexImage2D(Gl.Texture2D, 0, (int)Gl.Rgba, (int)width, (int)height, 0, Gl.Rgba, Gl.UnsignedByte, data);
    }

    private void delete(GlTexture texture)
    {
        forgetLater(texture);
        var name = texture.Name;
        _gl.DeleteTextures(1, &name);
        _textureBytes -= texture.Bytes;
        if (_bound == name)
            _bound = 0;
    }

    private static void checkRgba(uint width, uint height, ReadOnlySpan<byte> pixels)
    {
        ArgumentOutOfRangeException.ThrowIfZero(width);
        ArgumentOutOfRangeException.ThrowIfZero(height);
        if ((ulong)pixels.Length != checked((ulong)width * height * 4))
            throw new ArgumentException("RGBA8 data must contain exactly width * height * 4 bytes.", nameof(pixels));
    }

    // Room for this many quads: their vertices, and the indices of two triangles each (0 1 2, 0 2 3).
    private void reserve(int quads)
    {
        if (quads <= _capacity)
            return;
        var capacity = Math.Max(quads, Math.Max(256, _capacity * 2));
        _vertices = (Vertex*)NativeMemory.Realloc(_vertices, (nuint)(capacity * 4 * sizeof(Vertex)));
        _indices = (uint*)NativeMemory.Realloc(_indices, (nuint)(capacity * 6 * sizeof(uint)));
        for (var quad = _capacity; quad < capacity; quad++)
        {
            var first = (uint)quad * 4;
            var indices = _indices + quad * 6;
            indices[0] = first;
            indices[1] = first + 1;
            indices[2] = first + 2;
            indices[3] = first;
            indices[4] = first + 2;
            indices[5] = first + 3;
        }
        _capacity = capacity;
    }

    // Bytes R, G, B, A in memory (both targets are little-endian); vertex colours are 0..1 in fixed function anyway.
    private static uint pack(RenderColor color)
    {
        static uint channel(float value) => (uint)(Math.Clamp(value, 0, 1) * 255 + .5f);
        return channel(color.Red) | channel(color.Green) << 8 | channel(color.Blue) << 16 | channel(color.Alpha) << 24;
    }

    // Top-down RGBA, as bgfx's captures.
    private RenderCapture read(uint width, uint height)
    {
        var rows = new byte[checked((int)(width * height * 4))];
        fixed (byte* data = rows)
        {
            _gl.PixelStorei(Gl.PackAlignment, 1);
            _gl.ReadPixels(0, 0, (int)width, (int)height, Gl.Rgba, Gl.UnsignedByte, data);
        }
        var pixels = new byte[rows.Length];
        var stride = (int)width * 4;
        for (var row = 0; row < height; row++)
            rows.AsSpan(row * stride, stride).CopyTo(pixels.AsSpan(((int)height - 1 - row) * stride, stride));
        return new RenderCapture(width, height, ImmutableCollectionsMarshal.AsImmutableArray(pixels));
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        stopLater();
        foreach (var texture in _textures.Values.Concat(_replacements.Values))
            delete(texture);
        _textures.Clear();
        _replacements.Clear();
        var white = _white;
        _gl.DeleteTextures(1, &white);
        NativeMemory.Free(_vertices);
        NativeMemory.Free(_indices);
        NativeMemory.Free(_ringIndices);
        _vertices = null;
        _indices = null;
        _ringIndices = null;
        _context.Dispose();
        _disposed = true;
    }

    internal sealed class GlTexture(uint name)
    {
        public uint Name { get; } = name;
        // The texture's own size, and the part of its power-of-two image it takes (1: all of it).
        public uint Width { get; set; }
        public uint Height { get; set; }
        public float ScaleU { get; set; } = 1;
        public float ScaleV { get; set; } = 1;
        // The core's bytes for its image.
        public long Bytes { get; set; }
        public int Filter { get; set; } = Gl.Linear;
        public int Wrap { get; set; } = Gl.ClampToEdge;
        public bool TiledPadded { get; set; }
        // Its image is still to come.
        public LaterPixels? Later { get; set; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Vertex(RenderVertex corner, uint color, float scaleU, float scaleV)
    {
        public readonly float X = corner.X;
        public readonly float Y = corner.Y;
        public readonly float U = corner.U * scaleU;
        public readonly float V = corner.V * scaleV;
        public readonly uint Color = color;
    }
}
