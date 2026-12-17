using System;
using System.Collections.Generic;
using UnityEngine;

namespace SmileSurvival
{
    public enum ItemCategory { Food, Drink, Medical, Tool, Weapon, Clothing, Backpack, Resource, Crafted, Book, Placeable, Misc }

    /// <summary>Where a wearable goes. Each worn piece can carry its own pocket grid (SCUM-style).</summary>
    public enum EquipSlot { None, Head, Face, Torso, Jacket, Vest, Hands, Legs, Feet, Back, Belt, Primary, Secondary, Melee }

    [Serializable]
    public class ItemDef
    {
        [Header("Identity")]
        public string id = "item";
        public string displayName = "Item";
        [TextArea(2, 4)] public string description;
        public ItemCategory category = ItemCategory.Misc;
        public Sprite icon;
        public Color iconTint = Color.white;

        [Header("Inventory")]
        [Min(1)] public int width = 1;            // grid cells
        [Min(1)] public int height = 1;
        [Min(1)] public int maxStack = 1;
        [Min(0)] public float weight = 0.1f;      // kg per unit
        public int value = 1;

        [Header("Consumable (per use)")]
        public float kcal;
        public float water;                        // ml
        public float protein, carbs, fat, vitamins;// grams / units
        public float volume;                       // ml the stomach has to hold
        public float health, stamina;
        public float warmth;                       // °C pushed into body temperature (hot tea +, cold water -)
        public float fatigue;                      // + restores alertness (coffee)
        public bool stopsBleeding;
        public bool curesPoisoning;
        [Range(0, 1)] public float poisonChance;   // raw meat, toxic mushrooms, dirty water
        public int maxCharges = 1;                 // sips in a bottle, bites in a can
        public float useSeconds = 2f;
        [Min(0)] public float cooldown;            // seconds before this item can be used again (medkits, stims)
        public string useAnimation = "Loot_Eat";
        public string emptyBecomes;                // e.g. canned food -> empty can
        public string refillWith;                  // empty bottle -> filled from lake
        [Min(0)] public float spoilHours;          // in-game hours until rotten (0 = never)

        [Header("Wearable")]
        public EquipSlot slot = EquipSlot.None;
        public float insulation;                   // °C of comfort it adds
        [Range(0, 1)] public float waterproof;
        public float armor;
        public int pocketsW, pocketsH;             // grid this item provides when worn
        public float carryBonus;                   // kg

        [Header("Tool / weapon")]
        public string toolTags;                    // comma separated: knife,fire,axe,cooking,water
        public float damage;
        public float maxDurability;                // 0 = unbreakable
        public string placePrefab;                 // built-in placeable id (campfire, crate...)
        public bool rollsRarity;                   // weapons / tools / clothing get a random quality when generated

        [Header("Visible on the character")]
        public GameObject visualPrefab;            // model shown on Alex while worn / carried (attached to attachBone)
        public string visualChild;                 // or: name of an object already on Alex to show only while worn (e.g. AlexBackpack)
        public HumanBodyBones attachBone = HumanBodyBones.Spine;
        public Vector3 attachOffset, attachEuler;

        [Header("Lock / key")]
        public string opensLock;                   // key id this item opens ("any" = lockpick)

        [Header("Knowledge")]
        public string teachesSkill;                // books
        public float teachesXp;
        public string teachesRecipe;               // blueprints: recipe id(s), comma separated

        public bool HasTag(string tag) => !string.IsNullOrEmpty(toolTags) && (","+toolTags.Replace(" ", "")+",").Contains(","+tag+",");
        public bool IsConsumable => kcal != 0 || water != 0 || health != 0 || stopsBleeding || curesPoisoning || stamina != 0 || fatigue != 0;
        public bool IsWearable => slot != EquipSlot.None;
        public bool HasContainer => pocketsW > 0 && pocketsH > 0;
    }

    [Serializable]
    public struct ItemAmount { public string id; public int count; public ItemAmount(string i, int c) { id = i; count = c; } }

    [Serializable]
    public class Recipe
    {
        public string id;
        public string displayName;
        public string category = "Survival";
        public ItemAmount[] ingredients;
        public string[] tools;                     // tool tags that must be in the inventory (not consumed)
        public bool needsFire;
        public string station;                     // "workbench", "campfire"... must be near a CraftingStation with that id
        public bool needsBlueprint;                // hidden until learned from a blueprint item
        public ItemAmount output;
        public float seconds = 3f;
        public string skill = "Crafting";
        public int skillLevel;                     // minimum level to see/craft
        public float xp = 10f;
    }

    /// <summary>One stack of items, with its own state (charges, durability, freshness) and, for bags/clothes, its contents.</summary>
    [Serializable]
    public class ItemStack
    {
        public string id;
        public int count = 1;
        public int charges;
        public float durability;
        public float ageHours;
        public bool dirtyWater;
        public Rarity rarity;
        [NonSerialized] public GridContainer contents;

        public ItemDef Def => ItemDatabase.Instance != null ? ItemDatabase.Instance.Get(id) : null;

        public ItemStack(string id, int count = 1)
        {
            this.id = id; this.count = Mathf.Max(1, count);
            var d = Def;
            if (d != null)
            {
                charges = d.maxCharges;
                durability = d.maxDurability;
                if (d.HasContainer) contents = new GridContainer(d.displayName, d.pocketsW, d.pocketsH, this);
            }
        }

        public float Freshness { get { var d = Def; return d == null || d.spoilHours <= 0 ? 1f : Mathf.Clamp01(1f - ageHours / d.spoilHours); } }
        public bool Spoiled => Freshness <= 0f;

        public float TotalWeight
        {
            get
            {
                var d = Def; float w = d != null ? d.weight * count : 0f;
                if (contents != null) w += contents.TotalWeight;
                return w;
            }
        }

        public bool CanStackWith(ItemStack o) =>
            o != null && o != this && o.id == id && contents == null && o.contents == null &&
            charges == o.charges && Mathf.Approximately(durability, o.durability) && dirtyWater == o.dirtyWater && rarity == o.rarity && Def != null && Def.maxStack > 1;

        /// <summary>Quality multiplier for damage / armor / insulation / durability.</summary>
        public float Quality => Rarities.Mult(rarity);

        public string DisplayName
        {
            get
            {
                var d = Def; if (d == null) return id;
                string n = d.displayName;
                if (dirtyWater) n += " (unboiled)";
                if (rarity != Rarity.Common) n = Rarities.Name(rarity) + " " + n;
                if (Spoiled) n = "Rotten " + n;
                return n;
            }
        }
    }
}
