// Tools > SmileCharacter > Wire traversal into scene
// Makes the new moves work in the open scene:
//  - SmileWaterVolume: trigger boxes built from the water meshes (Lake + rivers) in 6 m cells, each cell's top = that
//    stretch of water's surface, so sloped rivers get the right depth everywhere ("Swim Volumes" group, rebuilt each run).
//  - SmileClimbable: every InstancedRockField (the baked boulders / rock walls; their runtime colliders are children of it)
//    plus big rock / cliff / wall objects by name. Climbing costs stamina (AlexTraversal).
//  - SmileLadder / SmileStairs: objects named *ladder* / *stair* / *steps* get the component (+ a fitted box collider).
// Also: Tools > SmileCharacter > Make selected... for anything placed later.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SmileCharacter;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class SmileTraversalWiring
{
    const float Cell = 6f, Depth = 14f;

    public static void Wire()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"[Traversal] {EditorSceneManager.GetActiveScene().name}");
        int water = BuildWater(sb), climb = MarkClimbables(sb), ladders = MarkByName(new[] { "ladder" }, true, sb), stairs = MarkByName(new[] { "stair", "steps" }, false, sb);
        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        EditorSceneManager.SaveOpenScenes();
        var report = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "SmileReports", "traversal_report.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(report)); File.WriteAllText(report, sb.ToString());
        Debug.Log(sb.ToString());
        EditorUtility.DisplayDialog("Traversal wired",
            $"Swim volumes: {water}\nClimbable rock groups/objects: {climb}\nLadders: {ladders}\nStairs: {stairs}\n\n" +
            (ladders + stairs == 0 ? "No ladders or stairs exist in this scene yet - select them later and use Tools > SmileCharacter > Make selected ...\n" : "") +
            "Scene saved. Details in SmileReports/traversal_report.txt", "OK");
    }

    // ------------------------------------------------------------------ water
    static IEnumerable<MeshFilter> WaterMeshes()
    {
        var waterRoot = GameObject.Find("Water");
        var candidates = waterRoot ? waterRoot.GetComponentsInChildren<MeshFilter>(true) : Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Include);
        return candidates.Where(m => m.sharedMesh != null && m.GetComponent<Renderer>() != null &&
            (m.name.StartsWith("Lake") || m.name.StartsWith("River") || m.name.ToLower().Contains("pond") || (waterRoot == null && m.name.ToLower().Contains("water")))
            && !m.name.ToLower().Contains("foam") && !m.name.ToLower().Contains("fall"));
    }

    static int BuildWater(StringBuilder sb)
    {
        var old = GameObject.Find("Swim Volumes"); if (old) Undo.DestroyObjectImmediate(old);
        var root = new GameObject("Swim Volumes"); Undo.RegisterCreatedObjectUndo(root, "Swim Volumes");
        int n = 0;
        foreach (var mf in WaterMeshes())
        {
            var verts = mf.sharedMesh.vertices; var m = mf.transform.localToWorldMatrix;
            var cells = new Dictionary<Vector2Int, (float minX, float maxX, float minZ, float maxZ, float top, float low)>();
            foreach (var v in verts)
            {
                var w = m.MultiplyPoint3x4(v);
                var k = new Vector2Int(Mathf.FloorToInt(w.x / Cell), Mathf.FloorToInt(w.z / Cell));
                if (!cells.TryGetValue(k, out var c)) c = (w.x, w.x, w.z, w.z, w.y, w.y);
                cells[k] = (Mathf.Min(c.minX, w.x), Mathf.Max(c.maxX, w.x), Mathf.Min(c.minZ, w.z), Mathf.Max(c.maxZ, w.z), Mathf.Max(c.top, w.y), Mathf.Min(c.low, w.y));
            }
            // a coarse mesh can leave single cells without vertices inside big flat areas: fill them with the neighbours' level
            var filled = new Dictionary<Vector2Int, float>();
            foreach (var kv in cells) filled[kv.Key] = kv.Value.top;
            var bounds = mf.GetComponent<Renderer>().bounds;
            bool flat = bounds.size.y < 0.25f;   // lakes / ponds: one level everywhere
            if (flat)
            {
                // lakes / ponds: one box over the whole surface
                var go = new GameObject(mf.name + " Swim");
                go.layer = 2; go.transform.SetParent(root.transform, false);
                go.transform.position = new Vector3(bounds.center.x, bounds.max.y - Depth * 0.5f, bounds.center.z);
                var box = go.AddComponent<BoxCollider>(); box.isTrigger = true; box.size = new Vector3(bounds.size.x, Depth, bounds.size.z);
                go.AddComponent<SmileWaterVolume>();
                n++;
                sb.AppendLine($"  water '{mf.name}': 1 box (flat, level {bounds.max.y:0.00}, {bounds.size.x:0} x {bounds.size.z:0} m)");
                continue;
            }
            var group = new GameObject(mf.name + " Swim"); group.transform.SetParent(root.transform, false);
            foreach (var kv in filled)
            {
                var go = new GameObject($"Cell {kv.Key.x},{kv.Key.y}");
                go.layer = 2;   // Ignore Raycast: never blocks camera / probes
                go.transform.SetParent(group.transform, false);
                float top = kv.Value;
                go.transform.position = new Vector3((kv.Key.x + 0.5f) * Cell, top - Depth * 0.5f, (kv.Key.y + 0.5f) * Cell);
                var box = go.AddComponent<BoxCollider>(); box.isTrigger = true; box.size = new Vector3(Cell, Depth, Cell);
                go.AddComponent<SmileWaterVolume>();
                n++;
            }
            sb.AppendLine($"  water '{mf.name}': {filled.Count} cells ({(flat ? "flat, level " + bounds.max.y.ToString("0.00") : "sloped")})");
        }
        if (n == 0) { Undo.DestroyObjectImmediate(root); sb.AppendLine("  water: no Lake / River meshes found"); }
        return n;
    }

    // ------------------------------------------------------------------ climbable
    static int MarkClimbables(StringBuilder sb)
    {
        int n = 0;
        foreach (var f in Object.FindObjectsByType<SmileMap.InstancedRockField>(FindObjectsInactive.Include))
        {
            if (f.GetComponent<SmileClimbable>()) continue;
            Undo.AddComponent<SmileClimbable>(f.gameObject); n++;
            sb.AppendLine($"  climbable: rock field '{f.name}' ({f.Count} rocks)");
        }
        string[] keys = { "big_rock", "rock_wall", "mountain_rock_big", "cliff", "boulder", "rock_wall", "wall" };
        foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include))
        {
            string l = t.name.ToLower();
            if (!keys.Any(l.Contains) || l.Contains("waterfall") || l.Contains("background")) continue;
            if (t.GetComponentInParent<SmileClimbable>() || !t.GetComponentInChildren<Collider>()) continue;
            if (PrefabUtility.IsPartOfPrefabInstance(t) && !PrefabUtility.IsOutermostPrefabInstanceRoot(t.gameObject)) continue;
            Undo.AddComponent<SmileClimbable>(t.gameObject); n++;
            sb.AppendLine($"  climbable: '{t.name}'");
        }
        return n;
    }

    // ------------------------------------------------------------------ ladders / stairs
    static int MarkByName(string[] keys, bool ladder, StringBuilder sb)
    {
        int n = 0;
        foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include).ToList())
        {
            string l = t.name.ToLower();
            if (!keys.Any(l.Contains) || t.GetComponentInParent<SmileLadder>() || t.GetComponentInParent<SmileStairs>()) continue;
            if (!t.GetComponentInChildren<Renderer>()) continue;
            if (ladder) MakeLadder(t.gameObject); else MakeStairs(t.gameObject);
            n++; sb.AppendLine($"  {(ladder ? "ladder" : "stairs")}: '{t.name}'");
        }
        return n;
    }

    static Bounds LocalBounds(GameObject go)
    {
        var rs = go.GetComponentsInChildren<Renderer>();
        var b = new Bounds(go.transform.InverseTransformPoint(rs[0].bounds.center), Vector3.zero);
        foreach (var r in rs) { var wb = r.bounds; for (int i = 0; i < 8; i++) b.Encapsulate(go.transform.InverseTransformPoint(new Vector3(i % 2 == 0 ? wb.min.x : wb.max.x, (i / 2) % 2 == 0 ? wb.min.y : wb.max.y, i / 4 == 0 ? wb.min.z : wb.max.z))); }
        return b;
    }

    static void MakeLadder(GameObject go)
    {
        var box = go.GetComponent<BoxCollider>() ?? Undo.AddComponent<BoxCollider>(go);
        var b = LocalBounds(go); box.center = b.center; box.size = b.size; box.isTrigger = true;
        if (!go.GetComponent<SmileLadder>()) Undo.AddComponent<SmileLadder>(go);
    }

    static void MakeStairs(GameObject go)
    {
        if (!go.GetComponentInChildren<Collider>()) { var mc = Undo.AddComponent<MeshCollider>(go); }
        if (!go.GetComponent<SmileStairs>()) Undo.AddComponent<SmileStairs>(go);
    }

    // ------------------------------------------------------------------ manual
    [MenuItem("Tools/SmileCharacter/Make selected/Climbable (walls, rocks)", priority = 30)]
    static void SelClimb() { foreach (var g in Selection.gameObjects) if (!g.GetComponent<SmileClimbable>()) Undo.AddComponent<SmileClimbable>(g); }
    [MenuItem("Tools/SmileCharacter/Make selected/Ladder (blue arrow must face away from the wall)", priority = 31)]
    static void SelLadder() { foreach (var g in Selection.gameObjects) MakeLadder(g); }
    [MenuItem("Tools/SmileCharacter/Make selected/Stairs", priority = 32)]
    static void SelStairs() { foreach (var g in Selection.gameObjects) MakeStairs(g); }
    [MenuItem("Tools/SmileCharacter/Make selected/Swimmable water (top of the box = surface)", priority = 33)]
    static void SelWater()
    {
        foreach (var g in Selection.gameObjects)
        {
            var box = g.GetComponent<BoxCollider>() ?? Undo.AddComponent<BoxCollider>(g);
            if (g.GetComponentInChildren<Renderer>()) { var b = LocalBounds(g); box.center = new Vector3(b.center.x, b.max.y - Depth * 0.5f, b.center.z); box.size = new Vector3(b.size.x, Depth, b.size.z); }
            box.isTrigger = true; g.layer = 2;
            if (!g.GetComponent<SmileWaterVolume>()) Undo.AddComponent<SmileWaterVolume>(g);
        }
    }
}
