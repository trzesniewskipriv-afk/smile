#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SmileMap.EditorTools
{
    /// <summary>
    /// Tools > Smile Map > Areas. Show/hide map areas in the Scene view (editor only, never saved, never affects Play),
    /// fly the camera there, and load/unload the Terrain Sample scene (Map 2 + Map 3) to free memory.
    /// </summary>
    internal class SmileAreasWindow : EditorWindow
    {
        const string MainScene = "Assets/SmileMap/SmileMap.unity";
        const string SampleScene = "Assets/SmileMap/SmileMap_TerrainSample.unity";
        const string KeepOpenPref = "SmileMap.KeepTerrainSampleOpen";

        class Area { public string name, note; public string[] paths; public bool sample; }

        static readonly Area[] Areas =
        {
            new Area{ name="Map 1", note="Main map: forest, roads, river, farm yard, diner, town...", paths=null },
            new Area{ name="Map 2", note="Terrain Sample biome + mountain road to it", sample=true, paths=new[]{
                "TerrainSample","RoadGapFill","SmileMap/TarmacNetwork/MountainRoad",
                "SmileMap/Terrain/Terrain_3_-1","SmileMap/Terrain/Terrain_4_-1","SmileMap/Terrain/Terrain_3_-2","SmileMap/Terrain/Terrain_4_-2"}},
            new Area{ name="Map 3", note="Book of the Dead valley + dirt road", sample=true, paths=new[]{ "BotDValley","BotDRoad" }},
            new Area{ name="Lake underwater", note="Water plants, fish, underwater FX", paths=new[]{ "WaterPlants","SmileWaterUnderwater","SmileMap/Fish" }},
            new Area{ name="Caves + tunnels under lake", note="Flooded caves, waterfall caves, entrance, their dressing", paths=new[]{
                "SmileMap/FloodedCaves","SmileMap/WaterfallCaves","SmileMap/CaveEntrance_Collar","SmileMap/CaveEntrance_Rocks",
                "SmileMap/CaveDressing/Flooded","SmileMap/CaveDressing/Waterfall" }},
            new Area{ name="Seed Hunter cave", note="Road-end cave with the Seed Hunter lab", paths=new[]{ "SmileMap/RoadEndCave" }},
            new Area{ name="Courtyard cave", note="River cave, tunnels, courtyard", paths=new[]{ "SmileMap/RiverCave","SmileMap/CaveDressing/RiverCave" }},
            new Area{ name="Mad scientist hangar + lab", note="Hangar and the lab below it", paths=new[]{ "MadScientistCyberfarm/Hangar","MadScientistCyberfarm/Lab" }},
        };

        // Roots never hidden as part of Map 1 (lighting, camera, player, systems).
        static readonly HashSet<string> Keep = new HashSet<string>{ "Main Camera","Sun","Sky and Fog Volume","StaticLightingSky","Post Process Volume","Player","UnlockSystemRig","Survival System","Ambient Soundscape","Swim Volumes" };
        // Containers split into children when computing Map 1.
        static readonly string[] Expand = { "SmileMap","SmileMap/Terrain","SmileMap/TarmacNetwork","SmileMap/CaveDressing","MadScientistCyberfarm" };

        Vector2 scroll;

        [MenuItem("Tools/Smile Map/Areas (show, hide, load)", priority = 100)]
        static void Open() => GetWindow<SmileAreasWindow>("Smile Areas");

        static bool SampleLoaded => SceneManager.GetSceneByPath(SampleScene).isLoaded;

        static List<GameObject> Resolve(Area a)
        {
            if (a.paths != null) return a.paths.Select(Find).Where(g => g != null).ToList();
            var claimed = new HashSet<GameObject>();
            foreach (var o in Areas) if (o.paths != null) foreach (var g in o.paths.Select(Find)) if (g) claimed.Add(g);
            var main = SceneManager.GetSceneByPath(MainScene);
            var res = new List<GameObject>();
            if (!main.isLoaded) return res;
            foreach (var r in main.GetRootGameObjects()) Collect(r, "", claimed, res);
            return res;
        }

        static void Collect(GameObject g, string parent, HashSet<GameObject> claimed, List<GameObject> res)
        {
            string path = parent.Length == 0 ? g.name : parent + "/" + g.name;
            if (claimed.Contains(g)) return;
            if (parent.Length == 0 && Keep.Contains(g.name)) return;
            if (Expand.Contains(path)) { foreach (Transform c in g.transform) Collect(c.gameObject, path, claimed, res); return; }
            res.Add(g);
        }

        static GameObject Find(string path)
        {
            var parts = path.Split('/');
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i); if (!s.isLoaded) continue;
                foreach (var r in s.GetRootGameObjects())
                {
                    if (r.name != parts[0]) continue;
                    var t = parts.Length == 1 ? r.transform : r.transform.Find(string.Join("/", parts.Skip(1)));
                    if (t) return t.gameObject;
                }
            }
            return null;
        }

        static bool IsHidden(List<GameObject> gos)
        {
            var svm = SceneVisibilityManager.instance;
            return gos.Count > 0 && gos.All(g => svm.IsHidden(g, false));
        }

        static void SetHidden(List<GameObject> gos, bool hide)
        {
            var svm = SceneVisibilityManager.instance;
            var arr = gos.ToArray();
            if (hide) { svm.Hide(arr, true); svm.DisablePicking(arr, true); }
            else { svm.Show(arr, true); svm.EnablePicking(arr, true); }
        }

        static void Frame(List<GameObject> gos)
        {
            bool has = false; var b = new Bounds();
            foreach (var g in gos)
            {
                foreach (var t in g.GetComponentsInChildren<Terrain>(true))
                { var tb = new Bounds(t.transform.position + t.terrainData.size * 0.5f, t.terrainData.size); if (has) b.Encapsulate(tb); else { b = tb; has = true; } }
                int n = 0;
                foreach (var r in g.GetComponentsInChildren<Renderer>(true))
                { if (++n > 3000) break; if (has) b.Encapsulate(r.bounds); else { b = r.bounds; has = true; } }
            }
            var sv = SceneView.lastActiveSceneView;
            if (has && sv) sv.Frame(b, false);
        }

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.HelpBox("Hide/Show only changes the Scene view (not saved, Play is not affected). " +
                "To free memory, unload Map 2 + 3 (the Terrain Sample scene). Play mode still streams it in.", MessageType.Info);

            using (new EditorGUILayout.HorizontalScope("box"))
            {
                bool loaded = SampleLoaded;
                GUILayout.Label("Map 2 + Map 3 scene: " + (loaded ? "LOADED" : "unloaded (saves memory)"), EditorStyles.boldLabel);
                GUI.enabled = !EditorApplication.isPlaying;
                if (GUILayout.Button(loaded ? "Unload" : "Load", GUILayout.Width(90))) ToggleSample(!loaded);
                GUI.enabled = true;
            }
            EditorGUILayout.Space();

            foreach (var a in Areas)
            {
                using (new EditorGUILayout.HorizontalScope("box"))
                {
                    var gos = Resolve(a);
                    bool missing = gos.Count == 0;
                    bool hidden = !missing && IsHidden(gos);
                    using (new EditorGUILayout.VerticalScope())
                    {
                        GUILayout.Label(a.name + (hidden ? "  (hidden)" : ""), EditorStyles.boldLabel);
                        GUILayout.Label(missing ? (a.sample ? "Terrain Sample scene is unloaded" : "not found") : a.note, EditorStyles.miniLabel);
                    }
                    GUI.enabled = !missing;
                    if (GUILayout.Button(hidden ? "Show" : "Hide", GUILayout.Width(60))) SetHidden(gos, !hidden);
                    if (GUILayout.Button("Only", GUILayout.Width(50))) ShowOnly(a);
                    if (GUILayout.Button("Go", GUILayout.Width(40))) Frame(gos);
                    GUI.enabled = true;
                }
            }
            EditorGUILayout.Space();
            if (GUILayout.Button("Show everything")) SceneVisibilityManager.instance.ShowAll();
            EditorGUILayout.EndScrollView();
        }

        static void ShowOnly(Area keep)
        {
            foreach (var a in Areas) { var g = Resolve(a); if (g.Count > 0) SetHidden(g, a != keep); }
        }

        static void ToggleSample(bool load)
        {
            EditorPrefs.SetBool(KeepOpenPref, load);
            var s = SceneManager.GetSceneByPath(SampleScene);
            if (load) { if (!s.isLoaded) EditorSceneManager.OpenScene(SampleScene, OpenSceneMode.Additive); }
            else if (s.isLoaded)
            {
                if (!EditorSceneManager.SaveModifiedScenesIfUserWantsTo(new[] { s })) return;
                EditorSceneManager.CloseScene(s, true);
                EditorUtility.UnloadUnusedAssetsImmediate();
            }
        }

        void OnHierarchyChange() => Repaint();
    }
}
#endif
