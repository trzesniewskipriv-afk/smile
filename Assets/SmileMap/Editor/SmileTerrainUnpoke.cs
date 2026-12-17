#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SmileMap.EditorTools
{
    /// <summary>
    /// Dec 14: brown stripes on the rock mountains = terrain poking through the background mountain meshes in their gullies.
    /// Where a mountain mesh fully covers the ground (12 m around), the terrain is pushed to 6 m below the lowest mesh point nearby.
    /// Backups: Assets/SmileMap/Backups/RoadGround_20261214/*_before_unpoke.asset
    /// </summary>
    public static class SmileTerrainUnpoke
    {
        public static string Run(string[] tiles, float step = 2f, int radiusCells = 6, float below = 6f, float roadKeep = 15f)
        {
            var road = Object.FindObjectsByType<MeshFilter>().First(m => m.name == "Tarmac_Mountain"); var rtr = road.transform;
            var roadPts = road.sharedMesh.vertices.Select(v => rtr.TransformPoint(v)).Select(p => new Vector2(p.x, p.z)).ToArray();
            var sb = new System.Text.StringBuilder();
            var temp = new List<MeshCollider>();
            var all = Terrain.activeTerrains;
            Bounds area = default; bool first = true;
            foreach (var n in tiles) { var t = all.First(x => x.name == n); var b = new Bounds(t.transform.position + t.terrainData.size * 0.5f, t.terrainData.size + new Vector3(200, 10000, 200)); if (first) { area = b; first = false; } else area.Encapsulate(b); }
            foreach (var mr in Object.FindObjectsByType<MeshRenderer>())
            {
                if (!mr.enabled || !mr.gameObject.activeInHierarchy || !mr.bounds.Intersects(area) || mr.bounds.size.magnitude < 100) continue;
                if (mr.GetComponent<Collider>()) continue; var mf = mr.GetComponent<MeshFilter>(); if (!mf || !mf.sharedMesh) continue;
                var c = mr.gameObject.AddComponent<MeshCollider>(); c.sharedMesh = mf.sharedMesh; temp.Add(c);
            }
            Physics.SyncTransforms();
            try
            {
                foreach (var n in tiles)
                {
                    var t = all.First(x => x.name == n); var d = t.terrainData; var o = t.transform.position; var sz = d.size;
                    string src = AssetDatabase.GetAssetPath(d); string bk = "Assets/SmileMap/Backups/RoadGround_20261214/" + System.IO.Path.GetFileNameWithoutExtension(src) + "_before_unpoke.asset";
                    if (AssetDatabase.LoadAssetAtPath<TerrainData>(bk) == null) AssetDatabase.CopyAsset(src, bk);
                    int G = Mathf.CeilToInt(sz.x / step) + 1; var M = new float[G, G];
                    for (int j = 0; j < G; j++) for (int i = 0; i < G; i++)
                    {
                        float x = o.x + Mathf.Min(i * step, sz.x), z = o.z + Mathf.Min(j * step, sz.z);
                        M[j, i] = float.NaN;
                        if (Physics.Raycast(new Vector3(x, 5000f, z), Vector3.down, out var hit, 8000f) && !(hit.collider is TerrainCollider)) M[j, i] = hit.point.y;
                    }
                    // erosion: min over window, NaN if any NaN
                    var tmp = new float[G, G]; var E = new float[G, G];
                    for (int j = 0; j < G; j++) for (int i = 0; i < G; i++) { float m = float.PositiveInfinity; for (int k = -radiusCells; k <= radiusCells; k++) { int ii = Mathf.Clamp(i + k, 0, G - 1); float v = M[j, ii]; if (float.IsNaN(v)) { m = float.NaN; break; } m = Mathf.Min(m, v); } tmp[j, i] = m; }
                    for (int j = 0; j < G; j++) for (int i = 0; i < G; i++) { float m = float.PositiveInfinity; for (int k = -radiusCells; k <= radiusCells; k++) { int jj = Mathf.Clamp(j + k, 0, G - 1); float v = tmp[jj, i]; if (float.IsNaN(v)) { m = float.NaN; break; } m = Mathf.Min(m, v); } E[j, i] = m; }
                    var roadMask = new bool[G, G]; int rk = Mathf.CeilToInt(roadKeep / step);
                    foreach (var p in roadPts)
                    {
                        int ci = Mathf.RoundToInt((p.x - o.x) / step), cj = Mathf.RoundToInt((p.y - o.z) / step);
                        if (ci < -rk || cj < -rk || ci > G + rk || cj > G + rk) continue;
                        for (int a = -rk; a <= rk; a++) for (int b = -rk; b <= rk; b++) { int ii = ci + a, jj = cj + b; if (ii < 0 || jj < 0 || ii >= G || jj >= G) continue; if (a * a + b * b <= rk * rk) roadMask[jj, ii] = true; }
                    }
                    int R = d.heightmapResolution; var h = d.GetHeights(0, 0, R, R); int changed = 0; float maxDrop = 0;
                    for (int j = 0; j < R; j++) for (int i = 0; i < R; i++)
                    {
                        float x = i * sz.x / (R - 1), z = j * sz.z / (R - 1);
                        float e = E[Mathf.Clamp(Mathf.RoundToInt(z / step), 0, G - 1), Mathf.Clamp(Mathf.RoundToInt(x / step), 0, G - 1)]; if (float.IsNaN(e)) continue;
                        float target = e - below - o.y; float cur = h[j, i] * sz.y; if (cur <= target) continue;
                        if (roadMask[Mathf.Clamp(Mathf.RoundToInt(z / step), 0, G - 1), Mathf.Clamp(Mathf.RoundToInt(x / step), 0, G - 1)]) continue;
                        maxDrop = Mathf.Max(maxDrop, cur - target); h[j, i] = Mathf.Max(0f, target) / sz.y; changed++;
                    }
                    Undo.RegisterCompleteObjectUndo(d, "Unpoke terrain"); d.SetHeights(0, 0, h); EditorUtility.SetDirty(d);
                    sb.AppendLine(n + ": lowered " + changed + " cells, max drop " + maxDrop.ToString("F1") + " m");
                }
            }
            finally { foreach (var c in temp) Object.DestroyImmediate(c); }
            AssetDatabase.SaveAssets();
            return sb.ToString();
        }
    }
}
#endif
