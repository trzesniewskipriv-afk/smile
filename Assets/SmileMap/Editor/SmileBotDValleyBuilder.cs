#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SmileMap.EditorTools
{
    /// <summary>
    /// Builds the Book of the Dead oval valley west of the Terrain Sample and the flat road canyon leading to it.
    /// Wall/rim detail is borrowed from the original Terrain Sample mountain (high-pass of its heightmap),
    /// so carved slopes get real erosion gullies instead of flat planes.
    /// </summary>
    public static class SmileBotDValleyBuilder
    {
        public const float FloorHeight = 40f;
        public const float RoadHalfWidth = 50f;
        const string BackupFolder = "Assets/SmileMap/Backups/BotDRoad_20261214/";
        const string DataFolder = "Assets/SmileMap/BotDValley/Data/";
        const string ScenePath = "Assets/SmileMap/SmileMap_TerrainSample.unity";

        // Road centreline inside the Terrain Sample (canyon) and inside the oval valley.
        static readonly Vector2[] SampleRoad = {
            new Vector2(5227,-4266), new Vector2(5093,-4259), new Vector2(4980,-4239), new Vector2(4894,-4196),
            new Vector2(4808,-4136), new Vector2(4729,-4090), new Vector2(4624,-4069), new Vector2(4554,-4058),
            new Vector2(4480,-4024), new Vector2(4448,-4010), new Vector2(4330,-3930), new Vector2(4180,-3760),
            new Vector2(4040,-3560), new Vector2(3880,-3380), new Vector2(3600,-3200), new Vector2(3150,-3000) };

        public static readonly Vector2 OvalCentre = new Vector2(3150, -3000);
        public const float OvalA = 1250f, OvalB = 750f;

        static float[,] _detail; // erosion detail, metres, 2049x2049 over 1000 m
        static int _detailN;

        public static float RoadDist(Vector2 q)
        {
            float best = 1e9f;
            for (int i = 0; i < SampleRoad.Length - 1; i++)
            {
                var a = SampleRoad[i]; var b = SampleRoad[i + 1]; var ab = b - a;
                float t = Mathf.Clamp01(Vector2.Dot(q - a, ab) / ab.sqrMagnitude);
                best = Mathf.Min(best, (a + ab * t - q).magnitude);
            }
            return best;
        }

        public static float OvalR(float x, float z)
        {
            float dx = (x - OvalCentre.x) / OvalA, dz = (z - OvalCentre.y) / OvalB;
            return Mathf.Sqrt(dx * dx + dz * dz) * (1f + Fbm(x * 0.0015f + 40, z * 0.0015f + 40, 3) * 0.22f);
        }

        /// <summary>Multi-octave Perlin, about -0.5..0.5.</summary>
        public static float Fbm(float x, float z, int oct)
        {
            float s = 0, a = 1, n = 0, f = 1;
            for (int i = 0; i < oct; i++) { s += Mathf.PerlinNoise(x * f + 17.3f * i, z * f + 9.1f * i) * a; n += a; a *= 0.5f; f *= 2.03f; }
            return s / n - 0.5f;
        }

        /// <summary>Ridged Perlin 0..1, sharp crests.</summary>
        public static float Ridge(float x, float z)
        {
            float v = 1f - Mathf.Abs(2f * Mathf.PerlinNoise(x + 5.7f, z + 2.3f) - 1f);
            return v * v;
        }

        /// <summary>High-pass of the original Sample_0_1 mountain: the gullies and ridges it was made to keep.</summary>
        public static void EnsureDetail()
        {
            if (_detail != null) return;
            var src = AssetDatabase.LoadAssetAtPath<TerrainData>(BackupFolder + "Sample_0_1_before_valley.asset");
            if (src == null) { Debug.LogError("SmileBotDValleyBuilder: backup Sample_0_1_before_valley.asset missing"); return; }
            int n = src.heightmapResolution; float hs = src.size.y;
            var h = src.GetHeights(0, 0, n, n);
            var a = new float[n, n]; var b = new float[n, n];
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++) a[y, x] = h[y, x] * hs;
            const int r = 28; // ~14 m box, two passes
            for (int pass = 0; pass < 2; pass++)
            {
                BoxX(a, b, n, r); BoxY(b, a, n, r);
            }
            _detail = new float[n, n];
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                _detail[y, x] = Mathf.Clamp(h[y, x] * hs - a[y, x], -25f, 25f);
            _detailN = n;
        }

        static void BoxX(float[,] s, float[,] d, int n, int r)
        {
            for (int y = 0; y < n; y++)
            {
                float sum = 0; int cnt = 0;
                for (int x = -r; x <= r; x++) if (x >= 0 && x < n) { sum += s[y, x]; cnt++; }
                for (int x = 0; x < n; x++)
                {
                    d[y, x] = sum / cnt;
                    int o = x - r, i = x + r + 1;
                    if (o >= 0) { sum -= s[y, o]; cnt--; }
                    if (i < n) { sum += s[y, i]; cnt++; }
                }
            }
        }

        static void BoxY(float[,] s, float[,] d, int n, int r)
        {
            for (int x = 0; x < n; x++)
            {
                float sum = 0; int cnt = 0;
                for (int y = -r; y <= r; y++) if (y >= 0 && y < n) { sum += s[y, x]; cnt++; }
                for (int y = 0; y < n; y++)
                {
                    d[y, x] = sum / cnt;
                    int o = y - r, i = y + r + 1;
                    if (o >= 0) { sum -= s[o, x]; cnt--; }
                    if (i < n) { sum += s[i, x]; cnt++; }
                }
            }
        }

        /// <summary>Erosion detail at a world point. Mirrored tiling (ping-pong) so there are no seams.</summary>
        public static float Detail(float x, float z, float offX = 0, float offZ = 0)
        {
            float u = Mathf.PingPong((x + offX) / 1000f, 1f), v = Mathf.PingPong((z + offZ) / 1000f, 1f);
            float fx = u * (_detailN - 1), fy = v * (_detailN - 1);
            int x0 = Mathf.Clamp((int)fx, 0, _detailN - 2), y0 = Mathf.Clamp((int)fy, 0, _detailN - 2);
            float tx = fx - x0, ty = fy - y0;
            float a = Mathf.Lerp(_detail[y0, x0], _detail[y0, x0 + 1], tx);
            float b = Mathf.Lerp(_detail[y0 + 1, x0], _detail[y0 + 1, x0 + 1], tx);
            return Mathf.Lerp(a, b, ty);
        }

        /// <summary>Highest the ground may be at distance rd from the road: flat floor, then rugged walls.</summary>
        public static float CanyonAllowed(float x, float z, float rd)
        {
            if (rd <= RoadHalfWidth) return FloorHeight;
            float e = rd - RoadHalfWidth;
            float steep = 0.65f + 0.8f * Mathf.PerlinNoise(x * 0.003f + 3, z * 0.003f + 8); // 33..55 deg, varies along the valley
            float rise = e < 12f ? (e * e / 24f) * steep : (6f + (e - 12f)) * steep;
            // big buttresses and bays so the wall line is not straight
            rise += Mathf.PerlinNoise(x * 0.012f, z * 0.012f) * 40f * Mathf.Clamp01(e / 60f);
            rise += (Fbm(x * 0.0025f, z * 0.0025f, 4) + 0.5f) * 170f * Mathf.Clamp01(e / 90f); // big Perlin: buttresses (never widens the flat floor)
            rise += Ridge(x * 0.02f, z * 0.02f) * 18f * Mathf.Clamp01(e / 40f); // rock ribs
            float amp = 2.2f * Mathf.SmoothStep(0, 1, Mathf.Clamp01((e - 4f) / 30f));
            return FloorHeight + Mathf.Max(0f, rise + Detail(x, z) * amp);
        }

        // ---------------- Terrain Sample canyon ----------------
        public static string CarveSampleCanyon()
        {
            EnsureDetail(); if (_detail == null) return "no detail";
            var log = new System.Text.StringBuilder();
            foreach (var name in new[] { "Sample_0_1", "Sample_0_2" })
            {
                var t = GameObject.Find(name)?.GetComponent<Terrain>(); if (t == null) { log.AppendLine("missing " + name); continue; }
                var bk = AssetDatabase.LoadAssetAtPath<TerrainData>(BackupFolder + name + "_before_valley.asset");
                if (bk == null) { log.AppendLine("missing backup " + name); continue; }
                var d = t.terrainData; var o = t.transform.position; var sz = d.size; int hr = d.heightmapResolution;
                var orig = bk.GetHeights(0, 0, hr, hr); var cur = d.GetHeights(0, 0, hr, hr); int changed = 0;
                for (int y = 0; y < hr; y++) for (int x = 0; x < hr; x++)
                {
                    float wx = o.x + (float)x / (hr - 1) * sz.x, wz = o.z + (float)y / (hr - 1) * sz.z;
                    if (wx > 5650 || wz < -4750 || wz > -3550) continue;
                    float rd = RoadDist(new Vector2(wx, wz)); if (rd > 650) continue;
                    float old = orig[y, x] * sz.y; float al = CanyonAllowed(wx, wz, rd);
                    float nh = rd <= RoadHalfWidth ? FloorHeight : Mathf.Min(old, al);
                    float nv = nh / sz.y; if (Mathf.Abs(nv - cur[y, x]) > 1e-6f) { cur[y, x] = nv; changed++; }
                }
                d.SetHeights(0, 0, cur); EditorUtility.SetDirty(d); log.AppendLine(name + " changed " + changed);
            }
            return log.ToString();
        }

        // ---------------- Oval valley tiles ----------------
        static float ValleyHeight(TerrainData rac, float x, float z, Terrain[] samples, Terrain[] mains)
        {
            float u = Mathf.Repeat(x / 1000f, 1f), v = Mathf.Repeat(z / 1000f, 1f);
            float rh = rac.GetInterpolatedHeight(u, v); float relief = (rh - 22f) * 0.45f;
            float rd = RoadDist(new Vector2(x, z)); float r = OvalR(x, z);
            float H = FloorHeight + relief * Mathf.SmoothStep(0, 1, Mathf.InverseLerp(60, 260, rd));
            H += 35f * Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0.8f, 1.0f, r));
            float k = 0;
            if (r > 1f)
            {
                float dout = (r - 1f) * 900f; k = Mathf.SmoothStep(0, 1, Mathf.Clamp01(dout / 450f));
                H += 470f * k + (rh - 22f) * 2.6f * k + Fbm(x * 0.0018f, z * 0.0018f, 5) * 420f * k + Ridge(x * 0.006f, z * 0.006f) * 90f * k
                     + (Mathf.PerlinNoise(x * 0.02f + 7, z * 0.02f) - 0.5f) * 25f * k;
            }
            // erosion gullies on the rim (and a touch on the floor hills)
            H += Detail(x, z, 371f, 529f) * (0.25f + 2.4f * Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0.97f, 1.2f, r)));
            float al = CanyonAllowed(x, z, rd);
            if (rd <= RoadHalfWidth) H = FloorHeight; else if (H > al) H = al;
            if (x > 4448f - 160f) { float sh = SampleAt(samples, 4448f, z); if (!float.IsNaN(sh)) H = Mathf.Lerp(H, sh, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(4448f - 160f, 4448f, x))); }
            if (z > -2048f - 200f && x >= 3072f) { float mh = SampleAt(mains, x, -2048f); if (!float.IsNaN(mh)) H = Mathf.Lerp(H, mh, Mathf.SmoothStep(0, 1, Mathf.InverseLerp(-2048f - 200f, -2048f, z))); }
            return H;
        }

        static float SampleAt(Terrain[] arr, float x, float z)
        {
            foreach (var t in arr)
            {
                var o = t.transform.position; var s = t.terrainData.size;
                if (x >= o.x - 0.01f && x <= o.x + s.x + 0.01f && z >= o.z - 0.01f && z <= o.z + s.z + 0.01f)
                    return t.SampleHeight(new Vector3(x, 0, z)) + o.y;
            }
            return float.NaN;
        }

        public static string BuildValleyHeights()
        {
            EnsureDetail(); if (_detail == null) return "no detail";
            var log = new System.Text.StringBuilder();
            var rac = AssetDatabase.LoadAssetAtPath<TerrainData>("Assets/Bad_Raccoon/3D Realistic Terrain Free/Terrains/Terrain_A.asset");
            var scene = SceneManager.GetSceneByPath(ScenePath);
            var sample = GameObject.Find("Sample_0_2").GetComponent<Terrain>();
            var samples = Terrain.activeTerrains.Where(t => t.name.StartsWith("Sample")).ToArray();
            var mains = Terrain.activeTerrains.Where(t => t.name == "Terrain_3_-2" || t.name == "Terrain_4_-2").ToArray();
            var root = GameObject.Find("BotDValley");
            var layers = GameObject.Find("BotD_1_0")?.GetComponent<Terrain>()?.terrainData.terrainLayers;
            for (int ix = 0; ix < 3; ix++) for (int iz = -1; iz < 2; iz++)
            {
                string name = "BotD_" + ix + "_" + iz; float ox = 1448 + ix * 1000, oz = -4048 + iz * 1000;
                string path = DataFolder + name + ".asset";
                var td = AssetDatabase.LoadAssetAtPath<TerrainData>(path);
                if (td == null)
                {
                    td = new TerrainData { heightmapResolution = 1025, size = new Vector3(1000, 1100, 1000), alphamapResolution = 1024, baseMapResolution = 1024 };
                    td.SetDetailResolution(1024, 32); AssetDatabase.CreateAsset(td, path);
                    if (layers != null) td.terrainLayers = layers;
                }
                int R = td.heightmapResolution; var h = new float[R, R];
                for (int j = 0; j < R; j++) for (int i = 0; i < R; i++)
                    h[j, i] = Mathf.Clamp01(ValleyHeight(rac, ox + i * 1000f / (R - 1), oz + j * 1000f / (R - 1), samples, mains) / 1100f);
                td.SetHeights(0, 0, h); EditorUtility.SetDirty(td);
                var go = GameObject.Find(name);
                if (go == null)
                {
                    go = Terrain.CreateTerrainGameObject(td); go.name = name; SceneManager.MoveGameObjectToScene(go, scene);
                    go.transform.SetParent(root.transform, true); Undo.RegisterCreatedObjectUndo(go, "BotD tile");
                }
                go.transform.position = new Vector3(ox, 0, oz);
                var t2 = go.GetComponent<Terrain>();
                t2.materialTemplate = sample.materialTemplate; t2.drawInstanced = true; t2.heightmapPixelError = 5; t2.basemapDistance = 400;
                t2.treeDistance = 900; t2.treeBillboardDistance = 150; t2.detailObjectDistance = 80; t2.groupingID = sample.groupingID;
                t2.allowAutoConnect = true; t2.shadowCastingMode = sample.shadowCastingMode; t2.reflectionProbeUsage = sample.reflectionProbeUsage;
                GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(sample.gameObject));
                log.AppendLine(name + " heights");
            }
            Terrain.SetConnectivityDirty();
            return log.ToString();
        }
    }
}
#endif
