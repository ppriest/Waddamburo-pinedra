namespace Waddamburo.Platform.Sdl.Rendering;

/// <summary>The OpenGL 1.x calls the fixed-function compositor makes, from the context's loader.</summary>
internal sealed unsafe class Gl
{
    public const uint ColorBufferBit = 0x4000, StencilBufferBit = 0x0400, DepthBufferBit = 0x0100;
    public const uint Texture2D = 0x0DE1, Blend = 0x0BE2, AlphaTest = 0x0BC0, StencilTest = 0x0B90, ScissorTest = 0x0C11,
        DepthTest = 0x0B71, CullFace = 0x0B44, Lighting = 0x0B50;
    public const uint Triangles = 0x0004;
    public const uint UnsignedByte = 0x1401, UnsignedShort = 0x1403, UnsignedInt = 0x1405, Float = 0x1406;
    public const uint VertexArray = 0x8074, ColorArray = 0x8076, TextureCoordArray = 0x8078;
    public const uint Modelview = 0x1700, Projection = 0x1701;
    public const uint Rgba = 0x1908;
    public const uint TextureMagFilter = 0x2800, TextureMinFilter = 0x2801, TextureWrapS = 0x2802, TextureWrapT = 0x2803;
    public const int Nearest = 0x2600, Linear = 0x2601, Repeat = 0x2901, ClampToEdge = 0x812F, MirroredRepeat = 0x8370;
    public const uint TextureEnv = 0x2300, TextureEnvMode = 0x2200, TextureEnvColor = 0x2201;
    public const int Modulate = 0x2100, Replace = 0x1E01, Add = 0x0104, AddSigned = 0x8574, Subtract = 0x84E7, Combine = 0x8570;
    public const uint CombineRgb = 0x8571, CombineAlpha = 0x8572, Source0Rgb = 0x8580, Source1Rgb = 0x8581,
        Source0Alpha = 0x8588, Source1Alpha = 0x8589, Operand0Rgb = 0x8590, Operand1Rgb = 0x8591,
        Operand0Alpha = 0x8598, Operand1Alpha = 0x8599;
    public const int Constant = 0x8576, Previous = 0x8578;
    public const uint Texture0 = 0x84C0, Texture1 = 0x84C1;
    public const uint Zero = 0, One = 1, SrcColor = 0x0300, OneMinusSrcColor = 0x0301, SrcAlpha = 0x0302,
        OneMinusSrcAlpha = 0x0303, DstColor = 0x0306;
    public const uint Equal = 0x0202, Lequal = 0x0203, Greater = 0x0204, Gequal = 0x0206;
    public const uint Keep = 0x1E00, Incr = 0x1E02, Decr = 0x1E03;
    public const uint PackAlignment = 0x0D05, UnpackAlignment = 0x0CF5;
    public const uint Vendor = 0x1F00, Renderer = 0x1F01, Version = 0x1F02;
    public const uint StencilBits = 0x0D57;
    public const uint Framebuffer = 0x8D40, Renderbuffer = 0x8D41, ColorAttachment0 = 0x8CE0, DepthAttachment = 0x8D00,
        FramebufferComplete = 0x8CD5, DepthComponent24 = 0x81A6;

    public readonly delegate* unmanaged<uint, void> Clear;
    public readonly delegate* unmanaged<float, float, float, float, void> ClearColor;
    public readonly delegate* unmanaged<int, void> ClearStencil;
    public readonly delegate* unmanaged<int, int, int, int, void> Viewport;
    public readonly delegate* unmanaged<int, int, int, int, void> Scissor;
    public readonly delegate* unmanaged<uint, void> Enable;
    public readonly delegate* unmanaged<uint, void> Disable;
    public readonly delegate* unmanaged<uint, uint, void> BlendFunc;
    public readonly delegate* unmanaged<uint, float, void> AlphaFunc;
    public readonly delegate* unmanaged<byte, byte, byte, byte, void> ColorMask;
    public readonly delegate* unmanaged<uint, int, uint, void> StencilFunc;
    public readonly delegate* unmanaged<uint, uint, uint, void> StencilOp;
    public readonly delegate* unmanaged<uint, void> MatrixMode;
    public readonly delegate* unmanaged<void> LoadIdentity;
    public readonly delegate* unmanaged<double, double, double, double, double, double, void> Ortho;
    public readonly delegate* unmanaged<int, uint*, void> GenTextures;
    public readonly delegate* unmanaged<int, uint*, void> DeleteTextures;
    public readonly delegate* unmanaged<uint, uint, void> BindTexture;
    public readonly delegate* unmanaged<uint, uint, int, void> TexParameteri;
    public readonly delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void> TexImage2D;
    public readonly delegate* unmanaged<uint, uint, int, void> TexEnvi;
    public readonly delegate* unmanaged<uint, uint, float*, void> TexEnvfv;
    public readonly delegate* unmanaged<uint, void> ActiveTexture;
    public readonly delegate* unmanaged<uint, void> EnableClientState;
    public readonly delegate* unmanaged<int, uint, int, void*, void> VertexPointer;
    public readonly delegate* unmanaged<int, uint, int, void*, void> TexCoordPointer;
    public readonly delegate* unmanaged<int, uint, int, void*, void> ColorPointer;
    public readonly delegate* unmanaged<uint, int, uint, void*, void> DrawElements;
    public readonly delegate* unmanaged<int, int, int, int, uint, uint, void*, void> ReadPixels;
    public readonly delegate* unmanaged<uint, int, void> PixelStorei;
    public readonly delegate* unmanaged<uint, byte*> GetString;
    public readonly delegate* unmanaged<uint, int*, void> GetIntegerv;
    public readonly delegate* unmanaged<double, void> ClearDepth;
    public readonly delegate* unmanaged<uint, void> DepthFunc;
    public readonly delegate* unmanaged<byte, void> DepthMask;
    public readonly delegate* unmanaged<float, float, float, float, void> Color4f;
    public readonly delegate* unmanaged<uint, void> DisableClientState;
    // Drawing into textures (Don-chan): GL_EXT_framebuffer_object's and GL_EXT_blend_func_separate's; null without them.
    public readonly delegate* unmanaged<uint, uint, uint, uint, void> BlendFuncSeparate;
    public readonly delegate* unmanaged<int, uint*, void> GenFramebuffers;
    public readonly delegate* unmanaged<int, uint*, void> DeleteFramebuffers;
    public readonly delegate* unmanaged<uint, uint, void> BindFramebuffer;
    public readonly delegate* unmanaged<uint, uint, uint, uint, int, void> FramebufferTexture2D;
    public readonly delegate* unmanaged<uint, uint> CheckFramebufferStatus;
    public readonly delegate* unmanaged<int, uint*, void> GenRenderbuffers;
    public readonly delegate* unmanaged<int, uint*, void> DeleteRenderbuffers;
    public readonly delegate* unmanaged<uint, uint, void> BindRenderbuffer;
    public readonly delegate* unmanaged<uint, uint, int, int, void> RenderbufferStorage;
    public readonly delegate* unmanaged<uint, uint, uint, uint, void> FramebufferRenderbuffer;

    /// <summary>Whether it can draw into textures.</summary>
    public bool HasFramebuffers => GenFramebuffers != null && RenderbufferStorage != null;

    public Gl(Func<string, nint> load)
    {
        void* get(string name) => (void*)(load(name) is var address and not 0
            ? address : throw new InvalidOperationException($"OpenGL has no {name}."));
        void* extension(string name) => (void*)(load(name) is var address and not 0 ? address : load(name + "EXT"));
        Clear = (delegate* unmanaged<uint, void>)get("glClear");
        ClearColor = (delegate* unmanaged<float, float, float, float, void>)get("glClearColor");
        ClearStencil = (delegate* unmanaged<int, void>)get("glClearStencil");
        Viewport = (delegate* unmanaged<int, int, int, int, void>)get("glViewport");
        Scissor = (delegate* unmanaged<int, int, int, int, void>)get("glScissor");
        Enable = (delegate* unmanaged<uint, void>)get("glEnable");
        Disable = (delegate* unmanaged<uint, void>)get("glDisable");
        BlendFunc = (delegate* unmanaged<uint, uint, void>)get("glBlendFunc");
        AlphaFunc = (delegate* unmanaged<uint, float, void>)get("glAlphaFunc");
        ColorMask = (delegate* unmanaged<byte, byte, byte, byte, void>)get("glColorMask");
        StencilFunc = (delegate* unmanaged<uint, int, uint, void>)get("glStencilFunc");
        StencilOp = (delegate* unmanaged<uint, uint, uint, void>)get("glStencilOp");
        MatrixMode = (delegate* unmanaged<uint, void>)get("glMatrixMode");
        LoadIdentity = (delegate* unmanaged<void>)get("glLoadIdentity");
        Ortho = (delegate* unmanaged<double, double, double, double, double, double, void>)get("glOrtho");
        GenTextures = (delegate* unmanaged<int, uint*, void>)get("glGenTextures");
        DeleteTextures = (delegate* unmanaged<int, uint*, void>)get("glDeleteTextures");
        BindTexture = (delegate* unmanaged<uint, uint, void>)get("glBindTexture");
        TexParameteri = (delegate* unmanaged<uint, uint, int, void>)get("glTexParameteri");
        TexImage2D = (delegate* unmanaged<uint, int, int, int, int, int, uint, uint, void*, void>)get("glTexImage2D");
        TexEnvi = (delegate* unmanaged<uint, uint, int, void>)get("glTexEnvi");
        TexEnvfv = (delegate* unmanaged<uint, uint, float*, void>)get("glTexEnvfv");
        ActiveTexture = (delegate* unmanaged<uint, void>)get("glActiveTexture");
        EnableClientState = (delegate* unmanaged<uint, void>)get("glEnableClientState");
        VertexPointer = (delegate* unmanaged<int, uint, int, void*, void>)get("glVertexPointer");
        TexCoordPointer = (delegate* unmanaged<int, uint, int, void*, void>)get("glTexCoordPointer");
        ColorPointer = (delegate* unmanaged<int, uint, int, void*, void>)get("glColorPointer");
        DrawElements = (delegate* unmanaged<uint, int, uint, void*, void>)get("glDrawElements");
        ReadPixels = (delegate* unmanaged<int, int, int, int, uint, uint, void*, void>)get("glReadPixels");
        PixelStorei = (delegate* unmanaged<uint, int, void>)get("glPixelStorei");
        GetString = (delegate* unmanaged<uint, byte*>)get("glGetString");
        GetIntegerv = (delegate* unmanaged<uint, int*, void>)get("glGetIntegerv");
        ClearDepth = (delegate* unmanaged<double, void>)get("glClearDepth");
        DepthFunc = (delegate* unmanaged<uint, void>)get("glDepthFunc");
        DepthMask = (delegate* unmanaged<byte, void>)get("glDepthMask");
        Color4f = (delegate* unmanaged<float, float, float, float, void>)get("glColor4f");
        DisableClientState = (delegate* unmanaged<uint, void>)get("glDisableClientState");
        BlendFuncSeparate = (delegate* unmanaged<uint, uint, uint, uint, void>)extension("glBlendFuncSeparate");
        GenFramebuffers = (delegate* unmanaged<int, uint*, void>)extension("glGenFramebuffers");
        DeleteFramebuffers = (delegate* unmanaged<int, uint*, void>)extension("glDeleteFramebuffers");
        BindFramebuffer = (delegate* unmanaged<uint, uint, void>)extension("glBindFramebuffer");
        FramebufferTexture2D = (delegate* unmanaged<uint, uint, uint, uint, int, void>)extension("glFramebufferTexture2D");
        CheckFramebufferStatus = (delegate* unmanaged<uint, uint>)extension("glCheckFramebufferStatus");
        GenRenderbuffers = (delegate* unmanaged<int, uint*, void>)extension("glGenRenderbuffers");
        DeleteRenderbuffers = (delegate* unmanaged<int, uint*, void>)extension("glDeleteRenderbuffers");
        BindRenderbuffer = (delegate* unmanaged<uint, uint, void>)extension("glBindRenderbuffer");
        RenderbufferStorage = (delegate* unmanaged<uint, uint, int, int, void>)extension("glRenderbufferStorage");
        FramebufferRenderbuffer = (delegate* unmanaged<uint, uint, uint, uint, void>)extension("glFramebufferRenderbuffer");
    }

    public string String(uint name) => System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)GetString(name)) ?? "";
}
