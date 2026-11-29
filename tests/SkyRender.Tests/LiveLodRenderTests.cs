using System.Numerics;
using FluentAssertions;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using SkyRender.World;
using Xunit;
using Xunit.Abstractions;
using Vector2i = OpenTK.Mathematics.Vector2i;
using Vector4 = OpenTK.Mathematics.Vector4;

namespace SkyRender.Tests;

/// <summary>
/// Distant LOD on a live scene, rendered: one terrain LOD block built without a baked cut, uploaded
/// once, then drawn while the renderer's loaded cells change between frames. Pixels are read back
/// and compared. Needs a GPU (a hidden GL 3.3 context, its own framebuffer); the release workflow
/// filters it out (<c>Needs!=GL</c>).
/// </summary>
[Trait("Needs", "GL")]
[Collection(GlWindowCollection.Name)]
public class LiveLodRenderTests
{
    private const int Size = 128;
    private const float Cell = TerrainCell.CellSize;
    private readonly ITestOutputHelper _out;

    public LiveLodRenderTests(ITestOutputHelper output) => _out = output;

    // A flat terrain LOD block of 4x4 cells at the origin, one vertex every half cell, at height 0.
    private static LodShape FlatTerrain()
    {
        const int side = 9;
        var pos = new List<Vector3>();
        var uv = new List<Vector2>();
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                pos.Add(new Vector3(x * Cell / 2, y * Cell / 2, 0f));
                uv.Add(new Vector2(x / 8f, 1f - y / 8f));
            }
        var idx = new List<int>();
        for (int y = 0; y < side - 1; y++)
            for (int x = 0; x < side - 1; x++)
            {
                int a = y * side + x;
                idx.AddRange(new[] { a, a + 1, a + side + 1, a, a + side + 1, a + side });
            }
        return new LodShape { Name = "land", Positions = pos.ToArray(), Uvs = uv.ToArray(), Indices = idx.ToArray(), Scale = 4f };
    }

    [Fact]
    public void Loaded_cells_and_kind_visibility_hide_lod_at_draw_time_without_a_rebuild()
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { Run(); } catch (Exception e) { failure = e; } })
            { IsBackground = true, Name = "live LOD render test" };
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(60)).Should().BeTrue("the renders should finish within 60 s");
        if (failure is not null) throw new Exception("The live LOD render test failed.", failure);
    }

    private void Run()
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

        var renderer = new GlRenderer();
        renderer.Initialize(null);
        renderer.EnableShadows = false;
        renderer.EnableAmbientOcclusion = false;
        renderer.Fog = null;   // a clear contrast between the LOD and the sky

        int white = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, white);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, 1, 1, 0, PixelFormat.Rgba, PixelType.UnsignedByte, new byte[] { 255, 255, 255, 255 });

        var data = new DistantLodData();
        data.Parts.Add(LodMeshBuilder.BuildTerrain(new LodBlock(LodKind.Terrain, 4, 0, 0), FlatTerrain(), null)!);
        var lod = GlWorldFactory.CreateDistantLod(data, _ => null, white);
        lod.AddTo(renderer);
        var mesh = lod.Meshes.Single();
        int vao = mesh.Vao, indexCount = mesh.IndexCount;
        mesh.LodCut.Should().Be(LodCutMode.Terrain);

        // Looking down on the block's middle (Y-up world: Skyrim (x, y) -> (x, -y)).
        var camera = new OrbitCamera
        {
            Target = new OpenTK.Mathematics.Vector3(2 * Cell, 0f, -2 * Cell), Azimuth = 0f, Elevation = 80f,
            Distance = 40000f, NearPlane = 10f, FarPlane = 400000f,
        };
        var view = camera.GetViewMatrix();
        var proj = camera.GetProjectionMatrix(1f);

        // The screen pixel of a cell's centre.
        (int X, int Y) Centre(int cx, int cy)
        {
            var clip = new Vector4((cx + 0.5f) * Cell, 0f, -(cy + 0.5f) * Cell, 1f) * view * proj;
            return ((int)((clip.X / clip.W * 0.5f + 0.5f) * Size), (int)((clip.Y / clip.W * 0.5f + 0.5f) * Size));
        }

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
        byte[] Px(byte[] img, (int X, int Y) p) => img[((p.Y * Size + p.X) * 4)..((p.Y * Size + p.X) * 4 + 3)];
        string Fmt(byte[] p) => $"({p[0]},{p[1]},{p[2]})";

        var sky = Px(Frame(), (2, Size - 3));   // a corner well off the block
        var full = Frame();
        var a = Centre(1, 1);
        var b = Centre(2, 2);
        _out.WriteLine($"cell (1,1) at {a}, cell (2,2) at {b}, sky {Fmt(sky)}");
        Px(full, a).Should().NotEqual(sky, "with no cells loaded the LOD terrain covers cell (1,1)");
        Px(full, b).Should().NotEqual(sky);

        // Load cell (1,1): its LOD is gone; cell (2,2) is unchanged.
        renderer.SetLodLoadedCells(new[] { (1, 1) });
        var cut = Frame();
        _out.WriteLine($"(1,1): {Fmt(Px(full, a))} -> {Fmt(Px(cut, a))}; (2,2): {Fmt(Px(full, b))} -> {Fmt(Px(cut, b))}");
        Px(cut, a).Should().Equal(sky, "a loaded cell's terrain LOD is hidden");
        Px(cut, b).Should().Equal(Px(full, b), "an unloaded cell's terrain LOD is untouched");

        // Move the loaded area: (1,1) comes back, (2,2) goes.
        renderer.SetLodLoadedCells(new[] { (2, 2) });
        var moved = Frame();
        Px(moved, a).Should().Equal(Px(full, a), "an unloaded cell's LOD returns exactly");
        Px(moved, b).Should().Equal(sky);

        // Unload everything: the frame is the original one, byte for byte.
        renderer.SetLodLoadedCells(Array.Empty<(int, int)>());
        Frame().Should().Equal(full, "clearing the loaded cells restores the whole LOD");

        // Per-kind visibility: hiding terrain LOD hides all of it, showing it again restores the frame.
        renderer.LodVisibleKinds = LodKinds.All & ~LodKinds.Terrain;
        var hidden = Frame();
        Px(hidden, a).Should().Equal(sky, "terrain LOD is switched off");
        Px(hidden, b).Should().Equal(sky);
        renderer.LodVisibleKinds = LodKinds.Objects | LodKinds.Trees | LodKinds.Water | LodKinds.Terrain;
        Frame().Should().Equal(full, "switching terrain LOD back on restores the frame");
        mesh.IsRendering.Should().BeTrue("the host's own visibility flag is not touched");

        // Nothing was rebuilt or re-uploaded: the same mesh, VAO and index count throughout.
        renderer.Meshes.Should().ContainSingle().Which.Should().BeSameAs(mesh);
        mesh.Vao.Should().Be(vao);
        mesh.IndexCount.Should().Be(indexCount);

        renderer.Dispose();
        lod.Dispose();
        GL.DeleteTexture(white);
        GL.DeleteFramebuffer(fbo);
        GL.DeleteRenderbuffer(color);
        GL.DeleteRenderbuffer(depth);
    }
}
