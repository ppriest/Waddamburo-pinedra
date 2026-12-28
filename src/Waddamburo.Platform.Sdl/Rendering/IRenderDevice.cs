namespace Waddamburo.Platform.Sdl.Rendering;

/// <summary>
/// One window's compositor: textures, and frames of quads presented into the stage. bgfx (<see cref="RenderDevice"/>)
/// or OpenGL 1.x's fixed-function pipeline (<see cref="GlRenderDevice"/>, Pinedra's GPU).
/// </summary>
internal interface IRenderDevice : IDisposable
{
    /// <summary>The backend, for logs and reports.</summary>
    string Name { get; }

    /// <summary><paramref name="atlas"/>: the texture may share a larger one (never drawn tiled, never updated in place).</summary>
    RenderTextureId UploadRgba8(uint width, uint height, ReadOnlySpan<byte> pixels, bool atlas = false);

    RenderTextureId[] UploadRgba8Batch(IReadOnlyList<RgbaTextureUpload> uploads);

    /// <summary>
    /// A texture whose pixels may be asked for later, on another thread: at the latest when it is first drawn. By default
    /// it goes up at once.
    /// </summary>
    RenderTextureId UploadRgba8Later(uint width, uint height, TexturePixels pixels)
    {
        var made = new byte[checked((int)(width * height * 4))];
        pixels(made);
        return UploadRgba8(width, height, made);
    }

    /// <summary>The textures of <see cref="UploadRgba8Later"/> whose pixels have not come.</summary>
    int TexturesToCome => 0;

    /// <summary>Nothing moves on screen: a frame may spend longer on <see cref="UploadRgba8Later"/>'s textures.</summary>
    bool Still { get => false; set { } }

    /// <summary>Replaces the pixels of an owned texture of the same size (streamed video frames).</summary>
    void UpdateRgba8(RenderTextureId id, uint width, uint height, ReadOnlySpan<byte> pixels);

    /// <summary>
    /// Swaps an owned texture for new pixels of any size under the same id (UVs are normalised, so an upscaled copy
    /// drops in); false when the texture is gone. <paramref name="keepOriginal"/>: for <see cref="ShowReplacements"/> off.
    /// </summary>
    bool TryReplaceRgba8(RenderTextureId id, uint width, uint height, ReadOnlySpan<byte> pixels, bool keepOriginal = true);

    bool TryReplaceBc7(RenderTextureId id, uint width, uint height, ReadOnlySpan<byte> blocks);

    /// <summary>Whether BC7 textures can be drawn.</summary>
    bool SupportsBc7 { get; }

    /// <summary>A frame's backdrop can be drawn frosted (<see cref="RenderFrame.BlurredQuads"/>).</summary>
    bool BlursBackdrop { get; }

    RenderTextureId UploadBc7(uint width, uint height, ReadOnlySpan<byte> blocks);

    /// <summary>The block formats <see cref="UploadBlocks"/> takes.</summary>
    bool Supports(TextureBlockFormat format);

    /// <summary>A texture of 4x4 blocks, sizes multiples of 4.</summary>
    RenderTextureId UploadBlocks(TextureBlockFormat format, uint width, uint height, ReadOnlySpan<byte> blocks, bool atlas = false);

    /// <summary>Draw replaced textures (true) or their originals.</summary>
    bool ShowReplacements { get; set; }

    void ReleaseTexture(RenderTextureId id);

    /// <summary>Without blocking, whether the next <see cref="Present"/> can start.</summary>
    bool TryAcquireSwapchain();

    RenderCapture? Present(RenderFrame frame, bool capture = false);

    /// <summary>The last presented stage rectangle, in framebuffer pixels from the top left.</summary>
    RenderViewport StageViewport { get; }

    RenderRectangle? StageRegion { get; set; }

    RenderRectangle? StageBox { get; set; }

    bool Squeeze43 { get; set; }

    (float Size, float X, float Y) Letterbox { get; set; }

    /// <summary>The stage's resolution in lines when lower than the window's (0: the window's own).</summary>
    int RenderHeight { get; set; }

    /// <summary>Presents in step with the display (true) or at once.</summary>
    void SetVsync(bool vsync);

    /// <summary>Every frame is shown, in order, for one refresh of the screen: <see cref="Timing.FramePacer"/>.</summary>
    bool ShowsEveryFrame => false;

    /// <summary>What the game renders with and on, for a performance report.</summary>
    IReadOnlyList<string> Describe();

    /// <summary>The last presented frame's costs, for the recorder and the hitch trace.</summary>
    string Stats();

    /// <summary>Live textures, for leak hunting.</summary>
    string TextureUsage { get; }

    int TextureCount { get; }

    /// <summary>The textures' bytes, where the renderer has a <see cref="TextureBudget"/>.</summary>
    long TextureBytes => 0;

    /// <summary>The bytes textures may take, on a GPU with little memory; null: only their count is limited.</summary>
    long? TextureBudget => null;

    // What only bgfx has.

    ImGuiLayer? ImGuiLayer => null;

    bool? FilterSharpArt { get => null; set { } }

    void MarkSharp(RenderTextureId id, int width, int height) { }

    void SurfaceLost() { }

    void SetSkinShaderRoots(IReadOnlyList<string> roots) { }

    void InvalidateSkinShaders() { }

    bool SkinShadersDrawn => false;

    void UpdateAudio(ReadOnlySpan<byte> r8, System.Numerics.Vector4 levels) { }

    RenderTextureId CreatePreview(ushort width, ushort height) => throw new NotSupportedException($"{Name} draws no previews.");

    bool DrawPreview(RenderTextureId preview, RenderFrame frame) => false;

    void ReleasePreview(RenderTextureId preview) { }
}
