using System.Collections.Generic;
using UnityEngine;

namespace SmileMap
{
    /// <summary>
    /// Switches the lights under this object off when the camera is far away and back on when it comes near.
    /// Only touches lights that were enabled at start, so lights you switched off yourself stay off.
    /// Checks a handful of lights per frame, so it costs basically nothing.
    /// </summary>
    public class LightDistanceCuller : MonoBehaviour
    {
        [Tooltip("Extra metres beyond each light's own range before it turns off")] public float margin = 25f;
        [Tooltip("Lights checked per frame")] public int perFrame = 8;

        readonly List<Light> lights = new List<Light>();
        int cursor;
        Transform cam;

        void TryFindCamera()
        {
            var c = Camera.main;
            if (c) cam = c.transform;
        }

        void Start()
        {
            foreach (var l in GetComponentsInChildren<Light>(true))
                if (l.enabled && l.type != LightType.Directional) lights.Add(l);
        }

        void Update()
        {
            if (cam == null) TryFindCamera(); if (cam == null) return;
            if (lights.Count == 0) return;
            var p = cam.position;
            for (int n = 0; n < perFrame && n < lights.Count; n++)
            {
                cursor = (cursor + 1) % lights.Count;
                var l = lights[cursor];
                if (!l) continue;
                float r = l.type == LightType.Point || l.type == LightType.Spot ? l.range : 40f;
                float max = r + margin;
                bool near = (l.transform.position - p).sqrMagnitude < max * max;
                if (l.enabled != near) l.enabled = near;
            }
        }
    }
}
