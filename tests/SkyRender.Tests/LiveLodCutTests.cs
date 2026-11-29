using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FluentAssertions;
using SkyRender.World;
using Xunit;

namespace SkyRender.Tests;

/// <summary>
/// Distant LOD built for the draw-time cut (<see cref="LodMeshPart.LiveCut"/>), GL-free. The renderer
/// hides such a part under its loaded cells in the vertex shader: a triangle whose owner cell is
/// loaded is dropped, and a terrain vertex strictly inside the loaded area is lowered. These tests run
/// that rule on the CPU (<see cref="LiveCut"/>, a copy of the shader's) over an uncut part and check it
/// leaves what the baked cut leaves.
/// </summary>
public class LiveLodCutTests
{
    private const float Cell = TerrainCell.CellSize;

    // A flat terrain LOD block of 4x4 cells, one vertex every half cell, at height 100.
    private static LodShape FlatTerrain(float scale = 4f)
    {
        const int side = 9;
        var pos = new List<Vector3>();
        var uv = new List<Vector2>();
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                pos.Add(new Vector3(x * Cell / 2, y * Cell / 2, 100f));
                uv.Add(new Vector2(x / 8f, 1f - y / 8f));
            }
        var idx = new List<int>();
        for (int y = 0; y < side - 1; y++)
            for (int x = 0; x < side - 1; x++)
            {
                int a = y * side + x;
                idx.AddRange(new[] { a, a + 1, a + side + 1, a, a + side + 1, a + side });
            }
        return new LodShape { Name = "land", Positions = pos.ToArray(), Uvs = uv.ToArray(), Indices = idx.ToArray(), Scale = scale };
    }

    // One triangle per cell of a level-4 block at (bx, by), in segment order k = 4 * cellX + cellY.
    private static LodShape SegmentedObjects(int bx, int by)
    {
        var pos = new List<Vector3>();
        var idx = new List<int>();
        var segs = new List<(int, int)>();
        for (int k = 0; k < 16; k++)
        {
            float x = (bx + k / 4 + 0.5f) * Cell, y = (by + k % 4 + 0.5f) * Cell;
            int b = pos.Count;
            pos.Add(new Vector3(x, y, 0f)); pos.Add(new Vector3(x + 10, y, 0f)); pos.Add(new Vector3(x, y + 10, 0f));
            idx.AddRange(new[] { b, b + 1, b + 2 });
            segs.Add((k, 1));
        }
        return new LodShape { Name = "obj", Positions = pos.ToArray(), Uvs = new Vector2[pos.Count], Indices = idx.ToArray(), Scale = 4f, Segments = segs };
    }

    private static List<Vector3> Skyrim(WorldMeshData d) => d.Positions.Select(p => new Vector3(p.X, -p.Z, p.Y)).ToList();

    /// <summary>The shader's cut, on the CPU: the kept triangles (Skyrim positions, sunk).</summary>
    private static List<(Vector3 A, Vector3 B, Vector3 C)> LiveCut(LodMeshPart part, LoadedCells loaded, bool terrain)
    {
        var sk = Skyrim(part.Data);
        var owners = part.CellOwners!;
        var kept = new List<(Vector3, Vector3, Vector3)>();
        Vector3 Place(int v)
        {
            var p = sk[v];
            return terrain && loaded.IsInterior(p.X, p.Y) ? p - new Vector3(0, 0, part.TerrainSinkDepth) : p;
        }
        var idx = part.Data.Indices;
        for (int t = 0; t < idx.Length; t += 3)
        {
            int v = idx[t];
            if (loaded.Contains((int)owners[v * 2], (int)owners[v * 2 + 1])) continue;
            kept.Add((Place(idx[t]), Place(idx[t + 1]), Place(idx[t + 2])));
        }
        return kept;
    }

    private static List<(Vector3 A, Vector3 B, Vector3 C)> Triangles(LodMeshPart part)
    {
        var sk = Skyrim(part.Data);
        var idx = part.Data.Indices;
        var r = new List<(Vector3, Vector3, Vector3)>();
        for (int t = 0; t < idx.Length; t += 3) r.Add((sk[idx[t]], sk[idx[t + 1]], sk[idx[t + 2]]));
        return r;
    }

    // Order-independent comparison key for a triangle list.
    private static List<string> Key(IEnumerable<(Vector3 A, Vector3 B, Vector3 C)> tris)
        => tris.Select(t => string.Join(";", new[] { t.A, t.B, t.C }.Select(v => $"{v.X:F2},{v.Y:F2},{v.Z:F2}").OrderBy(s => s)))
               .OrderBy(s => s).ToList();

    [Fact]
    public void A_part_built_without_loaded_cells_is_uncut_and_carries_owner_cells()
    {
        var part = LodMeshBuilder.BuildTerrain(new LodBlock(LodKind.Terrain, 4, 0, 0), FlatTerrain(), null)!;
        part.LiveCut.Should().BeTrue();
        part.Cut.Should().Be(0);
        part.Sunk.Should().Be(0);
        part.TerrainSinkDepth.Should().Be(230f * 4f);
        part.CellOwners!.Length.Should().Be(part.Data.Positions.Length * 2);
        // Every vertex of a triangle has its triangle's owner (shared vertices are split).
        var o = part.CellOwners;
        var idx = part.Data.Indices;
        for (int t = 0; t < idx.Length; t += 3)
            for (int k = 1; k < 3; k++)
            {
                o[idx[t + k] * 2].Should().Be(o[idx[t] * 2]);
                o[idx[t + k] * 2 + 1].Should().Be(o[idx[t] * 2 + 1]);
            }

        // A part cut when built is not cut again at draw time.
        LodMeshBuilder.BuildTerrain(new LodBlock(LodKind.Terrain, 4, 0, 0), FlatTerrain(), new LoadedCells(new[] { (1, 1) }))!
            .LiveCut.Should().BeFalse();
    }

    [Theory]
    [InlineData(new[] { 1, 1, 2, 1 })]           // a 2x1 hole inside the block
    [InlineData(new[] { 0, 0 })]                 // a corner cell
    [InlineData(new[] { -1, -1, 0, -1, -1, 0, 0, 0, 1, 0, 0, 1, 1, 1 })]   // overlapping the block's edge
    public void Terrain_the_draw_time_cut_leaves_what_the_baked_cut_leaves(int[] xy)
    {
        var cells = Enumerable.Range(0, xy.Length / 2).Select(i => (xy[i * 2], xy[i * 2 + 1])).ToList();
        var loaded = new LoadedCells(cells);
        var block = new LodBlock(LodKind.Terrain, 4, 0, 0);
        var baked = LodMeshBuilder.BuildTerrain(block, FlatTerrain(), loaded)!;
        var live = LodMeshBuilder.BuildTerrain(block, FlatTerrain(), null)!;
        Key(LiveCut(live, loaded, terrain: true)).Should().Equal(Key(Triangles(baked)));
    }

    [Fact]
    public void Objects_and_water_own_their_segment_cell_and_cut_as_the_baked_path_does()
    {
        var block = new LodBlock(LodKind.Objects, 4, 8, -12);
        var loaded = new LoadedCells(new[] { (8, -12), (9, -10) });
        var live = LodMeshBuilder.BuildObjects(block, SegmentedObjects(8, -12), null)!;
        var baked = LodMeshBuilder.BuildObjects(block, SegmentedObjects(8, -12), loaded)!;
        Key(LiveCut(live, loaded, terrain: false)).Should().Equal(Key(Triangles(baked)));

        // Segment k's triangle is owned by block cell (k / 4, k % 4), even where its centre is elsewhere.
        var shape = SegmentedObjects(8, -12);
        var moved = new LodShape { Name = "obj", Positions = shape.Positions.Select(p => p + new Vector3(Cell, 0, 0)).ToArray(),
            Uvs = shape.Uvs, Indices = shape.Indices, Scale = 4f, Segments = shape.Segments };
        var part = LodMeshBuilder.BuildObjects(block, moved, null)!;
        var owners = Enumerable.Range(0, part.Data.Positions.Length).Select(v => ((int)part.CellOwners![v * 2], (int)part.CellOwners[v * 2 + 1])).ToHashSet();
        owners.Should().BeEquivalentTo(Enumerable.Range(0, 16).Select(k => (8 + k / 4, -12 + k % 4)));
    }

    [Fact]
    public void Objects_without_segments_own_the_cell_of_their_centre()
    {
        var shape = SegmentedObjects(0, 0);
        var unsegmented = new LodShape { Name = "obj", Positions = shape.Positions, Uvs = shape.Uvs, Indices = shape.Indices, Scale = 8f };
        var block = new LodBlock(LodKind.Objects, 8, 0, 0);
        var loaded = new LoadedCells(new[] { (0, 0), (3, 3) });
        var live = LodMeshBuilder.BuildObjects(block, unsegmented, null)!;
        var baked = LodMeshBuilder.BuildObjects(block, unsegmented, loaded)!;
        Key(LiveCut(live, loaded, terrain: false)).Should().Equal(Key(Triangles(baked)));
    }

    [Fact]
    public void Trees_own_the_cell_they_stand_in()
    {
        var types = new Dictionary<int, TreeLodType> { [0] = new TreeLodType(0, 400f, 1000f, Vector2.Zero, Vector2.One) };
        var inside = new TreeLodInstance(new Vector3(100f, 200f, 50f), 0f, 1f, 1);
        var other = new TreeLodInstance(new Vector3(Cell + 100f, 200f, 50f), 0f, 1f, 2);
        var block = new LodBlock(LodKind.Trees, 4, 0, 0);
        var groups = new[] { (0, new List<TreeLodInstance> { inside, other }) };
        var loaded = new LoadedCells(new[] { (0, 0) });
        var live = LodMeshBuilder.BuildTrees(block, groups, types, null, "atlas.dds")!;
        var baked = LodMeshBuilder.BuildTrees(block, groups, types, loaded, "atlas.dds")!;
        live.LiveCut.Should().BeTrue();
        Key(LiveCut(live, loaded, terrain: false)).Should().Equal(Key(Triangles(baked)));
    }
}
