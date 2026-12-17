using System;
using UnityEngine;

namespace SmileWeather
{
    /// <summary>
    /// Makes the wind follow the weather. SmileWind (the tree wind) gets a strength multiplier and a slowly
    /// wandering heading; the scene's WindZone is scaled the same way, so grass and the "Wind %" on the HUD agree.
    /// Everything is put back when the weather stops.
    /// </summary>
    internal sealed class SmileWeatherWind : IDisposable
    {
        private const string WindSettingsResource = "SmileWindSettings";
        private const float MaxHeadingSwing = 35f;      // degrees left and right of the heading in the wind settings
        private const float MaxWindZoneMain = 1.3f;     // keeps third party grass from lying flat

        private readonly SmileWind.SmileWindSettings _windSettings;
        private readonly WindZone _windZone;
        private float _windZoneApplied = 1f;
        private float _clock;

        public SmileWeatherWind()
        {
            _windSettings = Resources.Load<SmileWind.SmileWindSettings>(WindSettingsResource);
            _clock = UnityEngine.Random.value * 100f;

            WindZone[] zones = UnityEngine.Object.FindObjectsByType<WindZone>();
            for (int i = 0; i < zones.Length; i++)
            {
                if (zones[i].mode != WindZoneMode.Directional || !zones[i].gameObject.activeInHierarchy) continue;
                _windZone = zones[i];
                break;
            }
        }

        public void Apply(in SmileWeatherState state, float dt)
        {
            float scale = Mathf.Max(0f, state.Wind);

            // The heading only wanders when there is weather; a clear day keeps the heading from the wind settings.
            _clock += dt;
            float unsettled = Mathf.Clamp01(Mathf.Max(state.Clouds, state.Rain));
            float swing = (Mathf.PerlinNoise(_clock * 0.02f, 3.7f) - 0.5f) * 2f * MaxHeadingSwing * unsettled;

            if (_windSettings != null) _windSettings.SetWeather(scale, swing);
            SetWindZone(scale);
        }

        public void Dispose()
        {
            if (_windSettings != null) _windSettings.ClearWeather();
            SetWindZone(1f);
        }

        private void SetWindZone(float scale)
        {
            if (_windZone == null) return;
            float own = _windZone.windMain / _windZoneApplied;           // what the scene set, without the weather
            float wanted = own > 0.0001f ? Mathf.Min(scale, Mathf.Max(1f, MaxWindZoneMain / own)) : 1f;
            wanted = Mathf.Max(0.01f, wanted);
            if (Mathf.Approximately(wanted, _windZoneApplied)) return;
            _windZone.windMain = own * wanted;
            _windZoneApplied = wanted;
        }
    }
}
