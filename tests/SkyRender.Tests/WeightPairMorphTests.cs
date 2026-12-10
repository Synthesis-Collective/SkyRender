using System.IO;
using System.Numerics;
using FluentAssertions;
using NiflySharp;
using NiflySharp.Blocks;
using NiflySharp.Structs;
using Xunit;

namespace SkyRender.Tests;

/// <summary>
/// The armor weight morph (<see cref="WeightPairMorph"/>) against the rules measured in game with
/// the NPC2 WeightPair bench fixture (Skyrim SE 1.7.104, 2026-12-10): shapes pair by root-child
/// position, not name or block index; positions blend linearly; material comes from <c>_0</c>
/// below weight 100. The arms mirror the fixture's (A0 same names, A1 <c>:1</c>/<c>:0</c>, A2
/// unrelated names, A3 crossed names, A4 block order changed, A5 child order changed). Each NIF
/// is authored here with Nifly and read back through SkyRender's builder.
/// </summary>
public sealed class WeightPairMorphTests
{
    // Plate geometry: a unit quad, moved per plate so every shape's vertices differ.
    private static readonly Vector3[] Quad =
    {
        new(0f, 0f, 0f), new(4f, 0f, 0f), new(4f, 0f, 4f), new(0f, 0f, 4f),
    };

    private sealed record Plate(string Name, Vector3 Offset, string Colour, int Verts = 4);

    // _1 plates, root children in order H, P, Q (as in the fixture).
    private static readonly Plate H1 = new("H", new(28f, 16f, 112f), "magenta");
    private static readonly Plate P1 = new("P", new(15f, 16f, 116f), "red");
    private static readonly Plate Q1 = new("Q", new(-15f, 16f, 116f), "blue");

    // _0 plates: H unchanged, P up 20, Q outward 13; their own colours.
    private static Plate H0(string name = "H") => new(name, new(28f, 16f, 112f), "magenta0");
    private static Plate P0(string name = "P") => new(name, new(15f, 16f, 136f), "green");
    private static Plate Q0(string name = "Q") => new(name, new(-28f, 16f, 116f), "yellow");

    private static List<NifMeshBuilder.BuiltMesh> One() => Build(Author(new[] { H1, P1, Q1 }, new[] { 0, 1, 2 }));

    // ---- Rule 1: pairing by root-child position ----

    [Theory]
    [InlineData("H", "P", "Q")]       // A0: same names
    [InlineData("H:0", "P:0", "Q:0")] // A1: vanilla-style :1 / :0 suffixes (the Clothes:1 / Clothes:0 bug)
    [InlineData("X0", "X1", "X2")]    // A2: unrelated names
    public void PairsBySlotWhateverTheNames(string h, string p, string q)
    {
        var zero = Author(new[] { H0(h), P0(p), Q0(q) }, new[] { 0, 1, 2 });
        var result = Morph(zero, weight: 0);

        // At weight 0 every _1 plate lands exactly on the _0 plate in its slot.
        AssertAt(result, "P", Build(zero)[1]);
        AssertAt(result, "Q", Build(zero)[2]);
        AssertAt(result, "H", Build(zero)[0]);
    }

    [Fact]
    public void CrossedNamesStillPairBySlot()
    {
        // A3: the P geometry is named Q and the Q geometry named P; slots unchanged.
        var zero = Author(new[] { H0(), P0("Q"), Q0("P") }, new[] { 0, 1, 2 });
        var result = Morph(zero, weight: 0);

        // _1 P (slot 1) takes slot 1's geometry and material, i.e. the green P0 plate named "Q".
        AssertAt(result, "P", Build(zero)[1]);
        Shape(result, "P").TexturePaths[0].Should().Be(Tex("green"));
        AssertAt(result, "Q", Build(zero)[2]);
        Shape(result, "Q").TexturePaths[0].Should().Be(Tex("yellow"));
    }

    [Fact]
    public void BlockOrderAloneChangesNothing()
    {
        // A4: _0 blocks H, Q, P; root children H, P, Q.
        var a0 = Author(new[] { H0(), P0(), Q0() }, new[] { 0, 1, 2 });
        var a4 = Author(new[] { H0(), Q0(), P0() }, new[] { 0, 2, 1 });

        BlockOrderNames(a4).Should().Equal("H", "Q", "P");
        ChildOrderNames(a4).Should().Equal("H", "P", "Q");

        foreach (int weight in new[] { 0, 50, 99, 100 })
        {
            var expected = Morph(a0, weight);
            var actual = Morph(a4, weight);
            foreach (var name in new[] { "H", "P", "Q" })
            {
                Shape(actual, name).Positions.Should().Equal(Shape(expected, name).Positions);
                Shape(actual, name).TexturePaths.Should().Equal(Shape(expected, name).TexturePaths);
            }
        }
    }

    [Fact]
    public void ChildOrderSwapPairsCrosswise()
    {
        // A5: _0 blocks H, P, Q; root children H, Q, P.
        var a5 = Author(new[] { H0(), P0(), Q0() }, new[] { 0, 2, 1 });
        BlockOrderNames(a5).Should().Equal("H", "P", "Q");
        ChildOrderNames(a5).Should().Equal("H", "Q", "P");

        var zeroShapes = Build(a5);
        var q0 = zeroShapes.Single(m => m.ShapeName == "Q");
        var p0 = zeroShapes.Single(m => m.ShapeName == "P");

        var result = Morph(a5, weight: 0);
        // _1 child 1 (P) morphs to _0 child 1 (Q's geometry) and takes its material, and back.
        AssertAt(result, "P", q0);
        Shape(result, "P").TexturePaths[0].Should().Be(Tex("yellow"));
        AssertAt(result, "Q", p0);
        Shape(result, "Q").TexturePaths[0].Should().Be(Tex("green"));
    }

    // ---- Rule 2: linear position blend ----

    [Theory]
    [InlineData(0)]
    [InlineData(25)]
    [InlineData(50)]
    [InlineData(99)]
    [InlineData(100)]
    public void PositionsBlendLinearly(int weight)
    {
        var zero = Author(new[] { H0(), P0(), Q0() }, new[] { 0, 1, 2 });
        var m0 = Build(zero);
        var m1 = One();
        var result = Morph(zero, weight);

        float t = weight / 100f;
        for (int s = 0; s < 3; s++)
        {
            var got = Shape(result, m1[s].ShapeName).Positions;
            for (int i = 0; i < got.Length; i++)
            {
                var want = m0[s].Positions[i] + (m1[s].Positions[i] - m0[s].Positions[i]) * t;
                (got[i] - want).Length().Should().BeLessThan(1e-4f);
            }
        }
    }

    // ---- Rule 3: material from _0 below 100 ----

    [Theory]
    [InlineData(0, "green")]
    [InlineData(50, "green")]
    [InlineData(99, "green")]
    [InlineData(100, "red")]
    public void MaterialComesFromZeroBelowWeight100(int weight, string expectedColour)
    {
        var zero = Author(new[] { H0("H:0"), P0("P:0"), Q0("Q:0") }, new[] { 0, 1, 2 });
        var result = Morph(zero, weight);

        var p = Shape(result, "P");
        p.TexturePaths[0].Should().Be(Tex(expectedColour));
        // Identity stays the _1 shape's: the ARMA names _1, and AlternateTextures match its names.
        p.ShapeName.Should().Be("P");
        p.SceneChildPath.Should().Be("1");
    }

    // ---- Unmeasured cases: conservative fallback ----

    [Fact]
    public void VertexCountMismatchDrawsOneUnblended()
    {
        var zero = Author(new[] { H0(), P0() with { Verts = 3 }, Q0() }, new[] { 0, 1, 2 });
        var log = new List<string>();
        var result = Morph(zero, weight: 0, log);

        var p = Shape(result, "P");
        p.Positions.Should().Equal(One()[1].Positions);
        p.TexturePaths[0].Should().Be(Tex("red"));
        log.Should().Contain(l => l.Contains("vertex counts differ"));
        // The other slots still morph.
        AssertAt(result, "Q", Build(zero)[2]);
    }

    [Fact]
    public void ShapeMissingOnZeroSideDrawsOneUnblended()
    {
        var zero = Author(new[] { H0(), P0() }, new[] { 0, 1 });
        var log = new List<string>();
        var result = Morph(zero, weight: 0, log);

        result.Should().HaveCount(3);
        var q = Shape(result, "Q");
        q.Positions.Should().Equal(One()[2].Positions);
        q.TexturePaths[0].Should().Be(Tex("blue"));
        log.Should().Contain(l => l.Contains("no _0 shape in the same root-child slot"));
    }

    [Fact]
    public void ExtraZeroShapeIsNotDrawn()
    {
        var extra = new Plate("Extra", new(0f, 16f, 90f), "white");
        var zero = Author(new[] { H0(), P0(), Q0(), extra }, new[] { 0, 1, 2, 3 });
        var log = new List<string>();
        var result = Morph(zero, weight: 0, log);

        result.Select(m => m.ShapeName).Should().Equal("H", "P", "Q");
        log.Should().Contain(l => l.Contains("'Extra'") && l.Contains("not drawn"));
    }

    [Fact]
    public void BuilderStampsRootChildPaths()
    {
        var a5 = Author(new[] { H0(), P0(), Q0() }, new[] { 0, 2, 1 });
        var built = Build(a5);
        built.Single(m => m.ShapeName == "H").SceneChildPath.Should().Be("0");
        built.Single(m => m.ShapeName == "Q").SceneChildPath.Should().Be("1");
        built.Single(m => m.ShapeName == "P").SceneChildPath.Should().Be("2");
    }

    // ---- Helpers ----

    private static List<NifMeshBuilder.BuiltMesh> Morph(byte[] zeroNif, int weight, List<string>? log = null)
        => WeightPairMorph.Apply(Build(zeroNif), One(), weight, snapshotEndpoints: false, log == null ? null : log.Add);

    private static NifMeshBuilder.BuiltMesh Shape(List<NifMeshBuilder.BuiltMesh> meshes, string name)
        => meshes.Single(m => m.ShapeName == name);

    private static void AssertAt(List<NifMeshBuilder.BuiltMesh> result, string oneName, NifMeshBuilder.BuiltMesh zeroShape)
    {
        var got = Shape(result, oneName).Positions;
        got.Should().HaveCount(zeroShape.Positions.Length);
        for (int i = 0; i < got.Length; i++)
            (got[i] - zeroShape.Positions[i]).Length().Should().BeLessThan(1e-4f);
    }

    private static string Tex(string colour) => @"textures\test\" + colour + ".dds";

    /// <summary>A root node whose children are <paramref name="blockOrder"/>'s plates, written as
    /// blocks in that order and listed as children in <paramref name="childOrder"/> (indices into
    /// <paramref name="blockOrder"/>), so block order and child order can differ.</summary>
    private static byte[] Author(Plate[] blockOrder, int[] childOrder)
    {
        var version = NiVersion.GetSSE();
        var nif = new NifFile(version, withRootNode: true);
        var root = nif.GetRootNode();

        var shapeIds = new int[blockOrder.Length];
        for (int s = 0; s < blockOrder.Length; s++)
        {
            var plate = blockOrder[s];
            var textures = new BSShaderTextureSet
            {
                Textures = Enumerable.Range(0, 9).Select(i => new NiString4(
                    i == 0 ? "textures\\test\\" + plate.Colour + ".dds" : "", false)).ToList(),
                NumTextures = 9,
            };
            int texturesId = nif.AddBlock(textures);
            var shader = new BSLightingShaderProperty
            {
                Name = new NiStringRef(""),
                TextureSetRef = new NiBlockRef<BSShaderTextureSet>(texturesId),
            };
            int shaderId = nif.AddBlock(shader);

            var verts = Quad.Take(plate.Verts).Select(v => v + plate.Offset).ToList();
            var tris = plate.Verts == 4
                ? new List<Triangle> { new(0, 1, 2), new(0, 2, 3) }
                : new List<Triangle> { new(0, 1, 2) };
            var uvs = new List<TexCoord> { new(0f, 0f), new(1f, 0f), new(1f, 1f), new(0f, 1f) }.Take(plate.Verts).ToList();
            var shape = new BSTriShape(version, verts, tris, uvs, Enumerable.Repeat(-Vector3.UnitY, plate.Verts).ToList())
            {
                Name = new NiStringRef(plate.Name),
                ShaderPropertyRef = new NiBlockRef<BSShaderProperty>(shaderId),
            };
            shape.IsSkinned = false;
            shapeIds[s] = nif.AddBlock(shape);
        }
        foreach (int c in childOrder) root.Children.AddBlockRef(shapeIds[c]);

        using var stream = new MemoryStream();
        nif.Save(stream, new NifFileSaveOptions { SortBlocks = false });
        return stream.ToArray();
    }

    private static List<NifMeshBuilder.BuiltMesh> Build(byte[] bytes)
    {
        var nif = NifAccess.Load(bytes);
        nif.Should().NotBeNull();
        return new NifMeshBuilder(new NullLogger(), new RenderLogGate()).BuildFromNif(nif!);
    }

    private static List<string?> BlockOrderNames(byte[] bytes)
        => NifAccess.Shapes(NifAccess.Load(bytes)!.File).Select(NifAccess.Name).ToList();

    private static List<string?> ChildOrderNames(byte[] bytes)
    {
        var nif = NifAccess.Load(bytes)!.File;
        return nif.GetRootNode().Children.Indices.Select(id => NifAccess.Name(nif.GetBlock(id))).ToList();
    }

    private sealed class NullLogger : IRenderLogger
    {
        public void LogMessage(string message) { }
        public void LogError(string message) { }
        public void LogError(string message, Exception ex) { }
    }
}
