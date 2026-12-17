using System.Collections.Generic;
using UnityEngine;

namespace SmileMapRuntime
{
    /// <summary>
    /// Water ripple light on cave walls: a light that sits on a cave pool and shines up, with an animated caustic
    /// cookie (flipbook) and a slow sway, so the rock above the water shimmers like real reflected sunlight.
    /// In Edit Mode only the cookie animates (no transform changes, so the scene is not dirtied).
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(Light))]
    public class SmileCaveCaustics : MonoBehaviour
    {
        // The same locations drive the reflected light on nearby vertical rock,
        // outside the upward-facing cookie cone.
        private static readonly List<SmileCaveCaustics> Active = new();
        [SerializeField, Min(0f)] private float _heightOverWater = 0.5f;
        private Light _opening;

        internal static bool TryFindPool(Vector3 camera, out Vector4 pool, out Vector4 opening)
        {
            pool = opening = Vector4.zero;
            float nearest = float.PositiveInfinity;
            foreach (var source in Active)
            {
                if (!source || !source._light) continue;
                Vector3 p = source.transform.position - Vector3.up * source._heightOverWater;
                float radius = source._light.range * 1.65f;
                Vector3 offset = camera - p;
                float distance = offset.sqrMagnitude;
                if (distance >= nearest || distance > radius * radius ||
                    Mathf.Abs(offset.y) > Mathf.Min(70f, radius * 0.6f)) continue;
                nearest = distance;
                pool = new Vector4(p.x, p.y, p.z, radius);
                opening = Vector4.zero;
                Light shaft = source._opening;
                if (!shaft || !shaft.isActiveAndEnabled) continue;
                Vector3 origin = shaft.transform.position;
                Vector3 dir = shaft.transform.forward;
                if (dir.y >= -0.01f) continue;
                float t = (p.y - origin.y) / dir.y;
                if (t <= 0f || t > shaft.range) continue;
                Vector3 center = origin + dir * t;
                opening = new Vector4(center.x, center.z, t * Mathf.Tan(shaft.spotAngle * Mathf.Deg2Rad * 0.5f), 1f);
            }
            return pool.w > 0f;
        }

        [SerializeField] private Texture2D[] _frames;
        [SerializeField, Min(1f)] private float _fps = 18f;
        [SerializeField, Range(0f, 20f)] private float _swayDegrees = 4f;
        [SerializeField, Min(0f)] private float _swaySpeed = 0.35f;
        [SerializeField, Range(0f, 0.5f)] private float _flicker = 0.12f;

        private Light _light;
        private float _baseIntensity;
        private Quaternion _baseRotation;
        private float _timer;
        private int _frame;
        private float _seed;

        private void OnEnable()
        {
            _light = GetComponent<Light>();
            var shaft = transform.parent ? transform.parent.Find("SunShaft") : null;
            _opening = shaft ? shaft.GetComponent<Light>() : null;
            if (!Active.Contains(this)) Active.Add(this);
            _baseIntensity = _light.intensity;
            _baseRotation = transform.localRotation;
            _seed = Mathf.Repeat(transform.position.x * 0.137f + transform.position.z * 0.071f, 10f);
            if (_frames != null && _frames.Length > 0)
                _light.cookie = _frames[0];
        }

        private void OnDisable()
        {
            Active.Remove(this);
            // Put the authored values back after Play Mode sway.
            if (_light == null || !Application.isPlaying)
                return;
            _light.intensity = _baseIntensity;
            transform.localRotation = _baseRotation;
        }

        private void Update()
        {
            if (_light == null || _frames == null || _frames.Length == 0)
                return;

            float dt = Application.isPlaying ? Time.deltaTime : 1f / 30f;
            _timer += dt;
            float frameTime = 1f / _fps;
            if (_timer >= frameTime)
            {
                _timer -= frameTime;
                _frame = (_frame + 1) % _frames.Length;
                _light.cookie = _frames[_frame];
            }

            if (!Application.isPlaying)
                return;

            float t = Time.time + _seed;
            // Gentle sway: the water surface rocks, so the pattern drifts over the rock instead of sitting still.
            float sx = Mathf.Sin(t * _swaySpeed * 1.3f) * _swayDegrees;
            float sz = Mathf.Cos(t * _swaySpeed) * _swayDegrees;
            transform.localRotation = _baseRotation * Quaternion.Euler(sx, 0f, sz);
            _light.intensity = _baseIntensity * (1f + Mathf.Sin(t * 2.1f) * Mathf.Sin(t * 0.7f) * _flicker);
        }
    }
}
