using SmileCharacter;
using SmileSurvival;
using UnityEngine;

namespace SmileMind
{
    /// <summary>
    /// The shared picture of the world all robots think with, refreshed once a frame by the director:
    /// where Alex is and how much noise he makes, time of day, where the sun is, and the robots' own calendar.
    /// One instance, no allocations.
    /// </summary>
    public sealed class MindWorld
    {
        /// <summary>Debug: robots behave as if it were night (set from the SmileMind monitor). Doesn't touch the real clock.</summary>
        public static bool DebugForceNight;
        /// <summary>Debug: in-game hours to add to the robots' calendar on the next frame (monitor buttons).</summary>
        public static float DebugSkipHours;

        public float Now { get; private set; }
        public bool HasPlayer { get; private set; }
        public Transform Player { get; private set; }
        public Vector3 PlayerPos { get; private set; }
        public Vector3 PlayerForward { get; private set; }
        public Vector3 PlayerRight { get; private set; }
        /// <summary>Radius (m) within which Alex can be heard right now; 0 while he stands still.</summary>
        public float PlayerNoise { get; private set; }
        public bool PlayerSprinting { get; private set; }
        public bool IsNight { get; private set; }
        /// <summary>Sunlight strength 0..1 (0 at night).</summary>
        public float Sun { get; private set; }
        /// <summary>Flat direction towards the sun (east in the morning, west in the evening).</summary>
        public Vector3 SunDir { get; private set; }
        public float WaterLevel { get; private set; } = 40.4f;
        /// <summary>Cosine of half the sight cone, for a cheap dot-product test.</summary>
        public float CosHalfSight { get; private set; }

        // ---- the robots' calendar. It follows the survival clock while that runs. While the clock is frozen
        // ("always day"), it keeps counting by itself at the same speed, so days still pass for the robots:
        // friendships change, and every few days there is an evening to meet at the fire.
        /// <summary>Day number, starting at 1.</summary>
        public int Day { get; private set; } = 1;
        /// <summary>Hour of the robots' day, 0..24.</summary>
        public float Hour { get; private set; } = 12f;
        /// <summary>In-game hours since day 1, 00:00.</summary>
        public float TotalHours { get; private set; } = 12f;
        /// <summary>In-game hours that pass per real second (20x time = 1/180).</summary>
        public float HoursPerSecond { get; private set; } = 20f / 3600f;

        PlayerController _pc;

        /// <summary>Alex's controller (null when there is no player), e.g. to check he isn't busy or in a menu.</summary>
        public PlayerController Controller => HasPlayer ? _pc : null;
        float _nextPlayerSearch;
        double _ownHours = -1.0;   // the calendar's own count while the clock is frozen
        float _offset;             // debug skips

        /// <summary>Puts the calendar at an exact point (loading a save).</summary>
        public void SetCalendar(float totalHours)
        {
            _ownHours = totalHours;
            _offset = 0f;
            Apply(totalHours);
        }

        void Apply(float total)
        {
            TotalHours = Mathf.Max(0f, total);
            Day = Mathf.FloorToInt(TotalHours / 24f) + 1;
            Hour = TotalHours - (Day - 1) * 24f;
        }

        public void Refresh(float now, MindSettings s)
        {
            Now = now;
            CosHalfSight = Mathf.Cos(s.SightAngle * 0.5f * Mathf.Deg2Rad);

            if (!_pc && now >= _nextPlayerSearch)
            {
                _nextPlayerSearch = now + 2f;
                _pc = Object.FindAnyObjectByType<PlayerController>();
            }
            HasPlayer = _pc && _pc.isActiveAndEnabled;
            if (HasPlayer)
            {
                Transform p = _pc.transform;
                Player = p;
                PlayerPos = p.position;
                Vector3 f = p.forward; f.y = 0f;
                PlayerForward = f.sqrMagnitude > 0.001f ? f.normalized : Vector3.forward;
                PlayerRight = new Vector3(PlayerForward.z, 0f, -PlayerForward.x);
                float v = _pc.CurrentSpeed;
                PlayerSprinting = _pc.IsSprinting;
                if (v < 0.2f) PlayerNoise = 0f;
                else if (_pc.IsCrouching) PlayerNoise = s.HearCrouch;
                else if (_pc.IsSprinting) PlayerNoise = s.HearSprint;
                else if (v > 3f) PlayerNoise = s.HearRun;
                else PlayerNoise = s.HearWalk;
            }
            else { Player = null; PlayerNoise = 0f; PlayerSprinting = false; }

            var clock = SurvivalClock.Instance;
            float hour = clock ? clock.hour : 12f;
            WaterLevel = clock ? clock.waterLevel - 0.9f : 40.4f;   // the clock's lake level is a bit above the robots' wading limit
            IsNight = DebugForceNight || (clock && clock.IsNight);
            // sunrise 6:00, sunset 20:30, strongest at ~13:00
            Sun = IsNight ? 0f : Mathf.Clamp01(Mathf.Sin(Mathf.InverseLerp(6f, 20.5f, hour) * Mathf.PI) * 1.3f);
            float az = 90f + Mathf.InverseLerp(6f, 20.5f, hour) * 180f;   // east -> south -> west
            SunDir = Quaternion.Euler(0f, az, 0f) * Vector3.forward;

            // the calendar
            float scale = clock ? clock.timeScale : 20f;
            HoursPerSecond = scale / 3600f;
            if (DebugSkipHours != 0f) { _offset += DebugSkipHours; DebugSkipHours = 0f; }
            if (clock && !clock.alwaysDay)
            {
                _ownHours = (clock.day - 1) * 24.0 + clock.hour;   // the real clock is running: follow it
            }
            else
            {
                if (_ownHours < 0.0) _ownHours = clock ? (clock.day - 1) * 24.0 + clock.hour : 12.0;
                _ownHours += Time.deltaTime * HoursPerSecond;
            }
            Apply((float)_ownHours + _offset);
        }
    }
}
