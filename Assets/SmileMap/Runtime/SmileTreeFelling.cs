using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace SmileMapRuntime
{
    /// <summary>
    /// Knocks over terrain trees. Terrain trees are just positions drawn in bulk, so a tree that gets hit is hidden on the
    /// terrain (scaled to 0, its index stays the same) and swapped for a real copy of its prefab with physics that topples
    /// away from whatever hit it (<see cref="SmileFallingTree"/>). Bushes / plants are simply crushed flat; rocks, stumps and
    /// logs are left alone.
    ///  - Cheap: trees are sorted into a 16 m grid per terrain tile (built the first time something smashes near that tile),
    ///    so a query only looks at a few cells. At most a few swaps per frame and a cap on trees falling at once.
    ///  - Editor safe: terrain changes in Play mode would stick to the TerrainData asset, so every touched tree is remembered
    ///    and put back when Play mode ends (and when the scene unloads).
    ///  - Saved: felled / crushed trees (and where the felled ones came to rest) go into the save via SaveSystem.
    /// Call <see cref="Smash"/> from anything heavy (Alex's mech does). Created automatically, no scene setup needed.
    /// Sounds: Resources/SmileTrees (Crack_*, Fall_*, Crash_*, Rustle_*).
    /// </summary>
    public class SmileTreeFelling : MonoBehaviour
    {
        public enum Kind : byte { Ignore, Crush, Fell }

        const float CellSize = 16f;
        const int MaxSwapsPerFrame = 3;
        const int MaxFalling = 14;
        const float FellMinHeight = 3f;

        /// <summary>A tree went down: (position, height, felled = true / crushed = false).</summary>
        public static event System.Action<Vector3, float, bool> TreeDown;

        static SmileTreeFelling s_instance;
        static bool s_quitting;

        // ------------------------------------------------------------------ prototypes
        class Proto { public Kind kind; public float height, trunk; public GameObject prefab; }
        static readonly Dictionary<GameObject, Proto> s_protoCache = new Dictionary<GameObject, Proto>();

        static readonly string[] IgnoreWords = { "rock", "stone", "boulder", "cliff", "slope", "stump", "root", "log", "pile", "branch", "wood_" };
        static readonly string[] CrushWords = { "plant", "bush", "grass", "fern", "reed", "weed", "veg", "dandelion", "boxwood", "rhododendron" };
        static readonly string[] TreeWords = { "tree", "pine", "oak", "birch", "sakura", "bamboo", "plane", "hazel" };

        static Proto Classify(GameObject pf)
        {
            if (!pf) return new Proto { kind = Kind.Ignore };
            if (s_protoCache.TryGetValue(pf, out var p)) return p;
            p = new Proto { prefab = pf };
            string n = pf.name.ToLowerInvariant();
            bool ignore = false;
            foreach (var w in IgnoreWords) if (n.Contains(w)) { ignore = true; break; }
            // size from the first LOD (or every renderer), relative to the prefab's pivot = the tree's base
            Renderer[] rs = null;
            var lod = pf.GetComponent<LODGroup>();
            if (lod && lod.lodCount > 0) rs = lod.GetLODs()[0].renderers;
            if (rs == null || rs.Length == 0) rs = pf.GetComponentsInChildren<Renderer>(true);
            float top = 0f; bool any = false;
            foreach (var r in rs) { if (!r) continue; top = any ? Mathf.Max(top, r.bounds.max.y) : r.bounds.max.y; any = true; }
            p.height = any ? top - pf.transform.position.y : 0f;
            var cap = pf.GetComponentInChildren<CapsuleCollider>(true);
            p.trunk = cap ? cap.radius * pf.transform.lossyScale.x : Mathf.Clamp(p.height * 0.02f, 0.12f, 0.6f);
            bool treeLike = false;
            foreach (var w in TreeWords) if (n.Contains(w)) { treeLike = true; break; }
            bool hasCol = pf.GetComponentInChildren<Collider>(true);
            bool plant = false;   // "pine_plant", "ShrubBush"...: always squashed, never felled
            foreach (var w in CrushWords) if (n.Contains(w)) { plant = true; break; }
            if (ignore || !any) p.kind = Kind.Ignore;
            else if (!plant && p.height >= FellMinHeight && (hasCol || treeLike)) p.kind = Kind.Fell;
            else p.kind = Kind.Crush;
            s_protoCache[pf] = p;
            return p;
        }

        // ------------------------------------------------------------------ per-terrain grid
        class Grid
        {
            public Terrain terrain;
            public TerrainData data;
            public Vector3 origin, size;
            public int cells;
            public List<int>[] buckets;
            public TreeInstance[] trees;      // snapshot taken when the grid was built
            public bool[] gone;
            public Proto[] protos;
        }

        readonly Dictionary<Terrain, Grid> _grids = new Dictionary<Terrain, Grid>();

        Grid GridFor(Terrain t)
        {
            if (_grids.TryGetValue(t, out var g)) return g;
            var td = t.terrainData;
            g = new Grid { terrain = t, data = td, origin = t.transform.position, size = td.size };
            g.cells = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(g.size.x, g.size.z) / CellSize));
            g.buckets = new List<int>[g.cells * g.cells];
            g.trees = td.treeInstances;
            g.gone = new bool[g.trees.Length];
            var protos = td.treePrototypes;
            g.protos = new Proto[protos.Length];
            for (int i = 0; i < protos.Length; i++) g.protos[i] = Classify(protos[i].prefab);
            for (int i = 0; i < g.trees.Length; i++)
            {
                var ti = g.trees[i];
                if (ti.prototypeIndex < 0 || ti.prototypeIndex >= g.protos.Length) continue;
                if (g.protos[ti.prototypeIndex].kind == Kind.Ignore || ti.heightScale <= 0f) { g.gone[i] = ti.heightScale <= 0f; continue; }
                int cx = Mathf.Clamp((int)(ti.position.x * g.cells), 0, g.cells - 1);
                int cz = Mathf.Clamp((int)(ti.position.z * g.cells), 0, g.cells - 1);
                ref var b = ref g.buckets[cz * g.cells + cx];
                if (b == null) b = new List<int>(16);
                b.Add(i);
            }
            _grids[t] = g;
            return g;
        }

        static Vector3 WorldPos(Grid g, in TreeInstance ti) =>
            g.origin + new Vector3(ti.position.x * g.size.x, ti.position.y * g.size.y, ti.position.z * g.size.z);

        // ------------------------------------------------------------------ editor / scene safety
        // original instances of every tree we touched, per TerrainData (static: Play mode exit restores them)
        static readonly Dictionary<TerrainData, Dictionary<int, TreeInstance>> s_originals = new Dictionary<TerrainData, Dictionary<int, TreeInstance>>();

        static void Remember(TerrainData td, int index, in TreeInstance original)
        {
            if (!s_originals.TryGetValue(td, out var map)) s_originals[td] = map = new Dictionary<int, TreeInstance>();
            if (!map.ContainsKey(index)) map[index] = original;
        }

        /// <summary>Puts every touched tree back (Play mode exit, scene unload).</summary>
        public static void RestoreAll()
        {
            foreach (var kv in s_originals)
            {
                if (!kv.Key) continue;
                foreach (var t in kv.Value) { kv.Key.SetTreeInstance(t.Key, t.Value); SmileMap.SmileTreeRenderer.NotifyTreeChanged(kv.Key, t.Key, t.Value); }
            }
            s_originals.Clear();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { s_instance = null; s_quitting = false; TreeDown = null; s_protoCache.Clear(); s_originals.Clear(); }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void HookSave()
        {
            // the save system clears its events at SubsystemRegistration, so hook in after that
            SmileSurvival.SaveSystem.CapturingWorld -= OnCapture; SmileSurvival.SaveSystem.CapturingWorld += OnCapture;
            SmileSurvival.SaveSystem.AppliedWorld -= OnApplied; SmileSurvival.SaveSystem.AppliedWorld += OnApplied;
            Application.quitting -= OnQuit; Application.quitting += OnQuit;
        }

        static void OnQuit() { s_quitting = true; RestoreAll(); }

#if UNITY_EDITOR
        [InitializeOnLoadMethod]
        static void EditorHook()
        {
            EditorApplication.playModeStateChanged -= OnPlayMode;
            EditorApplication.playModeStateChanged += OnPlayMode;
        }

        static void OnPlayMode(PlayModeStateChange s)
        {
            if (s == PlayModeStateChange.ExitingPlayMode) RestoreAll();   // the forest in the asset stays untouched
        }
#endif

        /// <summary>The manager (made on first use).</summary>
        public static SmileTreeFelling Instance
        {
            get
            {
                if (s_instance || s_quitting || !Application.isPlaying) return s_instance;
                s_instance = new GameObject("_SmileTreeFelling").AddComponent<SmileTreeFelling>();
                return s_instance;
            }
        }

        void OnDestroy()
        {
            if (s_instance == this) s_instance = null;
            RestoreAll();   // scene unload / reload: the next scene starts with a full forest, the save re-applies its stumps
        }

        // ------------------------------------------------------------------ smashing
        struct Hit { public Grid grid; public int index; public Vector3 push; public float strength; }
        readonly Queue<Hit> _queue = new Queue<Hit>();

        /// <summary>
        /// Everything fellable / crushable within <paramref name="radius"/> (flat, metres) of <paramref name="center"/> goes
        /// down, toppling along <paramref name="push"/> (0 = away from the centre). Strength 0..1 = how violently.
        /// Returns how many trees were hit. Cheap enough to call several times a second.
        /// </summary>
        public static int Smash(Vector3 center, float radius, Vector3 push, float strength)
        {
            var m = Instance;
            return m ? m.DoSmash(center, radius, push, Mathf.Clamp01(strength)) : 0;
        }

        int DoSmash(Vector3 c, float radius, Vector3 push, float strength)
        {
            int hits = 0;
            foreach (var t in Terrain.activeTerrains)
            {
                if (!t || !t.terrainData) continue;
                Vector3 o = t.transform.position, s = t.terrainData.size;
                if (c.x + radius < o.x || c.x - radius > o.x + s.x || c.z + radius < o.z || c.z - radius > o.z + s.z) continue;
                var g = GridFor(t);
                float cs = g.size.x / g.cells;
                int x0 = Mathf.Clamp((int)((c.x - radius - 2f - o.x) / cs), 0, g.cells - 1), x1 = Mathf.Clamp((int)((c.x + radius + 2f - o.x) / cs), 0, g.cells - 1);
                int z0 = Mathf.Clamp((int)((c.z - radius - 2f - o.z) / cs), 0, g.cells - 1), z1 = Mathf.Clamp((int)((c.z + radius + 2f - o.z) / cs), 0, g.cells - 1);
                for (int z = z0; z <= z1; z++)
                    for (int x = x0; x <= x1; x++)
                    {
                        var b = g.buckets[z * g.cells + x];
                        if (b == null) continue;
                        for (int k = 0; k < b.Count; k++)
                        {
                            int i = b[k];
                            if (g.gone[i]) continue;
                            ref var ti = ref g.trees[i];
                            var p = g.protos[ti.prototypeIndex];
                            Vector3 wp = WorldPos(g, ti);
                            float dx = wp.x - c.x, dz = wp.z - c.z;
                            float reach = radius + p.trunk * ti.widthScale;
                            if (dx * dx + dz * dz > reach * reach) continue;
                            if (wp.y > c.y + 8f || wp.y < c.y - 12f) continue;      // a tree on a ledge far above / below
                            Vector3 dir = push.sqrMagnitude > 1e-4f ? push : new Vector3(dx, 0f, dz);
                            g.gone[i] = true;
                            _queue.Enqueue(new Hit { grid = g, index = i, push = dir, strength = strength });
                            hits++;
                        }
                    }
            }
            return hits;
        }

        void Update()
        {
            for (int n = 0; n < MaxSwapsPerFrame && _queue.Count > 0; n++) Swap(_queue.Dequeue(), animate: true);
        }

        void Swap(Hit h, bool animate)
        {
            var g = h.grid;
            if (!g.terrain) return;
            var orig = g.trees[h.index];
            var p = g.protos[orig.prototypeIndex];
            Remember(g.data, h.index, orig);
            var hidden = orig; hidden.heightScale = 0f; hidden.widthScale = 0f;
            g.data.SetTreeInstance(h.index, hidden);
            SmileMap.SmileTreeRenderer.NotifyTreeChanged(g.data, h.index, hidden);   // our instanced tree drawer hides it too
            g.gone[h.index] = true;
            _records[Key(g.terrain, h.index)] = $"{g.terrain.name}|{h.index}|{(int)p.kind}";
            Vector3 wp = WorldPos(g, orig);
            float height = p.height * orig.heightScale;

            if (p.kind == Kind.Fell && animate)
            {
                FreeFallingSlot();
                var go = Instantiate(p.prefab, wp, Quaternion.Euler(0f, orig.rotation * Mathf.Rad2Deg, 0f));
                go.name = p.prefab.name + "_Felled";
                go.transform.localScale = Vector3.Scale(p.prefab.transform.localScale, new Vector3(orig.widthScale, orig.heightScale, orig.widthScale));
                var ft = go.AddComponent<SmileFallingTree>();
                ft.Begin(this, Key(g.terrain, h.index), h.push, h.strength, height, p.trunk * orig.widthScale, g.terrain.GetComponent<TerrainCollider>());
            }
            else if (p.kind == Kind.Crush && animate) SmileTreeSounds.Rustle(wp, height);
            TreeDown?.Invoke(wp, height, p.kind == Kind.Fell);
        }

        void FreeFallingSlot()
        {
            if (SmileFallingTree.Active.Count < MaxFalling) return;
            SmileFallingTree.Active[0].Freeze();   // the oldest one settles now: no pile-up of live physics
        }

        // ------------------------------------------------------------------ save / load
        readonly Dictionary<string, string> _records = new Dictionary<string, string>();
        static string Key(Terrain t, int index) => t.name + "|" + index;

        /// <summary>A felled tree came to rest: remember its pose so a loaded game shows the log where it fell.</summary>
        internal void Rested(string key, Transform log)
        {
            if (!_records.TryGetValue(key, out var rec)) return;
            string[] parts = rec.Split('|');
            Vector3 p = log.position; Quaternion q = log.rotation;
            // invariant numbers: a Polish PC writes "1,5" otherwise and the save can't be read back
            _records[key] = System.FormattableString.Invariant($"{parts[0]}|{parts[1]}|{parts[2]}|{p.x:R}|{p.y:R}|{p.z:R}|{q.x:R}|{q.y:R}|{q.z:R}|{q.w:R}");
        }

        static void OnCapture(SmileSurvival.SaveData d)
        {
            if (!s_instance) return;
            d.felledTrees.Clear();
            d.felledTrees.AddRange(s_instance._records.Values);
        }

        static void OnApplied(SmileSurvival.SaveData d)
        {
            if (d.felledTrees == null || d.felledTrees.Count == 0) return;
            var m = Instance;
            if (!m) return;
            var byName = new Dictionary<string, Terrain>();
            foreach (var t in Terrain.activeTerrains) if (t) byName[t.name] = t;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var rec in d.felledTrees)
            {
                string[] s = rec.Split('|');
                if (s.Length < 3 || !byName.TryGetValue(s[0], out var terrain) || !int.TryParse(s[1], out int index)) continue;
                var g = m.GridFor(terrain);
                if (index < 0 || index >= g.trees.Length) continue;
                g.gone[index] = true;
                m.Swap(new Hit { grid = g, index = index }, animate: false);
                m._records[Key(terrain, index)] = rec;
                var p = g.protos[g.trees[index].prototypeIndex];
                if (s.Length >= 10 && p.kind == Kind.Fell && p.prefab)
                {
                    // the log lies where it fell, already at rest
                    var pos = new Vector3(float.Parse(s[3], inv), float.Parse(s[4], inv), float.Parse(s[5], inv));
                    var rot = new Quaternion(float.Parse(s[6], inv), float.Parse(s[7], inv), float.Parse(s[8], inv), float.Parse(s[9], inv));
                    var ti = g.trees[index];
                    var go = Instantiate(p.prefab, pos, rot);
                    go.name = p.prefab.name + "_Felled";
                    go.transform.localScale = Vector3.Scale(p.prefab.transform.localScale, new Vector3(ti.widthScale, ti.heightScale, ti.widthScale));
                }
            }
        }
    }
}
