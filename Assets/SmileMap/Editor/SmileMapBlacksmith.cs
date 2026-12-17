// Tools > Smile Map > Blacksmith Place
//
// The blacksmith's house (left) and forge (right) in the forest clearing on Terrain_1_3, laid out after the sketch.
//  Both buildings come from the "PB Thunder Hammer Forge" blueprint (3DForge), which is built from the "Blacksmith"
//  and "Blacksmith's Forge" packs. The blueprint is split: smithy to the forge spot, cottage to the house spot.
//  * House: the blueprint's blacksmith cottage. Door + stairs face south. Its empty room is furnished with living-room
//    pieces from the "Blacksmith's Forge" pack (table, stools, carpet, candles, barrels...).
//  * Forge: the blueprint's smithy with its own furnished forge room and the open-air forge in front of the door.
//    Door and porch face west, towards the house.
//  * Trees, ferns and grass inside both footprints are cleared (backup in SmileReports/blacksmith, "Remove" puts them back).
//
// LAYOUT FILE (automatic JSON updater): SmileReports/blacksmith/layout.json holds every piece of the place.
//  * Every time the scene is saved, the place is written to layout.json: props or lights you add, move, rotate, scale
//    or delete inside SmileMap/BlacksmithPlace are kept. A prefab dropped at the TOP of the Hierarchy that stands
//    inside the house or forge (or in the yard around them) is moved under that building first, then saved.
//  * "Build" re-creates the place from layout.json, so your own props come back after a rebuild.
//    The first Build (no layout.json yet) makes the default place and writes layout.json.
//  * Safety: a save that would drop many pieces at once is held back; the last 30 layout.json versions are kept in
//    SmileReports/blacksmith/layout_backups.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SmileMap.EditorTools
{
    [InitializeOnLoad]
    public static class SmileMapBlacksmith
    {
        // ------------------------------------------------------------------ where
        public const string RootName = "BlacksmithPlace";
        const string TerrainName = "Terrain_1_3";
        const string HouseName = "BlacksmithHouse", ForgeName = "BlacksmithForge";
        const string ForgePrefab = "Assets/3DForge/Blueprints/PremiumBlueprints/PB_VIK_VEK/ThunderHammerForge/BLUEPRINTS/ThunderHammerForge.prefab";
        // centres from the sketch (world x, z). House door (local +X) turned to face south, forge front turned to face west.
        static readonly Vector2 HouseXZ = new Vector2(1111f, 3414.5f);   // moved halfway toward the forge (was 1089, 3437)
        const float HouseYaw = 90f;
        static readonly Vector2 ForgeXZ = new Vector2(1133f, 3392f);
        const float ForgeYaw = 180f;
        const float ClearPad = 1.5f;                 // trees/grass cleared this far past a building

        // ------------------------------------------------------------------ files
        static string Proj => Directory.GetParent(Application.dataPath).FullName;
        static string Dir => Path.Combine(Proj, "SmileReports", "blacksmith");
        static string LayoutFile => Path.Combine(Dir, "layout.json");
        static string BackupDir => Path.Combine(Dir, "layout_backups");
        static string GroundFile => Path.Combine(Dir, "ground_backup.bin");
        static string LogFile => Path.Combine(Dir, "autosave_log.txt");
        const string PrefAuto = "SmileMap.Blacksmith.AutoRecordOnSave";
        const string MenuAuto = "Tools/Smile Map/Blacksmith Place/Auto-save layout on scene save";

        [Serializable] public class Entry
        {
            public string name, prefab = "", parent = "";   // parent = path under BlacksmithPlace ("" = the place itself)
            public Vector3 pos, rot, scale = Vector3.one;
        }
        [Serializable] public class LightEntry
        {
            public string name, parent = "", type = "point";
            public Vector3 pos, rot; public Color color = Color.white; public float intensity, range, angle; public bool shadows;
        }
        [Serializable] public class Layout { public List<Entry> items = new List<Entry>(); public List<LightEntry> lights = new List<LightEntry>(); }

        static bool busy;
        static SmileMapBlacksmith() { EditorSceneManager.sceneSaved += OnSaved; }

        // ================================================================== menus
        [MenuItem("Tools/Smile Map/Blacksmith Place/Build", false, 1)]
        public static void BuildMenu() { Debug.Log(Build()); }

        public static void RecordMenu() { Debug.Log(Record("manual")); }

        public static void RemoveMenu() { Debug.Log(Remove()); }

        public static void ToggleAuto() { bool on = !EditorPrefs.GetBool(PrefAuto, true); EditorPrefs.SetBool(PrefAuto, on); Debug.Log("[Blacksmith] auto-save layout on scene save: " + (on ? "ON" : "OFF")); }
        public static bool ToggleAutoCheck() { Menu.SetChecked(MenuAuto, EditorPrefs.GetBool(PrefAuto, true)); return true; }

        static Transform Map() => SceneManager.GetActiveScene().GetRootGameObjects().FirstOrDefault(g => g.name == "SmileMap")?.transform;
        static Transform Root() { var m = Map(); return m ? m.Find(RootName) : null; }

        // ================================================================== build
        public static string Build()
        {
            var log = new StringBuilder();
            var map = Map();
            if (!map) return "Blacksmith: no SmileMap root in the active scene";
            var terrain = Terrain.activeTerrains.FirstOrDefault(t => t.name == TerrainName);
            if (!terrain) return "Blacksmith: " + TerrainName + " not found";
            var old = map.Find(RootName);
            if (old) { Record("before rebuild"); Object.DestroyImmediate(old.gameObject); log.AppendLine("old build removed (layout saved first)"); }

            var root = new GameObject(RootName).transform;
            root.SetParent(map, false);
            root.gameObject.isStatic = true;

            var L = Load(out string err);
            if (L != null && L.items.Count > 0)
            {
                int n = Spawn(root, L, log);
                log.Insert(0, $"Blacksmith place rebuilt from layout.json: {n} pieces\n");
            }
            else
            {
                if (err != null) { Object.DestroyImmediate(root.gameObject); return "Blacksmith: " + err + " - nothing built, layout.json left as it is"; }
                BuildDefault(root, terrain, log);
                Record("first build");
                log.Insert(0, "Blacksmith place built (default layout) and saved to SmileReports/blacksmith/layout.json\n");
            }
            ClearGround(root, terrain, log);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            return log.ToString();
        }

        public static string Remove()
        {
            var r = Root();
            var log = new StringBuilder();
            if (r) { Record("before remove"); Object.DestroyImmediate(r.gameObject); log.AppendLine("removed SmileMap/" + RootName + " (layout.json kept - Build brings it back)"); }
            log.AppendLine(RestoreGround());
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            return log.ToString();
        }

        // ------------------------------------------------------------------ default place
        static float GroundMax(Terrain t, Transform b, Bounds local)
        {
            float mx = float.MinValue;
            for (float x = local.min.x; x <= local.max.x + 0.01f; x += 0.5f)
                for (float z = local.min.z; z <= local.max.z + 0.01f; z += 0.5f)
                    mx = Mathf.Max(mx, t.SampleHeight(b.TransformPoint(new Vector3(x, 0f, z))) + t.transform.position.y);
            return mx;
        }

        static GameObject PlacePrefab(Transform parent, string path, string name, StringBuilder log)
        {
            var a = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (!a) { log.AppendLine("missing prefab: " + path); return null; }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(a, parent);
            if (name != null) go.name = name;
            return go;
        }

        // The Thunder Hammer Forge blueprint holds the smithy (with its furnished forge room), the blacksmith's cottage,
        // yard props, a stable and fences. Only the smithy and the cottage (+ the props that belong to them) are used:
        // each goes to its own spot from the sketch and is saved as a Smile prefab.
        static void BuildDefault(Transform root, Terrain t, StringBuilder log)
        {
            var bp = PlacePrefab(root, ForgePrefab, null, log);
            if (!bp) return;
            PrefabUtility.UnpackPrefabInstance(bp, PrefabUnpackMode.OutermostRoot, InteractionMode.AutomatedAction);
            var smith = bp.transform.Find("ThunderHammerSmith");
            var cottage = bp.transform.Find("BlacksmithCottage");
            var yard = bp.transform.Find("PropsExterior");
            if (!smith || !cottage) { log.AppendLine("blueprint layout not as expected (ThunderHammerSmith / BlacksmithCottage missing)"); Object.DestroyImmediate(bp); return; }

            Transform Group(string name, Transform building)
            {
                var g = new GameObject(name).transform;
                g.SetParent(root, false);
                g.SetPositionAndRotation(building.position, building.rotation);
                building.SetParent(g, true);
                return g;
            }
            var forge = Group(ForgeName, smith);
            var house = Group(HouseName, cottage);
            int fp = 0, hp = 0;
            if (yard)
                foreach (var p in yard.Cast<Transform>().ToList())
                {
                    var f = forge.InverseTransformPoint(p.position);   // smithy: room x -5..5, porch to 7.8, open-air forge in front
                    var h = house.InverseTransformPoint(p.position);   // cottage: 7.5 x 5 m, store deck at its back
                    if (f.x > -6f && f.x < 11.5f && Mathf.Abs(f.z) < 7f) { p.SetParent(forge, true); fp++; }
                    else if (Mathf.Abs(h.x) < 7f && Mathf.Abs(h.z) < 6f) { p.SetParent(house, true); hp++; }
                }
            Object.DestroyImmediate(bp);   // stable, fences, troughs: not part of this place

            // house: door + stairs (cottage +X) face south; floor 0.8 m above the highest ground under its walls,
            // so the stone plinth sinks into the ground and only the top steps of the stair show
            house.rotation = Quaternion.Euler(0f, HouseYaw, 0f);
            house.position = new Vector3(HouseXZ.x, 0f, HouseXZ.y);
            float hy = GroundMax(t, house, new Bounds(Vector3.zero, new Vector3(8.2f, 0f, 5.6f))) + 0.8f;
            house.position = new Vector3(HouseXZ.x, hy, HouseXZ.y);
            SaveBuildingPrefab(house, log);
            FurnishHouse(house, log);
            log.AppendLine($"house: the blueprint's blacksmith cottage at {HouseXZ.x:0}, {HouseXZ.y:0}, floor {hy:0.0} m, door + stairs facing south (+{hp} yard props from its store deck)");

            // forge: door and open porch (smithy +X) face west, stone floor on the highest ground under the room
            forge.rotation = Quaternion.Euler(0f, ForgeYaw, 0f);
            forge.position = new Vector3(ForgeXZ.x, 0f, ForgeXZ.y);
            float fy = GroundMax(t, forge, new Bounds(new Vector3(1.4f, 0f, 0f), new Vector3(13.2f, 0f, 8f))) + 0.05f;
            forge.position = new Vector3(ForgeXZ.x, fy, ForgeXZ.y);
            SaveBuildingPrefab(forge, log);
            log.AppendLine($"forge: Thunder Hammer smithy (its own furnished forge room) at {ForgeXZ.x:0}, {ForgeXZ.y:0}, floor {fy:0.0} m, door + porch facing west (+{fp} open-air forge props: anvil, benches, cooling baths, racks)");
        }

        // The blueprint's pieces are plain models, not prefabs, so layout.json could not re-create them one by one.
        // Each building is therefore kept as one Smile prefab (Assets/SmileMap/Prefabs/Blacksmith/); layout.json stores
        // the building as one entry plus everything placed in or around it.
        const string PrefabDir = "Assets/SmileMap/Prefabs/Blacksmith";
        static void SaveBuildingPrefab(Transform building, StringBuilder log)
        {
            if (!AssetDatabase.IsValidFolder("Assets/SmileMap/Prefabs")) AssetDatabase.CreateFolder("Assets/SmileMap", "Prefabs");
            if (!AssetDatabase.IsValidFolder(PrefabDir)) AssetDatabase.CreateFolder("Assets/SmileMap/Prefabs", "Blacksmith");
            string path = PrefabDir + "/" + building.name + ".prefab";
            PrefabUtility.SaveAsPrefabAssetAndConnect(building.gameObject, path, InteractionMode.AutomatedAction, out bool ok);
            log.AppendLine(ok ? "saved building prefab " + path : "could not save building prefab " + path);
        }

        // living room of the smith, all from the Blacksmith's Forge pack. House local space: floor y 0, inside walls
        // x -3.7..3.7, z -2.45..2.45; door on the +X wall at z 0.5..2.0 (kept clear).
        const string FP = "Assets/3DForge/Fantasy_Interiors/Villages_&_Towns/Prefabs/";
        static readonly (string path, Vector3 pos, float yaw)[] HouseProps =
        {
            ("Props/Woven/fi_vil_woven_carpet01a", new Vector3(0.2f, 0.03f, 0f), 90f),
            ("Forge/fi_vil_forge_workbensh_large1", new Vector3(-3.15f, 0f, 0.9f), 0f),              // table by the west window
            ("Forge/Forge_Props/fi_vil_forge_stool1", new Vector3(-2.35f, 0f, 0.45f), 15f),
            ("Forge/Forge_Props/fi_vil_forge_stool1", new Vector3(-2.35f, 0f, 1.4f), -10f),
            ("Props/Lighting/Standing/fi_vil_light_candle_holder04_lit", new Vector3(-3.25f, 0.94f, 1.45f), 0f),
            ("Props/Containers/Barrels/fi_vil_container_barrel_big_empty", new Vector3(-3.05f, 0f, -1.85f), 0f),
            ("Props/Containers/Barrels/fi_vil_container_barrel_small_sidex3", new Vector3(-1.4f, 0f, -2.0f), 90f),
            ("Props/Containers/Bags/fi_vil_container_bag01_01", new Vector3(0.1f, 0f, -2.1f), 30f),
            ("Props/Containers/Barrels/fi_vil_container_barrel_small_empty", new Vector3(1.9f, 0f, -2.05f), 0f),
            ("Props/Containers/Crates/fi_vil_container_crate_big", new Vector3(2.95f, 0f, -2.0f), 8f),
            ("Props/Containers/Crates/fi_vil_container_crate_small_empty03", new Vector3(2.95f, 0.68f, -2.0f), -20f),
            ("Forge/Forge_Props/fi_vil_forge_toolbox_full", new Vector3(1.0f, 0f, 2.1f), 90f),
            ("Forge/Forge_Blades/fi_vil_forge_weaponrack3_full", new Vector3(-0.7f, 0f, 2.39f), 90f),   // on the north wall
            ("Props/Shields/fi_vil_shield04_a", new Vector3(-0.2f, 1.45f, -2.39f), 270f),             // on the south wall
            ("Props/Shields/fi_vil_shield08_b", new Vector3(-2.6f, 1.6f, -2.39f), 270f),
            ("Props/Lighting/WallMounted/fi_vil_light_candle_wall02_lit_b", new Vector3(1.2f, 0f, -2.39f), 270f),
            ("Props/Lighting/WallMounted/fi_vil_light_candle_wall02_lit_b", new Vector3(1.6f, 0f, 2.39f), 90f),
            ("Props/Lighting/WallMounted/fi_vil_light_candle_wall02_lit_b", new Vector3(-3.64f, 0f, -0.3f), 0f),
        };

        // The cottage's outside walls are one-sided and it has no floor, so it gets an inner room from the Blacksmith's Forge
        // pack (the same pieces the smithy's room is made of): 2.5 m wood floor tiles, plastered walls, wood ceiling.
        // Room = 3 x 2 tiles (7.5 x 5 m). Wall piece yaw: 0 = west edge of its tile, 90 north, 180 east, 270 south;
        // the corner piece at yaw 0 covers west + south. The doorway piece sits where the cottage's door is (east, north tile).
        static readonly (string path, Vector3 pos, float yaw)[] HouseRoom =
        {
            ("Walls/wall_01/fi_vil_wall01_02", new Vector3(-2.5f, 0f, -1.25f), 0f),     // SW corner
            ("Walls/wall_01/fi_vil_wall01_02", new Vector3(-2.5f, 0f, 1.25f), 90f),     // NW corner
            ("Walls/wall_01/fi_vil_wall01_02", new Vector3(2.5f, 0f, -1.25f), 270f),    // SE corner
            ("Walls/wall_01/fi_vil_wall01_04", new Vector3(2.5f, 0f, 1.25f), 180f),     // doorway (east)
            ("Walls/wall_01/fi_vil_wall01_01", new Vector3(2.5f, 0f, 1.25f), 90f),      // north
            ("Walls/wall_01/fi_vil_wall01_01", new Vector3(0f, 0f, 1.25f), 90f),        // north
            ("Walls/wall_01/fi_vil_wall01_01", new Vector3(0f, 0f, -1.25f), 270f),      // south
        };

        static void BuildHouseRoom(Transform inside, StringBuilder log)
        {
            var room = new GameObject("Room").transform;
            room.SetParent(inside, false);
            int n = 0;
            foreach (var x in new[] { -2.5f, 0f, 2.5f })
                foreach (var z in new[] { -1.25f, 1.25f })
                {
                    var f = PlacePrefab(room, FP + "Floors/fi_vil_floor_wood04.prefab", null, log);
                    if (f) { f.transform.localPosition = new Vector3(x, 0.01f, z); n++; }
                    var c = PlacePrefab(room, FP + "Floors/fi_vil_floor_wood04.prefab", null, log);   // ceiling: same tile turned face-down
                    if (c) { c.transform.localPosition = new Vector3(x, 3f, z); c.transform.localRotation = Quaternion.Euler(0f, 0f, 180f); n++; }
                }
            foreach (var (path, pos, yaw) in HouseRoom)
            {
                var w = PlacePrefab(room, FP + path + ".prefab", null, log);
                if (!w) continue;
                // 4 cm in from the tile edge so the plaster never flickers against the cottage's outer wall
                var q = Quaternion.Euler(0f, yaw, 0f);
                w.transform.localPosition = pos + q * new Vector3(0.04f, 0f, path.EndsWith("_02") ? 0.04f : 0f);
                w.transform.localRotation = q;
                n++;
            }
            log.AppendLine($"house room: {n} floor / wall / ceiling pieces");
        }

        static void FurnishHouse(Transform house, StringBuilder log)
        {
            var inside = new GameObject("Interior").transform;
            inside.SetParent(house, false);
            BuildHouseRoom(inside, log);
            int n = 0;
            foreach (var (path, pos, yaw) in HouseProps)
            {
                var go = PlacePrefab(inside, FP + path + ".prefab", null, log);
                if (!go) continue;
                go.transform.localPosition = pos; go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
                n++;
            }
            log.AppendLine($"house interior: {n} pieces (table, stools, carpet, candles, barrels, crates, weapon rack, shields)");
        }

        // ================================================================== layout <-> scene
        static int Spawn(Transform root, Layout L, StringBuilder log)
        {
            int n = 0;
            var byPath = new Dictionary<string, Transform> { [""] = root };
            // parents before children: shorter paths first
            foreach (var e in L.items.OrderBy(i => string.IsNullOrEmpty(i.parent) ? 0 : i.parent.Count(c => c == '/') + 1))
            {
                var parent = Resolve(root, byPath, e.parent);
                GameObject go;
                if (string.IsNullOrEmpty(e.prefab)) { go = new GameObject(e.name); go.transform.SetParent(parent, false); }
                else
                {
                    var a = AssetDatabase.LoadAssetAtPath<GameObject>(e.prefab);
                    if (!a) { log.AppendLine("missing prefab (skipped): " + e.prefab); continue; }
                    go = (GameObject)PrefabUtility.InstantiatePrefab(a, parent);
                    go.name = e.name;
                }
                go.transform.localPosition = e.pos; go.transform.localRotation = Quaternion.Euler(e.rot); go.transform.localScale = e.scale;
                byPath[Join(e.parent, e.name)] = go.transform;
                n++;
            }
            foreach (var l in L.lights)
            {
                var parent = Resolve(root, byPath, l.parent);
                var go = new GameObject(l.name); go.transform.SetParent(parent, false);
                go.transform.localPosition = l.pos; go.transform.localRotation = Quaternion.Euler(l.rot);
                var li = go.AddComponent<Light>();
                li.type = l.type == "spot" ? LightType.Spot : LightType.Point;
                go.AddComponent<UnityEngine.Rendering.HighDefinition.HDAdditionalLightData>();
                li.color = l.color; li.intensity = l.intensity; li.range = l.range; li.spotAngle = l.angle > 0 ? l.angle : 30f;
                li.shadows = l.shadows ? LightShadows.Soft : LightShadows.None;
                n++;
            }
            return n;
        }

        static string Join(string a, string b) => string.IsNullOrEmpty(a) ? b : a + "/" + b;

        static Transform Resolve(Transform root, Dictionary<string, Transform> byPath, string path)
        {
            if (string.IsNullOrEmpty(path)) return root;
            if (byPath.TryGetValue(path, out var t) && t) return t;
            var f = root.Find(path);   // something inside a building prefab (e.g. a part of the forge)
            if (f) { byPath[path] = f; return f; }
            // missing parent: make an empty one so nothing is lost
            int k = path.LastIndexOf('/');
            var p = Resolve(root, byPath, k < 0 ? "" : path.Substring(0, k));
            var go = new GameObject(k < 0 ? path : path.Substring(k + 1)); go.transform.SetParent(p, false);
            byPath[path] = go.transform;
            return go.transform;
        }

        static void OnSaved(Scene scene)
        {
            if (!EditorPrefs.GetBool(PrefAuto, true) || EditorApplication.isPlayingOrWillChangePlaymode) return;
            var r = Root();
            if (!r || r.gameObject.scene != scene) return;
            string msg = Record("auto");
            if (msg != null && !msg.StartsWith("[Blacksmith] nothing")) Debug.Log(msg);
        }

        /// Writes the place as it is in the scene to layout.json.
        public static string Record(string mode)
        {
            if (busy) return null;
            var root = Root();
            if (!root) return "[Blacksmith] no SmileMap/" + RootName + " in the scene - nothing saved";
            busy = true;
            try
            {
                var log = new StringBuilder();
                int adopted = AdoptStrays(root, log);
                var now = new Layout();
                Walk(root, "", now);
                var before = Load(out string err);
                if (err != null) return "[Blacksmith] " + err + " - nothing saved, layout.json left as it is";
                before = before ?? new Layout();

                var oldNames = new HashSet<string>(before.items.Select(i => Join(i.parent, i.name)).Concat(before.lights.Select(l => "light:" + Join(l.parent, l.name))));
                var newNames = new HashSet<string>(now.items.Select(i => Join(i.parent, i.name)).Concat(now.lights.Select(l => "light:" + Join(l.parent, l.name))));
                var gone = oldNames.Except(newNames).ToList();
                var added = newNames.Except(oldNames).ToList();
                if (gone.Count >= 4 && gone.Count > oldNames.Count / 4)
                {
                    bool ok = mode == "manual" && EditorUtility.DisplayDialog("Blacksmith place: remove " + gone.Count + " pieces?",
                        gone.Count + " pieces in layout.json are no longer in the scene:\n\n" + string.Join("\n", gone.Take(20)) + (gone.Count > 20 ? "\n..." : "") +
                        "\n\nRemove them from layout.json?", "Remove", "Keep");
                    if (!ok) return "[Blacksmith] " + gone.Count + " pieces are missing from the scene at once - layout.json NOT changed (safety). If you really deleted them, use Tools > Smile Map > Blacksmith Place > Save layout now.";
                }
                string a = JsonUtility.ToJson(before, true), b = JsonUtility.ToJson(now, true);
                if (a == b) return "[Blacksmith] nothing to save - scene and layout.json agree";
                Directory.CreateDirectory(Dir);
                if (File.Exists(LayoutFile))
                {
                    Directory.CreateDirectory(BackupDir);
                    File.Copy(LayoutFile, Path.Combine(BackupDir, "layout_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".json"), true);
                    foreach (var f in new DirectoryInfo(BackupDir).GetFiles("layout_*.json").OrderByDescending(f => f.Name).Skip(30)) try { f.Delete(); } catch { }
                }
                string tmp = LayoutFile + ".tmp";
                File.WriteAllText(tmp, b);
                if (File.Exists(LayoutFile)) File.Replace(tmp, LayoutFile, null); else File.Move(tmp, LayoutFile);

                foreach (var n in added) log.AppendLine("  + " + n);
                foreach (var n in gone) log.AppendLine("  - " + n);
                string sum = $"[Blacksmith] {mode}: layout.json saved ({now.items.Count} pieces, {now.lights.Count} lights; {added.Count} new, {gone.Count} removed{(adopted > 0 ? ", " + adopted + " moved in from the top of the Hierarchy" : "")}, moved/rotated pieces updated)";
                File.AppendAllText(LogFile, "=== " + DateTime.Now + " ===\n" + sum + "\n" + log + "\n");
                if (adopted > 0)
                {
                    var sc = root.gameObject.scene;
                    EditorSceneManager.MarkSceneDirty(sc);
                    if (mode == "auto") EditorApplication.delayCall += () => { if (sc.IsValid() && sc.isDirty && !EditorApplication.isPlaying) EditorSceneManager.SaveScene(sc); };
                }
                return sum + "\n" + log;
            }
            catch (Exception e) { return "[Blacksmith] save failed: " + e.Message; }
            finally { busy = false; }
        }

        static void Walk(Transform node, string path, Layout L)
        {
            foreach (Transform c in node)
            {
                var go = c.gameObject;
                if (PrefabUtility.IsOutermostPrefabInstanceRoot(go))
                {
                    L.items.Add(new Entry { name = c.name, prefab = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go), parent = path, pos = c.localPosition, rot = c.localEulerAngles, scale = c.localScale });
                    // pieces you added inside a building prefab (the house Interior, a lamp on the forge wall...)
                    WalkAdded(c, Join(path, c.name), L);
                    continue;
                }
                if (PrefabUtility.IsPartOfPrefabInstance(go)) continue;
                var li = c.GetComponent<Light>();
                if (li && (li.type == LightType.Point || li.type == LightType.Spot))
                {
                    L.lights.Add(new LightEntry { name = c.name, parent = path, type = li.type == LightType.Spot ? "spot" : "point", pos = c.localPosition, rot = c.localEulerAngles, color = li.color, intensity = li.intensity, range = li.range, angle = li.spotAngle, shadows = li.shadows != LightShadows.None });
                    continue;
                }
                L.items.Add(new Entry { name = c.name, prefab = "", parent = path, pos = c.localPosition, rot = c.localEulerAngles, scale = c.localScale });
                Walk(c, Join(path, c.name), L);
            }
        }

        // children of a prefab instance that were added by hand (or by the build), at any depth inside it
        static void WalkAdded(Transform inst, string instPath, Layout L)
        {
            foreach (var t in inst.GetComponentsInChildren<Transform>(true))
            {
                if (t == inst || !PrefabUtility.IsAddedGameObjectOverride(t.gameObject)) continue;
                if (t.parent != inst && PrefabUtility.IsAddedGameObjectOverride(t.parent.gameObject)) continue;   // handled with its added parent
                string parentPath = instPath + PathInside(inst, t.parent);
                WalkOne(t, parentPath, L);
            }
        }

        static void WalkOne(Transform c, string path, Layout L)
        {
            var go = c.gameObject;
            if (PrefabUtility.IsAnyPrefabInstanceRoot(go))
            {
                L.items.Add(new Entry { name = c.name, prefab = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go), parent = path, pos = c.localPosition, rot = c.localEulerAngles, scale = c.localScale });
                return;
            }
            var li = c.GetComponent<Light>();
            if (li && (li.type == LightType.Point || li.type == LightType.Spot))
            {
                L.lights.Add(new LightEntry { name = c.name, parent = path, type = li.type == LightType.Spot ? "spot" : "point", pos = c.localPosition, rot = c.localEulerAngles, color = li.color, intensity = li.intensity, range = li.range, angle = li.spotAngle, shadows = li.shadows != LightShadows.None });
                return;
            }
            L.items.Add(new Entry { name = c.name, prefab = "", parent = path, pos = c.localPosition, rot = c.localEulerAngles, scale = c.localScale });
            foreach (Transform ch in c) WalkOne(ch, Join(path, c.name), L);
        }

        static string PathInside(Transform top, Transform t)
        {
            var parts = new List<string>();
            for (var p = t; p != null && p != top; p = p.parent) parts.Insert(0, p.name);
            return parts.Count == 0 ? "" : "/" + string.Join("/", parts);
        }

        // ------------------------------------------------------------------ strays at the top of the Hierarchy
        static Bounds LocalBounds(Transform b)
        {
            bool has = false; var lb = new Bounds();
            foreach (var r in b.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer) continue;
                var rb = r.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var p = b.InverseTransformPoint(new Vector3(i % 2 == 0 ? rb.min.x : rb.max.x, (i / 2) % 2 == 0 ? rb.min.y : rb.max.y, i < 4 ? rb.min.z : rb.max.z));
                    if (!has) { lb = new Bounds(p, Vector3.zero); has = true; } else lb.Encapsulate(p);
                }
            }
            return lb;
        }

        static bool Inside(Transform b, Bounds lb, Vector3 world, float pad)
        {
            var p = b.InverseTransformPoint(world);
            return p.x > lb.min.x - pad && p.x < lb.max.x + pad && p.z > lb.min.z - pad && p.z < lb.max.z + pad && p.y > lb.min.y - 1f && p.y < lb.max.y + 1f;
        }

        static int AdoptStrays(Transform root, StringBuilder log)
        {
            var buildings = new List<(Transform t, Bounds lb, Transform into)>();
            foreach (var n in new[] { HouseName, ForgeName })
            {
                var b = root.Find(n); if (!b) continue;
                var into = n == HouseName ? (b.Find("Interior") ?? b) : b;
                buildings.Add((b, LocalBounds(b), into));
            }
            if (buildings.Count == 0) return 0;
            int n2 = 0;
            foreach (var go in root.gameObject.scene.GetRootGameObjects())
            {
                if (!PrefabUtility.IsOutermostPrefabInstanceRoot(go) || go.CompareTag("Player") || go.name.StartsWith("_")) continue;
                var p = go.transform.position;
                Transform target = null;
                foreach (var (t, lb, into) in buildings) if (Inside(t, lb, p, 0.5f)) { target = into; break; }
                if (!target && buildings.Any(bb => Inside(bb.t, bb.lb, p, 12f))) target = root;   // in the yard around them
                if (!target) continue;
                Undo.SetTransformParent(go.transform, target, "Blacksmith: adopt hand-placed prop");
                log.AppendLine("  > " + go.name + ": was at the top of the Hierarchy -> moved under " + target.name);
                n2++;
            }
            return n2;
        }

        // ================================================================== ground (trees, ferns, grass)
        static void ClearGround(Transform root, Terrain t, StringBuilder log)
        {
            if (File.Exists(GroundFile)) { log.AppendLine("ground: already cleared earlier (backup exists) - left as it is"); return; }
            var boxes = new List<(Transform t, Bounds lb)>();
            foreach (var n in new[] { HouseName, ForgeName }) { var b = root.Find(n); if (b) boxes.Add((b, LocalBounds(b))); }
            if (boxes.Count == 0) return;
            bool Clear(Vector3 w) { foreach (var (b, lb) in boxes) if (Inside(b, lb, new Vector3(w.x, b.position.y, w.z), ClearPad)) return true; return false; }

            var td = t.terrainData; var tp = t.transform.position;
            int res = td.detailResolution; float cell = td.size.x / res;
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            foreach (var (b, lb) in boxes)
                for (int i = 0; i < 4; i++)
                {
                    var w = b.TransformPoint(new Vector3(i % 2 == 0 ? lb.min.x - ClearPad : lb.max.x + ClearPad, 0, i < 2 ? lb.min.z - ClearPad : lb.max.z + ClearPad));
                    minX = Mathf.Min(minX, w.x); maxX = Mathf.Max(maxX, w.x); minZ = Mathf.Min(minZ, w.z); maxZ = Mathf.Max(maxZ, w.z);
                }
            int x0 = Mathf.Clamp(Mathf.FloorToInt((minX - tp.x) / cell), 0, res - 1), x1 = Mathf.Clamp(Mathf.CeilToInt((maxX - tp.x) / cell), 0, res - 1);
            int y0 = Mathf.Clamp(Mathf.FloorToInt((minZ - tp.z) / cell), 0, res - 1), y1 = Mathf.Clamp(Mathf.CeilToInt((maxZ - tp.z) / cell), 0, res - 1);
            int w2 = x1 - x0 + 1, h = y1 - y0 + 1, layers = td.detailPrototypes.Length;

            Directory.CreateDirectory(Dir);
            int cells = 0, trees = 0;
            using (var bw = new BinaryWriter(File.Create(GroundFile)))
            {
                bw.Write(1); bw.Write(t.name); bw.Write(x0); bw.Write(y0); bw.Write(w2); bw.Write(h); bw.Write(layers);
                for (int l = 0; l < layers; l++)
                {
                    var d = td.GetDetailLayer(x0, y0, w2, h, l);
                    for (int y = 0; y < h; y++) for (int x = 0; x < w2; x++) bw.Write(d[y, x]);
                    bool changed = false;
                    for (int y = 0; y < h; y++) for (int x = 0; x < w2; x++)
                        if (d[y, x] != 0 && Clear(new Vector3(tp.x + (x0 + x + 0.5f) * cell, 0, tp.z + (y0 + y + 0.5f) * cell))) { d[y, x] = 0; changed = true; cells++; }
                    if (changed) td.SetDetailLayer(x0, y0, l, d);
                }
                var keep = new List<TreeInstance>(); var gone = new List<TreeInstance>();
                foreach (var ti in td.treeInstances) (Clear(Vector3.Scale(ti.position, td.size) + tp) ? gone : keep).Add(ti);
                bw.Write(gone.Count);
                foreach (var ti in gone)
                {
                    bw.Write(ti.position.x); bw.Write(ti.position.y); bw.Write(ti.position.z); bw.Write(ti.widthScale); bw.Write(ti.heightScale);
                    bw.Write(ti.rotation); bw.Write(ti.prototypeIndex); bw.Write(ti.color.r); bw.Write(ti.color.g); bw.Write(ti.color.b); bw.Write(ti.color.a);
                    bw.Write(ti.lightmapColor.r); bw.Write(ti.lightmapColor.g); bw.Write(ti.lightmapColor.b); bw.Write(ti.lightmapColor.a);
                }
                if (gone.Count > 0) { td.SetTreeInstances(keep.ToArray(), false); trees = gone.Count; }
            }
            EditorUtility.SetDirty(td);
            AssetDatabase.SaveAssetIfDirty(td);
            log.AppendLine($"ground: cleared {cells} grass cells and {trees} trees/ferns inside the two buildings (backup in SmileReports/blacksmith)");
        }

        static string RestoreGround()
        {
            if (!File.Exists(GroundFile)) return "no ground backup - nothing to put back";
            using (var br = new BinaryReader(File.OpenRead(GroundFile)))
            {
                br.ReadInt32(); string tn = br.ReadString();
                var t = Terrain.activeTerrains.FirstOrDefault(x => x.name == tn);
                if (!t) return "ground backup is for " + tn + ", which isn't loaded - backup kept";
                var td = t.terrainData;
                int x0 = br.ReadInt32(), y0 = br.ReadInt32(), w = br.ReadInt32(), h = br.ReadInt32(), layers = br.ReadInt32();
                for (int l = 0; l < layers; l++)
                {
                    var d = new int[h, w];
                    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) d[y, x] = br.ReadInt32();
                    if (l < td.detailPrototypes.Length) td.SetDetailLayer(x0, y0, l, d);
                }
                int n = br.ReadInt32();
                var list = td.treeInstances.ToList();
                for (int i = 0; i < n; i++)
                    list.Add(new TreeInstance
                    {
                        position = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle()), widthScale = br.ReadSingle(), heightScale = br.ReadSingle(),
                        rotation = br.ReadSingle(), prototypeIndex = br.ReadInt32(),
                        color = new Color32(br.ReadByte(), br.ReadByte(), br.ReadByte(), br.ReadByte()),
                        lightmapColor = new Color32(br.ReadByte(), br.ReadByte(), br.ReadByte(), br.ReadByte())
                    });
                if (n > 0) td.SetTreeInstances(list.ToArray(), false);
                EditorUtility.SetDirty(td);
                AssetDatabase.SaveAssetIfDirty(td);
            }
            File.Delete(GroundFile);
            return "trees, ferns and grass at the blacksmith place put back";
        }

        static Layout Load(out string error)
        {
            error = null;
            if (!File.Exists(LayoutFile)) return null;
            try
            {
                var txt = File.ReadAllText(LayoutFile);
                var L = JsonUtility.FromJson<Layout>(txt);
                if (L == null || (L.items == null && txt.Length > 100)) { error = "layout.json could not be read (broken JSON?)"; return null; }
                L.items = L.items ?? new List<Entry>(); L.lights = L.lights ?? new List<LightEntry>();
                return L;
            }
            catch (Exception e) { error = "layout.json could not be read: " + e.Message; return null; }
        }
    }
}
