using System.Collections.Generic;
using UnityEngine;

namespace SmileMind
{
    /// <summary>How a chat between two robots went.</summary>
    public enum MindChat
    {
        Small,          // strangers or acquaintances: small talk
        Friendly,       // two friends having a good time
        BecameFriends,  // "we're friends now"
        Bicker,         // a small disagreement
        FellOut,        // friends no more: a proper fight
        Insult,         // two rivals trading insults
        MadeUp          // rivals bury the hatchet
    }

    /// <summary>What two robots are to each other, read from their bond.</summary>
    public enum MindTie { Rival, Cold, Stranger, Friendly, Friend, BestFriend }

    /// <summary>
    /// Who likes whom. Every pair of robots shares one "bond" from -100 (sworn rivals) to +100 (best friends); it starts
    /// at 0 (strangers), except for a few old friendships and grudges from their days at the scientist's farm.
    /// Bonds change when two robots chat (a visit, or the campfire meeting):
    ///  - strangers drift towards friends or rivals depending on how well their characters fit and on their mood,
    ///  - friends slowly build up tension, and one bad day it ends in a fight: rivals,
    ///  - rivals avoid each other and trade insults, but grudges fade with time; once it has cooled down, one good chat
    ///    (easiest at the campfire) and they make up: friends again.
    /// Three small byte tables for all pairs (about 12 KB in total), no allocations while the game runs.
    /// </summary>
    public static class MindSocial
    {
        public const int Max = 64;            // highest unit number + 1
        public const int FriendAt = 40;       // bond from which two robots are friends
        public const int BestFriendAt = 75;
        public const int RivalAt = -40;       // bond below which they are rivals

        const byte Met = 1, WereFriends = 2, Grudge = 4;

        static readonly sbyte[] s_bond = new sbyte[Max * Max];
        static readonly byte[] s_tension = new byte[Max * Max];
        static readonly byte[] s_flags = new byte[Max * Max];
        static readonly float[] s_forgive = new float[Max];   // per unit: how quickly it lets go of a grudge
        static float s_driftHours = float.NaN;
        static bool s_seeded;

        // how well two characters get on, -2..2. Order = MindArchetype: Nervous, Chatty, Explorer, Loyal, Grumpy, Dreamer
        static readonly sbyte[] Fit =
        {
             1,  0, -1,  2, -1,  1,
             0,  1,  1,  1, -2,  0,
            -1,  1,  2,  0,  0,  1,
             2,  1,  0,  1,  0,  0,
            -1, -2,  0,  0,  1, -1,
             1,  0,  1,  0, -1,  2
        };

        /// <summary>Two robots talked: (who started, the other one, how it went, at the campfire meeting?).</summary>
        public static event System.Action<MindRobot, MindRobot, MindChat, bool> Chatted;

        internal static void ResetStatics()
        {
            System.Array.Clear(s_bond, 0, s_bond.Length);
            System.Array.Clear(s_tension, 0, s_tension.Length);
            System.Array.Clear(s_flags, 0, s_flags.Length);
            for (int i = 0; i < Max; i++) s_forgive[i] = 1f;
            s_driftHours = float.NaN;
            s_seeded = false;
            Chatted = null;
        }

        static bool Ok(int a, int b) => a > 0 && b > 0 && a < Max && b < Max && a != b;
        static int Idx(int a, int b) => a < b ? a * Max + b : b * Max + a;   // one cell per pair

        /// <summary>The bond between two units, -100..100 (0 for strangers).</summary>
        public static int Bond(int a, int b) => Ok(a, b) ? s_bond[Idx(a, b)] : 0;
        public static int Bond(MindRobot a, MindRobot b) => a && b ? Bond(a.Unit, b.Unit) : 0;
        /// <summary>True once two units have talked at least once (or knew each other from the farm).</summary>
        public static bool HaveMet(int a, int b) => Ok(a, b) && (s_flags[Idx(a, b)] & Met) != 0;

        public static MindTie TieOf(int bond, bool met) =>
            bond <= RivalAt ? MindTie.Rival : bond < -10 ? MindTie.Cold : bond >= BestFriendAt ? MindTie.BestFriend
            : bond >= FriendAt ? MindTie.Friend : bond > 10 ? MindTie.Friendly : met ? MindTie.Friendly : MindTie.Stranger;

        /// <summary>Debug / saves: sets a bond directly.</summary>
        public static void SetBond(int a, int b, int bond)
        {
            if (!Ok(a, b)) return;
            int i = Idx(a, b);
            s_bond[i] = (sbyte)Mathf.Clamp(bond, -100, 100);
            s_flags[i] |= Met;
            if (bond >= FriendAt) s_flags[i] |= WereFriends;
            if (bond <= RivalAt) s_flags[i] |= Grudge;
        }

        /// <summary>A robot's mind woke up: note how quickly this character forgives.</summary>
        internal static void Register(MindRobot r)
        {
            int u = r.Unit;
            if (u <= 0 || u >= Max) return;
            MindArchetype a = r.Personality.archetype;
            s_forgive[u] = a == MindArchetype.Grumpy ? 0.5f : a == MindArchetype.Dreamer || a == MindArchetype.Chatty ? 1.3f : 1f;
        }

        /// <summary>
        /// Once, when the game starts fresh: every robot remembers an old friend from the farm, and every third one
        /// an old rival. That gives them somebody to walk across the map for (and somebody to avoid).
        /// </summary>
        internal static void SeedOldTimes(IReadOnlyList<MindRobot> robots)
        {
            if (s_seeded) return;
            s_seeded = true;
            int n = robots.Count;
            if (n < 3) return;
            for (int i = 0; i < n; i++)
            {
                MindRobot r = robots[i];
                if (!r) continue;
                uint h = Hash((uint)r.Unit * 2654435761u + 17u);
                MindRobot friend = robots[(int)(h % (uint)n)];
                if (friend && friend != r && Bond(r, friend) == 0) SetBond(r.Unit, friend.Unit, 45 + (int)((h >> 8) % 35u));
                if ((h >> 16) % 3u == 0u)
                {
                    MindRobot rival = robots[(int)((h >> 20) % (uint)n)];
                    if (rival && rival != r && Bond(r, rival) == 0) SetBond(r.Unit, rival.Unit, -(45 + (int)((h >> 4) % 30u)));
                }
            }
            // the two who live at the farm share a yard: of course they're friends
            if (Bond(41, 42) == 0) SetBond(41, 42, 70);
        }

        static uint Hash(uint x) { x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16; return x; }

        /// <summary>
        /// Two robots talk. Works out how it went from their characters, their mood and what they are to each other,
        /// changes the bond and tells whoever listens (<see cref="Chatted"/>). <paramref name="campfire"/>: the evening
        /// meeting, where everybody is in a better mood and making up comes easier.
        /// </summary>
        public static MindChat Chat(MindRobot a, MindRobot b, bool campfire, MindSettings s)
        {
            if (!a || !b || !Ok(a.Unit, b.Unit)) return MindChat.Small;
            int i = Idx(a.Unit, b.Unit);
            int bond = s_bond[i];
            byte fl = s_flags[i];
            MindNeeds na = a.Needs, nb = b.Needs;
            MindPersonality pa = a.Personality, pb = b.Personality;

            // chemistry of this one chat: character fit, a lot of luck, and the mood they're both in
            float chem = Fit[(int)pa.archetype * 6 + (int)pb.archetype] * 0.12f
                         + Random.Range(-0.5f, 0.5f)
                         + (pa.sociability + pb.sociability - 1f) * 0.15f
                         - Mathf.Max(na.rust, nb.rust) * 0.25f                              // rusty = cranky
                         - (na.battery < 0.2f || nb.battery < 0.2f ? 0.15f : 0f)            // so is hungry
                         - (Mathf.Abs(na.trust - nb.trust) > 0.35f ? 0.15f : 0f)            // they disagree about the human
                         + (campfire ? 0.2f : 0f);

            MindChat result;
            if (bond >= FriendAt)
            {
                // friends: every chat adds a little friction; when it boils over on a bad day, they fall out
                int tension = s_tension[i] + (campfire ? Random.Range(0, 8) : Random.Range(8, 24)) + (chem < -0.2f ? 20 : 0);
                if (tension >= 100 && chem < 0.15f)
                {
                    bond = -Random.Range(48, 80);
                    tension = 0;
                    fl |= Grudge;
                    result = MindChat.FellOut;
                }
                else
                {
                    bond += chem > -0.1f ? Random.Range(2, 7) : -Random.Range(1, 6);
                    result = chem > -0.2f ? MindChat.Friendly : MindChat.Bicker;
                }
                s_tension[i] = (byte)Mathf.Min(tension, 250);
            }
            else if (bond <= RivalAt)
            {
                // rivals: it takes a very good moment (or a campfire) to make up while the grudge is still fresh
                if (chem > (campfire ? 0.3f : 0.55f)) { bond = Random.Range(12, 30); fl &= unchecked((byte)~Grudge); result = MindChat.MadeUp; }
                else { bond -= Random.Range(0, 4); result = MindChat.Insult; }
            }
            else if ((fl & Grudge) != 0)
            {
                // the grudge has cooled down: one decent chat and it's forgiven
                if (chem > (campfire ? -0.15f : 0.05f)) { bond = Random.Range(15, 35); fl &= unchecked((byte)~Grudge); result = MindChat.MadeUp; }
                else { bond += Mathf.RoundToInt(chem * 25f); result = bond <= RivalAt ? MindChat.Insult : MindChat.Bicker; }
            }
            else
            {
                // strangers and acquaintances: drift one way or the other
                bond += Mathf.RoundToInt(chem * (campfire ? 18f : 30f));
                if (bond >= FriendAt) { result = MindChat.BecameFriends; s_tension[i] = 0; }
                else if (bond <= RivalAt) { fl |= Grudge; result = MindChat.FellOut; }
                else result = chem < -0.2f ? MindChat.Bicker : MindChat.Small;
            }

            if (bond >= FriendAt) fl |= WereFriends;
            s_bond[i] = (sbyte)Mathf.Clamp(bond, -100, 100);
            s_flags[i] = (byte)(fl | Met);

            // gossip: friends pull each other's opinion of Alex together, a fight pushes them apart
            float g = s.Gossip;
            if (g > 0f)
            {
                float push = result == MindChat.Friendly || result == MindChat.BecameFriends || result == MindChat.MadeUp ? g
                    : result == MindChat.Small ? g * 0.4f : result == MindChat.FellOut ? -g : 0f;
                if (push != 0f)
                {
                    float diff = nb.trust - na.trust;
                    a.Gossiped(diff * push);
                    b.Gossiped(-diff * push);
                }
            }

            a.RememberChat(b.Unit, result);
            b.RememberChat(a.Unit, result);
            Chatted?.Invoke(a, b, result, campfire);
            return result;
        }

        /// <summary>
        /// Time heals: once per in-game hour grudges fade a little towards zero and the friction between friends eases.
        /// One pass over the pair table (about 2,000 pairs), called by the director.
        /// </summary>
        internal static void Drift(float totalHours, MindSettings s)
        {
            if (float.IsNaN(s_driftHours) || totalHours < s_driftHours) { s_driftHours = totalHours; return; }
            float dh = totalHours - s_driftHours;
            if (dh < 1f) return;
            s_driftHours = totalHours;
            dh = Mathf.Min(dh, 72f);
            float forgive = s.ForgivePerHour * dh;
            int ease = Mathf.RoundToInt(3f * dh);
            for (int a = 1; a < Max; a++)
            {
                for (int b = a + 1; b < Max; b++)
                {
                    int i = a * Max + b;
                    int bond = s_bond[i];
                    if (bond < 0)
                    {
                        float f = forgive * Mathf.Min(s_forgive[a], s_forgive[b]);
                        int step = Mathf.Max(1, Mathf.RoundToInt(f));
                        s_bond[i] = (sbyte)Mathf.Min(0, bond + step);
                    }
                    int t = s_tension[i];
                    if (t > 0) s_tension[i] = (byte)Mathf.Max(0, t - ease);
                }
            }
        }

        /// <summary>The robot this one likes best (bond at least <paramref name="minBond"/>), or null.</summary>
        public static MindRobot BestFriendOf(MindRobot r, IReadOnlyList<MindRobot> robots, int minBond, out int bond)
        {
            MindRobot best = null;
            bond = minBond - 1;
            for (int i = 0; i < robots.Count; i++)
            {
                MindRobot o = robots[i];
                if (!o || o == r) continue;
                int v = Bond(r.Unit, o.Unit);
                if (v > bond) { bond = v; best = o; }
            }
            return best;
        }

        /// <summary>The robot this one can't stand most (a rival), or null.</summary>
        public static MindRobot WorstRivalOf(MindRobot r, IReadOnlyList<MindRobot> robots, out int bond)
        {
            MindRobot worst = null;
            bond = RivalAt + 1;
            for (int i = 0; i < robots.Count; i++)
            {
                MindRobot o = robots[i];
                if (!o || o == r) continue;
                int v = Bond(r.Unit, o.Unit);
                if (v < bond) { bond = v; worst = o; }
            }
            return worst;
        }

        // ------------------------------------------------------------------ saves (MindSave)
        internal const int SaveBytesPerPair = 3;

        /// <summary>Writes the pair tables for the units 1..Max-1 (upper triangle) into <paramref name="to"/>; returns bytes written.</summary>
        internal static int Write(byte[] to, int at)
        {
            int start = at;
            for (int a = 1; a < Max; a++)
                for (int b = a + 1; b < Max; b++)
                {
                    int i = a * Max + b;
                    to[at++] = unchecked((byte)s_bond[i]);
                    to[at++] = s_tension[i];
                    to[at++] = s_flags[i];
                }
            return at - start;
        }

        internal static int SaveSize => (Max - 1) * (Max - 2) / 2 * SaveBytesPerPair;

        internal static int Read(byte[] from, int at)
        {
            int start = at;
            for (int a = 1; a < Max; a++)
                for (int b = a + 1; b < Max; b++)
                {
                    int i = a * Max + b;
                    s_bond[i] = unchecked((sbyte)from[at++]);
                    s_tension[i] = from[at++];
                    s_flags[i] = from[at++];
                }
            s_seeded = true;   // a loaded world keeps its own history
            s_driftHours = float.NaN;
            return at - start;
        }
    }
}
