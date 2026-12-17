using System;
using UnityEngine;

namespace SmileWeather
{
    /// <summary>
    /// One kind of weather (Clear, Rain, Storm...): what the sky, the air and the wind do while it lasts,
    /// how long it stays and which weathers may follow it. Edited in the weather settings asset.
    /// </summary>
    [Serializable]
    public sealed class SmileWeatherType
    {
        [SerializeField] private string _name = "Clear";

        [Header("Look (0 = the sunny scene as it is, 1 = as much as it gets)")]
        [Tooltip("How much of the sky the clouds cover.")]
        [SerializeField, Range(0f, 1f)] private float _clouds;
        [Tooltip("How dark and heavy it feels: dims the sun, the clouds and the picture.")]
        [SerializeField, Range(0f, 1f)] private float _gloom;
        [Tooltip("Fog between the trees.")]
        [SerializeField, Range(0f, 1f)] private float _fog;
        [Tooltip("Rain: 0.25 = drizzle, 0.6 = steady rain, 1 = downpour.")]
        [SerializeField, Range(0f, 1f)] private float _rain;
        [Tooltip("Multiplies the SmileWind strength. 1 = exactly as set in the wind settings.")]
        [SerializeField, Range(0f, 3f)] private float _wind = 1f;
        [Tooltip("Lightning strikes per minute.")]
        [SerializeField, Range(0f, 20f)] private float _lightningPerMinute;

        [Header("Timing")]
        [Tooltip("Shortest and longest stay, in real minutes.")]
        [SerializeField] private Vector2 _minutes = new Vector2(4f, 9f);
        [Tooltip("How likely this weather is picked when another one ends (relative weight).")]
        [SerializeField, Min(0f)] private float _chance = 1f;
        [Tooltip("Which weathers may come after this one. Empty = any of them.")]
        [SerializeField] private string[] _next = Array.Empty<string>();

        public SmileWeatherType() { }

        public SmileWeatherType(string name, float clouds, float gloom, float fog, float rain, float wind,
            float lightningPerMinute, float minMinutes, float maxMinutes, float chance, params string[] next)
        {
            _name = name;
            _clouds = clouds;
            _gloom = gloom;
            _fog = fog;
            _rain = rain;
            _wind = wind;
            _lightningPerMinute = lightningPerMinute;
            _minutes = new Vector2(minMinutes, maxMinutes);
            _chance = chance;
            _next = next ?? Array.Empty<string>();
        }

        public string Name => _name;
        public float Chance => _chance;
        public string[] Next => _next;
        public float MinMinutes => Mathf.Max(0.05f, Mathf.Min(_minutes.x, _minutes.y));
        public float MaxMinutes => Mathf.Max(0.05f, Mathf.Max(_minutes.x, _minutes.y));

        /// <summary>The values the weather blends between.</summary>
        public SmileWeatherState ToState()
        {
            return new SmileWeatherState
            {
                Clouds = _clouds,
                Gloom = _gloom,
                Fog = _fog,
                Rain = _rain,
                Wind = _wind,
                LightningPerMinute = _lightningPerMinute,
            };
        }
    }

    /// <summary>The weather at one moment, as plain numbers. Everything visible is driven from these.</summary>
    [Serializable]
    public struct SmileWeatherState
    {
        public float Clouds;               // 0..1 sky cover
        public float Gloom;                // 0..1 darkness of sun, clouds and picture
        public float Fog;                  // 0..1 fog thickness
        public float Rain;                 // 0..1 rain strength
        public float Wind;                 // multiplier on the SmileWind strength
        public float LightningPerMinute;   // strikes per minute
        public float Wetness;              // 0..1 how wet the ground is (builds up in rain, dries afterwards)

        /// <summary>
        /// Blend used for weather changes. Clouds roll in before the rain starts and the rain stops before
        /// the sky opens again, so each value gets its own slice of the transition.
        /// </summary>
        public static SmileWeatherState Blend(in SmileWeatherState from, in SmileWeatherState to, float t)
        {
            t = Mathf.Clamp01(t);
            SmileWeatherState s;
            s.Clouds = Early(from.Clouds, to.Clouds, t);
            s.Gloom = Early(from.Gloom, to.Gloom, t);
            s.Fog = Mathf.Lerp(from.Fog, to.Fog, Mathf.SmoothStep(0f, 1f, t));
            s.Rain = Late(from.Rain, to.Rain, t);
            s.LightningPerMinute = Late(from.LightningPerMinute, to.LightningPerMinute, t);
            s.Wind = Mathf.Lerp(from.Wind, to.Wind, Mathf.SmoothStep(0f, 1f, t));
            s.Wetness = from.Wetness;   // wetness has its own clock, see SmileWeatherRunner
            return s;
        }

        // Rises in the first 70 % of the change, falls in the last 70 %.
        private static float Early(float a, float b, float t)
        {
            float k = b >= a ? Mathf.InverseLerp(0f, 0.7f, t) : Mathf.InverseLerp(0.3f, 1f, t);
            return Mathf.Lerp(a, b, Mathf.SmoothStep(0f, 1f, k));
        }

        // Rises in the last 55 % of the change, falls in the first 50 %.
        private static float Late(float a, float b, float t)
        {
            float k = b >= a ? Mathf.InverseLerp(0.45f, 1f, t) : Mathf.InverseLerp(0f, 0.5f, t);
            return Mathf.Lerp(a, b, Mathf.SmoothStep(0f, 1f, k));
        }
    }
}
