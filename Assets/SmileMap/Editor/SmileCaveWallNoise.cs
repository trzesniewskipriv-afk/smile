using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// Makes cave walls and ceilings rocky: subdivides the existing cave meshes, then pushes every vertex
// through a continuous world-space Perlin noise field (CaveWallGenerator idea, applied to existing meshes).
// Because the field is the same everywhere, neighbouring cave pieces stay glued together.
// Params: EditorPrefs "SmileCaveWallNoise.Params" (key=value;...). Result: "SmileCaveWallNoise.Result".
public static class SmileCaveWallNoise
{
    const string OutFolder = "Assets/SmileMap/Meshes/CaveNoise";
    const string UndoListTxt = "Assets/SmileMap/Backups/CaveWallNoise_20261214/cave_noise_undo_list.txt";
    static string UndoList => UndoListTxt.Replace(".txt", ".asset");

    static Dictionary<string, string> P;
    static float F(string k, float d) => P.TryGetValue(k, out var v) ? float.Parse(v, CultureInfo.InvariantCulture) : d;

    [MenuItem("Tools/Smile Map/Cave Walls/Dry Run Rocky Noise")]
    public static void DryMenu() => Run(true);
    [MenuItem("Tools/Smile Map/Cave Walls/Apply Rocky Noise")]
    public static void ApplyMenu() => Run(false);
    [MenuItem("Tools/Smile Map/Cave Walls/Undo Rocky Noise")]
    public static void UndoMenu()
    {
        var sb = new StringBuilder();
        var ta = AssetDatabase.LoadAssetAtPath<TextAsset>(UndoList);
        if (!ta) { EditorPrefs.SetString("SmileCaveWallNoise.Result", "no undo list"); return; }
        int n = 0;
        foreach (var line in ta.text.Split('\n'))
        {
            var a = line.Trim().Split('|'); if (a.Length < 3) continue;
            var go = FindPath(a[0]); if (!go) continue;
            var mesh = AssetDatabase.LoadAllAssetsAtPath(a[1]).OfType<Mesh>().FirstOrDefault(m => m.name == a[2]);
            if (!mesh) continue;
            var mf = go.GetComponent<MeshFilter>(); Undo.RecordObject(mf, "Undo cave noise"); mf.sharedMesh = mesh;
            var mc = go.GetComponent<MeshCollider>(); if (mc && a.Length > 3 && a[3] == "col") { Undo.RecordObject(mc, "Undo cave noise"); mc.sharedMesh = mesh; }
            n++;
        }
        EditorSceneManager.MarkAllScenesDirty();
        EditorPrefs.SetString("SmileCaveWallNoise.Result", "restored " + n);
    }

    static GameObject FindPath(string path)
    {
        var parts = path.Split('/');
        var roots = EditorSceneManager.GetActiveScene().GetRootGameObjects();
        var cur = roots.FirstOrDefault(r => r.name == parts[0]);
        for (int i = 1; cur && i < parts.Length; i++) { var t = cur.transform.Find(parts[i]); cur = t ? t.gameObject : null; }
        return cur;
    }

    static string PathOf(Transform t) { string s = t.name; while (t.parent) { t = t.parent; s = t.name + "/" + s; } return s; }

    static void Run(bool dry)
    {
        string res;
        try { res = Process(dry, EditorPrefs.GetString("SmileCaveWallNoise.Params", "")); }
        catch (System.Exception e) { res = "ERROR " + e; }
        EditorPrefs.SetString("SmileCaveWallNoise.Result", res);
        Debug.Log("[SmileCaveWallNoise] " + res);
    }

    // ---- noise field ----
    static float amp, freq, rough, persist, offs; static int oct;
    static float N3(Vector3 p, float o)
    {
        float a = Mathf.PerlinNoise(p.x + o, p.y + o * 1.7f);
        float b = Mathf.PerlinNoise(p.y + o * 2.3f, p.z + o);
        float c = Mathf.PerlinNoise(p.z + o * 0.6f, p.x + o * 3.1f);
        return (a + b + c) / 3f * 2f - 1f;
    }
    static Vector3 Field(Vector3 w)
    {
        Vector3 d = Vector3.zero; float a = 1f, f = freq, norm = 0f;
        for (int i = 0; i < oct; i++)
        {
            var q = w * f;
            d += a * new Vector3(N3(q, offs + 11.3f), N3(q, offs + 47.9f), N3(q, offs + 83.1f));
            norm += a; a *= persist; f *= rough;
        }
        return d / norm * amp * 2.2f; // 3-way average shrinks the range, scale back up
    }

    static string Process(bool dry, string ptxt)
    {
        P = ptxt.Split(';').Select(s => s.Split('=')).Where(a => a.Length == 2).ToDictionary(a => a[0].Trim(), a => a[1].Trim());
        float L = F("edge", 1.0f);
        amp = F("amp", 0.6f); freq = F("freq", 0.15f); rough = F("rough", 2.1f); persist = F("persist", 0.5f); oct = (int)F("oct", 3); offs = F("seed", 7f) * 13.7f;
        float holeR = F("holeR", 6f), holeFade = F("holeFade", 4f), collarR = F("collarR", 2.5f), collarFade = F("collarFade", 4f);
        int maxSeg = (int)F("maxSeg", 12);

        var wet = AssetDatabase.LoadAssetAtPath<Material>("Assets/SmileMap/Materials/SmileCaveRock_Wet.mat");
        var targets = new List<MeshRenderer>();
        foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include))
        {
            if (!r.sharedMaterials.Contains(wet)) continue;
            var mf = r.GetComponent<MeshFilter>(); if (!mf || !mf.sharedMesh) continue;
            string mp = AssetDatabase.GetAssetPath(mf.sharedMesh);
            if (mp.StartsWith("Assets/NatureManufacture")) continue;        // boulder props, keep
            if (mp.StartsWith(OutFolder)) continue;                         // already done
            var path = PathOf(r.transform);
            if (path.Contains("RiverCave_EntranceRocks")) continue;          // collar + seam rocks
            if (P.TryGetValue("only", out var only) && !path.Contains(only)) continue;
            targets.Add(r);
        }

        // keep-out points: sky holes and the river cave mouth collar
        var holes = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include).Where(t => t.name == "SkyHoleGlow").Select(t => t.position).ToList();
        var collarGo = GameObject.Find("RiverCave_MouthCollar");
        var collarPts = new List<Vector3>();
        if (collarGo) { var cm = collarGo.GetComponent<MeshFilter>().sharedMesh; foreach (var v in cm.vertices) collarPts.Add(collarGo.transform.TransformPoint(v)); }

        long triIn = 0, triOut = 0, vOut = 0; int counter = 0;
        var sb = new StringBuilder();
        var undo = new StringBuilder();
        if (!dry) { EnsureFolder(OutFolder); EnsureFolder(System.IO.Path.GetDirectoryName(UndoList).Replace('\\', '/')); }

        foreach (var r in targets)
        {
            var mf = r.GetComponent<MeshFilter>(); var src = mf.sharedMesh; var tr = r.transform;
            var sv = src.vertices; var suv = src.uv;
            bool hasUV = suv != null && suv.Length == sv.Length;
            var wv = sv.Select(v => tr.TransformPoint(v)).ToArray();

            var verts = new List<Vector3>(); var uvs = new List<Vector2>();
            var map = new Dictionary<Vector3Int, int>();
            int Add(Vector3 w, Vector2 uv)
            {
                var k = new Vector3Int(Mathf.RoundToInt(w.x * 500f), Mathf.RoundToInt(w.y * 500f), Mathf.RoundToInt(w.z * 500f));
                if (map.TryGetValue(k, out var id)) return id;
                id = verts.Count; verts.Add(w); uvs.Add(uv); map[k] = id; return id;
            }
            int Seg(int i, int j) => Mathf.Clamp(Mathf.CeilToInt(Vector3.Distance(wv[i], wv[j]) / L), 1, maxSeg);
            float Snap(float t, int n) => Mathf.Round(t * n) / n;

            var subTris = new List<List<int>>();
            for (int s = 0; s < src.subMeshCount; s++)
            {
                var tris = src.GetTriangles(s); var outT = new List<int>();
                triIn += tris.Length / 3;
                for (int t = 0; t < tris.Length; t += 3)
                {
                    int ia = tris[t], ib = tris[t + 1], ic = tris[t + 2];
                    int nab = Seg(ia, ib), nbc = Seg(ib, ic), nca = Seg(ic, ia);
                    int N = Mathf.Max(nab, Mathf.Max(nbc, nca));
                    if (dry) { triOut += N * N; continue; }
                    var grid = new int[N + 1, N + 1];
                    for (int i = 0; i <= N; i++)
                        for (int j = 0; i + j <= N; j++)
                        {
                            float u = (float)i / N, v = (float)j / N; // weights for b and c
                            if (j == 0) u = Snap(u, nab);                       // edge a-b
                            else if (i == 0) v = Snap(v, nca);                  // edge a-c
                            else if (i + j == N) { float tt = Snap(v, nbc); v = tt; u = 1f - tt; } // edge b-c
                            float w0 = 1f - u - v;
                            var wp = wv[ia] * w0 + wv[ib] * u + wv[ic] * v;
                            var uv = hasUV ? suv[ia] * w0 + suv[ib] * u + suv[ic] * v : Vector2.zero;
                            grid[i, j] = Add(wp, uv);
                        }
                    for (int i = 0; i < N; i++)
                        for (int j = 0; i + j < N; j++)
                        {
                            Tri(outT, grid[i, j], grid[i + 1, j], grid[i, j + 1]);
                            if (i + j < N - 1) Tri(outT, grid[i + 1, j], grid[i + 1, j + 1], grid[i, j + 1]);
                        }
                }
                subTris.Add(outT);
            }
            if (dry) continue;

            // displace
            for (int i = 0; i < verts.Count; i++)
            {
                var w = verts[i];
                float k = 1f;
                foreach (var h in holes) { float d = Vector3.Distance(w, h); if (d < holeR + holeFade) k = Mathf.Min(k, Mathf.Clamp01((d - holeR) / holeFade)); }
                if (collarPts.Count > 0 && r.bounds.SqrDistance(collarGo.transform.position) < 60f * 60f)
                {
                    float md = float.MaxValue; foreach (var c in collarPts) { float d = (c - w).sqrMagnitude; if (d < md) md = d; }
                    md = Mathf.Sqrt(md); if (md < collarR + collarFade) k = Mathf.Min(k, Mathf.Clamp01((md - collarR) / collarFade));
                }
                verts[i] = w + Field(w) * k;
            }

            var mesh = new Mesh { name = src.name + "_rocky" };
            mesh.indexFormat = verts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(verts.Select(w => tr.InverseTransformPoint(w)).ToList());
            if (hasUV) mesh.SetUVs(0, uvs);
            mesh.subMeshCount = subTris.Count;
            for (int s = 0; s < subTris.Count; s++) mesh.SetTriangles(subTris[s], s);
            mesh.RecalculateNormals(); mesh.RecalculateTangents(); mesh.RecalculateBounds();
            triOut += mesh.triangles.Length / 3; vOut += verts.Count;

            string safe = PathOf(tr).Replace('/', '_').Replace(' ', '_');
            if (safe.Length > 120) safe = safe.Substring(safe.Length - 120);
            string outPath = OutFolder + "/" + safe + "_" + (++counter).ToString("000") + ".asset";
            AssetDatabase.CreateAsset(mesh, outPath);

            var mc = r.GetComponent<MeshCollider>();
            bool col = mc && mc.sharedMesh == src;
            undo.AppendLine(PathOf(tr) + "|" + AssetDatabase.GetAssetPath(src) + "|" + src.name + "|" + (col ? "col" : "nocol"));
            Undo.RecordObject(mf, "Cave rocky noise"); mf.sharedMesh = mesh;
            if (col) { Undo.RecordObject(mc, "Cave rocky noise"); mc.sharedMesh = mesh; }
        }

        if (!dry)
        {
            var old = AssetDatabase.LoadAssetAtPath<TextAsset>(UndoList);
            string text = (old ? old.text : "") + undo.ToString();
            var ta = new TextAsset(text);
            AssetDatabase.DeleteAsset(UndoList);
            AssetDatabase.CreateAsset(ta, UndoList);
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkAllScenesDirty();
        }
        sb.AppendLine($"{(dry ? "DRY" : "APPLIED")} meshes {targets.Count} tris in {triIn} out {triOut} verts {vOut} holes {holes.Count} collarPts {collarPts.Count}");
        return sb.ToString();
    }

    static void Tri(List<int> l, int a, int b, int c) { if (a == b || b == c || a == c) return; l.Add(a); l.Add(b); l.Add(c); }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        var parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
    }
}
