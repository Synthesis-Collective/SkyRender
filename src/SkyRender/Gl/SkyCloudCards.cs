using OpenTK.Mathematics;

namespace SkyRender;

/// <summary>
/// The cards the game draws its weather's cloud layers on: the shapes of <c>meshes\sky\clouds.nif</c>
/// (<see cref="GamePath"/>), in the file's shape order. WTHR cloud layer <c>i</c> is drawn on card
/// <c>i</c> (<see cref="SkyCloudLayer.Card"/>): <c>SkyrimClear_A</c>'s Upper04 layers 0..2 land on
/// <c>01_CDUpper_04</c> and its <c>_E</c> / <c>_W</c> cards, its Fill layer 28 on the horizon band
/// <c>15_CDFog</c>. Most cards cover only part of the sky, tile their texture, and fade to nothing at
/// their edges through vertex alpha, which is what keeps a clear weather's layers thin.
///
/// <para>GL-free. Load once (<see cref="FromNif"/> on the file's bytes, e.g.
/// <see cref="NifFileLoader.TryReadBytes"/>) and hand it to <see cref="SkySettings.CloudCards"/>.</para>
/// </summary>
public sealed class SkyCloudCards
{
    /// <summary>The vanilla cloud mesh's game path.</summary>
    public const string GamePath = @"meshes\sky\clouds.nif";

    /// <summary>The cards, in the file's shape order (card <c>i</c> carries WTHR layer <c>i</c>).</summary>
    public IReadOnlyList<SkyCloudCard> Cards { get; }

    public SkyCloudCards(IReadOnlyList<SkyCloudCard> cards) => Cards = cards;

    /// <summary>Reads the cards from a cloud NIF's bytes; null when the file does not load or holds no shape.</summary>
    public static SkyCloudCards? FromNif(byte[] bytes)
    {
        using var loaded = NifAccess.Load(bytes);
        if (loaded is null) return null;
        var nif = loaded.File;
        var cards = new List<SkyCloudCard>();
        foreach (var shape in NifAccess.Shapes(nif))
        {
            string name = NifAccess.Name(shape) ?? "";
            if (!NifAccess.Vertices(nif, shape, out var verts) || !NifAccess.Triangles(shape, out var tris))
            {
                cards.Add(new SkyCloudCard(name, [], []));
                continue;
            }
            cards.Add(Card(name, NifAccess.TransformToGlobal(nif, shape), verts, NifAccess.Uvs(nif, shape),
                NifAccess.Colors(nif, shape), tris.Select(t => ((int)t.V1, (int)t.V2, (int)t.V3))));
        }
        return cards.Count == 0 ? null : new SkyCloudCards(cards);
    }

    /// <summary>One shape as a card: positions to the file root, then NIF Z-up to SkyRender's Y-up;
    /// vertex alpha as coverage; triangles that index past the vertices dropped.</summary>
    internal static SkyCloudCard Card(string name, NifAccess.Xform xform, System.Numerics.Vector3[] verts,
        System.Numerics.Vector2[]? uvs, System.Numerics.Vector4[]? colors, IEnumerable<(int A, int B, int C)> triangles)
    {
        var vertices = new SkyCloudVertex[verts.Length];
        for (int i = 0; i < verts.Length; i++)
        {
            var p = xform.Apply(verts[i]);
            vertices[i] = new SkyCloudVertex(
                // The swap world meshes take: (x, y, z) -> (x, z, -y).
                new Vector3(p.X, p.Z, -p.Y),
                uvs is not null && i < uvs.Length ? new Vector2(uvs[i].X, uvs[i].Y) : Vector2.Zero,
                // The cards' vertex RGB is not a colour (vanilla holds pure red); only alpha is used.
                colors is not null && i < colors.Length ? colors[i].W : 1f);
        }
        var indices = new List<int>();
        foreach (var (a, b, c) in triangles)
        {
            if (a >= verts.Length || b >= verts.Length || c >= verts.Length) continue;
            indices.Add(a); indices.Add(b); indices.Add(c);
        }
        return new SkyCloudCard(name, vertices, indices);
    }
}

/// <summary>One cloud card: its triangles (<see cref="Indices"/>, three per triangle) over
/// <see cref="Vertices"/>.</summary>
public sealed record SkyCloudCard(string Name, IReadOnlyList<SkyCloudVertex> Vertices, IReadOnlyList<int> Indices);

/// <summary>A cloud card vertex: its position around the viewer (SkyRender's Y-up axes; only its
/// direction matters, the sky being at infinity), texture coordinate and coverage (vertex alpha).</summary>
public readonly record struct SkyCloudVertex(Vector3 Position, Vector2 Uv, float Alpha);
