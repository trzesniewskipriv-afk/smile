using System.Collections.Generic;
using UnityEngine;
using SmileCharacter;

namespace SmileWater
{
    /// <summary>
    /// Generates foam patches where the water meets terrain.
    /// Simplified HDRP port of SUIMONO's Suimono_ShorelineObject: samples a grid over the
    /// water surface, raycasts down to find shallow ground and scatters foam quads there.
    /// </summary>
    public class SmileShoreline : MonoBehaviour
    {
        [SerializeField] private SmileWaterVolume _volume;
        [SerializeField] private Renderer _surfaceRenderer;
        [SerializeField] private Material _foamMaterial;
        [SerializeField] private LayerMask _groundMask = ~0;
        [SerializeField, Min(4)] private int _resolution = 48;
        [SerializeField, Min(0.1f)] private float _shoreDepth = 1.2f;
        [SerializeField, Min(0.1f)] private float _foamSize = 2.2f;
        [SerializeField, Min(1)] private int _maxPatches = 260;
        [SerializeField] private bool _generateOnStart = true;

        private static readonly int AlphaId = Shader.PropertyToID("_Alpha");

        private Mesh _quad;
        private MaterialPropertyBlock _mpb;

        private Mesh Quad
        {
            get
            {
                if (_quad == null)
                    _quad = BuildQuad();
                return _quad;
            }
        }

        private void Start()
        {
            if (_generateOnStart)
                Generate();
        }

        public void SetVolume(SmileWaterVolume volume)
        {
            _volume = volume;
        }

        public void SetSurfaceRenderer(Renderer surfaceRenderer)
        {
            _surfaceRenderer = surfaceRenderer;
        }

        public void SetFoamMaterial(Material material)
        {
            _foamMaterial = material;
        }

        [ContextMenu("Generate Shoreline")]
        public void Generate()
        {
            Clear();
            Physics.SyncTransforms();

            var box = _volume != null ? _volume.GetComponent<BoxCollider>() : GetComponentInParent<BoxCollider>();
            if (box == null || _foamMaterial == null)
            {
                Debug.LogWarning("SmileShoreline: missing water volume or foam material.");
                return;
            }

            if (_surfaceRenderer == null)
            {
                var surface = FindAnyObjectByType<SmileWaterSurface>();
                if (surface != null)
                    _surfaceRenderer = surface.GetComponent<Renderer>();
            }

            Bounds b = _surfaceRenderer != null ? _surfaceRenderer.bounds : box.bounds;
            float surfaceY = _volume != null ? _volume.SurfaceY : b.max.y;
            float stepX = b.size.x / _resolution;
            float stepZ = b.size.z / _resolution;

            // Gather every shallow cell first, then pick a random subset so the foam
            // is spread along the whole shoreline instead of filling one edge.
            var candidates = new List<Vector4>(_resolution * _resolution);
            for (int x = 0; x < _resolution; x++)
            {
                for (int z = 0; z < _resolution; z++)
                {
                    float px = b.min.x + (x + 0.5f) * stepX;
                    float pz = b.min.z + (z + 0.5f) * stepZ;
                    Vector3 origin = new Vector3(px, surfaceY + 1f, pz);
                    if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, _shoreDepth + 1f, _groundMask, QueryTriggerInteraction.Ignore))
                        continue;

                    float depth = surfaceY - hit.point.y;
                    if (depth < 0.1f || depth > _shoreDepth)
                        continue;

                    // Thin the foam out as the water gets deeper.
                    if (Random.value > Mathf.Lerp(1f, 0.3f, depth / _shoreDepth))
                        continue;

                    candidates.Add(new Vector4(px, pz, depth, Random.value));
                }
            }

            Shuffle(candidates);

            int count = Mathf.Min(_maxPatches, candidates.Count);
            for (int i = 0; i < count; i++)
            {
                var c = candidates[i];
                CreatePatch(c.x, c.y, c.z, surfaceY, stepX, stepZ);
            }
        }

        [ContextMenu("Clear Shoreline")]
        public void Clear()
        {
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                GameObject child = transform.GetChild(i).gameObject;
                if (Application.isPlaying)
                    Destroy(child);
                else
                    DestroyImmediate(child);
            }
        }

        private void CreatePatch(float px, float pz, float depth, float surfaceY, float stepX, float stepZ)
        {
            var go = new GameObject("ShoreFoam");
            go.transform.SetParent(transform, false);
            go.transform.position = new Vector3(px, surfaceY + 0.015f, pz);
            go.transform.rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);

            float cell = (stepX + stepZ) * 0.5f;
            float size = _foamSize * cell * Mathf.Lerp(1.3f, 0.65f, depth / _shoreDepth) * Random.Range(0.8f, 1.25f);
            go.transform.localScale = new Vector3(size, 1f, size);

            go.AddComponent<MeshFilter>().sharedMesh = Quad;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _foamMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;

            // Fade the foam out as the ground drops away from the surface.
            if (_mpb == null)
                _mpb = new MaterialPropertyBlock();
            float baseAlpha = _foamMaterial.HasProperty(AlphaId) ? _foamMaterial.GetFloat(AlphaId) : 0.45f;
            float fade = Mathf.Clamp01(1f - depth / _shoreDepth);
            _mpb.SetFloat(AlphaId, baseAlpha * Mathf.Lerp(0.15f, 1f, fade));
            mr.SetPropertyBlock(_mpb);
        }

        private static void Shuffle(List<Vector4> list)
        {
            var rng = new System.Random(12345);
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }

        private static Mesh BuildQuad()
        {
            var mesh = new Mesh { name = "SmileShoreFoamQuad" };
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, 0f, -0.5f),
                new Vector3( 0.5f, 0f, -0.5f),
                new Vector3(-0.5f, 0f,  0.5f),
                new Vector3( 0.5f, 0f,  0.5f),
            };
            mesh.uv = new[]
            {
                new Vector2(0f, 0f), new Vector2(1f, 0f),
                new Vector2(0f, 1f), new Vector2(1f, 1f),
            };
            mesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            mesh.RecalculateNormals();
            return mesh;
        }
    }
}
