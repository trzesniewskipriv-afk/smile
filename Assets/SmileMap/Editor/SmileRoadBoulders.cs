#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SmileMap.EditorTools
{
    /// <summary>
    /// Places Rocks and Boulders 2 prefabs as real GameObjects along the map1 -> map2 mountain road valley
    /// (connector tiles Terrain_3_-1, 4_-1, 3_-2, 4_-2). Each rock is tilted to the averaged slope normal
    /// and sunk until its open bottom edge and its lowest band of vertices are under the terrain everywhere,
    /// so no hollow underside shows from any angle. Undo: Tools > Smile Map > Road Boulders > Remove.
    /// </summary>
    public static class SmileRoadBoulders
    {
        private const string ParentPath = "SmileMap/TarmacNetwork/MountainRoad";
        private const string GroupName = "RoadBoulders";
        private const string PrefabDir = "Assets/Rocks and Boulders 2/Rocks/Prefabs/";
        private const string LogPath = "Assets/SmileMap/Backups/RoadRocks_20261214/placed_road_boulders.txt";
        private static readonly string[] Tiles = { "Terrain_3_-1", "Terrain_4_-1", "Terrain_3_-2", "Terrain_4_-2" };

        // Big ones first (the big ones come first, especially).
        private static readonly (string name, float weight, float sMin, float sMax)[] Big =
        {
            ("Rock2", 0.14f, 0.9f, 1.4f), ("Rock5A", 0.16f, 1.0f, 1.6f), ("Rock1A", 0.22f, 1.3f, 2.2f),
            ("Rock3", 0.22f, 1.4f, 2.3f), ("Rock6A", 0.14f, 1.2f, 2.0f), ("Rock4A", 0.12f, 1.8f, 2.8f),
        };
        private static readonly string[] Small = { "Rock4B", "Rock5B", "Rock6B", "Rock6C", "Rock1B", "Rock1C", "Rock1D", "Rock4A" };

        private const float RoadClear = 25f;     // keep the 25 m street strip clear
        private const float BandMax = 170f;      // how far from the road to place
        private const float Spacing = 58f;       // jittered grid cell for big rocks
        private const float MaxSlope = 55f;
        private const float Bury = 0.35f;        // how deep the critical vertices go under ground
        private const float MaxSinkFrac = 0.42f; // reject spots that would swallow more than this of the rock
        private const float Grid = 4f;
        public static int Attempts = 6;

        private class RockShape
        {
            public GameObject Prefab; public Vector3 RootScale;
            public Vector3[] Critical; public Vector3[] All; public float MinY, MaxY, Radius;
        }

        private static float _x0 = 3072f, _z0 = -2048f; private const int N = 512;
        private static float[] _roadDist, _bgTop; private static List<Terrain> _terrains;
        private static HashSet<int> _blocked;

        [MenuItem("Tools/Smile Map/Road Boulders/Place")]
        public static void Place()
        {
            var parent = GameObject.Find(ParentPath);
            if (parent == null) { Debug.LogError("[RoadBoulders] " + ParentPath + " not found"); return; }
            var old = parent.transform.Find(GroupName);
            if (old != null) Undo.DestroyObjectImmediate(old.gameObject);

            Reasons.Clear();
            _terrains = Tiles.Select(t => GameObject.Find("SmileMap/Terrain/" + t)?.GetComponent<Terrain>()).Where(t => t != null).ToList();
            BuildRoadDistance(); BuildBgSurface(); BuildBlocked();

            var group = new GameObject(GroupName);
            Undo.RegisterCreatedObjectUndo(group, "Place road boulders");
            group.transform.SetParent(parent.transform, false);

            var shapes = new Dictionary<string, RockShape>();
            RockShape Shape(string n) { if (!shapes.TryGetValue(n, out var s)) shapes[n] = s = LoadShape(n); return s; }

            var rnd = new System.Random(20261214);
            var placed = new List<(Vector3 p, float r)>();
            var log = new StringBuilder("name|prefab|position|rotation|scale|sink\n");
            int big = 0, small = 0, rejected = 0;
            float total = Big.Sum(b => b.weight);

            for (float gz = _z0; gz < _z0 + N * Grid; gz += Spacing)
            for (float gx = _x0; gx < _x0 + N * Grid; gx += Spacing)
            {
                Vector3 c = default, pos = default; Quaternion rot = default; float sink = 0, s = 1; RockShape shape = null; var def = Big[0];
                bool fit = false;
                for (int attempt = 0; attempt < Attempts && !fit; attempt++)
                {
                    c = new Vector3(gx + (float)rnd.NextDouble() * Spacing, 0, gz + (float)rnd.NextDouble() * Spacing);
                    float pick = (float)rnd.NextDouble() * total; def = Big[0];
                    foreach (var b in Big) { if (pick < b.weight) { def = b; break; } pick -= b.weight; }
                    shape = Shape(def.name);
                    s = Mathf.Lerp(def.sMin, def.sMax, (float)rnd.NextDouble());
                    fit = TryFit(shape, c, s, rnd, placed, 0f, out pos, out rot, out sink);
                }
                if (!fit) { rejected++; continue; }
                var go = Spawn(shape, group.transform, pos, rot, s, "Boulder_" + def.name + "_" + big);
                placed.Add((pos, shape.Radius * s * shape.RootScale.x));
                log.AppendLine(go.name + "|" + def.name + "|" + V(pos) + "|" + V(rot.eulerAngles) + "|" + s.ToString("F2") + "|" + sink.ToString("F2"));
                big++;

                // 1-4 smaller rocks hugging the big one, mostly downhill, so it reads as a natural pile
                int kids = rnd.Next(0, 4); float br = shape.Radius * s * shape.RootScale.x;
                for (int k = 0; k < kids; k++)
                {
                    var sn = Small[rnd.Next(Small.Length)]; var ss = Shape(sn);
                    float sc = Mathf.Lerp(0.8f, 1.6f, (float)rnd.NextDouble());
                    float ang = (float)rnd.NextDouble() * Mathf.PI * 2f; float d = br * 0.85f + ss.Radius * sc + (float)rnd.NextDouble() * 3f;
                    var kc = pos + new Vector3(Mathf.Cos(ang) * d, 0, Mathf.Sin(ang) * d);
                    if (!TryFit(ss, kc, sc, rnd, placed, 1f, out var kp, out var kr, out var ks)) continue;
                    var kg = Spawn(ss, group.transform, kp, kr, sc, "Boulder_" + sn + "_" + big + "_" + k);
                    placed.Add((kp, ss.Radius * sc * ss.RootScale.x * 0.6f));
                    log.AppendLine(kg.name + "|" + sn + "|" + V(kp) + "|" + V(kr.eulerAngles) + "|" + sc.ToString("F2") + "|" + ks.ToString("F2"));
                    small++;
                }
            }

            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(LogPath));
            System.IO.File.WriteAllText(LogPath, "# Road valley boulders. Undo: Tools > Smile Map > Road Boulders > Remove (deletes " + ParentPath + "/" + GroupName + ")\n" + log);
            AssetDatabase.ImportAsset(LogPath);
            string check = VerifyAndFix(group.transform);
            EditorSceneManager.MarkSceneDirty(group.scene);
            Debug.Log($"[RoadBoulders] placed {big} big + {small} small rocks ({rejected} spots rejected); {check}");
        }

        /// <summary>
        /// Second opinion with real physics: temporary MeshColliders on the background mountains, raycast under every
        /// open-edge / bottom vertex. Any rock whose underside is less than 0.15 m under the ground gets sunk deeper,
        /// or deleted if that would bury too much of it.
        /// </summary>
        [MenuItem("Tools/Smile Map/Road Boulders/Verify (no gaps)")]
        public static void VerifyMenu()
        {
            var g = GameObject.Find(ParentPath + "/" + GroupName);
            if (g != null) Debug.Log("[RoadBoulders] " + VerifyAndFix(g.transform));
        }

        private static string VerifyAndFix(Transform group)
        {
            var bg = GameObject.Find("SmileMap/BackgroundMountains");
            var temp = new List<MeshCollider>();
            if (bg != null)
                foreach (var mf in bg.GetComponentsInChildren<MeshFilter>())
                {
                    var r = mf.GetComponent<Renderer>(); if (r == null || !r.enabled || mf.GetComponent<Collider>() != null) continue;
                    var b = r.bounds; if (b.max.x < _x0 - 50 || b.min.x > _x0 + NS + 50 || b.max.z < _z0 - 50 || b.min.z > _z0 + NS + 50) continue;
                    var mc = mf.gameObject.AddComponent<MeshCollider>(); mc.sharedMesh = mf.sharedMesh; temp.Add(mc);
                }
            var ground = new HashSet<Collider>(temp);
            foreach (var t in Terrain.activeTerrains) { var tc = t.GetComponent<TerrainCollider>(); if (tc != null) ground.Add(tc); }
            Physics.SyncTransforms();
            var cache = new Dictionary<Mesh, Vector3[]>(); var hits = new RaycastHit[32];
            int bad = 0, sunk = 0; var remove = new List<GameObject>();
            try
            {
                foreach (Transform rock in group)
                {
                    float maxGap = float.MinValue;
                    foreach (var mf in rock.GetComponentsInChildren<MeshFilter>())
                    {
                        if (!cache.TryGetValue(mf.sharedMesh, out var crit)) cache[mf.sharedMesh] = crit = CriticalLocal(mf.sharedMesh);
                        var M = mf.transform.localToWorldMatrix;
                        foreach (var lv in crit)
                        {
                            var w = M.MultiplyPoint3x4(lv);
                            int n = Physics.RaycastNonAlloc(new Ray(w + Vector3.up * 300f, Vector3.down), hits, 1000f, ~0, QueryTriggerInteraction.Ignore);
                            float top = float.MinValue;
                            for (int i = 0; i < n; i++) if (ground.Contains(hits[i].collider) && hits[i].point.y > top) top = hits[i].point.y;
                            if (top > float.MinValue) maxGap = Mathf.Max(maxGap, w.y - top);
                        }
                    }
                    if (maxGap <= -0.15f) continue;
                    bad++;
                    float need = maxGap + Bury; var rb = rock.GetComponentInChildren<Renderer>().bounds;
                    if (need < 0.3f * rb.size.y) { rock.position -= Vector3.up * need; sunk++; } else remove.Add(rock.gameObject);
                }
            }
            finally { foreach (var mc in temp) Object.DestroyImmediate(mc); }
            foreach (var r in remove) Undo.DestroyObjectImmediate(r);
            return $"verify: {bad} needed fixing, {sunk} sunk deeper, {remove.Count} removed";
        }

        private static Vector3[] CriticalLocal(Mesh m)
        {
            var v = m.vertices; var t = m.triangles; var key = new int[v.Length]; var map = new Dictionary<Vector3Int, int>();
            for (int i = 0; i < v.Length; i++) { var k = Vector3Int.RoundToInt(v[i] * 1000); if (!map.TryGetValue(k, out var id)) { id = map.Count; map[k] = id; } key[i] = id; }
            var ec = new Dictionary<long, int>();
            for (int i = 0; i < t.Length; i += 3) for (int j = 0; j < 3; j++) { int a = key[t[i + j]], b = key[t[i + (j + 1) % 3]]; long e = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a; ec[e] = ec.TryGetValue(e, out var c) ? c + 1 : 1; }
            var open = new HashSet<int>(); foreach (var kv in ec) if (kv.Value == 1) { open.Add((int)(kv.Key >> 32)); open.Add((int)(kv.Key & 0xffffffff)); }
            float mn = v.Min(x => x.y), mx = v.Max(x => x.y);
            var l = new List<Vector3>(); for (int i = 0; i < v.Length; i++) if (open.Contains(key[i]) || v[i].y < mn + 0.22f * (mx - mn)) l.Add(v[i]);
            return l.Distinct().ToArray();
        }

        [MenuItem("Tools/Smile Map/Road Boulders/Remove")]
        public static void Remove()
        {
            var g = GameObject.Find(ParentPath + "/" + GroupName);
            if (g == null) { Debug.Log("[RoadBoulders] nothing to remove"); return; }
            var scene = g.scene; Undo.DestroyObjectImmediate(g); EditorSceneManager.MarkSceneDirty(scene);
        }

        private static string V(Vector3 v) => v.x.ToString("F2") + "," + v.y.ToString("F2") + "," + v.z.ToString("F2");

        private static GameObject Spawn(RockShape sh, Transform parent, Vector3 pos, Quaternion rot, float s, string name)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(sh.Prefab, parent);
            go.name = name; go.transform.SetPositionAndRotation(pos, rot); go.transform.localScale = sh.RootScale * s;
            return go;
        }

        private static RockShape LoadShape(string n)
        {
            var pf = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabDir + n + ".prefab");
            var sh = new RockShape { Prefab = pf, RootScale = pf.transform.localScale };
            var inv = pf.transform.worldToLocalMatrix; var all = new List<Vector3>(); var crit = new List<Vector3>();
            foreach (var mf in pf.GetComponentsInChildren<MeshFilter>())
            {
                var m = mf.sharedMesh; if (m == null) continue;
                var M = inv * mf.transform.localToWorldMatrix; var v = m.vertices; var t = m.triangles;
                var key = new int[v.Length]; var map = new Dictionary<Vector3Int, int>();
                for (int i = 0; i < v.Length; i++) { var k = Vector3Int.RoundToInt(v[i] * 1000); if (!map.TryGetValue(k, out var id)) { id = map.Count; map[k] = id; } key[i] = id; }
                var ec = new Dictionary<long, int>();
                for (int i = 0; i < t.Length; i += 3) for (int j = 0; j < 3; j++) { int a = key[t[i + j]], b = key[t[i + (j + 1) % 3]]; long e = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a; ec[e] = ec.TryGetValue(e, out var c) ? c + 1 : 1; }
                var open = new HashSet<int>(); foreach (var kv in ec) if (kv.Value == 1) { open.Add((int)(kv.Key >> 32)); open.Add((int)(kv.Key & 0xffffffff)); }
                for (int i = 0; i < v.Length; i++) { var w = M.MultiplyPoint3x4(v[i]); all.Add(w); if (open.Contains(key[i])) crit.Add(w); }
            }
            sh.All = all.ToArray(); sh.MinY = all.Min(p => p.y); sh.MaxY = all.Max(p => p.y);
            float band = sh.MinY + 0.22f * (sh.MaxY - sh.MinY);
            crit.AddRange(all.Where(p => p.y < band)); sh.Critical = crit.Distinct().ToArray();
            sh.Radius = all.Max(p => new Vector2(p.x, p.z).magnitude);
            return sh;
        }

        private static bool TryFit(RockShape sh, Vector3 c, float s, System.Random rnd, List<(Vector3 p, float r)> placed, float overlapSlack,
            out Vector3 pos, out Quaternion rot, out float sink)
        {
            pos = default; rot = default; sink = 0;
            float r = sh.Radius * s * sh.RootScale.x;
            if (!Height(c, out var h0)) return Fail("offTerrain");
            int ci = Cell(c); if (ci < 0) return Fail("offTerrain");
            float rd = _roadDist[ci]; if (rd < RoadClear + r) return Fail("nearRoad"); if (rd > BandMax) return Fail("farRoad");
            foreach (var q in placed) if ((new Vector2(q.p.x - c.x, q.p.z - c.z)).magnitude < q.r + r * (overlapSlack > 0 ? 0.6f : 1f)) return Fail("overlap");

            // footprint: terrain everywhere, no background mountain mesh on top, no tree/road prop
            Vector3 nSum = Vector3.zero;
            for (int a = 0; a < 12; a++) for (float f = 0f; f <= 1.01f; f += 0.5f)
            {
                var p = c + new Vector3(Mathf.Cos(a * Mathf.PI / 6) * r * f, 0, Mathf.Sin(a * Mathf.PI / 6) * r * f);
                if (!Height(p, out var hp, out var n)) return Fail("offTerrain");
                int pi = Cell(p); if (pi < 0) return Fail("offTerrain");
                if (_roadDist[pi] < RoadClear) return Fail("nearRoad");
                if (f < 0.9f && _blocked.Contains(pi)) return Fail("treeOrProp");
                nSum += n;
            }
            var normal = nSum.normalized; float slope = Vector3.Angle(normal, Vector3.up);
            if (slope > MaxSlope) return Fail("tooSteep");
            // flat/rounded rocks follow the slope; tall spires (Rock2, Rock5A) stay closer to upright like real rock towers
            bool tall = (sh.MaxY - sh.MinY) > sh.Radius * 1.4f;
            var up = Vector3.Slerp(Vector3.up, normal, tall ? 0.35f : 0.85f);

            float best = float.MaxValue; float height = (sh.MaxY - sh.MinY) * s * sh.RootScale.y;
            for (int tries = 0; tries < 8; tries++)
            {
                var q = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.AngleAxis((float)rnd.NextDouble() * 360f, Vector3.up);
                var p0 = new Vector3(c.x, h0, c.z);
                var M = Matrix4x4.TRS(p0, q, sh.RootScale * s);
                float need = float.MinValue; bool ok = true;
                foreach (var v in sh.Critical)
                {
                    var w = M.MultiplyPoint3x4(v);
                    if (!Height(w, out var hw)) { ok = false; break; }
                    need = Mathf.Max(need, w.y - hw + Bury);
                }
                if (!ok) continue;
                if (need < best) { best = need; pos = p0 - Vector3.up * need; rot = q; }
            }
            if (best == float.MaxValue) return Fail("offTerrain");
            if (best > MaxSinkFrac * height) return Fail("tooDeepSink");
            sink = best;
            return true;
        }

        public static readonly Dictionary<string, int> Reasons = new Dictionary<string, int>();
        private static bool Fail(string why) { Reasons[why] = Reasons.TryGetValue(why, out var n) ? n + 1 : 1; return false; }

        private static int Cell(Vector3 p)
        {
            int x = (int)((p.x - _x0) / Grid), z = (int)((p.z - _z0) / Grid);
            return x < 0 || z < 0 || x >= N || z >= N ? -1 : z * N + x;
        }

        private static bool Height(Vector3 p, out float h) => Height(p, out h, out _);
        // Visible ground = the higher of the terrain and the background mountain mesh surface at that spot.
        private static bool Height(Vector3 p, out float h, out Vector3 n)
        {
            n = Vector3.up;
            if (!RawHeight(p.x, p.z, out h)) return false;
            const float e = 1.5f;
            if (RawHeight(p.x + e, p.z, out var hx1) && RawHeight(p.x - e, p.z, out var hx0) && RawHeight(p.x, p.z + e, out var hz1) && RawHeight(p.x, p.z - e, out var hz0))
                n = new Vector3(hx0 - hx1, 2f * e, hz0 - hz1).normalized;
            return true;
        }

        private static bool RawHeight(float x, float z, out float h)
        {
            h = float.MinValue; bool any = false;
            foreach (var t in _terrains)
            {
                var tp = t.transform.position; var sz = t.terrainData.size;
                if (x < tp.x || z < tp.z || x >= tp.x + sz.x || z >= tp.z + sz.z) continue;
                h = t.SampleHeight(new Vector3(x, 0, z)) + tp.y; any = true; break;
            }
            int ix = Mathf.FloorToInt(x - _x0), iz = Mathf.FloorToInt(z - _z0);
            if (ix >= 0 && iz >= 0 && ix < NS - 1 && iz < NS - 1)
            {
                float fx = x - _x0 - ix, fz = z - _z0 - iz;
                float a = _surf[iz * NS + ix], b = _surf[iz * NS + ix + 1], c = _surf[(iz + 1) * NS + ix], d = _surf[(iz + 1) * NS + ix + 1];
                if (!float.IsNaN(a) && !float.IsNaN(b) && !float.IsNaN(c) && !float.IsNaN(d))
                {
                    float m = Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fz);
                    if (m > h) { h = m; any = true; }
                }
                else if (any && (!float.IsNaN(a) && a > h || !float.IsNaN(b) && b > h || !float.IsNaN(c) && c > h || !float.IsNaN(d) && d > h))
                    return false; // ragged mesh edge sticking out of the terrain: skip, can't tell the surface
            }
            return any;
        }

        private const int NS = 2048; // 1 m raster of the background mountain mesh top surface
        private static float[] _surf;
        private static void BuildBgSurface()
        {
            _surf = new float[NS * NS]; for (int i = 0; i < _surf.Length; i++) _surf[i] = float.NaN;
            var bg = GameObject.Find("SmileMap/BackgroundMountains"); if (bg == null) return;
            float x1 = _x0 + NS, z1 = _z0 + NS;
            foreach (var mf in bg.GetComponentsInChildren<MeshFilter>())
            {
                var m = mf.sharedMesh; var rr = mf.GetComponent<Renderer>(); if (m == null || rr == null || !rr.enabled || !mf.gameObject.activeInHierarchy) continue;
                var b = rr.bounds; if (b.max.x < _x0 || b.min.x > x1 || b.max.z < _z0 || b.min.z > z1) continue;
                var M = mf.transform.localToWorldMatrix; var vs = m.vertices; var w = new Vector3[vs.Length];
                for (int i = 0; i < vs.Length; i++) w[i] = M.MultiplyPoint3x4(vs[i]);
                var tr = m.triangles;
                for (int t = 0; t < tr.Length; t += 3)
                {
                    var A = w[tr[t]]; var B = w[tr[t + 1]]; var C = w[tr[t + 2]];
                    float den = (B.z - C.z) * (A.x - C.x) + (C.x - B.x) * (A.z - C.z); if (Mathf.Abs(den) < 1e-6f) continue;
                    int ix0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(A.x, Mathf.Min(B.x, C.x)) - _x0)), ix1 = Mathf.Min(NS - 1, Mathf.CeilToInt(Mathf.Max(A.x, Mathf.Max(B.x, C.x)) - _x0));
                    int iz0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(A.z, Mathf.Min(B.z, C.z)) - _z0)), iz1 = Mathf.Min(NS - 1, Mathf.CeilToInt(Mathf.Max(A.z, Mathf.Max(B.z, C.z)) - _z0));
                    for (int z = iz0; z <= iz1; z++) for (int x = ix0; x <= ix1; x++)
                    {
                        float px = _x0 + x, pz = _z0 + z;
                        float l1 = ((B.z - C.z) * (px - C.x) + (C.x - B.x) * (pz - C.z)) / den;
                        float l2 = ((C.z - A.z) * (px - C.x) + (A.x - C.x) * (pz - C.z)) / den;
                        float l3 = 1f - l1 - l2; if (l1 < -1e-4f || l2 < -1e-4f || l3 < -1e-4f) continue;
                        float y = l1 * A.y + l2 * B.y + l3 * C.y; int i = z * NS + x;
                        if (float.IsNaN(_surf[i]) || y > _surf[i]) _surf[i] = y;
                    }
                }
            }
        }

        private static void BuildRoadDistance()
        {
            _roadDist = new float[N * N]; for (int i = 0; i < _roadDist.Length; i++) _roadDist[i] = 1e9f;
            var road = GameObject.Find(ParentPath + "/Tarmac_Mountain");
            var M = road.transform.localToWorldMatrix; var occ = new HashSet<int>();
            foreach (var v in road.GetComponent<MeshFilter>().sharedMesh.vertices) { int c = Cell(M.MultiplyPoint3x4(v)); if (c >= 0) occ.Add(c); }
            int R = (int)(BandMax / Grid) + 2;
            foreach (var o in occ)
            {
                int ox = o % N, oz = o / N;
                for (int dz = -R; dz <= R; dz++) { int z = oz + dz; if (z < 0 || z >= N) continue;
                    for (int dx = -R; dx <= R; dx++) { int x = ox + dx; if (x < 0 || x >= N) continue;
                        float d = Mathf.Sqrt(dx * dx + dz * dz) * Grid; int i = z * N + x; if (d < _roadDist[i]) _roadDist[i] = d; } }
            }
        }

        private static void BuildBgTop()
        {
            _bgTop = new float[N * N]; for (int i = 0; i < _bgTop.Length; i++) _bgTop[i] = -1e9f;
            var bg = GameObject.Find("SmileMap/BackgroundMountains"); if (bg == null) return;
            float x1 = _x0 + N * Grid, z1 = _z0 + N * Grid;
            foreach (var mf in bg.GetComponentsInChildren<MeshFilter>())
            {
                var m = mf.sharedMesh; var rr = mf.GetComponent<Renderer>(); if (m == null || rr == null) continue;
                var b = rr.bounds; if (b.max.x < _x0 || b.min.x > x1 || b.max.z < _z0 || b.min.z > z1) continue;
                var M = mf.transform.localToWorldMatrix; var vs = m.vertices; var w = new Vector3[vs.Length];
                for (int i = 0; i < vs.Length; i++) w[i] = M.MultiplyPoint3x4(vs[i]);
                var tr = m.triangles;
                for (int t = 0; t < tr.Length; t += 3)
                {
                    var a = w[tr[t]]; var c = w[tr[t + 1]]; var d = w[tr[t + 2]];
                    float my = Mathf.Max(a.y, Mathf.Max(c.y, d.y));
                    int ix0 = Mathf.Max(0, (int)((Mathf.Min(a.x, Mathf.Min(c.x, d.x)) - _x0) / Grid) - 1), ix1 = Mathf.Min(N - 1, (int)((Mathf.Max(a.x, Mathf.Max(c.x, d.x)) - _x0) / Grid) + 1);
                    int iz0 = Mathf.Max(0, (int)((Mathf.Min(a.z, Mathf.Min(c.z, d.z)) - _z0) / Grid) - 1), iz1 = Mathf.Min(N - 1, (int)((Mathf.Max(a.z, Mathf.Max(c.z, d.z)) - _z0) / Grid) + 1);
                    for (int z = iz0; z <= iz1; z++) for (int x = ix0; x <= ix1; x++) if (my > _bgTop[z * N + x]) _bgTop[z * N + x] = my;
                }
            }
        }

        // cells with a terrain tree (pines, remaining terrain rocks) or a road prop (power line, rockfall)
        private static void BuildBlocked()
        {
            _blocked = new HashSet<int>();
            foreach (var t in _terrains)
            {
                var d = t.terrainData; var tp = t.transform.position;
                foreach (var ti in d.treeInstances) { var p = Vector3.Scale(ti.position, d.size) + tp; int c = Cell(p); if (c >= 0) _blocked.Add(c); }
            }
            var mr = GameObject.Find(ParentPath);
            foreach (var r in mr.GetComponentsInChildren<Renderer>())
            {
                if (r.name == "Tarmac_Mountain" || r.transform.IsChildOf(mr.transform.Find(GroupName) ?? mr.transform.Find("Tarmac_Mountain"))) continue;
                var b = r.bounds; if (b.size.x > 60 || b.size.z > 60) continue;
                for (float x = b.min.x - 2; x <= b.max.x + 2; x += Grid) for (float z = b.min.z - 2; z <= b.max.z + 2; z += Grid) { int c = Cell(new Vector3(x, 0, z)); if (c >= 0) _blocked.Add(c); }
            }
        }
    }
}
#endif
