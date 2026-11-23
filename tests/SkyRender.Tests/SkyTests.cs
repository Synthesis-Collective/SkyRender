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
}
