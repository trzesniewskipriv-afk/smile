using System;
using System.Collections;
using System.Linq;
using UnityEngine;

namespace SmileSurvival
{
    /// <summary>Crafting from the inventory: checks ingredients, tools, fire and skill level, plays the gather animation, gives XP.</summary>
    public class CraftingSystem : MonoBehaviour
    {
        public static CraftingSystem Instance { get; private set; }
        public event Action<string> Message;
        public Recipe Current { get; private set; }
        public float Progress { get; private set; }
        public int QueueLeft { get; private set; }

        PlayerInventory inv; CharacterProgression prog; SmileCharacter.PlayerController pc;
        Coroutine running;

        void Awake() { Instance = this; pc = GetComponent<SmileCharacter.PlayerController>(); }
        void Start() { inv = PlayerInventory.Instance; prog = CharacterProgression.Instance; }

        public bool Unlocked(Recipe r) => (prog == null || prog.SkillLevel(r.skill) >= r.skillLevel) && (RecipeBook.Instance == null || RecipeBook.Instance.Knows(r));
        public bool Known(Recipe r) => RecipeBook.Instance == null || RecipeBook.Instance.Knows(r);

        /// <summary>Empty string = can craft, otherwise the reason it can't.</summary>
        public string Check(Recipe r)
        {
            if (!Known(r)) return "Unknown - find its blueprint";
            if (!Unlocked(r)) return $"Needs {r.skill} {r.skillLevel}";
            if (!string.IsNullOrEmpty(r.station) && !CraftingStation.Near(r.station, transform.position)) return $"Needs a {CraftingStation.NameOf(r.station)} nearby";
            if (r.id == "boil_water" && DirtyBottle() == null) return "No unboiled water to boil";
            foreach (var i in r.ingredients) if (inv.Count(i.id) < i.count) return $"Missing {Name(i.id)} ({inv.Count(i.id)}/{i.count})";
            if (r.tools != null) foreach (var t in r.tools) if (!string.IsNullOrEmpty(t) && !inv.HasTool(t)) return $"Needs a {t} tool";
            if (r.needsFire) { HeatSource.HeatAt(transform.position, out bool fire); if (!fire) return "Needs a fire nearby"; }
            return "";
        }

        ItemStack DirtyBottle() => inv.AllStacks.FirstOrDefault(s => s.dirtyWater && s.charges > 0);

        public static string Name(string id) => ItemDatabase.Instance?.Get(id)?.displayName ?? id;

        public float CraftSeconds(Recipe r) => r.seconds * (1f - (prog ? prog.Perk("Crafting") : 0f)) * (prog ? Mathf.Lerp(1.2f, 0.8f, (prog.Dexterity - 1f) / 7f) : 1f);

        public bool Craft(Recipe r, int times = 1)
        {
            if (running != null) { Message?.Invoke("Already crafting"); return false; }
            var why = Check(r);
            if (why.Length > 0) { Message?.Invoke(why); return false; }
            running = StartCoroutine(Run(r, Mathf.Max(1, times)));
            return true;
        }

        /// <summary>Drives the layered Animator's looping-action flag (workbench loop) if it has one.</summary>
        bool Loop(bool on)
        {
            if (pc == null || pc.animator == null) return false;
            foreach (var p in pc.animator.parameters) if (p.name == "ActionLoop") { pc.animator.SetBool("ActionLoop", on); return true; }
            return false;
        }

        public void Cancel()
        {
            Loop(false);
            if (running == null) return;
            StopCoroutine(running); running = null; Current = null; QueueLeft = 0;
            if (pc) pc.IsBusy = false;
            Message?.Invoke("Crafting cancelled");
        }

        IEnumerator Run(Recipe r, int times)
        {
            Current = r;
            for (int n = 0; n < times; n++)
            {
                QueueLeft = times - n;
                if (Check(r).Length > 0) { Message?.Invoke(Check(r)); break; }
                if (pc) { pc.IsBusy = true; if (pc.animator) pc.animator.CrossFadeInFixedTime(r.needsFire ? "Loot_Gather" : r.station == "workbench" && Loop(true) ? "Act_WorkBench" : "Loot_Search", 0.15f, 0); }
                float t = CraftSeconds(r), e = 0f;
                while (e < t) { e += Time.deltaTime; Progress = e / t; yield return null; }
                if (r.id == "boil_water")
                {
                    var b = DirtyBottle(); if (b != null) b.dirtyWater = false;
                    prog?.AddSkillXp("Cooking", r.xp);
                    Message?.Invoke("Water boiled - safe to drink");
                    inv.NotifyChanged();
                    continue;
                }
                foreach (var i in r.ingredients) inv.Consume(i.id, i.count);
                if (r.tools != null)
                    foreach (var tag in r.tools)
                    {
                        var tool = string.IsNullOrEmpty(tag) ? null : inv.FindTool(tag);
                        if (tool != null && tool.Def.maxDurability > 0) { tool.durability -= 1f; if (tool.durability <= 0) Message?.Invoke($"Your {tool.Def.displayName.ToLower()} broke!"); }
                    }
                int count = r.output.count;
                // Foraging-like bonus for crafting: a skilled crafter sometimes gets an extra item
                if (prog && UnityEngine.Random.value < prog.Perk("Crafting") * 0.5f && count >= 1 && ItemDatabase.Instance.Get(r.output.id)?.maxStack > 1) count++;
                var outStack = Rarities.Generate(r.output.id, count, prog ? prog.Perk(r.skill) * 0.5f : 0f);   // skilled crafters make better gear
                if (r.id.StartsWith("boil")) outStack.dirtyWater = false;
                int left = inv.AddToContainers(outStack);
                if (left > 0) WorldContainer.Drop(transform.position + transform.forward, outStack);
                prog?.AddSkillXp(r.skill, r.xp);
                prog?.TrainAttribute(Attribute.Dexterity, 0.004f);
                prog?.TrainAttribute(Attribute.Intelligence, 0.002f);
                Message?.Invoke($"Crafted {count}x {Name(r.output.id)}");
                inv.NotifyChanged();
            }
            if (pc) pc.IsBusy = false;
            Loop(false);
            Current = null; Progress = 0; QueueLeft = 0; running = null;
        }
    }
}
