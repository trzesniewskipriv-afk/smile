#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SmileMap.EditorTools
{
    /// <summary>
    /// Dresses the lake caves (FloodedCaves + air caves), the waterfall caves and the river cave
    /// with Rocks and Boulders 2 rocks (colliders on, aligned to the surface and sunk until no
    /// underside shows), optional crystals and underwater plants.
    /// Plants only go on floors that are under water or inside tunnels, never on walls.
    /// Everything it makes lives under SmileMap/CaveDressing, so Remove (or deleting that object)
    /// undoes it completely. Nothing existing is modified.
    /// Menu: Tools > Smile Map > Cave Dressing.
    /// </summary>
    public static class SmileCaveDressing
    {
        public const string RootPath = "SmileMap/CaveDressing";
        const string PrefsKey = "SmileCaveDressing.Params";
        const string LogPath = "Assets/SmileMap/Backups/CaveDressing_20261214/cave_dressing_log.txt";

        // ---------------- parameters (overridable through EditorPrefs "key=value;...") ----------------
        public class Params
        {
            public int seed = 14;
            public float rockFloor = 1f / 140f;     // rocks per m2 of open cave floor
            public float rockWall = 1f / 650f;      // rocks per m2 of cave wall
            public float plantWater = 1f / 22f;     // plants per m2 of underwater floor in big chambers
            public float plantTunnel = 1f / 7f;     // plants per m2 of floor inside tunnels (lots)
            public float crystalWall = 1f / 900f;   // crystal clusters per m2 of wall / ceiling
            public float crystalFloor = 1f / 1200f;
            public float tunnelClear = 22f;         // ceiling closer than this = tunnel
            public float bigRockChance = 0.06f;
            public float maxRockFill = 0.3f;        // rock may fill at most this part of the free height
            public float maxSink = 0.5f;            // never bury more than this part of a rock
            public int maxRocks = 9000;
            public int maxPlants = 60000;
            public int maxCrystals = 2500;
            public string only = "";                // comma list of zones to run (Flooded,AirCaves,RiverCave,Waterfall)
            public bool rocks = true, plants = true, crystals = true;

            public static Params Load()
            {
                var p = new Params();
                var s = EditorPrefs.GetString(PrefsKey, "");
                foreach (var kv in s.Split(';'))
                {
                    var i = kv.IndexOf('=');
                    if (i <= 0) continue;
                    var k = kv.Substring(0, i).Trim();
                    var v = kv.Substring(i + 1).Trim();
                    var f = typeof(Params).GetField(k);
                    if (f == null) continue;
                    if (f.FieldType == typeof(float)) f.SetValue(p, float.Parse(v, System.Globalization.CultureInfo.InvariantCulture));
                    else if (f.FieldType == typeof(int)) f.SetValue(p, int.Parse(v));
                    else if (f.FieldType == typeof(bool)) f.SetValue(p, v == "1" || v.ToLower() == "true");
                    else f.SetValue(p, v);
                }
                return p;
            }
        }

        // ---------------- asset lists ----------------
        static readonly string[] SmallRocks =
        {
            "Rock1B", "Rock1C", "Rock1D", "Rock1E", "Rock4B", "Rock5B", "Rock6B", "Rock6C",
            "Rock1LOD_grup1", "Rock1LOD_grup2", "Rock1LOD_grup4"
        };
        static readonly string[] BigRocks = { "Rock1A", "Rock3", "Rock4A", "Rock6A", "Rock1LOD_grup5" };
        const string RockFolder = "Assets/Rocks and Boulders 2/Rocks/Prefabs";

        // Low-Grow Flora species that read as water weed / cave plants.
        static readonly string[] PlantSpecies =
        {
            "Deepwater Brassicale", "Cord Leaf", "Sting Ivy", "Silk Vein", "Rift Weed", "Stonerift Weed",
            "Fanbrush", "Umbrella Chute", "Split Chute", "Towershaft", "Speed Weed", "Still Weed", "Peddle Weed"
        };
        const string PlantFolder = "Assets/(PBR) Low-Grow Flora/Prefabs/Med Res LOD";

        // ---------------- zones ----------------
        class Zone
        {
            public string name;
            public List<MeshFilter> meshes = new List<MeshFilter>();
            public Func<Vector3, bool> inWater = p => false;
            public Func<Vector3, bool> excluded = p => false;
            public bool forceTunnel;       // every floor here counts as tunnel (river tunnel)
            public bool plantsOnlyInWater = true;
            public float plantMul = 1f;
            public Func<Vector3, string> subZone = p => "";
        }

        struct Placed { public Vector3 pos; public float radius; }

        class Grid
        {
            readonly Dictionary<long, List<Placed>> _cells = new Dictionary<long, List<Placed>>();
            const float Cell = 8f;
            static long Key(int x, int y, int z) => ((long)(x + 100000) * 200003L + (y + 100000)) * 200003L + (z + 100000);
            public void Add(Placed p)
            {
                var k = Key(Mathf.FloorToInt(p.pos.x / Cell), Mathf.FloorToInt(p.pos.y / Cell), Mathf.FloorToInt(p.pos.z / Cell));
                if (!_cells.TryGetValue(k, out var l)) _cells[k] = l = new List<Placed>();
                l.Add(p);
            }
            public bool Overlaps(Vector3 pos, float r, float factor)
            {
                int cx = Mathf.FloorToInt(pos.x / Cell), cy = Mathf.FloorToInt(pos.y / Cell), cz = Mathf.FloorToInt(pos.z / Cell);
                int reach = Mathf.CeilToInt((r + 12f) / Cell);
                for (int x = -reach; x <= reach; x++)
                for (int y = -reach; y <= reach; y++)
                for (int z = -reach; z <= reach; z++)
                {
                    if (!_cells.TryGetValue(Key(cx + x, cy + y, cz + z), out var l)) continue;
                    foreach (var p in l)
                        if ((p.pos - pos).sqrMagnitude < Sq((p.radius + r) * factor)) return true;
                }
                return false;
            }
            static float Sq(float f) => f * f;
        }

        class Stats
        {
            public int candidates, notInterior, rocks, rockRejectSink, rockRejectFit, rockRejectOverlap, plants, crystals;
            public double floorArea, wallArea, ceilArea;
            public readonly Dictionary<string, int> perGroup = new Dictionary<string, int>();
            public void Count(string g) { perGroup.TryGetValue(g, out var c); perGroup[g] = c + 1; }
        }

        // ---------------- menu ----------------
        [MenuItem("Tools/Smile Map/Cave Dressing/Dry Run (count only)")]
        public static void DryRunMenu() => Debug.Log(Run(true));

        [MenuItem("Tools/Smile Map/Cave Dressing/Apply")]
        public static void ApplyMenu() => Debug.Log(Run(false));

        [MenuItem("Tools/Smile Map/Cave Dressing/Remove All")]
        public static void RemoveMenu() => Debug.Log(Remove());

        public static string Remove()
        {
            var root = GameObject.Find(RootPath);
            if (root == null) return "Cave dressing: nothing to remove.";
            int n = root.GetComponentsInChildren<Transform>(true).Length - 1;
            Undo.DestroyObjectImmediate(root);
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            return $"Cave dressing removed ({n} objects).";
        }

        // ---------------- main ----------------
        public static string Run(bool dryRun)
        {
            var prm = Params.Load();
            var rnd = new System.Random(prm.seed);
            var stats = new Stats();
            var log = new StringBuilder();

            var smileMap = GameObject.Find("SmileMap");
            if (smileMap == null) return "Cave dressing: SmileMap root not found (open SmileMap.unity).";

            var zones = BuildZones(log);
            if (!string.IsNullOrEmpty(prm.only))
            {
                var keep = new HashSet<string>(prm.only.Split(',').Select(s => s.Trim()));
                zones = zones.Where(z => keep.Contains(z.name)).ToList();
            }

            var smallRocks = LoadPrefabs(RockFolder, SmallRocks, log);
            var bigRocks = LoadPrefabs(RockFolder, BigRocks, log);
            var plants = LoadPlants(log);
            var crystals = LoadCrystals(log);
            if (smallRocks.Count == 0) return "Cave dressing: no Rocks and Boulders 2 prefabs found.\n" + log;

            var caveColliders = new HashSet<Collider>();
            foreach (var z in zones)
                foreach (var mf in z.meshes)
                    foreach (var c in mf.GetComponents<Collider>()) caveColliders.Add(c);

            Physics.SyncTransforms();
            bool oldBack = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;

            GameObject root = null;
            if (!dryRun)
            {
                var existing = GameObject.Find(RootPath);
                if (existing != null && !string.IsNullOrEmpty(prm.only))
                {
                    // partial rerun: only rebuild the listed zones, keep the others
                    root = existing;
                    foreach (var z in zones)
                    {
                        var old = root.transform.Find(z.name);
                        if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
                    }
                }
                else
                {
                    if (existing != null) Undo.DestroyObjectImmediate(existing);
                    root = new GameObject("CaveDressing");
                    Undo.RegisterCreatedObjectUndo(root, "Cave dressing");
                    root.transform.SetParent(smileMap.transform, false);
                }
            }

            GroupCache.Clear();
            var rockGrid = new Grid();
            var plantGrid = new Grid();
            try
            {
                foreach (var zone in zones)
                {
                    int startRocks = stats.rocks, startPlants = stats.plants, startCrystals = stats.crystals;
                    foreach (var mf in zone.meshes)
                    {
                        var mesh = mf.sharedMesh;
                        if (mesh == null) continue;
                        var tr = mf.transform;
                        var verts = mesh.vertices;
                        var norms = mesh.normals;
                        var tris = mesh.triangles;
                        var w = new Vector3[verts.Length];
                        for (int i = 0; i < verts.Length; i++) w[i] = tr.TransformPoint(verts[i]);
                        var flags = GameObjectUtility.GetStaticEditorFlags(mf.gameObject);

                        for (int t = 0; t < tris.Length; t += 3)
                        {
                            var a = w[tris[t]]; var b = w[tris[t + 1]]; var c = w[tris[t + 2]];
                            var cr = Vector3.Cross(b - a, c - a);
                            float area = cr.magnitude * 0.5f;
                            if (area < 1e-4f) continue;
                            var n = cr / (area * 2f);
                            if (norms.Length == verts.Length)
                            {
                                var mn = tr.TransformDirection(norms[tris[t]] + norms[tris[t + 1]] + norms[tris[t + 2]]);
                                if (Vector3.Dot(mn, n) < 0f) n = -n;
                            }
                            string kind = n.y > 0.6f ? "floor" : (n.y < -0.6f ? "ceil" : "wall");
                            if (kind == "floor") stats.floorArea += area; else if (kind == "wall") stats.wallArea += area; else stats.ceilArea += area;

                            // expected number of each item on this triangle
                            float dRock = kind == "floor" ? prm.rockFloor : (kind == "wall" ? prm.rockWall : 0f);
                            float dCrys = kind == "floor" ? prm.crystalFloor : prm.crystalWall;
                            float dPlant = kind == "floor" ? Mathf.Max(prm.plantWater, prm.plantTunnel) * zone.plantMul : 0f;
                            float total = (prm.rocks ? dRock : 0) + (prm.crystals && crystals.Count > 0 ? dCrys : 0) + (prm.plants ? dPlant : 0);
                            if (total <= 0f) continue;
                            int tries = Poisson(rnd, area * total);
                            for (int k = 0; k < tries; k++)
                            {
                                // pick which item this sample is for
                                double pick = rnd.NextDouble() * total;
                                string item;
                                if (prm.rocks && pick < dRock) item = "rock";
                                else if (prm.crystals && crystals.Count > 0 && pick < (prm.rocks ? dRock : 0) + dCrys) item = "crystal";
                                else item = "plant";

                                var p = RandomOnTri(rnd, a, b, c);
                                if (zone.excluded(p)) continue;
                                stats.candidates++;

                                // open space in front of the surface?
                                if (Physics.Raycast(p + n * 0.05f, n, 1.2f, ~0, QueryTriggerInteraction.Ignore)) { stats.notInterior++; continue; }
                                if (!IsInterior(p + n * 1.0f, caveColliders)) { stats.notInterior++; continue; }
                                float clear = FreeDistance(p + n * 0.05f, n, 120f);
                                bool water = zone.inWater(p);
                                bool tunnel = zone.forceTunnel || (kind == "floor" && FreeDistance(p + Vector3.up * 0.1f, Vector3.up, 200f) < prm.tunnelClear);

                                if (item == "plant")
                                {
                                    if (kind != "floor") continue;
                                    if (zone.plantsOnlyInWater && !water) continue;
                                    if (!zone.plantsOnlyInWater && !water && !tunnel) continue;
                                    // tunnels get the full density, big chambers a thinner layer
                                    float keepP = tunnel ? 1f : prm.plantWater / Mathf.Max(prm.plantWater, prm.plantTunnel);
                                    if (rnd.NextDouble() > keepP) continue;
                                    if (stats.plants >= prm.maxPlants) continue;
                                    if (rockGrid.Overlaps(p, 0.2f, 0.8f)) continue;
                                    if (plantGrid.Overlaps(p, 0.35f, 1f)) continue;
                                    // a patch of plants around this spot, each one snapped to the floor
                                    int patch = tunnel ? rnd.Next(4, 9) : rnd.Next(2, 6);
                                    var tan = Vector3.Cross(n, Vector3.right).sqrMagnitude > 0.01f ? Vector3.Cross(n, Vector3.right).normalized : Vector3.Cross(n, Vector3.forward).normalized;
                                    var bit = Vector3.Cross(n, tan);
                                    for (int q = 0; q < patch; q++)
                                    {
                                        var pp = p; var pn = n;
                                        if (q > 0)
                                        {
                                            float ang = (float)rnd.NextDouble() * Mathf.PI * 2f, dist = 0.5f + (float)rnd.NextDouble() * 1.8f;
                                            var o = p + (tan * Mathf.Cos(ang) + bit * Mathf.Sin(ang)) * dist + n * 1.2f;
                                            if (!Physics.Raycast(o, -n, out var hh, 3f, ~0, QueryTriggerInteraction.Ignore)) continue;
                                            if (!caveColliders.Contains(hh.collider) || hh.normal.y < 0.55f) continue;
                                            pp = hh.point; pn = hh.normal;
                                            if (zone.plantsOnlyInWater && !zone.inWater(pp)) continue;
                                        }
                                        if (stats.plants >= prm.maxPlants) break;
                                        if (rockGrid.Overlaps(pp, 0.2f, 0.8f)) continue;
                                        if (q > 0 && plantGrid.Overlaps(pp, 0.3f, 1f)) continue;
                                        var pf = plants[rnd.Next(plants.Count)];
                                        float s = Lerp(0.7f, 1.4f, (float)rnd.NextDouble());
                                        float h = PrefabHeight(pf) * s;
                                        if (h > clear * 0.45f) continue;
                                        plantGrid.Add(new Placed { pos = pp, radius = 0.3f });
                                        stats.plants++;
                                        if (dryRun) continue;
                                        var up = Vector3.Slerp(Vector3.up, pn, 0.35f).normalized;
                                        var rot = Quaternion.AngleAxis((float)rnd.NextDouble() * 360f, up) * Quaternion.FromToRotation(Vector3.up, up);
                                        var go = Spawn(pf, Group(root, zone, zone.subZone(pp), "Plants"), pp - up * 0.06f * s, rot, s);
                                        foreach (var col in go.GetComponentsInChildren<Collider>()) UnityEngine.Object.DestroyImmediate(col);
                                        stats.Count(zone.name + "/Plants");
                                    }
                                }
                                else if (item == "rock")
                                {
                                    if (stats.rocks >= prm.maxRocks) continue;
                                    bool big = kind == "floor" && clear > 30f && rnd.NextDouble() < prm.bigRockChance && bigRocks.Count > 0;
                                    var pf = big ? bigRocks[rnd.Next(bigRocks.Count)] : smallRocks[rnd.Next(smallRocks.Count)];
                                    float s = big ? Lerp(0.45f, 1.0f, (float)rnd.NextDouble()) : Lerp(0.55f, 1.4f, (float)rnd.NextDouble());
                                    if (kind == "wall") s *= 0.8f;
                                    if (!dryRun)
                                    {
                                        var up = kind == "floor" ? Vector3.Slerp(Vector3.up, n, 0.75f).normalized : n;
                                        var res = PlaceRock(pf, p, n, up, s, clear, prm, rnd, rockGrid, caveColliders, Group(root, zone, zone.subZone(p), "Rocks"), flags, stats);
                                        if (res) stats.Count(zone.name + "/Rocks");
                                    }
                                    else stats.rocks++;
                                }
                                else // crystal
                                {
                                    if (stats.crystals >= prm.maxCrystals) continue;
                                    var pf = crystals[rnd.Next(crystals.Count)];
                                    float s = Lerp(0.22f, kind == "floor" ? 0.8f : 0.55f, (float)rnd.NextDouble());
                                    if (dryRun) { stats.crystals++; continue; }
                                    var up = Vector3.Slerp(n, Vector3.up, kind == "ceil" ? 0f : 0.15f).normalized;
                                    if (PlaceRock(pf, p, n, up, s, clear, prm, rnd, rockGrid, caveColliders, Group(root, zone, zone.subZone(p), "Crystals"), flags, stats, true))
                                        stats.Count(zone.name + "/Crystals");
                                }
                            }
                        }
                    }
                    log.AppendLine($"  zone {zone.name}: rocks {stats.rocks - startRocks}, plants {stats.plants - startPlants}, crystals {stats.crystals - startCrystals}");
                }
            }
            finally
            {
                Physics.queriesHitBackfaces = oldBack;
            }

            var sb = new StringBuilder();
            sb.AppendLine($"Cave dressing {(dryRun ? "DRY RUN" : "APPLIED")}: rocks {stats.rocks}, plants {stats.plants}, crystals {stats.crystals}");
            sb.AppendLine($"  candidates {stats.candidates}, not interior {stats.notInterior}, rock rejects: sink {stats.rockRejectSink} fit {stats.rockRejectFit} overlap {stats.rockRejectOverlap}");
            sb.AppendLine($"  area m2: floor {stats.floorArea:F0} wall {stats.wallArea:F0} ceiling {stats.ceilArea:F0}");
            sb.Append(log);
            foreach (var kv in stats.perGroup.OrderBy(k => k.Key)) sb.AppendLine($"  {kv.Key}: {kv.Value}");

            if (!dryRun)
            {
                EditorSceneManager.MarkSceneDirty(smileMap.scene);
                var dir = System.IO.Path.GetDirectoryName(LogPath);
                if (!AssetDatabase.IsValidFolder(dir))
                {
                    if (!AssetDatabase.IsValidFolder("Assets/SmileMap/Backups")) AssetDatabase.CreateFolder("Assets/SmileMap", "Backups");
                    AssetDatabase.CreateFolder("Assets/SmileMap/Backups", "CaveDressing_20261214");
                }
                System.IO.File.WriteAllText(LogPath,
                    "Undo: Tools > Smile Map > Cave Dressing > Remove All (or delete SmileMap/CaveDressing). Nothing else was changed.\n" +
                    "Params: " + EditorPrefs.GetString(PrefsKey, "(defaults)") + "\n" + sb);
                AssetDatabase.ImportAsset(LogPath);
            }
            return sb.ToString();
        }

        // ---------------- zones ----------------
        static List<Zone> BuildZones(StringBuilder log)
        {
            var zones = new List<Zone>();

            // Lake caves: everything is flooded except the 4 air caves above their water surfaces.
            var flooded = GameObject.Find("SmileMap/FloodedCaves");
            if (flooded != null)
            {
                var airs = new List<(string name, Bounds b, float y)>();
                foreach (Transform c in flooded.transform)
                {
                    if (!c.name.EndsWith("_Water")) continue;
                    var r = c.GetComponent<Renderer>();
                    if (r == null) continue;
                    airs.Add((c.name.Replace("_Water", ""), r.bounds, c.position.y));
                }
                string AirOf(Vector3 p)
                {
                    foreach (var a in airs)
                    {
                        var b = a.b;
                        float dx = Mathf.Max(0, Mathf.Max(b.min.x - p.x, p.x - b.max.x));
                        float dz = Mathf.Max(0, Mathf.Max(b.min.z - p.z, p.z - b.max.z));
                        if (dx < 45f && dz < 45f && p.y > a.y + 0.15f) return a.name;
                    }
                    return null;
                }
                var z = new Zone { name = "Flooded" };
                var rock = flooded.transform.Find("Rock");
                if (rock != null) z.meshes.AddRange(rock.GetComponentsInChildren<MeshFilter>());
                z.inWater = p => AirOf(p) == null;
                z.subZone = p => AirOf(p) ?? "Underwater";
                zones.Add(z);
                log.AppendLine($"  Flooded: {z.meshes.Count} meshes, air caves: {string.Join(", ", airs.Select(a => a.name + "@" + a.y))}");
            }

            // Waterfall caves (above the lake caves). Water = below the cave's water glow light.
            var wf = GameObject.Find("SmileMap/WaterfallCaves");
            if (wf != null)
            {
                var z = new Zone { name = "Waterfall", plantMul = 2f };
                var levels = new List<(Bounds b, float y)>();
                foreach (Transform cave in wf.transform)
                {
                    var shell = cave.Find("Shell");
                    if (shell == null) continue;
                    z.meshes.AddRange(shell.GetComponentsInChildren<MeshFilter>());
                    var sr = shell.GetComponentInChildren<Renderer>();
                    var lightName = "CaveLight_" + cave.name.Replace("WaterfallCave_", "Waterfall");
                    var glow = wf.transform.Find(lightName + "/WaterGlow_1");
                    if (sr != null && glow != null) levels.Add((sr.bounds, glow.position.y - 0.6f));
                }
                z.inWater = p => levels.Any(l => l.b.Contains(p) && p.y < l.y);
                z.subZone = p => "";
                zones.Add(z);
                log.AppendLine($"  Waterfall: {z.meshes.Count} meshes, water levels {string.Join(",", levels.Select(l => l.y.ToString("F1")))}");
            }

            // River cave: tunnel, chamber and cavern, but not the side tunnel / door / courtyard.
            var rc = GameObject.Find("SmileMap/RiverCave");
            if (rc != null)
            {
                var z = new Zone { name = "RiverCave", plantsOnlyInWater = false, plantMul = 3f };
                foreach (var n in new[] { "Tunnel_Walls", "Chamber_Walls", "Cavern_Walls", "River_Floor", "Cavern_Floor" })
                {
                    var t = rc.transform.Find(n);
                    if (t != null) z.meshes.AddRange(t.GetComponentsInChildren<MeshFilter>());
                }
                var excl = new List<Bounds>();
                var side = rc.transform.Find("SideTunnel");
                if (side != null) foreach (var r in side.GetComponentsInChildren<Renderer>()) { var b = r.bounds; b.Expand(10f); excl.Add(b); }
                var door = rc.transform.Find("CourtyardDoor");
                if (door != null) foreach (var r in door.GetComponentsInChildren<Renderer>()) { var b = r.bounds; b.Expand(40f); excl.Add(b); }
                var court = rc.transform.Find("Courtyard");
                if (court != null)
                {
                    var rs = court.GetComponentsInChildren<Renderer>();
                    if (rs.Length > 0) { var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds); b.Expand(12f); excl.Add(b); }
                }
                float waterY = 148.3f;
                var bw = rc.transform.Find("Branches_Water");
                if (bw != null) { var r = bw.GetComponent<Renderer>(); if (r != null) waterY = r.bounds.max.y; }
                z.excluded = p => excl.Any(b => b.Contains(p));
                z.inWater = p => p.y < waterY;
                var tunnelBox = new List<Bounds>();
                foreach (var n in new[] { "Tunnel_Walls", "Chamber_Walls" })
                {
                    var t = rc.transform.Find(n);
                    var r = t != null ? t.GetComponent<Renderer>() : null;
                    if (r != null) tunnelBox.Add(r.bounds);
                }
                z.subZone = p => tunnelBox.Any(b => b.Contains(p)) ? "Tunnel" : "Cavern";
                zones.Add(z);
                log.AppendLine($"  RiverCave: {z.meshes.Count} meshes, water y {waterY:F2}, exclusions {excl.Count}");
            }
            return zones;
        }

        // ---------------- rocks ----------------
        static bool PlaceRock(GameObject pf, Vector3 p, Vector3 n, Vector3 up, float s, float clear, Params prm,
            System.Random rnd, Grid grid, HashSet<Collider> cave, Transform parent, StaticEditorFlags flags, Stats stats, bool crystal = false)
        {
            var rot = Quaternion.AngleAxis((float)rnd.NextDouble() * 360f, up) * Quaternion.FromToRotation(Vector3.up, up);
            var go = Spawn(pf, parent, p, rot, s);
            var mfs = go.GetComponentsInChildren<MeshFilter>();
            var cols = go.GetComponentsInChildren<Collider>();
            foreach (var c in cols) c.enabled = false;

            // extents along "up" and sideways
            var pts = new List<Vector3>();
            foreach (var mf in mfs)
            {
                if (mf.sharedMesh == null) continue;
                var lod = mf.GetComponentInParent<LODGroup>();
                if (lod != null && !IsLod0(lod, mf.GetComponent<Renderer>())) continue;
                var v = mf.sharedMesh.vertices;
                int step = Mathf.Max(1, v.Length / 400);
                for (int i = 0; i < v.Length; i += step) pts.Add(mf.transform.TransformPoint(v[i]));
            }
            if (pts.Count == 0) { UnityEngine.Object.DestroyImmediate(go); return false; }
            float smin = float.MaxValue, smax = float.MinValue, rad = 0f;
            foreach (var v in pts)
            {
                float sv = Vector3.Dot(v - p, up);
                smin = Mathf.Min(smin, sv); smax = Mathf.Max(smax, sv);
                rad = Mathf.Max(rad, Vector3.ProjectOnPlane(v - p, up).magnitude);
            }
            float h = smax - smin;

            // free height in front of the surface: keep tunnels swimmable / walkable
            if (h > clear * prm.maxRockFill)
            {
                float fit = clear * prm.maxRockFill / h;
                if (fit < 0.45f) { stats.rockRejectFit++; UnityEngine.Object.DestroyImmediate(go); return false; }
                go.transform.localScale *= fit;
                for (int i = 0; i < pts.Count; i++) pts[i] = p + (pts[i] - p) * fit;
                smin *= fit; smax *= fit; rad *= fit; h *= fit;
            }
            if (grid.Overlaps(p, rad, 0.75f)) { stats.rockRejectOverlap++; UnityEngine.Object.DestroyImmediate(go); return false; }

            // put the lowest point on the surface first
            var shift = -up * smin;
            // then sink until every point of the lower band is below the cave surface (no hollow underside)
            float worst = 0f;
            int probes = 0;
            foreach (var v0 in pts)
            {
                float sv = Vector3.Dot(v0 - p, up) - smin;
                if (sv > h * 0.4f) continue;
                var v = v0 + shift;
                probes++;
                if (!SurfaceBelow(v, up, h + 3f, cave, out float gap)) { worst = float.MaxValue; break; }
                worst = Mathf.Max(worst, gap);
            }
            float sink = worst + 0.03f * h + 0.02f;
            if (probes == 0 || worst == float.MaxValue || sink > (crystal ? 0.6f : prm.maxSink) * h)
            {
                stats.rockRejectSink++;
                UnityEngine.Object.DestroyImmediate(go);
                return false;
            }
            go.transform.position = p + shift - up * sink;
            foreach (var c in cols) c.enabled = true;
            EnsureColliders(go);
            GameObjectUtility.SetStaticEditorFlags(go, flags);
            foreach (Transform t in go.GetComponentsInChildren<Transform>()) GameObjectUtility.SetStaticEditorFlags(t.gameObject, flags);
            if (crystal) SmileCrystalMaterials.ApplyTo(go); // opaque HDRP glow instead of the smeary pack shader
            grid.Add(new Placed { pos = p, radius = rad });
            if (crystal) stats.crystals++; else stats.rocks++;
            return true;
        }

        /// <summary>Height of point v above the cave surface measured along -up (positive = floating).</summary>
        static bool SurfaceBelow(Vector3 v, Vector3 up, float range, HashSet<Collider> cave, out float gap)
        {
            gap = 0f;
            var origin = v + up * range * 0.5f;
            var hits = Physics.RaycastAll(origin, -up, range * 1.5f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            foreach (var hit in hits)
            {
                if (!cave.Contains(hit.collider)) continue;
                if (Vector3.Dot(hit.normal, up) < 0.05f) continue; // must be the surface facing the rock
                float g = Vector3.Dot(v - hit.point, up);
                // pick the surface nearest to the vertex (above or below)
                if (Mathf.Abs(g) < Mathf.Abs(best)) best = g;
            }
            if (best == float.MaxValue) return false;
            gap = best;
            return true;
        }

        static bool IsLod0(LODGroup g, Renderer r)
        {
            var lods = g.GetLODs();
            return lods.Length == 0 || lods[0].renderers.Contains(r);
        }

        static bool IsInterior(Vector3 q, HashSet<Collider> cave)
        {
            int front = 0;
            foreach (var d in Dirs)
            {
                if (!Physics.Raycast(q, d, out var h, 150f, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (!cave.Contains(h.collider)) { front++; continue; } // other scene geometry inside the cave
                if (Vector3.Dot(h.normal, -d) > 0f) front++;
                else return false; // looking at the back of a cave wall = we are in the rock or outside
            }
            return front >= 4;
        }

        static readonly Vector3[] Dirs =
        {
            Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back
        };

        static float FreeDistance(Vector3 from, Vector3 dir, float max)
        {
            return Physics.Raycast(from, dir, out var h, max, ~0, QueryTriggerInteraction.Ignore) ? h.distance : max;
        }

        // ---------------- assets ----------------
        static List<GameObject> LoadPrefabs(string folder, string[] names, StringBuilder log)
        {
            var list = new List<GameObject>();
            foreach (var n in names)
            {
                var g = AssetDatabase.LoadAssetAtPath<GameObject>($"{folder}/{n}.prefab");
                if (g != null) list.Add(g); else log.AppendLine("  missing prefab " + n);
            }
            return list;
        }

        static List<GameObject> LoadPlants(StringBuilder log)
        {
            var list = new List<GameObject>();
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { PlantFolder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var file = System.IO.Path.GetFileNameWithoutExtension(path);
                if (file.Contains("Billboard") || file.EndsWith(" Leaf")) continue;
                if (!PlantSpecies.Any(sp => file.StartsWith(sp))) continue;
                var g = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (g != null) list.Add(g);
            }
            log.AppendLine($"  plant prefabs: {list.Count}");
            return list;
        }

        const string CrystalFolder = "Assets/SineVFX/TranslucentCrystals/Prefabs";
        static List<GameObject> LoadCrystals(StringBuilder log)
        {
            var list = new List<GameObject>();
            if (AssetDatabase.IsValidFolder(CrystalFolder))
            {
                foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { CrystalFolder }))
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    if (path.Contains("/Gamma/")) continue; // project is linear
                    var g = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (g != null && g.GetComponentInChildren<Renderer>() != null) list.Add(g);
                }
            }
            log.AppendLine($"  crystal prefabs: {list.Count}");
            return list;
        }

        static readonly Dictionary<GameObject, float> HeightCache = new Dictionary<GameObject, float>();
        static float PrefabHeight(GameObject pf)
        {
            if (HeightCache.TryGetValue(pf, out var h)) return h;
            var rs = pf.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) return HeightCache[pf] = 1f;
            var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
            return HeightCache[pf] = Mathf.Max(0.1f, b.size.y);
        }

        static void EnsureColliders(GameObject go)
        {
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>())
            {
                if (mf.sharedMesh == null) continue;
                var r = mf.GetComponent<Renderer>();
                var lod = mf.GetComponentInParent<LODGroup>();
                if (lod != null && !IsLod0(lod, r)) continue;
                if (mf.GetComponent<Collider>() != null) continue;
                var mc = mf.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = mf.sharedMesh;
            }
        }

        static readonly Dictionary<string, Transform> GroupCache = new Dictionary<string, Transform>();
        static Transform Group(GameObject root, Zone z, string sub, string kind)
        {
            if (root == null) return null;
            var key = z.name + "/" + sub + "/" + kind;
            if (GroupCache.TryGetValue(key, out var t) && t != null) return t;
            var zt = Child(root.transform, z.name);
            var st = string.IsNullOrEmpty(sub) ? zt : Child(zt, sub);
            t = Child(st, kind);
            GroupCache[key] = t;
            return t;
        }

        static Transform Child(Transform parent, string name)
        {
            var t = parent.Find(name);
            if (t != null) return t;
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        static GameObject Spawn(GameObject pf, Transform parent, Vector3 pos, Quaternion rot, float s)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(pf, parent);
            go.transform.SetPositionAndRotation(pos, rot);
            go.transform.localScale = pf.transform.localScale * s;
            return go;
        }

        // ---------------- math ----------------
        static Vector3 RandomOnTri(System.Random r, Vector3 a, Vector3 b, Vector3 c)
        {
            float u = (float)r.NextDouble(), v = (float)r.NextDouble();
            if (u + v > 1f) { u = 1f - u; v = 1f - v; }
            return a + (b - a) * u + (c - a) * v;
        }

        static int Poisson(System.Random r, float mean)
        {
            if (mean <= 0f) return 0;
            if (mean > 30f) return Mathf.Max(0, Mathf.RoundToInt(mean + Mathf.Sqrt(mean) * Gauss(r)));
            double l = Math.Exp(-mean), p = 1.0; int k = 0;
            do { k++; p *= r.NextDouble(); } while (p > l);
            return k - 1;
        }

        static float Gauss(System.Random r)
        {
            double u1 = 1.0 - r.NextDouble(), u2 = r.NextDouble();
            return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Sin(2.0 * Math.PI * u2));
        }

        static float Lerp(float a, float b, float t) => a + (b - a) * t;
    }
}
#endif
