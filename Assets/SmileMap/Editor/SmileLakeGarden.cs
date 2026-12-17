using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace SmileMap.EditorTools
{
    /// <summary>
    /// Lake bed garden: short Thuja shrubs (half of them sunk ~30 cm) + tall grass on the
    /// main lake bed, as instanced terrain details. Nothing ever reaches the water surface.
    /// Everything it adds are terrain detail prototypes whose prefab lives in
    /// Assets/SmileMap/LakeGarden, so Remove takes out exactly that and nothing else.
    /// </summary>
    public static class SmileLakeGarden
    {
        const string Root = "Assets/SmileMap/LakeGarden";
        const string LogPath = Root + "/lake_garden_log.txt";
        static readonly string[] ThujaKinds = { "thuja 8", "thuja 6", "thuja 1", "thuja 9", "thuja 10" }; // the 5 shortest (0.9-1.4 m)
        static readonly string[] GrassSources =
        {
            "Assets/SmileMap/TimeGhostGrass/TG_Grass_Meadowgrass_01_v1.prefab",
            "Assets/SmileMap/TimeGhostGrass/TG_Grass_Meadowgrass_01_v2.prefab",
            "Assets/SmileMap/TimeGhostGrass/TG_Grass_Meadowgrass_01_v3.prefab",
            "Assets/SmileMap/TimeGhostGrass/TG_Grass_Meadowgrass_01_v5.prefab",
        };
        const float SinkDepth = 0.30f;
        const float ThujaMinH = 0.85f, ThujaMaxH = 1.15f;
        const float GrassMinH = 1.10f, GrassMaxH = 1.45f;
        const float SurfaceMargin = 0.35f; // plant tops stay at least this far under the surface

        [MenuItem("Tools/Smile Map/Lake Garden/Apply (Thuja + tall grass)")]
        public static void Apply() => Debug.Log(Run());

        [MenuItem("Tools/Smile Map/Lake Garden/Remove All")]
        public static void RemoveMenu() => Debug.Log(Remove());

        public static string Run(int thujaPerCellMin = 1, int thujaPerCellMax = 3, int grassPerCellMin = 2, int grassPerCellMax = 5, int seed = 1215)
        {
            Remove();
            var lake = GameObject.Find("SmileMap/Water/Lake");
            if (lake == null) return "Lake not found";
            float surfaceY = lake.transform.position.y;
            var lakeMesh = lake.GetComponent<MeshFilter>().sharedMesh;
            var lakeTris = BuildTris(lakeMesh, lake.transform);
            var lb = lake.GetComponent<MeshRenderer>().bounds;

            var protos = BuildPrototypeAssets(); // (prefab, kind, maxHeightMeters, sunk)
            var log = new StringBuilder();
            log.AppendLine("SmileLakeGarden " + System.DateTime.Now + " surfaceY=" + surfaceY);
            var rng = new System.Random(seed);
            int totalThuja = 0, totalGrass = 0, cellsUsed = 0, skippedShallow = 0, skippedOther = 0;

            foreach (var t in Terrain.activeTerrains)
            {
                var td = t.terrainData; var tp = t.transform.position; var ts = td.size;
                if (tp.x > lb.max.x || tp.x + ts.x < lb.min.x || tp.z > lb.max.z || tp.z + ts.z < lb.min.z) continue;
                if (t.gameObject.scene.name != "SmileMap") continue;

                // template = an existing instanced mesh prototype (keeps project settings)
                var existing = td.detailPrototypes.ToList();
                var template = existing.First(p => p.usePrototypeMesh && p.useInstancing);
                int firstNew = existing.Count;
                foreach (var pr in protos)
                {
                    var d = new DetailPrototype(template)
                    {
                        prototype = pr.prefab, usePrototypeMesh = true, useInstancing = true,
                        renderMode = DetailRenderMode.VertexLit,
                        minHeight = pr.grass ? GrassMinH : ThujaMinH, maxHeight = pr.grass ? GrassMaxH : ThujaMaxH,
                        minWidth = pr.grass ? GrassMinH : ThujaMinH, maxWidth = pr.grass ? GrassMaxH : ThujaMaxH,
                        noiseSpread = 0.3f, density = 1f,
                    };
                    existing.Add(d);
                }
                td.detailPrototypes = existing.ToArray();

                int res = td.detailResolution; float cell = ts.x / res;
                var layers = new int[protos.Count][,];
                for (int i = 0; i < protos.Count; i++) layers[i] = new int[res, res];
                int thujaIdx0 = 0; var thujaIdx = Enumerable.Range(0, protos.Count).Where(i => !protos[i].grass).ToArray();
                var grassIdx = Enumerable.Range(0, protos.Count).Where(i => protos[i].grass).ToArray();
                float thujaTall = protos.Where(p => !p.grass).Max(p => p.height) * ThujaMaxH;
                float grassTall = protos.Where(p => p.grass).Max(p => p.height) * GrassMaxH;
                bool any = false;

                int y0 = Mathf.Clamp(Mathf.FloorToInt((lb.min.z - tp.z) / cell), 0, res - 1), y1 = Mathf.Clamp(Mathf.CeilToInt((lb.max.z - tp.z) / cell), 0, res - 1);
                int x0 = Mathf.Clamp(Mathf.FloorToInt((lb.min.x - tp.x) / cell), 0, res - 1), x1 = Mathf.Clamp(Mathf.CeilToInt((lb.max.x - tp.x) / cell), 0, res - 1);
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float wx = tp.x + (x + 0.5f) * cell, wz = tp.z + (y + 0.5f) * cell;
                    if (!InsideLake(lakeTris, wx, wz)) continue;
                    // highest bed point in the cell (terrain corners + centre)
                    float top = float.MinValue;
                    for (int cx = 0; cx <= 2; cx++) for (int cz = 0; cz <= 2; cz++)
                        top = Mathf.Max(top, t.SampleHeight(new Vector3(tp.x + (x + cx * 0.5f) * cell, 0, tp.z + (y + cz * 0.5f) * cell)) + tp.y);
                    float depth = surfaceY - top;
                    if (depth < grassTall + SurfaceMargin) { skippedShallow++; continue; }
                    // must be open terrain bed: not a terrain hole, not under a cave mesh / rock
                    int hx = Mathf.Clamp(Mathf.FloorToInt((wx - tp.x) / ts.x * td.holesResolution), 0, td.holesResolution - 1);
                    int hz = Mathf.Clamp(Mathf.FloorToInt((wz - tp.z) / ts.z * td.holesResolution), 0, td.holesResolution - 1);
                    if (!td.GetHoles(hx, hz, 1, 1)[0, 0]) { skippedOther++; continue; }
                    if (Physics.Raycast(new Vector3(wx, surfaceY - 0.05f, wz), Vector3.down, out var hit, depth + 2f) && !(hit.collider is TerrainCollider)) { skippedOther++; continue; }

                    float n = Mathf.PerlinNoise(wx * 0.045f + 17f, wz * 0.045f + 3f);
                    int nT = depth >= thujaTall + SurfaceMargin ? Mathf.RoundToInt(Mathf.Lerp(thujaPerCellMin, thujaPerCellMax, n)) : 0;
                    int nG = Mathf.RoundToInt(Mathf.Lerp(grassPerCellMax, grassPerCellMin, n * 0.8f));
                    for (int k = 0; k < nT; k++) { layers[thujaIdx[rng.Next(thujaIdx.Length)]][y, x]++; totalThuja++; }
                    for (int k = 0; k < nG; k++) { layers[grassIdx[rng.Next(grassIdx.Length)]][y, x]++; totalGrass++; }
                    cellsUsed++; any = true;
                }
                for (int i = 0; i < protos.Count; i++) td.SetDetailLayer(0, 0, firstNew + i, layers[i]);
                EditorUtility.SetDirty(td);
                log.AppendLine($"{t.name}: prototypes {firstNew}..{firstNew + protos.Count - 1} added, painted={any}");
                _ = thujaIdx0;
            }
            AssetDatabase.SaveAssets();
            log.AppendLine($"cells={cellsUsed} thuja={totalThuja} (half sunk {SinkDepth} m) grass={totalGrass} skippedShallow={skippedShallow} skippedCaveOrRock={skippedOther}");
            File.WriteAllText(LogPath, log.ToString());
            return log.ToString();
        }

        // Lake water look. Old = before Dec 15 2026 (same as the river's settings, but the lake is
        // ~40 m deep so it rendered almost black). New = clearer, lighter blue-grey like the river.
        [MenuItem("Tools/Smile Map/Lake Garden/Lake Water: River Look")]
        public static void LakeWaterRiverLook() => SetLakeWater(160f, new Color(0.22f, 0.52f, 0.56f), 0.25f, 60f / 160f);

        [MenuItem("Tools/Smile Map/Lake Garden/Lake Water: Old Look")]
        public static void LakeWaterOldLook() => SetLakeWater(10f, new Color(0.03f, 0.2f, 0.2f), 0.1f, 6f);

        static void SetLakeWater(float absorption, Color scattering, float ambient, float underwaterMul)
        {
            var go = GameObject.Find("SmileMap/Water/Lake");
            var w = go != null ? go.GetComponent<WaterSurface>() : null;
            if (w == null) { Debug.LogWarning("Lake WaterSurface not found"); return; }
            Undo.RecordObject(w, "Lake water look");
            w.absorptionDistance = absorption; w.scatteringColor = scattering; w.ambientScattering = ambient;
            w.absorptionDistanceMultiplier = underwaterMul;
            EditorUtility.SetDirty(w);
        }

        public static string Remove()
        {
            var sb = new StringBuilder();
            foreach (var t in Terrain.activeTerrains)
            {
                var td = t.terrainData; var protos = td.detailPrototypes;
                var keep = new List<int>();
                for (int i = 0; i < protos.Length; i++)
                {
                    bool ours = protos[i].usePrototypeMesh && (protos[i].prototype == null || AssetDatabase.GetAssetPath(protos[i].prototype).StartsWith(Root));
                    if (!ours) keep.Add(i);
                }
                if (keep.Count == protos.Length) continue;
                // keep the detail layers of the remaining prototypes
                var layers = keep.Select(i => td.GetDetailLayer(0, 0, td.detailWidth, td.detailHeight, i)).ToList();
                td.detailPrototypes = keep.Select(i => protos[i]).ToArray();
                for (int j = 0; j < keep.Count; j++) td.SetDetailLayer(0, 0, j, layers[j]);
                EditorUtility.SetDirty(td);
                sb.AppendLine($"{t.name}: removed {protos.Length - keep.Count} lake garden prototypes");
            }
            return sb.Length == 0 ? "Lake garden: nothing to remove" : sb.ToString();
        }

        struct Proto { public GameObject prefab; public bool grass; public float height; }

        static List<Proto> BuildPrototypeAssets()
        {
            if (!AssetDatabase.IsValidFolder(Root)) AssetDatabase.CreateFolder("Assets/SmileMap", "LakeGarden");
            var mat = BuildThujaMaterial();
            var list = new List<Proto>();
            foreach (var kind in ThujaKinds)
            {
                var src = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Thuja Plants Nature Asset/Prefabs/{kind}.prefab");
                var srcMesh = src.GetComponent<MeshFilter>().sharedMesh;
                string safe = kind.Replace(" ", "");
                foreach (bool sunk in new[] { false, true })
                {
                    string name = "Lake_" + safe + (sunk ? "_sunk" : "");
                    var mesh = Object.Instantiate(srcMesh);
                    mesh.name = name;
                    if (sunk)
                    {
                        var v = mesh.vertices;
                        for (int i = 0; i < v.Length; i++) v[i].y -= SinkDepth;
                        mesh.vertices = v; mesh.RecalculateBounds();
                    }
                    string meshPath = $"{Root}/{name}.asset";
                    // fresh assets every run (overwriting a prefab that points at a re-created mesh left it null)
                    AssetDatabase.DeleteAsset($"{Root}/{name}.prefab");
                    AssetDatabase.DeleteAsset(meshPath);
                    AssetDatabase.CreateAsset(mesh, meshPath);
                    AssetDatabase.SaveAssets();
                    mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
                    var go = new GameObject(name);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = mat;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    var prefab = PrefabUtility.SaveAsPrefabAsset(go, $"{Root}/{name}.prefab");
                    Object.DestroyImmediate(go);
                    list.Add(new Proto { prefab = prefab, grass = false, height = srcMesh.bounds.max.y });
                }
            }
            foreach (var path in GrassSources)
            {
                var src = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (src == null) continue;
                var go = (GameObject)PrefabUtility.InstantiatePrefab(src);
                PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                go.name = "LakeGrass_" + src.name;
                var submerged = AssetDatabase.LoadAssetAtPath<Material>(Root + "/LakeMeadowgrass.mat");
                if (submerged) go.GetComponent<MeshRenderer>().sharedMaterial = submerged;
                var prefab = PrefabUtility.SaveAsPrefabAsset(go, $"{Root}/{go.name}.prefab");
                Object.DestroyImmediate(go);
                var mf = prefab.GetComponent<MeshFilter>();
                list.Add(new Proto { prefab = prefab, grass = true, height = mf != null ? mf.sharedMesh.bounds.max.y : 1f });
            }
            return list;
        }

        static Material BuildThujaMaterial()
        {
            string path = Root + "/SmileThuja.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            var tmpl = AssetDatabase.LoadAssetAtPath<Material>("Assets/SmileMap/TimeGhostGrass/TG_Meadowgrass_Green.mat");
            mat = new Material(tmpl) { name = "SmileThuja" };
            mat.SetTexture("_BaseColorMap", AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Thuja Plants Nature Asset/Materials/thuja_albedo.png"));
            mat.SetTexture("_NormalMap", AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Thuja Plants Nature Asset/Materials/thuja_normal.png"));
            mat.SetColor("_BaseColor", new Color(0.39f, 0.38f, 0.79f, 1f));
            mat.SetFloat("_AlphaCutoff", 0.25f);
            mat.enableInstancing = true;
            AssetDatabase.CreateAsset(mat, path);
            HDMaterial.ValidateMaterial(mat);
            return mat;
        }

        static List<Vector2[]> BuildTris(Mesh m, Transform tr)
        {
            var v = m.vertices; var t = m.triangles; var l = new List<Vector2[]>();
            for (int i = 0; i < t.Length; i += 3)
            {
                var a = tr.TransformPoint(v[t[i]]); var b = tr.TransformPoint(v[t[i + 1]]); var c = tr.TransformPoint(v[t[i + 2]]);
                l.Add(new[] { new Vector2(a.x, a.z), new Vector2(b.x, b.z), new Vector2(c.x, c.z) });
            }
            return l;
        }

        static bool InsideLake(List<Vector2[]> tris, float x, float z)
        {
            var p = new Vector2(x, z);
            foreach (var t in tris)
            {
                float d1 = Sign(p, t[0], t[1]), d2 = Sign(p, t[1], t[2]), d3 = Sign(p, t[2], t[0]);
                bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
                if (!(neg && pos)) return true;
            }
            return false;
        }
        static float Sign(Vector2 p1, Vector2 p2, Vector2 p3) => (p1.x - p3.x) * (p2.y - p3.y) - (p2.x - p3.x) * (p1.y - p3.y);
    }
}
