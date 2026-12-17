using UnityEngine;

namespace SmileMind
{
    /// <summary>
    /// The robots' noises (Kenney's Digital Audio, CC0): the power-down sigh, the reboot jingle, the panic squeal and
    /// the little blip of the "[Q] Talk" prompt. The blips are also the stand-in voice for a sentence that has no
    /// recording yet (see <see cref="MindSpeech"/>). Clips live in Assets/SmileMind/Resources/SmileMindVoice/&lt;Set&gt;/
    /// and are loaded once (about 250 KB in total).
    /// </summary>
    public static class MindVoiceSounds
    {
        const string Root = "SmileMindVoice/";

        static AudioClip[] s_blips, s_powerDown, s_reboot, s_panic, s_prompt;
        static bool s_loaded;

        // order = MindArchetype: Nervous, Chatty, Explorer, Loyal, Grumpy, Dreamer
        static readonly float[] Pitch = { 1.45f, 1.25f, 1.1f, 1f, 0.7f, 0.85f };
        /// <summary>Seconds between two blips (nervous robots babble, grumpy ones grunt).</summary>
        static readonly float[] Gap = { 0.1f, 0.1f, 0.13f, 0.13f, 0.2f, 0.17f };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { s_loaded = false; s_blips = s_powerDown = s_reboot = s_panic = s_prompt = null; }

        static void Load()
        {
            if (s_loaded) return;
            s_loaded = true;
            s_blips = Resources.LoadAll<AudioClip>(Root + "Blips");
            s_powerDown = Resources.LoadAll<AudioClip>(Root + "PowerDown");
            s_reboot = Resources.LoadAll<AudioClip>(Root + "Reboot");
            s_panic = Resources.LoadAll<AudioClip>(Root + "Panic");
            s_prompt = Resources.LoadAll<AudioClip>(Root + "Prompt");
        }

        public static float BlipGap(MindRobot r) => Gap[(int)r.Personality.archetype];

        /// <summary>One syllable of beep-speech.</summary>
        public static void Blip(MindRobot r, float volume)
        {
            Load();
            MindArchetype a = r.Personality.archetype;
            float pitch = Pitch[(int)a] + ((r.Unit * 37) % 13 - 6) * 0.012f + Random.Range(-0.08f, 0.08f);
            if (a == MindArchetype.Dreamer) pitch += Mathf.Sin(Time.time * 7f + r.Unit) * 0.12f;   // wobbly, far-away voice
            Play(r, s_blips, pitch, volume, true);
        }

        // a noise never bends the pitch of a sentence that is being spoken
        public static void PowerDown(MindRobot r, float volume) { Load(); Play(r, s_powerDown, Random.Range(0.9f, 1.05f), volume, !r.Speaking); }
        public static void Reboot(MindRobot r, float volume) { Load(); Play(r, s_reboot, Random.Range(0.95f, 1.15f), volume, !r.Speaking); }
        public static void Panic(MindRobot r, float volume) { Load(); Play(r, s_panic, Random.Range(1.1f, 1.4f), volume, !r.Speaking); }

        /// <summary>The soft UI blip when the "[Q] Talk" prompt appears (2D, on the given source).</summary>
        public static void Prompt(AudioSource ui, float volume)
        {
            Load();
            if (!ui || s_prompt == null || s_prompt.Length == 0) return;
            ui.pitch = 1f;
            ui.PlayOneShot(s_prompt[0], volume);
        }

        static void Play(MindRobot r, AudioClip[] set, float pitch, float volume, bool setPitch)
        {
            if (set == null || set.Length == 0 || volume <= 0f) return;
            AudioSource src = r.Voice;
            if (!src) return;
            AudioClip c = set[Random.Range(0, set.Length)];
            if (!c) return;
            if (setPitch) src.pitch = pitch;
            src.PlayOneShot(c, volume);
        }
    }
}
