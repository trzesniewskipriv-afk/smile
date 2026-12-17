// Tools > Smile Cyberfarm > 12. Make cabin usable for Alex (colliders, door, -40 cm)
// The wood cabin pack ships without a single collider, so Alex walked straight under the house. This:
//   * sinks the cabin 40 cm into the ground (once; layout.json keeps it as yOff -0.4)
//   * adds mesh colliders to every LOD0 / single piece (walls with their real door + window holes, floors,
//     porch, roof, fireplace, posts, windows) - not to the door or the steps
//   * lays an invisible ramp over the porch steps so the CharacterController walks up instead of bumping
//   * makes the front door open / shut with Open [R] (SFDoor + an Open Lootable, swings inward)
// "3. Build farm" runs the same setup (without the sinking, which comes from layout.json) after placing the cabin.
// Safe to run again: it rebuilds the ramp and door, keeps existing colliders, never sinks twice. Ctrl+Z works.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SmileCharacter;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SmileFarm.EditorTools
{
    public static class CyberfarmCabinSetup
    {
        const string CabinName = "MadScientistHouse";
        const string RampName = "StepsRamp (Alex)";
        const string DoorName = "CabinDoor (Open R)";
        const float SinkMetres = 0.4f;
        const float MaxRampSlope = 36f;      // CharacterController default slope limit is 45
        const float DoorSwing = 95f;

        static readonly string[] DoorPrefixes = { "door_01", "doorAttach_01" };
        static readonly string[] NoColliderPrefixes = { "door_01", "doorAttach_01", "cabinSteps_01" };

        public static void Run()
        {
            var scene = SceneManager.GetActiveScene();
            var root = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "MadScientistCyberfarm");
            var cabin = root ? root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == CabinName) : null;
            if (!cabin) { Debug.LogWarning("[Cyberfarm] cabin setup: " + CabinName + " not found"); return; }

            var log = new StringBuilder($"Cabin setup {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n");
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Make cabin usable");
            int undoGroup = Undo.GetCurrentGroup();

            if (NeedsSinking(cabin, log))
            {
                Undo.RecordObject(cabin, "Make cabin usable");
                cabin.position += Vector3.down * SinkMetres;
                log.AppendLine($"sunk {SinkMetres * 100f:0} cm -> y {cabin.position.y:0.00}");
            }
            Apply(cabin.gameObject, log, true);

            Undo.CollapseUndoOperations(undoGroup);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            File.WriteAllText(Path.Combine(CyberfarmScan.ReportDir, "cabin_setup_log.txt"), log.ToString());
            Debug.Log("[Cyberfarm] Cabin is open for business: walls are solid, steps are walkable, door opens with R. " +
                      "Please wipe your feet. Scene saved.\n" + log);
        }

        // sinks once: layout.json's yOff records that it happened (and makes rebuilds sink it too)
        static bool NeedsSinking(Transform cabin, StringBuilder log)
        {
            string path = Path.Combine(CyberfarmScan.ReportDir, "layout.json");
            if (!File.Exists(path)) return !cabin.Find(DoorName);
            var L = JsonUtility.FromJson<FLayout>(File.ReadAllText(path));
            var item = L.items.FirstOrDefault(i => i.name == CabinName);
            if (item == null) return !cabin.Find(DoorName);
            if (item.yOff <= -SinkMetres + 0.01f) { log.AppendLine("already sunk (layout yOff " + item.yOff.ToString("0.00") + ")"); return false; }
            string backup = Path.Combine(CyberfarmScan.ReportDir, "layout.before_cabin_setup.json");
            if (!File.Exists(backup)) File.Copy(path, backup);
            item.yOff = -SinkMetres;
            File.WriteAllText(path, JsonUtility.ToJson(L, true));
            log.AppendLine("layout.json: cabin yOff -0.4 (backup: layout.before_cabin_setup.json)");
            return true;
        }

        /// Colliders, steps ramp and the opening door. Also called by "3. Build farm".
        public static void Apply(GameObject cabinGo, StringBuilder log, bool undo = false)
        {
            var cabin = cabinGo.transform;
            AddMeshColliders(cabin, log, undo);
            BuildRamp(cabin, log, undo);
            BuildDoor(cabin, log, undo);
        }

        static bool StartsWithAny(string name, string[] prefixes) => prefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal));

        static bool Excluded(Transform t, Transform cabin)
        {
            for (var p = t; p && p != cabin; p = p.parent)
                if (StartsWithAny(p.name, NoColliderPrefixes)) return true;
            return false;
        }

        static void AddMeshColliders(Transform cabin, StringBuilder log, bool undo)
        {
            int added = 0, kept = 0;
            foreach (var mf in cabin.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mf.sharedMesh || Excluded(mf.transform, cabin)) continue;
                string n = mf.gameObject.name;
                if (!n.EndsWith("_LOD0", StringComparison.Ordinal) && n.Contains("_LOD")) continue;   // LOD0 or un-LODded pieces only
                if (mf.GetComponent<Collider>()) { kept++; continue; }
                var mc = undo ? Undo.AddComponent<MeshCollider>(mf.gameObject) : mf.gameObject.AddComponent<MeshCollider>();
                mc.sharedMesh = mf.sharedMesh;
                added++;
            }
            log.AppendLine($"mesh colliders: {added} added, {kept} already there");
        }

        // bounds of the given meshes in 'space' local coordinates
        static bool BoundsIn(Transform space, IEnumerable<MeshFilter> filters, out Bounds b)
        {
            bool has = false; b = default;
            var inv = space.worldToLocalMatrix;
            foreach (var mf in filters)
            {
                if (!mf || !mf.sharedMesh) continue;
                var m = inv * mf.transform.localToWorldMatrix;
                var mb = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var p = m.MultiplyPoint3x4(mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    if (!has) { b = new Bounds(p, Vector3.zero); has = true; } else b.Encapsulate(p);
                }
            }
            return has;
        }

        static void Remove(Transform cabin, string name, bool undo)
        {
            var old = cabin.Find(name);
            if (!old) return;
            if (undo) Undo.DestroyObjectImmediate(old.gameObject); else UnityEngine.Object.DestroyImmediate(old.gameObject);
        }

        static GameObject NewChild(Transform cabin, string name, bool undo)
        {
            var go = new GameObject(name);
            if (undo) Undo.RegisterCreatedObjectUndo(go, "Make cabin usable");
            go.transform.SetParent(cabin, false);
            return go;
        }

        static void BuildRamp(Transform cabin, StringBuilder log, bool undo)
        {
            Remove(cabin, RampName, undo);
            var steps = cabin.GetComponentsInChildren<MeshFilter>(true)
                .Where(f => f.sharedMesh && f.name.StartsWith("cabinSteps_01", StringComparison.Ordinal))
                .OrderBy(f => f.name.EndsWith("_LOD0", StringComparison.Ordinal) ? 0 : 1).Take(1);
            if (!BoundsIn(cabin, steps, out var b)) { log.AppendLine("?? no steps mesh - ramp skipped"); return; }

            // steps run from the porch (low z) down to the ground (high z)
            var top = new Vector3(b.center.x, b.max.y, b.min.z);
            var bottom = new Vector3(b.center.x, b.min.y, b.max.z);
            float rise = top.y - bottom.y, run = bottom.z - top.z;
            if (rise < 0.05f || run < 0.05f) { log.AppendLine("?? odd steps bounds - ramp skipped"); return; }
            float maxTan = Mathf.Tan(MaxRampSlope * Mathf.Deg2Rad);
            if (rise / run > maxTan) bottom.z = top.z + rise / maxTan;     // too steep: start the ramp further out (into the ground)
            var dir = (top - bottom).normalized;
            top += dir * 0.3f;                                              // overlap the porch edge

            var go = NewChild(cabin, RampName, undo);
            var rot = Quaternion.LookRotation(dir, Vector3.up);
            go.transform.localRotation = rot;
            go.transform.localPosition = (top + bottom) * 0.5f - rot * Vector3.up * 0.05f;
            var box = go.AddComponent<BoxCollider>();
            box.size = new Vector3(b.size.x * 0.95f, 0.1f, (top - bottom).magnitude);
            log.AppendLine($"steps ramp: {b.size.x * 0.95f:0.00} m wide, slope {Mathf.Atan2(rise, bottom.z - b.min.z) * Mathf.Rad2Deg:0} deg");
        }

        static void BuildDoor(Transform cabin, StringBuilder log, bool undo)
        {
            Remove(cabin, DoorName, undo);
            var parts = cabin.Cast<Transform>().Where(t => StartsWithAny(t.name, DoorPrefixes)).ToArray();
            if (parts.Length == 0) { log.AppendLine("?? no door pieces - door skipped"); return; }
            var all = parts.SelectMany(p => p.GetComponentsInChildren<MeshFilter>(true)).ToArray();
            if (!BoundsIn(cabin, all.Where(f => f.name.StartsWith("door_01", StringComparison.Ordinal)), out var door)) { log.AppendLine("?? door has no mesh"); return; }
            bool hasHandle = BoundsIn(cabin, all.Where(f => f.name.StartsWith("doorAttach_01", StringComparison.Ordinal)), out var handle);

            // hinge on the edge away from the handle; swing toward the room (where the floor is)
            float hingeX = hasHandle && Mathf.Abs(door.max.x - handle.center.x) > Mathf.Abs(door.min.x - handle.center.x) ? door.max.x : door.min.x;
            var hinge = new Vector3(hingeX, door.min.y, door.center.z);
            float leaf = Mathf.Sign(door.center.x - hingeX);
            float inside = -1f;
            var floors = cabin.GetComponentsInChildren<MeshFilter>(true).Where(f => f.name.StartsWith("cabinFloor_01", StringComparison.Ordinal));
            if (BoundsIn(cabin, floors, out var floor)) inside = Mathf.Sign(floor.center.z - door.center.z);
            float openAngle = DoorSwing * -inside * leaf;

            // moving door: no static batching, and a box so Alex can't walk through it while shut
            foreach (var t in parts.SelectMany(p => p.GetComponentsInChildren<Transform>(true)))
            {
                if (undo) Undo.RecordObject(t.gameObject, "Make cabin usable");
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
            }
            var main = parts.FirstOrDefault(p => p.name == "door_01") ?? parts[0];
            if (!main.GetComponent<Collider>() && BoundsIn(main, all.Where(f => f.name.StartsWith("door_01", StringComparison.Ordinal)), out var local))
            {
                var box = undo ? Undo.AddComponent<BoxCollider>(main.gameObject) : main.gameObject.AddComponent<BoxCollider>();
                box.center = local.center;
                box.size = Vector3.Max(local.size, new Vector3(0.06f, 0.06f, 0.06f));
            }

            var go = NewChild(cabin, DoorName, undo);
            go.transform.localPosition = new Vector3(door.center.x, door.min.y + 0.9f, door.center.z);
            var loot = go.AddComponent<Lootable>();
            loot.move = LootMove.Open;
            loot.contents = new Lootable.Entry[0];
            loot.infinite = true;
            loot.destroyWhenEmpty = false;
            var sfDoor = go.AddComponent<SFDoor>();
            var so = new SerializedObject(sfDoor);
            so.FindProperty("_frame").objectReferenceValue = cabin;
            var arr = so.FindProperty("_parts");
            arr.arraySize = parts.Length;
            for (int i = 0; i < parts.Length; i++) arr.GetArrayElementAtIndex(i).objectReferenceValue = parts[i];
            so.FindProperty("_hingeLocal").vector3Value = hinge;
            so.FindProperty("_openAngle").floatValue = openAngle;
            so.ApplyModifiedPropertiesWithoutUndo();
            log.AppendLine($"door: {parts.Length} pieces, {door.size.x:0.00} m wide, hinge x {hingeX:0.00}, swings {openAngle:0} deg (inward)");
        }
    }
}
