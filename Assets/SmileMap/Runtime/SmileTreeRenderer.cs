using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace SmileMap
{
    /// <summary>
    /// Draws the terrain trees (and rocks/plants placed as trees) with GPU instancing instead of Unity's built-in
    /// terrain tree system. Unity's system handles every nearby tree one by one on the CPU, once for the view and again
    /// for each shadow cascade (~25-75 ms per frame on this map). Here every (kind, LOD, mesh part) is one instanced
    /// batch, so the CPU sends a few thousand batches and the idle GPU does the rest.
    ///
    /// How it works:
    ///  - At start every tree instance is copied into a 64 m grid of cells (positions only, ~24 bytes per tree).
    ///  - When the camera has moved a few metres, the cells within the tree draw distance are walked, each tree picks
    ///    its LOD from its own LODGroup thresholds (same maths as Unity), and its matrices go into per-batch arrays.
    ///  - Every frame those arrays are drawn with Graphics.RenderMeshInstanced (shadows included).
    ///  - Unity's terrain trees are switched off (treeDistance 0) while this runs; the Options tree distance is
    ///    picked up and respected. Tree colliders are not affected (they belong to the TerrainCollider).
    ///  - Tree felling tells us when a tree is hidden or restored (NotifyTreeChanged).
    ///  - Far forest: map chunks that lie completely beyond FarStart are not walked tree by tree at all. Their tall
    ///    pines are drawn as 2D cards of a few stand-in kinds (the pines' own cross-card LOD), from matrices that are
    ///    built once per chunk and kept. So a longer tree distance adds a few batches per chunk, not thousands of
    ///    trees to sort every refresh and one batch per kind.
    /// Shift+F6 switches back to Unity's own tree drawing for comparison.
    /// </summary>
    [DefaultExecutionOrder(-400)]
    public sealed class SmileTreeRenderer : MonoBehaviour
    {
        private const float CellSize = 64f;
        private const float RefreshMove = 4f;          // metres the camera must move before LODs are recomputed
        private const float RefreshSeconds = 1f;       // ...or this often anyway
        private const int MaxPerCall = 1023;
        private const string DisabledPref = "SmileTrees.Disabled";
        public const string EnabledPref = "SmileTrees.Enabled";   // master switch, off by default

        private struct Inst
        {
            public Vector3 Pos;
            public float Sin, Cos;   // of the turn around the vertical axis (worked out once, at start)
            public float W, H;    // width / height scale
            public int Kind;      // index into _kinds, -1 = hidden
            public int Terrain;   // index into _terrains
            public int Index;     // index in that terrain's treeInstances
        }

        private sealed class Part
        {
            public Mesh Mesh;
            public Material[] Mats;
            public Matrix4x4 Local;
            public ShadowCastingMode Shadow;
            public int Layer;
            public Vector3 BoundsCenter;    // mesh bounds centre (mesh space)
            public float BoundsRadius;      // sphere around the mesh, prefab scale included, for tree scale 1
        }

        private sealed class Kind
        {
            public string Name;
            public float[] LodUnitDist;     // distance (m) at which LOD i ends, for scale 1
            public Part[][] Lods;           // parts per LOD
            public int[] BatchStart;        // first batch index of each LOD
            public float CardW, CardH;      // size of its far card (last LOD), 0 = has none
            public int FarRep = -1;         // which stand-in draws it in the far forest (index into _farReps), -1 = none
            public float FarW = 1f, FarH = 1f;   // stretch that makes the stand-in card this kind's size
        }

        private sealed class Batch
        {
            public Part Part;
            public RenderParams[] Rp;       // one per submesh
            public bool[] HasMat;           // that submesh has a material to draw with
            public bool[] OwnMotion;        // that submesh writes its own motion vectors (wind-animated leaves)
            public bool AnyOwnMotion;
        }

        /// <summary>Instance data for submeshes that write motion vectors. Field names are the ones Unity looks for.
        /// Trees stand still, so "previous" is the same matrix: only the wind in the shader moves.</summary>
        private struct MotionInst
        {
            public Matrix4x4 objectToWorld;
            public Matrix4x4 prevObjectToWorld;
        }

        /// <summary>
        /// The trees of one batch inside one map chunk. Each group is drawn with its own tight bounds, so Unity can
        /// skip it for the camera and for every shadow cascade it is outside of. (One big group per batch, as before,
        /// could never be skipped: every tree went through every pass, including all four shadow cascades.)
        /// </summary>
        private sealed class Group
        {
            public Batch Batch;
            public Matrix4x4[] M = new Matrix4x4[16];
            public MotionInst[] MV;         // only for batches with OwnMotion
            public int Count;
            public float MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
            public Bounds Bounds;

            public void Grow()
            {
                int n = M.Length * 2;
                System.Array.Resize(ref M, n);
                if (MV != null) System.Array.Resize(ref MV, n);
            }
        }

        private const int ChunkCells = 2;              // a chunk is 2 x 2 cells (128 m): the unit Unity culls trees by
        private const int RegionChunks = 2;            // a region is 2 x 2 chunks (256 m): far forest that is far all over is drawn per region
        private const float FarStart = 150f;           // chunks completely beyond this are drawn as the far forest
        private const float FarCardMinCull = 300f;     // only kinds whose card LOD is visible at least this far become far cards
        private const int FarCardMaxTris = 128;        // a "card" LOD is a single tiny mesh
        private const int FarStandIns = 3;             // how many kinds stand in for all far pines

        /// <summary>One far chunk, built once: its tall pines as card matrices per stand-in, plus the few other things
        /// in it that can be seen from far (big rocks, special trees), which keep the normal one-by-one path.</summary>
        private sealed class FarChunk
        {
            public Group[] Reps;
            public int[] Others;
        }

        /// <summary>Far forest on/off (on by default). Off = every tree is handled one by one, as before.</summary>
        public static bool FarForest { get; set; } = true;

        private readonly Dictionary<int, FarChunk> _far = new Dictionary<int, FarChunk>();
        private readonly List<Group> _farLive = new List<Group>();      // far groups drawn this refresh
        private readonly List<int> _farReps = new List<int>();          // kind indices of the stand-ins
        private readonly List<int> _tmpOthers = new List<int>();
        private int[] _tmpRepCount = new int[0];

        private readonly List<Kind> _kinds = new List<Kind>();
        private readonly List<Batch> _batches = new List<Batch>();
        private readonly List<Group> _groups = new List<Group>();   // reused every refresh; the first _groupCount are live
        private int _groupCount;
        private int[] _batchStamp = new int[0], _batchSlot = new int[0];   // which group a batch writes to in the chunk being filled
        private int _stamp;
        private Terrain[] _terrains;
        private float[] _wantedTreeDistance;
        private Inst[] _inst;
        private List<int>[] _cells;
        private int _cellsX, _cellsZ;
        private Vector3 _origin;
        private Dictionary<(TerrainData, int), int> _lookup;   // (terrain data, tree index) -> _inst index
        private Camera _cam;
        private Vector3 _lastRefreshPos = new Vector3(1e9f, 0, 0);
        private float _lastRefreshTime;
        private bool _ready, _on = true;
        private float _maxDistance = 250f;
        private string _status = "starting";

        public static SmileTreeRenderer Instance { get; private set; }
        public string Status => _status;
        public bool IsOn => _on && _ready;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            // Parked (2026-12-11): only starts when switched on via Tools > Smile Map > Tree Drawer: Switch On.
            if (PlayerPrefs.GetInt(EnabledPref, 0) != 1) return;
            if (Instance != null || Terrain.activeTerrains.Length == 0) return;
            var go = new GameObject("[Smile Tree Renderer]");
            Instance = go.AddComponent<SmileTreeRenderer>();
        }

        /// <summary>Tree felling calls this after it hides (scale 0) or restores a terrain tree.</summary>
        public static void NotifyTreeChanged(TerrainData td, int index, TreeInstance ti)
        {
            var r = Instance;
            if (r == null || !r._ready || !r._lookup.TryGetValue((td, index), out int i)) return;
            bool hidden = ti.heightScale <= 0f || ti.widthScale <= 0f;
            r._inst[i].W = ti.widthScale;
            r._inst[i].H = ti.heightScale;
            r._inst[i].Kind = hidden ? -1 : r._inst[i].Kind >= 0 ? r._inst[i].Kind : r.KindOfOriginal(i, ti);
            r.ForgetFar(r._inst[i].Pos);   // its far chunk / region is rebuilt next time it is needed
            r._lastRefreshTime = -100f;   // redraw now
        }

        private int KindOfOriginal(int i, TreeInstance ti)
        {
            var t = _terrains[_inst[i].Terrain];
            var protos = t.terrainData.treePrototypes;
            return ti.prototypeIndex < protos.Length ? KindIndex(protos[ti.prototypeIndex].prefab) : -1;
        }

        private readonly Dictionary<GameObject, int> _kindOf = new Dictionary<GameObject, int>();

        private void Start()
        {
            _on = PlayerPrefs.GetInt(DisabledPref, 0) != 1;
            float t0 = Time.realtimeSinceStartup;
            _terrains = Terrain.activeTerrains;
            _wantedTreeDistance = new float[_terrains.Length];

            // map bounds -> grid
            var min = new Vector3(float.MaxValue, 0, float.MaxValue);
            var max = new Vector3(float.MinValue, 0, float.MinValue);
            int total = 0;
            foreach (var t in _terrains)
            {
                var p = t.GetPosition(); var s = t.terrainData.size;
                min = Vector3.Min(min, p); max = Vector3.Max(max, p + s);
                total += t.terrainData.treeInstanceCount;
            }
            _origin = new Vector3(min.x, 0, min.z);
            _cellsX = Mathf.Max(1, Mathf.CeilToInt((max.x - min.x) / CellSize));
            _cellsZ = Mathf.Max(1, Mathf.CeilToInt((max.z - min.z) / CellSize));
            _cells = new List<int>[_cellsX * _cellsZ];

            _inst = new Inst[total];
            _lookup = new Dictionary<(TerrainData, int), int>(total);
            int n = 0, skipped = 0;
            for (int ti = 0; ti < _terrains.Length; ti++)
            {
                var t = _terrains[ti];
                var td = t.terrainData;
                var tp = t.GetPosition(); var size = td.size;
                var protos = td.treePrototypes;
                var protoKind = new int[protos.Length];
                for (int p = 0; p < protos.Length; p++) protoKind[p] = KindIndex(protos[p].prefab);
                var trees = td.treeInstances;
                for (int i = 0; i < trees.Length; i++)
                {
                    var tr = trees[i];
                    int k = tr.prototypeIndex >= 0 && tr.prototypeIndex < protoKind.Length ? protoKind[tr.prototypeIndex] : -1;
                    if (k < 0) { skipped++; continue; }
                    var pos = tp + Vector3.Scale(tr.position, size);
                    bool hidden = tr.heightScale <= 0f || tr.widthScale <= 0f;
                    _inst[n] = new Inst { Pos = pos, Sin = Mathf.Sin(tr.rotation), Cos = Mathf.Cos(tr.rotation), W = tr.widthScale, H = tr.heightScale, Kind = hidden ? -1 : k, Terrain = ti, Index = i };
                    _lookup[(td, i)] = n;
                    int cx = Mathf.Clamp((int)((pos.x - _origin.x) / CellSize), 0, _cellsX - 1);
                    int cz = Mathf.Clamp((int)((pos.z - _origin.z) / CellSize), 0, _cellsZ - 1);
                    ref var cell = ref _cells[cz * _cellsX + cx];
                    if (cell == null) cell = new List<int>(64);
                    cell.Add(n);
                    n++;
                }
            }
            if (n < _inst.Length) System.Array.Resize(ref _inst, n);
            SetupFarForest();

            _ready = true;
            if (_on) TakeOverTerrains(); else _status = "off (Shift+F6)";
            Debug.Log($"[SmileTreeRenderer] {n} trees in {_kinds.Count} kinds, {_batches.Count} batches, {skipped} skipped, {_farReps.Count} far stand-ins. " +
                      $"Setup {(Time.realtimeSinceStartup - t0) * 1000f:0} ms. Shift+F6 switches back to Unity's trees.");
        }

        private int KindIndex(GameObject prefab)
        {
            if (prefab == null) return -1;
            if (_kindOf.TryGetValue(prefab, out int k)) return k;
            var kind = BuildKind(prefab);
            k = kind == null ? -1 : _kinds.Count;
            if (kind != null) _kinds.Add(kind);
            _kindOf[prefab] = k;
            return k;
        }

        private Kind BuildKind(GameObject prefab)
        {
            var root = prefab.transform;
            var worldToRoot = root.worldToLocalMatrix;
            var rootScale = Matrix4x4.Scale(root.localScale);
            float scaleMax = Mathf.Max(Mathf.Abs(root.localScale.x), Mathf.Max(Mathf.Abs(root.localScale.y), Mathf.Abs(root.localScale.z)));
            var lg = prefab.GetComponent<LODGroup>();
            LOD[] lods = lg != null ? lg.GetLODs() : null;
            int lodCount = lods != null && lods.Length > 0 ? lods.Length : 1;
            var kind = new Kind
            {
                Name = prefab.name,
                Lods = new Part[lodCount][],
                LodUnitDist = new float[lodCount],
                BatchStart = new int[lodCount]
            };
            float size = (lg != null ? lg.size : 10f) * scaleMax;
            for (int l = 0; l < lodCount; l++)
            {
                Renderer[] rends = lods != null && lods.Length > 0 ? lods[l].renderers : prefab.GetComponentsInChildren<Renderer>(true);
                var parts = new List<Part>();
                foreach (var r in rends)
                {
                    if (r == null || !(r is MeshRenderer)) continue;
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) continue;
                    var mats = r.sharedMaterials;
                    var inst = new Material[mats.Length];
                    for (int m = 0; m < mats.Length; m++) inst[m] = InstancedMaterial(mats[m]);
                    var local = rootScale * worldToRoot * r.transform.localToWorldMatrix;   // terrain keeps the prefab root scale, not its position/rotation
                    var meshBounds = mf.sharedMesh.bounds;
                    float axisScale = Mathf.Sqrt(Mathf.Max(
                        local.m00 * local.m00 + local.m10 * local.m10 + local.m20 * local.m20,
                        Mathf.Max(local.m01 * local.m01 + local.m11 * local.m11 + local.m21 * local.m21,
                                  local.m02 * local.m02 + local.m12 * local.m12 + local.m22 * local.m22)));
                    parts.Add(new Part
                    {
                        Mesh = mf.sharedMesh,
                        Mats = inst,
                        Local = local,
                        Shadow = r.shadowCastingMode,
                        Layer = r.gameObject.layer,
                        BoundsCenter = meshBounds.center,
                        BoundsRadius = meshBounds.extents.magnitude * Mathf.Max(1f, axisScale)   // never smaller than before
                    });
                }
                kind.Lods[l] = parts.ToArray();
                // Unity: relativeHeight = size * scale / (distance * 2 tan(fov/2)) * lodBias, LOD l is used while it is >= threshold
                float h = lods != null && lods.Length > 0 ? Mathf.Max(0.0001f, lods[l].screenRelativeTransitionHeight) : 0.0001f;
                kind.LodUnitDist[l] = size / h;   // fov and lodBias are applied at refresh time
                kind.BatchStart[l] = _batches.Count;
                foreach (var p in kind.Lods[l])
                {
                    int subs = p.Mesh.subMeshCount;
                    var b = new Batch { Part = p, Rp = new RenderParams[subs], HasMat = new bool[subs], OwnMotion = new bool[subs] };
                    for (int s = 0; s < b.Rp.Length; s++)
                    {
                        var mat = p.Mats.Length == 0 ? null : p.Mats[Mathf.Min(s, p.Mats.Length - 1)];
                        b.HasMat[s] = mat != null;
                        // Leaves that move in the wind need their own motion vectors, or TAA/DLSS smears them. Only the
                        // two nearest LODs, and only materials with that pass switched on (the wind system does that
                        // on leaf materials); everything else keeps the cheap camera-only motion.
                        bool ownMotion = l <= 1 && mat != null && mat.GetShaderPassEnabled("MotionVectors") && mat.FindPass("MotionVectors") >= 0;
                        b.OwnMotion[s] = ownMotion;
                        b.AnyOwnMotion |= ownMotion;
                        b.Rp[s] = new RenderParams(mat)
                        {
                            shadowCastingMode = p.Shadow,
                            receiveShadows = true,
                            layer = p.Layer,
                            motionVectorMode = ownMotion ? MotionVectorGenerationMode.Object : MotionVectorGenerationMode.Camera,
                            lightProbeUsage = LightProbeUsage.Off
                        };
                    }
                    _batches.Add(b);
                }
            }
            return kind;
        }

        private readonly Dictionary<Material, Material> _instMats = new Dictionary<Material, Material>();

        private Material InstancedMaterial(Material m)
        {
            if (m == null || m.enableInstancing) return m;
            if (_instMats.TryGetValue(m, out var c)) return c;
            c = new Material(m) { enableInstancing = true, name = m.name + " (instanced)" };   // runtime copy, asset untouched
            _instMats[m] = c;
            return c;
        }

        private void TakeOverTerrains()
        {
            for (int i = 0; i < _terrains.Length; i++)
            {
                var t = _terrains[i];
                if (!t) continue;
                if (t.treeDistance > 0f) _wantedTreeDistance[i] = t.treeDistance;
                t.treeDistance = 0f;
            }
            _maxDistance = Mathf.Max(_wantedTreeDistance); if (_maxDistance <= 0f) _maxDistance = 250f;
            _lastRefreshTime = -100f;
            _status = "on";
        }

        private void GiveBackTerrains()
        {
            for (int i = 0; i < _terrains.Length; i++)
                if (_terrains[i] && _wantedTreeDistance[i] > 0f) _terrains[i].treeDistance = _wantedTreeDistance[i];
            _status = "off (Unity's trees)";
        }

        private void OnDestroy()
        {
            if (_ready && _on) GiveBackTerrains();
            foreach (var m in _instMats.Values) if (m) Destroy(m);
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.f6Key.wasPressedThisFrame && kb.shiftKey.isPressed) Toggle();
            if (!_ready || !_on) return;

            // The Options menu writes terrain.treeDistance when the player changes it: adopt it and switch Unity's trees off again.
            for (int i = 0; i < _terrains.Length; i++)
            {
                var t = _terrains[i];
                if (t && t.treeDistance > 0f) { _wantedTreeDistance[i] = t.treeDistance; t.treeDistance = 0f; _maxDistance = Mathf.Max(_wantedTreeDistance); _lastRefreshTime = -100f; }
            }

            if (_cam == null || !_cam.isActiveAndEnabled) _cam = Camera.main;
            if (_cam == null) return;
            var cp = _cam.transform.position;
            if ((cp - _lastRefreshPos).sqrMagnitude > RefreshMove * RefreshMove || Time.unscaledTime - _lastRefreshTime > RefreshSeconds)
                Refresh(cp);
            Draw();
        }

        private void Toggle()
        {
            _on = !_on;
            PlayerPrefs.SetInt(DisabledPref, _on ? 0 : 1);
            if (_on) TakeOverTerrains(); else GiveBackTerrains();
        }

        private void Refresh(Vector3 cp)
        {
            _lastRefreshPos = cp;
            _lastRefreshTime = Time.unscaledTime;
            _groupCount = 0;
            _farLive.Clear();
            if (_batchStamp.Length < _batches.Count) { _batchStamp = new int[_batches.Count]; _batchSlot = new int[_batches.Count]; }

            float fov = _cam.orthographic ? 60f : _cam.fieldOfView;
            float lodScale = QualitySettings.lodBias / (2f * Mathf.Tan(0.5f * fov * Mathf.Deg2Rad));
            float maxD = _maxDistance;
            float maxSqr = maxD * maxD;

            int c0x = Mathf.Clamp((int)((cp.x - maxD - _origin.x) / CellSize), 0, _cellsX - 1);
            int c1x = Mathf.Clamp((int)((cp.x + maxD - _origin.x) / CellSize), 0, _cellsX - 1);
            int c0z = Mathf.Clamp((int)((cp.z - maxD - _origin.z) / CellSize), 0, _cellsZ - 1);
            int c1z = Mathf.Clamp((int)((cp.z + maxD - _origin.z) / CellSize), 0, _cellsZ - 1);

            bool farOn = FarForest && _farReps.Count > 0;
            const float chunkSize = ChunkCells * CellSize;
            int drawn = 0, farTrees = 0;
            // Region by region (2 x 2 chunks), chunk by chunk (2 x 2 cells). Near chunks: every batch fills one group
            // per chunk, with its own bounds. Far chunks: ready-made card batches; a region that is far all over is
            // one block, so the distance is a few big batches instead of many small ones.
            int k0x = c0x / ChunkCells, k1x = c1x / ChunkCells, k0z = c0z / ChunkCells, k1z = c1z / ChunkCells;
            const float regionSize = RegionChunks * chunkSize;
            float farStartSqr = FarStart * FarStart;
            float blockMax = (maxD + chunkSize) * (maxD + chunkSize);
            for (int rz = k0z / RegionChunks; rz <= k1z / RegionChunks; rz++)
            for (int rx = k0x / RegionChunks; rx <= k1x / RegionChunks; rx++)
            {
                int kxa = Mathf.Max(k0x, rx * RegionChunks), kxb = Mathf.Min(k1x, rx * RegionChunks + RegionChunks - 1);
                int kza = Mathf.Max(k0z, rz * RegionChunks), kzb = Mathf.Min(k1z, rz * RegionChunks + RegionChunks - 1);

                if (farOn)
                {
                    // whole region far (and inside the tree distance, give or take a chunk)? one block
                    float rx0 = _origin.x + rx * regionSize, rz0 = _origin.z + rz * regionSize;
                    float nx = cp.x < rx0 ? rx0 - cp.x : cp.x > rx0 + regionSize ? cp.x - (rx0 + regionSize) : 0f;
                    float nz = cp.z < rz0 ? rz0 - cp.z : cp.z > rz0 + regionSize ? cp.z - (rz0 + regionSize) : 0f;
                    float fx = Mathf.Max(Mathf.Abs(cp.x - rx0), Mathf.Abs(cp.x - (rx0 + regionSize)));
                    float fz = Mathf.Max(Mathf.Abs(cp.z - rz0), Mathf.Abs(cp.z - (rz0 + regionSize)));
                    if (nx * nx + nz * nz >= farStartSqr && fx * fx + fz * fz <= blockMax)
                    {
                        _stamp++;
                        int cx0 = rx * RegionChunks * ChunkCells, cz0 = rz * RegionChunks * ChunkCells;
                        AddFar(FarBlockAt(-(rz * 65536 + rx) - 1, cx0, cx0 + RegionChunks * ChunkCells - 1, cz0, cz0 + RegionChunks * ChunkCells - 1),
                               cp, maxSqr, lodScale, ref drawn, ref farTrees);
                        continue;
                    }

                    // mixed region, far chunks first: card batches per chunk, the far-visible others share one set of groups
                    _stamp++;
                    for (int kz = kza; kz <= kzb; kz++)
                    for (int kx = kxa; kx <= kxb; kx++)
                    {
                        float nearSqr = ChunkNearSqr(kx, kz, cp);
                        if (nearSqr < farStartSqr || nearSqr > maxSqr) continue;
                        AddFar(FarBlockAt(kz * 65536 + kx, kx * ChunkCells, kx * ChunkCells + ChunkCells - 1, kz * ChunkCells, kz * ChunkCells + ChunkCells - 1),
                               cp, maxSqr, lodScale, ref drawn, ref farTrees);
                    }
                }

                // near chunks: tree by tree
                for (int kz = kza; kz <= kzb; kz++)
                for (int kx = kxa; kx <= kxb; kx++)
                {
                    if (farOn && ChunkNearSqr(kx, kz, cp) >= farStartSqr) continue;
                    _stamp++;   // batches met in this chunk are marked with this number; unmarked ones start a new group
                    int z0 = Mathf.Max(c0z, kz * ChunkCells), z1 = Mathf.Min(c1z, kz * ChunkCells + ChunkCells - 1);
                    int x0 = Mathf.Max(c0x, kx * ChunkCells), x1 = Mathf.Min(c1x, kx * ChunkCells + ChunkCells - 1);
                    for (int cz = z0; cz <= z1; cz++)
                    for (int cx = x0; cx <= x1; cx++)
                    {
                        var cell = _cells[cz * _cellsX + cx];
                        if (cell == null) continue;
                        for (int ci = 0; ci < cell.Count; ci++)
                            if (AddTree(ref _inst[cell[ci]], cp, maxSqr, lodScale)) drawn++;
                    }
                }
            }
            for (int i = 0; i < _groupCount; i++) FinishBounds(_groups[i]);
            _status = farOn
                ? $"on: {drawn} trees near you + {farTrees} far cards in {_farLive.Count} batches, {_kinds.Count} kinds, distance {maxD:0} m"
                : $"on: {drawn} trees near you, {_kinds.Count} kinds, distance {maxD:0} m";
        }

        /// <summary>Distance squared (on the ground plane) from the camera to the nearest edge of a chunk.</summary>
        private float ChunkNearSqr(int kx, int kz, Vector3 cp)
        {
            const float chunkSize = ChunkCells * CellSize;
            float ex0 = _origin.x + kx * chunkSize, ez0 = _origin.z + kz * chunkSize;
            float ddx = cp.x < ex0 ? ex0 - cp.x : cp.x > ex0 + chunkSize ? cp.x - (ex0 + chunkSize) : 0f;
            float ddz = cp.z < ez0 ? ez0 - cp.z : cp.z > ez0 + chunkSize ? cp.z - (ez0 + chunkSize) : 0f;
            return ddx * ddx + ddz * ddz;
        }

        /// <summary>Draws one far block: its ready-made card batches, and the few far-visible others one by one.</summary>
        private void AddFar(FarChunk fc, Vector3 cp, float maxSqr, float lodScale, ref int drawn, ref int farTrees)
        {
            for (int r = 0; r < fc.Reps.Length; r++)
            {
                var fg = fc.Reps[r];
                if (fg == null) continue;
                _farLive.Add(fg);
                farTrees += fg.Count;
            }
            var others = fc.Others;
            for (int oi = 0; oi < others.Length; oi++)
                if (AddTree(ref _inst[others[oi]], cp, maxSqr, lodScale)) drawn++;
        }

        /// <summary>Puts one tree into the draw groups of the chunk being filled, at the LOD its distance asks for.
        /// False = not drawn (hidden, too far, or beyond its last LOD).</summary>
        private bool AddTree(ref Inst it, Vector3 cp, float maxSqr, float lodScale)
        {
            if (it.Kind < 0) return false;
            float dx = it.Pos.x - cp.x, dy = it.Pos.y - cp.y, dz = it.Pos.z - cp.z;
            float dSqr = dx * dx + dy * dy + dz * dz;
            if (dSqr > maxSqr) return false;
            var kind = _kinds[it.Kind];
            float scale = Mathf.Max(it.W, it.H);
            int lod = -1;
            for (int l = 0; l < kind.LodUnitDist.Length; l++)
            {
                float end = kind.LodUnitDist[l] * scale * lodScale;
                if (dSqr <= end * end) { lod = l; break; }
            }
            if (lod < 0) return false;   // beyond the last LOD: culled, like Unity
            var parts = kind.Lods[lod];
            if (parts.Length == 0) return false;
            int bs = kind.BatchStart[lod];
            for (int p = 0; p < parts.Length; p++)
            {
                int bi = bs + p;
                Group g;
                if (_batchStamp[bi] != _stamp) { _batchStamp[bi] = _stamp; _batchSlot[bi] = _groupCount; g = NextGroup(_batches[bi]); }
                else g = _groups[_batchSlot[bi]];
                var part = parts[p];
                if (g.Count == g.M.Length) g.Grow();
                Compose(ref it, it.W, it.H, ref part.Local, out g.M[g.Count]);
                if (g.Batch.AnyOwnMotion) { g.MV[g.Count].objectToWorld = g.M[g.Count]; g.MV[g.Count].prevObjectToWorld = g.M[g.Count]; }
                GrowBounds(g, ref g.M[g.Count], part, scale);
                g.Count++;
            }
            return true;
        }

        /// <summary>
        /// Tree matrix = move * turn around the vertical axis * scale(w, h, w) * the part's own matrix, written out by
        /// hand (same numbers as Matrix4x4.TRS times the part matrix, several times faster for thousands of trees).
        /// </summary>
        private static void Compose(ref Inst it, float w, float h, ref Matrix4x4 lm, out Matrix4x4 m)
        {
            float cw = it.Cos * w, sw = it.Sin * w;
            m.m00 = cw * lm.m00 + sw * lm.m20; m.m01 = cw * lm.m01 + sw * lm.m21; m.m02 = cw * lm.m02 + sw * lm.m22; m.m03 = cw * lm.m03 + sw * lm.m23 + it.Pos.x;
            m.m10 = h * lm.m10; m.m11 = h * lm.m11; m.m12 = h * lm.m12; m.m13 = h * lm.m13 + it.Pos.y;
            m.m20 = cw * lm.m20 - sw * lm.m00; m.m21 = cw * lm.m21 - sw * lm.m01; m.m22 = cw * lm.m22 - sw * lm.m02; m.m23 = cw * lm.m23 - sw * lm.m03 + it.Pos.z;
            m.m30 = 0f; m.m31 = 0f; m.m32 = 0f; m.m33 = 1f;
        }

        /// <summary>Widens a group's box by a sphere around one tree part.</summary>
        private static void GrowBounds(Group g, ref Matrix4x4 m, Part part, float scale)
        {
            Vector3 bc = part.BoundsCenter;
            float x = m.m00 * bc.x + m.m01 * bc.y + m.m02 * bc.z + m.m03;
            float y = m.m10 * bc.x + m.m11 * bc.y + m.m12 * bc.z + m.m13;
            float z = m.m20 * bc.x + m.m21 * bc.y + m.m22 * bc.z + m.m23;
            float ext = part.BoundsRadius * scale;
            if (x - ext < g.MinX) g.MinX = x - ext;
            if (x + ext > g.MaxX) g.MaxX = x + ext;
            if (y - ext < g.MinY) g.MinY = y - ext;
            if (y + ext > g.MaxY) g.MaxY = y + ext;
            if (z - ext < g.MinZ) g.MinZ = z - ext;
            if (z + ext > g.MaxZ) g.MaxZ = z + ext;
        }

        private static void FinishBounds(Group g)
        {
            g.Bounds = new Bounds(
                new Vector3((g.MinX + g.MaxX) * 0.5f, (g.MinY + g.MaxY) * 0.5f, (g.MinZ + g.MaxZ) * 0.5f),
                new Vector3(g.MaxX - g.MinX, g.MaxY - g.MinY, g.MaxZ - g.MinZ));
        }

        /// <summary>Hands out the next reusable group (arrays are kept between refreshes, so no garbage once warmed up).</summary>
        private Group NextGroup(Batch batch)
        {
            Group g;
            if (_groupCount == _groups.Count) { g = new Group(); _groups.Add(g); }
            else g = _groups[_groupCount];
            _groupCount++;
            g.Batch = batch;
            g.Count = 0;
            g.MinX = g.MinY = g.MinZ = float.MaxValue;
            g.MaxX = g.MaxY = g.MaxZ = float.MinValue;
            if (batch.AnyOwnMotion && (g.MV == null || g.MV.Length != g.M.Length)) g.MV = new MotionInst[g.M.Length];
            return g;
        }

        // ================================================================ far forest
        /// <summary>
        /// Picks the far cards. A kind qualifies when its last LOD is one tiny mesh (a 2D card) that stays visible far
        /// away: on this map the tall forest pines. The most common few become stand-ins; every other qualifying kind
        /// is drawn in the distance as the stand-in closest to its own size, stretched to match.
        /// </summary>
        private void SetupFarForest()
        {
            _farReps.Clear();
            _far.Clear();
            var count = new int[_kinds.Count];
            for (int i = 0; i < _inst.Length; i++) if (_inst[i].Kind >= 0) count[_inst[i].Kind]++;
            float ls = 1f / (2f * Mathf.Tan(0.5f * 60f * Mathf.Deg2Rad));
            var cards = new List<int>();
            for (int k = 0; k < _kinds.Count; k++)
            {
                var kind = _kinds[k];
                int last = kind.Lods.Length - 1;
                if (last < 1 || kind.Lods[last].Length != 1) continue;
                var part = kind.Lods[last][0];
                long tris = 0;
                for (int s = 0; s < part.Mesh.subMeshCount; s++) tris += part.Mesh.GetIndexCount(s) / 3;
                if (tris > FarCardMaxTris || kind.LodUnitDist[last] * ls < FarCardMinCull) continue;
                var mb = part.Mesh.bounds.size;
                ref Matrix4x4 lm = ref part.Local;
                float sx = Mathf.Sqrt(lm.m00 * lm.m00 + lm.m10 * lm.m10 + lm.m20 * lm.m20);
                float sy = Mathf.Sqrt(lm.m01 * lm.m01 + lm.m11 * lm.m11 + lm.m21 * lm.m21);
                float sz = Mathf.Sqrt(lm.m02 * lm.m02 + lm.m12 * lm.m12 + lm.m22 * lm.m22);
                kind.CardH = mb.y * sy;
                kind.CardW = Mathf.Max(mb.x * sx, mb.z * sz);
                if (kind.CardH < 0.01f || kind.CardW < 0.01f) continue;
                cards.Add(k);
            }
            cards.Sort((x, y) => count[y].CompareTo(count[x]));
            for (int i = 0; i < cards.Count && i < FarStandIns; i++) _farReps.Add(cards[i]);
            for (int i = 0; i < cards.Count; i++)
            {
                var kind = _kinds[cards[i]];
                float best = float.MaxValue;
                for (int r = 0; r < _farReps.Count; r++)
                {
                    var rep = _kinds[_farReps[r]];
                    float d = Mathf.Abs(kind.CardH - rep.CardH) / rep.CardH + Mathf.Abs(kind.CardW - rep.CardW) / rep.CardW;
                    if (d >= best) continue;
                    best = d;
                    kind.FarRep = r;
                    kind.FarH = kind.CardH / rep.CardH;
                    kind.FarW = kind.CardW / rep.CardW;
                }
            }
            _tmpRepCount = new int[_farReps.Count];
        }

        /// <summary>A tree at this spot changed: throw away the far blocks (chunk and region) that contain it.</summary>
        private void ForgetFar(Vector3 pos)
        {
            int kx = Mathf.Clamp((int)((pos.x - _origin.x) / CellSize), 0, _cellsX - 1) / ChunkCells;
            int kz = Mathf.Clamp((int)((pos.z - _origin.z) / CellSize), 0, _cellsZ - 1) / ChunkCells;
            _far.Remove(kz * 65536 + kx);
            _far.Remove(-((kz / RegionChunks) * 65536 + kx / RegionChunks) - 1);
        }

        /// <summary>
        /// The far version of a block of cells (a chunk: key >= 0, or a whole region: key below 0). Built the first
        /// time it is needed, then kept (trees do not move).
        /// </summary>
        private FarChunk FarBlockAt(int key, int x0, int x1, int z0, int z1)
        {
            if (_far.TryGetValue(key, out var fc)) return fc;
            x1 = Mathf.Min(_cellsX - 1, x1);
            z1 = Mathf.Min(_cellsZ - 1, z1);

            int reps = _farReps.Count;
            for (int r = 0; r < reps; r++) _tmpRepCount[r] = 0;
            _tmpOthers.Clear();
            // "can this be seen from FarStart at all?", with room for a higher LOD bias or a zoomed-in camera
            float ls3 = 3f / (2f * Mathf.Tan(0.5f * 60f * Mathf.Deg2Rad));
            for (int cz = z0; cz <= z1; cz++)
            for (int cx = x0; cx <= x1; cx++)
            {
                var cell = _cells[cz * _cellsX + cx];
                if (cell == null) continue;
                for (int ci = 0; ci < cell.Count; ci++)
                {
                    ref var it = ref _inst[cell[ci]];
                    if (it.Kind < 0) continue;
                    var kind = _kinds[it.Kind];
                    if (kind.FarRep >= 0) _tmpRepCount[kind.FarRep]++;
                    else if (kind.LodUnitDist[kind.LodUnitDist.Length - 1] * Mathf.Max(it.W, it.H) * ls3 >= FarStart) _tmpOthers.Add(cell[ci]);
                }
            }

            fc = new FarChunk { Reps = new Group[reps], Others = _tmpOthers.ToArray() };
            for (int r = 0; r < reps; r++)
            {
                if (_tmpRepCount[r] == 0) continue;
                var rk = _kinds[_farReps[r]];
                var g = new Group { Batch = _batches[rk.BatchStart[rk.Lods.Length - 1]], M = new Matrix4x4[_tmpRepCount[r]] };
                g.MinX = g.MinY = g.MinZ = float.MaxValue;
                g.MaxX = g.MaxY = g.MaxZ = float.MinValue;
                fc.Reps[r] = g;
            }
            for (int cz = z0; cz <= z1; cz++)
            for (int cx = x0; cx <= x1; cx++)
            {
                var cell = _cells[cz * _cellsX + cx];
                if (cell == null) continue;
                for (int ci = 0; ci < cell.Count; ci++)
                {
                    ref var it = ref _inst[cell[ci]];
                    if (it.Kind < 0) continue;
                    var kind = _kinds[it.Kind];
                    if (kind.FarRep < 0) continue;
                    var g = fc.Reps[kind.FarRep];
                    var part = g.Batch.Part;
                    float w = it.W * kind.FarW, h = it.H * kind.FarH;
                    Compose(ref it, w, h, ref part.Local, out g.M[g.Count]);
                    GrowBounds(g, ref g.M[g.Count], part, Mathf.Max(w, h));
                    g.Count++;
                }
            }
            for (int r = 0; r < reps; r++) if (fc.Reps[r] != null) FinishBounds(fc.Reps[r]);
            _far[key] = fc;
            return fc;
        }

        private void Draw()
        {
            for (int i = 0; i < _groupCount; i++) DrawGroup(_groups[i]);
            for (int i = 0; i < _farLive.Count; i++) DrawGroup(_farLive[i]);
        }

        private static void DrawGroup(Group g)
        {
            if (g.Count == 0) return;
            var batch = g.Batch;
            var mesh = batch.Part.Mesh;
            for (int s = 0; s < batch.Rp.Length; s++)
            {
                if (!batch.HasMat[s]) continue;
                var rp = batch.Rp[s];
                rp.worldBounds = g.Bounds;
                bool ownMotion = batch.OwnMotion[s] && g.MV != null;
                for (int start = 0; start < g.Count; start += MaxPerCall)
                {
                    int n = Mathf.Min(MaxPerCall, g.Count - start);
                    if (ownMotion) Graphics.RenderMeshInstanced(rp, mesh, s, g.MV, n, start);
                    else Graphics.RenderMeshInstanced(rp, mesh, s, g.M, n, start);
                }
            }
        }
    }
}
