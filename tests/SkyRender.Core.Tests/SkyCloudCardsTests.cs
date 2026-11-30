using System.Numerics;
using FluentAssertions;
using NiflySharp;
using NiflySharp.Blocks;
using NiflySharp.Structs;
using Xunit;

namespace SkyRender.Tests;

/// <summary>
/// <see cref="SkyCloudCards"/>: the shapes of a cloud NIF read as cards in file order, positions taken
/// to the file root and into SkyRender's Y-up axes, texture coordinates kept and vertex alpha used as
/// coverage. GL-free, no game data.
/// </summary>
public sealed class SkyCloudCardsTests
{
    [Fact]
    public void Shapes_become_cards_in_file_order_in_Y_up_axes()
    {
        var cards = SkyCloudCards.FromNif(Author());
        cards.Should().NotBeNull();
        cards!.Cards.Select(c => c.Name).Should().Equal(["01_Up", "02_East"], "card i carries WTHR layer i, so file order is kept");

        var up = cards.Cards[0];
        up.Indices.Should().Equal([0, 1, 2, 0, 2, 3]);
        // NIF (x, y, z) at root scale 2 -> (2x, 2z, -2y): a quad 10 units up lies 20 units up in Y.
        up.Vertices.Select(v => v.Position).Should().Equal([
            new OpenTK.Mathematics.Vector3(-2f, 20f, 2f), new OpenTK.Mathematics.Vector3(2f, 20f, 2f),
            new OpenTK.Mathematics.Vector3(2f, 20f, -2f), new OpenTK.Mathematics.Vector3(-2f, 20f, -2f)]);
        up.Vertices.Select(v => v.Uv).Should().Equal([
            new OpenTK.Mathematics.Vector2(0f, 0f), new OpenTK.Mathematics.Vector2(3f, 0f),
            new OpenTK.Mathematics.Vector2(3f, 3f), new OpenTK.Mathematics.Vector2(0f, 3f)], "tiling coordinates are kept as written");
        up.Vertices.Should().OnlyContain(v => v.Alpha == 1f, "a shape without vertex colours covers fully");

        // The east card stands toward NIF +X, which stays +X.
        cards.Cards[1].Vertices.Should().OnlyContain(v => v.Position.X > 0f);
    }

    [Fact]
    public void Vertex_alpha_is_the_coverage_and_its_rgb_is_ignored()
    {
        var card = SkyCloudCards.Card("c", NifAccess.Xform.Identity,
            [new(0f, 0f, 1f), new(1f, 0f, 1f), new(0f, 1f, 1f)],
            [new(0f, 0f), new(1f, 0f), new(0f, 1f)],
            [new(1f, 0f, 0f, 0f), new(1f, 0f, 0f, 0.5f), new(1f, 0f, 0f, 1f)],
            [(0, 1, 2), (0, 1, 7)]);
        card.Vertices.Select(v => v.Alpha).Should().Equal([0f, 0.5f, 1f]);
        card.Indices.Should().Equal([0, 1, 2], "a triangle indexing past the vertices is dropped");
        card.Vertices[2].Position.Should().Be(new OpenTK.Mathematics.Vector3(0f, 1f, -1f), "NIF +Y (north) is SkyRender -Z");
    }

    [Fact]
    public void Bytes_that_are_not_a_nif_give_no_cards()
        => SkyCloudCards.FromNif([1, 2, 3, 4]).Should().BeNull();

    // Two quads under a root scaled by 2: "01_Up" overhead at z = 10, "02_East" toward +X.
    private static byte[] Author()
    {
        var version = NiVersion.GetSSE();
        var nif = new NifFile(version, withRootNode: true);
        var root = nif.GetRootNode();
        root.Scale = 2f;
        AddQuad(nif, root, version, "01_Up",
            [new(-1f, -1f, 10f), new(1f, -1f, 10f), new(1f, 1f, 10f), new(-1f, 1f, 10f)]);
        AddQuad(nif, root, version, "02_East",
            [new(10f, -1f, 0f), new(10f, 1f, 0f), new(10f, 1f, 2f), new(10f, -1f, 2f)]);
        using var stream = new MemoryStream();
        nif.Save(stream);
        return stream.ToArray();
    }

    private static void AddQuad(NifFile nif, NiNode root, NiVersion version, string name, List<Vector3> corners)
    {
        var shape = new BSTriShape(version, corners,
            new List<Triangle> { new(0, 1, 2), new(0, 2, 3) },
            new List<TexCoord> { new(0f, 0f), new(3f, 0f), new(3f, 3f), new(0f, 3f) },
            Enumerable.Repeat(Vector3.UnitZ, 4).ToList())
        {
            Name = new NiStringRef(name),
        };
        shape.IsSkinned = false;
        root.Children.AddBlockRef(nif.AddBlock(shape));
    }
}
