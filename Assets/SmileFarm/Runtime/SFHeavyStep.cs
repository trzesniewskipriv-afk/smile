using UnityEngine;

namespace SmileFarm
{
    /// <summary>
    /// Shared heavy-walk maths and stomp sounds for the lost robots and Alex's mech. Classic heavy-walk animation
    /// rules: the foot lifts slowly and slams down fast, the body sinks hard on contact and only slowly pushes back up,
    /// the forward speed brakes on every impact and surges between steps, and the weight rolls over the planted foot.
    /// Stomp clips live in Assets/SmileFarm/Resources/SmileStomps (Clang_* = every step, Boom_* = extra low thump for big ones).
    /// </summary>
    public static class SFHeavyStep
    {
        static AudioClip[] s_clangs, s_booms;
        static bool s_loaded;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { s_loaded = false; s_clangs = null; s_booms = null; Stomped = null; }

        /// <summary>A heavy foot landed: (world position, heaviness 0..1). Hook camera shake / dust here.</summary>
        public static event System.Action<Vector3, float> Stomped;

        /// <summary>Body drop 0..1 within one step (t = 0 is the foot hitting the ground): fast sink, slow recovery.</summary>
        public static float Sink(float t)
        {
            t -= Mathf.Floor(t);
            if (t < 0.12f) return Mathf.Sin(t / 0.12f * Mathf.PI * 0.5f);      // weight crashes onto the leg
            return 1f - Mathf.SmoothStep(0f, 1f, (t - 0.12f) / 0.5f);           // hydraulics push it back up
        }

        /// <summary>Forward-speed multiplier within a step: brakes on impact, surges between steps (averages ~1).</summary>
        public static float Surge(float t) => 1.12f - 0.42f * Sink(t);

        /// <summary>Weight shift -1..1 over two steps (left foot planted → lean left, right → lean right).</summary>
        public static float Sway(float phase) => Mathf.Sin(phase * Mathf.PI);

        /// <summary>Plays one stomp on <paramref name="src"/>. Heavier = lower pitch, louder, plus a low boom for big ones.</summary>
        public static void Stomp(AudioSource src, Vector3 pos, float heaviness, float volume)
        {
            heaviness = Mathf.Clamp01(heaviness);
            Stomped?.Invoke(pos, heaviness);
            if (!src) return;
            Load();
            if (s_clangs != null && s_clangs.Length > 0)
            {
                src.pitch = Mathf.Lerp(0.95f, 0.5f, heaviness) * Random.Range(0.93f, 1.07f);
                src.PlayOneShot(s_clangs[Random.Range(0, s_clangs.Length)], volume * Mathf.Lerp(0.45f, 1f, heaviness));
            }

        }

        static void Load()
        {
            if (s_loaded) return;
            s_loaded = true;
            var all = Resources.LoadAll<AudioClip>("SmileStomps");
            var clangs = new System.Collections.Generic.List<AudioClip>();
            var booms = new System.Collections.Generic.List<AudioClip>();
            foreach (var c in all) (c.name.Contains("Boom") ? booms : clangs).Add(c);
            s_clangs = clangs.ToArray();
            s_booms = booms.ToArray();
        }
    }
}
