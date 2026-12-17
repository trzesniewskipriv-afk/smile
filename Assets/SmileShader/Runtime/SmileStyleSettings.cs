using UnityEngine;

namespace SmileShader
{
    // The look of the game in one asset: Assets/SmileShader/Resources/SmileStyleSettings.asset.
    // Its presence switches the style on in Play Mode. All-zero values are neutral (HDRP's own look).
    [CreateAssetMenu(fileName = "SmileStyleSettings", menuName = "Smile/Style Settings")]
    public class SmileStyleSettings : ScriptableObject
    {
        [Header("Surfaces")]
        [SerializeField, Range(0f, 1f)] private float _extraBump = 0.4f;
        [SerializeField, Min(0f)] private float _bumpFadeStart = 25f;
        [SerializeField, Min(0.01f)] private float _bumpFadeLength = 60f;
        [SerializeField, Range(0f, 1f)] private float _crevice = 0.35f;
        [SerializeField, Range(0f, 1f)] private float _aoDeepen = 0.5f;
        [SerializeField, Range(0f, 1f)] private float _shimmerGuard = 1f;

        [Header("Colour")]
        [SerializeField] private Color _tint = Color.white;
        [SerializeField, Range(-1f, 1f)] private float _saturation = 0.15f;

        [Header("Neon and rim")]
        [SerializeField, Min(0f)] private float _neonBoost = 0.5f;
        [SerializeField, Range(-1f, 1f)] private float _neonSaturation = 0.3f;
        [SerializeField, Range(0f, 1f)] private float _palettePull = 0f;
        [SerializeField] private Color _palette0 = new Color(1f, 0.1f, 0.6f);
        [SerializeField] private Color _palette1 = new Color(0.1f, 0.9f, 1f);
        [SerializeField] private Color _palette2 = new Color(0.6f, 0.3f, 1f);
        [SerializeField, Range(0f, 2f)] private float _rimStrength = 0.6f;
        [SerializeField] private Color _rimColor = new Color(0.2f, 0.9f, 1f);
        [SerializeField, Min(0.01f)] private float _rimSharpness = 3f;

        [Header("Rain")]
        [SerializeField, Range(0f, 1f)] private float _wetSmoothness = 0.9f;
        [SerializeField, Range(0f, 1f)] private float _wetBumpFlatten = 0.6f;
        [SerializeField, Range(0f, 1f)] private float _wallWetness = 0.3f;
        [SerializeField, Range(0f, 1f)] private float _wetResponse = 1f;

        [Header("Screen pass")]
        [SerializeField] private Shader _screenShader;
        [SerializeField, Range(0f, 1f)] private float _sharpen = 0.35f;
        [SerializeField, Range(0f, 1f)] private float _shadowDepth = 0.25f;
        [SerializeField, Range(0f, 1f)] private float _shadowPivot = 0.5f;
        [SerializeField] private Color _shadowTint = Color.white;
        [SerializeField] private bool _dither = true;

        [Header("Camera and light")]
        [SerializeField, Range(-1f, 0f)] private float _mipBias = -0.3f;
        [SerializeField, Range(0f, 2f)] private float _indirectDiffuse = 0.7f;

        private static readonly int SurfaceId = Shader.PropertyToID("_SmileSurface");
        private static readonly int SurfaceFadeId = Shader.PropertyToID("_SmileSurfaceFade");
        private static readonly int AlbedoId = Shader.PropertyToID("_SmileAlbedo");
        private static readonly int NeonId = Shader.PropertyToID("_SmileNeon");
        private static readonly int RimId = Shader.PropertyToID("_SmileRim");
        private static readonly int Palette0Id = Shader.PropertyToID("_SmilePalette0");
        private static readonly int Palette1Id = Shader.PropertyToID("_SmilePalette1");
        private static readonly int Palette2Id = Shader.PropertyToID("_SmilePalette2");
        private static readonly int WetId = Shader.PropertyToID("_SmileWetResponse");
        private static readonly int ScreenId = Shader.PropertyToID("_SmileScreen");
        private static readonly int ShadowTintId = Shader.PropertyToID("_SmileShadowTint");

        public Shader ScreenShader => _screenShader;
        public float MipBias => _mipBias;
        public float IndirectDiffuse => _indirectDiffuse;

        // Pushes every style value to the shaders as globals. Weather owns _SmileWeather, so it is not touched here.
        public void ApplyGlobals()
        {
            Vector3 tint = new Vector3(_tint.r, _tint.g, _tint.b) - Vector3.one;
            Vector3 shadow = new Vector3(_shadowTint.r, _shadowTint.g, _shadowTint.b) - Vector3.one;

            Shader.SetGlobalVector(SurfaceId, new Vector4(_extraBump, _crevice, _aoDeepen, _shimmerGuard));
            Shader.SetGlobalVector(SurfaceFadeId, new Vector4(_bumpFadeStart, 1f / _bumpFadeLength, 0f, 0f));
            Shader.SetGlobalVector(AlbedoId, new Vector4(tint.x, tint.y, tint.z, _saturation));
            Shader.SetGlobalVector(NeonId, new Vector4(_neonBoost, _neonSaturation, _palettePull, _rimStrength));
            Shader.SetGlobalVector(RimId, new Vector4(_rimColor.r, _rimColor.g, _rimColor.b, _rimSharpness));
            Shader.SetGlobalVector(Palette0Id, new Vector4(_palette0.r, _palette0.g, _palette0.b, 1f));
            Shader.SetGlobalVector(Palette1Id, new Vector4(_palette1.r, _palette1.g, _palette1.b, 1f));
            Shader.SetGlobalVector(Palette2Id, new Vector4(_palette2.r, _palette2.g, _palette2.b, 1f));
            Shader.SetGlobalVector(WetId, new Vector4(_wetSmoothness, _wetBumpFlatten, _wallWetness, _wetResponse));
            Shader.SetGlobalVector(ScreenId, new Vector4(_sharpen, _shadowDepth, _shadowPivot, _dither ? 1f : 0f));
            Shader.SetGlobalVector(ShadowTintId, new Vector4(shadow.x, shadow.y, shadow.z, 0f));
        }
    }
}
