using FluentAssertions;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using Xunit;
using Xunit.Abstractions;

namespace SkyRender.Tests;

/// <summary>
/// <see cref="GlRenderer.DrawOverlayCutoutTint"/> tints only what a cut-out card shows. The card is
/// one quad whose diffuse texture is opaque on its left half and fully transparent on its right
/// half, alpha-tested, alpha-blended or both. The scene is rendered once plain and once with the tint overlay; the pixels
/// are read back and compared: the opaque half must change towards the tint colour, while the
/// transparent half and the background around the card must come out byte-identical.
///
/// <para>Needs a GPU (a hidden GL 3.3 context; it renders into its own framebuffer, so no window on
/// screen). The release workflow filters it out (<c>Needs!=GL</c>); run it on a workstation.</para>
/// </summary>
[Trait("Needs", "GL")]
[Collection(GlWindowCollection.Name)]
public class CutoutTintTests
{
    private const int Size = 128;
    private static readonly Vector3 Cyan = new(0f, 1f, 1f);
    private readonly ITestOutputHelper _out;

    public CutoutTintTests(ITestOutputHelper output) => _out = output;

    [Theory]
    [InlineData(true, false)]   // alpha-tested card (grass, most foliage)
    [InlineData(false, true)]   // alpha-blended card (some moss, decals)
    [InlineData(true, true)]
    public void Tinting_a_cut_out_card_leaves_its_transparent_part_untinted(bool alphaTest, bool alphaBlend)
    {
        Exception? failure = null;
        (byte[] plain, byte[] tinted, bool drawn) result = default;
        var thread = new Thread(() =>
        {
            try { result = Run(alphaTest, alphaBlend, mesh => new TintOverlay(mesh)); }
            catch (Exception e) { failure = e; }
        }) { IsBackground = true, Name = "cutout tint test" };
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(30)).Should().BeTrue("the render should finish within 30 s");
        if (failure is not null) throw new Exception("The cut-out tint render failed.", failure);

        var (plain, tinted, drawn) = (result.plain!, result.tinted!, result.drawn);
        drawn.Should().BeTrue("the tint should draw an initialised, rendering, non-grass mesh");

        // Camera at +Z looking down -Z: screen left is -X, the card's opaque (u < 0.5) half.
        int y = Size / 2, dx = Size / 16;
        var opaquePlain = Px(plain, Size / 2 - dx, y);
        var opaqueTint = Px(tinted, Size / 2 - dx, y);
        var clearPlain = Px(plain, Size / 2 + dx, y);
        var clearTint = Px(tinted, Size / 2 + dx, y);
        var outsidePlain = Px(plain, 4, 4);
        var outsideTint = Px(tinted, 4, 4);
        _out.WriteLine($"opaque half: {Fmt(opaquePlain)} -> {Fmt(opaqueTint)}");
        _out.WriteLine($"clear half:  {Fmt(clearPlain)} -> {Fmt(clearTint)}");
        _out.WriteLine($"outside:     {Fmt(outsidePlain)} -> {Fmt(outsideTint)}");

        // The card's opaque half is red; the main pass must show it (sanity check of the scene).
        opaquePlain[0].Should().BeGreaterThan(opaquePlain[1], "the card's opaque half is a red texel");
        // Tinted cyan at 0.6: green and blue rise a lot there.
        (opaqueTint[1] - opaquePlain[1]).Should().BeGreaterThan(60, "the opaque half should be tinted");
        (opaqueTint[2] - opaquePlain[2]).Should().BeGreaterThan(60, "the opaque half should be tinted");
        // The cut-out half and the background are untouched.
        clearTint.Should().Equal(clearPlain, "the card's transparent half must stay untinted");
        outsideTint.Should().Equal(outsidePlain, "nothing outside the card may be tinted");

        // Whole-image check: every changed pixel lies on the card's opaque (left) half.
        int changedLeft = 0, changedRight = 0;
        for (int py = 0; py < Size; py++)
        for (int px = 0; px < Size; px++)
        {
            int i = (py * Size + px) * 4;
            if (plain[i] == tinted[i] && plain[i + 1] == tinted[i + 1] && plain[i + 2] == tinted[i + 2]) continue;
            if (px < Size / 2) changedLeft++; else changedRight++;
        }
        _out.WriteLine($"changed pixels: left {changedLeft}, right {changedRight}");
        changedLeft.Should().BeGreaterThan(300, "the opaque half covers a large block of the image");
        // Allow the one column at the texel boundary that nearest sampling can put either side.
        changedRight.Should().BeLessThanOrEqualTo(Size, "no pixel of the transparent half may be tinted");
    }

    /// <summary>
    /// The depth-test-off translucent fill shows through what is in front of it. A fill quad sits
    /// behind the card's centre: with the depth test on it shows only through the card's cut-out
    /// half; with it off it also blends over the card's opaque half. Either way it is translucent
    /// (the colour behind still contributes) and nothing outside the quad changes.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_translucent_fill_behind_a_card_shows_through_it_only_with_the_depth_test_off(bool depthTested)
    {
        Exception? failure = null;
        (byte[] plain, byte[] tinted, bool drawn) result = default;
        var thread = new Thread(() =>
        {
            try { result = Run(alphaTest: true, alphaBlend: false, _ => new FillOverlay(depthTested)); }
            catch (Exception e) { failure = e; }
        }) { IsBackground = true, Name = "translucent fill test" };
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(30)).Should().BeTrue("the render should finish within 30 s");
        if (failure is not null) throw new Exception("The translucent fill render failed.", failure);
        var (plain, tinted) = (result.plain!, result.tinted!);

        int y = Size / 2, dx = Size / 16;
        var opaquePlain = Px(plain, Size / 2 - dx, y);
        var opaqueFill = Px(tinted, Size / 2 - dx, y);
        var clearPlain = Px(plain, Size / 2 + dx, y);
        var clearFill = Px(tinted, Size / 2 + dx, y);
        var outsidePlain = Px(plain, 4, 4);
        var outsideFill = Px(tinted, 4, 4);
        _out.WriteLine($"depthTested={depthTested}");
        _out.WriteLine($"card in front:  {Fmt(opaquePlain)} -> {Fmt(opaqueFill)}");
        _out.WriteLine($"through cutout: {Fmt(clearPlain)} -> {Fmt(clearFill)}");
        _out.WriteLine($"outside:        {Fmt(outsidePlain)} -> {Fmt(outsideFill)}");

        // Through the cut-out the fill is visible either way, and translucent: sky red stays well
        // above what an opaque cyan fill (red 0) would leave.
        clearFill.Should().NotEqual(clearPlain, "the fill is behind nothing opaque there");
        ((int)clearFill[0]).Should().BeInRange(40, clearPlain[0] - 20, "a 50% fill keeps about half the colour behind it");
        outsideFill.Should().Equal(outsidePlain, "nothing outside the fill quad may change");

        if (depthTested)
            opaqueFill.Should().Equal(opaquePlain, "a depth-tested fill stays hidden behind the card");
        else
        {
            (opaqueFill[1] - opaquePlain[1]).Should().BeGreaterThan(60, "with the depth test off the fill shows through the card");
            ((int)opaqueFill[0]).Should().BeInRange(40, opaquePlain[0] - 20, "and blends over it at 50%");
        }
    }

    private static byte[] Px(byte[] rgba, int x, int y) => rgba[((y * Size + x) * 4)..((y * Size + x) * 4 + 3)];
    private static string Fmt(byte[] p) => $"({p[0]},{p[1]},{p[2]})";

    private static (byte[] plain, byte[] tinted, bool drawn) Run(bool alphaTest, bool alphaBlend,
        Func<GlMesh, TestOverlay> makeOverlay)
    {
        GLFWProvider.CheckForMainThread = false;
        using var window = new NativeWindow(new NativeWindowSettings
        {
            StartVisible = false, StartFocused = false, APIVersion = new Version(3, 3),
            Profile = ContextProfile.Core, Flags = ContextFlags.Offscreen, WindowBorder = WindowBorder.Hidden,
            ClientSize = new Vector2i(Size, Size),
        });
        window.MakeCurrent();

        int fbo = GL.GenFramebuffer(), color = GL.GenRenderbuffer(), depth = GL.GenRenderbuffer();
        GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, color);
        GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, RenderbufferStorage.Rgba8, Size, Size);
        GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, depth);
        GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, RenderbufferStorage.Depth24Stencil8, Size, Size);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
        GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, RenderbufferTarget.Renderbuffer, color);
        GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthStencilAttachment, RenderbufferTarget.Renderbuffer, depth);
        GL.CheckFramebufferStatus(FramebufferTarget.Framebuffer).Should().Be(FramebufferErrorCode.FramebufferComplete);

        var renderer = new GlRenderer();
        renderer.Initialize(null);
        renderer.EnableShadows = false;
        renderer.EnableAmbientOcclusion = false;

        // 2x1 texture: left texel opaque red, right texel fully transparent.
        int tex = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, tex);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, 2, 1, 0, PixelFormat.Rgba,
            PixelType.UnsignedByte, new byte[] { 220, 30, 30, 255, 30, 220, 30, 0 });
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);

        // Quad x,y in [-1,1] at z=0 facing +Z. Layout: pos3 normal3 uv2 color4 tangent3 bitangent3.
        static float[] V(float x, float y, float u, float v) =>
            [x, y, 0, 0, 0, 1, u, v, 1, 1, 1, 1, 1, 0, 0, 0, 1, 0];
        var card = new GlMesh
        {
            DiffuseTexture = tex, UseAlphaTest = alphaTest, HasAlphaBlend = alphaBlend, AlphaThreshold = 0.5f,
            IsDoubleSided = true,
        };
        card.Upload([.. V(-1, -1, 0, 1), .. V(1, -1, 1, 1), .. V(1, 1, 1, 0), .. V(-1, 1, 0, 0)], [0, 1, 2, 0, 2, 3]);
        renderer.AddMesh(card);

        var camera = new OrbitCamera { Target = Vector3.Zero, Azimuth = 0f, Elevation = 0f, Distance = 10f };

        byte[] Frame()
        {
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
            GL.Viewport(0, 0, Size, Size);
            renderer.Render(camera, Size, Size);
            GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, fbo);
            var buf = new byte[Size * Size * 4];
            GL.ReadPixels(0, 0, Size, Size, PixelFormat.Rgba, PixelType.UnsignedByte, buf);
            return buf;
        }

        var plain = Frame();
        var overlay = makeOverlay(card);
        renderer.Overlays.Add(overlay);
        var tinted = Frame();

        renderer.Dispose();
        GL.DeleteTexture(tex);
        GL.DeleteFramebuffer(fbo);
        GL.DeleteRenderbuffer(color);
        GL.DeleteRenderbuffer(depth);
        return (plain, tinted, overlay.Drawn);
    }

    private abstract class TestOverlay : IRenderOverlay
    {
        public bool Drawn { get; protected set; }
        public abstract void Draw(GlRenderer renderer, in OverlayContext context);
    }

    private sealed class TintOverlay(GlMesh mesh) : TestOverlay
    {
        public override void Draw(GlRenderer renderer, in OverlayContext context)
        {
            if (!renderer.BeginOverlaySurfacePass(context, out var state)) return;
            Drawn = renderer.DrawOverlayCutoutTint(mesh, Cyan, 0.6f, context);
            renderer.EndOverlaySurfacePass(state);
        }
    }

    /// <summary>A translucent fill quad x,y in [-0.5,0.5] at z=-1, behind the card, facing the camera.</summary>
    private sealed class FillOverlay(bool depthTested) : TestOverlay
    {
        public override void Draw(GlRenderer renderer, in OverlayContext context)
        {
            if (!renderer.BeginOverlaySurfacePass(context, out var state)) return;
            static float[] P(float x, float y) => [x, y, -1f, 0, 0, 1];
            var tris = new List<float>([.. P(-0.5f, -0.5f), .. P(0.5f, -0.5f), .. P(0.5f, 0.5f),
                                        .. P(-0.5f, -0.5f), .. P(0.5f, 0.5f), .. P(-0.5f, 0.5f)]);
            renderer.DrawOverlayTranslucentTint(tris, Cyan, 0.5f, [], depthTested);
            renderer.EndOverlaySurfacePass(state);
            Drawn = true;
        }
    }
}
