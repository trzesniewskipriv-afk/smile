using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Dynamite3D.RealIvy;
using UnityEditor;
using UnityEditor.Rendering.HighDefinition;
using UnityEngine;

// Grows Real Ivy 2 ivy over the top edge of the river cave mouth and hangs it down into the opening.
// Params come from EditorPrefs "SmileCaveIvy.Params" (key=value;...), result text goes to "SmileCaveIvy.Result".
public static class SmileCaveIvy
{
    const string ParentPath = "RiverCave_EntranceRocks";
    const string IvyRootName = "EntranceIvy";
    const string MeshFolder = "Assets/SmileMap/Meshes/RiverCave/Ivy";
    const string MatFolder = "Assets/SmileMap/Materials/Ivy";
    const string RealIvy = "Assets/3Dynamite/Real Ivy/";

    [MenuItem("Tools/Smile Map/Cave Ivy/Grow River Cave Entrance Ivy")]
    public static void GrowMenu()
    {
        string res;
        try { res = Grow(EditorPrefs.GetString("SmileCaveIvy.Params", "")); }
        catch (System.Exception e) { res = "ERROR " + e; }
        EditorPrefs.SetString("SmileCaveIvy.Result", res);
        Debug.Log("[SmileCaveIvy] " + res);
    }

    [MenuItem("Tools/Smile Map/Cave Ivy/Remove River Cave Entrance Ivy")]
    public static void RemoveMenu()
    {
        var root = FindIvyRoot(false);
        if (root) Undo.DestroyObjectImmediate(root.gameObject);
    }

    static Transform FindIvyRoot(bool create)
    {
        var parent = GameObject.Find(ParentPath);
        if (!parent) return null;
        var t = parent.transform.Find(IvyRootName);
        if (!t && create)
        {
            var go = new GameObject(IvyRootName);
            Undo.RegisterCreatedObjectUndo(go, "Cave ivy");
            go.transform.SetParent(parent.transform, false);
            t = go.transform;
        }
        return t;
    }

    static float F(Dictionary<string, string> p, string k, float d) => p.TryGetValue(k, out var v) ? float.Parse(v, CultureInfo.InvariantCulture) : d;
    static string S(Dictionary<string, string> p, string k, string d) => p.TryGetValue(k, out var v) ? v : d;

    struct EdgePt { public float z, yEdge, xFace; }
    static Vector3 LeafTint = new Vector3(0.55f, 0.62f, 0.45f);

    static string Grow(string paramText)
    {
        var p = paramText.Split(';').Select(s => s.Split('=')).Where(a => a.Length == 2).ToDictionary(a => a[0].Trim(), a => a[1].Trim());
        var sb = new StringBuilder();
        int seed = (int)F(p, "seed", 1);
        float spacing = F(p, "spacing", 1.0f);
        float wallMin = F(p, "wallMin", 1.0f), wallMax = F(p, "wallMax", 2.0f);
        float hangMin = F(p, "hangMin", 0.6f), hangMax = F(p, "hangMax", 5.0f);
        float zMin = F(p, "zMin", 3192f), zMax = F(p, "zMax", 3242f);
        float rayX = F(p, "rayX", 118f), insideX = F(p, "insideX", 93f);
        int maxSteps = (int)F(p, "maxSteps", 160);
        string presetName = S(p, "preset", "Preset_01");
        float skip = F(p, "skip", 0.12f);
        float tint = F(p, "tint", 0.6f);
        LeafTint = new Vector3(0.9f, 1f, 0.75f) * tint;

        var preset = AssetDatabase.LoadAssetAtPath<IvyPreset>(RealIvy + "DefaultPresets/" + presetName + ".asset");
        if (!preset) return "preset not found " + presetName;

        // temporary colliders for the background mountain meshes around the mouth
        var tmp = new GameObject("__TMP_IvyColliders") { hideFlags = HideFlags.DontSave };
        var centre = new Vector3(100, 150, 3217);
        foreach (var r in Object.FindObjectsByType<MeshRenderer>())
        {
            if (!r.name.StartsWith("mountain_background") || !r.name.Contains("LOD0")) continue;
            if (r.bounds.SqrDistance(centre) > 1) continue;
            var g = new GameObject(r.name) { hideFlags = HideFlags.DontSave };
            g.transform.SetParent(tmp.transform, false);
            g.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
            g.transform.localScale = r.transform.lossyScale;
            g.AddComponent<MeshCollider>().sharedMesh = r.GetComponent<MeshFilter>().sharedMesh;
        }
        Physics.SyncTransforms();
        bool oldBack = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = false;

        try
        {
            // 1) find the top edge of the opening per z column (front view along -x)
            var edge = new List<EdgePt>();
            for (float z = zMin; z <= zMax; z += 0.25f)
            {
                float topOpen = float.NaN; bool seenOpen = false, closedAfter = false;
                for (float y = 146f; y <= 168f; y += 0.1f)
                {
                    bool open = !Physics.Raycast(new Vector3(rayX, y, z), Vector3.left, out var h, 80f, ~0, QueryTriggerInteraction.Ignore) || h.point.x < insideX;
                    if (open) { topOpen = y; seenOpen = true; }
                    else if (seenOpen) { closedAfter = true; break; }
                }
                if (float.IsNaN(topOpen) || !closedAfter) continue;
                float ye = topOpen + 0.1f;
                if (Physics.Raycast(new Vector3(rayX, ye + 0.05f, z), Vector3.left, out var hf, 80f, ~0, QueryTriggerInteraction.Ignore))
                    edge.Add(new EdgePt { z = z, yEdge = ye, xFace = hf.point.x });
            }
            if (edge.Count == 0) return "no edge found";
            sb.AppendLine($"edge cols {edge.Count} z {edge.First().z:F1}..{edge.Last().z:F1} y {edge.Min(e => e.yEdge):F1}..{edge.Max(e => e.yEdge):F1}");

            // 2) seeds along the edge by arc length
            var rnd = new System.Random(seed);
            var seeds = new List<(Vector3 pt, Vector3 n, float yEdge, float hang)>();
            float acc = 0, next = 0;
            for (int i = 1; i < edge.Count; i++)
            {
                acc += Vector2.Distance(new Vector2(edge[i].z, edge[i].yEdge), new Vector2(edge[i - 1].z, edge[i - 1].yEdge));
                if (acc < next) continue;
                next = acc + spacing * (0.6f + 0.8f * (float)rnd.NextDouble());
                if (rnd.NextDouble() < skip) continue;
                float w = Mathf.Lerp(wallMin, wallMax, (float)rnd.NextDouble());
                var e = edge[i];
                if (e.yEdge < F(p, "yEdgeMin", 150f)) continue;
                if (!Physics.Raycast(new Vector3(rayX, e.yEdge + w, e.z), Vector3.left, out var hs, 80f, ~0, QueryTriggerInteraction.Ignore)) continue;
                if (hs.point.x < F(p, "seedMinX", 76f)) continue;
                float noise = Mathf.PerlinNoise(e.z * 0.18f + seed * 3.1f, 0.37f);
                float hang = Mathf.Lerp(hangMin, hangMax, 0.55f * noise + 0.45f * (float)rnd.NextDouble());
                hang = Mathf.Clamp(hang, hangMin, hangMax);
                seeds.Add((hs.point, hs.normal, e.yEdge, hang));
            }
            sb.AppendLine("seeds " + seeds.Count);

            // 3) materials (HDRP versions of the Real Ivy sample materials)
            var matMap = new Dictionary<Material, Material>();
            var root = FindIvyRoot(true);
            for (int i = root.childCount - 1; i >= 0; i--) Undo.DestroyObjectImmediate(root.GetChild(i).gameObject);
            EnsureFolder(MeshFolder); EnsureFolder(MatFolder);

            int idx = 0; int totalVerts = 0;
            foreach (var s in seeds)
            {
                var pars = new IvyParameters(preset.ivyParameters);
                pars.randomSeed = seed * 1000 + idx;
                pars.gravity = new Vector3(0, -1, 0);
                pars.grabProvabilityOnFall = F(p, "grab", 0.04f);
                pars.stiffness = F(p, "stiff", 0.03f);
                pars.maxBranchs = (int)F(p, "maxBranchs", 4);
                pars.branchProvability = F(p, "branchProb", 0.06f);
                pars.buffer32Bits = true;
                pars.generateBranches = true; pars.generateLeaves = true; pars.generateLightmapUVs = false;
                pars.layerMask = ~0;
                if (p.ContainsKey("minScale")) pars.minScale = F(p, "minScale", 1); if (p.ContainsKey("maxScale")) pars.maxScale = F(p, "maxScale", 1);
                if (p.ContainsKey("leaveEvery")) pars.leaveEvery = (int)F(p, "leaveEvery", 1);
                pars.UV2IslesSizes = new Dictionary<int, Vector2>();

                var info = ScriptableObject.CreateInstance<InfoPool>();
                info.ivyContainer = ScriptableObject.CreateInstance<IvyContainer>();
                info.ivyContainer.branches = new List<BranchContainer>();
                info.ivyParameters = pars;
                info.growth = ScriptableObject.CreateInstance<EditorIvyGrowth>();
                info.growth.infoPool = info;
                info.meshBuilder = ScriptableObject.CreateInstance<EditorMeshBuilder>();
                info.meshBuilder.infoPool = info;
                info.meshBuilder.ivyMesh = new Mesh();

                var go = new GameObject("Ivy_" + idx.ToString("00"));
                go.transform.position = s.pt + s.n * pars.minDistanceToSurface;
                go.transform.rotation = Quaternion.LookRotation(s.n);
                go.transform.RotateAround(go.transform.position, go.transform.right, 90f);
                info.ivyContainer.ivyGO = go;
                info.growth.origin = go.transform.position;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterials = new[] { pars.branchesMaterial };
                var mf = go.AddComponent<MeshFilter>();

                info.growth.Initialize(s.pt, -s.n);
                var down = Vector3.ProjectOnPlane(Vector3.down, s.n);
                if (down.sqrMagnitude > 1e-4f) info.ivyContainer.branches[0].growDirection = down.normalized;
                info.meshBuilder.InitLeavesData();
                info.meshBuilder.Initialize();

                float stopY = s.yEdge - s.hang;
                int steps = 0;
                for (; steps < maxSteps; steps++)
                {
                    info.growth.Step();
                    float minY = info.ivyContainer.branches.Min(b => b.branchPoints.Min(bp => bp.point.y));
                    if (minY < stopY) break;
                }

                // trim branches that climbed up into the air above the seed
                float maxUp = s.pt.y + F(p, "maxUp", 0.8f);
                bool mainBad = info.ivyContainer.branches.Count > 0 && info.ivyContainer.branches[0].branchPoints.Max(bp => bp.point.y) > maxUp;
                foreach (var b in info.ivyContainer.branches.Skip(1).ToList())
                    if (b.branchPoints.Max(bp => bp.point.y) > maxUp) info.ivyContainer.RemoveBranch(b);
                if (mainBad)
                {
                    sb.AppendLine($"skip plant {idx} (climbed up)");
                    Object.DestroyImmediate(go);
                    idx++;
                    continue;
                }
                info.meshBuilder.InitLeavesData();
                info.meshBuilder.BuildGeometry();
                var mesh = Object.Instantiate(info.meshBuilder.ivyMesh);
                mesh.name = "RiverCave_EntranceIvy_" + idx.ToString("00");
                mesh.RecalculateBounds();
                string mp = MeshFolder + "/" + mesh.name + ".asset";
                AssetDatabase.DeleteAsset(mp);
                AssetDatabase.CreateAsset(mesh, mp);
                mf.sharedMesh = mesh;
                totalVerts += mesh.vertexCount;

                var mats = mr.sharedMaterials;
                for (int m = 0; m < mats.Length; m++) mats[m] = HdrpMat(mats[m], matMap, m == 0);
                mr.sharedMaterials = mats;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;

                go.transform.SetParent(root, true);
                GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.OccluderStatic & 0);
                Undo.RegisterCreatedObjectUndo(go, "Cave ivy");

                foreach (var b in info.ivyContainer.branches) Object.DestroyImmediate(b);
                Object.DestroyImmediate(info.meshBuilder.ivyMesh);
                Object.DestroyImmediate(info.growth); Object.DestroyImmediate(info.meshBuilder);
                Object.DestroyImmediate(info.ivyContainer); Object.DestroyImmediate(info);

                sb.AppendLine($"Ivy_{idx:00} z{s.pt.z:F1} y{s.pt.y:F1} edge{s.yEdge:F1} hang{s.hang:F1} steps{steps} verts{mesh.vertexCount} subs{mesh.subMeshCount}");
                idx++;
            }
            AssetDatabase.SaveAssets();
            sb.AppendLine("total verts " + totalVerts);
        }
        finally
        {
            Physics.queriesHitBackfaces = oldBack;
            Object.DestroyImmediate(tmp);
        }
        return sb.ToString();
    }

    static Material HdrpMat(Material src, Dictionary<Material, Material> map, bool bark)
    {
        if (!src) return src;
        if (map.TryGetValue(src, out var done)) return done;
        string path = MatFolder + "/SmileIvy_" + src.name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (!m)
        {
            m = new Material(Shader.Find("HDRP/Lit"));
            AssetDatabase.CreateAsset(m, path);
        }
        Texture alb = src.HasProperty("_AlbedoTexture") ? src.GetTexture("_AlbedoTexture") : null;
        if (!alb && src.HasProperty("_MainTex")) alb = src.GetTexture("_MainTex");
        Texture nrm = src.HasProperty("_NormalTexture") ? src.GetTexture("_NormalTexture") : null;
        m.SetTexture("_BaseColorMap", alb);
        m.SetColor("_BaseColor", bark ? new Color(0.6f, 0.55f, 0.5f) : new Color(LeafTint.x, LeafTint.y, LeafTint.z));
        if (nrm) { m.SetTexture("_NormalMap", nrm); m.SetFloat("_NormalScale", 1f); }
        m.SetFloat("_Smoothness", bark ? 0.15f : 0.35f);
        m.SetFloat("_Metallic", 0f);
        if (!bark)
        {
            m.SetFloat("_AlphaCutoffEnable", 1f);
            m.SetFloat("_AlphaCutoff", 0.4f);
            m.SetFloat("_DoubleSidedEnable", 1f);
            m.SetFloat("_DoubleSidedNormalMode", 1f);
            m.SetFloat("_MaterialID", 1f);
        }
        m.enableInstancing = true;
        HDShaderUtils.ResetMaterialKeywords(m);
        EditorUtility.SetDirty(m);
        map[src] = m;
        return m;
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        var parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
    }
}
