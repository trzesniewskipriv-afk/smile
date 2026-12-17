using UnityEngine;

namespace SmileWater
{
    /// <summary>
    /// Drives the emissive intensity of the bioluminescent plant materials from the sun's
    /// elevation: a faint shimmer by day, a clear but restrained glow after dusk.
    /// Uses MaterialPropertyBlocks so the shared material assets are never dirtied.
    /// </summary>
    [ExecuteAlways]
    [AddComponentMenu("Smile Water/Night Glow")]
    public class SmileWaterNightGlow : MonoBehaviour
    {
        public Renderer[] glowRenderers;
        [Min(0f)] public float dayIntensity = 0.35f;
        [Min(0f)] public float nightIntensity = 3.0f;
        [Tooltip("0 = follow the sun. 0..1 = force a night level (handy for previews).")]
        [Range(0f, 1f)] public float previewNight = 0f;

        MaterialPropertyBlock m_Block;
        float m_LastNight = -1f;

        void OnEnable()
        {
            m_Block = new MaterialPropertyBlock();
            m_LastNight = -1f;
            Apply(ComputeNight());
        }

        void Update()
        {
            float night = ComputeNight();
            if (Mathf.Abs(night - m_LastNight) > 0.005f)
                Apply(night);
        }

        float ComputeNight()
        {
            if (previewNight > 0f)
                return previewNight;

            Light sun = RenderSettings.sun;
            if (sun == null)
                return 1f;

            // transform.forward points from the sun towards the scene, so -forward.y is the
            // sine of its elevation above the horizon.
            float elevation = -sun.transform.forward.y;
            float night = 1f - Mathf.Clamp01(Mathf.InverseLerp(-0.06f, 0.22f, elevation));

            if (!sun.enabled || sun.intensity < 0.01f)
                night = 1f;

            return night;
        }

        void Apply(float night)
        {
            if (m_Block == null)
                m_Block = new MaterialPropertyBlock();

            float intensity = Mathf.Lerp(dayIntensity, nightIntensity, night * night);
            if (glowRenderers != null)
            {
                for (int i = 0; i < glowRenderers.Length; i++)
                {
                    var r = glowRenderers[i];
                    if (r == null) continue;
                    r.GetPropertyBlock(m_Block);
                    m_Block.SetFloat("_EmissiveIntensity", intensity);
                    r.SetPropertyBlock(m_Block);
                }
            }

            m_LastNight = night;
        }
    }
}
