using FluentAssertions;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Mathematics;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using Xunit;
using Xunit.Abstractions;

namespace SkyRender.Tests;

/// <summary>
/// <see cref="GlRenderer.Sky"/>, rendered and read back: the dome's gradient by ray elevation through
/// the image space, cloud layers, sun, moons and stars. Each element is checked against the colour
/// worked out on the CPU, or against the frame without it. Needs a GPU (a hidden GL 3.3 context, its
/// own framebuffer); the release workflow filters it out (<c>Needs!=GL</c>).
/// </summary>
[Trait("Needs", "GL")]
[Collection(GlWindowCollection.Name)]
public class SkyTests
{
    private const int Size = 64;
    private readonly ITestOutputHelper _out;

    public SkyTests(ITestOutputHelper output) => _out = output;

    private static readonly SkyGradient Gradient = new([
        new SkyGradientKey(0f, new Vector3(0.8f, 0.3f, 0.1f)),
        new SkyGradientKey(30f, new Vector3(0.2f, 0.4f, 0.9f)),
    ]);

    /// <summary>A GL context, a renderer on its own framebuffer and helpers, for one test body.</summary>
    private sealed class Rig : IDisposable
    {
        private readonly NativeWindow _window;
        private readonly int _fbo, _color, _depth;
        private readonly List<int> _textures = new();
        public GlRenderer Renderer { get; }
        public OrbitCamera Camera { get; } = new() { Target = Vector3.Zero, Azimuth = 0f, Elevation = 0f, Distance = 10f, NearPlane = 1f, FarPlane = 10000f };

        public Rig()
        {
            GLFWProvider.CheckForMainThread = false;
            _window = new NativeWindow(new NativeWindowSettings
            {
                StartVisible = false, StartFocused = false, APIVersion = new Version(3, 3),
                Profile = ContextProfile.Core, Flags = ContextFlags.Offscreen, WindowBorder = WindowBorder.Hidden,
                ClientSize = new Vector2i(Size, Size),
            });
            _window.MakeCurrent();
            _fbo = GL.GenFramebuffer(); _color = GL.GenRenderbuffer(); _depth = GL.GenRenderbuffer();
            GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _color);
            GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, RenderbufferStorage.Rgba8, Size, Size);
            GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _depth);
            GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, RenderbufferStorage.Depth24Stencil8, Size, Size);
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo);
            GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, RenderbufferTarget.Renderbuffer, _color);
            GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthStencilAttachment, RenderbufferTarget.Renderbuffer, _depth);
            Renderer = new GlRenderer();
            Renderer.Initialize(null);
            Renderer.EnableShadows = false;
            Renderer.EnableAmbientOcclusion = false;
            Renderer.EnableBloom = false;
        }

        /// <summary>A texture of one colour (RGBA bytes), or of a w x h pattern.</summary>
        public int Texture(byte[] rgba, int w = 1, int h = 1)
        {
            int t = GL.GenTexture();
            GL.BindTexture(TextureTarget.Texture2D, t);
            GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, w, h, 0, PixelFormat.Rgba, PixelType.UnsignedByte, rgba);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
            GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
            _textures.Add(t);
            return t;
        }

        public byte[] Frame()
        {
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo);
            GL.Viewport(0, 0, Size, Size);
            Renderer.Render(Camera, Size, Size);
            GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _fbo);
            var buf = new byte[Size * Size * 4];
            GL.ReadPixels(0, 0, Size, Size, PixelFormat.Rgba, PixelType.UnsignedByte, buf);
            return buf;
        }

        /// <summary>The elevation (degrees) of the view ray through pixel row <paramref name="y"/>'s centre, camera level.</summary>
        public float RowElevation(int y)
        {
            var p = Camera.GetProjectionMatrix(1f);
            float ndc = (y + 0.5f) / Size * 2f - 1f;
            return MathHelper.RadiansToDegrees(MathF.Atan(ndc / p.M22));
        }

        public void Dispose()
        {
            Renderer.Dispose();
            foreach (var t in _textures) GL.DeleteTexture(t);
            GL.DeleteFramebuffer(_fbo); GL.DeleteRenderbuffer(_color); GL.DeleteRenderbuffer(_depth);
            _window.Dispose();
        }
    }

    private static void OnGlThread(Action<Rig> body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { using var rig = new Rig(); body(rig); }
            catch (Exception e) { failure = e; }
        }) { IsBackground = true, Name = "sky test" };
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(60)).Should().BeTrue();
        if (failure is not null) throw new Exception("The sky test failed on its GL thread.", failure);
    }

    private static byte[] Px(byte[] img, int x, int y) => img[((y * Size + x) * 4)..((y * Size + x) * 4 + 3)];
    private static string Fmt(byte[] p) => $"({p[0]},{p[1]},{p[2]})";
    private static byte[] Bytes(Vector3 c) => [(byte)MathF.Round(Math.Clamp(c.X, 0f, 1f) * 255f), (byte)MathF.Round(Math.Clamp(c.Y, 0f, 1f) * 255f), (byte)MathF.Round(Math.Clamp(c.Z, 0f, 1f) * 255f)];
    private static void Near(byte[] actual, byte[] expected, int tolerance, string because)
    {
        for (int k = 0; k < 3; k++)
            ((int)actual[k]).Should().BeInRange(expected[k] - tolerance, expected[k] + tolerance, $"{because}: got {Fmt(actual)}, expected {Fmt(expected)}");
    }

    [Fact]
    public void Without_a_sky_the_frame_is_the_clear_colour_as_before() => OnGlThread(rig =>
    {
        rig.Renderer.Sky.Should().BeNull("the default draws no sky");
        var expected = Bytes(rig.Renderer.ImageSpace?.Apply(rig.Renderer.ClearColor) ?? rig.Renderer.ClearColor);
        var img = rig.Frame();
        for (int y = 0; y < Size; y += 7)
            for (int x = 0; x < Size; x += 7)
                Near(Px(img, x, y), expected, 1, "an empty scene with no sky is the clear colour");
    });

    [Fact]
    public void The_dome_is_the_gradient_at_each_rays_elevation_through_the_image_space() => OnGlThread(rig =>
    {
        rig.Renderer.Sky = new SkySettings { Gradient = Gradient };
        var isf = rig.Renderer.ImageSpace;
        _out.WriteLine($"image space: {(isf is null ? "none" : "on")}");
        var img = rig.Frame();
        foreach (int y in new[] { 1, Size / 2, Size - 2 })
        {
            float el = rig.RowElevation(y);
            var lin = Gradient.At(el);
            var expected = Bytes(isf?.Apply(lin) ?? lin);
            _out.WriteLine($"row {y}: elevation {el:F2}, got {Fmt(Px(img, Size / 2, y))}, expected {Fmt(expected)}");
            Near(Px(img, Size / 2, y), expected, 2, $"row {y}");
        }
        // Without an image space the dome is written as is, like the clear colour.
        rig.Renderer.ImageSpace = null;
        rig.Renderer.EnableToneMapping = false;
        var raw = rig.Frame();
        Near(Px(raw, Size / 2, Size - 2), Bytes(Gradient.At(rig.RowElevation(Size - 2))), 2, "no image space");
    });

    [Fact]
    public void The_scene_draws_over_the_sky() => OnGlThread(rig =>
    {
        rig.Renderer.Sky = new SkySettings { Gradient = Gradient };
        var sky = rig.Frame();
        // A white quad facing the camera, filling the middle of the view.
        int white = rig.Texture([255, 255, 255, 255]);
        static float[] V(float x, float y) => [x, y, 0, 0, 0, 1, 0, 0, 1, 1, 1, 1, 1, 0, 0, 0, 1, 0];
        var quad = new GlMesh { DiffuseTexture = white, IsDoubleSided = true };
        quad.Upload([.. V(-1, -1), .. V(1, -1), .. V(1, 1), .. V(-1, 1)], [0, 1, 2, 0, 2, 3]);
        rig.Renderer.AddMesh(quad);
        var withQuad = rig.Frame();
        Px(withQuad, Size / 2, Size / 2).Should().NotEqual(Px(sky, Size / 2, Size / 2), "the mesh covers the sky");
        Px(withQuad, 1, 1).Should().Equal(Px(sky, 1, 1), "the sky shows around it");
        rig.Renderer.RemoveMesh(quad);
        quad.Dispose();
    });

    [Fact]
    public void Cloud_layers_blend_in_order_scroll_with_time_and_stay_above_the_horizon() => OnGlThread(rig =>
    {
        var r = rig.Renderer;
        var isf = r.ImageSpace;
        int white = rig.Texture([255, 255, 255, 255]);
        int stripes = rig.Texture([255, 255, 255, 255, 0, 0, 0, 0], w: 2, h: 1);   // opaque | clear
        var textures = new Dictionary<string, int> { ["white"] = white, ["stripes"] = stripes };
        Func<string, int?> load = p => textures.TryGetValue(p, out int t) ? t : null;
        var red = new SkyCloudLayer("white", new Vector3(1f, 0f, 0f), Alpha: 0.5f);
        var blue = new SkyCloudLayer("white", new Vector3(0f, 0f, 1f), Alpha: 1f);

        // Looking up 60 degrees: the centre ray is at elevation 60.
        rig.Camera.Elevation = -60f;
        r.Sky = new SkySettings { LoadTexture = load, Gradient = Gradient };
        var bare = rig.Frame();
        r.Sky = r.Sky with { Clouds = [red] };
        var oneLayer = rig.Frame();
        var expected = Bytes(isf?.Apply(Vector3.Lerp(Gradient.At(60f), new Vector3(1f, 0f, 0f), 0.5f))
                             ?? Vector3.Lerp(Gradient.At(60f), new Vector3(1f, 0f, 0f), 0.5f));
        _out.WriteLine($"zenith-ish: bare {Fmt(Px(bare, Size / 2, Size / 2))}, red at 0.5 {Fmt(Px(oneLayer, Size / 2, Size / 2))}, expected {Fmt(expected)}");
        Near(Px(oneLayer, Size / 2, Size / 2), expected, 3, "a half-alpha red layer over the dome");

        r.Sky = r.Sky with { Clouds = [red, blue] };
        var blueOnTop = Px(rig.Frame(), Size / 2, Size / 2);
        Near(blueOnTop, Bytes(isf?.Apply(new Vector3(0f, 0f, 1f)) ?? new Vector3(0f, 0f, 1f)), 3, "the later, opaque layer is on top");
        r.Sky = r.Sky with { Clouds = [blue, red] };
        Px(rig.Frame(), Size / 2, Size / 2).Should().NotEqual(blueOnTop, "order matters");

        // Scrolling: half a repeat flips the stripes, a whole repeat brings them back.
        r.Sky = r.Sky with { Clouds = [new SkyCloudLayer("stripes", Vector3.One, 1f, new Vector2(1f, 0f))] };
        r.SkyTime = 0f;
        var t0 = Px(rig.Frame(), Size / 2, Size / 2);
        r.SkyTime = 0.5f;
        var tHalf = Px(rig.Frame(), Size / 2, Size / 2);
        r.SkyTime = 1f;
        var tOne = Px(rig.Frame(), Size / 2, Size / 2);
        _out.WriteLine($"scroll: t=0 {Fmt(t0)}, t=0.5 {Fmt(tHalf)}, t=1 {Fmt(tOne)}");
        tHalf.Should().NotEqual(t0, "half a repeat moves the other stripe under the ray");
        tOne.Should().Equal(t0, "a whole repeat comes back");

        // Below the horizon the clouds draw nothing.
        rig.Camera.Elevation = 0f;
        r.SkyTime = 0f;
        r.Sky = new SkySettings { LoadTexture = load, Gradient = Gradient };
        var levelBare = rig.Frame();
        r.Sky = r.Sky with { Clouds = [blue] };
        var levelClouds = rig.Frame();
        Px(levelClouds, Size / 2, 2).Should().Equal(Px(levelBare, Size / 2, 2), "no cloud below the horizon");
        Px(levelClouds, Size / 2, Size - 2).Should().NotEqual(Px(levelBare, Size / 2, Size - 2), "but above it");
    });

    [Fact]
    public void The_sun_stands_at_the_key_light_with_its_glare_and_behind_the_clouds() => OnGlThread(rig =>
    {
        var r = rig.Renderer;
        var isf = r.ImageSpace;
        Vector3 Finish(Vector3 c) => isf?.Apply(c) ?? c;
        int white = rig.Texture([255, 255, 255, 255]);
        Func<string, int?> load = p => p == "white" ? white : null;
        // Looking 30 degrees up toward -Z; the key light stands there (azimuth 180, elevation 30).
        rig.Camera.Elevation = -30f;
        r.SetKeyLight(180f, 30f, 1f, Vector3.One);
        var sunColor = new Vector3(1f, 0.9f, 0.2f);
        r.Sky = new SkySettings { LoadTexture = load, Gradient = Gradient };
        var bare = rig.Frame();
        r.Sky = r.Sky with { Sun = new SkySun("white", null, sunColor) { DiscSizeDegrees = 8f } };
        var disc = rig.Frame();
        int c = Size / 2;
        // A pixel well off the 8-degree disc (the view is about 24 degrees tall).
        int off = c + Size / 4;
        _out.WriteLine($"centre {Fmt(Px(bare, c, c))} -> {Fmt(Px(disc, c, c))}; off the disc {Fmt(Px(disc, c, off))}");
        Near(Px(disc, c, c), Bytes(Finish(sunColor)), 3, "the disc at the key light's direction");
        Px(disc, c, off).Should().Equal(Px(bare, c, off), "the disc is 8 degrees wide");

        // The glare is added over the dome, wider than the disc.
        var glare = new Vector3(0.2f, 0.2f, 0.2f);
        r.Sky = r.Sky with { Sun = new SkySun(null, "white", glare) { GlareSizeDegrees = 60f } };
        float el = 30f + rig.RowElevation(off);   // centre column: the pitch and the row angle add
        Near(Px(rig.Frame(), c, off), Bytes(Finish(Gradient.At(el) + glare)), 3, "the glare adds its colour");

        // An explicit direction overrides the key light: pointing away, nothing shows.
        r.Sky = r.Sky with { Sun = new SkySun("white", null, sunColor) { Direction = new Vector3(0f, 1f, 1f) } };
        rig.Frame().Should().Equal(bare, "a sun behind the camera is not drawn");

        // Clouds cover the sun.
        r.Sky = r.Sky with
        {
            Sun = new SkySun("white", null, sunColor),
            Clouds = [new SkyCloudLayer("white", new Vector3(0f, 0f, 1f))],
        };
        Near(Px(rig.Frame(), c, c), Bytes(Finish(new Vector3(0f, 0f, 1f))), 3, "an opaque cloud layer hides the sun");
    });

    [Fact]
    public void Moons_stand_at_their_direction_over_the_sun_and_under_the_clouds() => OnGlThread(rig =>
    {
        var r = rig.Renderer;
        var isf = r.ImageSpace;
        Vector3 Finish(Vector3 c) => isf?.Apply(c) ?? c;
        int white = rig.Texture([255, 255, 255, 255]);
        int half = rig.Texture([255, 255, 255, 128]);
        var textures = new Dictionary<string, int> { ["white"] = white, ["half"] = half };
        Func<string, int?> load = p => textures.TryGetValue(p, out int t) ? t : null;
        rig.Camera.Elevation = -30f;   // looking 30 degrees up toward -Z: azimuth 180, elevation 30
        int c = Size / 2, off = c + Size / 4;
        r.Sky = new SkySettings { LoadTexture = load, Gradient = Gradient };
        var bare = rig.Frame();

        var masser = new SkyMoon("white", 180f, 30f, 8f) { Color = new Vector3(0.9f, 0.5f, 0.4f) };
        r.Sky = r.Sky with { Moons = [masser] };
        var moon = rig.Frame();
        _out.WriteLine($"moon centre {Fmt(Px(moon, c, c))}, off {Fmt(Px(moon, c, off))}");
        Near(Px(moon, c, c), Bytes(Finish(masser.Color)), 3, "the moon at its azimuth and elevation");
        Px(moon, c, off).Should().Equal(Px(bare, c, off), "the moon is 8 degrees wide");

        // Over the sun, by its alpha: a half-alpha moon shows the sun through it.
        var sunColor = new Vector3(1f, 1f, 0f);
        r.Sky = r.Sky with { Sun = new SkySun("white", null, sunColor) { Direction = new Vector3(0f, 0.5f, -0.8660254f) },
                             Moons = [new SkyMoon("half", 180f, 30f, 8f)] };
        Near(Px(rig.Frame(), c, c), Bytes(Finish(Vector3.Lerp(sunColor, Vector3.One, 128f / 255f))), 3, "a moon over the sun");

        // Clouds cover it; a moon behind the camera is not drawn.
        r.Sky = r.Sky with { Sun = null, Moons = [masser], Clouds = [new SkyCloudLayer("white", new Vector3(0f, 0f, 1f))] };
        Near(Px(rig.Frame(), c, c), Bytes(Finish(new Vector3(0f, 0f, 1f))), 3, "clouds over the moon");
        r.Sky = r.Sky with { Clouds = [], Moons = [masser with { AzimuthDegrees = 0f }] };
        rig.Frame().Should().Equal(bare);
    });

    [Fact]
    public void Stars_show_by_their_visibility_behind_the_sun() => OnGlThread(rig =>
    {
        var r = rig.Renderer;
        var isf = r.ImageSpace;
        Vector3 Finish(Vector3 c) => isf?.Apply(c) ?? c;
        int grey = rig.Texture([64, 64, 64, 255]);
        int white = rig.Texture([255, 255, 255, 255]);
        var textures = new Dictionary<string, int> { ["stars"] = grey, ["white"] = white };
        Func<string, int?> load = p => textures.TryGetValue(p, out int t) ? t : null;
        var night = new SkyGradient([new SkyGradientKey(0f, new Vector3(0.02f, 0.02f, 0.05f))]);
        rig.Camera.Elevation = -60f;
        int c = Size / 2;
        r.Sky = new SkySettings { LoadTexture = load, Gradient = night, Stars = new SkyStars("stars", 0f) };
        var day = rig.Frame();
        r.Sky = new SkySettings { LoadTexture = load, Gradient = night };
        day.Should().Equal(rig.Frame(), "visibility 0 draws no stars");

        float g = 64f / 255f;
        foreach (float v in new[] { 0.5f, 1f })
        {
            r.Sky = new SkySettings { LoadTexture = load, Gradient = night, Stars = new SkyStars("stars", v) };
            var lit = Px(rig.Frame(), c, c);
            _out.WriteLine($"stars at {v}: {Fmt(lit)}");
            Near(lit, Bytes(Finish(night.At(60f) + new Vector3(g * v))), 3, $"stars added at visibility {v}");
        }

        // The sun's disc covers them.
        r.SetKeyLight(180f, 60f, 1f, Vector3.One);
        r.Sky = r.Sky with { Sun = new SkySun("white", null, new Vector3(1f, 0.5f, 0f)) };
        Near(Px(rig.Frame(), c, c), Bytes(Finish(new Vector3(1f, 0.5f, 0f))), 3, "the sun is over the stars");
    });

    [Fact]
    public void Clouds_fade_smoothly_to_nothing_at_the_horizon() => OnGlThread(rig =>
    {
        var r = rig.Renderer;
        r.ImageSpace = null;
        r.EnableToneMapping = false;
        int white = rig.Texture([255, 255, 255, 255]);
        var flat = new SkyGradient([new SkyGradientKey(0f, new Vector3(0f, 0f, 0f))]);
        // An opaque white layer over a black sky: each pixel's red is the layer's coverage there.
        r.Sky = new SkySettings
        {
            LoadTexture = p => white, Gradient = flat, CloudHorizonFadeDegrees = 15f,
            Clouds = [new SkyCloudLayer("white", Vector3.One)],
        };
        rig.Camera.Elevation = -10f;   // rows span about 0..20 degrees above the horizon
        var img = rig.Frame();
        float previous = -1f;
        int c = Size / 2;
        for (int y = 0; y < Size; y++)
        {
            float el = 10f + rig.RowElevation(y);
            float coverage = Px(img, c, y)[0] / 255f;
            if (el <= 0f) { coverage.Should().Be(0f, "nothing at or below the horizon"); continue; }
            float t = Math.Clamp(MathF.Sin(MathHelper.DegreesToRadians(el)) / MathF.Sin(MathHelper.DegreesToRadians(15f)), 0f, 1f);
            float expected = t * t * (3f - 2f * t);
            coverage.Should().BeApproximately(expected, 0.02f, $"smoothstep coverage at {el:F1} degrees");
            coverage.Should().BeGreaterThanOrEqualTo(previous - 0.005f, "coverage only grows with elevation");
            if (previous >= 0f) (coverage - previous).Should().BeLessThan(0.08f, "no hard edge between neighbouring rows");
            previous = coverage;
        }
        _out.WriteLine($"coverage at the top row: {previous:F3}");
    });

    [Fact]
    public void A_layer_on_its_card_covers_only_the_card_faded_by_its_vertex_alpha() => OnGlThread(rig =>
    {
        var r = rig.Renderer;
        r.ImageSpace = null;
        r.EnableToneMapping = false;
        int white = rig.Texture([255, 255, 255, 255]);
        var flat = new SkyGradient([new SkyGradientKey(0f, new Vector3(0f, 0f, 0f))]);
        // Camera level, looking toward -Z. Card 0: a quad straight ahead, 100 out and +/-20 wide, its
        // left edge at alpha 0 and its right at 1. Card 1: the same quad behind the camera.
        static SkyCloudCard Quad(string name, float z) => new(name,
        [
            new(new Vector3(-20f, -20f, z), new Vector2(0f, 0f), 0f),
            new(new Vector3(20f, -20f, z), new Vector2(1f, 0f), 1f),
            new(new Vector3(20f, 20f, z), new Vector2(1f, 1f), 1f),
            new(new Vector3(-20f, 20f, z), new Vector2(0f, 1f), 0f),
        ], [0, 1, 2, 0, 2, 3]);
        var cards = new SkyCloudCards([Quad("ahead", -100f), Quad("behind", 100f)]);
        var layer = new SkyCloudLayer("white", Vector3.One) { Card = 0 };
        r.Sky = new SkySettings { LoadTexture = p => white, Gradient = flat, CloudCards = cards, Clouds = [layer] };
        var img = rig.Frame();
        int c = Size / 2;
        float Cov(int x, int y) => Px(img, x, y)[0] / 255f;
        _out.WriteLine($"row {c}: " + string.Join(" ", Enumerable.Range(0, Size).Where(x => x % 4 == 0).Select(x => $"{Cov(x, c):F2}")));
        Cov(1, 1).Should().Be(0f, "outside the card the sky is bare");
        Cov(Size - 2, Size - 2).Should().Be(0f, "outside the card the sky is bare");
        Cov(c, c).Should().BeApproximately(0.5f, 0.06f, "half-way across, the vertex alpha is a half");
        // Across the card the coverage rises from its alpha-0 edge to its alpha-1 edge.
        var inside = Enumerable.Range(0, Size).Select(x => Cov(x, c)).Where(v => v > 0f).ToList();
        inside.Should().HaveCountGreaterThan(8, "the card spans part of the row");
        inside.Should().BeInAscendingOrder("coverage follows the vertex alpha");
        inside.Last().Should().BeGreaterThan(0.85f);

        // The card behind the camera draws nothing.
        r.Sky = r.Sky with { Clouds = [layer with { Card = 1 }] };
        var behind = rig.Frame();
        Enumerable.Range(0, Size).Should().OnlyContain(x => Px(behind, x, c)[0] == 0, "nothing of a card behind the viewer");

        // A card the set does not hold: the layer is laid over the whole sky, as without cards.
        r.Sky = r.Sky with { Clouds = [layer with { Card = 7 }] };
        var whole = rig.Frame();
        Px(whole, 1, Size - 2)[0].Should().BeGreaterThan(200, "the whole-sky layer covers the sky above the horizon");
    });
}
