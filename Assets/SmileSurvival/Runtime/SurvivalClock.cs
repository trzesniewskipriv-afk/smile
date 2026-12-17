using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SmileSurvival
{
    /// <summary>
    /// The survival clock and weather: in-game time of day and the outside air temperature (day/night swing, altitude, lakeside wind).
    /// One real minute = <see cref="timeScale"/> in-game minutes.
    /// </summary>
    public class SurvivalClock : MonoBehaviour
    {
        public static SurvivalClock Instance { get; private set; }

        [Range(0, 24)] public float hour = 9f;
        public int day = 1;
        public float timeScale = 20f;              // 1 real s = 20 game s  ->  a day lasts 72 real minutes
        [Tooltip("Stops the clock at Fixed Hour: endless daytime. Hunger, thirst etc. still tick (they count game time, not the clock).")]
        public bool alwaysDay = true;
        [Range(6, 20)] public float fixedHour = 12f;   // noon forever - the robots never have to sleep
        [Header("Weather")]
        public float dayTemperature = 17f;         // °C at 15:00
        public float nightTemperature = 4f;        // °C at 04:00
        public float lapseRatePer100m = 0.65f;     // colder higher up
        public float referenceAltitude = 40f;
        public float waterLevel = 41.3f;           // lake surface - below it the player is wet
        [Range(0, 1)] public float wind = 0.35f;

        public float GameHoursThisFrame { get; private set; }

        void Awake() => Instance = this;

        void Update()
        {
            GameHoursThisFrame = Time.deltaTime * timeScale / 3600f;
            if (alwaysDay) hour = fixedHour;       // time paused at daytime (survival needs keep running)
            else
            {
                hour += GameHoursThisFrame;
                if (hour >= 24f) { hour -= 24f; day++; }
            }
            // gusty wind follows the NatureManufacture wind zone if there is one
            var wz = FindAnyWindZone();
            if (wz != null) wind = Mathf.Clamp01(wz.windMain * 0.5f + wz.windTurbulence * 0.3f * Mathf.PerlinNoise(Time.time * 0.1f, 0f));
        }

        WindZone _wz; bool _searched;
        WindZone FindAnyWindZone() { if (!_searched) { _wz = FindAnyObjectByType<WindZone>(); _searched = true; } return _wz; }

        public float AirTemperatureAt(Vector3 p)
        {
            float t;
            if (hour >= 4f && hour <= 15f) t = Mathf.Lerp(nightTemperature, dayTemperature, 0.5f - 0.5f * Mathf.Cos((hour - 4f) / 11f * Mathf.PI));
            else { float h = hour < 4f ? hour + 24f : hour; t = Mathf.Lerp(dayTemperature, nightTemperature, 0.5f - 0.5f * Mathf.Cos((h - 15f) / 13f * Mathf.PI)); }
            t -= Mathf.Max(0f, p.y - referenceAltitude) / 100f * lapseRatePer100m;
            return t;
        }

        public string TimeText => $"Day {day}  {SmileSurvival.Options.OptionsRuntime.Clock(hour)}";
        public bool IsNight => hour < 6f || hour > 20.5f;
    }
}
