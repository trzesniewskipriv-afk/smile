using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Random = UnityEngine.Random;

namespace SmileSurvival
{
    /// <summary>Item quality (ported from Devion's Rarity): multiplies damage, armor, insulation and durability, colours the item.</summary>
    public enum Rarity { Common, Uncommon, Rare, Epic, Legendary }

    public static class Rarities
    {
        public static float Mult(Rarity r) => r switch { Rarity.Uncommon => 1.12f, Rarity.Rare => 1.25f, Rarity.Epic => 1.45f, Rarity.Legendary => 1.7f, _ => 1f };
        public static string Name(Rarity r) => r switch { Rarity.Uncommon => "Fine", Rarity.Rare => "Superior", Rarity.Epic => "Masterwork", Rarity.Legendary => "Prototype", _ => "Common" };
        public static Color Tint(Rarity r) => r switch
        {
            Rarity.Uncommon => new Color(0.25f, 1f, 0.55f), Rarity.Rare => new Color(0f, 0.8f, 1f),
            Rarity.Epic => new Color(1f, 0.2f, 0.8f), Rarity.Legendary => new Color(1f, 0.85f, 0.1f), _ => new Color(0.7f, 0.78f, 0.88f)
        };

        /// <summary>luck 0..1 shifts the odds up (deep caves, boss crates).</summary>
        public static Rarity Roll(float luck = 0f)
        {
            float v = Random.value * (1f - Mathf.Clamp01(luck) * 0.6f);
            return v < 0.015f ? Rarity.Legendary : v < 0.06f ? Rarity.Epic : v < 0.17f ? Rarity.Rare : v < 0.40f ? Rarity.Uncommon : Rarity.Common;
        }

        /// <summary>Creates a stack; items flagged rollsRarity get a random quality.</summary>
        public static ItemStack Generate(string id, int count = 1, float luck = 0f)
        {
            var s = new ItemStack(id, count);
            var d = s.Def;
            if (d != null && d.rollsRarity) { s.rarity = Roll(luck); s.durability = d.maxDurability * Mult(s.rarity); }
            return s;
        }
    }

    /// <summary>Per-item use cooldowns (ported from Devion's Cooldown). Keyed by item id, real seconds.</summary>
    public static class Cooldowns
    {
        static readonly Dictionary<string, (float start, float end)> map = new Dictionary<string, (float, float)>();
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)] static void Reset() => map.Clear();

        public static void Start(ItemDef d) { if (d != null && d.cooldown > 0) map[d.id] = (Time.time, Time.time + d.cooldown); }
        public static float Left(string id) => id != null && map.TryGetValue(id, out var c) ? Mathf.Max(0, c.end - Time.time) : 0f;
        /// <summary>1 = just used, 0 = ready.</summary>
        public static float Fraction(string id) => id != null && map.TryGetValue(id, out var c) && c.end > Time.time ? (c.end - Time.time) / Mathf.Max(0.01f, c.end - c.start) : 0f;
    }
}
