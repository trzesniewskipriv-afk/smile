using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SmileMap
{
    /// <summary>
    /// The cave dressing has ~1,900 small realtime point lights (glowing plants and crystals). HDRP walks every
    /// enabled light every frame (WorldLightManager.Collect, ~4 ms) even when it is kilometres away, so this
    /// switches the Light component off when the camera is farther than its range + <see cref="Margin"/>
    /// and back on when it comes close. Only lights under a "CaveDressing" object, and only ones this
    /// culler switched off itself are ever switched back on. Opt out: PlayerPrefs "SmileCaveLights.Disabled" = 1.
    /// </summary>
    public sealed class SmileCaveLightCuller : MonoBehaviour
    {
        public const string DisabledPrefKey = "SmileCaveLights.Disabled";
        private const float Margin = 45f;        // metres past the light's own range
        private const int PerFrame = 250;        // lights checked per frame (full sweep in ~8 frames)
        private const string RootName = "CaveDressing";

        private static SmileCaveLightCuller s_instance;

        private readonly List<Light> _lights = new List<Light>();
        private readonly List<float> _cullDistSq = new List<float>();
        private readonly HashSet<Light> _ours = new HashSet<Light>();   // lights we switched off
        private readonly HashSet<Light> _known = new HashSet<Light>();
        private int _cursor;
        private Camera _camera;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (s_instance != null || PlayerPrefs.GetInt(DisabledPrefKey, 0) == 1) return;
            var go = new GameObject("[Smile Cave Light Culler]");
            DontDestroyOnLoad(go);
            s_instance = go.AddComponent<SmileCaveLightCuller>();
        }

        private void OnEnable()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            Collect();
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            foreach (var l in _ours) if (l != null) l.enabled = true;   // undo path: everything back on
            _ours.Clear();
        }

        private void OnDestroy() { if (s_instance == this) s_instance = null; }

        private void OnSceneLoaded(Scene s, LoadSceneMode m) => Collect();

        private void Collect()
        {
            foreach (var l in FindObjectsByType<Light>(FindObjectsInactive.Include))
            {
                if (!l.enabled || l.type == LightType.Directional || _known.Contains(l)) continue;
                if (!UnderCaveDressing(l.transform)) continue;
                _known.Add(l);
                _lights.Add(l);
                float d = l.range + Margin;
                _cullDistSq.Add(d * d);
            }
        }

        private static bool UnderCaveDressing(Transform t)
        {
            for (; t != null; t = t.parent) if (t.name == RootName) return true;
            return false;
        }

        private void Update()
        {
            int count = _lights.Count;
            if (count == 0) return;
            if (_camera == null || !_camera.isActiveAndEnabled) { _camera = Camera.main; if (_camera == null) return; }
            Vector3 cam = _camera.transform.position;

            for (int n = 0; n < PerFrame && n < count; n++)
            {
                _cursor = (_cursor + 1) % count;
                Light l = _lights[_cursor];
                if (l == null) continue;
                bool far = (l.transform.position - cam).sqrMagnitude > _cullDistSq[_cursor];
                if (far)
                {
                    if (l.enabled) { l.enabled = false; _ours.Add(l); }
                }
                else if (!l.enabled && _ours.Remove(l)) l.enabled = true;
            }
        }
    }
}
