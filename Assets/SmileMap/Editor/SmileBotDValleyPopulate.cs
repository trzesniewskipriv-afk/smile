#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using B = SmileMap.EditorTools.SmileBotDValleyBuilder;

namespace SmileMap.EditorTools
{
    /// <summary>Paint, trees and grass for the BotD valley tiles, and clean-up of the carved Terrain Sample canyon.</summary>
    public static class SmileBotDValleyPopulate
    {
        // layer order on BotD tiles: Grass, ForestFloor, Stones, DriedGrass, Cliff, Soil
        public static string PaintTile(string name)
        {
            var t = GameObject.Find(name).GetComponent<Terrain>(); var d = t.terrainData; var o = t.transform.position;
            if (d.terrainLayers.Length < 6) { var src = GameObject.Find("BotD_1_0").GetComponent<Terrain>().terrainData; d.terrainLayers = src.terrainLayers; }
            int R = d.alphamapResolution; var a = new float[R, R, 6];
            for (int j = 0; j < R; j++) for (int i = 0; i < R; i++)
            {
                float u = (i + 0.5f) / R, v = (j + 0.5f) / R; float x = o.x + u * 1000f, z = o.z + v * 1000f;
                float st = d.GetSteepness(u, v); float rd = B.RoadDist(new Vector2(x, z)); float r = B.OvalR(x, z);
                float n1 = Mathf.PerlinNoise(x * 0.01f, z * 0.01f), n2 = Mathf.PerlinNoise(x * 0.03f + 11, z * 0.03f + 3);
                float w0 = 0.6f + n1, w1 = 1.4f - n1 + 0.3f * n2, w2 = 0.15f + Mathf.Clamp01((n2 - 0.65f) * 3f), w3 = Mathf.Clamp01((n1 - 0.6f) * 2.5f);
                float cliffAt = r > 1f ? 26f : 32f; float cl = Mathf.Clamp01((st - cliffAt) / 6f) * 6f;
                float soil = rd < 4.5f ? 8f : rd < 7.5f ? 8f * (7.5f - rd) / 3f : 0f;
                if (rd < 7.5f) cl = 0;
                float sum = w0 + w1 + w2 + w3 + cl + soil;
                a[j, i, 0] = w0 / sum; a[j, i, 1] = w1 / sum; a[j, i, 2] = w2 / sum; a[j, i, 3] = w3 / sum; a[j, i, 4] = cl / sum; a[j, i, 5] = soil / sum;
            }
            d.SetAlphamaps(0, 0, a); EditorUtility.SetDirty(d); return name + " painted";
        }

        public static string TreesTile(string name)
        {
            var t = GameObject.Find(name).GetComponent<Terrain>(); var d = t.terrainData; var o = t.transform.position;
            if (d.treePrototypes.Length < 9) d.treePrototypes = GameObject.Find("BotD_1_0").GetComponent<Terrain>().terrainData.treePrototypes;
            var rng = new System.Random(4242 + name.GetHashCode()); var list = new List<TreeInstance>();
            for (float z = 4; z < 1000; z += 8) for (float x = 4; x < 1000; x += 8)
            {
                float wx = o.x + x + (float)(rng.NextDouble() - 0.5) * 7f, wz = o.z + z + (float)(rng.NextDouble() - 0.5) * 7f;
                float u = (wx - o.x) / 1000f, v = (wz - o.z) / 1000f; if (u < 0 || u > 1 || v < 0 || v > 1) continue;
                double roll = rng.NextDouble(); double pick = rng.NextDouble(); float sc = 0.8f + (float)rng.NextDouble() * 0.5f; float rot = (float)rng.NextDouble() * 6.283f;
                float rd = B.RoadDist(new Vector2(wx, wz)); if (rd < 55f) continue;
                float st = d.GetSteepness(u, v); if (st > 38f) continue;
                float h = d.GetInterpolatedHeight(u, v); if (h > 820f) continue;
                float forest = Mathf.PerlinNoise(wx * 0.006f + 50, wz * 0.006f + 50);
                float p = Mathf.Clamp01((forest - 0.3f) * 1.6f) * (st > 30f ? 0.4f : 1f) * Mathf.Clamp01((rd - 55f) / 40f + 0.3f);
                if (roll > p) continue;
                int proto = pick < 0.88 ? (int)(pick / 0.88 * 5) : pick < 0.92 ? 5 : pick < 0.96 ? 6 : 7;
                list.Add(new TreeInstance { prototypeIndex = proto, position = new Vector3(u, h / d.size.y, v), widthScale = sc, heightScale = sc, rotation = rot, color = Color.white, lightmapColor = Color.white });
            }
            d.SetTreeInstances(list.ToArray(), true); EditorUtility.SetDirty(d); return name + " trees " + list.Count;
        }

        public static string DetailsTile(string name)
        {
            var t = GameObject.Find(name).GetComponent<Terrain>(); var d = t.terrainData; var o = t.transform.position;
            if (d.detailPrototypes.Length < 8) { var src = GameObject.Find("BotD_1_0").GetComponent<Terrain>().terrainData; d.SetDetailResolution(1024, 32); d.SetDetailScatterMode(DetailScatterMode.InstanceCountMode); d.detailPrototypes = src.detailPrototypes; }
            int R = d.detailResolution; var rng = new System.Random(99 + name.GetHashCode());
            var L = new int[8][,]; for (int k = 0; k < 8; k++) L[k] = new int[R, R];
            for (int j = 0; j < R; j++) for (int i = 0; i < R; i++)
            {
                float u = (i + 0.5f) / R, v = (j + 0.5f) / R; float x = o.x + u * 1000f, z = o.z + v * 1000f;
                float st = d.GetSteepness(u, v); if (st > 30f) continue;
                float rd = B.RoadDist(new Vector2(x, z)); if (rd < 5f) continue;
                if (d.GetInterpolatedHeight(u, v) > 780f) continue;
                float forest = Mathf.PerlinNoise(x * 0.006f + 50, z * 0.006f + 50); float n = Mathf.PerlinNoise(x * 0.05f, z * 0.05f);
                double r1 = rng.NextDouble(), r2 = rng.NextDouble();
                if (forest > 0.5f && r1 < 0.12) L[(int)(r2 * 3)][j, i] = 1; // ferns under forest
                else if (r1 < 0.55) { int g = n < 0.4f ? 3 : n < 0.7f ? 4 : 5; L[g][j, i] = rd < 7.5f ? 1 : 2; }
                else if (r1 < 0.6) L[6][j, i] = 1; else if (r1 < 0.62 && forest > 0.4f) L[7][j, i] = 1;
            }
            for (int k = 0; k < 8; k++) d.SetDetailLayer(0, 0, k, L[k]);
            EditorUtility.SetDirty(d); return name + " details";
        }

        /// <summary>Terrain Sample canyon: cliff paint on the new walls, trees re-grounded or removed on cliffs.</summary>
        public static string SampleCleanup()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var name in new[] { "Sample_0_1", "Sample_0_2" })
            {
                var t = GameObject.Find(name).GetComponent<Terrain>(); var d = t.terrainData; var o = t.transform.position;
                var bk = AssetDatabase.LoadAssetAtPath<TerrainData>("Assets/SmileMap/Backups/BotDRoad_20261214/" + name + "_before_valley.asset");
                int cliff = System.Array.FindIndex(d.terrainLayers, l => l != null && l.name == "Cliff_Mossy_E");
                int R = d.alphamapResolution; var a = d.GetAlphamaps(0, 0, R, R); int L = a.GetLength(2); int painted = 0;
                for (int j = 0; j < R; j++) for (int i = 0; i < R; i++)
                {
                    float u = (i + 0.5f) / R, v = (j + 0.5f) / R;
                    float cut = bk.GetInterpolatedHeight(u, v) - d.GetInterpolatedHeight(u, v); if (cut < 2f) continue;
                    float x = o.x + u * d.size.x, z = o.z + v * d.size.z; if (B.RoadDist(new Vector2(x, z)) < 7.5f) continue;
                    float w = Mathf.Clamp01((d.GetSteepness(u, v) - 24f) / 10f) * Mathf.Clamp01(cut / 6f); if (w <= 0) continue;
                    for (int k = 0; k < L; k++) a[j, i, k] *= (1 - w); a[j, i, cliff] += w; painted++;
                }
                d.SetAlphamaps(0, 0, a);
                var trees = d.treeInstances; var keep = new List<TreeInstance>(trees.Length); int moved = 0, removed = 0;
                foreach (var ti in trees)
                {
                    float gh = d.GetInterpolatedHeight(ti.position.x, ti.position.z) / d.size.y;
                    if (Mathf.Abs(gh - ti.position.y) * d.size.y > 0.05f)
                    {
                        if (d.GetSteepness(ti.position.x, ti.position.z) > 42f) { removed++; continue; }
                        var p = ti.position; p.y = gh; var tt = ti; tt.position = p; keep.Add(tt); moved++;
                    }
                    else keep.Add(ti);
                }
                d.SetTreeInstances(keep.ToArray(), false); EditorUtility.SetDirty(d);
                sb.AppendLine(name + " cliff px " + painted + ", trees moved " + moved + ", removed " + removed);
            }
            return sb.ToString();
        }

        /// <summary>Puts every BotDRoad rock back on the ground (a quarter of its height buried).</summary>
        public static string RegroundRocks()
        {
            var root = GameObject.Find("BotDRoad/Rocks"); int n = 0;
            foreach (Transform c in root.transform)
            {
                var rs = c.GetComponentsInChildren<Renderer>(); if (rs.Length == 0) continue;
                var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
                var p = c.position; float gh = float.NaN;
                foreach (var t in Terrain.activeTerrains)
                {
                    var o = t.transform.position; var s = t.terrainData.size;
                    if (p.x >= o.x && p.x <= o.x + s.x && p.z >= o.z && p.z <= o.z + s.z) { gh = t.SampleHeight(p) + o.y; break; }
                }
                if (float.IsNaN(gh)) continue;
                float target = gh - b.size.y * 0.25f; float dy = target - b.min.y;
                if (Mathf.Abs(dy) > 0.3f) { Undo.RecordObject(c, "reground"); c.position = p + Vector3.up * dy; n++; }
            }
            return "rocks moved " + n;
        }
    }
}
#endif
