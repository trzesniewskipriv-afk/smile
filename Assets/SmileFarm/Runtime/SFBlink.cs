using UnityEngine;

namespace SmileFarm
{
    /// <summary>Blinks, pulses or flickers the lights (and optionally the emissive colour) of this object.</summary>
    public class SFBlink : MonoBehaviour
    {
        public enum Kind { Blink, Pulse, Flicker }

        public Kind kind = Kind.Blink;
        public float onTime = 0.5f;
        public float offTime = 0.5f;
        public float speed = 0.6f;
        [Range(0f, 1f)] public float minFactor = 0.1f;
        public Light[] lights;
        public Renderer[] emissiveRenderers;
        [ColorUsage(false, true)] public Color emissive = new Color(0f, 3f, 4f, 1f);

        static readonly int EmissiveId = Shader.PropertyToID("_EmissiveColor");
        float[] baseIntensity;
        MaterialPropertyBlock mpb;
        float t, next;
        bool on = true;

        void Start()
        {
            if (lights == null || lights.Length == 0) lights = GetComponentsInChildren<Light>();
            baseIntensity = new float[lights.Length];
            for (int i = 0; i < lights.Length; i++) baseIntensity[i] = lights[i] ? lights[i].intensity : 0f;
            mpb = new MaterialPropertyBlock();
            t = Random.value * 5f;
        }

        void Update()
        {
            t += Time.deltaTime;
            float f = 1f;
            switch (kind)
            {
                case Kind.Blink:
                    f = (t % Mathf.Max(0.01f, onTime + offTime)) < onTime ? 1f : minFactor;
                    break;
                case Kind.Pulse:
                    f = Mathf.Lerp(minFactor, 1f, 0.5f + 0.5f * Mathf.Sin(t * speed * Mathf.PI * 2f));
                    break;
                case Kind.Flicker:
                    if (t > next) { next = t + Random.Range(0.03f, 0.3f); on = Random.value > 0.2f; }
                    f = on ? Random.Range(0.8f, 1f) : minFactor;
                    break;
            }
            for (int i = 0; i < lights.Length; i++) if (lights[i]) lights[i].intensity = baseIntensity[i] * f;
            if (emissiveRenderers != null)
            {
                foreach (var r in emissiveRenderers)
                {
                    if (!r) continue;
                    r.GetPropertyBlock(mpb);
                    mpb.SetColor(EmissiveId, emissive * f);
                    r.SetPropertyBlock(mpb);
                }
            }
        }
    }
}
