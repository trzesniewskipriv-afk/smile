#if UNITY_EDITOR
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SmileMap.EditorTools
{
    /// <summary>
    /// Builds the steep "East Valley" east of the Terrain Sample (drawing, Dec 15 2026):
    /// a cliff that starts exactly at the Sample_3_x east edge (x 8448), spurs ("stripes") running
    /// down into a valley floor, and a big mountain range behind it that fills the void.
    /// Tiles live in the SmileMap_TerrainSample scene under the root "EastValley".
    /// Menu: Tools > Smile Map > East Valley.
    /// </summary>
    public static class SmileEastValleyBuilder
    {
        public const string RootName = "EastValley";
        public const string DataFolder = "Assets/SmileMap/EastValley/Data";
        const float EdgeX = 8448f;
        const float Z0 = -7048f;
        const int Cols = 2, Rows = 6;
        const float TileSize = 1000f, TileHeight = 1100f;
        const int Res = 2049, AlphaRes = 1024;
        const float SampleZMin = -6048f, SampleZMax = -2048f;

        // ---------------- tiny thread-safe gradient noise (Mathf.PerlinNoise is main-thread bound) ----------------
        static readonly int[] Perm = BuildPerm(1337);
        static int[] BuildPerm(int seed)
        {
            var p = new int[512]; var r = new System.Random(seed); var a = new int[256];
            for (int i = 0; i < 256; i++) a[i] = i;
            for (int i = 255; i > 0; i--) { int j = r.Next(i + 1); (a[i], a[j]) = (a[j], a[i]); }
            for (int i = 0; i < 512; i++) p[i] = a[i & 255];
            return p;
        }
        static float Fade(float t) => t * t * t * (t * (t * 6 - 15) + 10);
        static float Grad(int h, float x, float y)
        {
            switch (h & 7)
            {
                case 0: return x + y; case 1: return -x + y; case 2: return x - y; case 3: return -x - y;
                case 4: return x; case 5: return -x; case 6: return y; default: return -y;
            }
        }
        /// <summary>Perlin noise, roughly -1..1.</summary>
        public static float Noise(float x, float y)
        {
            int xi = Mathf.FloorToInt(x), yi = Mathf.FloorToInt(y);
            float xf = x - xi, yf = y - yi; xi &= 255; yi &= 255;
            float u = Fade(xf), v = Fade(yf);
            int aa = Perm[Perm[xi] + yi], ab = Perm[Perm[xi] + yi + 1], ba = Perm[Perm[xi + 1] + yi], bb = Perm[Perm[xi + 1] + yi + 1];
            float x1 = Mathf.Lerp(Grad(aa, xf, yf), Grad(ba, xf - 1, yf), u);
            float x2 = Mathf.Lerp(Grad(ab, xf, yf - 1), Grad(bb, xf - 1, yf - 1), u);
            return Mathf.Lerp(x1, x2, v) * 0.7f;
        }
        public static float Fbm(float x, float y, int oct)
        {
            float s = 0, a = 1, n = 0;
            for (int i = 0; i < oct; i++) { s += Noise(x, y) * a; n += a; a *= 0.5f; x = x * 2.03f + 17.1f; y = y * 2.03f + 9.7f; }
            return s / n;
        }
        /// <summary>Ridged multifractal, 0..1 (sharp crests, like eroded mountain ribs).</summary>
        public static float Ridged(float x, float y, int oct)
        {
            float s = 0, a = 1, n = 0, prev = 1;
            for (int i = 0; i < oct; i++)
            {
                float r = 1f - Mathf.Abs(Noise(x, y) * 1.4f); r = Mathf.Clamp01(r); r *= r;
                s += r * a * prev; n += a; prev = r; a *= 0.5f; x = x * 2.1f + 31.3f; y = y * 2.1f + 5.9f;
            }
            return s / n;
        }
        static float Hash(int i) { unchecked { uint h = (uint)i * 747796405u + 2891336453u; h = ((h >> (int)((h >> 28) + 4)) ^ h) * 277803737u; h = (h >> 22) ^ h; return (h & 0xFFFFFF) / 16777215f; } }
        static float SStep(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3 - 2 * t); }

        // ---------------- height model ----------------
        /// <summary>World height at (x,z). edgeH = height of the Terrain Sample at x 8448 for this z.</summary>
        public static float Height(float x, float z, float edgeH, out float mountRise, out float wallT)
        {
            float d = x - EdgeX;
            float floorH = 150f + 20f * Fbm(x / 600f, z / 600f, 3);
            float peak = 780f + 220f * Fbm(x / 900f + 5f, z / 900f + 5f, 4) + 170f * Ridged(x / 700f, z / 700f, 4);
            float dM = d + 140f * Fbm(x / 500f + 11f, z / 500f, 3);
            mountRise = SStep(620f, 1500f, dM);
            float hm = floorH + (peak - floorH) * mountRise;

            // spurs = the stripes: ribs running from the cliff down-valley to the north-east, curving north
            float dq = Mathf.Min(d, 650f);
            float w = z - (0.75f * dq + 0.0009f * dq * dq) + 45f * Fbm(x / 350f + 3f, z / 350f + 7f, 2);
            float phase = w / 150f; int cell = Mathf.FloorToInt(phase); float fr = phase - cell;
            float tri = 1f - Mathf.Abs(2f * fr - 1f);
            float str = 0.6f + 0.6f * Hash(cell * 7919 + 13);
            float ridge = SStep(0.15f, 1f, tri);
            ridge = Mathf.Pow(ridge, 1.4f);
            float fadeIn = SStep(0f, 70f, d);
            // gully: short, steep drop. crest: a rib that slopes down much further into the valley.
            float tG = Mathf.Clamp01(d / 360f);
            float gully = Mathf.Lerp(edgeH, floorH, 1f - (1f - tG) * (1f - tG));
            float crestLen = 480f + 320f * str;
            float tC = Mathf.Clamp01(d / crestLen);
            float crest = Mathf.Lerp(edgeH, floorH, SStep(0f, 1f, tC) * 0.85f + 0.15f * tC);
            crest += 18f * Mathf.Sin(tC * Mathf.PI) * Fbm(x / 90f, z / 90f + 2f, 2); // knobbly rib top
            float k = ridge * fadeIn;
            float hw = Mathf.Lerp(gully, Mathf.Max(gully, crest), k);
            wallT = Mathf.Clamp01(Mathf.Lerp(tG, tC, k));
            float valley = Mathf.Max(hw, hm);

            // valley closes at both ends: mountains rise straight from the edge there
            float vf = SStep(-6350f, -5850f, z) * (1f - SStep(-2250f, -1750f, z));
            float closed = edgeH + (peak - edgeH) * SStep(0f, 900f, d + 120f * Fbm(x / 400f, z / 400f + 3f, 2));
            float h = Mathf.Lerp(closed, valley, vf);
            float mr = Mathf.Lerp(SStep(0f, 900f, d), mountRise, vf);
            mountRise = mr;

            // erosion detail, zero right at the seam so the edge matches the Sample exactly
            float wallness = wallT * (1f - wallT) * 4f * vf;
            float amp = SStep(0f, 60f, d) * (3f + 22f * wallness + 60f * mr);
            h += amp * (Fbm(x / 150f + 40f, z / 150f, 5) + 0.6f * (Ridged(x / 260f, z / 260f + 8f, 4) - 0.35f));
            return Mathf.Max(h, 5f);
        }

        // ---------------- menu ----------------
        [MenuItem("Tools/Smile Map/East Valley/Build Terrain (heights, paint, trees)")]
        public static void BuildMenu() { Debug.Log(Build()); }

        [MenuItem("Tools/Smile Map/East Valley/Remove Terrain")]
        public static void RemoveMenu()
        {
            var root = FindRoot();
            if (root) Undo.DestroyObjectImmediate(root);
            Debug.Log("[EastValley] root removed (data assets in " + DataFolder + " kept).");
        }

        static GameObject FindRoot()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (!s.isLoaded) continue;
                foreach (var g in s.GetRootGameObjects()) if (g.name == RootName) return g;
            }
            return null;
        }

        static Terrain FindSample(string name)
        {
            foreach (var t in Terrain.activeTerrains) if (t.name == name) return t;
            return null;
        }

        static void EnsureFolder(string path)
        {
            var parts = path.Split('/'); string cur = parts[0];
            for (int i = 1; i < parts.Length; i++) { string nxt = cur + "/" + parts[i]; if (!AssetDatabase.IsValidFolder(nxt)) AssetDatabase.CreateFolder(cur, parts[i]); cur = nxt; }
        }

        public static string Build()
        {
            var sampleScene = SceneManager.GetSceneByPath("Assets/SmileMap/SmileMap_TerrainSample.unity");
            if (!sampleScene.isLoaded) return "[EastValley] open SmileMap_TerrainSample first.";
            var refT = FindSample("Sample_3_1");
            if (!refT) return "[EastValley] Sample_3_1 not found.";
            EnsureFolder(DataFolder);

            // edge heights along x = 8448 at the 2049 grid (same z spacing as the Sample tiles)
            float step = TileSize / (Res - 1);
            int nz = Rows * (Res - 1) + 1;
            var edge = new float[nz];
            var edgeAlpha = new float[nz, 5];
            var sampleTiles = new Terrain[4];
            for (int k = 0; k < 4; k++) sampleTiles[k] = FindSample("Sample_3_" + k);
            for (int i = 0; i < nz; i++)
            {
                float z = Z0 + i * step;
                float zc = Mathf.Clamp(z, SampleZMin, SampleZMax);
                int k = Mathf.Clamp(Mathf.FloorToInt((zc - SampleZMin) / TileSize), 0, 3);
                var t = sampleTiles[k]; var td = t.terrainData;
                float lz = (zc - t.transform.position.z) / TileSize;
                int zi = Mathf.Clamp(Mathf.RoundToInt(lz * (td.heightmapResolution - 1)), 0, td.heightmapResolution - 1);
                edge[i] = td.GetHeight(td.heightmapResolution - 1, zi);
            }
            // sample paint along the edge (2 m inside) for the colour blend
            var sampleAlpha = new float[4][,,];
            for (int k = 0; k < 4; k++)
            {
                var td = sampleTiles[k].terrainData; int ar = td.alphamapResolution;
                sampleAlpha[k] = td.GetAlphamaps(ar - 3, 0, 1, ar);
            }
            for (int i = 0; i < nz; i++)
            {
                float z = Mathf.Clamp(Z0 + i * step, SampleZMin, SampleZMax - 0.01f);
                int k = Mathf.Clamp(Mathf.FloorToInt((z - SampleZMin) / TileSize), 0, 3);
                var a = sampleAlpha[k]; int ar = a.GetLength(0);
                int zi = Mathf.Clamp(Mathf.RoundToInt((z - sampleTiles[k].transform.position.z) / TileSize * (ar - 1)), 0, ar - 1);
                int nl = Mathf.Min(5, a.GetLength(2));
                for (int l = 0; l < nl; l++) edgeAlpha[i, l] = a[zi, 0, l];
            }

            var old = FindRoot();
            if (old) Undo.DestroyObjectImmediate(old);
            var root = new GameObject(RootName);
            SceneManager.MoveGameObjectToScene(root, sampleScene);
            Undo.RegisterCreatedObjectUndo(root, "East Valley");

            var refTd = refT.terrainData;
            var protos = refTd.treePrototypes;
            var rng = new System.Random(4242);
            int totalTrees = 0;
            var tiles = new Terrain[Cols, Rows];

            for (int c = 0; c < Cols; c++)
                for (int r = 0; r < Rows; r++)
                {
                    float x0 = EdgeX + c * TileSize, z0 = Z0 + r * TileSize;
                    string name = "EastValley_" + c + "_" + r;
                    string path = DataFolder + "/" + name + ".asset";
                    var td = AssetDatabase.LoadAssetAtPath<TerrainData>(path);
                    if (!td) { td = new TerrainData(); AssetDatabase.CreateAsset(td, path); }
                    td.heightmapResolution = Res;
                    td.alphamapResolution = AlphaRes;
                    td.baseMapResolution = 1024;
                    td.SetDetailResolution(512, 32);
                    td.size = new Vector3(TileSize, TileHeight, TileSize);
                    td.terrainLayers = refTd.terrainLayers;
                    td.treePrototypes = protos;
                    td.detailPrototypes = new DetailPrototype[0];

                    // heights
                    var hs = new float[Res, Res];
                    int rowOff = r * (Res - 1);
                    Parallel.For(0, Res, zi =>
                    {
                        float z = z0 + zi * step;
                        float eh = edge[rowOff + zi];
                        for (int xi = 0; xi < Res; xi++)
                        {
                            float x = x0 + xi * step;
                            float h = (c == 0 && xi == 0) ? eh : Height(x, z, eh, out _, out _);
                            hs[zi, xi] = h / TileHeight;
                        }
                    });
                    td.SetHeights(0, 0, hs);

                    var go = Terrain.CreateTerrainGameObject(td);
                    go.name = name;
                    go.transform.SetParent(root.transform, false);
                    go.transform.position = new Vector3(x0, 0, z0);
                    var t = go.GetComponent<Terrain>();
                    t.materialTemplate = refT.materialTemplate;
                    t.heightmapPixelError = refT.heightmapPixelError;
                    t.basemapDistance = refT.basemapDistance;
                    t.treeDistance = refT.treeDistance;
                    t.treeBillboardDistance = refT.treeBillboardDistance;
                    t.detailObjectDistance = refT.detailObjectDistance;
                    t.drawInstanced = refT.drawInstanced;
                    t.groupingID = refT.groupingID;
                    t.allowAutoConnect = true;
                    t.shadowCastingMode = refT.shadowCastingMode;
                    tiles[c, r] = t;

                    Paint(t, x0, z0, edge, edgeAlpha, step, c == 0);
                    totalTrees += PlantTrees(t, x0, z0, protos.Length, rng);
                    EditorUtility.SetDirty(td);
                }
            for (int c = 0; c < Cols; c++)
                for (int r = 0; r < Rows; r++)
                {
                    Terrain left = c > 0 ? tiles[c - 1, r] : (r >= 1 && r <= 4 ? FindSample("Sample_3_" + (r - 1)) : null);
                    Terrain right = c < Cols - 1 ? tiles[c + 1, r] : null;
                    Terrain bottom = r > 0 ? tiles[c, r - 1] : null;
                    Terrain top = r < Rows - 1 ? tiles[c, r + 1] : null;
                    tiles[c, r].SetNeighbors(left, top, right, bottom);
                }
            Terrain.SetConnectivityDirty();
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(sampleScene);
            return "[EastValley] built " + (Cols * Rows) + " tiles, " + totalTrees + " trees.";
        }

        static void Paint(Terrain t, float x0, float z0, float[] edge, float[,] edgeAlpha, float hstep, bool seamCol)
        {
            var td = t.terrainData; int ar = td.alphamapResolution;
            var a = new float[ar, ar, 5];
            var w = new float[5];
            for (int zi = 0; zi < ar; zi++)
                for (int xi = 0; xi < ar; xi++)
                {
                    float u = (xi + 0.5f) / ar, v = (zi + 0.5f) / ar;
                    float x = x0 + u * TileSize, z = z0 + v * TileSize;
                    float s = td.GetSteepness(u, v);
                    float y = td.GetInterpolatedHeight(u, v);
                    float n = Fbm(x / 60f, z / 60f, 3), n2 = Fbm(x / 25f + 9f, z / 25f, 2);
                    float cliff = SStep(30f + 4f * n, 42f, s);
                    float pebble = Mathf.Clamp01(SStep(20f, 32f, s) * 0.7f + SStep(650f, 880f, y + 60f * n) * 0.7f) * (1f - cliff);
                    float rest = Mathf.Max(0f, 1f - cliff - pebble);
                    float soil = Mathf.Clamp01(0.25f + 0.5f * n2 + SStep(12f, 24f, s) * 0.3f);
                    float gA = Mathf.Clamp01(0.5f + n);
                    w[4] = cliff; w[3] = pebble; w[2] = rest * soil; w[0] = rest * (1 - soil) * gA; w[1] = rest * (1 - soil) * (1 - gA);
                    float d = x - EdgeX;
                    if (seamCol && d < 35f)
                    {
                        int ei = Mathf.Clamp(Mathf.RoundToInt((z - Z0) / hstep), 0, edge.Length - 1);
                        float k = 1f - SStep(0f, 35f, d);
                        for (int l = 0; l < 5; l++) w[l] = Mathf.Lerp(w[l], edgeAlpha[ei, l], k);
                    }
                    float sum = w[0] + w[1] + w[2] + w[3] + w[4]; if (sum < 1e-4f) { w[2] = 1; sum = 1; }
                    for (int l = 0; l < 5; l++) a[zi, xi, l] = w[l] / sum;
                }
            td.SetAlphamaps(0, 0, a);
        }

        static int PlantTrees(Terrain t, float x0, float z0, int protoCount, System.Random rng)
        {
            var td = t.terrainData; var list = new List<TreeInstance>();
            const float cellSize = 12f;
            int n = Mathf.RoundToInt(TileSize / cellSize);
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    float u = (i + (float)rng.NextDouble()) / n, v = (j + (float)rng.NextDouble()) / n;
                    float x = x0 + u * TileSize, z = z0 + v * TileSize;
                    if (x - EdgeX < 25f) continue; // keep the seam and the cliff lip clear
                    float s = td.GetSteepness(u, v); if (s > 32f) continue;
                    float y = td.GetInterpolatedHeight(u, v);
                    float clump = 0.5f + 0.5f * Fbm(x / 180f, z / 180f + 21f, 2) * 1.6f;
                    float p = (y < 220f ? 0.5f : 0.32f * (1f - SStep(600f, 780f, y))) * Mathf.Clamp01(clump);
                    if (rng.NextDouble() > p) continue;
                    float sc = 0.8f + 0.5f * (float)rng.NextDouble();
                    list.Add(new TreeInstance
                    {
                        prototypeIndex = rng.Next(protoCount),
                        position = new Vector3(u, y / TileHeight, v),
                        widthScale = sc, heightScale = sc * (0.9f + 0.2f * (float)rng.NextDouble()),
                        rotation = (float)(rng.NextDouble() * Mathf.PI * 2),
                        color = Color.white, lightmapColor = Color.white
                    });
                }
            td.SetTreeInstances(list.ToArray(), true);
            return list.Count;
        }
    }
}
#endif
