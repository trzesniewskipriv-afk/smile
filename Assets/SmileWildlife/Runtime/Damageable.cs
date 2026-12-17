using System;
using UnityEngine;

namespace SmileWildlife
{
    /// <summary>Health for anything that can be hurt (animals now, robots later).</summary>
    public class Damageable : MonoBehaviour
    {
        public float maxHealth = 60f;
        public float health = 60f;
        [Tooltip("Damage taken is multiplied by this (armoured robots < 1).")]
        public float damageMultiplier = 1f;

        public bool IsDead => health <= 0f;
        /// <summary>(amount, attacker)</summary>
        public event Action<float, GameObject> Damaged;
        public event Action<GameObject> Died;

        void Awake() { if (health <= 0f || health > maxHealth) health = maxHealth; }

        public void TakeDamage(float amount, GameObject attacker)
        {
            if (IsDead || amount <= 0f) return;
            health -= amount * damageMultiplier;
            Damaged?.Invoke(amount, attacker);
            if (health <= 0f) { health = 0f; Died?.Invoke(attacker); }
        }
    }
}
