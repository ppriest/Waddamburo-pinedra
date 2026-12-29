using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Tests;

public sealed class RenderQuadRulesTests
{
    private static RenderQuad quad(float x, float y, float width, float height, float alpha = 1, float addAlpha = 0) =>
        RenderQuad.FromRectangles(new(1), new(x, y, width, height), RenderRectangle.Full, new(1, 1, 1, alpha), new(0, 0, 0, addAlpha));

    [Theory]
    [InlineData(0, 0, 1, 1, 0, 0, true)] // no alpha
    [InlineData(0, 0, 1, 1, 0.001f, 0, true)] // rounds to none
    [InlineData(0, 0, 1, 1, 0.003f, 0, false)]
    [InlineData(0, 0, 1, 1, 0, 0.5f, false)] // the add colour makes it opaque
    [InlineData(-0.5f, 0, 0.5f, 1, 1, 0, true)] // up to the left edge
    [InlineData(-0.5f, 0, 0.6f, 1, 1, 0, false)]
    [InlineData(1, 0, 0.5f, 1, 1, 0, true)]
    [InlineData(0, -2, 1, 1, 1, 0, true)]
    [InlineData(0, 1, 1, 1, 1, 0, true)]
    [InlineData(-1, -1, 3, 3, 1, 0, false)] // every corner outside, the stage inside
    public void AQuadThatChangesNoPixelIsInvisible(float x, float y, float width, float height, float alpha, float addAlpha, bool invisible) =>
        Assert.Equal(invisible, RenderQuadRules.Invisible(quad(x, y, width, height, alpha, addAlpha)));

    // Its stencil is written by the texture's alpha, whatever its colour.
    [Fact]
    public void ATransparentMaskStays() =>
        Assert.False(RenderQuadRules.Invisible(quad(0, 0, 1, 1, alpha: 0) with { MaskOperation = RenderMaskOperation.Push }));

    [Theory]
    [InlineData("menu_bg", RenderBlend.Add, true)]
    [InlineData("menu_bg", RenderBlend.Normal, false)] // its texture is a picture
    [InlineData("", RenderBlend.Add, false)] // parameters only: the default shader
    [InlineData(null, RenderBlend.Add, false)]
    public void AnAddedQuadWithAShaderIsOnlyLight(string? shader, RenderBlend blend, bool light) =>
        Assert.Equal(light, RenderQuadRules.ShaderLight(quad(0, 0, 1, 1) with
        {
            Blend = blend, Shader = shader is null ? null : new(shader, default, default),
        }));
}
