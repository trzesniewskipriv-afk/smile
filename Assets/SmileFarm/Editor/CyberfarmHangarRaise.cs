// Tools > Smile Cyberfarm > 11. Raise hangar roof (+2 m)
// Makes the HQ hangar ~2 m taller using the raised meshes already generated in Assets/SmileFarm/Generated/HangarRaised
// (walls stretched above 4 m, glass untouched). Re-applies what the first hangar raise did on 2026-12-03
// (see SmileReports/cyberfarm/hangar_raise_log.txt):
//   * hangar part meshes (+ mesh colliders) swapped for the raised ones
//   * ceiling stuff moved up by the same amount: hanging lights, hangar lights, ceiling cables, the drone, apron neon bar
//   * HangarVolume grown to the new height, the two power lines into the hangar rebuilt to the new roof
//   * layout.json updated (backup: layout.before_hangar_raise.json), and "3. Build farm" swaps the meshes too,
//     so a rebuild keeps the tall hangar.
// Safe to run twice: it stops if the hangar is already raised. Scene changes support Ctrl+Z.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SmileFarm.EditorTools
{
    public static class CyberfarmHangarRaise
    {
        const string RaisedFolder = "Assets/SmileFarm/Generated/HangarRaised";
        const string HangarName = "HangarRoot";
        const string VolumeName = "HangarVolume";
        const float FallbackRaise = 2.049f;

        // everything the first raise moved up (from hangar_raise_log.txt)
        static readonly string[] MoveUpNames =
        {
            "HangingLight", "HangingLight_2", "HangingLight_3", "HangingLight_4", "HangingLight_5", "HangingLight_6",
            "HangarLight", "HangarLight_2", "HangarLight_3", "HangarLight_4", "HangarLight_5", "HangarLight_6",
            "HangarDrone", "CeilingCable", "CeilingCable_2", "ApronNeonBar",
        };
        static readonly string[] PowerLineNames = { "PowerLine_7", "PowerLine_8" };

        public static void Run()
        {
            var scene = SceneManager.GetActiveScene();
            var root = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "MadScientistCyberfarm");
            if (!root) { Debug.LogWarning("[Cyberfarm] hangar raise: farm root not found"); return; }
            var all = root.GetComponentsInChildren<Transform>(true);
            var hangar = all.FirstOrDefault(t => t.name == HangarName);
            if (!hangar) { Debug.LogWarning("[Cyberfarm] hangar raise: " + HangarName + " not found"); return; }

            var raised = LoadRaised();
            if (raised.Count == 0) { Debug.LogWarning("[Cyberfarm] hangar raise: no raised meshes in " + RaisedFolder); return; }
            if (hangar.GetComponentsInChildren<MeshFilter>(true).Any(f => f.sharedMesh && raised.Values.Contains(f.sharedMesh)))
            {
                Debug.Log("[Cyberfarm] Hangar is already raised. Any taller and it needs a permit from the sky.");
                return;
            }

            var log = new StringBuilder($"Hangar raise (re-applied) {System.DateTime.Now:yyyy-MM-dd HH:mm:ss}\n");
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Raise hangar roof");
            int undoGroup = Undo.GetCurrentGroup();

            // 1. meshes
            float raise = SwapMeshes(hangar, log, true);
            log.AppendLine($"raise amount: +{raise:0.000} m");

            // 2. ceiling things go up with the roof
            foreach (var t in all)
            {
                if (!t || !MoveUpNames.Contains(t.name)) continue;
                Undo.RecordObject(t, "Raise hangar roof");
                t.position += Vector3.up * raise;
                log.AppendLine("  moved up: " + t.name);
            }

            // 3. lighting volume covers the taller room (bottom stays on the floor)
            var volume = all.FirstOrDefault(t => t && t.name == VolumeName);
            if (volume && volume.TryGetComponent<BoxCollider>(out var box))
            {
                Undo.RecordObject(box, "Raise hangar roof"); Undo.RecordObject(volume, "Raise hangar roof");
                box.size += Vector3.up * raise;
                volume.position += Vector3.up * (raise * 0.5f);
                log.AppendLine($"  volume {VolumeName} grown to {box.size.y:0.00} m");
            }

            // 4. layout.json, then the power lines from it (their hangar end is on the roof)
            var layout = UpdateLayout(raise, log);
            if (layout != null) RebuildPowerLines(layout, all, log);

            Undo.CollapseUndoOperations(undoGroup);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            File.WriteAllText(Path.Combine(CyberfarmScan.ReportDir, "hangar_raise_log.txt"), log.ToString());
            Debug.Log($"[Cyberfarm] Hangar raised +{raise:0.00} m. The giant mechs can stop ducking now. Scene saved.\n{log}");
        }

        /// Swaps hangar part meshes (MeshFilter + MeshCollider) under the hangar for the raised versions.
        /// Also called by "3. Build farm" so rebuilds keep the tall hangar. Returns the raise amount in metres.
        public static float SwapMeshes(Transform hangar, StringBuilder log, bool undo = false)
        {
            var raised = LoadRaised();
            float raise = -1f; int swapped = 0;
            foreach (var f in hangar.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!f.sharedMesh || !raised.TryGetValue(f.sharedMesh.name, out var tall)) continue;
                if (raise < 0f && !f.sharedMesh.name.Contains("glass")) raise = tall.bounds.max.y - f.sharedMesh.bounds.max.y;
                var old = f.sharedMesh;
                if (undo) Undo.RecordObject(f, "Raise hangar roof");
                f.sharedMesh = tall;
                foreach (var mc in f.GetComponents<MeshCollider>())
                {
                    if (mc.sharedMesh != old) continue;
                    if (undo) Undo.RecordObject(mc, "Raise hangar roof");
                    mc.sharedMesh = tall;
                }
                swapped++;
            }
            if (raise <= 0f) raise = FallbackRaise;
            log?.AppendLine($"hangar meshes raised: {swapped} renderers");
            return raise;
        }

        static Dictionary<string, Mesh> LoadRaised()
        {
            var map = new Dictionary<string, Mesh>();
            if (!AssetDatabase.IsValidFolder(RaisedFolder)) return map;
            foreach (var guid in AssetDatabase.FindAssets("t:Mesh", new[] { RaisedFolder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                var match = Regex.Match(Path.GetFileNameWithoutExtension(path), @"^(.*)_[0-9a-fA-F]{8}_Raised$");   // Hangar_part_02_dc1f64ce_Raised
                if (mesh && match.Success) map[match.Groups[1].Value] = mesh;
            }
            return map;
        }

        static FLayout UpdateLayout(float raise, StringBuilder log)
        {
            string path = Path.Combine(CyberfarmScan.ReportDir, "layout.json");
            if (!File.Exists(path)) { log.AppendLine("layout.json not found - scene changed only"); return null; }
            var L = JsonUtility.FromJson<FLayout>(File.ReadAllText(path));
            var vol = L.volumes?.FirstOrDefault(v => v.name == VolumeName);
            if (vol != null && vol.size.y > 9.5f) { log.AppendLine("layout.json already raised - left as is"); return L; }

            string backup = Path.Combine(CyberfarmScan.ReportDir, "layout.before_hangar_raise.json");
            if (!File.Exists(backup)) File.Copy(path, backup);
            var up = Vector3.up * raise;
            foreach (var i in L.items.Where(i => MoveUpNames.Contains(i.name))) i.pos += up;
            foreach (var l in L.lights.Where(l => MoveUpNames.Contains(l.name))) l.pos += up;
            foreach (var c in L.cables.Where(c => MoveUpNames.Contains(c.name))) { c.a += up; c.b += up; }
            foreach (var c in L.cables.Where(c => PowerLineNames.Contains(c.name))) c.b += up;   // hangar end only
            if (vol != null) { vol.size += up; vol.pos += up * 0.5f; }
            File.WriteAllText(path, JsonUtility.ToJson(L, true));
            log.AppendLine("layout.json updated (backup: layout.before_hangar_raise.json)");
            return L;
        }

        // same catenary as CyberfarmBuild.MakeCable, only the mesh is replaced
        static void RebuildPowerLines(FLayout L, Transform[] all, StringBuilder log)
        {
            Transform Find(string n) => all.FirstOrDefault(t => t && t.name == n);
            foreach (var c in L.cables.Where(c => PowerLineNames.Contains(c.name)))
            {
                var go = Find(c.name); var from = Find(c.from); var to = Find(c.to);
                if (!go || !from || !to || !go.TryGetComponent<MeshFilter>(out var mf)) { log.AppendLine("  ?? power line not rebuilt: " + c.name); continue; }
                Vector3 a = from.TransformPoint(c.a), b = to.TransformPoint(c.b);
                var pts = new Vector3[18];
                for (int i = 0; i < pts.Length; i++)
                {
                    float t = i / (float)(pts.Length - 1);
                    var p = Vector3.Lerp(a, b, t);
                    p.y -= c.sag * 4f * t * (1f - t);
                    pts[i] = go.InverseTransformPoint(p);
                }
                var mesh = Tube(pts, c.radius, 6);
                mesh.name = go.name;
                Undo.RecordObject(mf, "Raise hangar roof");
                mf.sharedMesh = mesh;
                log.AppendLine("  power line rebuilt: " + c.name);
            }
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
                Vector3 upDir = Vector3.Cross(side, fwd);
                for (int s = 0; s <= sides; s++)
                {
                    float ang = s / (float)sides * Mathf.PI * 2f;
                    Vector3 n = side * Mathf.Cos(ang) + upDir * Mathf.Sin(ang);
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
    }
}
