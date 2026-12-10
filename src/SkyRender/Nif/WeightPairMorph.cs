using System.Numerics;

namespace SkyRender;

/// <summary>
/// The game's armor weight morph: an armor addon with its weight slider on names a <c>_1.nif</c>
/// and the engine blends it with the <c>_0.nif</c> beside it by NPC weight (0..100).
///
/// <para>Rules measured in game (Skyrim SE 1.7.104, synthetic NIF pairs at weights
/// 0/25/50/75/99/100; NPC2 WeightPair bench fixture, 2026-12-10):</para>
/// <list type="number">
///   <item>Shapes pair by position among the root node's children
///   (<see cref="NifMeshBuilder.BuiltMesh.SceneChildPath"/>), not by shape name and not by
///   block index. Renamed (<c>Clothes:1</c> / <c>Clothes:0</c>), unrelated and crossed names
///   render like identical names; a block-order-only change changes nothing; swapping child
///   order pairs crosswise.</item>
///   <item>Positions blend linearly: <c>pos = _0 + (_1 - _0) * weight / 100</c>.</item>
///   <item>Material (shader, alpha, textures) comes from the <c>_0</c> shape at every weight
///   below 100, 99 included, and from <c>_1</c> only at 100.</item>
///   <item>Weight slider off: <c>_1</c> as is with its own material, at any weight. Callers
///   honour this by not calling <see cref="Apply"/>.</item>
/// </list>
///
/// <para>Not measured, so handled conservatively and logged: a pair whose vertex counts differ,
/// and a shape present on one side only. Such a <c>_1</c> shape is drawn unblended with its
/// own material; an extra <c>_0</c> shape is not drawn.</para>
/// </summary>
public static class WeightPairMorph
{
    /// <summary>
    /// Blends <paramref name="meshes1"/> (the <c>_1.nif</c> build) toward
    /// <paramref name="meshes0"/> (the <c>_0.nif</c> build) at <paramref name="weight"/>
    /// (0..100) and returns the meshes to draw, in <paramref name="meshes1"/>'s order. Vertex
    /// arrays of <paramref name="meshes1"/> are blended in place; below weight 100 a paired
    /// shape comes back as a new <see cref="NifMeshBuilder.BuiltMesh"/> carrying the blended
    /// geometry and the <c>_0</c> material.
    /// </summary>
    /// <param name="snapshotEndpoints">When true, each blended shape also gets its unblended
    /// <c>_0</c> / <c>_1</c> bind poses in <see cref="NifMeshBuilder.BuiltMesh.Weight0BindPosePositions"/>
    /// / <see cref="NifMeshBuilder.BuiltMesh.Weight1BindPosePositions"/>, so a later weight
    /// change can redo the blend without reloading.</param>
    /// <param name="log">Receives one line per shape decision; null for none.</param>
    public static List<NifMeshBuilder.BuiltMesh> Apply(
        IReadOnlyList<NifMeshBuilder.BuiltMesh> meshes0,
        IReadOnlyList<NifMeshBuilder.BuiltMesh> meshes1,
        int weight,
        bool snapshotEndpoints,
        Action<string>? log)
    {
        weight = Math.Clamp(weight, 0, 100);
        float t = weight / 100f;
        bool materialFromZero = weight < 100;

        var byPath0 = new Dictionary<string, NifMeshBuilder.BuiltMesh>(StringComparer.Ordinal);
        foreach (var m0 in meshes0)
        {
            if (m0.SceneChildPath != null) byPath0.TryAdd(m0.SceneChildPath, m0);
        }
        var used0 = new HashSet<NifMeshBuilder.BuiltMesh>(ReferenceEqualityComparer.Instance);

        var result = new List<NifMeshBuilder.BuiltMesh>(meshes1.Count);
        foreach (var m1 in meshes1)
        {
            string label = "'" + m1.ShapeName + "' (root child " + (m1.SceneChildPath ?? "?") + ")";
            if (m1.SceneChildPath == null || !byPath0.TryGetValue(m1.SceneChildPath, out var m0))
            {
                log?.Invoke(label + " has no _0 shape in the same root-child slot: drawing _1 unblended, _1 material (unmeasured case)");
                result.Add(m1);
                continue;
            }
            used0.Add(m0);

            int n = m1.Positions.Length;
            if (m0.Positions.Length != n)
            {
                log?.Invoke(label + " pairs with _0 '" + m0.ShapeName + "' but vertex counts differ (_0=" + m0.Positions.Length
                    + ", _1=" + n + "): drawing _1 unblended, _1 material (unmeasured case)");
                result.Add(m1);
                continue;
            }

            bool bindPosePaired = m0.BindPosePositions != null && m1.BindPosePositions != null
                && m0.BindPosePositions.Length == n && m1.BindPosePositions.Length == n;
            if (snapshotEndpoints && bindPosePaired)
            {
                m1.Weight0BindPosePositions = (Vector3[])m0.BindPosePositions!.Clone();
                m1.Weight1BindPosePositions = (Vector3[])m1.BindPosePositions!.Clone();
            }

            for (int i = 0; i < n; i++)
                m1.Positions[i] = Vector3.Lerp(m0.Positions[i], m1.Positions[i], t);
            BlendAndRenormalize(m0.Normals, m1.Normals, t, n);
            BlendAndRenormalize(m0.Tangents, m1.Tangents, t, n);
            BlendAndRenormalize(m0.Bitangents, m1.Bitangents, t, n);
            if (bindPosePaired)
            {
                for (int i = 0; i < n; i++)
                    m1.BindPosePositions![i] = Vector3.Lerp(m0.BindPosePositions![i], m1.BindPosePositions[i], t);
            }
            if (m0.BindPoseNormals != null && m1.BindPoseNormals != null
                && m0.BindPoseNormals.Length == n && m1.BindPoseNormals.Length == n)
            {
                BlendAndRenormalize(m0.BindPoseNormals, m1.BindPoseNormals, t, n);
            }

            log?.Invoke(label + " paired with _0 '" + m0.ShapeName + "', blended " + n + " verts at weight " + weight
                + ", material from " + (materialFromZero ? "_0" : "_1"));
            result.Add(materialFromZero ? NifMeshBuilder.WithMaterialFrom(m1, m0) : m1);
        }

        if (log != null)
        {
            foreach (var m0 in meshes0)
            {
                if (!used0.Contains(m0))
                    log("_0 shape '" + m0.ShapeName + "' (root child " + (m0.SceneChildPath ?? "?")
                        + ") has no _1 shape in the same slot: not drawn (unmeasured case)");
            }
        }
        return result;
    }

    private static void BlendAndRenormalize(Vector3[] src0, Vector3[] src1, float t, int n)
    {
        if (src0.Length < n || src1.Length < n) return;
        for (int i = 0; i < n; i++)
        {
            var v = Vector3.Lerp(src0[i], src1[i], t);
            float len = v.Length();
            src1[i] = len > 1e-6f ? v / len : src1[i];
        }
    }
}
