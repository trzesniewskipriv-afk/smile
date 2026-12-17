// Tools > Smile Cyberfarm > 3. Build farm (layout.json)
// Builds the mad scientist's cyberfarm from SmileReports/cyberfarm/layout.json:
//   terrain (trees cleared - rocks kept -, pads flattened, grass cleared, hole for the lab stairs),
//   buildings + props (prefabs, local to their building when "parent" is set), lights, cables, stairs,
//   Tesla coil / Jacob's ladder arcs, local lighting volumes, 40 lost & friendly wandering robots, preview renders.
// Re-running is safe: the farm root is rebuilt and the terrain is restored from the first backup before editing.
// Tools > Smile Cyberfarm > 9. Remove farm + restore terrain  puts everything back.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SmileMap;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SmileFarm.EditorTools
{
    [Serializable] public class FCircle { public float x, z, r; }
    [Serializable] public class FRect { public float x, z, w = 10f, d = 10f, rot, y = -9999f, blend = 4f; }

    [Serializable]
    public class FItem
    {
        public string name = "", prefab = "", group = "", parent = "", ground = "snap", fx = "", material = "", primitive = "";
        public Vector3 pos, rot, scale3;
        public float rotY, scale = 1f, yOff;
        public bool isStatic;
    }

    [Serializable]
    public class FLight
    {
        public string name = "", parent = "", group = "", type = "point", fx = "", ground = "abs";
        public Vector3 pos, rot;
        public Color color = Color.white;
        public float intensity = 1500f, range = 12f, angle = 70f, yOff;
        public bool shadows;
    }

    [Serializable]
    public class FCable
    {
        public string name = "", parent = "", from = "", to = "", material = "";
        public Vector3 a, b;
        public float sag = 0.4f, radius = 0.025f;
    }

    [Serializable]
    public class FStair
    {
        public string name = "", parent = "", material = "";
        public Vector3 top;
        public float rotY, width = 1.6f, rise = 0.18f, run = 0.3f;
        public int steps = 16;
        public bool rails = true;
    }

    [Serializable]
    public class FArc
    {
        public string name = "", parent = "", group = "", kind = "Tesla", ground = "abs";
        public Vector3 pos;
        public float rotY, radius = 1.4f, height = 1.2f, width = 0.03f, light = 5000f, glow = 6f, yOff;
        public Color color = new Color(0.55f, 0.75f, 1f, 1f);
        public bool build = true;
    }

    [Serializable]
    public class FVolume
    {
        public string name = "", parent = "";
        public Vector3 pos, size = new Vector3(10f, 5f, 10f);
        public float rotY, indirect = 1f, reflections = 1f, expMin = -99f, expMax = -99f, priority = 20f, blend = 1.5f;
    }

    [Serializable]
    public class FRobot
    {
        public string prefab = "", mode = "Walker", controller = "", idleClip = "", walkClip = "", head = "";
        public float speed = 1f, hover = 1.5f, scale = 1f, yOff, weight = 1f, roam = 45f, modelYaw;
    }

    [Serializable]
    public class FWander
    {
        public int count = 40, seed = 7;
        public Vector3 center = new Vector3(2048f, 0f, 2048f), avoidCenter;
        public float radius = 1900f, minSpacing = 70f, avoidRadius = 60f, maxSlope = 20f;
        public FRobot[] robots;
    }

    [Serializable]
    public class FShot
    {
        public string file = "", at = "";
        public Vector3 pos, look;
        public float fov = 60f;
        public int w = 1600, h = 900;
        public bool snap;
    }

    [Serializable]
    public class FLayout
    {
        public string root = "MadScientistCyberfarm";
        public Vector3 center;
        public FCircle[] clearTrees;
        public FRect[] clearTreesRect, flatten, clearDetails, holes, removeRocks;
        public FCircle[] clearDetailsCircle;
        public FItem[] items;
        public FLight[] lights;
        public FCable[] cables;
        public FStair[] stairs;
        public FArc[] arcs;
        public FVolume[] volumes;
        public FWander wander;
        public FShot[] shots;
        public bool save = true;
    }

    public static class CyberfarmBuild
    {
        static string LayoutPath => Path.Combine(CyberfarmScan.ReportDir, "layout.json");
        static StringBuilder Log = new StringBuilder();
        static Dictionary<string, Transform> Named = new Dictionary<string, Transform>();
        static Transform Root;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        [MenuItem("Tools/Smile Cyberfarm/3. Build farm (layout.json)", priority = 4)]
        public static void BuildMenu() => Build(true);

        public static void ShotsMenu()
        {
            var L = Load();
            if (L == null) return;
            Log = new StringBuilder();
            Root = SceneManager.GetActiveScene().GetRootGameObjects().Where(g => g.name == L.root).Select(g => g.transform).FirstOrDefault();
            RenderShots(L);
            File.WriteAllText(Path.Combine(CyberfarmScan.ReportDir, "shots_log.txt"), Log.ToString());
            File.WriteAllText(Path.Combine(CyberfarmScan.ReportDir, "shots_done.txt"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        }

        public static void RemoveMenu()
        {
            var L = Load();
            string rootName = L != null ? L.root : "MadScientistCyberfarm";
            var scene = SceneManager.GetActiveScene();
            foreach (var old in scene.GetRootGameObjects().Where(x => x.name == rootName).ToList()) Object.DestroyImmediate(old);
            var sb = new StringBuilder();
            if (CyberfarmTerrain.HasBackup) CyberfarmTerrain.Restore(sb);
            EditorSceneManager.MarkSceneDirty(scene);
            File.WriteAllText(Path.Combine(CyberfarmScan.ReportDir, "remove_log.txt"), sb.ToString());
            Debug.Log("[Cyberfarm] farm removed, terrain restored (save the scene to keep it)");
        }

        static FLayout Load()
        {
            if (!File.Exists(LayoutPath)) { Debug.LogWarning("[Cyberfarm] no layout file: " + LayoutPath); return null; }
            return JsonUtility.FromJson<FLayout>(File.ReadAllText(LayoutPath));
        }

        static void Progress(string what, float f) => EditorUtility.DisplayProgressBar("Cyberfarm build", what, f);

        public static void Build(bool withShots)
        {
            var t0 = DateTime.Now;
            Log = new StringBuilder();
            Named = new Dictionary<string, Transform>();
            Log.AppendLine($"Cyberfarm build {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            var L = Load();
            if (L == null) return;
            var scene = SceneManager.GetActiveScene();
            try
            {
                if (!scene.path.EndsWith("SmileMap.unity")) throw new Exception("Open Assets/SmileMap/SmileMap.unity first (active scene: " + scene.path + ")");
                Progress("Backups", 0.02f);
                BackupOnce(scene, L.center);
                if (CyberfarmTerrain.HasBackup) CyberfarmTerrain.Restore(Log); else CyberfarmTerrain.Capture(L.center, Log);
                foreach (var old in scene.GetRootGameObjects().Where(g => g.name == L.root).ToList()) Object.DestroyImmediate(old);

                Progress("Trees", 0.05f);
                Log.AppendLine("trees removed (rocks kept): " + CyberfarmTerrain.RemoveTrees(L.clearTrees ?? new FCircle[0], L.clearTreesRect ?? new FRect[0]));
                Progress("Ground", 0.08f);
                Log.AppendLine(CyberfarmTerrain.Flatten(L.flatten ?? new FRect[0]));
                Log.AppendLine(CyberfarmTerrain.ClearDetails(L.clearDetails ?? new FRect[0], L.clearDetailsCircle ?? new FCircle[0]));
                Log.AppendLine(CyberfarmTerrain.CutHoles(L.holes ?? new FRect[0]));
                Log.AppendLine(CyberfarmTerrain.RemoveRocks(L.removeRocks ?? new FRect[0]));

                Root = new GameObject(L.root).transform;
                SceneManager.MoveGameObjectToScene(Root.gameObject, scene);

                var items = L.items ?? new FItem[0];
                for (int i = 0; i < items.Length; i++)
                {
                    if (i % 15 == 0) Progress("Placing " + items[i].name, 0.12f + 0.5f * i / Mathf.Max(1, items.Length));
                    try { PlaceItem(items[i]); }
                    catch (Exception e) { Log.AppendLine($"!! item {items[i].name}: {e.GetType().Name} {e.Message}"); }
                }
                // tall hangar: swap in the raised part meshes (lights/cables/volume heights come from layout.json)
                var hangarRoot = FindNamed("HangarRoot");
                if (hangarRoot) { try { CyberfarmHangarRaise.SwapMeshes(hangarRoot, Log); } catch (Exception e) { Log.AppendLine("!! hangar raise: " + e.Message); } }
                // the wood cabin ships without colliders: walls, floors, steps ramp and an opening door for Alex
                var cabinHouse = FindNamed("MadScientistHouse");
                if (cabinHouse) { try { CyberfarmCabinSetup.Apply(cabinHouse.gameObject, Log); } catch (Exception e) { Log.AppendLine("!! cabin setup: " + e.Message); } }
                Progress("Lights", 0.64f);
                foreach (var l in L.lights ?? new FLight[0]) { try { MakeLight(l); } catch (Exception e) { Log.AppendLine($"!! light {l.name}: {e.Message}"); } }
                Progress("Cables", 0.66f);
                foreach (var c in L.cables ?? new FCable[0]) { try { MakeCable(c); } catch (Exception e) { Log.AppendLine($"!! cable {c.name}: {e.Message}"); } }
                foreach (var s in L.stairs ?? new FStair[0]) { try { MakeStairs(s); } catch (Exception e) { Log.AppendLine($"!! stairs {s.name}: {e.Message}"); } }
                Progress("Lab machines", 0.68f);
                foreach (var a in L.arcs ?? new FArc[0]) { try { MakeArc(a); } catch (Exception e) { Log.AppendLine($"!! arc {a.name}: {e.Message}"); } }
                foreach (var v in L.volumes ?? new FVolume[0]) { try { MakeVolume(v); } catch (Exception e) { Log.AppendLine($"!! volume {v.name}: {e.Message}"); } }
                // lab walls + door + the Garden below, all in the 3D Free Modular Kit (needs LabVolume, so after volumes)
                Progress("Lab walls + Garden", 0.70f);
                try { CyberfarmLabLevels.Apply(Root, Log); } catch (Exception e) { Log.AppendLine("!! lab levels: " + e.Message); }
                Progress("Lost robots", 0.72f);
                if (L.wander != null && L.wander.count > 0) { try { PlaceWanderers(L.wander); } catch (Exception e) { Log.AppendLine("!! wanderers: " + e); } }

                EditorSceneManager.MarkSceneDirty(scene);
                if (L.save)
                {
                    AssetDatabase.SaveAssets();
                    Log.AppendLine("scene saved: " + EditorSceneManager.SaveScene(scene));
                }
                if (withShots) { Progress("Preview renders", 0.85f); RenderShots(L); }
            }
            catch (Exception e) { Log.AppendLine("EXCEPTION " + e); Debug.LogException(e); }
            finally
            {
                EditorUtility.ClearProgressBar();
                Log.AppendLine($"build done in {(DateTime.Now - t0).TotalSeconds:0}s");
                File.WriteAllText(Path.Combine(CyberfarmScan.ReportDir, "build_log.txt"), Log.ToString());
                File.WriteAllText(Path.Combine(CyberfarmScan.ReportDir, "build_done.txt"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            }
        }

        static void BackupOnce(Scene scene, Vector3 c)
        {
            string root = Path.Combine(Directory.GetParent(CyberfarmScan.ProjectDir).FullName, "smile_Backups");
            if (Directory.Exists(root) && Directory.GetDirectories(root, "pre_cyberfarm_*").Length > 0) return;
            string dest = Path.Combine(root, "pre_cyberfarm_" + DateTime.Now.ToString("yyyy-MM-dd_HHmm"));
            Directory.CreateDirectory(dest);
            var files = new List<string> { scene.path };
            foreach (var t in CyberfarmTerrain.TilesNear(c, CyberfarmTerrain.Region))
            {
                var p = AssetDatabase.GetAssetPath(t.terrainData);
                if (!string.IsNullOrEmpty(p)) files.Add(p);
            }
            foreach (var f in files)
            {
                string abs = Path.Combine(CyberfarmScan.ProjectDir, f);
                string to = Path.Combine(dest, f.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                File.Copy(abs, to, true);
                if (File.Exists(abs + ".meta")) File.Copy(abs + ".meta", to + ".meta", true);
            }
            File.WriteAllText(Path.Combine(dest, "README.txt"),
                "Copies of the scene and the terrain tiles made before the first cyberfarm build.\n" +
                "To restore by hand: close Unity, copy the Assets folder from your backup over your project Assets folder.\n" +
                "Easier: Tools > Smile Cyberfarm > 9. Remove farm + restore terrain.\n");
            Log.AppendLine("backup -> " + dest);
        }

        // ================================================================== placement helpers
        static float Ground(float x, float z) => CyberfarmScan.GroundY(x, z);

        static Transform Group(string name)
        {
            var g = Root.Find(name);
            if (!g) { g = new GameObject(name).transform; g.SetParent(Root, false); }
            return g;
        }

        static bool IsLocal(string parent) => !string.IsNullOrEmpty(parent) && Named.ContainsKey(parent);

        static Transform ParentOf(string parent, string group, string fallbackGroup)
        {
            if (!string.IsNullOrEmpty(parent))
            {
                if (Named.TryGetValue(parent, out var p)) return p;
                Log.AppendLine("  ?? parent not found: " + parent);
            }
            return Group(string.IsNullOrEmpty(group) ? fallbackGroup : group);
        }

        static Transform FindNamed(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (Named.TryGetValue(name, out var t) && t) return t;
            if (!Root) return null;
            return Root.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == name);
        }

        /// ground: "abs" (world y = pos.y + yOff), "snap" (y = terrain + yOff), "bottom" (renderers' lowest point on the terrain + yOff),
        ///         "align" (snap + tilt to the slope), "local" (parented: local pos), "on:<item>" (bottom on top of that item's bounds + yOff)
        static void Position(Transform t, string parent, Vector3 pos, Quaternion rot, string ground, float yOff)
        {
            ground = string.IsNullOrEmpty(ground) ? "snap" : ground;
            if (IsLocal(parent)) { t.localPosition = pos; t.localRotation = rot; }
            else { t.SetPositionAndRotation(pos, rot); }
            if (ground == "abs" && !IsLocal(parent)) t.position += Vector3.up * yOff;
            if (ground == "local") t.position += Vector3.up * yOff;
            if (ground == "snap" || ground == "align" || ground == "bottom")
            {
                var w = t.position; w.y = Ground(w.x, w.z) + yOff; t.position = w;
                if (ground == "align")
                {
                    var n = SFTerrain.Normal(w.x, w.z);
                    t.rotation = Quaternion.FromToRotation(Vector3.up, n) * t.rotation;
                }
                if (ground == "bottom")
                {
                    var b = CyberfarmScan.WorldBounds(t.gameObject);
                    if (b.size != Vector3.zero) t.position += Vector3.up * (Ground(w.x, w.z) + yOff - b.min.y);
                }
            }
            else if (ground.StartsWith("on:"))
            {
                var target = FindNamed(ground.Substring(3));
                if (target)
                {
                    var tb = CyberfarmScan.WorldBounds(target.gameObject);
                    var b = CyberfarmScan.WorldBounds(t.gameObject);
                    if (b.size != Vector3.zero) t.position += Vector3.up * (tb.max.y + yOff - b.min.y);
                }
                else Log.AppendLine("  ?? on: target not found " + ground);
            }
        }

        public static GameObject LoadPrefab(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go) return go;
            string file = Path.GetFileNameWithoutExtension(path);
            foreach (var g in AssetDatabase.FindAssets(file))
            {
                var p = AssetDatabase.GUIDToAssetPath(g);
                if (Path.GetFileNameWithoutExtension(p) == file && (p.EndsWith(".prefab") || p.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".obj", StringComparison.OrdinalIgnoreCase)))
                {
                    var a = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                    if (a) return a;
                }
            }
            return null;
        }

        static GameObject MakePrimitive(string kind)
        {
            PrimitiveType pt;
            switch (kind.ToLowerInvariant())
            {
                case "cylinder": pt = PrimitiveType.Cylinder; break;
                case "sphere": pt = PrimitiveType.Sphere; break;
                case "capsule": pt = PrimitiveType.Capsule; break;
                case "quad": pt = PrimitiveType.Quad; break;
                case "plane": pt = PrimitiveType.Plane; break;
                default: pt = PrimitiveType.Cube; break;
            }
            return GameObject.CreatePrimitive(pt);
        }

        static void PlaceItem(FItem it)
        {
            Transform parent = ParentOf(it.parent, it.group, "Props");
            GameObject go = null;
            if (!string.IsNullOrEmpty(it.prefab))
            {
                var src = LoadPrefab(it.prefab);
                if (src) go = (GameObject)PrefabUtility.InstantiatePrefab(src, parent);
                else
                {
                    Log.AppendLine($"  MISSING prefab {it.prefab} ({it.name})");
                    go = new GameObject((string.IsNullOrEmpty(it.name) ? "item" : it.name) + " (MISSING)");
                    go.transform.SetParent(parent, false);
                }
            }
            else if (!string.IsNullOrEmpty(it.primitive)) { go = MakePrimitive(it.primitive); go.transform.SetParent(parent, false); }
            else { go = new GameObject(); go.transform.SetParent(parent, false); }
            if (!string.IsNullOrEmpty(it.name) && !go.name.EndsWith("(MISSING)")) go.name = it.name;
            var rot = it.rot != Vector3.zero ? Quaternion.Euler(it.rot) : Quaternion.Euler(0f, it.rotY, 0f);
            if (it.scale3 != Vector3.zero) go.transform.localScale = it.scale3;
            else if (Mathf.Abs(it.scale - 1f) > 1e-4f && it.scale > 0f) go.transform.localScale = go.transform.localScale * it.scale;
            Position(go.transform, it.parent, it.pos, rot, it.ground, it.yOff);
            if (!string.IsNullOrEmpty(it.material)) ApplyMaterial(go, it.material);
            if (it.isStatic) SetStatic(go);
            if (!string.IsNullOrEmpty(it.fx)) ApplyFx(go, it.fx);
            if (!string.IsNullOrEmpty(it.name)) Named[it.name] = go.transform;
        }

        static void SetStatic(GameObject go)
        {
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.ReflectionProbeStatic);
        }

        static float Fl(string s, float d) => float.TryParse(s, NumberStyles.Float, Inv, out float v) ? v : d;
        static float F(string[] a, int i, float d) => a.Length > i ? Fl(a[i], d) : d;
        static string S(string[] a, int i, string d) => a.Length > i && a[i].Length > 0 ? a[i] : d;

        static Color ParseColor(string s)
        {
            var p = s.Split(',');
            return new Color(p.Length > 0 ? Fl(p[0], 1f) : 1f, p.Length > 1 ? Fl(p[1], 1f) : 1f, p.Length > 2 ? Fl(p[2], 1f) : 1f, p.Length > 3 ? Fl(p[3], 1f) : 1f);
        }

        static Vector3 Axis(string s) => s == "x" ? Vector3.right : s == "z" ? Vector3.forward : Vector3.up;

        static Material ParseMaterial(string spec)
        {
            if (string.IsNullOrEmpty(spec)) return null;
            if (spec.StartsWith("neon:")) return CyberfarmMaterials.Neon(ParseColor(spec.Substring(5)));
            if (spec.StartsWith("plain:"))
            {
                var p = spec.Split(':');   // plain:name:r,g,b:metallic:smoothness
                return CyberfarmMaterials.Plain(S(p, 1, "SF_Plain"), ParseColor(S(p, 2, "0.5,0.5,0.5")), F(p, 3, 0f), F(p, 4, 0.4f));
            }
            return AssetDatabase.LoadAssetAtPath<Material>(spec);
        }

        static void ApplyMaterial(GameObject go, string spec)
        {
            // "slot:<rendererNameContains>:<spec>" replaces only on matching renderers
            string filter = null;
            if (spec.StartsWith("only:"))
            {
                int k = spec.IndexOf(':', 5);
                if (k > 5) { filter = spec.Substring(5, k - 5).ToLowerInvariant(); spec = spec.Substring(k + 1); }
            }
            var m = ParseMaterial(spec);
            if (!m) { Log.AppendLine("  ?? material " + spec); return; }
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer || r is LineRenderer) continue;
                if (filter != null && !r.name.ToLowerInvariant().Contains(filter)) continue;
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = m;
                r.sharedMaterials = mats;
            }
        }

        static Transform Child(GameObject go, string name)
        {
            if (string.IsNullOrEmpty(name)) return go.transform;
            string n = name.ToLowerInvariant();
            return go.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name.ToLowerInvariant() == n)
                ?? go.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name.ToLowerInvariant().Contains(n))
                ?? go.transform;
        }

        static Renderer[] Renderers(GameObject go) => go.GetComponentsInChildren<Renderer>(true).Where(r => !(r is ParticleSystemRenderer) && !(r is LineRenderer)).ToArray();

        // fx tokens separated by ';'  (values inside a token separated by ':', colours as r,g,b)
        static void ApplyFx(GameObject go, string fx)
        {
            foreach (var raw in fx.Split(';'))
            {
                string tok = raw.Trim();
                if (tok.Length == 0) continue;
                var a = tok.Split(':');
                string k = a[0].ToLowerInvariant();
                try
                {
                    switch (k)
                    {
                        case "spin":   // spin:axis:deg[:child]
                        {
                            var sp = Child(go, S(a, 3, "")).gameObject.AddComponent<SFSpinner>();
                            sp.axis = Axis(S(a, 1, "y")); sp.degPerSec = F(a, 2, 30f);
                            break;
                        }
                        case "swing":  // swing:axis:speed:angle[:child]
                        {
                            var sp = Child(go, S(a, 4, "")).gameObject.AddComponent<SFSpinner>();
                            sp.axis = Axis(S(a, 1, "y")); sp.degPerSec = F(a, 2, 20f); sp.swing = true; sp.swingAngle = F(a, 3, 45f);
                            break;
                        }
                        case "hover":  // hover:amp:freq:yawSpeed
                        {
                            var h = go.AddComponent<SFHoverBob>();
                            h.amplitude = F(a, 1, 0.12f); h.frequency = F(a, 2, 0.5f); h.yawSpeed = F(a, 3, 0f);
                            break;
                        }
                        case "blink":
                        case "pulse":
                        case "flicker":   // blink:on:off | pulse:speed | flicker   (optional last value r,g,b = emissive colour)
                        {
                            var b = go.AddComponent<SFBlink>();
                            b.kind = k == "blink" ? SFBlink.Kind.Blink : k == "pulse" ? SFBlink.Kind.Pulse : SFBlink.Kind.Flicker;
                            if (k == "blink") { b.onTime = F(a, 1, 0.5f); b.offTime = F(a, 2, 0.5f); }
                            if (k == "pulse") b.speed = F(a, 1, 0.6f);
                            string col = a.Length > 1 && a[a.Length - 1].Contains(",") ? a[a.Length - 1] : null;
                            if (col != null) { b.emissive = ParseColor(col); b.emissiveRenderers = Renderers(go); }
                            break;
                        }
                        case "light":  // light:r,g,b:intensity:range:dy   point light above the object's bounds
                        case "spot":   // spot:r,g,b:intensity:range:angle:dy  spot light below the top, pointing down
                        {
                            var b = CyberfarmScan.WorldBounds(go);
                            var lgo = new GameObject(k == "spot" ? "Spot" : "Glow");
                            lgo.transform.SetParent(go.transform, true);
                            float dy = k == "spot" ? F(a, 5, -0.1f) : F(a, 4, 0.2f);
                            lgo.transform.position = new Vector3(b.center.x, (b.size == Vector3.zero ? go.transform.position.y : b.max.y) + dy, b.center.z);
                            if (k == "spot") lgo.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                            AddLight(lgo, k == "spot" ? "spot" : "point", ParseColor(S(a, 1, "1,1,1")), F(a, 2, 1500f), F(a, 3, 10f), k == "spot" ? F(a, 4, 70f) : 70f, k == "spot");
                            break;
                        }
                        case "patrol": // patrol:x1,z1,x2,z2,...:speed:height
                        {
                            var v = S(a, 1, "").Split(',').Select(x => Fl(x, 0f)).ToArray();
                            var pts = new List<Vector3>();
                            for (int i = 0; i + 1 < v.Length; i += 2) pts.Add(new Vector3(v[i], 0f, v[i + 1]));
                            var p = go.AddComponent<SFPatrol>();
                            p.points = pts.ToArray(); p.speed = F(a, 2, 2f); p.height = F(a, 3, 3f); p.followTerrain = true;
                            break;
                        }
                        case "kinematic":
                            foreach (var rb in go.GetComponentsInChildren<Rigidbody>(true)) rb.isKinematic = true;
                            break;
                        case "nocol":
                            foreach (var c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
                            break;
                        case "box":
                        {
                            var b = CyberfarmScan.WorldBounds(go);
                            var bc = go.AddComponent<BoxCollider>();
                            bc.center = go.transform.InverseTransformPoint(b.center);
                            var ls = go.transform.lossyScale;
                            bc.size = new Vector3(b.size.x / Mathf.Max(1e-4f, Mathf.Abs(ls.x)), b.size.y / Mathf.Max(1e-4f, Mathf.Abs(ls.y)), b.size.z / Mathf.Max(1e-4f, Mathf.Abs(ls.z)));
                            break;
                        }
                        case "static":
                            SetStatic(go);
                            break;
                        case "pose":   // pose:<asset path>|<clip name>:<time>
                        {
                            var clip = LoadClip(S(a, 1, ""));
                            if (clip) PoseFromClip(go, clip, F(a, 2, 0f)); else Log.AppendLine("  ?? pose clip " + S(a, 1, ""));
                            break;
                        }
                        case "armsdown":
                            ArmsDown(go);
                            break;
                        case "anim":   // anim:<controller path>
                        {
                            var ctrl = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(S(a, 1, ""));
                            var an = go.GetComponentInChildren<Animator>(true);
                            if (!an) an = go.AddComponent<Animator>();
                            if (ctrl) an.runtimeAnimatorController = ctrl;
                            an.applyRootMotion = false;
                            break;
                        }
                        case "clip":   // clip:<asset path>|<clip name>   looping single-state controller (idle pose loop)
                        {
                            string spec = tok.Substring(5);
                            var c0 = LoadClip(spec);
                            if (!c0) { Log.AppendLine("  ?? clip " + spec); break; }
                            var ctrl = MakeController("Clip_" + CyberfarmScan.Safe(Path.GetFileNameWithoutExtension(spec.Split('|')[0]) + "_" + c0.name), spec, null);
                            var an = go.GetComponentInChildren<Animator>(true);
                            if (!an) an = go.AddComponent<Animator>();
                            if (ctrl) an.runtimeAnimatorController = ctrl;
                            an.applyRootMotion = false;
                            // culling only works for skinned meshes; rigid robots (parts on bones) would freeze forever
                            an.cullingMode = an.GetComponentInChildren<SkinnedMeshRenderer>(true) != null ? AnimatorCullingMode.CullUpdateTransforms : AnimatorCullingMode.AlwaysAnimate;
                            CyberfarmRobotLife.Rebind(an, Log);   // Animator on the node the clip's bone paths start from
                            break;
                        }
                        case "noanim":
                            foreach (var an in go.GetComponentsInChildren<Animator>(true)) an.enabled = false;
                            break;
                        case "hide":   // hide:<child name part>  (disables matching child renderers, e.g. a floor we cut a hole into)
                        {
                            string part = S(a, 1, "").ToLowerInvariant();
                            foreach (var r in go.GetComponentsInChildren<Renderer>(true)) if (r.name.ToLowerInvariant().Contains(part)) r.enabled = false;
                            foreach (var c in go.GetComponentsInChildren<Collider>(true)) if (c.name.ToLowerInvariant().Contains(part)) c.enabled = false;
                            break;
                        }
                        default:
                            Log.AppendLine("  ?? fx " + tok);
                            break;
                    }
                }
                catch (Exception e) { Log.AppendLine($"  !! fx {tok} on {go.name}: {e.Message}"); }
            }
        }

        // ================================================================== poses
        static AnimationClip LoadClip(string spec)
        {
            if (string.IsNullOrEmpty(spec)) return null;
            var parts = spec.Split('|');
            var clips = AssetDatabase.LoadAllAssetsAtPath(parts[0]).OfType<AnimationClip>().Where(c => !c.name.StartsWith("__preview__")).ToList();
            if (parts.Length > 1)
                return clips.FirstOrDefault(c => c.name == parts[1]) ?? clips.FirstOrDefault(c => c.name.IndexOf(parts[1], StringComparison.OrdinalIgnoreCase) >= 0);
            return clips.FirstOrDefault();
        }

        static void PoseFromClip(GameObject go, AnimationClip clip, float time)
        {
            var all = go.GetComponentsInChildren<Transform>(true);
            var saved = new List<(Transform t, Vector3 p, Quaternion r, Vector3 s)>();
            bool started = false;
            try
            {
                if (!AnimationMode.InAnimationMode()) { AnimationMode.StartAnimationMode(); started = true; }
                AnimationMode.BeginSampling();
                AnimationMode.SampleAnimationClip(go, clip, Mathf.Clamp(time, 0f, clip.length));
                AnimationMode.EndSampling();
                foreach (var t in all) if (t != go.transform) saved.Add((t, t.localPosition, t.localRotation, t.localScale));
            }
            finally { if (started) AnimationMode.StopAnimationMode(); }
            foreach (var x in saved) { x.t.localPosition = x.p; x.t.localRotation = x.r; x.t.localScale = x.s; }
        }

        static bool SideMatch(string n, bool left)
        {
            n = n.ToLowerInvariant();
            if (left) return n.Contains("left") || n.Contains(" l ") || n.Contains("_l_") || n.EndsWith("_l") || n.EndsWith(".l") || n.EndsWith(" l") || n.StartsWith("l_") || n.Contains(":l_") || n.Contains("l upperarm");
            return n.Contains("right") || n.Contains(" r ") || n.Contains("_r_") || n.EndsWith("_r") || n.EndsWith(".r") || n.EndsWith(" r") || n.StartsWith("r_") || n.Contains(":r_") || n.Contains("r upperarm");
        }

        static Transform FindUpperArm(Transform[] all, bool left)
        {
            Transform best = null;
            foreach (var t in all)
            {
                string n = t.name.ToLowerInvariant();
                bool arm = n.Contains("upperarm") || n.Contains("upper_arm") || n.Contains("uparm") || (n.EndsWith("arm") && !n.Contains("fore") && !n.Contains("lower")) || n.EndsWith("arm_l") || n.EndsWith("arm_r") || n.EndsWith("arm.l") || n.EndsWith("arm.r");
                if (!arm || n.Contains("fore") || n.Contains("lower") || n.Contains("twist")) continue;
                if (!SideMatch(t.name, left)) continue;
                if (t.childCount == 0) continue;
                if (best == null || Depth(t) < Depth(best)) best = t;
            }
            return best;
        }

        static int Depth(Transform t) { int d = 0; while (t.parent) { d++; t = t.parent; } return d; }

        /// <summary>Rotates the upper arms so they lie along the body (rig-agnostic: works on world directions).</summary>
        static void ArmsDown(GameObject go)
        {
            var anim = go.GetComponentInChildren<Animator>(true);
            Transform lu = null, ru = null, hips = null, chest = null;
            if (anim && anim.isHuman)
            {
                lu = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm); ru = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
                hips = anim.GetBoneTransform(HumanBodyBones.Hips);
                chest = anim.GetBoneTransform(HumanBodyBones.Chest);
                if (!chest) chest = anim.GetBoneTransform(HumanBodyBones.Spine);
            }
            var all = go.GetComponentsInChildren<Transform>(true);
            if (!lu) lu = FindUpperArm(all, true);
            if (!ru) ru = FindUpperArm(all, false);
            if (!hips) hips = all.FirstOrDefault(t => t.name.ToLowerInvariant().Contains("pelvis") || t.name.ToLowerInvariant().Contains("hips"));
            if (!chest) chest = all.FirstOrDefault(t => { var n = t.name.ToLowerInvariant(); return n.Contains("chest") || n.Contains("spine2") || n.Contains("spine1") || n.Contains("neck"); });
            Vector3 down = hips && chest ? (hips.position - chest.position).normalized : -go.transform.up;
            int done = 0;
            foreach (var ua in new[] { lu, ru })
            {
                if (!ua) continue;
                Transform fore = null; int best = -1;
                foreach (Transform c in ua) { int n = c.GetComponentsInChildren<Transform>(true).Length; if (n > best) { best = n; fore = c; } }
                if (!fore) continue;
                Vector3 dir = (fore.position - ua.position).normalized;
                var want = Vector3.Slerp(dir, down, 0.85f).normalized;
                ua.rotation = Quaternion.FromToRotation(dir, want) * ua.rotation;
                done++;
            }
            Log.AppendLine($"  armsdown on {go.name}: {done} arms (upper arms: {(lu ? lu.name : "-")}, {(ru ? ru.name : "-")}; human={(anim && anim.isHuman)})");
        }

        // ================================================================== lights
        static Light AddLight(GameObject go, string type, Color color, float intensity, float range, float angle, bool shadows)
        {
            var l = go.GetComponent<Light>();
            if (!l) l = go.AddComponent<Light>();
            l.type = type == "spot" ? LightType.Spot : type == "dir" ? LightType.Directional : LightType.Point;
            if (!go.GetComponent<HDAdditionalLightData>()) go.AddComponent<HDAdditionalLightData>();
            l.color = color;
            l.range = range;
            if (l.type == LightType.Spot) { l.spotAngle = angle; l.innerSpotAngle = angle * 0.55f; }
            l.shadows = shadows ? LightShadows.Soft : LightShadows.None;
            try
            {
                var pi = typeof(Light).GetProperty("lightUnit");
                if (pi != null && pi.CanWrite && l.type != LightType.Directional) pi.SetValue(l, Enum.Parse(pi.PropertyType, "Lumen"));
            }
            catch { }
            l.intensity = intensity;
            return l;
        }

        static void MakeLight(FLight L)
        {
            var parent = ParentOf(L.parent, L.group, "Lights");
            var go = new GameObject(string.IsNullOrEmpty(L.name) ? "Light" : L.name);
            go.transform.SetParent(parent, false);
            Position(go.transform, L.parent, L.pos, Quaternion.Euler(L.rot), IsLocal(L.parent) && L.ground == "abs" ? "local" : L.ground, L.yOff);
            var l = AddLight(go, L.type, L.color, L.intensity, L.range, L.angle, L.shadows);
            if (!string.IsNullOrEmpty(L.fx)) ApplyFx(go, L.fx);
            if (!string.IsNullOrEmpty(L.name)) Named[L.name] = go.transform;
        }

        // ================================================================== cables (catenary tubes)
        static Material cableMat;
        static Material CableMat()
        {
            if (cableMat) return cableMat;
            cableMat = CyberfarmMaterials.Plain("SF_CableRubber", new Color(0.035f, 0.035f, 0.04f, 1f), 0f, 0.35f);
            cableMat.SetFloat("_DoubleSidedEnable", 1f);
            HDMaterial.ValidateMaterial(cableMat);
            EditorUtility.SetDirty(cableMat);
            return cableMat;
        }

        static Mesh Tube(Vector3[] pts, float radius, int sides)
        {
            var verts = new List<Vector3>(); var norms = new List<Vector3>(); var uvs = new List<Vector2>(); var tris = new List<int>();
            for (int i = 0; i < pts.Length; i++)
            {
                Vector3 fwd = (i < pts.Length - 1 ? pts[i + 1] - pts[i] : pts[i] - pts[i - 1]).normalized;
                Vector3 side = Vector3.Cross(fwd, Vector3.up);
                if (side.sqrMagnitude < 1e-4f) side = Vector3.Cross(fwd, Vector3.right);
                side.Normalize();
                Vector3 up = Vector3.Cross(side, fwd);
                for (int s = 0; s <= sides; s++)
                {
                    float ang = s / (float)sides * Mathf.PI * 2f;
                    Vector3 n = side * Mathf.Cos(ang) + up * Mathf.Sin(ang);
                    verts.Add(pts[i] + n * radius); norms.Add(n); uvs.Add(new Vector2(s / (float)sides, i / (float)(pts.Length - 1)));
                }
            }
            int ring = sides + 1;
            for (int i = 0; i < pts.Length - 1; i++)
                for (int s = 0; s < sides; s++)
                {
                    int a0 = i * ring + s, a1 = a0 + 1, b0 = a0 + ring, b1 = b0 + 1;
                    tris.Add(a0); tris.Add(a1); tris.Add(b0);
                    tris.Add(a1); tris.Add(b1); tris.Add(b0);
                }
            var m = new Mesh();
            m.SetVertices(verts); m.SetNormals(norms); m.SetUVs(0, uvs); m.SetTriangles(tris, 0); m.RecalculateBounds();
            return m;
        }

        static void MakeCable(FCable c)
        {
            var parent = ParentOf(IsLocal(c.parent) ? c.parent : "", "", "Cables");
            var go = new GameObject(string.IsNullOrEmpty(c.name) ? "Cable" : c.name);
            go.transform.SetParent(parent, false);
            Vector3 a = c.a, b = c.b;
            var fa = FindNamed(c.from); var fb = FindNamed(c.to);
            if (fa) a = fa.TransformPoint(c.a); else if (IsLocal(c.parent)) a = parent.TransformPoint(c.a);
            if (fb) b = fb.TransformPoint(c.b); else if (IsLocal(c.parent)) b = parent.TransformPoint(c.b);
            if (!string.IsNullOrEmpty(c.from) && !fa) Log.AppendLine("  ?? cable from " + c.from);
            if (!string.IsNullOrEmpty(c.to) && !fb) Log.AppendLine("  ?? cable to " + c.to);
            var pts = new Vector3[18];
            for (int i = 0; i < pts.Length; i++)
            {
                float t = i / (float)(pts.Length - 1);
                var p = Vector3.Lerp(a, b, t);
                p.y -= c.sag * 4f * t * (1f - t);
                pts[i] = go.transform.InverseTransformPoint(p);
            }
            var mesh = Tube(pts, c.radius, 6);
            mesh.name = go.name;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            Material cm = string.IsNullOrEmpty(c.material) ? null : ParseMaterial(c.material);
            mr.sharedMaterial = cm ? cm : CableMat();
        }

        // ================================================================== stairs (metal, with an invisible ramp collider)
        static void MakeStairs(FStair s)
        {
            var parent = ParentOf(IsLocal(s.parent) ? s.parent : "", "", "Structures");
            var root = new GameObject(string.IsNullOrEmpty(s.name) ? "Stairs" : s.name).transform;
            root.SetParent(parent, false);
            if (IsLocal(s.parent)) { root.localPosition = s.top; root.localRotation = Quaternion.Euler(0f, s.rotY, 0f); }
            else root.SetPositionAndRotation(s.top, Quaternion.Euler(0f, s.rotY, 0f));
            var mat = string.IsNullOrEmpty(s.material) ? CyberfarmMaterials.Plain("SF_StairMetal", new Color(0.3f, 0.31f, 0.33f, 1f), 0.85f, 0.45f) : ParseMaterial(s.material);
            var yellow = CyberfarmMaterials.Plain("SF_HazardYellow", new Color(0.85f, 0.65f, 0.05f, 1f), 0.2f, 0.4f);
            float totalRise = s.steps * s.rise, totalRun = s.steps * s.run;
            for (int i = 0; i < s.steps; i++)
            {
                var st = GameObject.CreatePrimitive(PrimitiveType.Cube);
                st.name = "Step" + i;
                st.transform.SetParent(root, false);
                st.transform.localScale = new Vector3(s.width, 0.06f, s.run + 0.02f);
                st.transform.localPosition = new Vector3(0f, -(i + 1) * s.rise - 0.03f, (i + 0.5f) * s.run);
                st.GetComponent<Renderer>().sharedMaterial = i % 4 == 0 ? yellow : mat;
                Object.DestroyImmediate(st.GetComponent<Collider>());
            }
            float len = Mathf.Sqrt(totalRun * totalRun + totalRise * totalRise);
            float ang = Mathf.Atan2(totalRise, totalRun) * Mathf.Rad2Deg;
            foreach (float side in new[] { -1f, 1f })
            {
                var beam = GameObject.CreatePrimitive(PrimitiveType.Cube);
                beam.name = "Stringer";
                beam.transform.SetParent(root, false);
                beam.transform.localScale = new Vector3(0.08f, 0.28f, len);
                beam.transform.localRotation = Quaternion.Euler(ang, 0f, 0f);
                beam.transform.localPosition = new Vector3(side * (s.width * 0.5f + 0.04f), -totalRise * 0.5f - 0.12f, totalRun * 0.5f);
                beam.GetComponent<Renderer>().sharedMaterial = mat;
                Object.DestroyImmediate(beam.GetComponent<Collider>());
                if (s.rails)
                {
                    for (int i = 0; i <= s.steps; i += 4)
                    {
                        var post = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                        post.name = "RailPost";
                        post.transform.SetParent(root, false);
                        post.transform.localScale = new Vector3(0.05f, 0.5f, 0.05f);
                        post.transform.localPosition = new Vector3(side * (s.width * 0.5f + 0.04f), -i * s.rise + 0.5f, i * s.run);
                        post.GetComponent<Renderer>().sharedMaterial = yellow;
                        Object.DestroyImmediate(post.GetComponent<Collider>());
                    }
                    var rail = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    rail.name = "Rail";
                    rail.transform.SetParent(root, false);
                    rail.transform.localScale = new Vector3(0.05f, len * 0.5f, 0.05f);
                    rail.transform.localRotation = Quaternion.Euler(ang + 90f, 0f, 0f);
                    rail.transform.localPosition = new Vector3(side * (s.width * 0.5f + 0.04f), -totalRise * 0.5f + 1f, totalRun * 0.5f);
                    rail.GetComponent<Renderer>().sharedMaterial = yellow;
                    var rc = rail.GetComponent<Collider>(); if (rc) Object.DestroyImmediate(rc);
                    var wall = new GameObject("RailBlocker");
                    wall.transform.SetParent(root, false);
                    wall.transform.localPosition = new Vector3(side * (s.width * 0.5f + 0.06f), -totalRise * 0.5f + 0.5f, totalRun * 0.5f);
                    wall.transform.localRotation = Quaternion.Euler(ang, 0f, 0f);
                    wall.AddComponent<BoxCollider>().size = new Vector3(0.05f, 1.2f, len);
                }
            }
            var ramp = new GameObject("RampCollider");
            ramp.transform.SetParent(root, false);
            ramp.transform.localRotation = Quaternion.Euler(ang, 0f, 0f);
            ramp.transform.localPosition = new Vector3(0f, -totalRise * 0.5f - 0.05f - s.rise * 0.5f, totalRun * 0.5f);
            ramp.AddComponent<BoxCollider>().size = new Vector3(s.width, 0.1f, len + 0.3f);
            if (!string.IsNullOrEmpty(s.name)) Named[s.name] = root;
        }

        // ================================================================== Tesla coils, Jacob's ladders
        static void MakeArc(FArc a)
        {
            var parent = ParentOf(a.parent, a.group, "Lab FX");
            var root = new GameObject(string.IsNullOrEmpty(a.name) ? a.kind : a.name).transform;
            root.SetParent(parent, false);
            Position(root, a.parent, a.pos, Quaternion.Euler(0f, a.rotY, 0f), IsLocal(a.parent) && a.ground == "abs" ? "local" : a.ground, a.yOff);
            var dark = CyberfarmMaterials.Plain("SF_DarkMetal", new Color(0.12f, 0.12f, 0.13f, 1f), 0.9f, 0.5f);
            var copper = CyberfarmMaterials.Plain("SF_Copper", new Color(0.78f, 0.43f, 0.24f, 1f), 1f, 0.65f);
            var chrome = CyberfarmMaterials.Plain("SF_Chrome", new Color(0.85f, 0.86f, 0.88f, 1f), 1f, 0.92f);
            Vector3 emitter = Vector3.zero;
            if (a.build && a.kind == "Tesla")
            {
                Prim(root, PrimitiveType.Cylinder, "Base", new Vector3(0f, 0.15f, 0f), new Vector3(0.9f, 0.15f, 0.9f), dark, true);
                Prim(root, PrimitiveType.Cylinder, "Coil", new Vector3(0f, 0.3f + a.height * 0.5f, 0f), new Vector3(0.32f, a.height * 0.5f, 0.32f), copper, false);
                for (int i = 0; i < 6; i++) Prim(root, PrimitiveType.Cylinder, "Ring" + i, new Vector3(0f, 0.4f + a.height * (i + 0.5f) / 6f, 0f), new Vector3(0.36f, 0.01f, 0.36f), chrome, false);
                Prim(root, PrimitiveType.Sphere, "Torus", new Vector3(0f, 0.35f + a.height, 0f), new Vector3(0.9f, 0.28f, 0.9f), chrome, false);
                emitter = new Vector3(0f, 0.38f + a.height, 0f);
            }
            else if (a.build && a.kind == "Ladder")
            {
                Prim(root, PrimitiveType.Cube, "Base", new Vector3(0f, 0.25f, 0f), new Vector3(0.6f, 0.5f, 0.35f), dark, true);
                Prim(root, PrimitiveType.Cube, "Insulator", new Vector3(0f, 0.55f, 0f), new Vector3(0.3f, 0.1f, 0.12f), CyberfarmMaterials.Plain("SF_Porcelain", new Color(0.9f, 0.88f, 0.82f, 1f), 0f, 0.8f), false);
                foreach (float side in new[] { -1f, 1f })
                {
                    float lean = Mathf.Atan2(0.26f, a.height) * Mathf.Rad2Deg;
                    var rail = Prim(root, PrimitiveType.Cylinder, "Rail", new Vector3(side * (0.06f + 0.12f), 0.6f + a.height * 0.5f, 0f), new Vector3(0.025f, a.height * 0.52f, 0.025f), copper, false);
                    rail.transform.localRotation = Quaternion.Euler(0f, 0f, -side * lean);
                }
                emitter = new Vector3(0f, 0.62f, 0f);
            }
            var arcGo = new GameObject("Arc");
            arcGo.transform.SetParent(root, false);
            arcGo.transform.localPosition = emitter;
            var lr = arcGo.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.positionCount = 2;
            lr.SetPosition(0, Vector3.zero); lr.SetPosition(1, Vector3.zero);
            lr.widthMultiplier = a.width;
            lr.numCapVertices = 2;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.sharedMaterial = CyberfarmMaterials.Neon(a.color * a.glow);
            var arc = arcGo.AddComponent<SFElectricArc>();
            arc.kind = a.kind == "Ladder" ? SFElectricArc.Kind.Ladder : SFElectricArc.Kind.Tesla;
            arc.radius = a.radius;
            arc.ladderHeight = a.height;
            arc.ladderBottomGap = 0.08f;
            arc.ladderTopGap = 0.3f;
            var lgo = new GameObject("ArcLight");
            lgo.transform.SetParent(arcGo.transform, false);
            lgo.transform.localPosition = a.kind == "Ladder" ? new Vector3(0f, a.height * 0.5f, 0f) : Vector3.zero;
            arc.flash = AddLight(lgo, "point", a.color, a.light, 9f, 60f, false);
            arc.flashIntensity = a.light;
            if (!string.IsNullOrEmpty(a.name)) Named[a.name] = root;
        }

        static GameObject Prim(Transform parent, PrimitiveType type, string name, Vector3 localPos, Vector3 localScale, Material m, bool keepCollider)
        {
            var g = GameObject.CreatePrimitive(type);
            g.name = name;
            g.transform.SetParent(parent, false);
            g.transform.localPosition = localPos;
            g.transform.localScale = localScale;
            g.GetComponent<Renderer>().sharedMaterial = m;
            if (!keepCollider) { var c = g.GetComponent<Collider>(); if (c) Object.DestroyImmediate(c); }
            return g;
        }

        // ================================================================== local lighting volumes (underground lab, hangar)
        static void MakeVolume(FVolume v)
        {
            var parent = ParentOf(IsLocal(v.parent) ? v.parent : "", "", "Volumes");
            var go = new GameObject(string.IsNullOrEmpty(v.name) ? "Volume" : v.name);
            go.transform.SetParent(parent, false);
            if (IsLocal(v.parent)) { go.transform.localPosition = v.pos; go.transform.localRotation = Quaternion.Euler(0f, v.rotY, 0f); }
            else go.transform.SetPositionAndRotation(v.pos, Quaternion.Euler(0f, v.rotY, 0f));
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = v.size;
            var vol = go.AddComponent<Volume>();
            vol.isGlobal = false;
            vol.priority = v.priority;
            vol.blendDistance = v.blend;
            CyberfarmMaterials.EnsureFolder("Assets/SmileFarm/Settings");
            string path = $"Assets/SmileFarm/Settings/{CyberfarmScan.Safe(go.name)}_Profile.asset";
            AssetDatabase.DeleteAsset(path);
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var ilc = profile.Add<IndirectLightingController>(true);
            ilc.indirectDiffuseLightingMultiplier.Override(v.indirect);
            ilc.reflectionLightingMultiplier.Override(v.reflections);
            if (v.expMin > -50f)
            {
                var ex = profile.Add<Exposure>(true);
                ex.mode.Override(ExposureMode.Automatic);
                ex.limitMin.Override(v.expMin);
                ex.limitMax.Override(v.expMax);
            }
            AssetDatabase.CreateAsset(profile, path);
            foreach (var comp in profile.components) AssetDatabase.AddObjectToAsset(comp, profile);
            AssetDatabase.SaveAssets();
            vol.sharedProfile = profile;
            if (!string.IsNullOrEmpty(v.name)) Named[v.name] = go.transform;
        }

        // ================================================================== animator controllers for robots
        public static RuntimeAnimatorController MakeController(string name, string idleSpec, string walkSpec)
        {
            var idle = LoadClip(idleSpec);
            var walk = LoadClip(walkSpec);
            if (!idle && !walk) return null;
            CyberfarmMaterials.EnsureFolder("Assets/SmileFarm/Animators");
            string path = $"Assets/SmileFarm/Animators/{CyberfarmScan.Safe(name)}.controller";
            var existing = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
            if (existing) return existing;
            if (idle) EnsureLoop(idle);
            if (walk) EnsureLoop(walk);
            idle = idle ? LoadClip(idleSpec) : null;   // reload after a possible reimport
            walk = walk ? LoadClip(walkSpec) : null;
            var ac = AnimatorController.CreateAnimatorControllerAtPath(path);
            ac.AddParameter("Speed", AnimatorControllerParameterType.Float);
            var sm = ac.layers[0].stateMachine;
            var sIdle = sm.AddState("Idle");
            sIdle.motion = idle ? idle : walk;
            if (walk)
            {
                var sWalk = sm.AddState("Walk");
                sWalk.motion = walk;
                var t1 = sIdle.AddTransition(sWalk); t1.hasExitTime = false; t1.duration = 0.2f; t1.AddCondition(AnimatorConditionMode.Greater, 0.15f, "Speed");
                var t2 = sWalk.AddTransition(sIdle); t2.hasExitTime = false; t2.duration = 0.25f; t2.AddCondition(AnimatorConditionMode.Less, 0.1f, "Speed");
            }
            sm.defaultState = sIdle;
            AssetDatabase.SaveAssets();
            return ac;
        }

        static void EnsureLoop(AnimationClip clip)
        {
            string path = AssetDatabase.GetAssetPath(clip);
            var mi = AssetImporter.GetAtPath(path) as ModelImporter;
            if (mi == null)
            {
                var st = AnimationUtility.GetAnimationClipSettings(clip);
                if (!st.loopTime) { st.loopTime = true; AnimationUtility.SetAnimationClipSettings(clip, st); EditorUtility.SetDirty(clip); }
                return;
            }
            var clips = mi.clipAnimations;
            if (clips == null || clips.Length == 0) clips = mi.defaultClipAnimations;
            bool changed = false;
            for (int i = 0; i < clips.Length; i++)
                if (clips[i].name == clip.name && !clips[i].loopTime) { clips[i].loopTime = true; changed = true; }
            if (changed) { mi.clipAnimations = clips; mi.SaveAndReimport(); }
        }

        // ================================================================== 40 lost & friendly robots across the map
        static readonly Dictionary<Terrain, (Vector3 pos, Vector3 size, TreeInstance[] trees)> TreeCache = new Dictionary<Terrain, (Vector3, Vector3, TreeInstance[])>();

        static bool NearTree(Vector3 p, float r)
        {
            foreach (var t in Terrain.activeTerrains)
            {
                if (!t || !t.terrainData) continue;
                if (!TreeCache.TryGetValue(t, out var c)) { c = (t.GetPosition(), t.terrainData.size, t.terrainData.treeInstances); TreeCache[t] = c; }
                if (p.x < c.pos.x - r || p.x > c.pos.x + c.size.x + r || p.z < c.pos.z - r || p.z > c.pos.z + c.size.z + r) continue;
                foreach (var ti in c.trees)
                {
                    float dx = c.pos.x + ti.position.x * c.size.x - p.x, dz = c.pos.z + ti.position.z * c.size.z - p.z;
                    if (dx * dx + dz * dz < r * r) return true;
                }
            }
            return false;
        }

        static List<Vector3> RockPositions()
        {
            var list = new List<Vector3>();
            foreach (var f in Object.FindObjectsByType<InstancedRockField>(FindObjectsInactive.Include))
                if (f.data != null) for (int i = 0; i < f.Count; i++) list.Add((Vector3)f.InstanceMatrix(i).GetColumn(3));
            return list;
        }

        static float Flat(Vector3 v) => new Vector2(v.x, v.z).magnitude;

        static void PlaceWanderers(FWander W)
        {
            var robots = (W.robots ?? new FRobot[0]).Where(r => LoadPrefab(r.prefab)).ToList();
            foreach (var r in W.robots ?? new FRobot[0]) if (!LoadPrefab(r.prefab)) Log.AppendLine("  wander: missing robot prefab " + r.prefab);
            if (robots.Count == 0) { Log.AppendLine("wander: no robot prefabs"); return; }
            TreeCache.Clear();
            var rocks = RockPositions();
            var rnd = new System.Random(W.seed);
            var group = Group("Lost Robots (wandering)");
            var placed = new List<Vector3>();
            float totalW = robots.Sum(r => Mathf.Max(0.01f, r.weight));
            int tries = 0, n = 0;
            while (n < W.count && tries < W.count * 500)
            {
                tries++;
                float ang = (float)rnd.NextDouble() * Mathf.PI * 2f, rad = Mathf.Sqrt((float)rnd.NextDouble()) * W.radius;
                var p = new Vector3(W.center.x + Mathf.Cos(ang) * rad, 0f, W.center.z + Mathf.Sin(ang) * rad);
                if (!SFTerrain.Sample(p.x, p.z, out float g) || g < 41f) continue;
                if (SFTerrain.SlopeDeg(p.x, p.z) > W.maxSlope) continue;
                if (W.avoidRadius > 0f && Flat(p - W.avoidCenter) < W.avoidRadius) continue;
                bool close = false;
                foreach (var q in placed) if (Flat(q - p) < W.minSpacing) { close = true; break; }
                if (close) continue;
                bool rock = false;
                foreach (var rp in rocks) { float dx = rp.x - p.x, dz = rp.z - p.z; if (dx * dx + dz * dz < 9f) { rock = true; break; } }
                if (rock || NearTree(p, 2.2f)) continue;
                p.y = g;
                double pick = rnd.NextDouble() * totalW;
                FRobot def = robots[0];
                foreach (var r in robots) { pick -= Mathf.Max(0.01f, r.weight); if (pick <= 0) { def = r; break; } }
                try { MakeWanderer(def, p, (float)rnd.NextDouble() * 360f, n, group, rnd); n++; placed.Add(p); }
                catch (Exception e) { Log.AppendLine("  !! wanderer " + def.prefab + ": " + e.Message); tries += 50; }
            }
            Log.AppendLine($"wander: placed {n} lost robots ({tries} tries)");
            foreach (var gr in group.GetComponentsInChildren<SFLostRobot>().GroupBy(x => x.name.Substring(Math.Min(x.name.Length, 13))))
                Log.AppendLine($"   {gr.Key} x{gr.Count()}");
        }

        public static GameObject MakeWanderer(FRobot def, Vector3 p, float yaw, int idx, Transform group, System.Random rnd)
        {
            var src = LoadPrefab(def.prefab);
            var wrap = new GameObject($"LostRobot_{idx:00}_{src.name}");
            wrap.transform.SetParent(group, false);
            bool hover = def.mode == "Hover";
            wrap.transform.SetPositionAndRotation(p + Vector3.up * (hover ? def.hover : def.yOff), Quaternion.Euler(0f, yaw, 0f));
            var model = (GameObject)PrefabUtility.InstantiatePrefab(src, wrap.transform);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.Euler(0f, def.modelYaw, 0f) * src.transform.localRotation;
            model.transform.localScale = src.transform.localScale * (def.scale > 0f ? def.scale : 1f);
            var b = CyberfarmScan.WorldBounds(model);
            if (b.size != Vector3.zero)
            {
                if (hover) model.transform.position += Vector3.up * (wrap.transform.position.y - b.center.y);
                else model.transform.position += Vector3.up * (wrap.transform.position.y - b.min.y);
            }
            foreach (var rb in model.GetComponentsInChildren<Rigidbody>(true)) rb.isKinematic = true;
            var anim = model.GetComponentInChildren<Animator>(true);
            RuntimeAnimatorController ctrl = null;
            if (!string.IsNullOrEmpty(def.controller)) ctrl = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(def.controller);
            if (!ctrl && (!string.IsNullOrEmpty(def.idleClip) || !string.IsNullOrEmpty(def.walkClip))) ctrl = MakeController("Wander_" + src.name, def.idleClip, def.walkClip);
            if (ctrl)
            {
                if (!anim) anim = model.AddComponent<Animator>();
                anim.runtimeAnimatorController = ctrl;
            }
            if (anim) { anim.applyRootMotion = false; anim = CyberfarmRobotLife.Rebind(anim, Log); }
            var lr = wrap.AddComponent<SFLostRobot>();
            lr.mode = hover ? SFLostRobot.Mode.Hover : def.mode == "Roller" ? SFLostRobot.Mode.Roller : SFLostRobot.Mode.Walker;
            lr.speed = def.speed * (0.85f + 0.3f * (float)rnd.NextDouble());
            lr.roamRadius = def.roam;
            lr.hoverHeight = def.hover;
            lr.groundOffset = def.yOff;
            lr.model = model.transform;
            lr.home = new Vector3(p.x, 0f, p.z);
            lr.curiosity = 0.55f + 0.4f * (float)rnd.NextDouble();
            if (!string.IsNullOrEmpty(def.head)) { var h = Child(model, def.head); if (h != model.transform) lr.head = h; }
            if (lr.mode == SFLostRobot.Mode.Roller) lr.waddle = 0f;
            return wrap;
        }

        // ================================================================== preview renders
        static void RenderShots(FLayout L)
        {
            foreach (var s in L.shots ?? new FShot[0])
            {
                try
                {
                    Vector3 pos = s.pos, look = s.look;
                    var at = FindNamed(s.at);
                    if (at) { pos = at.TransformPoint(s.pos); look = at.TransformPoint(s.look); }
                    else if (s.snap) { pos.y += Ground(pos.x, pos.z); look.y += Ground(look.x, look.z); }
                    var dir = look - pos;
                    if (dir.sqrMagnitude < 1e-4f) dir = Vector3.forward;
                    File.WriteAllText(Path.Combine(CyberfarmScan.ReportDir, "shots_progress.txt"), DateTime.Now.ToString("HH:mm:ss") + " " + s.file);
                    // light settings: big terrain + many new shaders made 1600x900 x14-frame renders run out of memory
                    CyberfarmScan.RenderView(Path.Combine(CyberfarmScan.ReportDir, "shots", s.file), pos, Quaternion.LookRotation(dir), false, 0f, s.fov,
                        Mathf.Min(s.w, 1280), Mathf.Min(s.h, 720), 5, 0.1f, 1500f);
                    Log.AppendLine($"  shot {s.file} from {CyberfarmScan.V(pos)}");
                }
                catch (Exception e) { Log.AppendLine($"!! shot {s.file}: {e.Message}"); }
            }
        }
    }
}
