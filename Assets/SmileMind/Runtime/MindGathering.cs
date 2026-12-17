using System.Collections.Generic;
using UnityEngine;

namespace SmileMind
{
    /// <summary>
    /// The campfire meeting. Every few days (<see cref="MindSettings.GatherEveryDays"/>) the robots walk to the nearest
    /// meeting fire (a <see cref="MindSpot"/> of kind Gathering), sit down in a ring and spend the late evening talking:
    /// that is where most friendships start, where old fights get patched up and where the stories are told.
    /// This class only keeps the timetable and gives the robots at each fire their turn to speak; the robots walk there
    /// themselves (MindRobot, action Gather) and <see cref="MindSocial"/> decides how every chat goes.
    /// One fire is looked at per frame, nothing is allocated.
    /// </summary>
    public static class MindGathering
    {
        static readonly List<MindRobot> s_seated = new List<MindRobot>(16);
        static int s_cursor;
        static bool s_forced;
        static float s_forcedUntil;

        /// <summary>Today is a meeting day and robots may set off (the far ones leave first).</summary>
        public static bool Called { get; private set; }
        /// <summary>The fires are lit: it is meeting time.</summary>
        public static bool Burning { get; private set; }
        /// <summary>The day number of the meeting that is on (or was last on); -1 before the first.</summary>
        public static int EventDay { get; private set; } = -1;

        /// <summary>A robot told a story at the fire: (the teller, somebody who listened).</summary>
        public static event System.Action<MindRobot, MindRobot> StoryTold;

        internal static void ResetStatics()
        {
            Called = Burning = false;
            EventDay = -1;
            s_cursor = 0;
            s_forced = false;
            s_seated.Clear();
            StoryTold = null;
        }

        /// <summary>True when <paramref name="day"/> is a meeting day.</summary>
        public static bool IsMeetingDay(int day, MindSettings s)
        {
            int every = s.GatherEveryDays;
            if (every <= 0) return false;
            int first = s.FirstGatherDay;
            return day >= first && (day - first) % every == 0;
        }

        /// <summary>In-game hours until the fires are lit next (0 while they burn; -1 when meetings are switched off).</summary>
        public static float HoursToNext(MindWorld w, MindSettings s)
        {
            if (w == null || s.GatherEveryDays <= 0) return -1f;
            if (Burning) return 0f;
            float lit = s.GatherStartHour - 0.75f;
            for (int d = w.Day; d < w.Day + s.GatherEveryDays + s.FirstGatherDay + 1; d++)
            {
                if (!IsMeetingDay(d, s)) continue;
                float h = (d - w.Day) * 24f + lit - w.Hour;
                if (h >= 0f) return h;
            }
            return -1f;
        }

        /// <summary>Whole days until the next meeting evening (0 = tonight).</summary>
        public static int DaysToNext(MindWorld w, MindSettings s)
        {
            if (w == null || s.GatherEveryDays <= 0) return -1;
            for (int d = w.Day; d < w.Day + s.GatherEveryDays + s.FirstGatherDay + 1; d++)
                if (IsMeetingDay(d, s) && (d > w.Day || w.Hour < s.GatherEndHour)) return d - w.Day;
            return -1;
        }

        /// <summary>Debug (monitor): hold a meeting right now, whatever the calendar says, for this many real seconds.</summary>
        public static void DebugMeetNow(float seconds)
        {
            s_forced = true;
            s_forcedUntil = Time.time + seconds;
        }

        /// <summary>Debug (monitor): end a forced meeting.</summary>
        public static void DebugEndMeeting() => s_forced = false;

        /// <summary>Called by the director every frame.</summary>
        internal static void Tick(MindWorld w, MindSettings s, float now)
        {
            if (s_forced && now >= s_forcedUntil) s_forced = false;

            bool today = IsMeetingDay(w.Day, s);
            bool called = today && w.Hour >= s.GatherCallHour && w.Hour < s.GatherEndHour;
            bool burning = today && w.Hour >= s.GatherStartHour - 0.75f && w.Hour < s.GatherEndHour;
            if (s_forced) called = burning = true;
            if (called && !Called) EventDay = s_forced && !today ? -1000 - Mathf.FloorToInt(now) : w.Day;   // a new meeting: everybody picks a fire again
            Called = called;
            Burning = burning;

            // one fire per frame: count who is there, light it or put it out, give somebody the word
            IReadOnlyList<MindSpot> spots = MindSpot.All;
            int n = spots.Count;
            if (n == 0) return;
            if (s_cursor >= n) s_cursor = 0;
            MindSpot site = spots[s_cursor++];
            if (!site || site.Kind != MindSpotKind.Gathering) return;

            if (!called)
            {
                if (site.Lit) site.SetLit(false);
                site.Seated = site.Expected = 0;
                return;
            }

            s_seated.Clear();
            int expected = 0;
            IReadOnlyList<MindRobot> robots = MindDirector.Robots;
            for (int i = 0; i < robots.Count; i++)
            {
                MindRobot r = robots[i];
                if (!r || r.GatherSite != site) continue;
                expected++;
                if (r.Seated) s_seated.Add(r);
            }
            site.Expected = expected;
            site.Seated = s_seated.Count;

            // the fire is lit at meeting time, or as soon as the first guest sits down within the last hour before
            bool lit = burning && (expected > 0 || site.Lit);
            if (lit != site.Lit)
            {
                site.SetLit(lit);
                site.NextTalkAt = now + 4f;
            }
            if (!lit || s_seated.Count < 2 || now < site.NextTalkAt) return;

            // somebody speaks. Near Alex the talk flows; far away it is only worked out now and then (bonds still change)
            bool audible = w.HasPlayer && (w.PlayerPos - site.transform.position).sqrMagnitude < s.BarkRange * s.BarkRange * 2.25f;
            site.NextTalkAt = now + (audible ? s.GatherTalkGap * Random.Range(0.8f, 1.3f) : 15f);

            int count = s_seated.Count;
            MindRobot speaker = s_seated[site.Turn++ % count];
            if (speaker.Action != MindAction.Gather) return;

            if (Random.value < 0.3f)
            {
                // a story for the whole ring; whoever sits next to the teller reacts
                MindRobot listener = s_seated[(site.Turn + Random.Range(0, count - 1)) % count];
                if (listener == speaker) listener = s_seated[(site.Turn + 1) % count];
                if (listener != speaker) StoryTold?.Invoke(speaker, listener);
                return;
            }

            // a chat with somebody at the fire: a friend most of the time, now and then that one robot it has a bone to pick with
            MindRobot partner = null;
            int best = int.MinValue;
            bool pickRival = Random.value < 0.25f;
            for (int i = 0; i < count; i++)
            {
                MindRobot o = s_seated[i];
                if (o == speaker) continue;
                int bond = MindSocial.Bond(speaker.Unit, o.Unit);
                int appeal = (pickRival ? -bond : Mathf.Abs(bond) / 2) + Random.Range(0, 60);
                if (appeal > best) { best = appeal; partner = o; }
            }
            if (partner) MindSocial.Chat(speaker, partner, true, s);
        }
    }
}
