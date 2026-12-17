#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SmileMap.EditorTools
{
    /// <summary>
    /// Dec 14: ground along the mountain road between map1 and map2 (connector tiles 3_-1, 4_-1, 3_-2, 4_-2).
    /// Strips touching the tarmac = Ravibio "Moss 2", everything else = Ravibio "Forest 2". Old brown/grey layers removed.
    /// </summary>
    public static class SmileRoadGroundPaint
    {
        const string Tex = "Assets/HDRP Surfaces Starter Pack/Surfaces/Textures/";
        const string LayerDir = "Assets/SmileMap/RoadGround";
        const string BackupDir = "Assets/SmileMap/Backups/RoadGround_20261214";
        static readonly string[] Tiles = { "Terrain_3_-1", "Terrain_4_-1", "Terrain_3_-2", "Terrain_4_-2" };
        public static float StripInner = 9f, StripOuter = 13f, EdgeFade = 48f, TileSize = 6f;

        static TerrainLayer MakeLayer(string name, string folder, string prefix)
        {
            string path = LayerDir + "/" + name + ".terrainlayer";
            var l = AssetDatabase.LoadAssetAtPath<TerrainLayer>(path);
            if (l == null) { l = new TerrainLayer(); AssetDatabase.CreateAsset(l, path); }
            l.diffuseTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(Tex + folder + "/" + prefix + "_4K_Albedo.png");
            l.normalMapTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(Tex + folder + "/" + prefix + "_4K_Normal.png");
            l.maskMapTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(Tex + folder + "/" + prefix + "_4K_Mask.tif");
            l.tileSize = new Vector2(TileSize, TileSize); l.normalScale = 1f;
            EditorUtility.SetDirty(l); return l;
        }

        static float[,] RoadDistance(Terrain t, Vector3[] pts, int R)
        {
            var d = t.terrainData; var o = t.transform.position; float cs = d.size.x / R;
            var dist = new float[R, R];
            for (int j = 0; j < R; j++) for (int i = 0; i < R; i++) dist[j, i] = 1e6f;
            foreach (var p in pts)
            {
                if (p.x < o.x - 30 || p.z < o.z - 30 || p.x > o.x + d.size.x + 30 || p.z > o.z + d.size.z + 30) continue;
                int i = Mathf.FloorToInt((p.x - o.x) / cs), j = Mathf.FloorToInt((p.z - o.z) / cs); int rr = Mathf.CeilToInt(20f / cs);
                for (int dj = -rr; dj <= rr; dj++) for (int di = -rr; di <= rr; di++)
                {
                    int ii = i + di, jj = j + dj; if (ii < 0 || jj < 0 || ii >= R || jj >= R) continue;
                    float cx = o.x + (ii + 0.5f) * cs, cz = o.z + (jj + 0.5f) * cs;
                    float dd = Mathf.Sqrt((cx - p.x) * (cx - p.x) + (cz - p.z) * (cz - p.z));
                    if (dd < dist[jj, ii]) dist[jj, ii] = dd;
                }
            }
            return dist;
        }

        static readonly int[] PineProtos = { 0, 1, 1, 2, 4, 5, 7, 8, 8, 11, 13, 14 };
        static readonly int[] SmallProtos = { 15, 16, 17, 18, 23, 24 };

        /// <summary>Request: "add much more trees in road valley mountains". Appends pines to the 4 connector tiles.</summary>
        public static string Trees(float spacing = 9f, int seed = 777)
        {
            var road = Object.FindObjectsByType<MeshFilter>().First(m => m.name == "Tarmac_Mountain");
            var tr = road.transform; var pts = road.sharedMesh.vertices.Select(v => tr.TransformPoint(v)).ToArray();
            var sb = new System.Text.StringBuilder();
            foreach (var name in Tiles)
            {
                var t = Terrain.activeTerrains.First(x => x.name == name); var d = t.terrainData; var o = t.transform.position;
                var dist = RoadDistance(t, pts, 256); var rng = new System.Random(seed + name.GetHashCode());
                var list = new List<TreeInstance>(d.treeInstances); int before = list.Count, covered = 0;
                for (float z = spacing / 2; z < d.size.z; z += spacing) for (float x = spacing / 2; x < d.size.x; x += spacing)
                {
                    float wx = o.x + x + (float)(rng.NextDouble() - 0.5) * spacing * 0.9f, wz = o.z + z + (float)(rng.NextDouble() - 0.5) * spacing * 0.9f;
                    double roll = rng.NextDouble(), pick = rng.NextDouble(), sc = 0.8 + rng.NextDouble() * 0.6; float rot = (float)rng.NextDouble() * 6.283f;
                    float u = (wx - o.x) / d.size.x, v = (wz - o.z) / d.size.z; if (u <= 0 || v <= 0 || u >= 1 || v >= 1) continue;
                    float rd = dist[Mathf.Clamp((int)(v * 256), 0, 255), Mathf.Clamp((int)(u * 256), 0, 255)]; if (rd < 9f) continue;
                    float st = d.GetSteepness(u, v); if (st > 42f) continue;
                    float forest = Mathf.PerlinNoise(wx * 0.005f + 300, wz * 0.005f + 300);
                    float p = Mathf.Clamp01(0.45f + forest * 0.6f) * (st > 34f ? 0.5f : 1f);
                    if (roll > p) continue;
                    float h = d.GetInterpolatedHeight(u, v);
                    // skip spots buried under background mountain meshes
                    if (Physics.Raycast(new Vector3(wx, 3000f, wz), Vector3.down, out var hit, 4000f) && hit.collider is not TerrainCollider && hit.point.y > h + o.y + 1f) { covered++; continue; }
                    int proto = pick < 0.88 ? PineProtos[(int)(pick / 0.88 * PineProtos.Length) % PineProtos.Length] : SmallProtos[(int)((pick - 0.88) / 0.12 * SmallProtos.Length) % SmallProtos.Length];
                    list.Add(new TreeInstance { prototypeIndex = proto, position = new Vector3(u, h / d.size.y, v), widthScale = (float)sc, heightScale = (float)sc, rotation = rot, color = Color.white, lightmapColor = Color.white });
                }
                Undo.RegisterCompleteObjectUndo(d, "More road valley trees");
                d.SetTreeInstances(list.ToArray(), true); EditorUtility.SetDirty(d);
                sb.AppendLine(name + ": " + before + " -> " + list.Count + " (skipped under mountain meshes " + covered + ")");
            }
            AssetDatabase.SaveAssets();
            return sb.ToString();
        }

        public static string Run()
        {
            if (!AssetDatabase.IsValidFolder(LayerDir)) AssetDatabase.CreateFolder("Assets/SmileMap", "RoadGround");
            if (!AssetDatabase.IsValidFolder(BackupDir)) AssetDatabase.CreateFolder("Assets/SmileMap/Backups", "RoadGround_20261214");
            var forest = MakeLayer("Ravibio_Forest2", "Forest_2", "Forest_2");
            var moss = MakeLayer("Ravibio_Moss2", "Moss_2", "Moss_2");

            // road vertices in world space
            var road = Object.FindObjectsByType<MeshFilter>().First(m => m.name == "Tarmac_Mountain");
            var verts = road.sharedMesh.vertices; var tr = road.transform;
            var pts = verts.Select(v => tr.TransformPoint(v)).ToArray();

            var sb = new System.Text.StringBuilder();
            foreach (var name in Tiles)
            {
                var t = Terrain.activeTerrains.First(x => x.name == name); var d = t.terrainData; var o = t.transform.position;
                string src = AssetDatabase.GetAssetPath(d); string bk = BackupDir + "/" + System.IO.Path.GetFileNameWithoutExtension(src) + "_before_roadground.asset";
                if (AssetDatabase.LoadAssetAtPath<TerrainData>(bk) == null) AssetDatabase.CopyAsset(src, bk);

                int R = d.alphamapResolution; float cs = d.size.x / R;
                var oldLayers = d.terrainLayers; var old = d.GetAlphamaps(0, 0, R, R);
                // distance to road (chamfer)
                var dist = new float[R, R]; const float INF = 1e6f;
                for (int j = 0; j < R; j++) for (int i = 0; i < R; i++) dist[j, i] = INF;
                foreach (var p in pts)
                {
                    int i = Mathf.FloorToInt((p.x - o.x) / cs), j = Mathf.FloorToInt((p.z - o.z) / cs);
                    for (int dj = -20; dj <= 20; dj++) for (int di = -20; di <= 20; di++)
                    {
                        int ii = i + di, jj = j + dj; if (ii < 0 || jj < 0 || ii >= R || jj >= R) continue;
                        float cx = o.x + (ii + 0.5f) * cs, cz = o.z + (jj + 0.5f) * cs;
                        float dd = Mathf.Sqrt((cx - p.x) * (cx - p.x) + (cz - p.z) * (cz - p.z));
                        if (dd < dist[jj, ii]) dist[jj, ii] = dd;
                    }
                }
                bool edgeFadeTile = name == "Terrain_3_-1"; // touches map1 tile 3_0 at z = 0
                var layers = new List<TerrainLayer> { forest, moss }; if (edgeFadeTile) layers.AddRange(oldLayers);
                int L = layers.Count; var a = new float[R, R, L]; int mossPx = 0;
                for (int j = 0; j < R; j++) for (int i = 0; i < R; i++)
                {
                    float m = 1f - Mathf.Clamp01((dist[j, i] - StripInner) / (StripOuter - StripInner));
                    // irregular outer border so the strip doesn't look ruled
                    float wz = o.z + (j + 0.5f) * cs, wx = o.x + (i + 0.5f) * cs;
                    float n = Mathf.PerlinNoise(wx * 0.08f, wz * 0.08f);
                    m = Mathf.Clamp01(m + (n - 0.5f) * 0.6f * (dist[j, i] > StripInner - 3f ? 1f : 0f));
                    if (m > 0.5f) mossPx++;
                    float keepOld = 0f;
                    if (edgeFadeTile) keepOld = Mathf.SmoothStep(0, 1, Mathf.Clamp01(((j + 0.5f) * cs - (d.size.z - EdgeFade)) / EdgeFade));
                    keepOld *= (1f - m);
                    float rest = 1f - keepOld;
                    a[j, i, 0] = rest * (1f - m); a[j, i, 1] = rest * m;
                    if (edgeFadeTile) for (int k = 0; k < oldLayers.Length; k++) a[j, i, 2 + k] = keepOld * old[j, i, k];
                }
                Undo.RegisterCompleteObjectUndo(d, "Road ground paint");
                d.terrainLayers = layers.ToArray(); d.SetAlphamaps(0, 0, a); EditorUtility.SetDirty(d);
                sb.AppendLine(name + ": layers " + L + ", moss px " + mossPx + ", backup " + bk);
            }
            AssetDatabase.SaveAssets();
            return sb.ToString();
        }
    }
}
#endif
