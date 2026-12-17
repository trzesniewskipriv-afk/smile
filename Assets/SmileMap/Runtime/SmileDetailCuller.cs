using System.Collections.Generic;
using SmileCharacter;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.HighDefinition;

namespace SmileMap
{
    /// <summary>
    /// Map-wide "only work on what is near you" switch. Starts by itself in any scene with terrain, changes nothing
    /// in the scene file (everything is undone when Play Mode stops), and does three jobs:
    ///  1. Small objects stop drawing when they are too far away to matter. The distance grows with the object's
    ///     size, so a bucket goes at ~60 m and a car at ~300 m, while buildings, rocks and anything over
    ///     _maxObjectSize always stay. Uses Renderer.forceRenderingOff, so it never fights scripts that use
    ///     Renderer.enabled (doors, held items, flickering lamps).
    ///  2. Looping particle effects (fires, smoke, mist, sparks) are paused and hidden when far away.
    ///  3. Realtime lamps fade out and drop their shadows past a sensible distance (HDRP fade distances).
    /// Work is spread over frames (a slice of objects per frame), so the culler itself costs a fraction of a ms.
    /// F6 switches it off and on in Play Mode, so you can compare FPS with the F3 overlay.
    /// </summary>
    [DefaultExecutionOrder(-500)]
    public sealed class SmileDetailCuller : MonoBehaviour
    {
        [Header("Small objects")]
        [Tooltip("Hide distance = object size x this (metres). 60 means a 1 m object hides at 60 m.")]
        [SerializeField] private float _sizeFactor = 60f;
        [SerializeField] private float _minDistance = 45f;
        [SerializeField] private float _maxDistance = 650f;
        [Tooltip("Objects bigger than this (metres) are never hidden: buildings, cliffs, bridges.")]
        [SerializeField] private float _maxObjectSize = 18f;
        [SerializeField] private int _renderersPerFrame = 3000;

        [Header("Particles")]
        [SerializeField] private float _particleMinDistance = 90f;
        [SerializeField] private float _particleMaxDistance = 600f;
        [Tooltip("Particle hide distance = effect size x this")]
        [SerializeField] private float _particleSizeFactor = 15f;
        [SerializeField] private int _particlesPerFrame = 200;

        [Header("Lights")]
        [Tooltip("Lamps fade out at their range x this (but never closer than the minimum)")]
        [SerializeField] private float _lightFadeFactor = 6f;
        [SerializeField] private float _lightFadeMin = 120f;
        [Tooltip("Lamp shadows fade out at this distance")]
        [SerializeField] private float _shadowFadeDistance = 50f;

        private const string DisabledPref = "SmileCull.Disabled";

        private struct Item
        {
            public Renderer Rend;
            public Transform Tr;      // only for objects that can move (under a Rigidbody); otherwise null
            public Vector3 Pos;       // fixed centre for objects that never move
            public float HideSqr, ShowSqr;
            public bool Hidden;
        }

        private struct Fx
        {
            public ParticleSystem Ps;
            public ParticleSystemRenderer[] Rends;
            public Transform Tr;
            public float HideSqr, ShowSqr;
            public bool Hidden;
        }

        private readonly List<Item> _items = new List<Item>(16384);
        private readonly List<Fx> _fx = new List<Fx>(2048);
        private int _itemCursor, _fxCursor;
        private Camera _cam;
        private bool _on = true;
        private float _toastUntil;
        private string _toast;
        private int _lightsTuned;

        public static SmileDetailCuller Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (Instance != null) return;   // F6 state is remembered in PlayerPrefs; the culler still loads so F6 can switch it back on
            if (Terrain.activeTerrains.Length == 0) return;   // only the open-world map needs it
            var go = new GameObject("[Smile Detail Culler]");
            Instance = go.AddComponent<SmileDetailCuller>();
        }

        private async void Start()
        {
            useGUILayout = false;
            // Give spawners (robots, animals, loot) a moment to finish before the one-off scan.
            try { await Awaitable.WaitForSecondsAsync(2f, destroyCancellationToken); }
            catch (System.OperationCanceledException) { return; }
            Scan();
        }

        private void OnDestroy()
        {
            SetAllVisible();
            if (Instance == this) Instance = null;
        }

        private void Scan()
        {
            float t0 = Time.realtimeSinceStartup;

            // ---- small mesh renderers
            int skipped = 0;
            foreach (var r in FindObjectsByType<MeshRenderer>())
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy || r.forceRenderingOff) continue;
                if (r.GetComponentInParent<PlayerController>() != null || r.GetComponentInParent<Animator>() != null) { skipped++; continue; }
                var b = r.bounds;
                float size = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                if (size > _maxObjectSize || size <= 0f) { skipped++; continue; }
                float show = Mathf.Clamp(size * _sizeFactor, _minDistance, _maxDistance);
                float hide = show * 1.08f;   // small gap so objects on the edge don't flicker
                var rb = r.GetComponentInParent<Rigidbody>();
                _items.Add(new Item
                {
                    Rend = r,
                    Tr = rb != null ? r.transform : null,
                    Pos = b.center,
                    ShowSqr = show * show,
                    HideSqr = hide * hide
                });
            }

            // ---- looping particle effects (top-level systems only; children follow their parent)
            foreach (var ps in FindObjectsByType<ParticleSystem>())
            {
                if (!ps.gameObject.activeInHierarchy || !ps.main.loop) continue;
                var parent = ps.transform.parent;
                if (parent != null && parent.GetComponentInParent<ParticleSystem>() != null) continue;
                if (ps.GetComponentInParent<PlayerController>() != null) continue;
                var rends = ps.GetComponentsInChildren<ParticleSystemRenderer>(true);
                float size = 1f;
                foreach (var pr in rends) { var s = pr.bounds.size; size = Mathf.Max(size, Mathf.Max(s.x, Mathf.Max(s.y, s.z))); }
                float show = Mathf.Clamp(size * _particleSizeFactor, _particleMinDistance, _particleMaxDistance);
                float hide = show * 1.08f;
                _fx.Add(new Fx { Ps = ps, Rends = rends, Tr = ps.transform, ShowSqr = show * show, HideSqr = hide * hide });
            }

            // ---- realtime lamps: let HDRP fade them (and their shadows) out with distance. Play Mode only, not saved.
            foreach (var l in FindObjectsByType<Light>())
            {
                if (l.type == LightType.Directional || l.lightmapBakeType == LightmapBakeType.Baked) continue;
                if (!l.TryGetComponent(out HDAdditionalLightData hd)) continue;
                float fade = Mathf.Max(_lightFadeMin, l.range * _lightFadeFactor);
                if (hd.fadeDistance > fade) hd.fadeDistance = fade;
                if (l.shadows != LightShadows.None && hd.shadowFadeDistance > _shadowFadeDistance) hd.shadowFadeDistance = _shadowFadeDistance;
                _lightsTuned++;
            }

            _on = PlayerPrefs.GetInt(DisabledPref, 0) != 1;
            Debug.Log($"[SmileDetailCuller] watching {_items.Count} small objects ({skipped} big/animated left alone), " +
                      $"{_fx.Count} looping effects, {_lightsTuned} lamps. Scan took {(Time.realtimeSinceStartup - t0) * 1000f:0} ms. F6 toggles.");
        }

        private void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.f6Key.wasPressedThisFrame) Toggle();
            if (!_on) return;

            if (_cam == null || !_cam.isActiveAndEnabled) _cam = Camera.main;
            if (_cam == null) return;
            Vector3 p = _cam.transform.position;

            int n = Mathf.Min(_renderersPerFrame, _items.Count);
            for (int k = 0; k < n; k++)
            {
                if (++_itemCursor >= _items.Count) _itemCursor = 0;
                var it = _items[_itemCursor];
                if (it.Rend == null) continue;
                Vector3 c = it.Tr != null ? it.Tr.position : it.Pos;
                float d = (c - p).sqrMagnitude;
                bool hide = it.Hidden ? d > it.ShowSqr : d > it.HideSqr;
                if (hide == it.Hidden) continue;
                it.Hidden = hide;
                it.Rend.forceRenderingOff = hide;
                _items[_itemCursor] = it;
            }

            n = Mathf.Min(_particlesPerFrame, _fx.Count);
            for (int k = 0; k < n; k++)
            {
                if (++_fxCursor >= _fx.Count) _fxCursor = 0;
                var f = _fx[_fxCursor];
                if (f.Ps == null) continue;
                float d = (f.Tr.position - p).sqrMagnitude;
                bool hide = f.Hidden ? d > f.ShowSqr : d > f.HideSqr;
                if (hide == f.Hidden) continue;
                if (hide && !f.Ps.isPlaying) continue;   // something else stopped it; leave it alone
                f.Hidden = hide;
                SetFx(f, hide);
                _fx[_fxCursor] = f;
            }
        }

        private static void SetFx(Fx f, bool hide)
        {
            foreach (var r in f.Rends) if (r != null) r.forceRenderingOff = hide;
            if (hide) f.Ps.Pause(true);
            else if (f.Ps.isPaused) f.Ps.Play(true);   // only resume what we paused
        }

        /// <summary>True while the culler is hiding far details (F6 flips it).</summary>
        public bool IsOn => _on;

        /// <summary>How many small objects and effects are hidden right now, for the diagnostics and tests.</summary>
        public string Status
        {
            get
            {
                int hiddenItems = 0, hiddenFx = 0;
                for (int i = 0; i < _items.Count; i++) if (_items[i].Hidden) hiddenItems++;
                for (int i = 0; i < _fx.Count; i++) if (_fx[i].Hidden) hiddenFx++;
                return $"{(_on ? "on" : "off")}: hiding {hiddenItems}/{_items.Count} small objects, {hiddenFx}/{_fx.Count} effects, {_lightsTuned} lamps tuned";
            }
        }

        public void SetOn(bool on)
        {
            if (on != _on) Toggle();
        }

        private void Toggle()
        {
            _on = !_on;
            PlayerPrefs.SetInt(DisabledPref, _on ? 0 : 1);
            if (!_on) SetAllVisible();
            _toast = _on ? "Detail culler ON (far small things hidden)" : "Detail culler OFF (everything drawn)";
            _toastUntil = Time.unscaledTime + 2.5f;
        }

        private void SetAllVisible()
        {
            for (int i = 0; i < _items.Count; i++)
            {
                var it = _items[i];
                if (!it.Hidden) continue;
                if (it.Rend != null) it.Rend.forceRenderingOff = false;
                it.Hidden = false;
                _items[i] = it;
            }
            for (int i = 0; i < _fx.Count; i++)
            {
                var f = _fx[i];
                if (!f.Hidden) continue;
                if (f.Ps != null) SetFx(f, false);
                f.Hidden = false;
                _fx[i] = f;
            }
        }

        private void OnGUI()
        {
            if (Time.unscaledTime > _toastUntil) return;
            GUI.Label(new Rect(Screen.width * 0.5f - 160f, 40f, 320f, 24f), _toast);
        }
    }
}
