#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SmileMap.EditorTools
{
    /// <summary>
    /// Dresses the end of the mountain road (Tarmac_Mountain, ends at ~8441,335,-4951) per the drawing (Dec 15 2026):
    /// broken truss bridge leftovers, the FR rockfall at the road end, rocky rockfall spots where he drew circles
    /// (each with a scar up the slope showing where the rocks came from) and, at FRT, the toilet mech squashed
    /// under rocks in toilet mode, letting out soft toots.
    /// Everything goes under SmileMap/TarmacNetwork/MountainRoad/RoadEnd. Menu: Tools > Smile Map > Road End.
    /// Terrain paint/tree edits are on Sample_3_x + EastValley tiles; backups in Assets/SmileMap/Backups/EastValley_20261215.
    /// </summary>
    public static class SmileRoadEndBuilder
    {
        const string ParentPath = "SmileMap/TarmacNetwork/MountainRoad";
        const string RootName = "RoadEnd";
        const string RockDir = "Assets/Rocks and Boulders 2/Rocks/Prefabs/";
        static readonly string[] BigRocks = { "Rock1A", "Rock3", "Rock6A", "Rock4A" };
        static readonly string[] SmallRocks = { "Rock4B", "Rock5B", "Rock6B", "Rock6C", "Rock1B", "Rock1C", "Rock1D" };
        const int LayerPebbles = 3, LayerCliff = 4;

        public static readonly Vector3 RoadEnd = new Vector3(8441f, 335f, -4951f);
        public const float RoadYaw = 219f; // bridge local -X along the road heading at its end
        public static readonly Vector3 FrtSpot = new Vector3(8440f, 0f, -4718f);

        // circles from pic2, raycast from the Scene view camera onto the terrain
        static readonly Vector2[] TopCircles = { new(8463, -5163), new(8440, -5134), new(8413, -5122), new(8461, -5128), new(8442, -5086), new(8405, -5105), new(8478, -5128), new(8438, -5067), new(8459, -5067), new(8438, -5042), new(8414, -5064), new(8470, -5064) };
        static readonly Vector2[] MidCircles = { new(8397, -4746), new(8387, -4743), new(8394, -4740), new(8382, -4734), new(8399, -4736), new(8413, -4739), new(8404, -4731), new(8393, -4729), new(8384, -4725), new(8422, -4728), new(8397, -4726) };
        static readonly Vector2[] BotCircles = { new(8448, -4654), new(8442, -4655), new(8438, -4649), new(8432, -4648), new(8443, -4643), new(8438, -4639), new(8427, -4645), new(8429, -4638), new(8421, -4646) };

        [MenuItem("Tools/Smile Map/Road End/Build All (bridge, rocks, toilet mech)")]
        public static void BuildAllMenu() { Debug.Log(BuildAll()); }

        [MenuItem("Tools/Smile Map/Road End/Remove Objects (terrain paint stays)")]
        public static void RemoveMenu()
        {
            var parent = GameObject.Find(ParentPath);
            var old = parent ? parent.transform.Find(RootName) : null;
            SendUnit42Home(old, true);
            if (old) Undo.DestroyObjectImmediate(old.gameObject);
            Debug.Log("[RoadEnd] objects removed. To undo terrain paint/trees, copy the *_before_eastvalley.asset data back.");
        }

        public static string BuildAll(bool paint = true)
        {
            var parent = GameObject.Find(ParentPath);
            if (!parent) return "[RoadEnd] " + ParentPath + " not found";
            var old = parent.transform.Find(RootName);
            SendUnit42Home(old, false);
            if (old) Undo.DestroyObjectImmediate(old.gameObject);
            var root = new GameObject(RootName);
            Undo.RegisterCreatedObjectUndo(root, "Road End");
            root.transform.SetParent(parent.transform, false);
            _paint = paint;
            var rnd = new System.Random(151226);
            var log = new List<string>();

            log.Add(BuildBridge(root.transform));
            var rocks = new GameObject("Rockfall").transform; rocks.SetParent(root.transform, false);
            int n = 0;
            n += RockCluster(rocks, "FR", new Vector2(8426, -4962), 13f, 7, 16, rnd);
            n += CircleSpots(rocks, "Top", TopCircles, rnd);
            n += CircleSpots(rocks, "Mid", MidCircles, rnd);
            n += CircleSpots(rocks, "Bot", BotCircles, rnd);
            log.Add("rocks " + n);
            int cleared = 0;
            cleared += Scar(rocks, "FR", new Vector2(8426, -4962), 150f, 16f, rnd);
            cleared += Scar(rocks, "Top", Centroid(TopCircles), 130f, 22f, rnd);
            cleared += Scar(rocks, "Mid", Centroid(MidCircles), 120f, 16f, rnd);
            cleared += Scar(rocks, "Bot", Centroid(BotCircles), 110f, 14f, rnd);
            cleared += Scar(rocks, "FRT", new Vector2(FrtSpot.x, FrtSpot.z), 120f, 12f, rnd);
            log.Add("scar trees removed " + cleared);
            log.Add(BuildToiletMech(root.transform, rnd));
            EditorSceneManager.MarkSceneDirty(root.scene);
            foreach (var t in Terrain.activeTerrains) if (_touched.Contains(t)) { EditorUtility.SetDirty(t.terrainData); EditorSceneManager.MarkSceneDirty(t.gameObject.scene); }
            log.Add("terrains touched " + string.Join(",", _touched.Select(t => t.name)));
            _touched.Clear();
            return "[RoadEnd] " + string.Join("; ", log);
        }

        static bool _paint = true;
        static readonly HashSet<Terrain> _touched = new HashSet<Terrain>();
        static Vector2 Centroid(Vector2[] p) { var s = Vector2.zero; foreach (var v in p) s += v; return s / p.Length; }

        // ---------------- ground helpers ----------------
        static Terrain TerrainAt(float x, float z)
        {
            foreach (var t in Terrain.activeTerrains)
            {
                var p = t.transform.position; var s = t.terrainData.size;
                if (x >= p.x && x < p.x + s.x && z >= p.z && z < p.z + s.z) return t;
            }
            return null;
        }
        static Collider _road;
        /// <summary>Top of terrain or road tarmac at (x,z).</summary>
        static float Ground(float x, float z, out Vector3 normal)
        {
            normal = Vector3.up; float best = float.MinValue;
            var t = TerrainAt(x, z);
            if (t)
            {
                best = t.SampleHeight(new Vector3(x, 0, z)) + t.transform.position.y;
                var p = t.transform.position; var s = t.terrainData.size;
                normal = t.terrainData.GetInterpolatedNormal((x - p.x) / s.x, (z - p.z) / s.z);
            }
            if (!_road) { var r = GameObject.Find(ParentPath + "/Tarmac_Mountain"); _road = r ? r.GetComponent<Collider>() : null; }
            if (_road && _road.Raycast(new Ray(new Vector3(x, 2000, z), Vector3.down), out var hit, 4000) && hit.point.y > best)
            { best = hit.point.y; normal = hit.normal; }
            return best == float.MinValue ? 0 : best;
        }

        /// <summary>Spawn a rock, tilt it toward the slope and sink it until its lowest band is under ground (no hollow bottoms).</summary>
        static readonly Dictionary<string, float> _sizes = new Dictionary<string, float>();
        /// <summary>Largest side of the prefab at scale 1 (R&amp;B2 rocks are 2-20 m, so sizes are given in metres).</summary>
        static float PrefabSize(GameObject p)
        {
            if (_sizes.TryGetValue(p.name, out var v)) return v;
            float m = 1f;
            foreach (var mf in p.GetComponentsInChildren<MeshFilter>())
                if (mf.sharedMesh) { var e = Vector3.Scale(mf.sharedMesh.bounds.size, mf.transform.lossyScale); m = Mathf.Max(m, e.x, e.y, e.z); }
            _sizes[p.name] = m; return m;
        }

        static GameObject SpawnRock(Transform parent, string prefab, Vector3 xz, float size, System.Random rnd, string name, float bury = 0.3f)
        {
            var p = AssetDatabase.LoadAssetAtPath<GameObject>(RockDir + prefab + ".prefab");
            if (!p) return null;
            float scale = size / PrefabSize(p);
            var go = (GameObject)PrefabUtility.InstantiatePrefab(p, parent);
            go.name = name;
            float gy = Ground(xz.x, xz.z, out var nrm);
            var up = Vector3.Slerp(Vector3.up, nrm, 0.7f);
            var rot = Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler((float)(rnd.NextDouble() * 24 - 12), (float)(rnd.NextDouble() * 360), (float)(rnd.NextDouble() * 24 - 12));
            go.transform.SetPositionAndRotation(new Vector3(xz.x, gy, xz.z), rot);
            go.transform.localScale = p.transform.localScale * scale;
            SinkToGround(go, bury);
            return go;
        }

        static void SinkToGround(GameObject go, float bury)
        {
            var verts = new List<Vector3>();
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>())
            {
                if (!mf.sharedMesh || mf.name.Contains("LOD1") || mf.name.Contains("LOD2") || mf.name.Contains("LOD3")) continue;
                var m = mf.sharedMesh.vertices; var tr = mf.transform;
                for (int i = 0; i < m.Length; i += Mathf.Max(1, m.Length / 400)) verts.Add(tr.TransformPoint(m[i]));
            }
            if (verts.Count == 0) return;
            float minY = verts.Min(v => v.y), maxY = verts.Max(v => v.y);
            float band = minY + 0.4f * (maxY - minY), drop = float.MinValue;
            foreach (var v in verts)
            {
                if (v.y > band) continue;
                float g = Ground(v.x, v.z, out _);
                drop = Mathf.Max(drop, v.y - (g - bury));
            }
            drop = Mathf.Min(drop, 0.5f * (maxY - minY) + bury); // never swallow most of the rock
            go.transform.position += Vector3.down * drop;
        }

        static int RockCluster(Transform parent, string tag, Vector2 c, float radius, int big, int small, System.Random rnd)
        {
            var g = new GameObject(tag).transform; g.SetParent(parent, false);
            int n = 0;
            for (int i = 0; i < big; i++)
            {
                float a = (float)(rnd.NextDouble() * Mathf.PI * 2), r = radius * Mathf.Sqrt((float)rnd.NextDouble()) * 0.8f;
                var pos = new Vector3(c.x + Mathf.Cos(a) * r, 0, c.y + Mathf.Sin(a) * r);
                if (SpawnRock(g, BigRocks[rnd.Next(BigRocks.Length)], pos, 4.5f + (float)rnd.NextDouble() * 3.5f, rnd, tag + "_Big_" + i)) n++;
            }
            for (int i = 0; i < small; i++)
            {
                float a = (float)(rnd.NextDouble() * Mathf.PI * 2), r = radius * 1.3f * Mathf.Sqrt((float)rnd.NextDouble());
                var pos = new Vector3(c.x + Mathf.Cos(a) * r, 0, c.y + Mathf.Sin(a) * r);
                if (SpawnRock(g, SmallRocks[rnd.Next(SmallRocks.Length)], pos, 1.2f + (float)rnd.NextDouble() * 1.8f, rnd, tag + "_Small_" + i, 0.15f)) n++;
            }
            PaintDisc(c, radius * 1.4f, 0.85f);
            return n;
        }

        static int CircleSpots(Transform parent, string tag, Vector2[] spots, System.Random rnd)
        {
            var g = new GameObject(tag + "Circles").transform; g.SetParent(parent, false);
            int n = 0;
            for (int i = 0; i < spots.Length; i++)
            {
                var c = spots[i];
                if (SpawnRock(g, BigRocks[rnd.Next(BigRocks.Length)], new Vector3(c.x, 0, c.y), 3.5f + (float)rnd.NextDouble() * 3f, rnd, tag + "_" + i + "_Big")) n++;
                int kids = 3 + rnd.Next(4);
                for (int k = 0; k < kids; k++)
                {
                    float a = (float)(rnd.NextDouble() * Mathf.PI * 2), r = 3f + (float)rnd.NextDouble() * 5f;
                    if (SpawnRock(g, SmallRocks[rnd.Next(SmallRocks.Length)], new Vector3(c.x + Mathf.Cos(a) * r, 0, c.y + Mathf.Sin(a) * r), 1.0f + (float)rnd.NextDouble() * 1.6f, rnd, tag + "_" + i + "_" + k, 0.15f)) n++;
                }
                PaintDisc(c, 10f, 0.75f);
            }
            return n;
        }

        /// <summary>
        /// Where the rocks came from: a scar running up the slope from the pile (rock + gravel paint, trees knocked out),
        /// with stragglers along the way and a broken-off outcrop at the top.
        /// </summary>
        static int Scar(Transform parent, string tag, Vector2 start, float length, float width, System.Random rnd)
        {
            var g = new GameObject(tag + "_Scar").transform; g.SetParent(parent, false);
            var p = start; var path = new List<Vector2> { p };
            for (float s = 0; s < length; s += 4f)
            {
                Ground(p.x, p.y, out var n);
                var down = new Vector2(n.x, n.z);
                if (down.sqrMagnitude < 1e-4f) break;
                var upDir = -down.normalized;
                upDir = (upDir + 0.25f * new Vector2(SmileEastValleyBuilder.Noise(p.x / 40f, p.y / 40f), SmileEastValleyBuilder.Noise(p.y / 40f + 7, p.x / 40f))).normalized;
                p += upDir * 4f; path.Add(p);
            }
            int removed = 0;
            for (int i = 0; i < path.Count; i++)
            {
                float t = path.Count > 1 ? i / (float)(path.Count - 1) : 0;
                float w = width * Mathf.Lerp(1.0f, 0.55f, t);
                PaintDisc(path[i], w * 0.5f, Mathf.Lerp(0.8f, 0.95f, t), t > 0.75f ? 0.85f : 0.35f);
                removed += RemoveTrees(path[i], w * 0.45f);
                if (i > 2 && rnd.NextDouble() < 0.3)
                {
                    var off = new Vector2((float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.5f) * w * 0.6f;
                    SpawnRock(g, SmallRocks[rnd.Next(SmallRocks.Length)], new Vector3(path[i].x + off.x, 0, path[i].y + off.y), 1.0f + (float)rnd.NextDouble() * 1.5f, rnd, tag + "_Straggler_" + i, 0.15f);
                }
            }
            // broken outcrop at the top: big rocks half buried, sharp side out
            var top = path[path.Count - 1];
            for (int k = 0; k < 3; k++)
            {
                var off = new Vector2((float)rnd.NextDouble() - 0.5f, (float)rnd.NextDouble() - 0.5f) * width * 0.7f;
                SpawnRock(g, BigRocks[rnd.Next(3)], new Vector3(top.x + off.x, 0, top.y + off.y), 6f + (float)rnd.NextDouble() * 4f, rnd, tag + "_Outcrop_" + k, 1.0f);
            }
            return removed;
        }

        // ---------------- terrain paint / trees ----------------
        static void PaintDisc(Vector2 c, float radius, float strength, float cliffShare = 0.3f)
        {
            if (!_paint) return;
            foreach (var t in Terrain.activeTerrains)
            {
                var td = t.terrainData; var p = t.transform.position; var s = td.size;
                if (c.x + radius < p.x || c.x - radius > p.x + s.x || c.y + radius < p.z || c.y - radius > p.z + s.z) continue;
                var layers = td.terrainLayers;
                if (layers.Length <= LayerCliff || !layers[LayerPebbles].name.Contains("Pebbles") || !layers[LayerCliff].name.Contains("Cliff")) continue;
                int ar = td.alphamapResolution;
                int x0 = Mathf.Clamp(Mathf.FloorToInt((c.x - radius - p.x) / s.x * ar), 0, ar - 1), x1 = Mathf.Clamp(Mathf.CeilToInt((c.x + radius - p.x) / s.x * ar), 0, ar - 1);
                int z0 = Mathf.Clamp(Mathf.FloorToInt((c.y - radius - p.z) / s.z * ar), 0, ar - 1), z1 = Mathf.Clamp(Mathf.CeilToInt((c.y + radius - p.z) / s.z * ar), 0, ar - 1);
                int w = x1 - x0 + 1, h = z1 - z0 + 1; if (w <= 0 || h <= 0) continue;
                var a = td.GetAlphamaps(x0, z0, w, h); int L = a.GetLength(2);
                for (int zi = 0; zi < h; zi++)
                    for (int xi = 0; xi < w; xi++)
                    {
                        float wx = p.x + (x0 + xi + 0.5f) / ar * s.x, wz = p.z + (z0 + zi + 0.5f) / ar * s.z;
                        float d = Vector2.Distance(new Vector2(wx, wz), c) / radius;
                        d += 0.25f * SmileEastValleyBuilder.Noise(wx / 6f, wz / 6f);
                        if (d >= 1f) continue;
                        float k = strength * Mathf.SmoothStep(0, 1, 1 - d);
                        float cl = cliffShare * (0.6f + 0.4f * SmileEastValleyBuilder.Noise(wx / 3f + 5, wz / 3f));
                        for (int l = 0; l < L; l++) a[zi, xi, l] *= 1 - k;
                        a[zi, xi, LayerCliff] += k * cl; a[zi, xi, LayerPebbles] += k * (1 - cl);
                    }
                td.SetAlphamaps(x0, z0, a);
                _touched.Add(t);
            }
        }

        static int RemoveTrees(Vector2 c, float radius)
        {
            if (!_paint) return 0;
            int removed = 0;
            foreach (var t in Terrain.activeTerrains)
            {
                var td = t.terrainData; var p = t.transform.position; var s = td.size;
                if (c.x + radius < p.x || c.x - radius > p.x + s.x || c.y + radius < p.z || c.y - radius > p.z + s.z) continue;
                var trees = td.treeInstances; var keep = new List<TreeInstance>(trees.Length);
                foreach (var ti in trees)
                {
                    var wp = new Vector2(p.x + ti.position.x * s.x, p.z + ti.position.z * s.z);
                    if ((wp - c).sqrMagnitude < radius * radius) { removed++; continue; }
                    keep.Add(ti);
                }
                if (keep.Count != trees.Length) { td.SetTreeInstances(keep.ToArray(), false); _touched.Add(t); }
            }
            return removed;
        }

        // ---------------- bridge ----------------
        static string BuildBridge(Transform root)
        {
            var g = new GameObject("BridgeRuins").transform; g.SetParent(root, false);
            var a = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Flooded_Grounds/Prefabs/Buildings/Bridge/BLD_Bridge_A.prefab");
            var b = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Flooded_Grounds/Prefabs/Buildings/Bridge/BLD_Bridge_B.prefab");
            if (!a || !b) return "bridge prefabs missing";

            // 1) first span snapped at the far end, still hooked to the road end, hanging into the gully
            var s1 = (GameObject)PrefabUtility.InstantiatePrefab(a, g); s1.name = "Bridge_HangingSpan";
            s1.transform.SetPositionAndRotation(RoadEnd + new Vector3(0, -0.6f, 0), Quaternion.Euler(0, RoadYaw, 0) * Quaternion.Euler(-4f, 0, 27f));
            // 2) the next span: fell down into the valley and lies twisted on a gully floor
            var far = RoadEnd + Quaternion.Euler(0, RoadYaw, 0) * new Vector3(-175f, 0, 0);
            float fy = Ground(far.x, far.z, out var fn);
            var s2 = (GameObject)PrefabUtility.InstantiatePrefab(b, g); s2.name = "Bridge_FallenSpan";
            s2.transform.SetPositionAndRotation(new Vector3(far.x, fy - 5f, far.z), Quaternion.FromToRotation(Vector3.up, fn) * Quaternion.Euler(0, RoadYaw + 32f, 0) * Quaternion.Euler(8f, 0, -14f) * Quaternion.Euler(-62f, 0, 0));
            FixBridgeMaterials(s1); FixBridgeMaterials(s2);
            return "bridge spans at " + RoadEnd + " and " + far.ToString("F0");
        }

        /// <summary>The LOD0 material uses Flooded_Grounds/PBR_TopBlend which renders pink in HDRP; use the LOD material (Smile/Surface).</summary>
        static void FixBridgeMaterials(GameObject go)
        {
            Material good = null;
            foreach (var r in go.GetComponentsInChildren<MeshRenderer>(true))
                foreach (var m in r.sharedMaterials) if (m && m.shader.name.StartsWith("Smile")) good = m;
            if (!good) return;
            foreach (var r in go.GetComponentsInChildren<MeshRenderer>(true))
            {
                var ms = r.sharedMaterials;
                for (int i = 0; i < ms.Length; i++) if (!ms[i] || (!ms[i].shader.name.StartsWith("Smile") && !ms[i].shader.name.StartsWith("HDRP"))) ms[i] = good;
                r.sharedMaterials = ms;
            }
        }

        // ---------------- toilet mech (Unit 42 from the farm, with his SmileMind) ----------------
        const string FarmRobotPath = "MadScientistCyberfarm/Farm Residents (AI)/LostRobot_42_Sci-Fi ToiletMech Skin 2";
        const string MechName = "LostRobot_42_Sci-Fi ToiletMech Skin 2";
        const string ClipDir = "Assets/Sci-Fi ToiletMech/Animations/";
        const string ControllerPath = "Assets/SmileMap/Animators/RoadEnd_ToiletMech_Rescue.controller";
        const string FreeControllerPath = "Assets/SmileFarm/Animators/Wander_Sci-Fi_ToiletMech_Skin_2.controller";
        const string AudioDir = "Assets/SmileMap/Audio/RoadEnd/";
        const string MoveLog = "Assets/SmileMap/Backups/EastValley_20261215/unit42_moved_from_farm.txt";

        static AnimationClip Clip(string file)
            => AssetDatabase.LoadAllAssetsAtPath(ClipDir + file).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__"));

        static AnimatorController RescueController()
        {
            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (ctrl) return ctrl;
            if (!AssetDatabase.IsValidFolder("Assets/SmileMap/Animators")) AssetDatabase.CreateFolder("Assets/SmileMap", "Animators");
            ctrl = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            var sm = ctrl.layers[0].stateMachine;
            var toilet = sm.AddState("Toilet_Squashed"); toilet.motion = Clip("Anim_SciFi_ToiletMech@Idle1_Toilet.fbx"); toilet.speed = 0.35f;
            var rise = sm.AddState("Rise"); rise.motion = Clip("Anim_SciFi_ToiletMech@TransitionIdle1ToIdle3.fbx");
            var cheer = sm.AddState("Cheer"); cheer.motion = Clip("Anim_SciFi_ToiletMech@Roar.fbx");
            var idle = sm.AddState("Idle3"); idle.motion = Clip("Anim_SciFi_ToiletMech@Idle3.fbx");
            var t1 = rise.AddTransition(idle); t1.hasExitTime = true; t1.exitTime = 0.98f; t1.duration = 0.15f;
            var t2 = cheer.AddTransition(idle); t2.hasExitTime = true; t2.exitTime = 0.95f; t2.duration = 0.2f;
            sm.defaultState = toilet;
            EditorUtility.SetDirty(ctrl); AssetDatabase.SaveAssets();
            return ctrl;
        }

        static string BuildToiletMech(Transform root, System.Random rnd)
        {
            var g = new GameObject("FRT_SquashedToiletMech").transform; g.SetParent(root, false);
            // the farm's Unit 42 (SFLostRobot + MindRobot). Already moved on an earlier run? then he is somewhere under RoadEnd.
            var robot = GameObject.Find(FarmRobotPath);
            if (!robot) robot = FindAnywhere(MechName);
            if (!robot) return "Unit 42 not found";
            if (robot.transform.parent && robot.transform.parent.name == "Farm Residents (AI)")
            {
                System.IO.File.WriteAllText(MoveLog, "Unit 42 moved from the farm on Dec 15 2026.\nparent: " + FarmRobotPath + "\nposition: " + robot.transform.position.ToString("F3") + "\nrotation: " + robot.transform.eulerAngles.ToString("F3") + "\n");
                AssetDatabase.ImportAsset(MoveLog);
            }
            Undo.SetTransformParent(robot.transform, g, "Move Unit 42");
            Undo.RecordObject(robot.transform, "Move Unit 42");

            var body = robot.GetComponent<SmileFarm.SFLostRobot>();
            var mind = robot.GetComponent<SmileMind.MindRobot>();
            var anim = robot.GetComponentInChildren<Animator>();
            var model = anim ? anim.transform : robot.transform.GetChild(0);

            float gy = Ground(FrtSpot.x, FrtSpot.z, out var n);
            robot.transform.SetPositionAndRotation(new Vector3(FrtSpot.x, gy, FrtSpot.z), Quaternion.Euler(0, 250f, 0));
            // remember how he stands, then knock him over (the model child, so SmileMind's body stays level)
            Undo.RecordObject(model, "Tilt Unit 42");
            // fixed values: on a re-run the model is already knocked over, so never read them back from the scene
            var uprightPos = new Vector3(0f, 0.22f, 0f); var uprightRot = Quaternion.identity;
            var slope = Quaternion.Inverse(robot.transform.rotation) * Quaternion.FromToRotation(Vector3.up, n) * robot.transform.rotation;
            model.localRotation = slope * Quaternion.Euler(14f, 0, -22f) * uprightRot;
            model.localPosition = uprightPos + Vector3.down * 0.25f;

            var rescueCtrl = RescueController();
            if (anim)
            {
                anim.runtimeAnimatorController = rescueCtrl;
                anim.applyRootMotion = false;
                var clip = Clip("Anim_SciFi_ToiletMech@Idle1_Toilet.fbx");
                if (clip) clip.SampleAnimation(model.gameObject, 0f); // toilet pose visible in edit mode too
            }
            if (body) body.enabled = false;
            if (mind) mind.enabled = false;

            var mb = GetBounds(robot);
            // the rocks that got him: one big on his back, two leaning, rubble around
            var squashers = new List<Transform>();
            var r1 = SpawnRock(g, "Rock4A", new Vector3(mb.center.x + 0.5f, 0, mb.center.z - 0.3f), 2.3f, rnd, "Squasher_Big");
            if (r1)
            {
                var rb = GetBounds(r1);
                r1.transform.position += Vector3.up * (mb.center.y + mb.extents.y * 0.25f - rb.min.y);
                squashers.Add(r1.transform);
            }
            var r2 = SpawnRock(g, "Rock1B", new Vector3(mb.center.x - 1.9f, 0, mb.center.z + 0.6f), 1.8f, rnd, "Squasher_Lean_A"); if (r2) squashers.Add(r2.transform);
            var r3 = SpawnRock(g, "Rock6C", new Vector3(mb.center.x + 2.1f, 0, mb.center.z + 1.4f), 1.6f, rnd, "Squasher_Lean_B"); if (r3) squashers.Add(r3.transform);
            for (int i = 0; i < 9; i++)
            {
                float a = (float)(rnd.NextDouble() * Mathf.PI * 2), r = 2.6f + (float)rnd.NextDouble() * 5f;
                SpawnRock(g, SmallRocks[rnd.Next(SmallRocks.Length)], new Vector3(mb.center.x + Mathf.Cos(a) * r, 0, mb.center.z + Mathf.Sin(a) * r), 0.35f + (float)rnd.NextDouble() * 0.6f, rnd, "Rubble_" + i, 0.12f);
            }
            PaintDisc(new Vector2(FrtSpot.x, FrtSpot.z), 9f, 0.8f);

            // soft toots
            var oldVoice = robot.transform.Find("SoftToots"); if (oldVoice) Undo.DestroyObjectImmediate(oldVoice.gameObject);
            var voice = new GameObject("SoftToots"); Undo.RegisterCreatedObjectUndo(voice, "Toots");
            voice.transform.SetParent(robot.transform, false);
            voice.transform.position = mb.center;
            var src = voice.AddComponent<AudioSource>();
            src.playOnAwake = false; src.spatialBlend = 1f;
            var toot = voice.AddComponent<SmileMap.SmileSoftToot>();
            var clips = new[] { "SmileToot_Pfft", "SmileToot_Brrt", "SmileToot_Pweep", "SmileToot_Tiny" }
                .Select(c => AssetDatabase.LoadAssetAtPath<AudioClip>(AudioDir + c + ".wav")).Where(c => c).ToArray();
            var so = new SerializedObject(toot);
            var arr = so.FindProperty("_clips"); arr.arraySize = clips.Length;
            for (int i = 0; i < clips.Length; i++) arr.GetArrayElementAtIndex(i).objectReferenceValue = clips[i];
            so.ApplyModifiedPropertiesWithoutUndo();

            // "[E] Save Him" + the rescue sequence
            var rescue = robot.GetComponent<SmileFarm.SFToiletMechRescue>();
            if (!rescue) rescue = Undo.AddComponent<SmileFarm.SFToiletMechRescue>(robot);
            var actor = robot.GetComponent<SmileQuest.QuestActor>();
            actor.Setup("rescue_unit42", "Him", "Save");
            EditorUtility.SetDirty(actor);
            var rs = new SerializedObject(rescue);
            rs.FindProperty("_body").objectReferenceValue = body;
            rs.FindProperty("_mind").objectReferenceValue = mind;
            rs.FindProperty("_anim").objectReferenceValue = anim;
            rs.FindProperty("_model").objectReferenceValue = model;
            rs.FindProperty("_uprightLocalPos").vector3Value = uprightPos;
            rs.FindProperty("_uprightLocalRot").quaternionValue = uprightRot;
            rs.FindProperty("_rescueController").objectReferenceValue = rescueCtrl;
            rs.FindProperty("_freeController").objectReferenceValue = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(FreeControllerPath);
            rs.FindProperty("_toots").objectReferenceValue = toot;
            var sq = rs.FindProperty("_squashers"); sq.arraySize = squashers.Count;
            for (int i = 0; i < squashers.Count; i++) sq.GetArrayElementAtIndex(i).objectReferenceValue = squashers[i];
            rs.ApplyModifiedPropertiesWithoutUndo();
            EditorSceneManager.MarkSceneDirty(robot.scene);
            return "Unit 42 at " + robot.transform.position.ToString("F1") + " with " + clips.Length + " toots and Save Him";
        }

        /// <summary>Unit 42 lives under RoadEnd now: never delete him with it. Puts him back in the farm group (and spot, if asked).</summary>
        static void SendUnit42Home(Transform oldRoot, bool restoreSpot)
        {
            if (!oldRoot) return;
            var robot = FindAnywhere(MechName);
            if (!robot || !robot.transform.IsChildOf(oldRoot)) return;
            var farm = GameObject.Find("MadScientistCyberfarm/Farm Residents (AI)");
            Undo.SetTransformParent(robot.transform, farm ? farm.transform : null, "Unit 42 home");
            if (!restoreSpot) return;
            var rescue = robot.GetComponent<SmileFarm.SFToiletMechRescue>(); if (rescue) Undo.DestroyObjectImmediate(rescue);
            var actor = robot.GetComponent<SmileQuest.QuestActor>(); if (actor) Undo.DestroyObjectImmediate(actor);
            var voice = robot.transform.Find("SoftToots"); if (voice) Undo.DestroyObjectImmediate(voice.gameObject);
            var body = robot.GetComponent<SmileFarm.SFLostRobot>(); if (body) body.enabled = true;
            var mind = robot.GetComponent<SmileMind.MindRobot>(); if (mind) mind.enabled = true;
            var anim = robot.GetComponentInChildren<Animator>();
            if (anim)
            {
                anim.runtimeAnimatorController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(FreeControllerPath);
                anim.transform.localRotation = Quaternion.identity; anim.transform.localPosition = new Vector3(0f, 0.22f, 0f);
            }
            robot.transform.SetPositionAndRotation(new Vector3(1704f, 125.08f, 1160f), Quaternion.identity);
        }

        static GameObject FindAnywhere(string name)
        {
            foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include))
                if (t.name == name && t.GetComponent<SmileFarm.SFLostRobot>()) return t.gameObject;
            return null;
        }

        [MenuItem("Tools/Smile Map/Road End/Dev: Put Alex next to Unit 42 (Play mode)")]
        static void DevTeleport()
        {
            if (!Application.isPlaying) { Debug.Log("[RoadEnd] enter Play mode first."); return; }
            var r = Object.FindAnyObjectByType<SmileFarm.SFToiletMechRescue>();
            var qm = SmileQuest.QuestManager.Instance;
            var p = qm && qm.Player ? qm.Player.gameObject : GameObject.Find("Player");
            if (!r || !p) { Debug.Log("[RoadEnd] no Unit 42 or no Player."); return; }
            var cc = p.GetComponent<CharacterController>(); if (cc) cc.enabled = false;
            var pos = r.transform.position + r.transform.forward * 2.2f + Vector3.up * 0.3f;
            p.transform.position = pos;
            p.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(r.transform.position - pos, Vector3.up), Vector3.up);
            if (cc) cc.enabled = true;
        }

        static Bounds GetBounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>(); var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }
    }
}
#endif
