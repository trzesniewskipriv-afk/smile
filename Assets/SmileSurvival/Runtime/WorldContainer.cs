using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SmileSurvival
{
    /// <summary>A grid container in the world: a pile of dropped items, a crate, a stash. Shown in the inventory's "Vicinity" panel.</summary>
    public class WorldContainer : MonoBehaviour
    {
        public static readonly List<WorldContainer> All = new List<WorldContainer>();

        public string title = "Ground";
        public int width = 8, height = 6;
        public bool destroyWhenEmpty = true;      // piles vanish once looted
        public List<ItemAmount> initialItems = new List<ItemAmount>();
        [Header("Random loot (Devion ItemGenerator)")]
        public LootTable lootTable;
        public List<LootTable.Entry> lootEntries = new List<LootTable.Entry>();
        [Min(0)] public int lootRollsMin = 2, lootRollsMax = 4;
        [Range(0, 1)] public float lootLuck;
        [Tooltip("In-game hours until an emptied container refills (0 = never).")] public float respawnHours;
        [Header("Lock (Devion Lock)")]
        public bool locked;
        [Tooltip("Key item id that opens it. Empty = only lockpicks.")] public string keyId;
        [Range(0, 1)] public float pickDifficulty = 0.5f;
        [System.NonSerialized] public float refillAt = -1f;
        public GridContainer Grid { get; private set; }
        [System.NonSerialized] public string sceneId;     // set for containers that are part of the scene (save system)
        [System.NonSerialized] public string spawnKind;   // "pile" / "crate" for ones created at runtime

        void Awake()
        {
            Grid = new GridContainer(title, width, height);
            foreach (var a in initialItems) Grid.AutoAdd(Rarities.Generate(a.id, a.count));
            RollLoot();
            Grid.Changed += () =>
            {
                if (destroyWhenEmpty && Grid.items.Count == 0) Destroy(gameObject, 0.05f);
                else if (respawnHours > 0 && Grid.items.Count == 0 && refillAt < 0) refillAt = Hours + respawnHours * SmileSurvival.Options.Difficulty.LootRespawn;
            };
        }

        static float Hours => SurvivalClock.Instance ? SurvivalClock.Instance.day * 24f + SurvivalClock.Instance.hour : Time.time / 3600f;

        void RollLoot()
        {
            if (lootTable) lootTable.Fill(Grid);
            LootTable.Roll(lootEntries, lootRollsMin, lootRollsMax, lootLuck, Grid);
        }

        void Update()
        {
            if (refillAt >= 0 && Hours >= refillAt) { refillAt = -1f; if (Grid.items.Count == 0) { RollLoot(); Grid.NotifyChanged(); } }
        }

        /// <summary>Key or lockpick. Empty string = opened.</summary>
        public string TryUnlock(PlayerInventory inv)
        {
            if (!locked) return "";
            var key = inv.AllStacks.FirstOrDefault(s => s.Def != null && !string.IsNullOrEmpty(keyId) && s.Def.opensLock == keyId);
            if (key != null) { locked = false; Grid.NotifyChanged(); return ""; }
            var pick = inv.AllStacks.FirstOrDefault(s => s.Def != null && s.Def.opensLock == "any");
            if (pick == null) return string.IsNullOrEmpty(keyId) ? "Locked. You need a lockpick." : $"Locked. Needs the {ItemDatabase.Instance?.Get(keyId)?.displayName ?? keyId} or a lockpick.";
            var prog = CharacterProgression.Instance;
            float chance = Mathf.Clamp(0.85f - pickDifficulty * 0.7f + (prog ? prog.SkillLevel("Survival") * 0.03f + (prog.dexterity - 1f) * 0.03f : 0f), 0.08f, 0.95f);
            prog?.AddSkillXp("Survival", 8f);
            if (Random.value < chance) { locked = false; Grid.NotifyChanged(); return ""; }
            inv.RemoveOne(pick);
            return "The lockpick snapped.";
        }
        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        public static WorldContainer Nearest(Vector3 p, float range)
        {
            WorldContainer best = null; float bd = range * range;
            foreach (var c in All) { float d = (c.transform.position - p).sqrMagnitude; if (d < bd) { bd = d; best = c; } }
            return best;
        }

        /// <summary>A placed storage crate (8x8, stays when empty).</summary>
        public static WorldContainer SpawnCrate(Vector3 pos, Quaternion rot, bool snap = true)
        {
            if (snap && Physics.Raycast(pos + Vector3.up * 2f, Vector3.down, out var hit, 6f, ~0, QueryTriggerInteraction.Ignore)) pos = hit.point;
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "Wooden Crate";
            go.transform.SetPositionAndRotation(pos + Vector3.up * 0.35f, rot);
            go.transform.localScale = new Vector3(0.9f, 0.7f, 0.7f);
            var sh = Shader.Find("HDRP/Lit");
            if (sh != null) { var m = new Material(sh); m.SetColor("_BaseColor", new Color(0.45f, 0.32f, 0.18f)); m.SetFloat("_Smoothness", 0.12f); go.GetComponent<Renderer>().sharedMaterial = m; }
            go.SetActive(false);
            var wc = go.AddComponent<WorldContainer>();
            wc.title = "Wooden Crate"; wc.width = 8; wc.height = 8; wc.destroyWhenEmpty = false; wc.spawnKind = "crate";
            go.SetActive(true);
            return wc;
        }

        /// <summary>A sack of dropped items lying on the ground.</summary>
        public static WorldContainer SpawnPile(Vector3 groundPos)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "Dropped items";
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.position = groundPos + Vector3.up * 0.12f;
            go.transform.localScale = new Vector3(0.35f, 0.22f, 0.3f);
            var sh = Shader.Find("HDRP/Lit");
            if (sh != null) { var m = new Material(sh); m.SetColor("_BaseColor", new Color(0.42f, 0.33f, 0.2f)); m.SetFloat("_Smoothness", 0.1f); go.GetComponent<Renderer>().sharedMaterial = m; }
            var pile = go.AddComponent<WorldContainer>();
            pile.spawnKind = "pile";
            return pile;
        }

        /// <summary>Drops a stack on the ground: joins a nearby pile or creates a new one (a small sack on the terrain).</summary>
        public static void Drop(Vector3 pos, ItemStack s)
        {
            var pile = All.FirstOrDefault(c => c.destroyWhenEmpty && (c.transform.position - pos).sqrMagnitude < 2.25f);
            if (pile == null || pile.Grid.AutoAdd(s) > 0)
            {
                if (Physics.Raycast(pos + Vector3.up * 2f, Vector3.down, out var hit, 6f, ~0, QueryTriggerInteraction.Ignore)) pos = hit.point;
                pile = SpawnPile(pos);
                pile.Grid.AutoAdd(s);
            }
        }
    }

}
