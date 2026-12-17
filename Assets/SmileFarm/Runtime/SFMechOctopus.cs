using System.Collections.Generic;
using UnityEngine;

namespace SmileFarm
{
    /// <summary>
    /// Octopus mode for the ISO mech: in water its six legs swing back behind the body and wave like tentacles.
    /// Procedural, on top of whatever the Animator plays (runs after it in LateUpdate). Put it on SK_ISO_Mech
    /// (the object with the Animator). <see cref="weight"/> 0 = normal legs, 1 = full octopus;
    /// <see cref="SFMechVehicle"/> blends it in when the mech dives.
    /// </summary>
    [DefaultExecutionOrder(100)]
    public class SFMechOctopus : MonoBehaviour
    {
        [Range(0f, 1f)] public float weight;
        [Tooltip("0..1 how fast the sub is going - faster strokes, longer trailing arms.")]
        [Range(0f, 1f)] public float speed01;

        [Header("Waves")]
        public float waveAmplitude = 24f;      // degrees at the tips
        public float waveFrequency = 1.5f;     // idle undulation (Hz-ish)
        public float swimFrequency = 3.2f;     // at full speed
        public float strokeAmplitude = 16f;    // synchronous "pulse" of all arms while moving

        class Chain
        {
            public Transform[] bones;      // Leg1..Leg5 + LegEnd
            public Vector3 restDirLocal;   // where the arm trails to, in mech space
            public float phase;
        }

        readonly List<Chain> chains = new List<Chain>();
        float wavePhase, strokePhase;

        void Awake() => Build();

        void Build()
        {
            chains.Clear();
            var byName = new Dictionary<string, Transform>();
            foreach (var t in GetComponentsInChildren<Transform>(true)) byName[t.name] = t;

            // front arms fan out wide and a bit up, middle ones flat, back ones low and close: an octopus silhouette
            var setup = new[] { ("FrontLeg", 0.62f, 0.18f), ("MiddleLeg", 0.38f, -0.04f), ("BackLeg", 0.16f, -0.26f) };
            int idx = 0;
            foreach (var (prefix, spread, lift) in setup)
                foreach (var side in new[] { "L", "R" })
                {
                    var list = new List<Transform>();
                    for (int i = 1; i <= 5; i++) if (byName.TryGetValue($"{prefix}{i}_{side}", out var b)) list.Add(b);
                    if (byName.TryGetValue($"{prefix}End_{side}", out var end)) list.Add(end);
                    if (list.Count < 3) continue;
                    float sideSign = Mathf.Sign(transform.InverseTransformPoint(list[0].position).x);
                    if (sideSign == 0f) sideSign = side == "L" ? 1f : -1f;
                    chains.Add(new Chain
                    {
                        bones = list.ToArray(),
                        restDirLocal = new Vector3(sideSign * spread, lift, -1f).normalized,
                        phase = idx * 1.05f + (side == "R" ? Mathf.PI * 0.5f : 0f),
                    });
                    idx++;
                }
        }

        void LateUpdate()
        {
            if (weight <= 0.001f || chains.Count == 0) return;
            float dt = Time.deltaTime;
            wavePhase += dt * Mathf.Lerp(waveFrequency, swimFrequency, speed01) * Mathf.PI * 2f;
            strokePhase += dt * Mathf.Lerp(0.6f, 1.6f, speed01) * Mathf.PI * 2f;
            float stroke = strokeAmplitude * speed01 * Mathf.Sin(strokePhase);
            Vector3 up = transform.up;

            foreach (var c in chains)
            {
                Vector3 baseDir = transform.TransformDirection(c.restDirLocal);
                Vector3 bendAxis = Vector3.Cross(baseDir, up).normalized;   // up/down curl
                int n = c.bones.Length;
                for (int i = 0; i < n - 1; i++)
                {
                    Transform b = c.bones[i], child = c.bones[i + 1];
                    Vector3 cur = child.position - b.position;
                    if (cur.sqrMagnitude < 1e-6f) continue;
                    float k = (i + 1f) / (n - 1f);                            // 0 at the shoulder .. 1 at the tip
                    float curl = waveAmplitude * k * Mathf.Sin(wavePhase - i * 0.9f + c.phase) + stroke * k;
                    float sway = waveAmplitude * 0.45f * k * Mathf.Sin(wavePhase * 0.63f - i * 0.6f + c.phase * 1.3f);
                    Vector3 want = Quaternion.AngleAxis(curl, bendAxis) * Quaternion.AngleAxis(sway, up) * baseDir;
                    Quaternion delta = Quaternion.FromToRotation(cur.normalized, want);
                    b.rotation = Quaternion.Slerp(Quaternion.identity, delta, weight) * b.rotation;
                }
            }
        }
    }
}
