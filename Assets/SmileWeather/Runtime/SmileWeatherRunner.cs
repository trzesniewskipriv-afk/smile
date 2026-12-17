using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace SmileWeather
{
    /// <summary>
    /// The weather itself. Starts on its own in any scene that has a terrain (no scene setup needed), blends from
    /// one weather to the next and hands the current numbers to the parts that show them: sky, wind, rain,
    /// lightning, wet ground and sound.
    ///
    /// Story and gameplay code: <c>SmileWeatherRunner.Active?.SetWeather("Storm")</c>, or listen to
    /// <see cref="WeatherChanged"/>. Shaders: global <c>_SmileWeather</c> = (rain, wetness, gloom, clouds), all 0..1.
    /// </summary>
    [DefaultExecutionOrder(-360)]   // just before SmileWind (-350), so the wind of this frame already knows the weather
    [AddComponentMenu("")]
    public sealed class SmileWeatherRunner : MonoBehaviour
    {
        private static readonly int WeatherId = Shader.PropertyToID("_SmileWeather");
        private static readonly int UnderwaterId = Shader.PropertyToID("_SmileWaterUnderwater");

        /// <summary>The running weather, or null (menus, scenes without terrain).</summary>
        public static SmileWeatherRunner Active { get; private set; }

        /// <summary>Raised when a new weather starts to roll in. The argument is its name.</summary>
        public event Action<string> WeatherChanged;

        [SerializeField] private SmileWeatherSettings _settings;

        private SmileWeatherState _from;
        private SmileWeatherState _to;
        private SmileWeatherState _state;
        private int _targetIndex = -1;
        private float _transitionSeconds = 1f;
        private float _transition = 1f;
        private float _holdSeconds;
        private float _wetness;
        private float _shelter;
        private Camera _camera;
        private System.Random _random;

        private SmileWeatherSky _sky;
        private SmileWeatherWind _wind;
        private SmileWeatherCover _cover;
        private SmileWeatherRain _rain;
        private SmileWeatherLightning _lightning;
        private SmileWeatherAudio _audio;
        private SmileWeatherOverlayPass _overlayPass;
        private SmileWeatherWetPass _wetPass;

        /// <summary>Name of the weather that is here or rolling in.</summary>
        public string CurrentWeather => _targetIndex >= 0 ? _settings.Types[_targetIndex].Name : string.Empty;
        /// <summary>The weather right now, as numbers (already blended).</summary>
        public SmileWeatherState State => _state;
        /// <summary>0 = the camera stands in the open, 1 = it is under a roof or in a cave.</summary>
        public float Shelter => _shelter;
        /// <summary>True while one weather is still turning into the next.</summary>
        public bool Changing => _transition < 1f;
        public SmileWeatherSettings Settings => _settings;
        /// <summary>How much a lightning flash lights the world right now (0 = none). Handy for scares and reactions.</summary>
        public float LightningFlash => _lightning != null ? _lightning.Flash : 0f;
        /// <summary>True while a lightning bolt is in the sky.</summary>
        public bool LightningBoltVisible => _lightning != null && _lightning.BoltVisible;

        internal Camera Camera => _camera;
        internal SmileWeatherRain Rain => _rain;
        internal SmileWeatherLightning Lightning => _lightning;
        internal bool CameraUnderwater { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Active = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            TryStart();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => TryStart();

        private static void TryStart()
        {
            if (Active != null) return;
            if (Terrain.activeTerrain == null) return;      // menus and test rooms have no weather
            if (Resources.Load<SmileWeatherSettings>(SmileWeatherSettings.ResourceName) == null) return;
            new GameObject("SmileWeather").AddComponent<SmileWeatherRunner>();
        }

        private void OnEnable()
        {
            if (Active != null && Active != this)
            {
                enabled = false;
                return;
            }
            if (_settings == null) _settings = Resources.Load<SmileWeatherSettings>(SmileWeatherSettings.ResourceName);
            if (_settings == null || _settings.Types == null || _settings.Types.Length == 0)
            {
                enabled = false;
                return;
            }

            Active = this;
            _random = new System.Random(Environment.TickCount);

            _sky = new SmileWeatherSky(_settings, transform);
            _wind = new SmileWeatherWind();
            _cover = new SmileWeatherCover(_settings);
            _rain = new SmileWeatherRain(_settings);
            _lightning = new SmileWeatherLightning(_settings, _random);
            _audio = new SmileWeatherAudio(_settings, transform);
            _lightning.Struck += _audio.Thunder;

            _overlayPass = new SmileWeatherOverlayPass(this);
            _wetPass = new SmileWeatherWetPass(this);
            _overlayPass.Register();
            _wetPass.Register();

            int start = _settings.IndexOf(_settings.StartWeather);
            if (start < 0) start = 0;
            _targetIndex = start;
            _to = _settings.Types[start].ToState();
            _from = _to;
            _state = _to;
            _transition = 1f;
            _wetness = _to.Rain > 0.05f ? 1f : 0f;
            _holdSeconds = HoldSecondsFor(start);
        }

        private void OnDisable()
        {
            if (Active != this) return;
            Active = null;

            _overlayPass?.Unregister();
            _wetPass?.Unregister();
            _overlayPass = null;
            _wetPass = null;

            if (_lightning != null && _audio != null) _lightning.Struck -= _audio.Thunder;
            _audio?.Dispose();
            _lightning?.Dispose();
            _rain?.Dispose();
            _cover?.Dispose();
            _wind?.Dispose();
            _sky?.Dispose();
            _audio = null;
            _lightning = null;
            _rain = null;
            _cover = null;
            _wind = null;
            _sky = null;

            Shader.SetGlobalVector(WeatherId, Vector4.zero);
        }

        /// <summary>
        /// Starts the change to the weather with this name. Returns false when there is no such weather.
        /// transitionSeconds below 0 = the normal change time from the settings; holdMinutes below 0 = a random stay
        /// inside the range of that weather.
        /// </summary>
        public bool SetWeather(string weatherName, float transitionSeconds = -1f, float holdMinutes = -1f)
        {
            if (!isActiveAndEnabled) return false;
            int index = _settings.IndexOf(weatherName);
            if (index < 0) return false;
            StartChange(index, transitionSeconds < 0f ? _settings.TransitionSeconds : transitionSeconds);
            if (holdMinutes >= 0f) _holdSeconds = holdMinutes * 60f;
            return true;
        }

        /// <summary>Jumps to the next weather in the list (what F2 does).</summary>
        public string NextWeather()
        {
            if (!isActiveAndEnabled) return string.Empty;
            int index = (_targetIndex + 1) % _settings.Types.Length;
            StartChange(index, _settings.DebugTransitionSeconds);
            return _settings.Types[index].Name;
        }

        private void StartChange(int index, float seconds)
        {
            _from = _state;
            _to = _settings.Types[index].ToState();
            _targetIndex = index;
            _transitionSeconds = Mathf.Max(0.01f, seconds);
            _transition = 0f;
            _holdSeconds = HoldSecondsFor(index);
            WeatherChanged?.Invoke(_settings.Types[index].Name);
        }

        private float HoldSecondsFor(int index)
        {
            SmileWeatherType type = _settings.Types[index];
            return Mathf.Lerp(type.MinMinutes, type.MaxMinutes, (float)_random.NextDouble()) * 60f;
        }

        // Picks what comes after the current weather: one of its "next" names, weighted by their chance.
        private int PickNext()
        {
            SmileWeatherType[] types = _settings.Types;
            string[] next = types[_targetIndex].Next;
            float total = 0f;
            for (int i = 0; i < types.Length; i++)
                if (i != _targetIndex && Allowed(next, types[i].Name)) total += types[i].Chance;
            if (total <= 0f) return (_targetIndex + 1) % types.Length;

            float pick = (float)_random.NextDouble() * total;
            int last = _targetIndex;
            for (int i = 0; i < types.Length; i++)
            {
                if (i == _targetIndex || !Allowed(next, types[i].Name)) continue;
                last = i;
                pick -= types[i].Chance;
                if (pick <= 0f) return i;
            }
            return last;
        }

        private static bool Allowed(string[] next, string weatherName)
        {
            if (next == null || next.Length == 0) return true;
            for (int i = 0; i < next.Length; i++)
                if (string.Equals(next[i], weatherName, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private void Update()
        {
            float dt = Time.deltaTime;

            if (_settings.DebugKey)
            {
                Keyboard keyboard = Keyboard.current;
                if (keyboard != null && keyboard.f2Key.wasPressedThisFrame)
                {
                    string weatherName = NextWeather();
                    SmileSurvival.UI.SurvivalUI ui = SmileSurvival.UI.SurvivalUI.Instance;
                    if (ui != null) ui.Toast("Weather: " + weatherName);
                }
            }

            // ---- the weather clock ------------------------------------------------------------------------
            if (_transition < 1f)
            {
                _transition = Mathf.Min(1f, _transition + dt / _transitionSeconds);
                _state = SmileWeatherState.Blend(_from, _to, _transition);
            }
            else
            {
                _state = _to;
                if (_settings.AutoChange)
                {
                    _holdSeconds -= dt;
                    if (_holdSeconds <= 0f) StartChange(PickNext(), _settings.TransitionSeconds);
                }
            }

            // Wet ground: soaks while it rains, dries slowly afterwards.
            if (_state.Rain > 0.03f) _wetness += dt * Mathf.Lerp(0.35f, 1f, _state.Rain) / _settings.WetSeconds;
            else _wetness -= dt / _settings.DrySeconds;
            _wetness = Mathf.Clamp01(_wetness);
            _state.Wetness = _wetness;

            // ---- everything that shows it -----------------------------------------------------------------
            if (_camera == null || !_camera.isActiveAndEnabled) _camera = Camera.main;
            Vector3 cameraPosition = _camera != null ? _camera.transform.position : Vector3.zero;
            CameraUnderwater = Shader.GetGlobalFloat(UnderwaterId) > 0.5f;

            bool wetWorld = _state.Rain > 0.001f || _wetness > 0.001f;
            _cover.Tick(_camera != null && wetWorld, cameraPosition);
            _shelter = Mathf.MoveTowards(_shelter, wetWorld ? _cover.ShelterAt(cameraPosition) : 0f, dt * 2f);

            _wind.Apply(_state, dt);
            _lightning.Tick(_state, _camera, _shelter, dt);
            _sky.Apply(_state, dt);
            _rain.Apply(_state, _camera, _lightning.Flash, dt);
            _audio.Tick(_state, _camera, _shelter, CameraUnderwater, dt);

            Shader.SetGlobalVector(WeatherId, new Vector4(_state.Rain, _wetness, _state.Gloom, _state.Clouds));
        }
    }
}
