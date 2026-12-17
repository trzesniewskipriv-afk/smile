using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace SmileWeather
{
    /// <summary>
    /// Sky, light and air. Owns one global Volume (made at runtime, nothing is saved into the scene) that sits
    /// just above the scene's own sky and post volumes and nudges them: thicker clouds, thicker fog, a darker
    /// and colder picture. It also dims the sun. In clear weather every override is off and the sun is untouched,
    /// so the scene looks exactly as it was built.
    /// </summary>
    internal sealed class SmileWeatherSky : IDisposable
    {
        // Changing clouds or the sun makes HDRP redraw its sky lighting, so those two move in small steps.
        private const float SkyStepSeconds = 0.125f;

        private readonly SmileWeatherSettings _settings;
        private readonly GameObject _volumeObject;
        private readonly Volume _volume;
        private readonly VolumeProfile _profile;
        private readonly VolumetricClouds _clouds;
        private readonly Fog _fog;
        private readonly Exposure _exposure;
        private readonly ColorAdjustments _colors;
        private readonly WhiteBalance _whiteBalance;

        // What the scene itself says (read once from its global volumes).
        private float _baseCloudShape = 0.88f;
        private float _baseCloudDensity = 0.45f;
        private float _baseFogDistance = 2000f;
        private float _baseFogTop = 650f;
        private float _baseCompensation;
        private float _baseSaturation;
        private float _baseTemperature;

        private Light _sun;
        private float _sunApplied = 1f;
        private float _skyTimer;
        private float _cloudsShown = -1f;
        private float _gloomShown = -1f;

        public SmileWeatherSky(SmileWeatherSettings settings, Transform parent)
        {
            _settings = settings;
            ReadSceneBaseline(settings.VolumePriority);
            _sun = FindSun();

            _volumeObject = new GameObject("SmileWeather Volume");
            _volumeObject.transform.SetParent(parent, false);
            _profile = ScriptableObject.CreateInstance<VolumeProfile>();
            _profile.hideFlags = HideFlags.HideAndDontSave;
            _clouds = _profile.Add<VolumetricClouds>(false);
            _fog = _profile.Add<Fog>(false);
            _exposure = _profile.Add<Exposure>(false);
            _colors = _profile.Add<ColorAdjustments>(false);
            _whiteBalance = _profile.Add<WhiteBalance>(false);

            _volume = _volumeObject.AddComponent<Volume>();
            _volume.isGlobal = true;
            _volume.priority = settings.VolumePriority;
            _volume.sharedProfile = _profile;
            _volume.enabled = false;
        }

        public void Apply(in SmileWeatherState state, float dt)
        {
            float clouds = Mathf.Clamp01(state.Clouds);
            float gloom = Mathf.Clamp01(state.Gloom);
            float fog = 1f - (1f - Mathf.Clamp01(state.Fog)) * (1f - Mathf.Clamp01(state.Rain) * _settings.RainHaze);
            bool any = clouds > 0.001f || gloom > 0.001f || fog > 0.001f;
            if (_volume.priority != _settings.VolumePriority) _volume.priority = _settings.VolumePriority;
            if (_volume.enabled != any) _volume.enabled = any;

            // ---- clouds and sun: stepped --------------------------------------------------------------
            _skyTimer -= dt;
            bool skyMoved = Mathf.Abs(clouds - _cloudsShown) > 0.0005f || Mathf.Abs(gloom - _gloomShown) > 0.0005f;
            if (skyMoved && _skyTimer <= 0f)
            {
                _skyTimer = SkyStepSeconds;
                _cloudsShown = clouds;
                _gloomShown = gloom;

                bool cloudy = clouds > 0.001f || gloom > 0.001f;
                Set(_clouds.shapeFactor, cloudy, Mathf.Lerp(_baseCloudShape, Mathf.Min(_baseCloudShape, _settings.CloudShapeAtFull), clouds));
                Set(_clouds.densityMultiplier, cloudy, Mathf.Lerp(_baseCloudDensity, Mathf.Max(_baseCloudDensity, _settings.CloudDensityAtFull), Mathf.Max(gloom, clouds * 0.35f)));

                SetSun(Mathf.Lerp(1f, _settings.SunAtFullClouds, clouds) * Mathf.Lerp(1f, _settings.SunAtFullGloom, gloom));
            }

            // ---- fog and picture: every frame, they cost nothing --------------------------------------------
            bool foggy = fog > 0.001f;
            float distance = Mathf.Exp(Mathf.Lerp(Mathf.Log(_baseFogDistance), Mathf.Log(Mathf.Min(_baseFogDistance, _settings.FogDistanceAtFull)), fog));
            Set(_fog.meanFreePath, foggy, distance);
            Set(_fog.maximumHeight, state.Fog > 0.001f, Mathf.Lerp(_baseFogTop, _settings.FogTopAtFull, Mathf.Clamp01(state.Fog)));

            bool gloomy = gloom > 0.001f;
            Set(_exposure.compensation, gloomy, _baseCompensation + _settings.ExposureAtFullGloom * gloom);
            Set(_colors.saturation, gloomy, Mathf.Max(-100f, _baseSaturation + _settings.SaturationAtFullGloom * gloom));
            Set(_whiteBalance.temperature, gloomy, Mathf.Clamp(_baseTemperature + _settings.ColdAtFullGloom * gloom, -100f, 100f));
        }

        public void Dispose()
        {
            SetSun(1f);
            if (_volumeObject != null) UnityEngine.Object.Destroy(_volumeObject);
            if (_profile != null) UnityEngine.Object.Destroy(_profile);
        }

        private static void Set(VolumeParameter<float> parameter, bool on, float value)
        {
            parameter.overrideState = on;
            if (on) parameter.value = value;
        }

        // The sun's own brightness is whatever it is right now divided by what the weather did to it last time,
        // so anything else that changes the sun (a day and night clock, later) keeps working.
        private void SetSun(float multiplier)
        {
            if (_sun == null) return;
            multiplier = Mathf.Max(0.001f, multiplier);
            if (Mathf.Approximately(multiplier, _sunApplied)) return;
            _sun.intensity = _sun.intensity / _sunApplied * multiplier;
            _sunApplied = multiplier;
        }

        private static Light FindSun()
        {
            Light sun = RenderSettings.sun;
            if (sun != null && sun.isActiveAndEnabled) return sun;
            Light best = null;
            Light[] lights = UnityEngine.Object.FindObjectsByType<Light>();
            for (int i = 0; i < lights.Length; i++)
            {
                Light light = lights[i];
                if (light.type != LightType.Directional || !light.isActiveAndEnabled) continue;
                if (best == null || light.intensity > best.intensity) best = light;
            }
            return best;
        }

        // Reads the values the scene's global volumes (below our priority) set, the highest priority winning.
        private void ReadSceneBaseline(float ownPriority)
        {
            Volume[] volumes = UnityEngine.Object.FindObjectsByType<Volume>();
            Array.Sort(volumes, (a, b) => a.priority.CompareTo(b.priority));
            for (int i = 0; i < volumes.Length; i++)
            {
                Volume volume = volumes[i];
                if (!volume.isGlobal || !volume.isActiveAndEnabled || volume.priority >= ownPriority || volume.weight < 0.999f) continue;
                VolumeProfile profile = volume.sharedProfile;
                if (profile == null) continue;

                if (profile.TryGet(out VolumetricClouds clouds) && clouds.active)
                {
                    if (clouds.shapeFactor.overrideState) _baseCloudShape = clouds.shapeFactor.value;
                    if (clouds.densityMultiplier.overrideState) _baseCloudDensity = clouds.densityMultiplier.value;
                }
                if (profile.TryGet(out Fog fog) && fog.active)
                {
                    if (fog.meanFreePath.overrideState) _baseFogDistance = Mathf.Max(1f, fog.meanFreePath.value);
                    if (fog.maximumHeight.overrideState) _baseFogTop = fog.maximumHeight.value;
                }
                if (profile.TryGet(out Exposure exposure) && exposure.active && exposure.compensation.overrideState)
                    _baseCompensation = exposure.compensation.value;
                if (profile.TryGet(out ColorAdjustments colors) && colors.active && colors.saturation.overrideState)
                    _baseSaturation = colors.saturation.value;
                if (profile.TryGet(out WhiteBalance whiteBalance) && whiteBalance.active && whiteBalance.temperature.overrideState)
                    _baseTemperature = whiteBalance.temperature.value;
            }
        }
    }
}
