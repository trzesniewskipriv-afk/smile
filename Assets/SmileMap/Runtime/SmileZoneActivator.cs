using UnityEngine;

namespace SmileMap
{
    /// <summary>
    /// Switches heavy content (e.g. the Courtyard in the river cave) on only while the camera is inside this object's box
    /// colliders. Unity has no idea the mountain hides the cavern, so without this it would draw millions of triangles
    /// for a building nobody outside can see. Checks a few times per second — practically free.
    /// </summary>
    public class SmileZoneActivator : MonoBehaviour
    {
        [SerializeField] private GameObject[] _targets;
        [SerializeField] private float _checkInterval = 0.25f;

        private BoxCollider[] _zones;
        private float _next;
        private bool _active = true;
        private Camera _cam;   // cached: Camera.main searches the scene on every call

        private void Awake()
        {
            _zones = GetComponents<BoxCollider>();
            Apply(false);
        }

        private void Update()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + _checkInterval;
            if (!_cam || !_cam.isActiveAndEnabled) _cam = Camera.main;
            if (!_cam) return;
            var p = _cam.transform.position;
            bool inside = false;
            for (int i = 0; i < _zones.Length && !inside; i++)
            {
                var z = _zones[i];
                var local = z.transform.InverseTransformPoint(p) - z.center;
                var h = z.size * 0.5f;
                inside = Mathf.Abs(local.x) <= h.x && Mathf.Abs(local.y) <= h.y && Mathf.Abs(local.z) <= h.z;
            }
            Apply(inside);
        }

        private void Apply(bool on)
        {
            if (on == _active) return;
            _active = on;
            foreach (var t in _targets) if (t) t.SetActive(on);
        }
    }
}
