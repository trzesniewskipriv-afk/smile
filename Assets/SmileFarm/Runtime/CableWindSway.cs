using System;
using UnityEngine;

namespace SmileFarm
{
    /// <summary>
    /// Lightweight GPU-friendly wind sway for static cable meshes.
    /// Applies vertex displacement in Update() using cached base vertices.
    /// Only affects cables within range of the camera.
    /// </summary>
    [DisallowMultipleComponent]
    public class CableWindSway : MonoBehaviour
    {
        [SerializeField] private float _windAmplitude = 0.04f;
        [SerializeField] private float _windSpeed = 2.5f;
        [SerializeField] private float _windSpatialFrequency = 0.14f;
        [SerializeField] private Vector3 _windDirection = new Vector3(1f, 0f, 0.25f);
        [SerializeField] private float _endpointWindLock = 1f;
        [SerializeField] private float _maxDistance = 200f;

        private MeshFilter _meshFilter;
        private Mesh _mesh;
        private Vector3[] _baseVertices;
        private Vector3[] _workingVertices;
        private bool _initialized;

        private static Camera s_cam;
        private static float s_nextCamSearch;

        static void TryFindCamera()
        {
            if (Time.time < s_nextCamSearch) return;
            s_nextCamSearch = Time.time + 1f;
            s_cam = Camera.main;
        }

        private void Awake()
        {
            _meshFilter = GetComponent<MeshFilter>();
            if (_meshFilter == null || _meshFilter.sharedMesh == null) return;

            // Create a unique mesh instance
            _mesh = Instantiate(_meshFilter.sharedMesh);
            _mesh.name = _meshFilter.sharedMesh.name + "_Wind";
            _mesh.MarkDynamic();
            _meshFilter.mesh = _mesh;

            _baseVertices = _mesh.vertices;
            _workingVertices = new Vector3[_baseVertices.Length];
            Array.Copy(_baseVertices, _workingVertices, _baseVertices.Length);
            _initialized = true;
        }

        private void Update()
        {
            if (!_initialized) return;

            // Distance culling
            if (s_cam == null) TryFindCamera();
            var cam = s_cam;
            if (cam != null)
            {
                if ((cam.transform.position - transform.position).sqrMagnitude > _maxDistance * _maxDistance) return;
            }

            float time = Time.time;

            // Transform wind direction to local space
            Vector3 localWind = transform.InverseTransformDirection(_windDirection.sqrMagnitude > 0.0001f ? _windDirection.normalized : Vector3.right);

            // Compute cable bounds to determine t (position along cable)
            var bounds = _mesh.bounds;
            // Use the longest axis as the cable direction
            Vector3 size = bounds.size;
            float cableLength;
            int cableAxis;
            if (size.x >= size.y && size.x >= size.z) { cableAxis = 0; cableLength = size.x; }
            else if (size.y >= size.x && size.y >= size.z) { cableAxis = 1; cableLength = size.y; }
            else { cableAxis = 2; cableLength = size.z; }
            if (cableLength < 0.001f) cableLength = 1f;

            float minAlong = cableAxis == 0 ? bounds.min.x : (cableAxis == 1 ? bounds.min.y : bounds.min.z);
            float maxAlong = cableAxis == 0 ? bounds.max.x : (cableAxis == 1 ? bounds.max.y : bounds.max.z);

            for (int i = 0; i < _baseVertices.Length; i++)
            {
                Vector3 v = _baseVertices[i];
                float along = cableAxis == 0 ? v.x : (cableAxis == 1 ? v.y : v.z);
                float t = (along - minAlong) / cableLength;
                t = Mathf.Clamp01(t);

                // Sag curve: 4*t*(1-t) - peaks at middle, 0 at ends
                float sagCurve = 4f * t * (1f - t);
                float endpointMask = Mathf.Pow(sagCurve, Mathf.Lerp(1f, 3f, _endpointWindLock));

                // Phase
                float phase = t * _windSpatialFrequency * Mathf.PI * 2f + time * _windSpeed;
                float wave = Mathf.Sin(phase) + Mathf.Sin(phase * 0.43f + 1.7f) * 0.35f;

                // Displacement in local space
                Vector3 disp = localWind * (wave * _windAmplitude * endpointMask);
                _workingVertices[i] = v + disp;
            }

            _mesh.vertices = _workingVertices;
            _mesh.RecalculateBounds();
        }

        private void OnDestroy()
        {
            if (_mesh != null)
            {
                if (Application.isPlaying)
                    Destroy(_mesh);
                else
                    DestroyImmediate(_mesh);
            }
        }
    }
}
