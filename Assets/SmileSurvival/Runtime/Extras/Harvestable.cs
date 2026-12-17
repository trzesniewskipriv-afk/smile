using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace SmileSurvival
{
    /// <summary>
    /// A resource node you hit with the melee attack (ported from NorthKit's Harvestable / HarvestRouter):
    /// trees give logs + sticks + resin, rocks give stones + flint, scrap heaps give metal.
    /// Needs the right tool tag (axe / pickaxe / crowbar) for full yield; bare hands get a little.
    /// Shakes on every hit, falls / crumbles when depleted and grows back after respawnHours of game time.
    /// </summary>
    [RequireComponent(typeof(SmileWildlife.Damageable))]
    public class Harvestable : MonoBehaviour
    {
        public static readonly List<Harvestable> All = new List<Harvestable>();

        public string displayName = "Pine";
        [Tooltip("axe, pickaxe, crowbar... empty = anything")] public string toolTag = "axe";
        public float hitPoints = 120f;
        [Tooltip("Dropped on every hit that lands (split over the node's life).")] public List<LootTable.Entry> perHit = new List<LootTable.Entry>();
        [Tooltip("Bonus when the node is depleted.")] public List<LootTable.Entry> onDepleted = new List<LootTable.Entry>();
        [Range(0, 1)] public float bareHandsYield = 0.25f;
        public float respawnHours = 48f;
        public string skill = "Survival";
        public float xpPerHit = 2f;

        SmileWildlife.Damageable dmg;
        Vector3 basePos; Quaternion baseRot; Vector3 baseScale;
        [System.NonSerialized] public float respawnAt = -1f;
        public bool Depleted => respawnAt >= 0;

        void Awake()
        {
            dmg = GetComponent<SmileWildlife.Damageable>();
            dmg.maxHealth = dmg.health = hitPoints;
            basePos = transform.position; baseRot = transform.rotation; baseScale = transform.localScale;
            dmg.Damaged += OnHit;
            dmg.Died += _ => Deplete();
        }
        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        static float Hours => SurvivalClock.Instance ? SurvivalClock.Instance.day * 24f + SurvivalClock.Instance.hour : Time.time / 3600f;

        void OnHit(float amount, GameObject attacker)
        {
            var inv = PlayerInventory.Instance; if (inv == null || attacker == null || !attacker.GetComponentInParent<PlayerInventory>()) return;
            bool tool = string.IsNullOrEmpty(toolTag) || inv.HasTool(toolTag);
            if (!tool) Hints.Show("harvest_tool_" + toolTag, $"Use a <b>{toolTag}</b> on the {displayName.ToLower()} for a proper yield.");
            float yield = tool ? 1f : bareHandsYield;
            foreach (var e in perHit)
            {
                if (Random.value > yield * Mathf.Clamp01(e.weight)) continue;
                Give(inv, e.id, Random.Range(e.min, e.max + 1));
            }
            if (tool) { var t = inv.FindTool(toolTag); if (t != null && t.Def.maxDurability > 0) t.durability -= 0.5f; }
            CharacterProgression.Instance?.AddSkillXp(skill, xpPerHit);
            StopAllCoroutines(); StartCoroutine(Shake());
        }

        void Give(PlayerInventory inv, string id, int n)
        {
            if (n <= 0 || ItemDatabase.Instance?.Get(id) == null) return;
            int left = inv.Give(id, n, true);
            if (left > 0) WorldContainer.Drop(transform.position + Vector3.up * 0.3f, new ItemStack(id, left));
            UI.SurvivalUI.Instance?.Pickup(id, n - left);
        }

        IEnumerator Shake()
        {
            for (float t = 0; t < 0.25f; t += Time.deltaTime)
            {
                float k = (1f - t / 0.25f) * 1.2f;
                transform.rotation = baseRot * Quaternion.Euler(Mathf.Sin(t * 70f) * k, 0, Mathf.Cos(t * 60f) * k);
                yield return null;
            }
            transform.rotation = baseRot;
        }

        void Deplete()
        {
            var inv = PlayerInventory.Instance;
            if (inv) foreach (var e in onDepleted) Give(inv, e.id, Random.Range(e.min, e.max + 1));
            respawnAt = Hours + respawnHours * SmileSurvival.Options.Difficulty.Regrow;
            StopAllCoroutines(); StartCoroutine(Fall());
        }

        IEnumerator Fall()
        {
            var col = GetComponentsInChildren<Collider>();
            foreach (var c in col) c.enabled = false;
            for (float t = 0; t < 1.2f; t += Time.deltaTime)
            {
                float k = t / 1.2f;
                transform.localScale = Vector3.Lerp(baseScale, baseScale * 0.05f, k * k);
                transform.rotation = baseRot * Quaternion.Euler(k * 80f, 0, 0);
                yield return null;
            }
            foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = false;
        }

        void Update()
        {
            if (Depleted && Hours >= respawnAt) Regrow();
        }

        public void Regrow()
        {
            respawnAt = -1f;
            transform.SetPositionAndRotation(basePos, baseRot); transform.localScale = baseScale;
            foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = true;
            foreach (var c in GetComponentsInChildren<Collider>()) c.enabled = true;
            dmg.health = dmg.maxHealth;
        }

        /// <summary>Instantly deplete without loot (save load).</summary>
        public void SetDepleted(float until)
        {
            respawnAt = until; dmg.health = 0f;
            foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = false;
            foreach (var c in GetComponentsInChildren<Collider>()) c.enabled = false;
        }
    }
}
