using System.Collections.Generic;
using UnityEngine;

namespace SmileMind
{
    /// <summary>
    /// The robots' spoken voices. Every sentence of <see cref="MindVoice"/> was read out by four different voices (Kokoro, with a light robot touch)
    /// and packed into a few long sound files per voice (Assets/SmileMind/Resources/SmileMindSpeech/), with a small
    /// index that says where each sentence starts. A sentence with numbers in it ("Unit 17 needs a break") is glued
    /// together from its pieces: "Unit" + "17" + "needs a break".
    /// Every robot has one of the four voices (chosen by its character) at its own pitch, so 42 robots don't sound
    /// like 4. If a sentence has no recording (somebody changed the text and didn't run the voice script again), the
    /// robot beeps instead.
    /// The sound files stay compressed in memory; nothing is allocated when a robot speaks.
    /// </summary>
    public static class MindSpeech
    {
        public const int Voices = 4;
        /// <summary>The most pieces one sentence can be glued from.</summary>
        public const int MaxParts = 8;
        const string Root = "SmileMindSpeech/";
        const int MaxNumber = 100;

        /// <summary>One piece of a sentence: a stretch of a sound file (in samples of that file).</summary>
        public struct Part
        {
            public AudioClip Clip;
            public int Start, Length;
        }

        struct Entry { public int Chunk, Start, Length; }
        struct Seg { public uint Hash; public char Token; }

        sealed class Bank
        {
            public AudioClip[] Chunks;
            public int Rate;
            public readonly Dictionary<uint, Entry> Map = new Dictionary<uint, Entry>(1024);
        }

        static readonly Bank[] s_banks = new Bank[Voices];
        static readonly Dictionary<string, Seg[]> s_segs = new Dictionary<string, Seg[]>(512);
        static readonly List<Seg> s_tmp = new List<Seg>(16);
        static readonly uint[] s_numbers = new uint[MaxNumber + 1];
        static bool s_loaded;

        // two voices per character type (even / odd unit numbers). Order = MindArchetype:
        // Nervous, Chatty, Explorer, Loyal, Grumpy, Dreamer. Voices: 0 classic, 1 bright, 2 deep, 3 soft.
        static readonly byte[] VoiceByType = { 1, 3, 1, 0, 0, 3, 0, 1, 2, 0, 3, 2 };
        // Dec 15 2026: the voices are natural (Kokoro) now, and a big pitch shift makes a person sound like a
        // chipmunk or a slowed-down tape, so the spread is gentler than in the eSpeak days (was 0.9 - 1.12).
        static readonly float[] PitchByType = { 1.07f, 1.04f, 1.01f, 0.99f, 0.94f, 0.97f };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_loaded = false;
            for (int i = 0; i < Voices; i++) s_banks[i] = null;
            s_segs.Clear();
        }

        /// <summary>Which of the four voices this robot has.</summary>
        public static int VoiceOf(MindRobot r) => VoiceByType[(int)r.Personality.archetype * 2 + (r.Unit & 1)];

        /// <summary>This robot's own pitch (1 = as recorded): its character type sets the tone, the unit number varies it.</summary>
        public static float PitchOf(MindRobot r) => PitchByType[(int)r.Personality.archetype] + ((r.Unit * 37) % 13 - 6) * 0.007f;

        /// <summary>True when at least one voice has recordings.</summary>
        public static bool Available
        {
            get
            {
                Load();
                for (int i = 0; i < Voices; i++) if (s_banks[i] != null) return true;
                return false;
            }
        }

        /// <summary>Loads the voice files (once). Call early so the first sentence doesn't have to wait.</summary>
        public static void Load()
        {
            if (s_loaded) return;
            s_loaded = true;
            for (int n = 0; n <= MaxNumber; n++) s_numbers[n] = NumberHash(n);
            for (int v = 0; v < Voices; v++) s_banks[v] = LoadBank(v);
        }

        static Bank LoadBank(int voice)
        {
            var index = Resources.Load<TextAsset>(Root + "voice" + voice + "_index");
            if (!index) return null;
            byte[] b = index.bytes;
            if (b == null || b.Length < 16 || b[0] != 'S' || b[1] != 'M' || b[2] != 'V' || b[3] != '1') return null;
            int rate = Int(b, 4), chunks = Int(b, 8), count = Int(b, 12);
            if (rate <= 0 || chunks <= 0 || chunks > 64 || count < 0 || b.Length < 16 + count * 16) return null;
            var bank = new Bank { Rate = rate, Chunks = new AudioClip[chunks] };
            for (int c = 0; c < chunks; c++)
            {
                bank.Chunks[c] = Resources.Load<AudioClip>(Root + "voice" + voice + "_" + c);
                if (!bank.Chunks[c]) return null;
            }
            for (int i = 0; i < count; i++)
            {
                int at = 16 + i * 16;
                var e = new Entry { Chunk = Int(b, at + 4), Start = Int(b, at + 8), Length = Int(b, at + 12) };
                if (e.Chunk < 0 || e.Chunk >= chunks || e.Length <= 0) continue;
                bank.Map[(uint)Int(b, at)] = e;
            }
            return bank;
        }

        static int Int(byte[] b, int at) => b[at] | (b[at + 1] << 8) | (b[at + 2] << 16) | (b[at + 3] << 24);

        /// <summary>
        /// Looks up the recordings for a sentence said by this robot. Fills <paramref name="parts"/> and returns how many
        /// pieces there are; 0 means "no recording" (the caller beeps instead). <paramref name="seconds"/> is how long
        /// the sentence takes at normal pitch.
        /// </summary>
        public static int Build(in MindLine line, MindRobot r, Part[] parts, out float seconds)
        {
            seconds = 0f;
            if (line.IsEmpty || !r) return 0;
            Load();
            Bank bank = s_banks[VoiceOf(r)];
            if (bank == null) return 0;
            Seg[] segs = Segments(line.Template);
            int n = 0;
            for (int i = 0; i < segs.Length; i++)
            {
                Seg sg = segs[i];
                uint hash = sg.Token == '\0' ? sg.Hash : s_numbers[Mathf.Clamp(MindVoice.Value(sg.Token, line, r), 0, MaxNumber)];
                if (!bank.Map.TryGetValue(hash, out Entry e))
                {
                    if (sg.Token == '\0') return 0;   // a sentence nobody recorded
                    continue;                          // a number nobody recorded: leave it out
                }
                AudioClip clip = bank.Chunks[e.Chunk];
                if (!clip || clip.loadState != AudioDataLoadState.Loaded) return 0;   // still loading
                if (n >= parts.Length) break;
                float k = clip.frequency / (float)bank.Rate;                          // in case Unity resampled the file
                int start = Mathf.RoundToInt(e.Start * k), length = Mathf.RoundToInt(e.Length * k);
                if (start + length > clip.samples) length = clip.samples - start;
                if (length <= 0) continue;
                parts[n++] = new Part { Clip = clip, Start = start, Length = length };
                seconds += e.Length / (float)bank.Rate;
            }
            return n;
        }

        // ------------------------------------------------------------------ cutting a sentence into its pieces
        // The voice script (Tools/SmileMindVoice/make_voices.py) cuts and names the pieces by exactly the same rules:
        // split at the {x} blanks; trim spaces; drop punctuation left at the start; a piece without letters or digits
        // is silence. The name of a piece is the FNV-1a hash of its text, the name of a number is the hash of "#17".
        static Seg[] Segments(string template)
        {
            if (s_segs.TryGetValue(template, out Seg[] segs)) return segs;
            s_tmp.Clear();
            int start = 0;
            for (int i = 0; i <= template.Length; i++)
            {
                bool end = i == template.Length;
                if (!end && !MindVoice.IsToken(template, i)) continue;
                AddText(template, start, i);
                if (!end)
                {
                    s_tmp.Add(new Seg { Token = template[i + 1] });
                    i += 2;
                    start = i + 1;
                }
            }
            segs = s_tmp.ToArray();
            s_segs[template] = segs;
            return segs;
        }

        static void AddText(string t, int from, int to)
        {
            while (from < to && (char.IsWhiteSpace(t[from]) || ".,!?;:".IndexOf(t[from]) >= 0)) from++;
            while (to > from && char.IsWhiteSpace(t[to - 1])) to--;
            bool any = false;
            for (int i = from; i < to && !any; i++) any = char.IsLetterOrDigit(t[i]);
            if (!any) return;
            uint h = 2166136261u;
            for (int i = from; i < to; i++) { h ^= (byte)t[i]; h *= 16777619u; }
            s_tmp.Add(new Seg { Hash = h });
        }

        static uint NumberHash(int n)
        {
            uint h = 2166136261u;
            h ^= (byte)'#'; h *= 16777619u;
            if (n >= 100) { h ^= (byte)('0' + n / 100); h *= 16777619u; }
            if (n >= 10) { h ^= (byte)('0' + n / 10 % 10); h *= 16777619u; }
            h ^= (byte)('0' + n % 10); h *= 16777619u;
            return h;
        }
    }
}
