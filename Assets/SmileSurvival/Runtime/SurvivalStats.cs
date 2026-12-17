using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace SmileSurvival
{
    public struct StatusEffect
    {
        public string name, description, icon;
        public int severity;       // 1 mild .. 3 critical
        public bool good;
    }

    /// <summary>
    /// SCUM-inspired body simulation for Alex:
    ///  - food goes into the stomach first and is digested over time (calories, water, protein, carbs, fat, vitamins)
    ///  - calorie and water burn depend on activity, load, temperature and the Survival skill
    ///  - body temperature follows air temperature, time of day, altitude, wind, wet clothes, insulation and campfires
    ///  - stamina, fatigue (rest to recover), bleeding, food poisoning, fall damage, health regeneration and death
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class SurvivalStats : MonoBehaviour
    {
        static readonly WaitForSeconds s_afterUseWait = new WaitForSeconds(0.3f);
        public static SurvivalStats Instance { get; private set; }

        [Header("Vitals")]
        public float health = 100f;
        public float stamina = 100f;
        [System.NonSerialized] public bool holdingOn;     // set by AlexTraversal while on a wall / ladder: no regen
        [Header("Metabolism")]
        public float calories = 2600f;          // kcal energy reserve
        public float hydration = 2800f;         // ml body water
        public float stomachVolume;             // ml currently in the stomach
        public float stomachCapacity = 1400f;
        public float protein = 60f, carbs = 60f, fat = 60f, vitamins = 60f;   // 0..100 body stores
        [Header("Condition")]
        public float bodyTemperature = 37f;
        [Range(0, 1)] public float wetness;
        public float fatigue = 10f;             // 0 rested .. 100 collapsing
        public int bleeding;                    // 0 none, 1 light, 2 heavy, 3 severe
        public float poisonHours;               // food poisoning remaining (game hours)
        public bool dead;
        public bool resting;

        [Header("Development")]
        [Tooltip("OFF while making the game: hunger, thirst, nutrients, body temperature and fatigue stay at healthy values and never hurt you. " +
                 "Stamina, bleeding, fall damage and food poisoning still work. Toggle with Tools > Smile Survival > Survival Needs.")]
        public bool needsEnabled = false;
        [Tooltip("TESTING: Alex can't be hurt or die - health stays full, no bleeding or food poisoning, stamina refills. " +
                 "Toggle in Play mode with F10, or with Tools > Smile Survival > Invincible (testing).")]
        public bool invincible = true;

        /// <summary>Pins every need at a comfortable value (development mode).</summary>
        void HoldNeeds()
        {
            calories = 2600f; hydration = 2800f;
            protein = carbs = fat = vitamins = 60f;
            bodyTemperature = 37f; fatigue = 10f;
        }

        public const float MaxCalories = 4000f, MaxHydration = 3500f;

        // stomach buffer (absorbed while digesting)
        float sKcal, sWater, sProtein, sCarbs, sFat, sVit;
        float exhaustedUntilStamina;
        float lastVy; bool wasGrounded = true;
        float vomitTimer;
        CharacterController cc;
        SmileCharacter.PlayerController pc;
        PlayerInventory inv;
        CharacterProgression prog;
        SurvivalClock clock;
        float baseTimeScale;

        public event Action<string> Message;
        public event Action Died;
        public readonly List<StatusEffect> effects = new List<StatusEffect>();

        public float MaxHealth => 70f + (prog ? prog.Constitution : 3f) * 10f;
        public float MaxStamina => 60f + (prog ? prog.Constitution : 3f) * 13f;
        public float FeltTemperature { get; private set; }
        public float AirTemperature { get; private set; }
        public bool NearFire { get; private set; }
        public bool InWater { get; private set; }
        /// <summary>Set while Alex sits in a sealed vehicle (his mech / submarine): no water, no wetness.</summary>
        public static bool InSealedVehicle;
        public float Activity { get; private set; } = 1f;
        public bool Exhausted => stamina <= 0.5f || exhaustedUntilStamina > 0f;
        public float StomachFill => stomachVolume / stomachCapacity;

        SmileCharacter.AlexTraversal traversal;
        bool warnedCold, warnedSwim;

        void Awake()
        {
            Instance = this;
            cc = GetComponent<CharacterController>();
            pc = GetComponent<SmileCharacter.PlayerController>();
            traversal = GetComponent<SmileCharacter.AlexTraversal>();
        }

        void Start()
        {
            inv = PlayerInventory.Instance; prog = CharacterProgression.Instance; clock = SurvivalClock.Instance;
            if (inv) inv.Changed += () => gearTimer = 0f;   // equip / drop: refresh weight & insulation next frame
            health = MaxHealth; stamina = MaxStamina;
            if (clock) baseTimeScale = clock.timeScale;
        }

        void Update()
        {
            if (UnityEngine.InputSystem.Keyboard.current != null && UnityEngine.InputSystem.Keyboard.current.f10Key.wasPressedThisFrame)   // F9 is quickload
            { invincible = !invincible; Say(invincible ? "Invincible ON (testing)" : "Invincible OFF"); }
            if (invincible) KeepAlive();
            if (dead) return;
            if (clock == null) clock = SurvivalClock.Instance;
            float dt = Time.deltaTime;
            float gh = clock ? clock.GameHoursThisFrame : dt * 20f / 3600f;

            bool swimming = traversal && traversal.Current == SmileCharacter.AlexTraversal.Mode.Swim && !InSealedVehicle;
            float speed = swimming ? traversal.SwimVelocity : pc ? pc.CurrentSpeed : 0f;
            bool sprinting = pc && pc.IsSprinting;
            bool moving = speed > 0.2f;
            RefreshGearCache(dt);
            float enc = cEnc;

            // ---- activity level (1 = resting metabolism)
            Activity = resting ? 0.8f : speed < 0.2f ? 1f : speed < 2.5f ? 1.4f : sprinting ? 3.4f : 2.2f;
            if (swimming) Activity = traversal.SwimBurst ? 5f : moving ? 3f : 1.6f;
            if (moving) Activity *= 1f + Mathf.Max(0f, enc - 0.4f) * 0.8f;

            // ---- environment
            AirTemperature = clock ? clock.AirTemperatureAt(transform.position) : 15f;
            float fire = HeatSource.HeatAt(transform.position, out bool nearFire);
            NearFire = nearFire;
            // real water only: lake / river / flooded-cave swim volumes (the old "below sea level = wet" rule soaked Alex in
            // dry caves under the map), and nothing gets wet inside a sealed cockpit (Alex's mech under water)
            float depth = 0f;
            if (!InSealedVehicle && SmileCharacter.SmileWaterVolume.At(transform.position, out float waterTop) != null)
                depth = Mathf.Max(0f, waterTop - transform.position.y);
            InWater = depth > 0.08f || swimming;
            float immersion = swimming ? 1f : Mathf.InverseLerp(0.08f, 1.3f, depth);
            var weather = SmileWeather.SmileWeatherRunner.Active;
            float rain = weather && !InSealedVehicle ? weather.State.Rain * (1f - weather.Shelter) : 0f;
            float insul = cInsul;
            float waterproof = Mathf.Clamp01(cWaterproof);
            float wind = clock ? clock.wind : 0.3f;
            float resilience = prog ? prog.PerkRaw("Resilience") : 0f;
            FeltTemperature = AirTemperature + fire + insul + (Activity - 1f) * 2.5f
                              - immersion * 7f - wetness * 9f * (1f - waterproof * 0.7f)
                              - wind * 5f * Mathf.Clamp01(1f - insul / 18f)
                              + resilience;

            // ---- wetness
            float soak = Mathf.Max(immersion, rain * (1f - 0.9f * waterproof));
            float drying = 0.35f + Mathf.Max(0f, AirTemperature) * 0.03f + (nearFire ? 3f : 0f);
            float uptake = immersion > 0f ? 0.5f * immersion : rain * 0.018f;
            wetness = Mathf.MoveTowards(wetness, soak, wetness < soak ? dt * uptake : gh * drying);
            if (needsEnabled && !warnedCold && wetness > 0.4f && bodyTemperature < 36.3f)
            {
                warnedCold = true;
                Say("Alex: My socks are a lake. Time to find a fire.");
            }
            if (wetness < 0.2f || bodyTemperature > 36.7f) warnedCold = false;

            // ---- body temperature
            float target = 37f;
            if (FeltTemperature < 18f) target = 37f - (18f - FeltTemperature) * 0.2f;
            else if (FeltTemperature > 28f) target = 37f + (FeltTemperature - 28f) * 0.15f;
            float tempSeverity = Mathf.Abs(target - 37f) > Mathf.Abs(bodyTemperature - 37f) ? SmileSurvival.Options.Difficulty.Cold : 1f;   // only drifting AWAY from 37 °C is scaled
            bodyTemperature = Mathf.MoveTowards(bodyTemperature, Mathf.Clamp(target, 30f, 42f), gh * (target < bodyTemperature ? 0.7f + 2.4f * immersion : nearFire ? 3f : 1.2f) * tempSeverity);

            // ---- metabolism
            float survival = prog ? prog.Perk("Survival") : 0f;
            float shiver = bodyTemperature < 36.5f ? 1.4f : 1f;
            float kcalBurn = 95f * Activity * shiver * (1f - survival) * gh * SmileSurvival.Options.Difficulty.Hunger;
            float sweat = bodyTemperature > 37.4f ? 1.8f : 1f;
            float waterLoss = 115f * Mathf.Pow(Activity, 0.8f) * sweat * (1f - survival) * gh * SmileSurvival.Options.Difficulty.Thirst;
            calories = Mathf.Clamp(calories - kcalBurn, 0f, MaxCalories);
            hydration = Mathf.Clamp(hydration - waterLoss, 0f, MaxHydration);
            protein = Mathf.Max(0f, protein - 1.1f * gh * Activity);
            carbs = Mathf.Max(0f, carbs - 1.6f * gh * Activity);
            fat = Mathf.Max(0f, fat - 0.7f * gh);
            vitamins = Mathf.Max(0f, vitamins - 0.6f * gh);
            Digest(gh);

            // ---- stamina
            float endurance = prog ? prog.Perk("Endurance") : 0f;
            float regenMul = (calories < 400f ? 0.4f : 1f) * (hydration < 500f ? 0.5f : 1f) * (carbs < 15f ? 0.6f : 1f) * (fatigue > 80f ? 0.5f : 1f);
            if (swimming)
            {
                if (traversal.SwimBurst)
                    stamina -= 8f * (1f - endurance) * (1f + enc * 0.5f) * dt * SmileSurvival.Options.Difficulty.StaminaDrain;
                else stamina += (moving ? 1.6f : 7f) * regenMul * dt;
                if (!warnedSwim && stamina < MaxStamina * 0.2f)
                {
                    warnedSwim = true;
                    Say("Low stamina. Stop sprinting or tread water to recover.");
                }
            }
            else if (sprinting) stamina -= 11f * (1f - endurance) * (1f + Mathf.Max(0f, enc - 0.6f) * 1.5f) * dt * SmileSurvival.Options.Difficulty.StaminaDrain;
            else if (pc && !pc.IsGroundedPublic) { }
            else if (!holdingOn) stamina += (moving ? 6f : 11f) * regenMul * dt;
            stamina = Mathf.Clamp(stamina, 0f, MaxStamina * Mathf.Lerp(1f, 0.6f, Mathf.InverseLerp(60f, 100f, fatigue)));
            if (!swimming || stamina > MaxStamina * 0.65f) warnedSwim = false;
            if (stamina <= 0.5f) exhaustedUntilStamina = MaxStamina * 0.25f;
            if (exhaustedUntilStamina > 0f && stamina >= exhaustedUntilStamina) exhaustedUntilStamina = 0f;

            // ---- fatigue / resting
            if (resting) fatigue = Mathf.Max(0f, fatigue - 14f * gh);
            else fatigue = Mathf.Min(100f, fatigue + (2.6f + (Activity - 1f) * 0.8f) * gh * SmileSurvival.Options.Difficulty.Fatigue);
            if (resting && (InWater || moving || fatigue <= 0f)) SetResting(false);

            if (!needsEnabled) HoldNeeds();

            // ---- injuries & illness
            HandleFall();
            if (bleeding > 0) health -= bleeding * bleeding * 9f * gh * SmileSurvival.Options.Difficulty.Bleed;
            if (poisonHours > 0f)
            {
                poisonHours -= gh; health -= 2.5f * gh * SmileSurvival.Options.Difficulty.Bleed;
                vomitTimer -= gh;
                if (vomitTimer <= 0f) { Vomit(); vomitTimer = UnityEngine.Random.Range(0.6f, 1.6f); }
            }

            // ---- health from condition
            float dmg = 0f;
            if (calories < 150f) dmg += 6f;
            if (hydration < 250f) dmg += 11f;
            if (bodyTemperature < 35f) dmg += (35f - bodyTemperature) * 7f;
            if (bodyTemperature > 39.5f) dmg += (bodyTemperature - 39.5f) * 9f;
            if (vitamins < 5f) dmg += 1.5f;
            health -= dmg * gh * SmileSurvival.Options.Difficulty.Condition;
            bool canHeal = dmg == 0f && bleeding == 0 && poisonHours <= 0f && calories > 700f && hydration > 900f;
            if (canHeal) health += (3f + protein * 0.04f) * (resting ? 3f : 1f) * (1f + (prog ? prog.Perk("Medical") * 0.5f : 0f)) * gh * SmileSurvival.Options.Difficulty.Regen;
            health = Mathf.Min(health, MaxHealth);

            // ---- movement modifiers
            if (pc)
            {
                float mul = 1f;
                if (enc > 1f) mul *= Mathf.Lerp(1f, 0.45f, Mathf.Clamp01((enc - 1f) / 0.5f));
                if (fatigue > 85f) mul *= 0.85f;
                if (bodyTemperature < 35.5f) mul *= 0.85f;
                if (health < MaxHealth * 0.2f) mul *= 0.8f;
                pc.speedMultiplier = mul;
                pc.sprintMultiplier = 1f + (prog ? prog.Perk("Running") : 0f);
                pc.crouchMultiplier = 1f + (prog ? prog.Perk("Stealth") : 0f);
                pc.canSprint = !Exhausted && enc < 1.25f && bleeding < 3;
            }

            // ---- training (use-based progression)
            Train(dt, gh, sprinting, moving, enc);

            if (inv) { spoilHours += gh * SmileSurvival.Options.Difficulty.Spoil; spoilTimer += dt; if (spoilTimer >= 1f) { inv.Tick(spoilHours); spoilHours = 0f; spoilTimer = 0f; } }
            effectsTimer -= dt;
            if (effectsTimer <= 0f) { effectsTimer = 0.25f; UpdateEffects(); }
            if (health <= 0f) Die();
        }

        // Gear-derived values (LINQ over the inventory) only change when items change: refresh a few times a second, not every frame.
        float cEnc, cInsul, cWaterproof, gearTimer, effectsTimer, spoilHours, spoilTimer;
        void RefreshGearCache(float dt)
        {
            gearTimer -= dt;
            if (gearTimer > 0f) return;
            gearTimer = 0.5f;
            cEnc = inv ? inv.Encumbrance : 0f;
            cInsul = inv ? inv.Insulation : 0f;
            cWaterproof = inv ? inv.Waterproof : 0f;
        }

        void Digest(float gh)
        {
            if (stomachVolume <= 0.01f) { stomachVolume = 0f; return; }
            float f = Mathf.Clamp01(420f * gh / stomachVolume);
            float kcal = sKcal * f, water = sWater * f;
            calories = Mathf.Clamp(calories + kcal, 0f, MaxCalories);
            hydration = Mathf.Clamp(hydration + water, 0f, MaxHydration);
            protein = Mathf.Min(100f, protein + sProtein * f * 0.9f);
            carbs = Mathf.Min(100f, carbs + sCarbs * f * 0.45f);
            fat = Mathf.Min(100f, fat + sFat * f * 1.1f);
            vitamins = Mathf.Min(100f, vitamins + sVit * f);
            sKcal -= kcal; sWater -= water; sProtein -= sProtein * f; sCarbs -= sCarbs * f; sFat -= sFat * f; sVit -= sVit * f;
            stomachVolume -= stomachVolume * f;
        }

        void Vomit()
        {
            Say("You vomit.");
            hydration = Mathf.Max(0f, hydration - 250f);
            sKcal *= 0.2f; sWater *= 0.2f; stomachVolume *= 0.2f;
            stamina *= 0.5f;
        }

        void HandleFall()
        {
            // controller off = Alex is carried (sitting in his mech, teleported): no fall to measure
            if (!cc.enabled || (traversal && traversal.Current == SmileCharacter.AlexTraversal.Mode.Swim)) { wasGrounded = true; lastVy = 0f; return; }
            bool grounded = cc.isGrounded;
            if (grounded && !wasGrounded && lastVy < -11f)
            {
                float impact = -lastVy - 11f;
                float dmg = impact * impact * 1.6f * SmileSurvival.Options.Difficulty.Fall;
                if (dmg >= 0.5f)   // Fall damage world setting can scale this down to nothing
                {
                    health -= dmg;
                    Say($"Hard landing! -{dmg:0} health");
                    if (impact > 4f && UnityEngine.Random.value < 0.5f) AddBleeding(1);
                }
            }
            wasGrounded = grounded;
            lastVy = cc.velocity.y;
        }

        public void AddBleeding(int amount)
        {
            bleeding = Mathf.Clamp(bleeding + amount, 0, 3);
            if (amount > 0) Say(bleeding >= 2 ? "You are bleeding heavily!" : "You are bleeding.");
        }

        float trainTimer;
        void Train(float dt, float gh, bool sprinting, bool moving, float enc)
        {
            if (prog == null) return;
            trainTimer += dt;
            if (trainTimer < 1f) return;
            float t = trainTimer; trainTimer = 0f;
            if (moving && traversal && traversal.Current == SmileCharacter.AlexTraversal.Mode.Swim)
                prog.AddSkillXp("Endurance", (traversal.SwimBurst ? 0.9f : 0.35f) * t);
            else if (sprinting)
            {
                prog.AddSkillXp("Running", 0.9f * t);
                prog.TrainAttribute(Attribute.Constitution, 0.0006f * t);
                if (stamina < MaxStamina * 0.3f) prog.AddSkillXp("Endurance", 1.4f * t);
            }
            if (moving && enc > 0.6f)
            {
                prog.AddSkillXp("Hauling", 0.8f * t * enc);
                prog.TrainAttribute(Attribute.Strength, 0.0005f * t * enc);
            }
            if (moving && pc && pc.IsCrouching) { prog.AddSkillXp("Stealth", 0.6f * t); prog.TrainAttribute(Attribute.Dexterity, 0.0002f * t); }
            if (bodyTemperature < 36.2f || calories < 800f || hydration < 900f) prog.AddSkillXp("Resilience", 0.5f * t);
            prog.AddSkillXp("Survival", 0.05f * t);
        }

        // ---------------- consumption ----------------
        Coroutine using_;
        public bool IsUsingItem => using_ != null;

        /// <summary>Eat / drink / apply an item from the inventory (plays Alex's eat or drink animation).</summary>
        public bool TryUse(ItemStack s)
        {
            if (dead || s == null || using_ != null) return false;
            var d = s.Def; if (d == null) return false;
            if (!d.IsConsumable && string.IsNullOrEmpty(d.teachesSkill) && string.IsNullOrEmpty(d.teachesRecipe) && string.IsNullOrEmpty(d.placePrefab)) return false;
            if (Cooldowns.Left(d.id) > 0f) { Say($"{d.displayName} ready in {Cooldowns.Left(d.id):0}s"); return false; }
            if (!string.IsNullOrEmpty(d.placePrefab)) { BuildMode.Begin(s); return true; }   // hologram placement
            if (d.volume > 0f && stomachVolume + d.volume / Mathf.Max(1, d.maxCharges) > stomachCapacity * 1.05f) { Say("You are too full to eat that."); return false; }
            if (d.water > 0 && d.kcal <= 0 && s.charges <= 0) { Say($"The {d.displayName.ToLower()} is empty."); return false; }
            using_ = StartCoroutine(UseRoutine(s));
            return true;
        }

        IEnumerator UseRoutine(ItemStack s)
        {
            var d = s.Def;
            if (pc) { pc.IsBusy = true; if (pc.animator && !string.IsNullOrEmpty(d.useAnimation)) pc.animator.CrossFadeInFixedTime(d.useAnimation, 0.15f, 0); }
            float t = d.useSeconds * (d.category == ItemCategory.Medical && prog ? 1f - prog.Perk("Medical") * 0.5f : 1f);
            yield return new WaitForSeconds(Mathf.Max(0.2f, t));
            Apply(s);
            yield return s_afterUseWait;
            if (pc) pc.IsBusy = false;
            using_ = null;
        }

        /// <summary>Applies an item's effects immediately (no animation) - used when the Eat/Drink loot move already played it.</summary>
        public void Apply(ItemStack s)
        {
            var d = s.Def;
            if (!string.IsNullOrEmpty(d.placePrefab))
            {
                if (d.placePrefab == "campfire") HeatSource.SpawnCampfire(transform.position + transform.forward * 1.4f);
                else if (d.placePrefab == "crate") WorldContainer.SpawnCrate(transform.position + transform.forward * 1.3f, transform.rotation);
                Say($"Placed {d.displayName}");
                inv.RemoveOne(s);
                prog?.AddSkillXp("Survival", 6f);
                return;
            }
            Cooldowns.Start(d);
            if (!string.IsNullOrEmpty(d.teachesRecipe))
            {
                var learned = RecipeBook.Instance ? RecipeBook.Instance.Read(d) : new System.Collections.Generic.List<string>();
                Say(learned.Count > 0 ? $"Blueprint learned: {string.Join(", ", learned)}" : "You already know everything on this blueprint.");
                if (learned.Count > 0) { prog?.TrainAttribute(Attribute.Intelligence, 0.05f); inv.RemoveOne(s); }
                return;
            }
            if (!string.IsNullOrEmpty(d.teachesSkill))
            {
                prog?.AddSkillXp(d.teachesSkill, d.teachesXp);
                prog?.TrainAttribute(Attribute.Intelligence, 0.05f);
                Say($"You read {d.displayName}. {d.teachesSkill} +{d.teachesXp:0} XP");
                inv.RemoveOne(s);
                return;
            }

            float portion = 1f / Mathf.Max(1, d.maxCharges);
            bool cooked = s.id.StartsWith("cooked") || s.id.Contains("roast") || s.id.Contains("tea") || s.id.Contains("soup");
            float cookBonus = cooked && prog ? 1f + prog.Perk("Cooking") : 1f;
            float fresh = s.Freshness;
            float spoilMul = s.Spoiled ? 0.4f : Mathf.Lerp(0.7f, 1f, fresh);
            sKcal += d.kcal * portion * cookBonus * spoilMul;
            sWater += d.water * portion;
            sProtein += d.protein * portion; sCarbs += d.carbs * portion; sFat += d.fat * portion; sVit += d.vitamins * portion * spoilMul;
            stomachVolume += (d.volume > 0 ? d.volume : d.water) * portion;
            float medical = prog ? 1f + prog.Perk("Medical") : 1f;
            health = Mathf.Min(MaxHealth, health + d.health * portion * (d.category == ItemCategory.Medical ? medical : 1f));
            stamina = Mathf.Min(MaxStamina, stamina + d.stamina * portion);
            fatigue = Mathf.Clamp(fatigue - d.fatigue * portion, 0f, 100f);
            bodyTemperature = Mathf.Clamp(bodyTemperature + d.warmth * portion, 30f, 42f);
            if (d.stopsBleeding && bleeding > 0) { bleeding = Mathf.Max(0, bleeding - (prog && prog.SkillLevel("Medical") >= 8 ? 2 : 1)); Say(bleeding == 0 ? "Bleeding stopped." : "Bleeding reduced."); }
            if (d.curesPoisoning && poisonHours > 0f) { poisonHours = 0f; Say("You feel better."); }

            float poison = d.poisonChance + (s.dirtyWater ? 0.25f : 0f) + (s.Spoiled ? 0.5f : 0f);
            poison *= 1f - (prog ? prog.Perk("Resilience") * 0.5f + prog.Perk("Survival") : 0f);
            if (UnityEngine.Random.value < poison) { poisonHours = Mathf.Max(poisonHours, UnityEngine.Random.Range(3f, 7f)); vomitTimer = 0.8f; Say("You feel sick... food poisoning."); }

            if (d.category == ItemCategory.Medical) prog?.AddSkillXp("Medical", 8f);
            if (cooked) prog?.AddSkillXp("Cooking", 2f);
            prog?.AddSkillXp("Survival", 1f);

            string verb = d.category == ItemCategory.Drink || (d.water > 0 && d.kcal <= 0) ? "Drank" : d.category == ItemCategory.Medical ? "Used" : "Ate";
            Say($"{verb} {d.displayName.ToLower()}");

            s.charges--;
            if (s.charges <= 0)
            {
                if (!string.IsNullOrEmpty(d.refillWith)) { s.charges = 0; s.dirtyWater = false; inv.NotifyChanged(); }   // bottle stays, empty
                else
                {
                    if (s.count > 1) s.charges = d.maxCharges;
                    var empty = d.emptyBecomes;
                    inv.RemoveOne(s);
                    if (!string.IsNullOrEmpty(empty)) inv.Give(empty, 1, quiet: true);
                }
            }
            inv.NotifyChanged();
        }

        /// <summary>Drinking straight from the lake (Drink [H] at the water).</summary>
        public void DrinkFromSource(bool dirty)
        {
            float amount = 400f;
            sWater += amount; stomachVolume += amount;
            if (dirty && UnityEngine.Random.value < 0.12f * (1f - (prog ? prog.Perk("Survival") * 2f : 0f))) { poisonHours = Mathf.Max(poisonHours, 3f); vomitTimer = 1f; Say("The lake water made you sick."); }
            bodyTemperature = Mathf.Max(30f, bodyTemperature - 0.15f);
            // refill bottles while we're here
            int filled = 0;
            if (inv)
                foreach (var st in inv.AllStacks)
                    if (st.Def != null && st.Def.refillWith == "water" && st.charges < st.Def.maxCharges) { st.charges = st.Def.maxCharges; st.dirtyWater = true; filled++; }
            prog?.AddSkillXp("Survival", 1f);
            Say(filled > 0 ? $"Drank from the lake and filled {filled} bottle{(filled > 1 ? "s" : "")} (boil before drinking!)" : "Drank from the lake");
            inv?.NotifyChanged();
        }

        public void SetResting(bool on)
        {
            if (dead || on == resting) return;
            if (on && InWater) { Say("Get to dry ground before resting."); return; }
            resting = on;
            if (clock) clock.timeScale = on ? baseTimeScale * 8f : baseTimeScale;
            if (pc) pc.InputBlockedByRest = on;
            if (pc && pc.animator) { bool layered = System.Array.Exists(pc.animator.parameters, p => p.name == "Resting"); pc.animator.SetBool(layered ? "Resting" : "Crouch", on); }   // layered Animator: AlexAnimation sits / warms hands
            Say(on ? "Resting... (move to stop)" : "You stop resting.");
        }

        void KeepAlive()
        {
            health = MaxHealth; stamina = MaxStamina; bleeding = 0; poisonHours = 0f;
            exhaustedUntilStamina = 0f;
        }

        void LateUpdate() { if (invincible && !dead) KeepAlive(); }

        void Die()
        {
            if (invincible) { KeepAlive(); return; }
            dead = true; health = 0f;
            SetResting(false);
            if (pc) { pc.IsBusy = true; }
            Say("Alex has died.");
            Died?.Invoke();
        }

        public void Respawn()
        {
            dead = false;
            health = MaxHealth * 0.6f; stamina = MaxStamina * 0.5f;
            calories = Mathf.Max(calories, 1500f); hydration = Mathf.Max(hydration, 1500f);
            bodyTemperature = 37f; wetness = 0f; bleeding = 0; poisonHours = 0f; fatigue = 30f;
            if (pc) pc.IsBusy = false;
            Say("You wake up, weak but alive.");
        }

        void Say(string m) => Message?.Invoke(m);

        // ---------------- save / load ----------------
        public StatsRec Capture() => new StatsRec
        {
            health = health, stamina = stamina, calories = calories, hydration = hydration, stomachVolume = stomachVolume,
            protein = protein, carbs = carbs, fat = fat, vitamins = vitamins, bodyTemperature = bodyTemperature, wetness = wetness,
            fatigue = fatigue, poisonHours = poisonHours, bleeding = bleeding, dead = dead,
            sKcal = sKcal, sWater = sWater, sProtein = sProtein, sCarbs = sCarbs, sFat = sFat, sVit = sVit,
        };

        public void Restore(StatsRec r)
        {
            if (r == null) return;
            SetResting(false);
            health = r.health; stamina = r.stamina; calories = r.calories; hydration = r.hydration; stomachVolume = r.stomachVolume;
            protein = r.protein; carbs = r.carbs; fat = r.fat; vitamins = r.vitamins; bodyTemperature = r.bodyTemperature > 0 ? r.bodyTemperature : 37f;
            wetness = r.wetness; fatigue = r.fatigue; poisonHours = r.poisonHours; bleeding = r.bleeding;
            sKcal = r.sKcal; sWater = r.sWater; sProtein = r.sProtein; sCarbs = r.sCarbs; sFat = r.sFat; sVit = r.sVit;
            dead = false;
            if (pc) pc.IsBusy = false;
            if (r.dead || health <= 0f) { health = 0f; Die(); }
        }

        void UpdateEffects()
        {
            effects.Clear();
            void E(string n, int sev, string icon, string desc, bool good = false) => effects.Add(new StatusEffect { name = n, severity = sev, icon = icon, description = desc, good = good });

            if (calories < 150f) E("Starving", 3, "food", "No energy left - you are losing health.");
            else if (calories < 600f) E("Very hungry", 2, "food", "Energy reserves are low. Stamina regenerates slower.");
            else if (calories < 1200f) E("Hungry", 1, "food", "You should eat something.");
            if (hydration < 250f) E("Dehydrated", 3, "water", "Severe dehydration - you are losing health fast.");
            else if (hydration < 700f) E("Very thirsty", 2, "water", "Drink water soon.");
            else if (hydration < 1300f) E("Thirsty", 1, "water", "You could use a drink.");
            if (bodyTemperature < 35f) E("Hypothermia", 3, "cold", "Dangerously cold. Find a fire, dry clothes, shelter.");
            else if (bodyTemperature < 36.2f) E("Cold", 2, "cold", "You are shivering - burning extra calories.");
            else if (FeltTemperature < 12f && bodyTemperature < 36.8f) E("Chilly", 1, "cold", "Put on warmer clothes or move closer to a fire.");
            if (bodyTemperature > 39.5f) E("Heatstroke", 3, "hot", "Overheating! Rest in the shade and drink.");
            else if (bodyTemperature > 38f) E("Overheated", 2, "hot", "Sweating heavily - losing water faster.");
            if (NearFire && !InWater && wetness > 0.1f) E("Drying by fire", 1, "wet", "Stay near the fire to dry your clothes and warm up.");
            else if (wetness > 0.5f) E("Soaked", 2, "wet", "Wet clothes chill you to the bone.");
            else if (wetness > 0.1f) E("Damp", 1, "wet", "Your clothes are drying.");
            if (bleeding > 0) E(bleeding >= 3 ? "Severe bleeding" : bleeding == 2 ? "Heavy bleeding" : "Bleeding", bleeding, "blood", "Use a bandage or rag to stop the bleeding.");
            if (poisonHours > 0f) E("Food poisoning", 2, "sick", $"Nausea and vomiting. About {poisonHours:0} h left. Medicine helps.");
            if (fatigue > 85f) E("Exhausted", 3, "sleep", "You need rest badly. Max stamina reduced, you move slower.");
            else if (fatigue > 60f) E("Tired", 1, "sleep", "Rest soon (Body tab > Rest, or press Z).");
            if (inv && cEnc > 1f) E(cEnc > 1.25f ? "Overloaded" : "Encumbered", cEnc > 1.25f ? 3 : 2, "weight", "Too much weight: slower, no sprinting when overloaded. Drop something.");
            if (Exhausted) E("Out of breath", 1, "stamina", "Wait for your stamina to recover.");
            if (protein < 10f) E("Protein deficiency", 1, "food", "Muscle recovery is slow. Eat meat, fish, nuts or canned food.");
            if (vitamins < 10f) E("Vitamin deficiency", 2, "food", "Eat fruit and vegetables.");
            if (stomachVolume > stomachCapacity * 0.9f) E("Stuffed", 1, "food", "Your stomach is full.");
            if (NearFire) E("Warmed by fire", 1, "fire", "The fire warms you and dries your clothes.", true);
            if (resting) E("Resting", 1, "sleep", "Time passes faster. Health and fatigue recover.", true);
            if (calories > 2500f && hydration > 2500f && protein > 50f && vitamins > 50f) E("Well fed", 1, "food", "Health regenerates faster.", true);
        }
    }
}
