using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;

namespace SkyRender.World;

/// <summary>
/// The block bookkeeping of <see cref="LiveDistantLod"/>, GL-free. Blocks are keyed by the file they
/// come from: <see cref="LodKind.Terrain"/> (a <c>.btr</c>, terrain and LOD water), <see cref="LodKind.Objects"/>
/// and <see cref="LodKind.Trees"/>.
/// </summary>
public static class LodStreamPlan
{
    /// <summary>The blocks to have resident for a camera at <paramref name="eye"/>: the selector's
    /// (<see cref="LodSelector.Select"/>) for each file kind <paramref name="kinds"/> needs.</summary>
    public static HashSet<LodBlock> Wanted(LodSettings settings, LodKinds kinds, LodDistances distances, Vector2 eye,
        float maxDistance = float.PositiveInfinity, bool trees = true)
    {
        var wanted = new HashSet<LodBlock>();
        if ((kinds & (LodKinds.Terrain | LodKinds.Water)) != 0)
            wanted.UnionWith(LodSelector.Select(LodKind.Terrain, settings, distances, eye, maxDistance));
        if ((kinds & LodKinds.Objects) != 0)
            wanted.UnionWith(LodSelector.Select(LodKind.Objects, settings, distances, eye, maxDistance));
        if ((kinds & LodKinds.Trees) != 0 && trees)
            wanted.UnionWith(LodSelector.Select(LodKind.Trees, settings, distances, eye, maxDistance));
        return wanted;
    }

    /// <summary>
    /// The resident blocks that can go: those no longer wanted whose area every wanted block of the
    /// same kind overlapping it now covers, being resident itself. Until then the old block stays, so
    /// the LOD never shows a hole while its replacement is still loading.
    /// </summary>
    public static List<LodBlock> Retirable(IReadOnlyCollection<LodBlock> resident, IReadOnlySet<LodBlock> wanted)
    {
        var residentSet = resident as IReadOnlySet<LodBlock> ?? new HashSet<LodBlock>(resident);
        var result = new List<LodBlock>();
        foreach (var r in resident)
        {
            if (wanted.Contains(r)) continue;
            bool covered = true;
            foreach (var w in wanted)
                if (w.Kind == r.Kind && Overlap(w, r) && !residentSet.Contains(w)) { covered = false; break; }
            if (covered) result.Add(r);
        }
        return result;
    }

    /// <summary>True when two blocks' areas overlap.</summary>
    public static bool Overlap(LodBlock a, LodBlock b)
        => a.X < b.X + b.Level && b.X < a.X + a.Level && a.Y < b.Y + b.Level && b.Y < a.Y + a.Level;
}

/// <summary>What <see cref="LiveDistantLod"/> streams, and from where.</summary>
public sealed record LiveDistantLodOptions
{
    /// <summary>The worldspace whose LOD files to read (see <see cref="DistantLodRequest.Worldspace"/>).</summary>
    public required string Worldspace { get; init; }
    /// <summary>Maps a game-relative path to a file on disk, or null (see <see cref="DistantLodLoader"/>).
    /// Called on the streamer's worker thread only, one call at a time.</summary>
    public required Func<string, string?> ResolveDiskPath { get; init; }
    /// <summary>Serves archive files from memory (optional). Called on the worker thread only.</summary>
    public GameAssetResolver? Reader { get; init; }
    /// <summary>Loads a texture on the GL thread (see <see cref="GlWorldFactory.LoaderFor"/>).</summary>
    public required Func<string, int?> LoadTexture { get; init; }
    /// <summary>The texture a part whose diffuse is missing draws on.</summary>
    public required int WhiteTexture { get; init; }
    /// <summary>The worldspace's LOD water type; null: LOD water is not drawn.</summary>
    public WaterMaterial? LodWater { get; init; }
    /// <summary>The kinds to load. Which loaded kinds are drawn is <see cref="GlRenderer.LodVisibleKinds"/>.</summary>
    public LodKinds Kinds { get; init; } = LodKinds.All;
    /// <summary>Overrides the worldspace's <c>lodsettings</c> file (null: read it).</summary>
    public LodSettings? Settings { get; init; }
}

/// <summary>
/// Distant LOD that follows the camera on a live scene. Call <see cref="Update"/> from the frame loop
/// on the GL thread: when the eye has moved enough to change the selection, the blocks wanted
/// (<see cref="LodStreamPlan.Wanted"/>) are diffed against the resident ones; new blocks are read and
/// built on a worker thread (GL-free, as <see cref="DistantLodLoader"/>), uploaded on the GL thread at
/// most <see cref="MaxUploadsPerFrame"/> blocks a frame, and blocks no longer wanted are removed and
/// disposed once their replacements are resident (<see cref="LodStreamPlan.Retirable"/>), so nothing
/// flickers. When nothing has changed, <see cref="Update"/> is a few comparisons.
/// <para>The LOD is built without a baked cut: hide it under the loaded cells with
/// <see cref="GlRenderer.SetLodLoadedCells"/>, and switch kinds with <see cref="GlRenderer.LodVisibleKinds"/>;
/// neither rebuilds anything. Dispose on the GL thread.</para>
/// </summary>
public sealed class LiveDistantLod : IDisposable
{
    private readonly GlRenderer _renderer;
    private readonly LiveDistantLodOptions _options;
    private readonly GlWorldFactory.LodTextureCache _textures;
    private readonly Dictionary<LodBlock, List<GlMesh>> _resident = new();
    private readonly HashSet<LodBlock> _pending = new();
    private HashSet<LodBlock> _wanted = new();
    private volatile HashSet<LodBlock> _wantedSnapshot = new();   // read by the worker to skip stale jobs
    private readonly BlockingCollection<LodBlock> _jobs = new();
    private readonly ConcurrentQueue<(LodBlock Block, List<LodMeshPart> Parts)> _built = new();
    private readonly ConcurrentQueue<string> _errors = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Thread _worker;
    private volatile LodSettings? _settings;
    private volatile Dictionary<int, TreeLodType>? _treeTypes;
    private volatile string? _problem;
    private volatile bool _ready;
    private Vector2 _lastEye = new(float.NaN);
    private bool _reselect = true, _retireDirty;
    private LodDistances _distances = new();
    private float _maxDistance = float.PositiveInfinity;
    private bool _disposed;

    /// <summary>Starts reading the worldspace's settings and tree list on the worker thread; blocks
    /// stream from the first <see cref="Update"/> after that finishes. GL thread.</summary>
    public LiveDistantLod(GlRenderer renderer, LiveDistantLodOptions options)
    {
        _renderer = renderer;
        _options = options;
        _textures = new GlWorldFactory.LodTextureCache(options.LoadTexture, options.WhiteTexture, options.LodWater);
        _worker = new Thread(Work) { IsBackground = true, Name = "SkyRender live LOD" };
        _worker.Start();
    }

    /// <summary>The engine's LOD distances (SkyrimPrefs.ini <c>[TerrainManager]</c>). Setting it
    /// re-selects at the next <see cref="Update"/>.</summary>
    public LodDistances Distances
    {
        get => _distances;
        set { if (!Equals(_distances, value)) { _distances = value; _reselect = true; } }
    }

    /// <summary>No block farther than this is loaded (e.g. the far plane). Default: no limit.</summary>
    public float MaxDistance
    {
        get => _maxDistance;
        set { if (_maxDistance != value) { _maxDistance = value; _reselect = true; } }
    }

    /// <summary>How far (world units) the eye moves before the blocks are selected again. Default 512.</summary>
    public float ReselectDistance { get; set; } = 512f;

    /// <summary>Blocks uploaded per <see cref="Update"/> at most. Default 4.</summary>
    public int MaxUploadsPerFrame { get; set; } = 4;

    /// <summary>The worldspace's LOD grid, once read; null before, or when it could not be read.</summary>
    public LodSettings? Settings => _settings;
    /// <summary>Why no LOD can be streamed (no lodsettings file, ...), or null.</summary>
    public string? Problem => _problem;
    /// <summary>Blocks resident (uploaded, or read and found empty or missing).</summary>
    public int ResidentBlocks => _resident.Count;
    /// <summary>Blocks wanted that are not resident yet.</summary>
    public int PendingBlocks => _pending.Count;
    /// <summary>The resident blocks' meshes, all added to the renderer.</summary>
    public IEnumerable<GlMesh> Meshes { get { foreach (var l in _resident.Values) foreach (var m in l) yield return m; } }
    /// <summary>The resident blocks.</summary>
    public IReadOnlyCollection<LodBlock> Resident => _resident.Keys;
    /// <summary>True when blocks have been selected for the last <see cref="Update"/>'s eye, every
    /// wanted block is resident and nothing waits to be retired.</summary>
    public bool IsSettled => _ready && !_reselect && _pending.Count == 0 && !_retireDirty && _built.IsEmpty;

    /// <summary>Errors since the last call (files found but unreadable, ...).</summary>
    public List<string> TakeErrors()
    {
        var list = new List<string>();
        while (_errors.TryDequeue(out var e)) list.Add(e);
        return list;
    }

    /// <summary>
    /// Follows the camera: re-selects when <paramref name="eye"/> (Skyrim world units, Z up; X and Y
    /// pick the blocks) has moved <see cref="ReselectDistance"/> or the distances changed, uploads
    /// finished blocks within the frame budget and retires replaced ones. GL thread, once a frame;
    /// cheap when nothing has changed.
    /// </summary>
    public void Update(Vector3 eye)
    {
        if (_disposed || !_ready || _settings is null) return;
        var xy = new Vector2(eye.X, eye.Y);
        if (_reselect || !(Vector2.Distance(xy, _lastEye) < ReselectDistance))
            Reselect(xy);

        int uploads = 0;
        while (uploads < Math.Max(1, MaxUploadsPerFrame) && _built.TryDequeue(out var done))
        {
            if (!_pending.Remove(done.Block) || !_wanted.Contains(done.Block)) continue;   // stale: dropped
            var meshes = new List<GlMesh>(done.Parts.Count);
            foreach (var part in done.Parts)
                if (GlWorldFactory.CreateLodPart(part, _textures) is { } mesh)
                {
                    _renderer.AddMesh(mesh);
                    meshes.Add(mesh);
                }
            _resident[done.Block] = meshes;
            _retireDirty = true;
            if (done.Parts.Count > 0) uploads++;
        }

        if (_retireDirty)
        {
            foreach (var block in LodStreamPlan.Retirable(_resident.Keys, _wanted))
            {
                foreach (var m in _resident[block]) { _renderer.RemoveMesh(m); m.Dispose(); }
                _resident.Remove(block);
            }
            _retireDirty = false;
        }
    }

    private void Reselect(Vector2 eye)
    {
        _lastEye = eye;
        _reselect = false;
        _wanted = LodStreamPlan.Wanted(_settings!, _options.Kinds, _distances, eye, _maxDistance, _treeTypes is not null);
        _wantedSnapshot = _wanted;
        _pending.RemoveWhere(b => !_wanted.Contains(b));   // a stale job's result is dropped on arrival
        foreach (var b in _wanted)
            if (!_resident.ContainsKey(b) && _pending.Add(b))
                _jobs.Add(b);
        _retireDirty = true;
    }

    private void Work()
    {
        try
        {
            var errors = new List<string>();
            string? problem = null;
            var settings = _options.Settings
                ?? DistantLodLoader.ReadSettings(_options.Worldspace, _options.ResolveDiskPath, _options.Reader, out problem);
            if (settings is null) { _problem = problem; _ready = true; return; }
            if ((_options.Kinds & LodKinds.Trees) != 0)
                _treeTypes = DistantLodLoader.ReadTreeTypes(_options.Worldspace, _options.ResolveDiskPath, _options.Reader, errors);
            Flush(errors);
            _settings = settings;
            _ready = true;

            foreach (var block in _jobs.GetConsumingEnumerable(_stop.Token))
            {
                // No longer wanted: skip it. Reselect already dropped it from the pending set, and a block
                // wanted again later is queued again.
                if (!_wantedSnapshot.Contains(block)) continue;
                var parts = DistantLodLoader.BuildBlock(block, _options.Worldspace, _options.Kinds, _treeTypes, null,
                    _options.ResolveDiskPath, _options.Reader, errors, out _, out _);
                Flush(errors);
                _built.Enqueue((block, parts));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { _errors.Enqueue($"live LOD worker: {ex.Message}"); _ready = true; }

        void Flush(List<string> errors) { foreach (var e in errors) _errors.Enqueue(e); errors.Clear(); }
    }

    /// <summary>Removes and disposes every resident mesh and stops the worker. GL thread.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stop.Cancel();
        _jobs.CompleteAdding();
        foreach (var list in _resident.Values)
            foreach (var m in list) { _renderer.RemoveMesh(m); m.Dispose(); }
        _resident.Clear();
        _pending.Clear();
    }
}
