using System.Collections.Generic;
using UnityEngine;
using SmileCharacter;

namespace SmileWater
{
    /// <summary>
    /// Pool of expanding foam rings on the water surface.
    /// Port of SUIMONO's fx_rippleNormals / splash ring effects.
    /// </summary>
    public class SmileWaterRipples : MonoBehaviour
    {
        [SerializeField] private Material _material;
        [SerializeField] private int _poolSize = 24;
        [SerializeField] private float _duration = 2.4f;
        [SerializeField] private float _alpha = 0.85f;

        private static readonly int AlphaId = Shader.PropertyToID("_Alpha");

        private static SmileWaterRipples _instance;
        private readonly List<Ripple> _pool = new List<Ripple>();
        private MaterialPropertyBlock _mpb;
        private Mesh _quad;
        private Material owned;

        public static void EnsurePool(Transform parent)
        {
            if (_instance) return;
            var shader = Resources.Load<Shader>("SmileStroke");
            if (!shader) return;
            var host = new GameObject("Alex - surface wakes");
            host.transform.SetParent(parent, false);
            host.SetActive(false);
            var pool = host.AddComponent<SmileWaterRipples>();
            pool.owned = pool._material = new Material(shader);
            host.SetActive(true);
        }

        private class Ripple
        {
            public GameObject Go;
            public MeshRenderer Renderer;
            public float Age;
            public float Radius;
            public float Strength;
            public bool Active;
        }

        public void SetMaterial(Material material)
        {
            _material = material;
        }

        private void Awake()
        {
            _instance = this;
            _mpb = new MaterialPropertyBlock();
            _quad = BuildQuad();

            for (int i = 0; i < _poolSize; i++)
            {
                var go = new GameObject("Ripple");
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = _quad;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = _material;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                _mpb.SetFloat(AlphaId, 0f);
                mr.SetPropertyBlock(_mpb);
                go.SetActive(false);
                _pool.Add(new Ripple { Go = go, Renderer = mr });
            }
        }

        private void OnDestroy()
        {
            if (owned) Destroy(owned);
            if (_quad) Destroy(_quad);
            if (_instance == this)
                _instance = null;
        }

        /// <summary>Spawn a ripple at a world position, snapped to the nearest water surface.</summary>
        public static void Spawn(Vector3 position, float radius, float strength)
        {
            if (_instance != null)
                _instance.SpawnInternal(position, radius, strength);
        }

        private void SpawnInternal(Vector3 position, float radius, float strength)
        {
            Ripple ripple = null;
            for (int i = 0; i < _pool.Count; i++)
            {
                if (!_pool[i].Active) { ripple = _pool[i]; break; }
            }
            if (ripple == null)
                return;

            var volume = SmileWaterVolume.At(position, out float surfaceY);
            if (volume == null)
                return;

            ripple.Active = true;
            ripple.Age = 0f;
            ripple.Radius = Mathf.Max(0.5f, radius);
            ripple.Strength = Mathf.Clamp01(strength);
            ripple.Go.transform.position = new Vector3(position.x, surfaceY + 0.026f, position.z);
            ripple.Go.transform.rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
            ripple.Go.transform.localScale = new Vector3(0.4f, 1f, 0.4f);

            // Set the starting alpha before the renderer is enabled, otherwise the
            // first frame draws a full-size quad with the material's default alpha.
            _mpb.SetFloat(AlphaId, ripple.Strength * _alpha);
            ripple.Renderer.SetPropertyBlock(_mpb);
            ripple.Go.SetActive(true);
        }

        private void Update()
        {
            if (_mpb == null)
                return;

            float dt = Time.deltaTime;
            for (int i = 0; i < _pool.Count; i++)
            {
                var r = _pool[i];
                if (!r.Active)
                    continue;

                r.Age += dt;
                float t = r.Age / Mathf.Max(0.01f, _duration);
                if (t >= 1f)
                {
                    r.Active = false;
                    r.Go.SetActive(false);
                    continue;
                }

                float ease = 1f - (1f - t) * (1f - t);
                float scale = Mathf.Lerp(0.4f, r.Radius, ease);
                r.Go.transform.localScale = new Vector3(scale, 1f, scale);
                _mpb.SetFloat(AlphaId, (1f - t) * r.Strength * _alpha);
                r.Renderer.SetPropertyBlock(_mpb);
            }
        }

        private static Mesh BuildQuad()
        {
            var mesh = new Mesh { name = "SmileRippleQuad" };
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
