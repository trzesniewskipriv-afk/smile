using SmileCharacter;
using SmileSurvival;
using UnityEngine;

namespace SmileWildlife
{
    public enum Temperament { Timid, Defensive, Predator }

    /// <summary>
    /// Lightweight animal AI that walks on any terrain without a NavMesh:
    /// wander around home, notice the player (sight + noise, crouching halves it), flee or attack, die into a skinnable carcass.
    ///  - Timid: always runs away (deer, hare).
    ///  - Defensive: runs away, but fights back when hurt (boar).
    ///  - Predator: hunts the player when close, gives up when badly hurt (wolf).
    /// Animator states are played by name (filled in by Tools > Smile Wildlife > Setup), so any animal pack works.
    /// </summary>
    [RequireComponent(typeof(Damageable))]
    public class WildAnimal : MonoBehaviour
    {
        enum Mode { Idle, Wander, Flee, Chase, Attack, Dead }

        [Header("Kind")]
        public string displayName = "Wolf";
        public Temperament temperament = Temperament.Predator;

        [Header("Speeds (m/s)")]
        public float walkSpeed = 1.3f;
        public float runSpeed = 7f;
        public float turnSpeed = 240f;

        [Header("Senses")]
        public float noticeRadius = 16f;
        public float nightNoticeBonus = 8f;
        public float giveUpRadius = 45f;
        public float wanderRadius = 25f;

        [Header("Attack")]
        public float attackRange = 1.8f;
        public float attackDamage = 12f;
        public float attackCooldown = 1.4f;
        [Range(0, 1)] public float bleedChance = 0.3f;
        [Range(0, 1)] public float fleeBelowHealth = 0.25f;
        /// <summary>Flee threshold scaled by the Animal aggression world setting.</summary>
        float FleeAt => fleeBelowHealth / Mathf.Max(0.2f, SmileSurvival.Options.Difficulty.Courage);

        [Header("Animator state names (layer 0)")]
        public Animator animator;
        public RuntimeAnimatorController controller;   // re-applied at spawn if the Animator lost it
        public string idleState, walkState, runState, attackState, hitState, deathState;
        public float animatorSpeedScale = 1f;

        [Header("Carcass")]
        public Lootable.Entry[] carcassLoot;

        public bool IsDead => mode == Mode.Dead;
        public Vector3 Home { get; set; }

        /// <summary>Every enabled animal in the scene, so others (the SmileMind robots) can spot predators without searching the scene.</summary>
        public static readonly System.Collections.Generic.List<WildAnimal> All = new System.Collections.Generic.List<WildAnimal>();
        void OnEnable() { if (!All.Contains(this)) All.Add(this); }

        // ---- wolf-free zone round the mad scientist's farm (predators never spawn, wander or hunt inside it)
        public static Vector3 SafeCenter = new Vector3(1745f, 0f, 1165f);
        public static float SafeRadius = 150f;
        /// <summary>Is this point inside the farm's wolf-free zone (plus an extra margin)?</summary>
        public static bool InSafeZone(Vector3 p, float margin = 0f)
        {
            float dx = p.x - SafeCenter.x, dz = p.z - SafeCenter.z, r = SafeRadius + margin;
            return SafeRadius > 0f && dx * dx + dz * dz < r * r;
        }
        bool KeepsOut => temperament == Temperament.Predator;
        void OnDisable() => All.Remove(this);

        Mode mode = Mode.Idle;
        Damageable hp;
        Transform player;
        Vector3 target;
        float modeTimer, attackTimer, speed, groundY;
        string playing;
        bool provoked;

        static PlayerController _pc;
        static Transform FindPlayer() { if (_pc == null) _pc = FindAnyObjectByType<PlayerController>(); return _pc ? _pc.transform : null; }

        void Awake()
        {
            hp = GetComponent<Damageable>();
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (animator && animator.runtimeAnimatorController == null && controller != null) animator.runtimeAnimatorController = controller;
            if (animator) animator.applyRootMotion = false;
            hp.Damaged += OnDamaged;
            hp.Died += OnDied;
            Home = transform.position;
        }

        void Start() { player = FindPlayer(); groundY = transform.position.y; SetMode(Mode.Idle, Random.Range(1f, 4f)); }

        void OnDamaged(float amount, GameObject from)
        {
            if (IsDead) return;
            provoked = true;
            Play(hitState, 0.05f);
            if (temperament == Temperament.Timid || hp.health < hp.maxHealth * FleeAt) SetMode(Mode.Flee, 8f);
            else SetMode(Mode.Chase, 15f);
        }

        void OnDied(GameObject killer)
        {
            SetMode(Mode.Dead, 0f);
            Play(deathState, 0.1f);
            if (!string.IsNullOrEmpty(deathState) && animator) { /* keep last frame */ }
            else transform.rotation *= Quaternion.Euler(0f, 0f, 90f);   // no death clip: tip over
            var carcass = gameObject.AddComponent<Carcass>();
            carcass.Init(displayName, carcassLoot);
            if (killer != null && killer.GetComponentInParent<PlayerController>() != null)
            {
                CharacterProgression.Instance?.AddSkillXp("Survival", 10f);
                CharacterProgression.Instance?.AddXp(temperament == Temperament.Predator ? 25f : 15f);
            }
        }

        void Update()
        {
            if (mode == Mode.Dead) return;
            if (player == null) { player = FindPlayer(); if (player == null) return; }
            modeTimer -= Time.deltaTime; attackTimer -= Time.deltaTime;

            float d = Vector3.Distance(transform.position, player.position);
            bool playerAlive = SurvivalStats.Instance == null || !SurvivalStats.Instance.dead;
            Think(d, playerAlive);

            switch (mode)
            {
                case Mode.Idle: speed = 0f; Play(idleState); break;
                case Mode.Wander: MoveTo(target, walkSpeed, walkState); if (Flat(target - transform.position).sqrMagnitude < 1f) SetMode(Mode.Idle, Random.Range(3f, 8f)); break;
                case Mode.Flee:
                    {
                        Vector3 away = Flat(transform.position - player.position).normalized;
                        if (away.sqrMagnitude < 0.01f) away = transform.forward;
                        MoveTo(transform.position + away * 10f, runSpeed, runState);
                        break;
                    }
                case Mode.Chase:
                    MoveTo(player.position, runSpeed, runState);
                    if (d <= attackRange) SetMode(Mode.Attack, 0f);
                    break;
                case Mode.Attack:
                    speed = 0f; Face(player.position);
                    if (d > attackRange * 1.4f) { SetMode(Mode.Chase, 10f); break; }
                    if (attackTimer <= 0f && playerAlive) { attackTimer = attackCooldown; Play(attackState, 0.05f, true); Invoke(nameof(Bite), 0.35f); }
                    else if (attackTimer < attackCooldown - 0.8f) Play(idleState);
                    break;
            }
        }

        void Think(float d, bool playerAlive)
        {
            float notice = noticeRadius * SmileSurvival.Options.Difficulty.Awareness;
            if (SurvivalClock.Instance != null && SurvivalClock.Instance.IsNight) notice += temperament == Temperament.Predator ? nightNoticeBonus : -4f;
            if (_pc != null && _pc.IsCrouching) notice *= 0.5f;
            if (_pc != null && _pc.IsSprinting) notice *= 1.4f;

            if (!playerAlive && (mode == Mode.Chase || mode == Mode.Attack)) { provoked = false; SetMode(Mode.Wander, 0f); PickWander(); return; }

            switch (mode)
            {
                case Mode.Idle:
                case Mode.Wander:
                    if (playerAlive && d < notice)
                    {
                        if (KeepsOut && InSafeZone(player.position)) { }   // Alex is safe at the farm: ignore him
                        else if (temperament == Temperament.Predator && hp.health > hp.maxHealth * FleeAt) SetMode(Mode.Chase, 20f);
                        else SetMode(Mode.Flee, Random.Range(5f, 9f));
                    }
                    else if (modeTimer <= 0f) { if (mode == Mode.Idle) { PickWander(); SetMode(Mode.Wander, 20f); } else SetMode(Mode.Idle, Random.Range(2f, 6f)); }
                    break;
                case Mode.Flee:
                    if (modeTimer <= 0f && d > notice * 1.5f) SetMode(Mode.Idle, Random.Range(2f, 5f));
                    break;
                case Mode.Chase:
                    if (KeepsOut && InSafeZone(player.position)) { provoked = false; SetMode(Mode.Wander, 20f); PickWander(); break; }   // Alex reached the farm: safe
                    if (d > giveUpRadius || (modeTimer <= 0f && !provoked && d > notice * 2f)) { provoked = false; SetMode(Mode.Idle, 3f); }
                    if (hp.health < hp.maxHealth * FleeAt && temperament != Temperament.Defensive) SetMode(Mode.Flee, 10f);
                    break;
            }
        }

        void PickWander()
        {
            if (KeepsOut && InSafeZone(transform.position))
            {
                // inside the farm zone: walk straight out of it
                Vector3 outDir = transform.position - SafeCenter; outDir.y = 0f;
                if (outDir.sqrMagnitude < 0.01f) outDir = Vector3.forward;
                Vector3 exit = SafeCenter + outDir.normalized * (SafeRadius + 40f);
                if (Ground(exit, out var ey)) { target = new Vector3(exit.x, ey, exit.z); Home = target; return; }
            }
            for (int i = 0; i < 8; i++)
            {
                Vector2 r = Random.insideUnitCircle * wanderRadius;
                Vector3 p = Home + new Vector3(r.x, 0f, r.y);
                if (KeepsOut && InSafeZone(p, 10f)) continue;
                if (Ground(p, out var y) && !UnderWater(y)) { target = new Vector3(p.x, y, p.z); return; }
            }
            target = Home;
        }

        void SetMode(Mode m, float time) { mode = m; modeTimer = time; }

        void MoveTo(Vector3 dest, float maxSpeed, string state)
        {
            speed = Mathf.MoveTowards(speed, maxSpeed, maxSpeed * 3f * Time.deltaTime);
            Face(dest);
            Vector3 next = transform.position + transform.forward * speed * Time.deltaTime;
            if (Ground(next, out var y))
            {
                if (UnderWater(y)) { transform.Rotate(0f, 120f * Time.deltaTime * 3f, 0f); return; }   // don't walk into the lake
                // cliff check: rise over run of this step. Only judged once the step is long enough - while the animal
                // is still accelerating from a stop the step is ~1 mm and any tiny bump read as a cliff (instant 90° snap)
                float step = speed * Time.deltaTime;
                if (step > 0.02f && y > groundY && (y - groundY) / step > 2.5f) { transform.Rotate(0f, 90f, 0f); return; }   // cliff
                groundY = y;
                next.y = y;
            }
            transform.position = next;
            Play(state);
            if (animator && animatorSpeedScale > 0f) animator.speed = Mathf.Clamp(speed / Mathf.Max(0.1f, state == runState ? runSpeed : walkSpeed), 0.6f, 1.4f) * animatorSpeedScale;
        }

        void Face(Vector3 p)
        {
            Vector3 to = Flat(p - transform.position);
            if (to.sqrMagnitude < 0.01f) return;
            var look = Quaternion.LookRotation(to.normalized, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, look, turnSpeed * Time.deltaTime);
        }

        void Bite()
        {
            if (mode == Mode.Dead || player == null) return;
            if (Vector3.Distance(transform.position, player.position) > attackRange * 1.5f) return;
            var stats = SurvivalStats.Instance;
            if (stats == null || stats.dead) return;
            float armor = PlayerInventory.Instance != null ? PlayerInventory.Instance.Armor : 0f;
            float dmg = attackDamage * (1f - Mathf.Clamp01(armor / 100f));
            dmg *= SmileCharacter.AlexAnimation.IncomingDamageScale(transform.position);   // dodge = 0, block from the front = reduced
            dmg *= SmileSurvival.Options.Difficulty.EnemyDamage;
            if (dmg <= 0.01f) { SmileSurvival.UI.SurvivalUI.Instance?.ToastC("Dodged!", new Color(0.6f, 0.9f, 1f)); return; }
            stats.health -= dmg;
            if (Random.value < bleedChance * (1f - Mathf.Clamp01(armor / 60f))) stats.AddBleeding(1);
            SmileSurvival.UI.SurvivalUI.Instance?.ToastC($"The {displayName.ToLower()} bites you! -{dmg:0} HP", new Color(1f, 0.45f, 0.4f));
            PlayerMelee.PlayHitReaction(transform.position, dmg);
        }

        void Play(string state, float fade = 0.2f, bool restart = false)
        {
            if (animator == null || string.IsNullOrEmpty(state) || animator.runtimeAnimatorController == null) return;
            if (!restart && playing == state) return;
            playing = state;
            if (mode != Mode.Wander && mode != Mode.Flee && mode != Mode.Chase) animator.speed = animatorSpeedScale;
            animator.CrossFadeInFixedTime(state, fade, 0, 0f);
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        static readonly RaycastHit[] hits = new RaycastHit[16];

        /// <summary>Ground height under p, ignoring this animal, other animals and the player.</summary>
        bool Ground(Vector3 p, out float y)
        {
            int n = Physics.RaycastNonAlloc(p + Vector3.up * 4f, Vector3.down, hits, 30f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue; y = p.y; bool found = false;
            for (int i = 0; i < n; i++)
            {
                var c = hits[i].collider;
                if (c.transform.IsChildOf(transform) || c.GetComponentInParent<WildAnimal>() != null || c.GetComponentInParent<PlayerController>() != null) continue;
                if (hits[i].distance < best) { best = hits[i].distance; y = hits[i].point.y; found = true; }
            }
            return found;
        }

        static bool UnderWater(float y) => SurvivalClock.Instance != null && y < SurvivalClock.Instance.waterLevel - 0.15f;
    }
}
