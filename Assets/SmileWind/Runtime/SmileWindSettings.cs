using UnityEngine;

namespace SmileWind
{
    /// <summary>
    /// The wind dials for the whole map. One asset lives at Assets/SmileWind/Resources/SmileWindSettings.asset;
    /// change the values there (also while playing) and every tree on a Smile/Wind shader follows.
    /// </summary>
    [CreateAssetMenu(fileName = "SmileWindSettings", menuName = "Smile/Wind Settings")]
    public sealed class SmileWindSettings : ScriptableObject
    {
        [Header("Wind")]
        [Tooltip("Master switch. Off = trees stand perfectly still.")]
        [SerializeField] private bool _windOn = true;
        [Tooltip("0 = calm, 0.5 = breeze, 1 = strong wind, 1.5 = storm.")]
        [SerializeField, Range(0f, 1.5f)] private float _strength = 0.5f;
        [Tooltip("Compass direction the wind blows towards: 0 = +Z (north), 90 = +X (east).")]
        [SerializeField, Range(0f, 360f)] private float _headingDegrees = 55f;
        [Tooltip("How fast everything sways. 1 = natural.")]
        [SerializeField, Range(0.25f, 2f)] private float _tempo = 1f;

        [Header("Gusts (waves of stronger wind that roll across the map)")]
        [Tooltip("0 = steady wind, 1 = clear lulls and gusts.")]
        [SerializeField, Range(0f, 1f)] private float _gustAmount = 0.8f;
        [Tooltip("Distance between two gust fronts, in metres.")]
        [SerializeField, Range(30f, 400f)] private float _gustWavelength = 140f;
        [Tooltip("How fast the gust fronts travel, in metres per second.")]
        [SerializeField, Range(0f, 30f)] private float _gustSpeed = 9f;

        [Header("How far things move at strength 1 (metres)")]
        [Tooltip("Lean and sway of the whole tree. 0.025 moves the top of a 25 m pine about half a metre.")]
        [SerializeField, Range(0f, 0.08f)] private float _trunkSway = 0.025f;
        [Tooltip("Bobbing of the branches, growing with their reach from the trunk.")]
        [SerializeField, Range(0f, 0.08f)] private float _branchSway = 0.025f;
        [Tooltip("Quick small flutter of leaf and needle tips.")]
        [SerializeField, Range(0f, 0.05f)] private float _leafFlutter = 0.012f;

        [Header("Distance (keeps far trees cheap)")]
        [Tooltip("Trees closer than this get the full wind.")]
        [SerializeField, Min(0f)] private float _fadeStart = 70f;
        [Tooltip("Over this many metres past Fade Start the wind fades to nothing; trees beyond stand still.")]
        [SerializeField, Min(1f)] private float _fadeLength = 60f;

        // ---- weather hook (Assets/SmileWeather) ----------------------------------------------------------
        // Runtime only, never saved into the asset: while the game runs the weather scales the strength set
        // above and turns the heading a little. Without weather the scale is 1 and the offset is 0.
        [System.NonSerialized] private float _weatherStrengthScale = 1f;
        [System.NonSerialized] private float _weatherHeadingOffset;

        /// <summary>Called by the weather: strength multiplier (1 = as set in this asset) and heading offset in degrees.</summary>
        public void SetWeather(float strengthScale, float headingOffsetDegrees)
        {
            _weatherStrengthScale = Mathf.Max(0f, strengthScale);
            _weatherHeadingOffset = headingOffsetDegrees;
        }

        /// <summary>Back to exactly what the asset says.</summary>
        public void ClearWeather()
        {
            _weatherStrengthScale = 1f;
            _weatherHeadingOffset = 0f;
        }

        public bool WindOn => _windOn;
        /// <summary>Strength after the weather: what the shaders get. Capped at 1.5, the top of the shader's range.</summary>
        public float Strength => Mathf.Min(_strength * _weatherStrengthScale, 1.5f);
        /// <summary>Strength as set in the asset, before the weather.</summary>
        public float BaseStrength => _strength;
        public float HeadingDegrees => Mathf.Repeat(_headingDegrees + _weatherHeadingOffset, 360f);
        public float Tempo => _tempo;
        public float GustAmount => _gustAmount;
        public float GustWavelength => _gustWavelength;
        public float GustSpeed => _gustSpeed;
        public float TrunkSway => _trunkSway;
        public float BranchSway => _branchSway;
        public float LeafFlutter => _leafFlutter;
        public float FadeStart => _fadeStart;
        public float FadeLength => _fadeLength;
    }
}
