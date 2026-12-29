namespace Waddamburo.Platform.Sdl.Rendering;

/// <summary>Where <see cref="GlRenderDevice"/> puts a frame's stage: the region, the 4:3 squeeze and the letterbox, as <see cref="RenderDevice"/> does.</summary>
internal sealed class StageLayout
{
    /// <summary>Optional normalized region containing the aspect-fitted stage (editor panels surround it).</summary>
    public RenderRectangle? Region { get; set; }

    /// <summary>The whole 16:9 stage squeezed into a 4:3 viewport (a 4:3 layout's songs, and the editor previewing one).</summary>
    public bool Squeeze43 { get; set; }

    /// <summary>osu!-style letterbox: the stage at this fraction of its size, placed in the free space (0-1, 0.5 = centred).</summary>
    public (float Size, float X, float Y) Letterbox { get; set; } = (1, .5f, .5f);

    // How far the stage is into its 4:3 shape (0 16:9, 1 4:3), eased towards Squeeze43 so a switch slides, not jumps.
    private float _squeezed;
    private long _squeezedAt;
    private const float SqueezeSeconds = .35f;

    /// <summary>The frame's stage in a framebuffer of this size (once a frame: it advances the squeeze's slide).</summary>
    public RenderViewport Fit(RenderFrame frame, uint width, uint height)
    {
        if (Region is { } region)
        {
            var x = (int)Math.Clamp(region.X * width, 0, width - 1);
            var y = (int)Math.Clamp(region.Y * height, 0, height - 1);
            var w = (uint)Math.Clamp(region.Width * width, 1, width - x);
            var h = (uint)Math.Clamp(region.Height * height, 1, height - y);
            var fitted = stage169(frame) ? RenderViewport.AspectFit(w, h, stageAspect()) : frame.ResolveViewport(w, h);
            return fitted with { X = fitted.X + x, Y = fitted.Y + y };
        }
        return letterbox(stage169(frame) ? RenderViewport.AspectFit(width, height, stageAspect()) : frame.ResolveViewport(width, height),
            width, height);
    }

    // The 16:9 stage's shape this frame, in the slide between 16:9 and 4:3.
    private double stageAspect()
    {
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        var step = _squeezedAt == 0 ? 1 : (float)Math.Min(System.Diagnostics.Stopwatch.GetElapsedTime(_squeezedAt, now).TotalSeconds, 1 / 30d) / SqueezeSeconds;
        _squeezedAt = now;
        _squeezed = Squeeze43 ? Math.Min(1, _squeezed + step) : Math.Max(0, _squeezed - step);
        var eased = _squeezed * _squeezed * (3 - 2 * _squeezed); // smoothstep
        return 16d / 9 + (4d / 3 - 16d / 9) * eased;
    }

    // Only the 16:9 stage is squeezed (frames without an aspect, such as tools, draw as they are).
    private static bool stage169(RenderFrame frame) => frame.ContentAspectRatio is { } aspect && Math.Abs(aspect - 16d / 9) < .01;

    private RenderViewport letterbox(RenderViewport fitted, uint width, uint height)
    {
        var (size, x, y) = Letterbox;
        if (size >= 1)
            return fitted;
        var w = Math.Max(1, (int)(fitted.Width * size));
        var h = Math.Max(1, (int)(fitted.Height * size));
        return new RenderViewport((int)((width - w) * x), (int)((height - h) * y), w, h);
    }
}

/// <summary>What <see cref="GlRenderDevice"/> checks of a frame and how it batches quads.</summary>
internal static class RenderQuadRules
{
    /// <summary>Quads that one draw can take: the same texture, sampling, and blend and stencil state.</summary>
    public static bool SameBatch(in RenderQuad a, in RenderQuad b) =>
        a.Texture == b.Texture && a.Blend == b.Blend && a.MaskOperation == b.MaskOperation
        && a.MaskDepth == b.MaskDepth && a.Sampling == b.Sampling && Tiles(a) == Tiles(b);

    /// <summary>
    /// Authored shapes tile a texture by giving UVs beyond 0..1; everything else clamps so atlas edges do not bleed.
    /// </summary>
    public static bool Tiles(in RenderQuad quad)
    {
        static bool outside(RenderVertex vertex) =>
            vertex.U is < -0.001f or > 1.001f || vertex.V is < -0.001f or > 1.001f;
        return outside(quad.TopLeft) || outside(quad.TopRight) || outside(quad.BottomRight) || outside(quad.BottomLeft);
    }

    /// <summary>
    /// Whether a quad cannot change a pixel: no alpha at all, or wholly past one of the stage's edges (where the renderer
    /// clips to it). Movies keep their hidden parts in the frame: about half of Song Select's quads.
    /// </summary>
    public static bool Invisible(in RenderQuad quad)
    {
        // Less than half a step of an 8-bit alpha, as the vertex colour rounds it.
        const float none = .5f / 255;
        if (quad.MaskOperation == RenderMaskOperation.Draw && quad.MultiplyColor.Alpha < none && quad.AddColor.Alpha <= 0)
            return true;
        var a = quad.TopLeft;
        var b = quad.TopRight;
        var c = quad.BottomRight;
        var d = quad.BottomLeft;
        return a.X <= 0 && b.X <= 0 && c.X <= 0 && d.X <= 0 || a.X >= 1 && b.X >= 1 && c.X >= 1 && d.X >= 1
            || a.Y <= 0 && b.Y <= 0 && c.Y <= 0 && d.Y <= 0 || a.Y >= 1 && b.Y >= 1 && c.Y >= 1 && d.Y >= 1;
    }

    /// <summary>
    /// Whether a quad is only the light a skin's shader adds (the menus' menu_bg). A renderer without shaders leaves it out:
    /// its own texture, added instead, lies over the whole picture as a grey wash.
    /// </summary>
    public static bool ShaderLight(in RenderQuad quad) => quad.Blend == RenderBlend.Add && quad.Shader is { Name.Length: > 0 }
        && quad.MaskOperation == RenderMaskOperation.Draw;

    public static void Validate(RenderFrame frame, Func<RenderTextureId, bool> knownTexture)
    {
        validateColor(frame.ClearColor, nameof(frame.ClearColor));
        foreach (var quad in frame.QuadSpan)
        {
            if (!knownTexture(quad.Texture))
                throw new ArgumentException($"Render frame references unknown texture {quad.Texture.Value}.", nameof(frame));
            if (!Enum.IsDefined(quad.Sampling))
                throw new ArgumentException("Render frame contains an unknown sampling mode.", nameof(frame));
            if (!Enum.IsDefined(quad.MaskOperation)
                || (quad.MaskOperation == RenderMaskOperation.Push && quad.MaskDepth == byte.MaxValue)
                || (quad.MaskOperation == RenderMaskOperation.Pop && quad.MaskDepth == 0))
                throw new ArgumentException("Render frame contains an invalid stencil operation.", nameof(frame));
            if (!Enum.IsDefined(quad.Blend))
                throw new ArgumentException("Render frame contains an unknown blend mode.", nameof(frame));
            validateVertex(quad.TopLeft, nameof(quad.TopLeft));
            validateVertex(quad.TopRight, nameof(quad.TopRight));
            validateVertex(quad.BottomRight, nameof(quad.BottomRight));
            validateVertex(quad.BottomLeft, nameof(quad.BottomLeft));
            validateColor(quad.MultiplyColor, nameof(quad.MultiplyColor));
            validateColor(quad.AddColor, nameof(quad.AddColor));
        }
    }

    private static void validateVertex(RenderVertex vertex, string name)
    {
        if (!float.IsFinite(vertex.X) || !float.IsFinite(vertex.Y)
            || !float.IsFinite(vertex.U) || !float.IsFinite(vertex.V))
            throw new ArgumentException($"{name} must contain finite values.");
    }

    private static void validateColor(RenderColor color, string name)
    {
        if (!float.IsFinite(color.Red) || !float.IsFinite(color.Green)
            || !float.IsFinite(color.Blue) || !float.IsFinite(color.Alpha))
            throw new ArgumentException($"{name} must contain finite values.");
    }
}
