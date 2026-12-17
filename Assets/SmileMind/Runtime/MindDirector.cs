using System.Collections.Generic;
using UnityEngine;

namespace SmileMind
{
    /// <summary>
    /// Lets the robots think in turns. Each frame it refreshes the shared <see cref="MindWorld"/> and gives a thought to
    /// just enough robots that every robot thinks once per <see cref="MindSettings.ThinkInterval"/>: 42 robots at 0.5 s
    /// is 84 thoughts a second, one or two per frame. It also keeps the things all robots share going: learning the
    /// map in the first seconds (<see cref="MindAtlas"/>), the slow healing of grudges (<see cref="MindSocial"/>) and the
    /// timetable of the campfire meetings (<see cref="MindGathering"/>).
    /// Created automatically when the first robot with a mind wakes up.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class MindDirector : MonoBehaviour
    {
        static readonly List<MindRobot> s_robots = new List<MindRobot>(64);
        static MindDirector s_director;
        static MindSettings s_settings;

        readonly MindWorld _world = new MindWorld();
        float _budget;
        int _cursor;
        bool _seeded;

        /// <summary>All robots with an enabled mind.</summary>
        public static IReadOnlyList<MindRobot> Robots => s_robots;
        /// <summary>The shared world picture (null before the director exists).</summary>
        public static MindWorld World => s_director ? s_director._world : null;

        /// <summary>The tuning asset from Resources, or built-in defaults when it doesn't exist yet.</summary>
        public static MindSettings Settings
        {
            get
            {
                if (!s_settings)
                {
                    s_settings = Resources.Load<MindSettings>(MindSettings.ResourcePath);
                    if (!s_settings)
                    {
                        s_settings = ScriptableObject.CreateInstance<MindSettings>();
                        s_settings.hideFlags = HideFlags.DontSave;
                    }
                }
                return s_settings;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()   // in case Enter Play Mode Options skip the domain reload
        {
            s_robots.Clear();
            s_director = null;
            s_settings = null;
            MindWorld.DebugForceNight = false;
            MindWorld.DebugSkipHours = 0f;
            MindRobot.ResetTalkEvents();
            MindSocial.ResetStatics();
            MindGathering.ResetStatics();
        }

        internal static void Register(MindRobot r)
        {
            if (!s_robots.Contains(r)) s_robots.Add(r);
            MindSocial.Register(r);
            if (!s_director && Application.isPlaying) s_director = new GameObject("SmileMind Director").AddComponent<MindDirector>();
        }

        internal static void Unregister(MindRobot r) => s_robots.Remove(r);

        void Awake()
        {
            if (s_director && s_director != this) { Destroy(gameObject); return; }
            s_director = this;
            _world.Refresh(Time.time, Settings);
            gameObject.AddComponent<MindTalk>();   // the robots' voices and the talk key
        }

        void OnDestroy() { if (s_director == this) s_director = null; }

        void Update()
        {
            MindSettings s = Settings;
            float now = Time.time;
            _world.Refresh(now, s);

            int n = s_robots.Count;
            if (n == 0) return;

            MindAtlas.BakeStep(s.AtlasBudgetMs, _world.WaterLevel, 30f);   // a few seconds after start, then free
            if (!_seeded && now > 1f)
            {
                _seeded = true;
                MindSocial.SeedOldTimes(s_robots);                         // old friends and old grudges from the farm
            }
            MindSocial.Drift(_world.TotalHours, s);
            MindGathering.Tick(_world, s, now);
            MindDetour.Step(1f);                                           // a stuck robot's way round a wall, a millisecond at a time

            _budget += n * Time.deltaTime / Mathf.Max(0.05f, s.ThinkInterval);
            if (_budget > n) _budget = n;   // after a long hitch: one round of thinking, not a burst of several
            while (_budget >= 1f)
            {
                _budget -= 1f;
                if (_cursor >= s_robots.Count) _cursor = 0;
                if (s_robots.Count == 0) break;
                MindRobot r = s_robots[_cursor++];
                if (r && r.isActiveAndEnabled) r.Think(_world, s);
            }
        }
    }
}
