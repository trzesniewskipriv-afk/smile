using System.Collections.Generic;
using UnityEngine;

namespace SmileCharacter
{
    /// <summary>
    /// A ladder. Needs a BoxCollider covering the ladder from the ground to its top rung.
    /// The blue arrow (forward) must point AWAY from the wall, to the side where Alex stands.
    /// Walk into it from below to climb, press C at the top to climb down.
    /// </summary>
    [RequireComponent(typeof(BoxCollider))]
    public class SmileLadder : MonoBehaviour
    {
        public static readonly List<SmileLadder> All = new List<SmileLadder>();
        [Tooltip("How far in front of the ladder's centre line Alex's root stays while climbing.")]
        public float standOff = 0.38f;
        BoxCollider box;

        void Awake() { box = GetComponent<BoxCollider>(); box.isTrigger = true; }
        void OnEnable() { if (box == null) box = GetComponent<BoxCollider>(); All.Add(this); }
        void OnDisable() => All.Remove(this);

        public float BottomY => box.bounds.min.y;
        public float TopY => box.bounds.max.y;
        public Vector3 Forward { get { var f = transform.forward; f.y = 0f; return f.sqrMagnitude > 0.001f ? f.normalized : Vector3.forward; } }

        /// <summary>Where Alex's root is while climbing at height y.</summary>
        public Vector3 AxisPoint(float y)
        {
            Vector3 c = box.bounds.center;
            return new Vector3(c.x, y, c.z) + Forward * standOff;
        }

        /// <summary>Where Alex stands after climbing off the top (over the top, onto the platform behind).</summary>
        public Vector3 TopExit => new Vector3(box.bounds.center.x, TopY, box.bounds.center.z) - Forward * 0.45f;

        public float HorizontalDistance(Vector3 p)
        {
            Vector3 a = AxisPoint(p.y); a.y = p.y;
            return Vector3.Distance(a, p);
        }

        void OnDrawGizmos()
        {
            var b = GetComponent<BoxCollider>(); if (b == null) return;
            Gizmos.color = new Color(1f, 0.8f, 0.2f, 0.3f);
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawCube(b.center, b.size);
            Gizmos.matrix = Matrix4x4.identity;
            Gizmos.color = Color.blue;
            Gizmos.DrawRay(b.bounds.center, Forward);
        }
    }
}
