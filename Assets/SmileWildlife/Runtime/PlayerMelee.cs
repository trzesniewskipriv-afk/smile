using System.Collections;
using SmileCharacter;
using SmileSurvival;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SmileWildlife
{
    /// <summary>
    /// Alex's melee attack: left mouse button. Uses the weapon in the Melee slot (knife, machete, hatchet),
    /// else a Primary weapon with damage (spear), else bare fists. Costs stamina, wears the weapon, trains Melee.
    /// Turns slightly toward the nearest target in front (aim assist for third person).
    /// </summary>
    public class PlayerMelee : MonoBehaviour
    {
        public string attackState = "Attack";
        public string hitState = "Hit";
        public float fistDamage = 6f;
        public float swingTime = 0.9f;
        public float hitAt = 0.4f;
        [Header("Per-weapon moves (states in Alex.controller; missing states fall back to attackState)")]
        public string punchState = "Attack_Punch";
        public string stabState = "Attack_Stab";
        public string heavyState = "Attack_Overhead";
        public float punchTime = 0.75f, stabTime = 1.0f, heavyTime = 1.25f;
        bool alternate;
        public float reach = 1.3f;
        public float radius = 1.0f;
        public float staminaCost = 8f;
        public AudioClip swingSound, hitSound;

        PlayerController pc;
        Animator anim;
        AudioSource src;
        bool swinging;
        static PlayerMelee _inst;

        void Awake()
        {
            _inst = this;
            pc = GetComponent<PlayerController>();
            anim = pc != null && pc.animator != null ? pc.animator : GetComponentInChildren<Animator>();
            src = GetComponent<AudioSource>();
        }

        void Update()
        {
            var mouse = Mouse.current;
            if (mouse == null || swinging || pc == null) return;
            if (pc.InputBlocked || pc.InputBlockedByRest || pc.IsBusy) return;
            if (BuildMode.Active || SmileCharacter.EmoteWheel.Open) return;   // LMB places / picks an emote there
            var stats = SurvivalStats.Instance;
            if (stats != null && (stats.dead || stats.resting || stats.IsUsingItem)) return;
            if (!SmileSurvival.Options.SmileInput.Down("attack")) return;
            if (stats != null && stats.Exhausted) { SmileSurvival.UI.SurvivalUI.Instance?.Toast("Too exhausted to swing"); return; }
            StartCoroutine(Swing());
        }

        ItemStack Weapon()
        {
            var inv = PlayerInventory.Instance;
            if (inv == null) return null;
            if (inv.equipped.TryGetValue(EquipSlot.Melee, out var m) && m != null && m.Def != null && m.Def.damage > 0f && (m.Def.maxDurability <= 0f || m.durability > 0f)) return m;
            if (inv.equipped.TryGetValue(EquipSlot.Primary, out var p) && p != null && p.Def != null && p.Def.damage > 0f && !p.Def.HasTag("bow") && (p.Def.maxDurability <= 0f || p.durability > 0f)) return p;
            return null;
        }

        IEnumerator Swing()
        {
            swinging = true;
            pc.IsBusy = true;
            AimAssist();
            var stats = SurvivalStats.Instance;
            if (stats != null) stats.stamina = Mathf.Max(0f, stats.stamina - staminaCost);
            var (state, time) = ChooseAttack(Weapon());
            if (anim != null && anim.HasState(0, Animator.StringToHash(state))) anim.CrossFadeInFixedTime(state, 0.08f, 0, 0f);
            if (src && swingSound) src.PlayOneShot(swingSound, 0.6f);

            yield return new WaitForSeconds(time * hitAt);

            var weapon = Weapon();
            float dmg = weapon != null ? weapon.Def.damage * weapon.Quality : fistDamage;
            dmg *= 1f + (CharacterProgression.Instance != null ? CharacterProgression.Instance.Perk("Melee") : 0f);
            dmg *= SmileSurvival.Options.Difficulty.PlayerDamage;
            Vector3 center = transform.position + Vector3.up * 0.9f + transform.forward * reach;
            bool hitSomething = false;
            foreach (var col in Physics.OverlapSphere(center, radius, ~0, QueryTriggerInteraction.Collide))
            {
                var d = col.GetComponentInParent<Damageable>();
                if (d == null || d.IsDead || d.transform == transform) continue;
                d.TakeDamage(dmg, gameObject);
                hitSomething = true;
                break;   // one target per swing
            }
            if (hitSomething)
            {
                if (src && hitSound) src.PlayOneShot(hitSound, 0.8f);
                CharacterProgression.Instance?.AddSkillXp("Melee", 4f);
                CharacterProgression.Instance?.TrainAttribute(Attribute.Strength, 0.01f);
                if (weapon != null && weapon.Def.maxDurability > 0f)
                {
                    weapon.durability = Mathf.Max(0f, weapon.durability - 1f * SmileSurvival.Options.Difficulty.Wear);
                    if (weapon.durability <= 0f) SmileSurvival.UI.SurvivalUI.Instance?.Toast($"Your {weapon.Def.displayName} broke!");
                    PlayerInventory.Instance?.NotifyChanged();
                }
            }

            yield return new WaitForSeconds(time * (1f - hitAt));
            pc.IsBusy = false;
            swinging = false;
        }

        void AimAssist()
        {
            Damageable best = null; float bestScore = float.MaxValue;
            foreach (var col in Physics.OverlapSphere(transform.position, reach + radius + 1.5f, ~0, QueryTriggerInteraction.Collide))
            {
                var d = col.GetComponentInParent<Damageable>();
                if (d == null || d.IsDead || d.transform == transform) continue;
                Vector3 to = d.transform.position - transform.position; to.y = 0f;
                float ang = Vector3.Angle(transform.forward, to);
                if (ang > 75f) continue;
                float score = to.magnitude + ang * 0.03f;
                if (score < bestScore) { bestScore = score; best = d; }
            }
            if (best == null) return;
            Vector3 dir = best.transform.position - transform.position; dir.y = 0f;
            if (dir.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(dir.normalized);
        }

        /// <summary>Fists = punch, knife = stab, axe/hatchet/club = alternating heavy swing and slash, anything else = slash.</summary>
        (string state, float time) ChooseAttack(ItemStack weapon)
        {
            bool Has(string st) => anim != null && !string.IsNullOrEmpty(st) && anim.HasState(0, Animator.StringToHash(st));
            if (weapon == null || weapon.Def == null) return Has(punchState) ? (punchState, punchTime) : (attackState, swingTime);
            string id = (weapon.Def.id ?? "").ToLowerInvariant();
            if (id.Contains("knife") && Has(stabState)) return (stabState, stabTime);
            if ((id.Contains("axe") || id.Contains("hatchet") || id.Contains("club") || id.Contains("hammer") || id.Contains("pipe")) && Has(heavyState))
            {
                alternate = !alternate;
                if (alternate) return (heavyState, heavyTime);
            }
            return (attackState, swingTime);
        }

        /// <summary>Flinch when an animal bites (plays the "Hit" state if the Animator has one).</summary>
        public static void PlayHitReaction() => PlayHitReaction(Vector3.zero, 0f);

        /// <summary>Direction-aware flinch: attacker position + damage (heavy hits knock Alex back).</summary>
        public static void PlayHitReaction(Vector3 from, float damage)
        {
            if (_inst == null || _inst.anim == null) return;
            if (from != Vector3.zero && AlexAnimation.ReportHit(from, _inst.swinging ? Mathf.Min(damage, 1f) : damage)) return;
            if (_inst.swinging) return;
            if (_inst.anim.HasState(0, Animator.StringToHash(_inst.hitState))) _inst.anim.CrossFadeInFixedTime(_inst.hitState, 0.05f, 0, 0f);
        }
    }
}
