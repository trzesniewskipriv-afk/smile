using UnityEngine;

namespace SmileFarm
{
    /// <summary>
    /// Crackling electric arcs drawn with a LineRenderer: Tesla coil discharges, a Jacob's ladder arc that climbs
    /// between two rails, or an arc between two points. An optional light flashes with each arc.
    /// </summary>
    [RequireComponent(typeof(LineRenderer))]
    public class SFElectricArc : MonoBehaviour
    {
        public enum Kind { Tesla, Ladder, Between }

        public Kind kind = Kind.Tesla;
        public float radius = 1.4f;                 // Tesla: reach of the discharges
        public float ladderHeight = 1.2f;           // Ladder: rail height
        public float ladderBottomGap = 0.06f;       // Ladder: half gap at the bottom
        public float ladderTopGap = 0.3f;           // Ladder: half gap at the top
        public float climbTime = 1.4f;
        public Transform a, b;                      // Between
        public int segments = 14;
        public float jitter = 0.18f;
        public float refresh = 0.05f;
        [Range(0f, 1f)] public float onChance = 0.75f;
        public Light flash;
        public float flashIntensity = 4000f;

        LineRenderer lr;
        float t, next, rise;
        Vector3[] pts;

        void Awake()
        {
            lr = GetComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.positionCount = segments + 1;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            t += dt;
            if (kind == Kind.Ladder) { rise += dt / Mathf.Max(0.1f, climbTime); if (rise > 1f) rise = 0f; }
            if (t < next) return;
            next = t + refresh * Random.Range(0.6f, 1.4f);

            bool on = Random.value < onChance;
            lr.enabled = on;
            if (flash) flash.intensity = on ? flashIntensity * Random.Range(0.5f, 1.2f) : 0f;
            if (!on) return;

            Vector3 p0, p1;
            switch (kind)
            {
                case Kind.Ladder:
                {
                    float h = rise * ladderHeight;
                    float gap = Mathf.Lerp(ladderBottomGap, ladderTopGap, rise);
                    p0 = new Vector3(-gap, h, 0f);
                    p1 = new Vector3(gap, h + Random.Range(0f, 0.05f), 0f);
                    break;
                }
                case Kind.Between:
                    p0 = a ? transform.InverseTransformPoint(a.position) : Vector3.zero;
                    p1 = b ? transform.InverseTransformPoint(b.position) : Vector3.up;
                    break;
                default:
                {
                    Vector3 d = Random.onUnitSphere;
                    d.y = Mathf.Abs(d.y) * 0.6f - 0.15f;
                    p0 = Vector3.zero;
                    p1 = d.normalized * radius * Random.Range(0.6f, 1f);
                    break;
                }
            }
            float len = (p1 - p0).magnitude;
            if (lr.positionCount != segments + 1) lr.positionCount = segments + 1;
            if (pts == null || pts.Length != segments + 1) pts = new Vector3[segments + 1];
            for (int i = 0; i <= segments; i++)
            {
                float k = i / (float)segments;
                Vector3 p = Vector3.Lerp(p0, p1, k);
                if (i > 0 && i < segments) p += Random.insideUnitSphere * (jitter * len * Mathf.Sin(k * Mathf.PI));
                pts[i] = p;
            }
            lr.SetPositions(pts);   // one call instead of one per point
        }
    }
}
