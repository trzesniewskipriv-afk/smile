using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SmileSurvival
{
    public enum Attribute { Strength, Constitution, Dexterity, Intelligence }

    [Serializable]
    public class SkillState
    {
        public string name;
        public Attribute attribute;
        public float xp;
        public int level;            // 0..20
        [NonSerialized] public string description;
        [NonSerialized] public string perk;           // "+{0}% sprint speed" style text, {0} = level based value
        [NonSerialized] public float perkPerLevel;
    }

    /// <summary>
    /// RPG layer for Alex (SCUM-like): four attributes that grow slowly from what you do (carrying weight trains Strength,
    /// running trains Constitution...), skills that level through use and give passive perks, and a character level
    /// earned from all experience that grants attribute and skill points to spend.
    /// </summary>
    public class CharacterProgression : MonoBehaviour
    {
        public static CharacterProgression Instance { get; private set; }

        public string characterName = "Alex";
        public int level = 1;
        public float xp;
        public int attributePoints;
        public int skillPoints;

        [Header("Attributes (1 - 8)")]
        [Range(1, 8)] public float strength = 3f;
        [Range(1, 8)] public float constitution = 3f;
        [Range(1, 8)] public float dexterity = 3f;
        [Range(1, 8)] public float intelligence = 3f;

        public readonly List<SkillState> skills = new List<SkillState>();
        public event Action Changed;
        public event Action<string> Message;

        public const int MaxSkill = 20;
        public const float MaxAttribute = 8f;
        static readonly string[] Tiers = { "No skill", "Basic", "Medium", "Advanced", "Above average", "Expert" };

        public float Strength => strength;
        public float Constitution => constitution;
        public float Dexterity => dexterity;
        public float Intelligence => intelligence;

        void Awake()
        {
            Instance = this;
            Add("Running", Attribute.Constitution, "Sprinting and long runs.", "+{0}% sprint speed", 1.5f);
            Add("Endurance", Attribute.Constitution, "Staying power when exhausted.", "-{0}% stamina drain", 3f);
            Add("Resilience", Attribute.Constitution, "Toughness against cold, hunger and sickness.", "+{0} °C cold tolerance", 0.3f);
            Add("Hauling", Attribute.Strength, "Carrying heavy loads.", "+{0} kg carry capacity", 1f);
            Add("Foraging", Attribute.Strength, "Gathering plants, wood and stones.", "+{0}% chance of extra yield", 4f);
            Add("Melee", Attribute.Strength, "Knives, spears and clubs.", "+{0}% melee damage", 5f);
            Add("Crafting", Attribute.Dexterity, "Making tools and gear.", "-{0}% crafting time", 3f);
            Add("Stealth", Attribute.Dexterity, "Moving quietly while crouched.", "+{0}% crouch speed", 2f);
            Add("Archery", Attribute.Dexterity, "Bows and arrows.", "+{0}% draw speed", 3f);
            Add("Survival", Attribute.Intelligence, "Living off the land.", "-{0}% food & water use", 1.5f);
            Add("Cooking", Attribute.Intelligence, "Preparing food and boiling water.", "+{0}% calories from cooked food", 2.5f);
            Add("Medical", Attribute.Intelligence, "Treating wounds and illness.", "+{0}% healing from medicine", 4f);
            Add("Awareness", Attribute.Intelligence, "Spotting loot and danger.", "+{0}% search reach", 3f);
        }

        void Add(string n, Attribute a, string d, string perk, float per) =>
            skills.Add(new SkillState { name = n, attribute = a, description = d, perk = perk, perkPerLevel = per });

        public SkillState Skill(string n)
        {
            // plain loop: called several times every frame (perks), LINQ + lambda allocated each call
            for (int i = 0; i < skills.Count; i++) if (skills[i] != null && skills[i].name == n) return skills[i];
            return null;
        }
        public int SkillLevel(string n) { var s = Skill(n); return s != null ? s.level : 0; }
        /// <summary>Perk strength as a fraction, e.g. Running lvl 10 -> 0.15.</summary>
        public float Perk(string n) { var s = Skill(n); return s == null ? 0f : s.level * s.perkPerLevel / 100f; }
        public float PerkRaw(string n) { var s = Skill(n); return s == null ? 0f : s.level * s.perkPerLevel; }

        public static string Tier(int lvl) => Tiers[Mathf.Clamp(lvl / 4 + (lvl > 0 ? 1 : 0), 0, Tiers.Length - 1)];
        public static float SkillXpFor(int lvl) => 40f * Mathf.Pow(lvl + 1, 1.6f);
        public static float LevelXpFor(int lvl) => 120f * Mathf.Pow(lvl, 1.5f);

        public float GetAttribute(Attribute a) => a switch { Attribute.Strength => strength, Attribute.Constitution => constitution, Attribute.Dexterity => dexterity, _ => intelligence };
        void SetAttribute(Attribute a, float v)
        {
            v = Mathf.Clamp(v, 1f, MaxAttribute);
            switch (a) { case Attribute.Strength: strength = v; break; case Attribute.Constitution: constitution = v; break; case Attribute.Dexterity: dexterity = v; break; default: intelligence = v; break; }
        }

        // ---------- gaining ----------
        /// <summary>Use-based skill XP. Higher Intelligence learns faster, the governing attribute caps how far a skill can go.</summary>
        public void AddSkillXp(string skill, float amount)
        {
            var s = Skill(skill); if (s == null || amount <= 0f) return;
            amount *= SmileSurvival.Options.Difficulty.Xp;   // Experience gain world setting
            float mult = 0.7f + intelligence * 0.1f;
            int cap = Mathf.Clamp(Mathf.RoundToInt(GetAttribute(s.attribute) * 2.5f), 4, MaxSkill);
            if (s.level >= cap) { s.xp = Mathf.Min(s.xp + amount * mult, SkillXpFor(s.level) - 0.01f); AddXpRaw(amount * 0.25f); return; }
            s.xp += amount * mult;
            while (s.level < cap && s.xp >= SkillXpFor(s.level))
            {
                s.xp -= SkillXpFor(s.level); s.level++;
                Message?.Invoke($"{s.name} improved to {s.level} ({Tier(s.level)})");
            }
            AddXpRaw(amount * 0.5f);
            Changed?.Invoke();
        }

        /// <summary>Slow attribute growth from training (SCUM-style). Amount is in attribute points.</summary>
        public void TrainAttribute(Attribute a, float amount)
        {
            float before = GetAttribute(a);
            // diminishing returns: training is slower the higher it gets
            SetAttribute(a, before + amount / Mathf.Max(1f, before * 0.6f));
            if (Mathf.FloorToInt(GetAttribute(a) * 4f) > Mathf.FloorToInt(before * 4f)) { Message?.Invoke($"{a} increased to {GetAttribute(a):0.00}"); Changed?.Invoke(); }
        }

        public void AddXp(float amount) => AddXpRaw(amount * SmileSurvival.Options.Difficulty.Xp);

        void AddXpRaw(float amount)
        {
            xp += amount;
            while (xp >= LevelXpFor(level))
            {
                xp -= LevelXpFor(level); level++;
                attributePoints += 1; skillPoints += 2;
                Message?.Invoke($"LEVEL UP!  {characterName} is now level {level}  (+1 attribute point, +2 skill points)");
            }
            Changed?.Invoke();
        }

        // ---------- spending ----------
        public bool SpendAttributePoint(Attribute a)
        {
            if (attributePoints <= 0 || GetAttribute(a) >= MaxAttribute) return false;
            attributePoints--; SetAttribute(a, Mathf.Floor(GetAttribute(a) * 4f) / 4f + 0.5f);
            Changed?.Invoke(); return true;
        }

        public bool SpendSkillPoint(string skill)
        {
            var s = Skill(skill);
            if (s == null || skillPoints <= 0 || s.level >= MaxSkill) return false;
            skillPoints--; s.xp = 0f; s.level++;
            Message?.Invoke($"{s.name} trained to {s.level}");
            Changed?.Invoke(); return true;
        }

        public float LevelProgress => xp / LevelXpFor(level);
        public void NotifyChanged() => Changed?.Invoke();
    }
}
