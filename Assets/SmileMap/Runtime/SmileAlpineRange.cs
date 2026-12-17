using UnityEngine;
using UnityEngine.Rendering;

namespace SmileMap
{
    // A continuous distant watershed. Roadside rock meshes and their collision stay intact.
    [DisallowMultipleComponent]
    public sealed class SmileAlpineRange : MonoBehaviour
    {
        const int Columns = 1536, Rows = 96, Stride = Columns + 1;
        Material granite;
        Texture2D albedo;
        Mesh range;

        static float Ridge(float x, float z)
        {
            float v = 1f - Mathf.Abs(2f * Mathf.PerlinNoise(x, z) - 1f);
            return v * v;
        }

        static float Height(float x, float z, float t)
        {
            // Warp the watershed first, then carry smaller spurs down its flanks.
            float u = x * 0.00087f + 36f, v = z * 0.00087f + 57f;
            float a = u + 0.43f * Mathf.PerlinNoise(v * 2f, u * 2f);
            float b = v + 0.52f * Mathf.PerlinNoise(u * 1.7f, v * 1.7f);
            float belt = t + 0.18f * (Mathf.PerlinNoise(a, b) - 0.5f);
            float crown = Mathf.Clamp01(1f - Mathf.Abs(belt - 0.62f) * 2.45f);
            float spurs = Ridge(a * 2.6f, b * 2.6f);
            float relief = Ridge(a, b) * 365f + spurs * 148f
                + Ridge(a * 5.7f, b * 5.7f) * 71f + Ridge(a * 12f, b * 12f) * 28f
                + Ridge(a * 25f, b * 25f) * 21f;
            float mass = 510f + 840f * Mathf.PerlinNoise(a * 0.54f, b * 0.54f);
            float envelope = Mathf.SmoothStep(0f, 1f, t * 5f) * Mathf.SmoothStep(0f, 1f, (1f - t) * 6f);
            return -140f + envelope * (crown * mass + relief * (0.44f + 0.7f * crown));
        }

        void Start()
        {
            var lit = Shader.Find("HDRP/Lit");
            if (!lit) return;
            var block = new MaterialPropertyBlock();
            foreach (var r in GetComponentsInChildren<MeshRenderer>(true))
            {
                var m = r.sharedMaterial;
                if (!m || !m.name.StartsWith("SmileMountainRock")) continue;
                // Cool the desert sandstone while retaining its normal map and detail.
                r.GetPropertyBlock(block);
                float tone = Mathf.Lerp(0.82f, 1f, Mathf.PerlinNoise(r.bounds.center.x * 0.002f, r.bounds.center.z * 0.002f));
                block.SetColor("_BaseColor", new Color(0.48f * tone, 0.59f * tone, 0.65f * tone));
                block.SetFloat("_Smoothness", 0.21f);
                r.SetPropertyBlock(block);
            }

            var vertices = new Vector3[Stride * Rows];
            var uv = new Vector2[vertices.Length];
            var indices = new int[Columns * (Rows - 1) * 6];
            int k = 0;
            for (int i = 0; i <= Columns; ++i)
            {
                float angle = (i % Columns) * (2f * Mathf.PI / Columns);
                float dx = Mathf.Cos(angle), dz = Mathf.Sin(angle);
                float inner = 3450f + 230f * Mathf.Sin(5f * angle + 1.2f);
                for (int j = 0; j < Rows; ++j)
                {
                    float t = j / (Rows - 1f);
                    float radius = inner + t * 2160f;
                    float x = radius * dx, z = radius * dz;
                    // Leave the streamed eastern valley open.
                    float gap = Mathf.InverseLerp(1970f, 2360f, x) * Mathf.InverseLerp(1610f, 2010f, -z);
                    float h = Mathf.Lerp(Height(x, z, t), -180f, gap);
                    int n = j * Stride + i;
                    vertices[n] = new Vector3(x, h, z);
                    uv[n] = new Vector2((i + 0.5f) / Columns, (j + 0.5f) / Rows);
                    if (i == Columns || j == Rows - 1) continue;
                    indices[k++] = n; indices[k++] = n + 1; indices[k++] = n + Stride;
                    indices[k++] = n + 1; indices[k++] = n + Stride + 1; indices[k++] = n + Stride;
                }
            }

            range = new Mesh { name = "Smile - outer watershed", indexFormat = IndexFormat.UInt32 };
            range.vertices = vertices;
            range.uv = uv;
            range.triangles = indices;
            range.RecalculateNormals();
            var normals = range.normals;
            var pixels = new Color32[Columns * Rows];
            for (int j = 0; j < Rows; ++j)
            {
                int row = j * Stride;
                normals[row] = normals[row + Columns] = (normals[row] + normals[row + Columns]).normalized;
                for (int i = 0; i < Columns; ++i)
                {
                    int n = row + i;
                    Vector3 p = vertices[n], normal = normals[n];
                    float grain = Mathf.PerlinNoise(p.x * 0.023f, p.z * 0.023f);
                    float ledge = Mathf.PerlinNoise(p.x * 0.003f, p.y * 0.021f + p.z * 0.004f);
                    float line = 920f + 240f * normal.z + 290f * (grain - 0.5f);
                    float snow = Mathf.InverseLerp(line - 55f, line + 105f, p.y)
                        * Mathf.InverseLerp(0.39f, 0.8f, normal.y + (ledge - 0.5f) * 0.36f);
                    Color stone = Color.Lerp(new Color(0.25f, 0.28f, 0.30f), new Color(0.51f, 0.49f, 0.46f), ledge);
                    float forest = Mathf.InverseLerp(660f, 300f, p.y + grain * 130f) * Mathf.InverseLerp(0.5f, 0.9f, normal.y);
                    stone = Color.Lerp(stone, new Color(0.16f, 0.225f, 0.205f), forest);
                    pixels[j * Columns + i] = Color.Lerp(stone, new Color(0.68f, 0.73f, 0.78f), snow) * (0.8f + grain * 0.32f);
                }
            }
            range.normals = normals;
            range.RecalculateTangents();
            range.UploadMeshData(true);
            albedo = new Texture2D(Columns, Rows, TextureFormat.RGBA32, true)
            {
                name = "Smile - granite and snow", wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp
            };
            albedo.SetPixels32(pixels);
            albedo.Apply(true, true);
            granite = new Material(lit) { name = "Smile - alpine granite" };
            granite.SetTexture("_BaseColorMap", albedo);
            granite.SetFloat("_Smoothness", 0.14f);
            var ridge = new GameObject("High ridges");
            ridge.transform.SetParent(transform, false);
            ridge.transform.position = new Vector3(2048f, 0f, 2048f);
            ridge.AddComponent<MeshFilter>().sharedMesh = range;
            var renderer = ridge.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = granite;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.lightProbeUsage = LightProbeUsage.Off;
        }

        void OnDestroy()
        {
            if (range) Destroy(range);
            if (granite) Destroy(granite);
            if (albedo) Destroy(albedo);
        }
    }
}
