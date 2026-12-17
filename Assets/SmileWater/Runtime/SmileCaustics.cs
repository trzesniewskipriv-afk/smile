using UnityEngine;

namespace SmileWater
{
    /// <summary>
    /// Animated caustic light patterns for the water surface and underwater pass.
    /// Cycles a flipbook of textures and drives the water shaders through globals.
    /// Port of SUIMONO's fx_causticModule.
    /// </summary>
    [ExecuteAlways] // globals must exist in Edit Mode too, or the underwater pass shows no caustics in the editor
    public class SmileCaustics : MonoBehaviour
    {
        private static readonly int TexId = Shader.PropertyToID("_SmileCausticsTex");
        private static readonly int TintId = Shader.PropertyToID("_CausticTint");
        private static readonly int StrengthId = Shader.PropertyToID("_CausticStrength");
        private static readonly int ScaleId = Shader.PropertyToID("_CausticScale");
        private static readonly int SpeedId = Shader.PropertyToID("_CausticSpeed");
        private static readonly int OnId = Shader.PropertyToID("_SmileCausticsOn");

        [SerializeField] private Texture2D[] _frames;
        [SerializeField, Min(1f)] private float _fps = 24f;
        [SerializeField] private Color _tint = Color.white;
        [SerializeField, Min(0f)] private float _strength = 1.2f;
        [SerializeField, Min(0.001f)] private float _scale = 0.25f;
        [SerializeField] private float _speed = 0.05f;

        private int _frame;
        private float _timer;

        public void SetFrames(Texture2D[] frames)
        {
            _frames = frames;
            _frame = 0;
            if (isActiveAndEnabled)
                PushSettings();
        }

        private void OnEnable()
        {
            PushSettings();
        }

        private void OnDisable()
        {
            Shader.SetGlobalFloat(OnId, 0f);
        }

        private void Update()
        {
            if (_frames == null || _frames.Length == 0)
                return;

            _timer += Application.isPlaying ? Time.deltaTime : 1f / 30f;
            float frameTime = 1f / Mathf.Max(1f, _fps);
            if (_timer >= frameTime)
            {
                _timer -= frameTime;
                _frame = (_frame + 1) % _frames.Length;
                Shader.SetGlobalTexture(TexId, _frames[_frame]);
            }
        }

        private void PushSettings()
        {
            Shader.SetGlobalColor(TintId, _tint);
            Shader.SetGlobalFloat(StrengthId, _strength);
            Shader.SetGlobalFloat(ScaleId, _scale);
            Shader.SetGlobalFloat(SpeedId, _speed);

            if (_frames != null && _frames.Length > 0)
            {
                _frame = Mathf.Clamp(_frame, 0, _frames.Length - 1);
                Shader.SetGlobalTexture(TexId, _frames[_frame]);
                Shader.SetGlobalFloat(OnId, 1f);
            }
            else
            {
                Shader.SetGlobalFloat(OnId, 0f);
            }
        }
    }
}
