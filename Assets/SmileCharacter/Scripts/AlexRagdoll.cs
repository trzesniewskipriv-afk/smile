using UnityEngine;

namespace SmileCharacter
{
    /// <summary>
    /// Ragdoll on Alex's Mixamo skeleton (bodies/colliders/joints are created by Tools > SmileCharacter > Setup Layered Animator).
    /// Off while alive (kinematic, colliders disabled), switched on at the end of a death animation.
    /// </summary>
    public class AlexRagdoll : MonoBehaviour
    {
        public Animator animator;
        public Rigidbody[] bodies = new Rigidbody[0];
        public Collider[] colliders = new Collider[0];
        public bool IsRagdoll { get; private set; }

        public Transform Hips => animator ? animator.GetBoneTransform(HumanBodyBones.Hips) : null;
        /// <summary>True when the ragdoll lies on its back (chest facing the sky).</summary>
        public bool FaceUp => Hips != null && Vector3.Dot(Hips.forward, Vector3.up) > 0f;

        void Awake()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (bodies == null || bodies.Length == 0) Collect();
            SetRagdoll(false, Vector3.zero);
        }

        public void Collect()
        {
            if (animator == null) return;
            bodies = animator.GetComponentsInChildren<Rigidbody>(true);
            var list = new System.Collections.Generic.List<Collider>();
            foreach (var rb in bodies) { var c = rb.GetComponent<Collider>(); if (c) list.Add(c); }
            colliders = list.ToArray();
        }

        public void SetRagdoll(bool on, Vector3 impulse)
        {
            IsRagdoll = on;
            foreach (var rb in bodies)
            {
                if (rb == null) continue;
                if (!on) { if (!rb.isKinematic) { rb.linearVelocity = Vector3.zero; rb.angularVelocity = Vector3.zero; } }
                rb.isKinematic = !on;
                rb.interpolation = on ? RigidbodyInterpolation.Interpolate : RigidbodyInterpolation.None;
                rb.collisionDetectionMode = on ? CollisionDetectionMode.ContinuousSpeculative : CollisionDetectionMode.Discrete;
            }
            foreach (var c in colliders) if (c) c.enabled = on;
            if (animator) animator.enabled = !on;
            if (on && impulse.sqrMagnitude > 0.0001f)
            {
                var hips = Hips ? Hips.GetComponent<Rigidbody>() : null;
                if (hips) hips.AddForce(impulse, ForceMode.VelocityChange);
            }
        }
    }
}
