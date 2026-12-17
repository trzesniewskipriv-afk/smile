using UnityEngine;

namespace SmileWeather
{
    /// <summary>
    /// All weather dials in one place. One asset lives at Assets/SmileWeather/Resources/SmileWeatherSettings.asset
    /// (Tools > Smile Weather > Create or Repair Settings). Values can be changed while the game runs.
    /// "Clear" with every look value at 0 leaves the scene exactly as it was built: the weather only ever
    /// moves away from the scene's own sky, fog and sun, and moves back.
    /// </summary>
    [CreateAssetMenu(fileName = "SmileWeatherSettings", menuName = "Smile/Weather Settings")]
    public sealed class SmileWeatherSettings : ScriptableObject
    {
        public const string ResourceName = "SmileWeatherSettings";

        [Header("Weathers")]
        [SerializeField] private SmileWeatherType[] _types = DefaultTypes();
        [Tooltip("The weather the game starts with.")]
        [SerializeField] private string _startWeather = "Clear";
        [Tooltip("On = the weather changes by itself. Off = it only changes when asked (F2, menu, story scripts).")]
        [SerializeField] private bool _autoChange = true;
        [Tooltip("Seconds one weather takes to turn into the next.")]
        [SerializeField, Range(5f, 300f)] private float _transitionSeconds = 70f;
        [Tooltip("F2 jumps to the next weather while playing (handy for testing).")]
        [SerializeField] private bool _debugKey = true;
        [Tooltip("Seconds a weather change takes when F2 or the menu asks for it.")]
        [SerializeField, Range(1f, 60f)] private float _debugTransitionSeconds = 8f;

        [Header("Sky and light at full strength")]
        [Tooltip("Priority of the weather Volume. Must stay above the scene's sky and post volumes and below local ones (caves, lab).")]
        [SerializeField] private float _volumePriority = 5f;
        [Tooltip("Cloud 'shape factor' at Clouds = 1. Lower = more sky covered. The scene value is used at Clouds = 0.")]
        [SerializeField, Range(0.2f, 0.9f)] private float _cloudShapeAtFull = 0.42f;
        [Tooltip("Cloud density at Gloom = 1. Higher = heavier, darker clouds.")]
        [SerializeField, Range(0.2f, 1f)] private float _cloudDensityAtFull = 0.7f;
        [Tooltip("How much of the sun's brightness is left at Gloom = 1.")]
        [SerializeField, Range(0.01f, 1f)] private float _sunAtFullGloom = 0.1f;
        [Tooltip("How much of the sun's brightness is left under a full cloud cover with no gloom.")]
        [SerializeField, Range(0.05f, 1f)] private float _sunAtFullClouds = 0.55f;
        [Tooltip("Exposure change (EV) at Gloom = 1. Negative = darker picture.")]
        [SerializeField, Range(-3f, 0f)] private float _exposureAtFullGloom = -1.1f;
        [Tooltip("Saturation change at Gloom = 1.")]
        [SerializeField, Range(-60f, 0f)] private float _saturationAtFullGloom = -22f;
        [Tooltip("White balance change at Gloom = 1. Negative = colder, bluer.")]
        [SerializeField, Range(-40f, 0f)] private float _coldAtFullGloom = -16f;

        [Header("Fog at full strength")]
        [Tooltip("How far you can see (metres) at Fog = 1. The scene value is used at Fog = 0.")]
        [SerializeField, Range(10f, 500f)] private float _fogDistanceAtFull = 55f;
        [Tooltip("Top of the fog layer (metres above sea level) at Fog = 1.")]
        [SerializeField, Range(50f, 1000f)] private float _fogTopAtFull = 260f;
        [Tooltip("How much haze rain adds by itself (as Fog amount) at Rain = 1.")]
        [SerializeField, Range(0f, 1f)] private float _rainHaze = 0.5f;

        [Header("Rain")]
        [Tooltip("The rain, flash and lightning material (Assets/SmileWeather/Materials/SmileWeatherRain.mat).")]
        [SerializeField] private Material _rainMaterial;
        [Tooltip("How fast heavy rain falls, metres per second.")]
        [SerializeField, Range(3f, 15f)] private float _rainSpeed = 9.5f;
        [Tooltip("Length of a streak in heavy rain, metres.")]
        [SerializeField, Range(0.1f, 1.5f)] private float _streakLength = 0.35f;
        [Tooltip("Width of a streak, millimetres.")]
        [SerializeField, Range(2f, 40f)] private float _streakWidthMm = 9f;
        [Tooltip("How bright the streaks are compared with the scene (1 = about twice the average brightness).")]
        [SerializeField, Range(0.1f, 3f)] private float _rainBrightness = 1f;
        [Tooltip("How see-through the streaks are. Higher = denser looking rain.")]
        [SerializeField, Range(0.05f, 1f)] private float _rainOpacity = 0.3f;
        [Tooltip("How far the wind pushes the rain sideways (metres per second at wind strength 1).")]
        [SerializeField, Range(0f, 12f)] private float _rainWindPush = 3.5f;
        [Tooltip("What blocks rain from above. Roofs, rocks and terrain do; trees do not.")]
        [SerializeField] private LayerMask _coverLayers = ~((1 << 1) | (1 << 2) | (1 << 4) | (1 << 5));

        [Header("Wet ground")]
        [Tooltip("The wet-ground material (Assets/SmileWeather/Materials/SmileWeatherWet.mat).")]
        [SerializeField] private Material _wetMaterial;
        [Tooltip("Seconds of downpour until the ground is fully wet.")]
        [SerializeField, Range(5f, 300f)] private float _wetSeconds = 40f;
        [Tooltip("Seconds until wet ground is dry again after the rain.")]
        [SerializeField, Range(10f, 1200f)] private float _drySeconds = 240f;
        [Tooltip("How much darker fully wet ground gets (0 = no change).")]
        [SerializeField, Range(0f, 0.8f)] private float _wetDarkening = 0.38f;
        [Tooltip("Strength of the wet shine (sky reflection).")]
        [SerializeField, Range(0f, 2f)] private float _wetShine = 1f;
        [Tooltip("How much of the flat ground turns into puddles when soaked.")]
        [SerializeField, Range(0f, 1f)] private float _puddles = 0.45f;

        [Header("Lightning")]
        [Tooltip("How strongly a flash lights up the picture.")]
        [SerializeField, Range(0f, 4f)] private float _flashStrength = 1.2f;
        [Tooltip("Brightness of the bolt itself.")]
        [SerializeField, Range(0f, 200f)] private float _boltBrightness = 60f;
        [Tooltip("Nearest and farthest strike, metres.")]
        [SerializeField] private Vector2 _strikeDistance = new Vector2(350f, 3200f);

        [Header("Sound")]
        [Tooltip("Looping rain sound.")]
        [SerializeField] private AudioClip _rainLoop;
        [Tooltip("Looping sound for the downpour layer.")]
        [SerializeField] private AudioClip _rainHeavyLoop;
        [Tooltip("Looping wind sound, gets louder with the wind.")]
        [SerializeField] private AudioClip _windLoop;
        [Tooltip("Thunder sounds, one is picked per strike.")]
        [SerializeField] private AudioClip[] _thunder = new AudioClip[0];
        [SerializeField, Range(0f, 1f)] private float _rainVolume = 0.55f;
        [SerializeField, Range(0f, 1f)] private float _windVolume = 0.5f;
        [SerializeField, Range(0f, 1f)] private float _thunderVolume = 0.9f;

        public SmileWeatherType[] Types => _types;
        public string StartWeather => _startWeather;
        public bool AutoChange => _autoChange;
        public float TransitionSeconds => _transitionSeconds;
        public bool DebugKey => _debugKey;
        public float DebugTransitionSeconds => _debugTransitionSeconds;

        public float VolumePriority => _volumePriority;
        public float CloudShapeAtFull => _cloudShapeAtFull;
        public float CloudDensityAtFull => _cloudDensityAtFull;
        public float SunAtFullGloom => _sunAtFullGloom;
        public float SunAtFullClouds => _sunAtFullClouds;
        public float ExposureAtFullGloom => _exposureAtFullGloom;
        public float SaturationAtFullGloom => _saturationAtFullGloom;
        public float ColdAtFullGloom => _coldAtFullGloom;

        public float FogDistanceAtFull => _fogDistanceAtFull;
        public float FogTopAtFull => _fogTopAtFull;
        public float RainHaze => _rainHaze;

        public Material RainMaterial => _rainMaterial;
        public float RainSpeed => _rainSpeed;
        public float StreakLength => _streakLength;
        public float StreakWidth => _streakWidthMm * 0.001f;
        public float RainBrightness => _rainBrightness;
        public float RainOpacity => _rainOpacity;
        public float RainWindPush => _rainWindPush;
        public LayerMask CoverLayers => _coverLayers;

        public Material WetMaterial => _wetMaterial;
        public float WetSeconds => _wetSeconds;
        public float DrySeconds => _drySeconds;
        public float WetDarkening => _wetDarkening;
        public float WetShine => _wetShine;
        public float Puddles => _puddles;

        public float FlashStrength => _flashStrength;
        public float BoltBrightness => _boltBrightness;
        public Vector2 StrikeDistance => _strikeDistance;

        public AudioClip RainLoop => _rainLoop;
        public AudioClip RainHeavyLoop => _rainHeavyLoop;
        public AudioClip WindLoop => _windLoop;
        public AudioClip[] Thunder => _thunder;
        public float RainVolume => _rainVolume;
        public float WindVolume => _windVolume;
        public float ThunderVolume => _thunderVolume;

        /// <summary>Index of the weather with this name (case ignored), or -1.</summary>
        public int IndexOf(string weatherName)
        {
            if (_types == null || string.IsNullOrEmpty(weatherName)) return -1;
            for (int i = 0; i < _types.Length; i++)
                if (_types[i] != null && string.Equals(_types[i].Name, weatherName, System.StringComparison.OrdinalIgnoreCase))
                    return i;
            return -1;
        }

#if UNITY_EDITOR
        /// <summary>Editor only: lets the setup menu plug the generated materials and sounds into the asset.</summary>
        public void EditorAssign(Material rain, Material wet, AudioClip rainLoop, AudioClip rainHeavyLoop, AudioClip windLoop, AudioClip[] thunder)
        {
            if (rain != null) _rainMaterial = rain;
            if (wet != null) _wetMaterial = wet;
            if (rainLoop != null && _rainLoop == null) _rainLoop = rainLoop;
            if (rainHeavyLoop != null && _rainHeavyLoop == null) _rainHeavyLoop = rainHeavyLoop;
            if (windLoop != null && _windLoop == null) _windLoop = windLoop;
            if (thunder != null && thunder.Length > 0 && (_thunder == null || _thunder.Length == 0)) _thunder = thunder;
        }
#endif

        // The six weathers the game ships with. Names are what F2, the menu and story scripts use.
        //                         name        clouds gloom  fog   rain  wind  bolts  min  max chance  may be followed by
        private static SmileWeatherType[] DefaultTypes()
        {
            return new[]
            {
                new SmileWeatherType("Clear",    0.00f, 0.00f, 0.00f, 0.00f, 1.0f, 0f,  5f, 10f, 3.0f, "Cloudy", "Mist"),
                new SmileWeatherType("Cloudy",   0.45f, 0.12f, 0.05f, 0.00f, 1.2f, 0f,  4f,  8f, 3.0f, "Clear", "Overcast", "Mist"),
                new SmileWeatherType("Overcast", 0.85f, 0.45f, 0.20f, 0.00f, 1.4f, 0f,  3f,  6f, 2.0f, "Cloudy", "Rain", "Mist"),
                new SmileWeatherType("Mist",     0.35f, 0.25f, 1.00f, 0.00f, 0.4f, 0f,  3f,  6f, 1.5f, "Clear", "Cloudy"),
                new SmileWeatherType("Rain",     0.95f, 0.60f, 0.40f, 0.60f, 1.7f, 0f,  4f,  8f, 2.5f, "Overcast", "Storm", "Cloudy"),
                new SmileWeatherType("Storm",    1.00f, 0.90f, 0.45f, 1.00f, 2.8f, 6f,  3f,  6f, 2.0f, "Rain"),
            };
        }
    }
}
