// Tools > Smile Cyberfarm > 1. Scan location + assets   (read-only, changes nothing)
// * finds the clearing the Scene view is centred on (= where the mad scientist cyberfarm goes)
// * maps slope / trees / rocks / objects around it (ASCII maps) and renders reference pictures
// * lists every Asset Store package the farm will use (straight from your Asset Store cache folder, nothing imported)
// * lists prefabs + bounds + material pipelines of the packs that are already in Assets
// Reports: <project>/SmileReports/cyberfarm/
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using SmileMap;
using UnityEditor;
using UnityEngine;

namespace SmileFarm.EditorTools
{
    public static class CyberfarmScan
    {
        public static string ProjectDir => Directory.GetParent(Application.dataPath).FullName;
        public static string ReportDir => Path.Combine(ProjectDir, "SmileReports", "cyberfarm");
        public const string Cache = @"<your Asset Store cache folder>";

        // packages the user asked for (+ a few recent downloads that fit the theme)
        public static readonly string[] Packages =
        {
            @"Objective Environment\3D ModelsEnvironmentsUrban\ountry House FREE.unitypackage",
            @"Unrealistic Arts\3D ModelsEnvironmentsUrban\Free House 01 - PBR.unitypackage",
            @"Made for Games\3D ModelsPropsIndustrial\Industrial Models.unitypackage",
            @"Art Notes\ScriptingModeling\Undergroud Laboratory Generator.unitypackage",
            @"Sickhead Games\3D ModelsEnvironmentsSci-Fi\Sci-Fi Construction Kit Modular.unitypackage",
            @"Daniel Kole Productions\3D ModelsEnvironmentsSci-Fi\MSFMC - Radar Dish.unitypackage",
            @"AntiDed GameDev\3D ModelsEnvironmentsSci-Fi\Energy Cells Free.unitypackage",
            @"Entian-Astea\3D ModelsProps\3D sci-fi radio station.unitypackage",
            @"ESsplashkid\3D ModelsPropsElectronics\Old USSR Lamp.unitypackage",
            @"Polyzero\Editor ExtensionsModeling\Polyzero Free Procedural Power Line Generator.unitypackage",
            @"AssetSmithy\3D ModelsProps\Antique Water Heater.unitypackage",
            @"Mana Station\3D ModelsPropsFurniture\Alchemy Lab Props.unitypackage",
            @"Adventure Forge\3D ModelsPropsIndustrial\Industrial Cabinets and Shelves Lite.unitypackage",
            @"Studio Krokidana\3D ModelsEnvironments\The Wood Cabin.unitypackage",
            @"Purple Sky\3D ModelsEnvironments\HQ Hangar Free.unitypackage",
            @"Marpa Studio\3D ModelsEnvironments\Car garage shop - Game environment.unitypackage",
            @"Terresquall\3D ModelsEnvironmentsSci-Fi\Free Sci-Fi Office Pack.unitypackage",
            @"Razgrizzz Demon\3D ModelsCharactersRobots\Robot Sphere.unitypackage",
            @"PolyOne Studio\3D ModelsCharactersRobots\Free Stylized Sci-Fi Scout Bot.unitypackage",
            @"Dmytro\3D ModelsCharactersRobots\Spider orange.unitypackage",
            @"Vergis\3D ModelsCharactersRobots\Delivery Robot.unitypackage",
            @"lowpoly89\3D ModelsCharactersAnimalsBirds\Stylized robotic parrot.unitypackage",
            @"Lukas Bobor\3D ModelsCharactersRobots\Sci fi Drones.unitypackage",
            @"Lukas Bobor\3D ModelsCharactersRobots\Drone Guard.unitypackage",
            @"Ravibio\3D ModelsCharactersRobots\Free High-Poly Drone.unitypackage",
            @"MyNameIsVoo\3D ModelsCharactersRobots\Flying Drone Character.unitypackage",
            @"Tvtig\3D ModelsCharactersRobots\Sentry Robot.unitypackage",
            @"Neko Legends\3D ModelsCharactersHumanoidsSci-Fi\Android Type 01.unitypackage",
            @"AgarkovaCG\3D ModelsCharactersRobots\Robot Metallic humanoid.unitypackage",
            @"Same Gev Dudios\3D ModelsCharactersRobots\3D Character Sci-Fi Robots Bundle.unitypackage",
            @"RetroStyle Games\3D ModelsCharactersRobots\Stylized Sci Fi Mech Robot Asset.unitypackage",
            @"SKULLVERTEX\3D ModelsCharacters\Giant Mech Pilot.unitypackage",
            @"Shumn1y\3D ModelsCharacters\Sci-Fi ToiletMech.unitypackage",
            @"QuadVertex\3D ModelsCharactersRobots\Robot Humanoid lowpoly.unitypackage",
            @"Survo Assets\3D ModelsEnvironmentsSci-Fi\Worn Sci-Fi Horror Tunnel.unitypackage",
            @"OlegVerenko\3D ModelsVegetationPlants\Alien Flora - 3 Stylized Fantasy 3d Plants Free low-poly.unitypackage",
            @"Drakkar Dev\3D ModelsCharacters\Drakkar Cybernetics - Cyberflutter.unitypackage",
            @"Arseniy Korablev\3D ModelsPropsFurniture\Sci-fi Chair.unitypackage",
            @"Wing13GD\3D ModelsPropsIndustrial\Boxes.unitypackage",
            @"Tatiana Gladkaya\3D ModelsPropsFurniture\Old Wooden Cabinet.unitypackage",
            @"Vefects\VFX\Free Fire VFX - HDRP.unitypackage",
            @"IndieChest\Shaders\Responsive Energy Shield.unitypackage",
            @"Houidisoft technology\Shaders\plasma Shader.unitypackage",
        };

        // packs already imported into Assets that may dress the farm
        public static readonly string[] ProjectFolders =
        {
            "HQ Hangar Free", "the_wood_cabin", "Energy", "Industrial Props", "Industrial building", "AdventureForge",
            "ScifiOfficeLite", "Dzeruza", "Gameella", "Old_USSR_Lamp", "Antique Water Heater", "3D_Sci-fi_Radio_Locator_Station_01",
            "AlchemyLabProps", "ALP_Assets", "CGY_ATM", "Cyber_Box", "Creepy_Cat", "WarZone Sci-Fi Turret pack", "Wasteland Cabin",
            "SandClock", "Survival Tools", "ToolsPack1", "Treasure chest closed", "Wood Set Pieces", "NextGen Furniture Pack",
            "Fantasy Village", "Fristy stylize Modular Assets 2", "R3DWorks", "AwesomeFreeScans", "Survo_Assets", "MarioParadiso",
            "Sayantan", "Waldemarst", "ZNS3D", "Cooker", "Crowbar", "ammo_box", "Vefects", "Voxel Labs", "Wild Boar", "Wolf",
        };

        public static void ScanAll()
        {
            Directory.CreateDirectory(ReportDir);
            var t0 = DateTime.Now;
            var sb = new StringBuilder();
            sb.AppendLine($"Cyberfarm scan {DateTime.Now:yyyy-MM-dd HH:mm:ss}  Unity {Application.unityVersion}");
            Vector3 c = Vector3.zero;
            try
            {
                EditorUtility.DisplayProgressBar("Cyberfarm scan", "Location", 0.02f);
                c = ScanLocation(sb);
            }
            catch (Exception e) { sb.AppendLine("EXCEPTION location: " + e); }
            File.WriteAllText(Path.Combine(ReportDir, "scan_location.txt"), sb.ToString());
            try
            {
                EditorUtility.DisplayProgressBar("Cyberfarm scan", "Rendering reference pictures", 0.1f);
                RenderReference(c, sb);
            }
            catch (Exception e) { sb.AppendLine("EXCEPTION render: " + e); }
            File.WriteAllText(Path.Combine(ReportDir, "scan_location.txt"), sb.ToString());
            try { ScanProjectFolders(); }
            catch (Exception e) { sb.AppendLine("EXCEPTION folders: " + e); }
            try { ScanPackages(); }
            catch (Exception e) { sb.AppendLine("EXCEPTION packages: " + e); }
            finally { EditorUtility.ClearProgressBar(); }
            sb.AppendLine($"scan done in {(DateTime.Now - t0).TotalSeconds:0}s");
            File.WriteAllText(Path.Combine(ReportDir, "scan_location.txt"), sb.ToString());
            File.WriteAllText(Path.Combine(ReportDir, "scan_done.txt"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            Debug.Log("[Cyberfarm] Scan finished -> " + ReportDir);
        }

        // ============================================================ 1b: heights + describe folders
        public static void HeightsAndFolders()
        {
            Directory.CreateDirectory(ReportDir);
            var sb = new StringBuilder();
            try
            {
                // centre = layout centre if there is a layout, else the last scan centre, else the Scene view
                Vector3 c = Vector3.zero;
                string lp = Path.Combine(ReportDir, "heights_centre.txt");
                if (File.Exists(lp))
                {
                    var p = File.ReadAllText(lp).Split(' ');
                    c = new Vector3(float.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture), 0, float.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture));
                }
                else if (SceneView.lastActiveSceneView) c = SceneView.lastActiveSceneView.pivot;
                const int R = 160; const int step = 2;
                sb.AppendLine($"x0 {c.x - R:0.0} z0 {c.z - R:0.0} step {step} n {(2 * R) / step + 1}");
                for (int iz = 0; iz <= 2 * R / step; iz++)
                {
                    var line = new StringBuilder();
                    for (int ix = 0; ix <= 2 * R / step; ix++)
                    {
                        float x = c.x - R + ix * step, z = c.z - R + iz * step;
                        if (ix > 0) line.Append(',');
                        line.Append(GroundY(x, z).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
                    }
                    sb.AppendLine(line.ToString());
                }
                File.WriteAllText(Path.Combine(ReportDir, "heights_2m.csv"), sb.ToString());
                try { DumpRoads(c); }
                catch (Exception e) { File.WriteAllText(Path.Combine(ReportDir, "roads_error.txt"), e.ToString()); }
            }
            catch (Exception e) { File.WriteAllText(Path.Combine(ReportDir, "heights_error.txt"), e.ToString()); }
            string listFile = Path.Combine(ReportDir, "describe_folders.txt");
            if (File.Exists(listFile))
            {
                foreach (var raw in File.ReadAllLines(listFile))
                {
                    string folder = raw.Trim();
                    if (folder.Length == 0 || folder.StartsWith("#")) continue;
                    var outp = new StringBuilder();
                    try
                    {
                        if (!AssetDatabase.IsValidFolder(folder)) { outp.AppendLine("MISSING " + folder); }
                        else
                        {
                            var shaderCount = new Dictionary<string, int>();
                            foreach (var g in AssetDatabase.FindAssets("t:Material", new[] { folder }))
                            {
                                var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(g));
                                string sn = m && m.shader ? m.shader.name : "null";
                                shaderCount[sn] = shaderCount.TryGetValue(sn, out var k) ? k + 1 : 1;
                            }
                            outp.AppendLine($"[{folder}] shaders: {string.Join(", ", shaderCount.Select(kv => kv.Key + " x" + kv.Value))}");
                            foreach (var p in AssetDatabase.FindAssets("t:Prefab", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(x => x))
                                outp.AppendLine("  P " + DescribeAsset(p));
                            foreach (var p in AssetDatabase.FindAssets("t:Model", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(x => x))
                            {
                                outp.AppendLine("  M " + DescribeAsset(p));
                                var clips = AssetDatabase.LoadAllAssetsAtPath(p).OfType<AnimationClip>().Where(cl => !cl.name.StartsWith("__preview__")).Select(cl => $"{cl.name}({cl.length:0.0}s{(cl.isLooping ? " loop" : "")})").ToList();
                                if (clips.Count > 0) outp.AppendLine("      clips: " + string.Join(", ", clips));
                            }
                            foreach (var p in AssetDatabase.FindAssets("t:AnimationClip", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath).Where(x => x.EndsWith(".anim")).OrderBy(x => x))
                                outp.AppendLine("  A " + p);
                            foreach (var p in AssetDatabase.FindAssets("t:AnimatorController", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(x => x))
                            {
                                var ac = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(p);
                                outp.AppendLine("  C " + p + (ac ? "  params: " + string.Join(", ", ac.parameters.Select(pp => pp.name + ":" + pp.type)) + "  states: " + string.Join(", ", ac.layers.SelectMany(l => l.stateMachine.states).Select(st => st.state.name + "=" + (st.state.motion ? st.state.motion.name : "-"))) : ""));
                            }
                        }
                    }
                    catch (Exception e) { outp.AppendLine("EXCEPTION " + e.Message); }
                    File.WriteAllText(Path.Combine(ReportDir, "desc_" + Safe(folder.Replace("Assets/", "")) + ".txt"), outp.ToString());
                }
            }
            File.WriteAllText(Path.Combine(ReportDir, "heights_done.txt"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            Debug.Log("[Cyberfarm] heights + folder descriptions written");
        }

        /// <summary>Road / site objects near the farm: list + a 2 m grid where '#' = a road mesh covers the cell (north row first).</summary>
        static void DumpRoads(Vector3 c)
        {
            const int R = 160, step = 2, n = 2 * R / step + 1;
            var grid = new char[n, n];
            for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) grid[i, j] = '.';
            var sb = new StringBuilder();
            var root = GameObject.Find("SmileMap");
            int cells = 0;
            foreach (var gname in new[] { "Roads", "Sites", "BuildingPlots", "RiverDressing" })
            {
                var g = root ? root.transform.Find(gname) : null;
                if (!g) { sb.AppendLine("no group " + gname); continue; }
                sb.AppendLine($"[{gname}] children {g.childCount}");
                foreach (Transform ch in g)
                {
                    var b = WorldBounds(ch.gameObject);
                    bool near = b.size == Vector3.zero
                        ? new Vector2(ch.position.x - c.x, ch.position.z - c.z).magnitude < 400f
                        : b.min.x < c.x + R + 50 && b.max.x > c.x - R - 50 && b.min.z < c.z + R + 50 && b.max.z > c.z - R - 50;
                    if (!near) continue;
                    sb.AppendLine($"  {ch.name} pos {V(ch.position)} bounds {V(b.center)} size {V(b.size)} comps {string.Join(",", ch.GetComponents<Component>().Select(x => x ? x.GetType().Name : "null"))} children {ch.childCount}");
                    if (gname != "Roads") { foreach (Transform cc in ch) sb.AppendLine($"     - {cc.name} {V(cc.position)}"); continue; }
                    foreach (var mf in ch.GetComponentsInChildren<MeshFilter>(true))
                    {
                        var m = mf.sharedMesh;
                        if (!m) continue;
                        Vector3[] v; int[] t;
                        try { v = m.vertices; t = m.triangles; }
                        catch (Exception e) { sb.AppendLine("    mesh not readable " + mf.name + ": " + e.Message); continue; }
                        var w = new Vector3[v.Length];
                        for (int i = 0; i < v.Length; i++) w[i] = mf.transform.TransformPoint(v[i]);
                        for (int k = 0; k + 2 < t.Length; k += 3)
                        {
                            Vector3 a = w[t[k]], bb = w[t[k + 1]], cc = w[t[k + 2]];
                            float minx = Mathf.Min(a.x, Mathf.Min(bb.x, cc.x)), maxx = Mathf.Max(a.x, Mathf.Max(bb.x, cc.x));
                            float minz = Mathf.Min(a.z, Mathf.Min(bb.z, cc.z)), maxz = Mathf.Max(a.z, Mathf.Max(bb.z, cc.z));
                            int i0 = Mathf.Max(0, Mathf.CeilToInt((minx - (c.x - R)) / step)), i1 = Mathf.Min(n - 1, Mathf.FloorToInt((maxx - (c.x - R)) / step));
                            int j0 = Mathf.Max(0, Mathf.CeilToInt((minz - (c.z - R)) / step)), j1 = Mathf.Min(n - 1, Mathf.FloorToInt((maxz - (c.z - R)) / step));
                            for (int j = j0; j <= j1; j++)
                                for (int i = i0; i <= i1; i++)
                                {
                                    float px = c.x - R + i * step, pz = c.z - R + j * step;
                                    float d1 = (px - bb.x) * (a.z - bb.z) - (a.x - bb.x) * (pz - bb.z);
                                    float d2 = (px - cc.x) * (bb.z - cc.z) - (bb.x - cc.x) * (pz - cc.z);
                                    float d3 = (px - a.x) * (cc.z - a.z) - (cc.x - a.x) * (pz - a.z);
                                    bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
                                    if (!(neg && pos)) { if (grid[j, i] != '#') cells++; grid[j, i] = '#'; }
                                }
                        }
                    }
                }
            }
            sb.AppendLine($"road cells: {cells}");
            sb.AppendLine($"GRID x0 {c.x - R:0.0} z0 {c.z - R:0.0} step {step} n {n}  (first row = north = z0+{2 * R})".Replace(',', '.'));
            for (int j = n - 1; j >= 0; j--)
            {
                var line = new StringBuilder(n);
                for (int i = 0; i < n; i++) line.Append(grid[j, i]);
                sb.AppendLine(line.ToString());
            }
            File.WriteAllText(Path.Combine(ReportDir, "roads_2m.txt"), sb.ToString());
        }

        // ============================================================ location
        public static string V(Vector3 v) => $"({v.x:0.0}, {v.y:0.0}, {v.z:0.0})";

        public static Terrain TerrainAt(float x, float z)
        {
            foreach (var t in Terrain.activeTerrains)
            {
                if (!t || !t.terrainData) continue;
                var p = t.transform.position; var s = t.terrainData.size;
                if (x >= p.x && x <= p.x + s.x && z >= p.z && z <= p.z + s.z) return t;
            }
            return null;
        }

        public static float GroundY(float x, float z)
        {
            var t = TerrainAt(x, z);
            return t ? t.SampleHeight(new Vector3(x, 0, z)) + t.transform.position.y : 0f;
        }

        static bool RaycastTerrain(Ray ray, out Vector3 hit)
        {
            hit = Vector3.zero;
            float best = float.MaxValue; bool ok = false;
            foreach (var t in Terrain.activeTerrains)
            {
                var col = t ? t.GetComponent<TerrainCollider>() : null;
                if (col && col.enabled && col.Raycast(ray, out var h, 50000f) && h.distance < best) { best = h.distance; hit = h.point; ok = true; }
            }
            if (ok) return true;
            // fallback: march along the ray
            float prev = 0;
            for (float d = 1f; d < 20000f; d += 2f)
            {
                var p = ray.GetPoint(d);
                if (TerrainAt(p.x, p.z) && p.y < GroundY(p.x, p.z))
                {
                    float lo = prev, hi = d;
                    for (int i = 0; i < 20; i++) { float m = (lo + hi) * 0.5f; var q = ray.GetPoint(m); if (q.y < GroundY(q.x, q.z)) hi = m; else lo = m; }
                    hit = ray.GetPoint(hi); return true;
                }
                prev = d;
            }
            return false;
        }

        public static bool IsRockName(string n) { n = (n ?? "").ToLowerInvariant(); return n.Contains("rock") || n.Contains("stone") || n.Contains("boulder") || n.Contains("cliff"); }

        static Vector3 ScanLocation(StringBuilder sb)
        {
            SceneView sv = SceneView.lastActiveSceneView;
            if (!sv && SceneView.sceneViews.Count > 0) sv = SceneView.sceneViews[0] as SceneView;
            Vector3 c = new Vector3(2400, 0, 1700);
            if (sv)
            {
                var cam = sv.camera;
                sb.AppendLine($"SceneView pivot={V(sv.pivot)} size={sv.size:0.0} ortho={sv.orthographic} rot={V(sv.rotation.eulerAngles)} camPos={V(cam.transform.position)} fov={cam.fieldOfView:0.0} pixels={cam.pixelWidth}x{cam.pixelHeight}");
                if (RaycastTerrain(cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0)), out var hit)) { c = hit; sb.AppendLine("view centre ray hits terrain at " + V(hit)); }
                else { c = sv.pivot; sb.AppendLine("view centre ray missed terrain -> using pivot"); }
                // also the 4 view corners, so the picture footprint is known
                foreach (var vp in new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) })
                    if (RaycastTerrain(cam.ViewportPointToRay(new Vector3(vp.x, vp.y, 0)), out var ch)) sb.AppendLine($"  view corner {vp} -> {V(ch)}");
            }
            else sb.AppendLine("NO SCENE VIEW - using default point");
            c.y = GroundY(c.x, c.z);
            sb.AppendLine("CENTRE " + V(c) + "  lake centre (2048,2048) dist=" + Vector2.Distance(new Vector2(c.x, c.z), new Vector2(2048, 2048)).ToString("0"));

            // terrains
            foreach (var t in Terrain.activeTerrains)
            {
                if (!t || !t.terrainData) continue;
                var td = t.terrainData;
                if (TerrainAt(c.x, c.z) == t)
                {
                    sb.AppendLine($"Terrain under centre: {t.name} pos={V(t.transform.position)} size={V(td.size)} heightRes={td.heightmapResolution} alphaRes={td.alphamapResolution} detailRes={td.detailResolution} trees={td.treeInstanceCount} protos={td.treePrototypes.Length} details={td.detailPrototypes.Length} holesRes={td.holesResolution}");
                    for (int i = 0; i < td.treePrototypes.Length; i++) sb.AppendLine($"   treeProto[{i}] {(td.treePrototypes[i].prefab ? td.treePrototypes[i].prefab.name : "null")}");
                    for (int i = 0; i < td.detailPrototypes.Length; i++) { var d = td.detailPrototypes[i]; sb.AppendLine($"   detailProto[{i}] {(d.prototype ? d.prototype.name : d.prototypeTexture ? d.prototypeTexture.name : "null")} mesh={d.usePrototypeMesh}"); }
                    for (int i = 0; i < td.terrainLayers.Length; i++) sb.AppendLine($"   layer[{i}] {(td.terrainLayers[i] ? td.terrainLayers[i].name : "null")}");
                }
            }

            // trees + rocks around the centre
            const float R = 160f;
            var trees = new List<(Vector3 p, string n, float h)>();
            foreach (var t in Terrain.activeTerrains)
            {
                if (!t || !t.terrainData) continue;
                var td = t.terrainData; var tp = t.transform.position; var size = td.size;
                if (c.x < tp.x - R || c.x > tp.x + size.x + R || c.z < tp.z - R || c.z > tp.z + size.z + R) continue;
                var protos = td.treePrototypes;
                foreach (var ti in td.treeInstances)
                {
                    var w = tp + Vector3.Scale(ti.position, size);
                    float dx = w.x - c.x, dz = w.z - c.z;
                    if (dx * dx + dz * dz > R * R) continue;
                    var pf = ti.prototypeIndex < protos.Length ? protos[ti.prototypeIndex].prefab : null;
                    trees.Add((w, pf ? pf.name : "?", ti.heightScale));
                }
            }
            var rocks = new List<(Vector3 p, string n, float size)>();
            foreach (var f in UnityEngine.Object.FindObjectsByType<InstancedRockField>(FindObjectsInactive.Include))
            {
                if (f.protos == null || f.data == null) continue;
                for (int i = 0; i < f.Count; i++)
                {
                    var m = f.InstanceMatrix(i); var p = (Vector3)m.GetColumn(3);
                    float dx = p.x - c.x, dz = p.z - c.z;
                    if (dx * dx + dz * dz > R * R) continue;
                    var pr = f.protos[Mathf.Clamp(f.InstanceProto(i), 0, f.protos.Length - 1)];
                    float s = pr.localBounds.size.magnitude * m.lossyScale.x;
                    rocks.Add((p, pr.prefabName + " [" + f.name + "]", s));
                }
            }
            sb.AppendLine($"\nTerrain-tree instances within {R}m: {trees.Count}");
            foreach (var g in trees.GroupBy(x => x.n).OrderByDescending(g => g.Count()))
            {
                int r40 = g.Count(x => Dist2(x.p, c) < 40), r80 = g.Count(x => Dist2(x.p, c) < 80), r120 = g.Count(x => Dist2(x.p, c) < 120);
                sb.AppendLine($"   {g.Key,-48} total {g.Count(),5}  <40m {r40,4}  <80m {r80,4}  <120m {r120,4}  rock={IsRockName(g.Key)}");
            }
            sb.AppendLine($"Instanced rocks within {R}m: {rocks.Count}");
            foreach (var g in rocks.GroupBy(x => x.n).OrderByDescending(g => g.Count()))
                sb.AppendLine($"   {g.Key,-60} {g.Count(),4}  <40m {g.Count(x => Dist2(x.p, c) < 40),3}  maxSize {g.Max(x => x.size):0.0}");

            // largest tree-free disc near the centre (true trees only, rocks ignored)
            var trunks = trees.Where(x => !IsRockName(x.n)).Select(x => new Vector2(x.p.x, x.p.z)).ToList();
            Vector2 bestP = new Vector2(c.x, c.z); float bestR = 0;
            for (float ox = -50; ox <= 50; ox += 2) for (float oz = -50; oz <= 50; oz += 2)
            {
                var q = new Vector2(c.x + ox, c.z + oz);
                float md = trunks.Count == 0 ? 999 : trunks.Min(t => (t - q).sqrMagnitude);
                md = Mathf.Sqrt(md) - new Vector2(ox, oz).magnitude * 0.15f;   // prefer close to the picked point
                if (md > bestR) { bestR = md; bestP = q; }
            }
            sb.AppendLine($"Largest tree-free disc near centre: centre ({bestP.x:0.0}, {bestP.y:0.0}) radius ~{bestR:0.0} m");

            // objects near
            sb.AppendLine("\nScene roots:");
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            foreach (var root in scene.GetRootGameObjects()) sb.AppendLine($"   {root.name}  children={root.transform.childCount} pos={V(root.transform.position)}");
            var smRoot = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "SmileMap");
            if (smRoot) { sb.AppendLine("SmileMap children:"); foreach (Transform ch in smRoot.transform) sb.AppendLine($"   {ch.name} ({ch.childCount}) {V(ch.position)}"); }
            sb.AppendLine("\nObjects (with renderers) within 300 m, top-level per group:");
            int listed = 0;
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var tr in root.GetComponentsInChildren<Transform>(true))
                {
                    if (listed > 400) break;
                    if (tr.GetComponentInParent<InstancedRockField>() || tr.GetComponent<Terrain>()) continue;
                    var r = tr.GetComponent<Renderer>();
                    bool prefabRoot = PrefabUtility.IsOutermostPrefabInstanceRoot(tr.gameObject);
                    if (!r && !prefabRoot) continue;
                    if (tr.parent && (tr.parent.GetComponent<Renderer>() || PrefabUtility.IsPartOfPrefabInstance(tr.parent.gameObject))) continue;
                    float d = Dist2(tr.position, c);
                    if (d > 300) continue;
                    var b = WorldBounds(tr.gameObject);
                    sb.AppendLine($"   {d,6:0}m  {Path_(tr)}  at {V(tr.position)} size {V(b.size)}");
                    listed++;
                }
            }

            AsciiMaps(sb, c, trees, rocks);
            return c;
        }

        static float Dist2(Vector3 a, Vector3 b) { float dx = a.x - b.x, dz = a.z - b.z; return Mathf.Sqrt(dx * dx + dz * dz); }
        static string Path_(Transform t) { var s = t.name; while (t.parent) { t = t.parent; s = t.name + "/" + s; } return s; }

        public static Bounds WorldBounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>(true).Where(r => !(r is ParticleSystemRenderer)).ToArray();
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
            var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds); return b;
        }

        // ASCII maps, 3 m cells, +-120 m, north (+Z) up, east (+X) right
        static void AsciiMaps(StringBuilder sb, Vector3 c, List<(Vector3 p, string n, float h)> trees, List<(Vector3 p, string n, float size)> rocks)
        {
            const int N = 81; const float cell = 3f; float half = N * cell * 0.5f;
            var grid = new char[N, N]; var layer = new char[N, N];
            var layerNames = new List<string>();
            for (int iz = 0; iz < N; iz++) for (int ix = 0; ix < N; ix++)
            {
                float x = c.x - half + (ix + 0.5f) * cell, z = c.z - half + (iz + 0.5f) * cell;
                float h = GroundY(x, z);
                float sx = (GroundY(x + 1.5f, z) - GroundY(x - 1.5f, z)) / 3f, sz = (GroundY(x, z + 1.5f) - GroundY(x, z - 1.5f)) / 3f;
                float slope = Mathf.Atan(Mathf.Sqrt(sx * sx + sz * sz)) * Mathf.Rad2Deg;
                grid[ix, iz] = h < 40.4f ? '~' : slope < 4 ? '.' : slope < 9 ? ',' : slope < 16 ? '-' : slope < 25 ? '=' : '#';
                // dominant terrain layer
                var t = TerrainAt(x, z); layer[ix, iz] = ' ';
                if (t)
                {
                    var td = t.terrainData; var tp = t.transform.position;
                    int ax = Mathf.Clamp((int)((x - tp.x) / td.size.x * td.alphamapWidth), 0, td.alphamapWidth - 1);
                    int az = Mathf.Clamp((int)((z - tp.z) / td.size.z * td.alphamapHeight), 0, td.alphamapHeight - 1);
                    var a = td.GetAlphamaps(ax, az, 1, 1);
                    int best = 0; for (int l = 1; l < a.GetLength(2); l++) if (a[0, 0, l] > a[0, 0, best]) best = l;
                    string ln = best < td.terrainLayers.Length && td.terrainLayers[best] ? td.terrainLayers[best].name : "?";
                    int li = layerNames.IndexOf(ln); if (li < 0) { layerNames.Add(ln); li = layerNames.Count - 1; }
                    layer[ix, iz] = (char)('A' + Math.Min(li, 25));
                }
            }
            foreach (var tr in trees)
            {
                int ix = (int)((tr.p.x - (c.x - half)) / cell), iz = (int)((tr.p.z - (c.z - half)) / cell);
                if (ix < 0 || iz < 0 || ix >= N || iz >= N) continue;
                grid[ix, iz] = IsRockName(tr.n) ? 'r' : (tr.n.ToLowerInvariant().Contains("stump") || tr.n.ToLowerInvariant().Contains("log") || tr.n.ToLowerInvariant().Contains("root")) ? 's' : 'T';
            }
            foreach (var rk in rocks)
            {
                int ix = (int)((rk.p.x - (c.x - half)) / cell), iz = (int)((rk.p.z - (c.z - half)) / cell);
                if (ix < 0 || iz < 0 || ix >= N || iz >= N) continue;
                grid[ix, iz] = rk.size > 4f ? 'R' : 'r';
            }
            grid[N / 2, N / 2] = '@';
            sb.AppendLine($"\nMAP 1: slope/objects, {cell} m cells, centre @ {V(c)}, north up. ~ water(<40.4)  . <4deg  , <9  - <16  = <25  # steep  T tree  s stump/log/roots  r small rock  R big rock");
            sb.AppendLine("      x:" + string.Concat(Enumerable.Range(0, N).Select(i => (i % 10 == 0) ? "|" : " ")));
            for (int iz = N - 1; iz >= 0; iz--)
            {
                float z = c.z - half + (iz + 0.5f) * cell;
                var line = new StringBuilder(); for (int ix = 0; ix < N; ix++) line.Append(grid[ix, iz]);
                sb.AppendLine($"{z,6:0} {line}");
            }
            sb.AppendLine("MAP 2: dominant terrain layer: " + string.Join("  ", layerNames.Select((n, i) => (char)('A' + Math.Min(i, 25)) + "=" + n)));
            for (int iz = N - 1; iz >= 0; iz--)
            {
                float z = c.z - half + (iz + 0.5f) * cell;
                var line = new StringBuilder(); for (int ix = 0; ix < N; ix++) line.Append(ix == N / 2 && iz == N / 2 ? '@' : layer[ix, iz]);
                sb.AppendLine($"{z,6:0} {line}");
            }
            sb.AppendLine($"map x range {c.x - half:0} .. {c.x + half:0}, z range {c.z - half:0} .. {c.z + half:0}");
        }

        // ============================================================ rendering
        public static void RenderView(string file, Vector3 pos, Quaternion rot, bool ortho, float orthoSize, float fov, int w, int h, int frames = 10, float near = 0.1f, float far = 8000f)
        {
            var go = new GameObject("CF_TempCam") { hideFlags = HideFlags.HideAndDontSave };
            RenderTexture rt = null; Texture2D tex = null;
            try
            {
                var cam = go.AddComponent<Camera>();
                cam.transform.SetPositionAndRotation(pos, rot);
                cam.orthographic = ortho; cam.orthographicSize = orthoSize; cam.fieldOfView = fov;
                cam.nearClipPlane = near; cam.farClipPlane = far;
                rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                rt.Create();
                cam.targetTexture = rt;
                for (int i = 0; i < frames; i++) cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = rt;
                tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
                RenderTexture.active = prev;
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                if (file.EndsWith(".jpg")) File.WriteAllBytes(file, tex.EncodeToJPG(88)); else File.WriteAllBytes(file, tex.EncodeToPNG());
                cam.targetTexture = null;
            }
            finally
            {
                if (tex) UnityEngine.Object.DestroyImmediate(tex);
                if (rt) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        static void RenderReference(Vector3 c, StringBuilder sb)
        {
            string d = ReportDir;
            RenderView(Path.Combine(d, "scan_top_240m.jpg"), c + Vector3.up * 900, Quaternion.Euler(90, 0, 0), true, 120, 60, 1600, 1600);
            RenderView(Path.Combine(d, "scan_top_800m.jpg"), c + Vector3.up * 1500, Quaternion.Euler(90, 0, 0), true, 400, 60, 1600, 1600);
            sb.AppendLine("rendered top views: 240 m and 800 m wide, north up, centre = image centre");
            var sv = SceneView.lastActiveSceneView;
            if (sv) RenderView(Path.Combine(d, "scan_sceneview.jpg"), sv.camera.transform.position, sv.camera.transform.rotation, sv.orthographic, sv.camera.orthographicSize, sv.camera.fieldOfView, 1600, 1000);
            var eye = c + new Vector3(0, 55, -110);
            RenderView(Path.Combine(d, "scan_oblique_from_south.jpg"), eye, Quaternion.LookRotation(c - eye), false, 0, 55, 1600, 1000);
            eye = c + new Vector3(0, 1.7f, 0) + Vector3.up * (GroundY(c.x, c.z) - c.y);
            RenderView(Path.Combine(d, "scan_eye_north.jpg"), eye + Vector3.up * 0.1f, Quaternion.Euler(5, 0, 0), false, 0, 70, 1600, 1000);
            RenderView(Path.Combine(d, "scan_eye_south.jpg"), eye + Vector3.up * 0.1f, Quaternion.Euler(5, 180, 0), false, 0, 70, 1600, 1000);
        }

        // ============================================================ packs already in Assets
        static void ScanProjectFolders()
        {
            var sum = new StringBuilder();
            sum.AppendLine("Already-imported packs: prefabs with local bounds (x,y,z m), renderer/material info. 'nonHD' = material whose shader is not HDRP/ShaderGraph");
            for (int fi = 0; fi < ProjectFolders.Length; fi++)
            {
                string folder = "Assets/" + ProjectFolders[fi];
                EditorUtility.DisplayProgressBar("Cyberfarm scan", "Folder " + folder, 0.2f + 0.2f * fi / ProjectFolders.Length);
                if (!AssetDatabase.IsValidFolder(folder)) { sum.AppendLine($"[{folder}] MISSING"); continue; }
                var sb = new StringBuilder();
                var shaderCount = new Dictionary<string, int>();
                foreach (var g in AssetDatabase.FindAssets("t:Material", new[] { folder }))
                {
                    var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(g));
                    string sn = m && m.shader ? m.shader.name : "null";
                    shaderCount[sn] = shaderCount.TryGetValue(sn, out var k) ? k + 1 : 1;
                }
                int nonHD = shaderCount.Where(kv => !IsHdShader(kv.Key)).Sum(kv => kv.Value);
                var prefabs = AssetDatabase.FindAssets("t:Prefab", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p).ToList();
                var models = AssetDatabase.FindAssets("t:Model", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p).ToList();
                var scenes = AssetDatabase.FindAssets("t:Scene", new[] { folder }).Select(AssetDatabase.GUIDToAssetPath).ToList();
                sum.AppendLine($"[{folder}] prefabs {prefabs.Count} models {models.Count} scenes {scenes.Count} materials {shaderCount.Values.Sum()} nonHD {nonHD}  shaders: {string.Join(", ", shaderCount.Select(kv => kv.Key + " x" + kv.Value))}");
                sb.AppendLine($"[{folder}] shaders: {string.Join(", ", shaderCount.Select(kv => kv.Key + " x" + kv.Value))}");
                foreach (var s in scenes) sb.AppendLine("  scene " + s);
                foreach (var p in prefabs) sb.AppendLine("  P " + DescribeAsset(p));
                foreach (var p in models) sb.AppendLine("  M " + DescribeAsset(p));
                File.WriteAllText(Path.Combine(ReportDir, "folder_" + Safe(ProjectFolders[fi]) + ".txt"), sb.ToString());
            }
            File.WriteAllText(Path.Combine(ReportDir, "scan_folders.txt"), sum.ToString());
        }

        public static bool IsHdShader(string n) => n.StartsWith("HDRP/") || n.StartsWith("Shader Graphs/") || n.StartsWith("Hidden/") || n.StartsWith("Sprites/") || n.StartsWith("UI/") || n.StartsWith("TextMeshPro") || n.StartsWith("Nature/") || n.StartsWith("NatureManufacture") || n.StartsWith("Vefects") || n.StartsWith("SmileMap");

        public static string DescribeAsset(string path)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (!go) return path + "  (not a GameObject)";
            var b = LocalBounds(go);
            var rends = go.GetComponentsInChildren<Renderer>(true);
            var mats = rends.SelectMany(r => r.sharedMaterials).Where(m => m).Distinct().ToList();
            int bad = mats.Count(m => !m.shader || !IsHdShader(m.shader.name));
            int missing = go.GetComponentsInChildren<Component>(true).Count(x => x == null);
            var scripts = go.GetComponentsInChildren<MonoBehaviour>(true).Where(x => x).Select(x => x.GetType().Name).Distinct().ToList();
            var flags = new List<string>();
            if (go.GetComponentInChildren<LODGroup>(true)) flags.Add("LOD");
            if (go.GetComponentInChildren<Animator>(true)) flags.Add("Animator" + (go.GetComponentInChildren<Animator>(true).runtimeAnimatorController ? "+ctrl" : ""));
            if (go.GetComponentInChildren<SkinnedMeshRenderer>(true)) flags.Add("Skinned");
            if (go.GetComponentInChildren<Light>(true)) flags.Add("Light x" + go.GetComponentsInChildren<Light>(true).Length);
            if (go.GetComponentInChildren<ParticleSystem>(true)) flags.Add("Particles");
            if (go.GetComponentInChildren<Collider>(true)) flags.Add("Col x" + go.GetComponentsInChildren<Collider>(true).Length);
            if (go.GetComponentInChildren<AudioSource>(true)) flags.Add("Audio");
            var imp = AssetImporter.GetAtPath(path) as ModelImporter;
            if (imp) flags.Add("rig=" + imp.animationType);
            return $"{path}  size {b.size.x:0.00} x {b.size.y:0.00} x {b.size.z:0.00}  centre {V(b.center)}  rends {rends.Length} mats {mats.Count} nonHD {bad}{(missing > 0 ? " MISSINGSCRIPTS " + missing : "")} {string.Join(" ", flags)}{(scripts.Count > 0 ? " scripts:" + string.Join(",", scripts) : "")}";
        }

        public static Bounds LocalBounds(GameObject root)
        {
            var inv = root.transform.worldToLocalMatrix;
            bool has = false; var b = new Bounds();
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                Mesh mesh = null;
                if (r is SkinnedMeshRenderer smr) mesh = smr.sharedMesh;
                else if (r is MeshRenderer && r.TryGetComponent<MeshFilter>(out var mf)) mesh = mf.sharedMesh;
                if (!mesh) continue;
                var m = inv * r.transform.localToWorldMatrix;
                var lb = mesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var p = m.MultiplyPoint3x4(lb.center + Vector3.Scale(lb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    if (!has) { b = new Bounds(p, Vector3.zero); has = true; } else b.Encapsulate(p);
                }
            }
            return b;
        }

        public static string Safe(string s) => Regex.Replace(s, @"[^A-Za-z0-9_\-]+", "_");

        // ============================================================ Asset Store packages (read the .unitypackage directly)
        public class PkgEntry { public string guid, path; public long size; public bool hasAsset; public byte[] small, meta; }

        static void ScanPackages()
        {
            var sum = new StringBuilder();
            sum.AppendLine("Asset Store packages (read from the cache, nothing imported).");
            for (int i = 0; i < Packages.Length; i++)
            {
                string file = Path.Combine(Cache, Packages[i]);
                string name = Path.GetFileNameWithoutExtension(file);
                EditorUtility.DisplayProgressBar("Cyberfarm scan", "Reading package " + name, 0.4f + 0.6f * i / Packages.Length);
                if (!File.Exists(file)) { sum.AppendLine($"#{i} {name}: FILE MISSING {file}"); continue; }
                try
                {
                    var t0 = DateTime.Now;
                    var map = ReadPackage(file);
                    var sb = new StringBuilder();
                    string line = DescribePackage(i, name, file, map, sb);
                    sum.AppendLine(line + $"  ({(DateTime.Now - t0).TotalSeconds:0.0}s)");
                    File.WriteAllText(Path.Combine(ReportDir, $"pkg_{i:00}_{Safe(name)}.txt"), sb.ToString());
                }
                catch (Exception e) { sum.AppendLine($"#{i} {name}: EXCEPTION {e.Message}"); }
                File.WriteAllText(Path.Combine(ReportDir, "scan_packages.txt"), sum.ToString());
            }
        }

        static readonly Dictionary<string, string> KnownShaders = new Dictionary<string, string>
        {
            { "933532a4fcc9baf4fa0491de14d08ed7", "URP/Lit" }, { "8d2bb70cbf9db8d4da26e15b26e74248", "URP/SimpleLit" },
            { "650dd9526735d5b46b79224bc6e94025", "URP/Unlit" }, { "0406db5a14f94604a8c57ccfbc9f3b46", "URP/ParticlesUnlit" },
            { "b7839dad95683814aa64166edc107ae2", "URP/ParticlesLit" }, { "69c1f799e772cb6438f56c23efccb782", "URP/TerrainLit" },
        };

        static string DescribePackage(int idx, string name, string file, Dictionary<string, PkgEntry> map, StringBuilder sb)
        {
            var items = map.Values.Where(it => !string.IsNullOrEmpty(it.path)).OrderBy(it => it.path).ToList();
            long total = items.Sum(it => it.size);
            var ext = items.Where(it => it.hasAsset).GroupBy(it => Path.GetExtension(it.path).ToLowerInvariant()).OrderByDescending(g => g.Count()).Select(g => $"{g.Key}:{g.Count()}");
            var tops = items.GroupBy(it => string.Join("/", it.path.Split('/').Take(2))).Select(g => $"{g.Key} ({g.Count()})");
            var existing = items.Select(it => AssetDatabase.GUIDToAssetPath(it.guid)).Where(p => !string.IsNullOrEmpty(p) && (File.Exists(p) || Directory.Exists(p))).ToList();
            var shader = new Dictionary<string, int>();
            foreach (var mat in items.Where(it => it.path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase) && it.small != null))
            {
                var m = Regex.Match(Encoding.UTF8.GetString(mat.small), @"m_Shader: \{fileID: (-?\d+), guid: ([0-9a-f]{32})");
                string key;
                if (!m.Success) key = "noShader";
                else
                {
                    string g = m.Groups[2].Value;
                    if (g == "0000000000000000f000000000000000") key = "Builtin#" + m.Groups[1].Value;
                    else if (KnownShaders.TryGetValue(g, out var kn)) key = kn;
                    else if (map.TryGetValue(g, out var own) && own.path != null) key = "pkg:" + Path.GetFileName(own.path);
                    else { var sp = AssetDatabase.GUIDToAssetPath(g); key = string.IsNullOrEmpty(sp) ? "unknown:" + g : (sp.Contains("high-definition") ? "HDRP:" : "proj:") + Path.GetFileName(sp); }
                }
                shader[key] = shader.TryGetValue(key, out var k) ? k + 1 : 1;
            }
            string line = $"#{idx:00} {name}: files {items.Count}, {total / 1048576f:0.0} MB, alreadyInProject {existing.Count}{(existing.Count > 0 ? " e.g. " + string.Join(" | ", existing.Take(3)) : "")}\n      tops: {string.Join(", ", tops.Take(6))}\n      ext: {string.Join(" ", ext.Take(14))}\n      materials: {string.Join(", ", shader.Select(kv => kv.Key + " x" + kv.Value))}";
            var scripts = items.Where(it => Regex.IsMatch(it.path, @"\.(cs|js|dll|asmdef)$", RegexOptions.IgnoreCase)).Select(it => it.path).ToList();
            var settings = items.Where(it => it.path.StartsWith("ProjectSettings/") || it.path.StartsWith("Packages/")).Select(it => it.path).ToList();
            var nested = items.Where(it => it.path.EndsWith(".unitypackage", StringComparison.OrdinalIgnoreCase)).Select(it => it.path + $" ({it.size / 1048576f:0.0} MB)").ToList();
            if (scripts.Count > 0) line += $"\n      scripts {scripts.Count}: {string.Join(", ", scripts.Take(12).Select(Path.GetFileName))}";
            if (settings.Count > 0) line += $"\n      SETTINGS: {string.Join(", ", settings)}";
            if (nested.Count > 0) line += $"\n      nested: {string.Join(", ", nested)}";
            sb.AppendLine(line);
            sb.AppendLine("file " + file);
            foreach (var it in items)
            {
                string extra = "";
                if (it.meta != null && Regex.IsMatch(it.path, @"\.(fbx|obj|blend|dae|3ds|max)$", RegexOptions.IgnoreCase))
                {
                    var mt = Encoding.UTF8.GetString(it.meta);
                    var at = Regex.Match(mt, @"animationType: (\d)");
                    int takes = Regex.Matches(mt, @"takeName:").Count;
                    var sf = Regex.Match(mt, @"globalScale: ([\d.]+)");
                    extra = $"  anim={(at.Success ? new[] { "None", "Legacy", "Generic", "Humanoid" }[Mathf.Clamp(int.Parse(at.Groups[1].Value), 0, 3)] : "?")} takes={takes} scale={(sf.Success ? sf.Groups[1].Value : "?")}";
                }
                sb.AppendLine($"  {it.path}  {(it.hasAsset ? (it.size / 1024f).ToString("0") + " KB" : "dir")}{extra}  [{it.guid}]");
            }
            return line;
        }

        public static Dictionary<string, PkgEntry> ReadPackage(string file)
        {
            var map = new Dictionary<string, PkgEntry>();
            var hdr = new byte[512]; var skip = new byte[1 << 16];
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
            using (var gz = new GZipStream(fs, CompressionMode.Decompress))
            using (var bs = new BufferedStream(gz, 1 << 20))
            {
                string longName = null;
                while (ReadExactly(bs, hdr, 512))
                {
                    bool zero = true; for (int i = 0; i < 512; i++) if (hdr[i] != 0) { zero = false; break; }
                    if (zero) break;
                    string name = CStr(hdr, 0, 100);
                    string prefix = (hdr[257] == 'u') ? CStr(hdr, 345, 155) : "";
                    if (prefix.Length > 0) name = prefix + "/" + name;
                    long size = TarSize(hdr, 124, 12);
                    char type = (char)hdr[156];
                    long padded = (size + 511) / 512 * 512;
                    if (type == 'L') { var nb = ReadBytes(bs, size); Skip(bs, padded - size, skip); longName = Encoding.UTF8.GetString(nb).TrimEnd('\0'); continue; }
                    if (type == 'x' || type == 'g') { Skip(bs, padded, skip); continue; }
                    if (longName != null) { name = longName; longName = null; }
                    if (name.StartsWith("./")) name = name.Substring(2);
                    int slash = name.IndexOf('/');
                    if (type == '5' || slash < 0 || slash == name.Length - 1) { Skip(bs, padded, skip); continue; }
                    string guid = name.Substring(0, slash), leaf = name.Substring(slash + 1);
                    if (!map.TryGetValue(guid, out var e)) map[guid] = e = new PkgEntry { guid = guid };
                    if (leaf == "pathname")
                    {
                        var b = ReadBytes(bs, size); Skip(bs, padded - size, skip);
                        e.path = Encoding.UTF8.GetString(b).Split('\n')[0].Trim().Replace('\\', '/');
                    }
                    else if (leaf == "asset")
                    {
                        e.hasAsset = true; e.size = size;
                        if (size <= 65536) { e.small = ReadBytes(bs, size); Skip(bs, padded - size, skip); } else Skip(bs, padded, skip);
                    }
                    else if (leaf == "asset.meta")
                    {
                        if (size <= 524288) { e.meta = ReadBytes(bs, size); Skip(bs, padded - size, skip); } else Skip(bs, padded, skip);
                    }
                    else Skip(bs, padded, skip);
                }
            }
            // keep small contents only where they can matter
            foreach (var e in map.Values)
            {
                if (e.small != null && (e.path == null || !e.path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase))) e.small = null;
            }
            return map;
        }

        static string CStr(byte[] b, int off, int len) { int n = 0; while (n < len && b[off + n] != 0) n++; return Encoding.UTF8.GetString(b, off, n); }

        static long TarSize(byte[] h, int off, int len)
        {
            if ((h[off] & 0x80) != 0) { long v = 0; for (int i = off + 1; i < off + len; i++) v = (v << 8) | h[i]; return v; }
            long r = 0;
            for (int i = off; i < off + len; i++)
            {
                byte b = h[i];
                if (b == 0) break;
                if (b == ' ') { if (r > 0) break; else continue; }
                if (b < '0' || b > '7') break;
                r = r * 8 + (b - '0');
            }
            return r;
        }

        static bool ReadExactly(Stream s, byte[] buf, int n)
        {
            int got = 0;
            while (got < n) { int k = s.Read(buf, got, n - got); if (k <= 0) return false; got += k; }
            return true;
        }

        static byte[] ReadBytes(Stream s, long n) { var b = new byte[n]; if (!ReadExactly(s, b, (int)n)) throw new EndOfStreamException(); return b; }

        static void Skip(Stream s, long n, byte[] buf)
        {
            while (n > 0) { int k = s.Read(buf, 0, (int)Math.Min(buf.Length, n)); if (k <= 0) throw new EndOfStreamException(); n -= k; }
        }
    }
}
