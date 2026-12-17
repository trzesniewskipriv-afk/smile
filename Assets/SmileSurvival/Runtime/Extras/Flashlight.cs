using SmileSurvival.Options;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

namespace SmileSurvival
{
    /// <summary>
    /// Alex's flashlight. Press "Flashlight on/off" (Y by default, rebindable in Options > Controls) while a
    /// flashlight (any item with the "light" tool tag) is anywhere in the backpack or pockets.
    /// The beam sits at chest height and points where the camera looks. Shadows are off to keep caves cheap.
    /// Adds itself to the player when a level loads, so no scene setup is needed.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Flashlight : MonoBehaviour
    {
        private const string ToolTag = "light";

        [SerializeField] private float _intensity = 1400f;
        [SerializeField] private float _range = 45f;
        [SerializeField] private float _spotAngle = 62f;
        [SerializeField] private Color _color = new Color(1f, 0.95f, 0.86f);

        private Light _light;
        private bool _on;
        private Camera _cam;

        public bool IsOn => _on;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            Ensure();
        }

        private static void OnSceneLoaded(Scene s, LoadSceneMode m) => Ensure();

        private static void Ensure()
        {
            var inv = PlayerInventory.Instance;
            if (inv == null) inv = FindAnyObjectByType<PlayerInventory>();
            if (inv == null || inv.GetComponent<Flashlight>() != null) return;
            inv.gameObject.AddComponent<Flashlight>();
        }

        private void Update()
        {
            var inv = PlayerInventory.Instance;
            if (SmileInput.Down("flashlight"))
            {
                if (_on) Set(false);
                else if (inv != null && inv.HasTool(ToolTag)) Set(true);
                else Toast("No flashlight in your backpack. The dark wins this round.");
            }
            // dropped, traded or broken: the beam goes with it
            if (_on && (inv == null || !inv.HasTool(ToolTag))) Set(false);
        }

        private void LateUpdate()
        {
            if (_on) Follow();
        }

        private void Set(bool on)
        {
            _on = on;
            if (on && _light == null) Build();
            if (_light != null) _light.enabled = on;
            if (on) { Follow(); Hints.Show("flashlight_on", "Flashlight on. Press it again to save the batteries. (They're imaginary, but still.)"); }
        }

        private void Build()
        {
            var go = new GameObject("Flashlight Beam");
            go.transform.SetParent(transform, false);
            _light = go.AddComponent<Light>();
            if (go.GetComponent<HDAdditionalLightData>() == null) go.AddComponent<HDAdditionalLightData>();
            _light.type = LightType.Spot;
            _light.spotAngle = _spotAngle;
            _light.innerSpotAngle = _spotAngle * 0.45f;
            _light.range = _range;
            _light.color = _color;
            _light.intensity = _intensity;
            _light.shadows = LightShadows.None;
        }

        private void Follow()
        {
            if (_light == null) return;
            if (_cam == null || !_cam.isActiveAndEnabled) _cam = Camera.main;
            Vector3 look = _cam != null ? _cam.transform.forward : transform.forward;
            Vector3 flat = look; flat.y = 0f;
            if (flat.sqrMagnitude < 0.001f) flat = transform.forward;
            var t = _light.transform;
            t.position = transform.position + Vector3.up * 1.45f + flat.normalized * 0.35f;
            t.rotation = Quaternion.LookRotation(look, Vector3.up);
        }

        private static void Toast(string text)
        {
            var ui = UI.SurvivalUI.Instance;
            if (ui != null) ui.Toast(text);
        }
    }
}
