using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.Rendering.HighDefinition;

namespace SmileWater.EditorTools
{
    /// <summary>
    /// Makes the rivers read as running water instead of a lake: bakes an HDRP current map that follows each
    /// river's bed (so the waves stream down every bend) and lines the waves and ripples up with that current.
    /// The river ribbons are stored as left/right vertex pairs ordered from the source to the mouth.
    /// </summary>
    public static class SmileRiverFlow
    {
        const string TextureFolder = "Assets/SmileWater/Textures/";

        static readonly (string surface, string ribbon)[] Rivers =
        {
            ("River_Upstream", "Assets/SmileMap/Meshes/RiverCave/River_Upstream_Cut.asset"),
            ("River_Downstream", "Assets/SmileMap/Meshes/River_Downstream_CanalBlend.asset"),
        };

        [MenuItem("Tools/Smile Water/Rivers - running water current")]
        public static void ApplyAll()
        {
            if (Application.isPlaying) return;
            var log = new System.Text.StringBuilder();
            foreach (var w in Object.FindObjectsByType<WaterSurface>(FindObjectsInactive.Include))
            {
                if (Apply(w)) log.AppendLine("Running current: " + w.name);
            }
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            Debug.Log(log.Length > 0 ? log.ToString() : "No river water surfaces found.");
        }

        /// <summary>Bakes and assigns the current for one river surface. Returns false for anything that is not one of the rivers.</summary>
        public static bool Apply(WaterSurface w)
        {
            string ribbonPath = null;
            foreach (var r in Rivers) if (r.surface == w.name) ribbonPath = r.ribbon;
            if (ribbonPath == null) return false;
            var ribbon = AssetDatabase.LoadAssetAtPath<Mesh>(ribbonPath);
            var filter = w.GetComponent<MeshFilter>();
            if (!ribbon || !filter || !filter.sharedMesh) return false;

            Undo.RecordObject(w, "River current");
            var map = Bake(w.name + "_Current", ribbon.vertices, filter.sharedMesh.bounds, out var extent, out var offset);

            w.supportLargeCurrent = true;
            w.supportRipplesCurrent = true;
            w.largeCurrentMap = map;
            w.ripplesCurrentMap = map;
            w.largeCurrentRegionExtent = w.ripplesCurrentRegionExtent = extent;
            // HDRP places the current region in world space (checked with the Current debug view), while the
            // ribbon is in the surface's local space: shift by the surface position (the rivers are not rotated).
            var origin = w.transform.position;
            offset += new Vector2(origin.x, origin.z);
            w.largeCurrentRegionOffset = w.ripplesCurrentRegionOffset = offset;
            w.largeCurrentMapInfluence = 1f;
            w.ripplesCurrentMapInfluence = 1f;

            // Running water: waves stretched along the current instead of a choppy, every-way lake pattern.
            w.largeChaos = 0.22f;
            w.ripplesChaos = 0.3f;
            w.largeCurrentSpeedValue = 3.2f;
            w.ripplesCurrentSpeedValue = 3.6f;
            w.foamCurrentInfluence = 1f;
            EditorUtility.SetDirty(w);
            return true;
        }

        // Direction of flow at every texel: the tangent of the nearest point of the river's centre line.
        static Texture2D Bake(string name, Vector3[] v, Bounds bounds, out Vector2 extent, out Vector2 offset)
        {
            int pairs = v.Length / 2;
            var centre = new Vector2[pairs];
            for (int i = 0; i < pairs; i++)
            {
                var c = (v[2 * i] + v[2 * i + 1]) * 0.5f;
                centre[i] = new Vector2(c.x, c.z);
            }
            var tangent = new Vector2[pairs];
            for (int i = 0; i < pairs; i++)
            {
                var d = centre[Mathf.Min(pairs - 1, i + 4)] - centre[Mathf.Max(0, i - 4)];
                tangent[i] = d.sqrMagnitude > 1e-6f ? d.normalized : Vector2.right;
            }

            const float margin = 30f;
            var min = new Vector2(bounds.min.x - margin, bounds.min.z - margin);
            var size = new Vector2(bounds.size.x + 2f * margin, bounds.size.z + 2f * margin);
            const float metresPerTexel = 2f;
            int width = Mathf.Clamp(Mathf.CeilToInt(size.x / metresPerTexel), 64, 2048);
            int height = Mathf.Clamp(Mathf.CeilToInt(size.y / metresPerTexel), 64, 2048);
            extent = size;
            offset = min + size * 0.5f;

            var best = new float[width * height];
            var dir = new Vector2[width * height];
            for (int i = 0; i < best.Length; i++) best[i] = float.MaxValue;

            // Stamp each centre-line segment onto the texels around it, keeping the closest segment.
            for (int i = 0; i < pairs - 1; i++)
            {
                Vector2 a = centre[i], b = centre[i + 1];
                float reach = Vector3.Distance(v[2 * i], v[2 * i + 1]) * 0.5f + 40f;
                int x0 = Mathf.Max(0, (int)((Mathf.Min(a.x, b.x) - reach - min.x) / size.x * width));
                int x1 = Mathf.Min(width - 1, (int)((Mathf.Max(a.x, b.x) + reach - min.x) / size.x * width));
                int y0 = Mathf.Max(0, (int)((Mathf.Min(a.y, b.y) - reach - min.y) / size.y * height));
                int y1 = Mathf.Min(height - 1, (int)((Mathf.Max(a.y, b.y) + reach - min.y) / size.y * height));
                var ab = b - a;
                float len2 = Mathf.Max(ab.sqrMagnitude, 1e-6f);
                for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    var p = new Vector2(min.x + (x + 0.5f) / width * size.x, min.y + (y + 0.5f) / height * size.y);
                    float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2);
                    float d = (p - (a + ab * t)).sqrMagnitude;
                    int k = y * width + x;
                    if (d >= best[k]) continue;
                    best[k] = d;
                    dir[k] = Vector2.Lerp(tangent[i], tangent[i + 1], t).normalized;
                }
            }

            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int k = y * width + x;
                Vector2 d = best[k] < float.MaxValue ? dir[k] : Vector2.right;
                // A slow, gentle meander of the flow, so the surface is not perfectly combed.
                float px = min.x + x * metresPerTexel, py = min.y + y * metresPerTexel;
                float wobble = (Mathf.PerlinNoise(17f + px * 0.02f, 41f + py * 0.02f) - 0.5f) * 0.35f;
                float c = Mathf.Cos(wobble), s = Mathf.Sin(wobble);
                d = new Vector2(d.x * c - d.y * s, d.x * s + d.y * c);
                // HDRP current map: RG = direction (x, z) remapped to 0..1, B = influence.
                pixels[k] = new Color(0.5f + 0.5f * d.x, 0.5f + 0.5f * d.y, 1f, 1f);
            }

            string path = TextureFolder + name + ".asset";
            if (!AssetDatabase.IsValidFolder("Assets/SmileWater/Textures")) AssetDatabase.CreateFolder("Assets/SmileWater", "Textures");
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            bool fresh = !tex;
            if (fresh) tex = new Texture2D(width, height, TextureFormat.RGBA32, false, true) { name = name };
            else tex.Reinitialize(width, height, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            if (fresh) AssetDatabase.CreateAsset(tex, path);
            EditorUtility.SetDirty(tex);
            AssetDatabase.SaveAssetIfDirty(tex);
            return tex;
        }
    }
}
