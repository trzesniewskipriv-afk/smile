using System.Collections;
using SmileSurvival;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SmileCharacter
{
    /// <summary>
    /// Everything on Alex's layered Animator that isn't plain movement:
    ///  - hits: direction-aware (front/back/left/right, small/heavy). While running a small hit plays on the
    ///    additive layer so Alex flinches without stopping.
    ///  - block (hold Q): arms-up upper-body layer, faces the camera, strafes, takes much less damage from the front.
    ///  - dodge (X): back-step with root motion and a short invulnerability window.
    ///  - death: falls backward/forward for the killing hit, sinks down when starving/freezing, then the ragdoll takes over;
    ///    respawn = get up (from back or stomach).
    ///  - resting (Z): kneels and warms hands near a fire, otherwise sits down.
    /// </summary>
    public class AlexAnimation : MonoBehaviour
    {
        public static AlexAnimation Instance { get; private set; }

        public PlayerController pc;
        public Animator animator;
        public AlexRagdoll ragdoll;
        public AlexTraversal traversal;

        [Header("Block / dodge")]
        public Key blockKey = Key.Q;
        public Key dodgeKey = Key.X;
        public float blockSpeedMultiplier = 0.55f;
        [Range(0f, 1f)] public float blockDamageScale = 0.35f;
        public float blockAngle = 75f;
        public float dodgeTime = 0.8f;
        public float dodgeInvulnerable = 0.45f;
        public float dodgeStamina = 12f;

        [Header("Hits / death")]
        public float heavyHitDamage = 15f;
        [Tooltip("Normalised time of the death clip when the ragdoll takes over.")]
        [Range(0.3f, 1f)] public float ragdollAt = 0.8f;
        public float getUpTime = 4.6f;

        [Header("Looks")]
        [Tooltip("Below this fraction of max health Alex limps (injured idle/walk/run).")]
        [Range(0f, 1f)] public float injuredBelow = 0.3f;

        static readonly int InjuredId = Animator.StringToHash("Injured");
        static readonly int DeadId = Animator.StringToHash("Dead");
        static readonly int BlockingId = Animator.StringToHash("Blocking");
        static readonly int ActionLoopId = Animator.StringToHash("ActionLoop");
        static readonly int EmptyId = Animator.StringToHash("Empty");

        SurvivalStats stats;
        bool blocking, resting, wasDead, subscribed;
        float invulnerableUntil;
        Vector3 lastHitFrom; bool hasHitFrom; float lastHitTime;
        Coroutine deathCo, dodgeCo;
        int hitLayer = -1, upperLayer = -1;
        float upperW, hitW;

        void Awake()
        {
            Instance = this;
            if (pc == null) pc = GetComponent<PlayerController>();
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (ragdoll == null) ragdoll = GetComponent<AlexRagdoll>();
            if (traversal == null) traversal = GetComponent<AlexTraversal>();
        }

        void Start()
        {
            if (animator) { hitLayer = animator.GetLayerIndex("HitAdditive"); upperLayer = animator.GetLayerIndex("UpperBody"); }
            Subscribe();
            wasDead = stats != null && stats.dead;
        }

        void Subscribe()
        {
            if (subscribed) return;
            stats = SurvivalStats.Instance;
            if (stats == null) return;
            stats.Died += OnDied;
            subscribed = true;
        }

        void OnDestroy()
        {
            if (subscribed && stats != null) stats.Died -= OnDied;
            if (Instance == this) Instance = null;
        }

        void Update()
        {
            if (!subscribed) Subscribe();
            if (animator == null) return;
            float dt = Time.deltaTime;
            bool dead = stats != null && stats.dead;
            if (wasDead && !dead) StartCoroutine(GetUp());
            wasDead = dead;
            if (animator.isActiveAndEnabled) animator.SetBool(DeadId, dead);
            UpdateLayerWeights(dt);
            if (dead) { SetBlocking(false); return; }

            if (stats != null && animator.isActiveAndEnabled)
            {
                float f = stats.health / Mathf.Max(1f, stats.MaxHealth);
                animator.SetFloat(InjuredId, f < injuredBelow ? 1f : 0f, 0.5f, dt);
            }
            UpdateRest();
            UpdateCombatInput();
        }

        /// <summary>
        /// The UpperBody (arms) and HitAdditive layers only count while one of their moves plays. Sitting in their
        /// "Empty" state at full weight freezes the arms (Write Defaults off), so walking and running lost the arm swing.
        /// </summary>
        void UpdateLayerWeights(float dt)
        {
            if (!animator.isActiveAndEnabled) return;
            float Drive(int layer, ref float w, float max, float speed)
            {
                if (layer < 0) return 0f;
                bool active = animator.IsInTransition(layer) || animator.GetCurrentAnimatorStateInfo(layer).shortNameHash != EmptyId;
                w = Mathf.MoveTowards(w, active ? max : 0f, dt * speed);
                animator.SetLayerWeight(layer, w);
                return w;
            }
            Drive(upperLayer, ref upperW, 1f, 6f);
            Drive(hitLayer, ref hitW, 0.85f, 10f);
        }

        bool FreeToAct =>
            !pc.InputBlocked && !pc.InputBlockedByRest && pc.IsGroundedPublic && !pc.ExternalControl
            && (traversal == null || traversal.Current == AlexTraversal.Mode.None)
            && (stats == null || (!stats.IsUsingItem && !stats.resting));

        // ------------------------------------------------------------------ block / dodge
        void UpdateCombatInput()
        {
            var kb = Keyboard.current;
            if (kb == null) return;
            bool free = FreeToAct;
            SetBlocking(free && !pc.IsBusy && kb[blockKey].isPressed && !pc.IsSprinting);
            if (free && !pc.IsBusy && kb[dodgeKey].wasPressedThisFrame && (stats == null || stats.stamina > dodgeStamina))
            {
                if (dodgeCo != null) StopCoroutine(dodgeCo);
                dodgeCo = StartCoroutine(Dodge());
            }
        }

        void SetBlocking(bool on)
        {
            if (blocking == on) return;
            blocking = on;
            if (animator && animator.isActiveAndEnabled) animator.SetBool(BlockingId, on);
            pc.StanceLocked = on;
            pc.externalSpeedMultiplier = on ? blockSpeedMultiplier : 1f;
        }

        IEnumerator Dodge()
        {
            pc.IsBusy = true;
            if (stats != null) stats.stamina = Mathf.Max(0f, stats.stamina - dodgeStamina);
            invulnerableUntil = Time.time + dodgeInvulnerable;
            animator.CrossFadeInFixedTime("Dodge", 0.08f, 0, 0f);
            yield return new WaitForSeconds(dodgeTime);
            pc.IsBusy = false;
            dodgeCo = null;
        }

        // ------------------------------------------------------------------ hits
        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
        float AngleTo(Vector3 from) { var d = Flat(from - transform.position); return d.sqrMagnitude < 0.0001f ? 0f : Vector3.Angle(Flat(transform.forward), d); }

        /// <summary>Damage multiplier for an attack coming from 'attacker' (0 while dodging, reduced while blocking it).</summary>
        public static float IncomingDamageScale(Vector3 attacker) => Instance != null ? Instance.DamageScale(attacker) : 1f;
        float DamageScale(Vector3 from)
        {
            if (Time.time < invulnerableUntil) return 0f;
            if (blocking && AngleTo(from) < blockAngle) return blockDamageScale;
            return 1f;
        }

        /// <summary>Plays the right flinch for a hit from 'from'. Returns false if there is no AlexAnimation in the scene.</summary>
        public static bool ReportHit(Vector3 from, float damage)
        {
            if (Instance == null) return false;
            Instance.Hit(from, damage);
            return true;
        }

        void Hit(Vector3 from, float damage)
        {
            lastHitFrom = from; hasHitFrom = true; lastHitTime = Time.time;
            if (animator == null || !animator.isActiveAndEnabled || (stats != null && stats.dead)) return;
            if (traversal != null && traversal.Current != AlexTraversal.Mode.None) return;
            if (blocking && AngleTo(from) < blockAngle) return;                 // the block absorbs it

            Vector3 local = transform.InverseTransformDirection(Flat(from - transform.position).normalized);
            string dir = Mathf.Abs(local.z) >= Mathf.Abs(local.x) ? (local.z >= 0f ? "Front" : "Back") : (local.x > 0f ? "Right" : "Left");
            bool heavy = damage >= heavyHitDamage;

            // small hit while moving or busy looting: additive flinch, keep going
            if (!heavy && hitLayer >= 0 && (pc.CurrentSpeed > 0.8f || pc.IsBusy))
            {
                animator.CrossFadeInFixedTime("Hit_" + dir + "_Add", 0.05f, hitLayer, 0f);
                return;
            }
            string state = heavy ? (dir == "Back" ? "Hit_HeavyBack" : "Hit_Heavy") : (dir == "Front" ? "Hit" : "Hit_" + dir);
            animator.CrossFadeInFixedTime(state, 0.05f, 0, 0f);
        }

        // ------------------------------------------------------------------ death / get up
        void OnDied()
        {
            SetBlocking(false);
            if (traversal != null) traversal.ForceExit();
            string state = "Death_Collapse";           // starving / freezing / bleeding out: sinks down
            if (hasHitFrom && Time.time - lastHitTime < 3f)
            {
                Vector3 local = transform.InverseTransformDirection(Flat(lastHitFrom - transform.position).normalized);
                // killed by a hit from the front -> falls backward, from behind or the side -> falls forward
                state = local.z > 0.35f ? "Death_Backward" : "Death_Forward";
            }
            if (deathCo != null) StopCoroutine(deathCo);
            deathCo = StartCoroutine(DeathRoutine(state));
        }

        IEnumerator DeathRoutine(string state)
        {
            animator.CrossFadeInFixedTime(state, 0.15f, 0, 0f);
            yield return null; yield return null;
            float len = 3.5f;
            var next = animator.GetNextAnimatorStateInfo(0);
            var cur = animator.GetCurrentAnimatorStateInfo(0);
            if (next.length > 0.1f) len = next.length; else if (cur.length > 0.1f) len = cur.length;
            yield return new WaitForSeconds(len * ragdollAt);
            if (stats != null && stats.dead && ragdoll != null)
            {
                var cc = GetComponent<CharacterController>();
                if (cc) cc.enabled = false;
                ragdoll.SetRagdoll(true, Vector3.zero);
            }
            deathCo = null;
        }

        IEnumerator GetUp()
        {
            if (deathCo != null) { StopCoroutine(deathCo); deathCo = null; }
            hasHitFrom = false;
            string state = "GetUp_Back";
            if (ragdoll != null && ragdoll.IsRagdoll)
            {
                var hips = ragdoll.Hips;
                bool faceUp = ragdoll.FaceUp;
                Vector3 hipsPos = hips.position;
                Vector3 spine = Flat(hips.up);                         // hips.up points toward the head
                Vector3 facing = faceUp ? -spine : spine;              // back: feet forward; stomach: head forward
                ragdoll.SetRagdoll(false, Vector3.zero);
                // respawned on the spot (not teleported to a bed): start the get-up where the body lies
                if (Vector3.Distance(Flat(hipsPos), Flat(transform.position)) < 4f)
                {
                    Vector3 p = hipsPos;
                    if (Physics.Raycast(hipsPos + Vector3.up, Vector3.down, out var g, 3f, ~0, QueryTriggerInteraction.Ignore)) p.y = g.point.y;
                    transform.position = p;
                    if (facing.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(facing.normalized, Vector3.up);
                }
                state = faceUp ? "GetUp_Back" : "GetUp_Front";
            }
            var cc = GetComponent<CharacterController>();
            if (cc) cc.enabled = true;
            pc.ResetVertical();
            pc.IsBusy = true;
            animator.Play(state, 0, 0f);
            yield return new WaitForSeconds(getUpTime);
            pc.IsBusy = false;
        }

        // ------------------------------------------------------------------ resting
        void UpdateRest()
        {
            bool r = stats != null && stats.resting;
            if (r && !resting)
            {
                resting = true;
                StartActionLoop(NearFire() ? "Act_WarmHands" : "Act_SitDown");
            }
            else if (!r && resting)
            {
                resting = false;
                StopActionLoop();
            }
        }

        bool NearFire()
        {
            foreach (var h in HeatSource.All)
                if (h != null && h.isFire && Vector3.Distance(h.transform.position, transform.position) < h.radius) return true;
            return false;
        }

        // ------------------------------------------------------------------ public API for other systems
        /// <summary>One-shot full-body action on the base layer (e.g. "Act_Button", "Act_Lever", "Loot_Berries", "Act_Throw").</summary>
        public void PlayAction(string state, float fade = 0.15f) { if (animator) animator.CrossFadeInFixedTime(state, fade, 0, 0f); }

        /// <summary>Looping action until StopActionLoop (e.g. "Act_WorkBench" while repairing Adam, "Act_Sleep").</summary>
        public void StartActionLoop(string state)
        {
            if (animator == null) return;
            animator.SetBool(ActionLoopId, true);
            animator.CrossFadeInFixedTime(state, 0.3f, 0, 0f);
        }

        public void StopActionLoop() { if (animator) animator.SetBool(ActionLoopId, false); }
    }
}
