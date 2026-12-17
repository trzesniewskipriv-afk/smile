using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SmileSurvival
{
    /// <summary>An item placed in a grid at (x,y), possibly rotated 90°.</summary>
    public class Placed
    {
        public ItemStack stack;
        public int x, y;
        public bool rotated;
        public int W => rotated ? stack.Def.height : stack.Def.width;
        public int H => rotated ? stack.Def.width : stack.Def.height;
    }

    /// <summary>A Tetris-style item grid: pockets, a backpack, a crate or a pile on the ground.</summary>
    public class GridContainer
    {
        public string name;
        public int width, height;
        public ItemStack owner;                        // the bag/clothing this grid belongs to (null for world containers)
        public readonly List<Placed> items = new List<Placed>();
        public event Action Changed;

        public GridContainer(string name, int w, int h, ItemStack owner = null) { this.name = name; width = w; height = h; this.owner = owner; }

        public float TotalWeight => items.Sum(p => p.stack.TotalWeight);
        public int UsedCells => items.Sum(p => p.W * p.H);
        public void NotifyChanged() => Changed?.Invoke();

        public Placed At(int x, int y) => items.FirstOrDefault(p => x >= p.x && x < p.x + p.W && y >= p.y && y < p.y + p.H);
        public Placed Find(ItemStack s) => items.FirstOrDefault(p => p.stack == s);

        public bool Fits(int x, int y, int w, int h, Placed ignore = null)
        {
            if (x < 0 || y < 0 || x + w > width || y + h > height) return false;
            foreach (var p in items)
                if (p != ignore && x < p.x + p.W && x + w > p.x && y < p.y + p.H && y + h > p.y) return false;
            return true;
        }

        /// <summary>A bag can't go inside itself (or inside anything it contains).</summary>
        public bool WouldNest(ItemStack s)
        {
            if (s.contents == null) return false;
            for (var o = owner; o != null; o = OwnerOf(o)) if (o == s) return true;
            return false;
        }
        static ItemStack OwnerOf(ItemStack s) => s.contents != null && s.contents.owner != s ? s.contents.owner : null;

        public bool TryPlace(ItemStack s, int x, int y, bool rotated)
        {
            var d = s.Def; if (d == null || WouldNest(s)) return false;
            int w = rotated ? d.height : d.width, h = rotated ? d.width : d.height;
            if (!Fits(x, y, w, h)) return false;
            items.Add(new Placed { stack = s, x = x, y = y, rotated = rotated });
            NotifyChanged();
            return true;
        }

        public bool Remove(ItemStack s)
        {
            var p = Find(s); if (p == null) return false;
            items.Remove(p); NotifyChanged(); return true;
        }

        /// <summary>Merge into existing stacks first, then the first free spot (trying both rotations). Returns how many could NOT be added.</summary>
        public int AutoAdd(ItemStack s)
        {
            var d = s.Def; if (d == null) return s.count;
            if (d.maxStack > 1)
                foreach (var p in items)
                {
                    if (!p.stack.CanStackWith(s)) continue;
                    int room = d.maxStack - p.stack.count; if (room <= 0) continue;
                    int move = Mathf.Min(room, s.count);
                    p.stack.count += move; s.count -= move;
                    if (s.count == 0) { NotifyChanged(); return 0; }
                }
            while (s.count > 0)
            {
                if (s.count <= d.maxStack)
                {
                    bool ok = PlaceAnywhere(s);
                    NotifyChanged();
                    return ok ? 0 : s.count;
                }
                var part = Clone(s, d.maxStack);
                if (!PlaceAnywhere(part)) { NotifyChanged(); return s.count; }
                s.count -= part.count;
            }
            NotifyChanged();
            return 0;
        }

        bool PlaceAnywhere(ItemStack s)
        {
            var d = s.Def;
            for (int pass = 0; pass < 2; pass++)
            {
                bool rot = pass == 1; if (rot && d.width == d.height) break;
                int w = rot ? d.height : d.width, h = rot ? d.width : d.height;
                for (int y = 0; y <= height - h; y++)
                    for (int x = 0; x <= width - w; x++)
                        if (Fits(x, y, w, h)) { items.Add(new Placed { stack = s, x = x, y = y, rotated = rot }); return true; }
            }
            return false;
        }

        public static ItemStack Clone(ItemStack s, int count) =>
            new ItemStack(s.id, count) { charges = s.charges, durability = s.durability, ageHours = s.ageHours, dirtyWater = s.dirtyWater, rarity = s.rarity };

        public int Count(string id) => items.Where(p => p.stack.id == id).Sum(p => p.stack.count);

        /// <summary>Auto-arrange: biggest items first (the "sort" button).</summary>
        public void Sort()
        {
            var all = items.Select(p => p.stack).OrderByDescending(s => s.Def.width * s.Def.height).ThenBy(s => s.Def.category).ThenBy(s => s.id).ToList();
            items.Clear();
            var left = new List<ItemStack>();
            foreach (var s in all) if (!PlaceAnywhere(s)) left.Add(s);
            foreach (var s in left) items.Add(new Placed { stack = s, x = 0, y = 0 });   // should never happen: it fitted before
            NotifyChanged();
        }
    }

    /// <summary>
    /// Alex's inventory: worn equipment, each piece with its own pockets/storage grid (t-shirt, jeans, jacket, backpack...),
    /// the hands slot, a quick-use hotbar and the weight/encumbrance model.
    /// </summary>
    public class PlayerInventory : MonoBehaviour
    {
        public static PlayerInventory Instance { get; private set; }

        [Tooltip("Items Alex starts with: worn clothes go to their slots, the rest into the pockets.")]
        public List<ItemAmount> startingItems = new List<ItemAmount>
        {
            new ItemAmount("tshirt_red", 1), new ItemAmount("jeans", 1), new ItemAmount("sneakers", 1),
            new ItemAmount("hiking_backpack", 1), new ItemAmount("water_bottle", 1), new ItemAmount("energy_bar", 2),
            new ItemAmount("bandage", 1), new ItemAmount("lighter", 1),
        };

        public readonly Dictionary<EquipSlot, ItemStack> equipped = new Dictionary<EquipSlot, ItemStack>();
        public readonly ItemStack[] hotbar = new ItemStack[9];
        public event Action Changed;
        public event Action<string> Message;

        public float baseCarry = 25f;   // kg before Strength / clothing bonuses

        void Awake()
        {
            Instance = this;
        }

        void Start()
        {
            foreach (var a in startingItems) Give(a.id, a.count, quiet: true);
        }

        // ---------- queries ----------
        static readonly EquipSlot[] Slots = (EquipSlot[])Enum.GetValues(typeof(EquipSlot));   // Enum.GetValues allocates: do it once
        public IEnumerable<GridContainer> Containers
        {
            get
            {
                foreach (var s in Slots)
                    if (equipped.TryGetValue(s, out var st) && st != null && st.contents != null) yield return st.contents;
            }
        }

        public IEnumerable<ItemStack> AllStacks => Containers.SelectMany(c => c.items.Select(p => p.stack)).Concat(equipped.Values.Where(v => v != null));

        public float CarriedWeight => equipped.Values.Where(v => v != null).Sum(v => v.TotalWeight);
        public float CarryCapacity
        {
            get
            {
                float str = CharacterProgression.Instance != null ? CharacterProgression.Instance.Strength : 3f;
                float haul = CharacterProgression.Instance != null ? CharacterProgression.Instance.SkillLevel("Hauling") : 0;
                return baseCarry + (str - 3f) * 5f + haul * 1f + equipped.Values.Where(v => v != null).Sum(v => v.Def.carryBonus);
            }
        }
        public float Encumbrance => CarriedWeight / Mathf.Max(1f, CarryCapacity);   // >1 = overloaded

        public float Insulation => equipped.Values.Where(v => v != null).Sum(v => v.Def.insulation * v.Quality * Mathf.Lerp(0.6f, 1f, Durability01(v)));
        public float Waterproof => equipped.Count == 0 ? 0 : equipped.Values.Where(v => v != null && v.Def.slot != EquipSlot.Back).Select(v => v.Def.waterproof).DefaultIfEmpty(0).Average();
        public float Armor => equipped.Values.Where(v => v != null).Sum(v => v.Def.armor * v.Quality);
        static float Durability01(ItemStack s) => s.Def.maxDurability > 0 ? s.durability / s.Def.maxDurability : 1f;

        public int Count(string id) => Containers.Sum(c => c.Count(id));
        public bool HasTool(string tag) => AllStacks.Any(s => s.Def != null && s.Def.HasTag(tag) && (s.Def.maxDurability <= 0 || s.durability > 0));
        public ItemStack FindTool(string tag) => AllStacks.FirstOrDefault(s => s.Def != null && s.Def.HasTag(tag) && (s.Def.maxDurability <= 0 || s.durability > 0));

        public GridContainer ContainerOf(ItemStack s) => Containers.FirstOrDefault(c => c.Find(s) != null);

        // ---------- changes ----------
        public void NotifyChanged() => Changed?.Invoke();

        /// <summary>Empties everything (used before applying a save).</summary>
        public void ClearAll()
        {
            equipped.Clear();
            for (int i = 0; i < hotbar.Length; i++) hotbar[i] = null;
            NotifyChanged();
        }
        void Say(string m) => Message?.Invoke(m);

        /// <summary>Adds items: wearables to an empty slot, the rest into pockets/bags. Leftovers are dropped on the ground.</summary>
        public int Give(string id, int count, bool quiet = false)
        {
            var def = ItemDatabase.Instance?.Get(id);
            if (def == null) { Debug.LogWarning($"[Survival] Unknown item id '{id}'"); return count; }
            int left = count;
            if (def.IsWearable && (!equipped.TryGetValue(def.slot, out var cur) || cur == null))
            {
                Equip(new ItemStack(id, 1), quiet: true); left--;
            }
            if (left > 0)
            {
                var s = new ItemStack(id, left);
                left = AddToContainers(s);
                if (left > 0) { WorldContainer.Drop(transform.position + transform.forward * 0.8f, new ItemStack(id, left)); if (!quiet) Say($"No room - {def.displayName} dropped on the ground"); }
            }
            NotifyChanged();
            return 0;
        }

        public int AddToContainers(ItemStack s)
        {
            // prefer the backpack for big things, pockets for small ones
            var order = Containers.OrderBy(c => s.Def.width * s.Def.height > 2 ? -c.width * c.height : c.width * c.height).ToList();
            foreach (var c in order) { if (s.count <= 0) break; int left = c.AutoAdd(s); if (left == 0) return 0; }
            return s.count;
        }

        public bool Equip(ItemStack s, bool quiet = false)
        {
            var d = s.Def; if (d == null || !d.IsWearable) return false;
            var from = ContainerOf(s); from?.Remove(s);
            if (equipped.TryGetValue(d.slot, out var old) && old != null)
            {
                equipped.Remove(d.slot);
                if (from != null && from.AutoAdd(old) == 0) { }
                else if (AddToContainers(old) > 0) WorldContainer.Drop(transform.position + transform.forward * 0.8f, old);
            }
            equipped[d.slot] = s;
            if (!quiet) Say($"Equipped {d.displayName}");
            NotifyChanged();
            return true;
        }

        public bool Unequip(EquipSlot slot, GridContainer target = null, int x = -1, int y = -1, bool rot = false)
        {
            if (!equipped.TryGetValue(slot, out var s) || s == null) return false;
            equipped.Remove(slot);
            bool ok = target != null && x >= 0 ? target.TryPlace(s, x, y, rot) : (target != null ? target.AutoAdd(s) == 0 : AddToContainers(s) == 0);
            if (!ok) { equipped[slot] = s; Say("No room to take that off"); return false; }
            NotifyChanged();
            return true;
        }

        public void Drop(ItemStack s)
        {
            foreach (var kv in equipped.ToList()) if (kv.Value == s) equipped.Remove(kv.Key);
            ContainerOf(s)?.Remove(s);
            for (int i = 0; i < hotbar.Length; i++) if (hotbar[i] == s) hotbar[i] = null;
            WorldContainer.Drop(transform.position + transform.forward * 0.8f + Vector3.up * 0.1f, s);
            Say($"Dropped {s.DisplayName}");
            NotifyChanged();
        }

        /// <summary>Removes `count` of an item from wherever it is (crafting, eating). Returns false if there isn't enough.</summary>
        public bool Consume(string id, int count)
        {
            if (Count(id) < count) return false;
            foreach (var c in Containers.ToList())
                foreach (var p in c.items.Where(p => p.stack.id == id).ToList())
                {
                    int take = Mathf.Min(count, p.stack.count);
                    p.stack.count -= take; count -= take;
                    if (p.stack.count <= 0) { c.items.Remove(p); ClearHotbar(p.stack); }
                    c.NotifyChanged();
                    if (count == 0) { NotifyChanged(); return true; }
                }
            NotifyChanged();
            return count == 0;
        }

        public void RemoveOne(ItemStack s)
        {
            s.count--;
            if (s.count <= 0) { ContainerOf(s)?.Remove(s); ClearHotbar(s); }
            NotifyChanged();
        }

        void ClearHotbar(ItemStack s) { for (int i = 0; i < hotbar.Length; i++) if (hotbar[i] == s) hotbar[i] = null; }

        public void Split(ItemStack s) => Split(s, s.count / 2);
        public void Split(ItemStack s, int amount)
        {
            if (s.count < 2) return;
            var c = ContainerOf(s); if (c == null) return;
            int half = Mathf.Clamp(amount, 1, s.count - 1);
            var part = GridContainer.Clone(s, half);
            s.count -= half;
            if (c.AutoAddNoMerge(part) > 0 && AddToContainersNoMerge(part) > 0) { s.count += half; Say("No room to split"); }
            NotifyChanged();
        }

        int AddToContainersNoMerge(ItemStack s) { foreach (var c in Containers) if (c.AutoAddNoMerge(s) == 0) return 0; return s.count; }

        /// <summary>Ages food (spoiling) - called by the survival clock with in-game hours.</summary>
        public void Tick(float gameHours)
        {
            foreach (var s in AllStacks) if (s.Def != null && s.Def.spoilHours > 0) s.ageHours += gameHours;
        }
    }

    public static class GridContainerExt
    {
        /// <summary>Like AutoAdd but never merges into existing stacks (for splitting).</summary>
        public static int AutoAddNoMerge(this GridContainer c, ItemStack s)
        {
            var d = s.Def;
            for (int pass = 0; pass < 2; pass++)
            {
                bool rot = pass == 1; if (rot && d.width == d.height) break;
                int w = rot ? d.height : d.width, h = rot ? d.width : d.height;
                for (int y = 0; y <= c.height - h; y++)
                    for (int x = 0; x <= c.width - w; x++)
                        if (c.Fits(x, y, w, h)) { c.items.Add(new Placed { stack = s, x = x, y = y, rotated = rot }); c.NotifyChanged(); return 0; }
            }
            return s.count;
        }
    }
}
