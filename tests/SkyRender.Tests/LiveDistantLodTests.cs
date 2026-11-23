using System.Diagnostics;
using System.IO;
using System.Numerics;
using FluentAssertions;
using OpenTK.Graphics.OpenGL4;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using SkyRender.World;
using Xunit;
using Xunit.Abstractions;
using Vector2i = OpenTK.Mathematics.Vector2i;

namespace SkyRender.Tests;

/// <summary>The block bookkeeping of the live LOD streamer, GL-free.</summary>
public class LodStreamPlanTests
{
    private static LodBlock B(int level, int x, int y, LodKind kind = LodKind.Terrain) => new(kind, level, x, y);

    [Fact]
    public void A_replaced_block_stays_until_every_replacement_over_it_is_resident()
    {
        var parent = B(8, 0, 0);
        var children = new[] { B(4, 0, 0), B(4, 4, 0), B(4, 0, 4), B(4, 4, 4) };
        var wanted = children.ToHashSet();
        var resident = new HashSet<LodBlock> { parent, children[0], children[1], children[2] };
        LodStreamPlan.Retirable(resident, wanted).Should().BeEmpty("one child is still loading");
        resident.Add(children[3]);
        LodStreamPlan.Retirable(resident, wanted).Should().Equal(parent);
    }

    [Fact]
    public void A_block_out_of_reach_goes_at_once_and_a_wanted_block_never_does()
    {
        var far = B(4, 40, 40);
        var kept = B(4, 0, 0);
        var resident = new HashSet<LodBlock> { far, kept };
        var wanted = new HashSet<LodBlock> { kept, B(4, 4, 0) };   // (4,0) not resident yet
        LodStreamPlan.Retirable(resident, wanted).Should().Equal(far);
    }

    [Fact]
    public void Kinds_do_not_cover_each_other()
    {
        var oldObjects = B(8, 0, 0, LodKind.Objects);
        var resident = new HashSet<LodBlock> { oldObjects, B(4, 0, 0) };
        var wanted = new HashSet<LodBlock> { B(4, 0, 0), B(4, 0, 0, LodKind.Objects) };
        LodStreamPlan.Retirable(resident, wanted).Should().BeEmpty("the terrain block does not replace object LOD");
    }
}

/// <summary>
/// <see cref="LiveDistantLod"/> end to end on generated tree LOD files: blocks stream in within the
/// per-frame budget, follow a walking eye without ever leaving a hole, and a settled
/// <see cref="LiveDistantLod.Update"/> is a cheap no-op. Then a render check: a streamed tree is
/// hidden by loading its cell. Needs a GPU (a hidden GL 3.3 context); filtered out by <c>Needs!=GL</c>.
/// </summary>
[Trait("Needs", "GL")]
[Collection(GlWindowCollection.Name)]
public class LiveDistantLodTests
{
    private const float Cell = TerrainCell.CellSize;
    private const int Size = 128;
    private const string W = "testworld";
    private readonly ITestOutputHelper _out;

    public LiveDistantLodTests(ITestOutputHelper output) => _out = output;

    // A 32x32-cell worldspace at (0, 0), levels 4..32, with one tree in the middle of every level-4 block.
    private static string WriteWorld()
    {
        string root = Path.Combine(Path.GetTempPath(), "skyrender-livelod-" + Guid.NewGuid().ToString("N"));
        void Put(string game, byte[] bytes)
        {
            string p = Path.Combine(root, game.Replace('\\', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllBytes(p, bytes);
        }
        byte[] Bytes(Action<BinaryWriter> write) { using var ms = new MemoryStream(); using (var w = new BinaryWriter(ms)) write(w); return ms.ToArray(); }

        Put(LodSettings.PathFor(W), Bytes(w => { w.Write((short)0); w.Write((short)0); w.Write(32); w.Write(4); w.Write(32); }));
        Put(LodPaths.TreeList(W), Bytes(w =>
        {
            w.Write(1);
            w.Write(0); w.Write(200f); w.Write(500f); w.Write(0f); w.Write(0f); w.Write(1f); w.Write(1f); w.Write(0);
        }));
        for (int bx = 0; bx < 32; bx += 4)
            for (int by = 0; by < 32; by += 4)
            {
                var pos = new Vector3((bx + 2.5f) * Cell, (by + 2.5f) * Cell, 0f);
                Put(new LodBlock(LodKind.Trees, 4, bx, by).MeshPath(W), Bytes(w =>
                {
                    w.Write(1); w.Write(0); w.Write(1);
                    w.Write(pos.X); w.Write(pos.Y); w.Write(pos.Z); w.Write(0f); w.Write(10f); w.Write(1u); w.Write(0); w.Write(0);
                }));
            }
        return root;
    }

    [Fact]
    public void Streams_blocks_within_budget_follows_the_eye_without_holes_and_idles_cheaply()
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { Run(); } catch (Exception e) { failure = e; } })
            { IsBackground = true, Name = "live LOD stream test" };
        thread.Start();
        thread.Join(TimeSpan.FromSeconds(90)).Should().BeTrue("the test should finish within 90 s");
        if (failure is not null) throw new Exception("The live LOD stream test failed.", failure);
    }

    private void Run()
    {
        string root = WriteWorld();
        GLFWProvider.CheckForMainThread = false;
        using var window = new NativeWindow(new NativeWindowSettings
        {
            StartVisible = false, StartFocused = false, APIVersion = new Version(3, 3),
            Profile = ContextProfile.Core, Flags = ContextFlags.Offscreen, WindowBorder = WindowBorder.Hidden,
            ClientSize = new Vector2i(Size, Size),
        });
        window.MakeCurrent();
        var renderer = new GlRenderer();
        renderer.Initialize(null);
        renderer.EnableShadows = false;
        renderer.EnableAmbientOcclusion = false;
        renderer.Fog = null;
        int white = GL.GenTexture();
        GL.BindTexture(TextureTarget.Texture2D, white);
        GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, 1, 1, 0, PixelFormat.Rgba, PixelType.UnsignedByte, new byte[] { 255, 255, 255, 255 });

        var distances = new LodDistances { TreeLoadDistance = 3 * Cell };
        var lod = new LiveDistantLod(renderer, new LiveDistantLodOptions
        {
            Worldspace = W, Kinds = LodKinds.Trees, LoadTexture = _ => null, WhiteTexture = white,
            ResolveDiskPath = game => { string p = Path.Combine(root, game.Replace('\\', Path.DirectorySeparatorChar)); return File.Exists(p) ? p : null; },
        }) { Distances = distances, MaxUploadsPerFrame = 1 };
        var settings = new LodSettings(0, 0, 32, 4, 32);

        // Frames until settled, each uploading at most one block.
        void Settle(Vector3 eye)
        {
            var sw = Stopwatch.StartNew();
            while (sw.Elapsed < TimeSpan.FromSeconds(20))
            {
                int before = renderer.Meshes.Count;
                lod.Update(eye);
                (renderer.Meshes.Count - before).Should().BeLessThanOrEqualTo(1, "the budget is one block a frame");
                if (lod.Settings is not null && lod.IsSettled) return;
                Thread.Sleep(5);
            }
            throw new TimeoutException($"not settled: {lod.PendingBlocks} pending, problem {lod.Problem}");
        }
        HashSet<LodBlock> Wanted(Vector3 eye) => LodStreamPlan.Wanted(settings, LodKinds.Trees, distances, new Vector2(eye.X, eye.Y));
        HashSet<(int, int)> Covered(IEnumerable<LodBlock> blocks)
        {
            var cells = new HashSet<(int, int)>();
            foreach (var b in blocks) for (int x = 0; x < b.Level; x++) for (int y = 0; y < b.Level; y++) cells.Add((b.X + x, b.Y + y));
            return cells;
        }

        var start = new Vector3(2 * Cell, 2 * Cell, 0f);
        Settle(start);
        lod.TakeErrors().Should().BeEmpty();
        lod.Resident.Should().BeEquivalentTo(Wanted(start), "the resident blocks are what the selector wants");
        renderer.Meshes.Count.Should().Be(Wanted(start).Count, "one tree mesh per block");

        // Settled: Update is a no-op, and a cheap one.
        var meshesBefore = renderer.Meshes.ToList();
        var idle = Stopwatch.StartNew();
        for (int i = 0; i < 10000; i++) lod.Update(start + new Vector3(i % 7, 0, 0));
        idle.Stop();
        _out.WriteLine($"10000 idle Updates: {idle.Elapsed.TotalMilliseconds:F1} ms");
        renderer.Meshes.Should().Equal(meshesBefore);
        idle.Elapsed.Should().BeLessThan(TimeSpan.FromMilliseconds(200), "an idle Update is a few comparisons");

        // Walk east a cell at a time, a few frames per step without waiting for the worker. No cell that
        // was drawn and is still wanted may go undrawn on any frame.
        int frames = 0;
        for (int step = 1; step <= 12; step++)
        {
            var eye = start + new Vector3(step * Cell, 0f, 0f);
            for (int f = 0; f < 3; f++)
            {
                var drawnBefore = Covered(lod.Resident);
                lod.Update(eye);
                frames++;
                var drawnAfter = Covered(lod.Resident);
                var stillWanted = Covered(Wanted(eye));
                drawnBefore.Where(stillWanted.Contains).Should().OnlyContain(c => drawnAfter.Contains(c),
                    $"no hole may open at step {step}, frame {f}");
                Thread.Sleep(2);
            }
        }
        var end = start + new Vector3(12 * Cell, 0f, 0f);
        Settle(end);
        lod.Resident.Should().BeEquivalentTo(Wanted(end), "blocks behind the eye are retired");
        renderer.Meshes.Count.Should().Be(Wanted(end).Count);
        _out.WriteLine($"walk: {frames} frames, resident at end {lod.ResidentBlocks}");

        // Render check: the tree of the block the eye stands in is drawn, and hidden by loading its cell.
        int fbo = GL.GenFramebuffer(), color = GL.GenRenderbuffer(), depth = GL.GenRenderbuffer();
        GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, color);
        GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, RenderbufferStorage.Rgba8, Size, Size);
        GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, depth);
        GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, RenderbufferStorage.Depth24Stencil8, Size, Size);
        GL.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
        GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, RenderbufferTarget.Renderbuffer, color);
        GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthStencilAttachment, RenderbufferTarget.Renderbuffer, depth);
        // The tree of block (12, 0) stands at cell (14.5, 2.5), 5000 units tall; look at its middle.
        var treeBase = new Vector3(14.5f * Cell, 2.5f * Cell, 0f);
        var camera = new OrbitCamera
        {
            Target = new OpenTK.Mathematics.Vector3(treeBase.X, 2500f, -treeBase.Y), Azimuth = 0f, Elevation = 5f,
            Distance = 30000f, NearPlane = 10f, FarPlane = 400000f,
        };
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
        // Tree billboards draw white (white diffuse, lit to saturation); the sky does not.
        int TreePixels(byte[] img)
        {
            int n = 0;
            for (int i = 0; i < img.Length; i += 4) if (img[i] >= 250 && img[i + 1] >= 250 && img[i + 2] >= 250) n++;
            return n;
        }
        var withTree = Frame();
        renderer.SetLodLoadedCells(new[] { (14, 2) });
        var cellLoaded = Frame();
        renderer.SetLodLoadedCells(new[] { (13, 2) });
        var neighbourLoaded = Frame();
        renderer.SetLodLoadedCells(Array.Empty<(int, int)>());
        renderer.LodVisibleKinds = LodKinds.All & ~LodKinds.Trees;
        var treesOff = Frame();
        renderer.LodVisibleKinds = LodKinds.All;
        var treesOn = Frame();
        _out.WriteLine($"tree pixels: all {TreePixels(withTree)}, tree's cell loaded {TreePixels(cellLoaded)}, " +
                       $"neighbour cell loaded {TreePixels(neighbourLoaded)}, tree LOD off {TreePixels(treesOff)}");
        TreePixels(withTree).Should().BeGreaterThan(50, "the streamed trees are drawn");
        TreePixels(cellLoaded).Should().BeLessThan(TreePixels(withTree) - 20, "loading the tree's cell hides its billboard");
        neighbourLoaded.Should().Equal(withTree, "loading a cell with no tree changes nothing");
        TreePixels(treesOff).Should().Be(0, "hiding tree LOD hides every tree");
        treesOn.Should().Equal(withTree);

        lod.Dispose();
        renderer.Meshes.Should().BeEmpty("disposing the streamer removes its meshes");
        renderer.Dispose();
        GL.DeleteTexture(white);
        GL.DeleteFramebuffer(fbo);
        GL.DeleteRenderbuffer(color);
        GL.DeleteRenderbuffer(depth);
        Directory.Delete(root, recursive: true);
    }
}
