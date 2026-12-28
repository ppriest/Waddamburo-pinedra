using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.Platform.Sdl;

// Textures: the renderer's uploads, replacements and releases, on the owner thread.
public sealed unsafe partial class SdlApplication
{
    // atlas: may share an atlas page: never drawn tiled (UVs past 0..1), never updated in place.
    public RenderTextureId UploadRgba8(uint width, uint height, ReadOnlySpan<byte> pixels, bool atlas = false)
    {
        ensureOwnerThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _renderer!.UploadRgba8(width, height, pixels, atlas);
    }

    /// <summary>A texture whose pixels may be asked for later, on another thread: at the latest when it is first drawn.</summary>
    public RenderTextureId UploadRgba8Later(uint width, uint height, TexturePixels pixels)
    {
        ensureOwnerThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _renderer!.UploadRgba8Later(width, height, pixels);
    }

    /// <summary>The textures of <see cref="UploadRgba8Later"/> whose pixels have not come.</summary>
    public int TexturesToCome => _renderer?.TexturesToCome ?? 0;

    /// <summary>Nothing moves on screen: a frame may spend longer on <see cref="UploadRgba8Later"/>'s textures.</summary>
    public bool Still { set => _renderer!.Still = value; }

    /// <summary>Whether BC7 textures can be drawn (natively, or decoded by bgfx).</summary>
    public bool SupportsBc7 => _renderer?.SupportsBc7 ?? false;

    /// <summary>A movie texture of 1080-line art: drawn unfiltered as <see cref="DisplaySettings.FilterSharpArt"/> says.</summary>
    public void MarkSharp(RenderTextureId texture, int width, int height) => _renderer!.MarkSharp(texture, width, height);

    /// <summary>Overlays can blur what is under them (frosted glass); else they darken it.</summary>
    public bool BlursBackdrop => _renderer?.BlursBackdrop ?? false;

    public RenderTextureId UploadBc7(uint width, uint height, ReadOnlySpan<byte> blocks)
    {
        ensureOwnerThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _renderer!.UploadBc7(width, height, blocks);
    }

    /// <summary>Whether the GPU draws this block format natively (false before the renderer starts).</summary>
    public bool Supports(TextureBlockFormat format) => _renderer?.Supports(format) ?? false;

    public RenderTextureId UploadBlocks(TextureBlockFormat format, uint width, uint height, ReadOnlySpan<byte> blocks, bool atlas = false)
    {
        ensureOwnerThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _renderer!.UploadBlocks(format, width, height, blocks, atlas);
    }

    public bool TryReplaceBc7(RenderTextureId texture, uint width, uint height, ReadOnlySpan<byte> blocks)
    {
        ensureOwnerThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _renderer!.TryReplaceBc7(texture, width, height, blocks);
    }

    public RenderTextureId[] UploadRgba8Batch(IReadOnlyList<RgbaTextureUpload> uploads)
    {
        ensureOwnerThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _renderer!.UploadRgba8Batch(uploads);
    }

    public void UpdateRgba8(RenderTextureId texture, uint width, uint height, ReadOnlySpan<byte> pixels)
    {
        ensureOwnerThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
        _renderer!.UpdateRgba8(texture, width, height, pixels);
    }

    /// <summary>F9: upscaled textures shown (true) or the originals, for comparison.</summary>
    public bool ShowUpscaled => _renderer?.ShowReplacements ?? true;

    public bool TryReplaceRgba8(RenderTextureId texture, uint width, uint height, ReadOnlySpan<byte> pixels, bool keepOriginal = true)
    {
        ensureOwnerThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _renderer!.TryReplaceRgba8(texture, width, height, pixels, keepOriginal);
    }

    // The last presented frame's costs, as the renderer counts them.
    private string gpuStats() => _renderer?.Stats() ?? "";

    /// <summary>Live textures against the renderer's limit ("live/max").</summary>
    public int TextureCount => _renderer?.TextureCount ?? 0;

    public string TextureUsage => _renderer?.TextureUsage ?? "";

    /// <summary>Whether so many more textures of so many bytes stay within the renderer's texture memory (true: it has no limit).</summary>
    public bool TextureBytesFit(long more) => _renderer?.TextureBudget is not { } budget || _renderer.TextureBytes + more <= budget;

    /// <summary>The GPU has little texture memory: screens are not loaded before they are asked for.</summary>
    public bool TextureMemoryShort => _renderer?.TextureBudget is not null;

    public void ReleaseTexture(RenderTextureId texture)
    {
        ensureOwnerThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
        _renderer!.ReleaseTexture(texture);
    }

    /// <summary>
    /// The OpenGL 1.x renderer's game-art size, which pack of textures made ahead it takes ("half" or "full",
    /// <see cref="GlTextureImage.ArtSize"/>); null on bgfx.
    /// </summary>
    public string? GlArtSize => _renderer is GlRenderDevice gl ? gl.HalvesArt ? "half" : "full" : null;

    /// <summary>The Don's 3D renderer; null on OpenGL 1.x for Nijiiro's model or without drawing into textures.</summary>
    public SdlDonRenderer? CreateDonRenderer(string assetRoot)
    {
        ensureOwnerThread();
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _renderer is RenderDevice || _renderer is GlRenderDevice { DrawsDon: true } && !SdlDonRenderer.IsNijiiro(assetRoot)
            ? new SdlDonRenderer(_renderer, assetRoot) : null;
    }

    /// <summary>A texture to draw whole frames into (the editor's scene thumbnails and previews).</summary>
    public RenderTextureId CreatePreview(int width, int height) =>
        (_renderer ?? throw new InvalidOperationException("The renderer is not ready.")).CreatePreview(checked((ushort)width), checked((ushort)height));

    /// <summary>Draws the frame into a preview with the next present; false when this present already draws its most.</summary>
    public bool DrawPreview(RenderTextureId preview, RenderFrame frame) => _renderer?.DrawPreview(preview, frame) ?? false;

    public void ReleasePreview(RenderTextureId preview) => _renderer?.ReleasePreview(preview);
}
