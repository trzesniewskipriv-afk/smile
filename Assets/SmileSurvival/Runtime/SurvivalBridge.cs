using System.Linq;
using SmileCharacter;
using UnityEngine;

namespace SmileSurvival
{
    /// <summary>
    /// Glue between Alex's existing loot moves (SmileCharacter.LootActions) and the survival system:
    /// looted items go into the grid inventory, Eat/Drink use the best item you carry, drinking at the lake hydrates
    /// and refills bottles, and every move trains the matching skill.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class SurvivalBridge : MonoBehaviour
    {
        string lastLooted;
        PlayerInventory inv; SurvivalStats stats; CharacterProgression prog;

        void OnEnable()
        {
            LootActions.ItemLooted += OnLooted;
            LootActions.ConsumedFromWorld += OnWorldConsume;
            LootActions.Performed += OnPerformed;
            LootActions.TryConsume = Consume;
            LootActions.CanAct = () => stats == null || (!stats.dead && !stats.resting && !stats.IsUsingItem);
        }

        void OnDisable()
        {
            LootActions.ItemLooted -= OnLooted;
            LootActions.ConsumedFromWorld -= OnWorldConsume;
            LootActions.Performed -= OnPerformed;
            LootActions.TryConsume = null; LootActions.CanAct = null;
        }

        void Start() { inv = PlayerInventory.Instance; stats = SurvivalStats.Instance; prog = CharacterProgression.Instance; }

        void OnLooted(string id, int amount)
        {
            lastLooted = id;
            if (inv == null) return;
            if (ItemDatabase.Instance?.Get(id) == null) { Debug.LogWarning($"[Survival] Looted unknown item '{id}'"); return; }
            inv.Give(id, amount);
            SmileSurvival.UI.SurvivalUI.Instance?.Play(SmileSurvival.UI.UISkin.I.equip, 0.35f);
        }

        void OnPerformed(LootMove m)
        {
            if (prog == null) return;
            switch (m)
            {
                case LootMove.Gather:
                    prog.AddSkillXp("Foraging", 6f); prog.TrainAttribute(Attribute.Strength, 0.01f);
                    if (lastLooted != null && Random.value < prog.Perk("Foraging")) { inv.Give(lastLooted, 1); SmileSurvival.UI.SurvivalUI.Instance?.Toast($"Foraging bonus: +1 {CraftingSystem.Name(lastLooted)}"); }
                    break;
                case LootMove.PickUp: prog.AddSkillXp("Foraging", 2f); break;
                case LootMove.Search: prog.AddSkillXp("Awareness", 8f); prog.TrainAttribute(Attribute.Intelligence, 0.005f); break;
                case LootMove.Open: prog.AddSkillXp("Awareness", 4f); break;
                case LootMove.Drink: prog.AddSkillXp("Survival", 1f); break;
            }
            prog.AddXp(3f);
        }

        void OnWorldConsume(LootMove m, Lootable source)
        {
            if (stats == null) return;
            if (m == LootMove.Drink) stats.DrinkFromSource(dirty: true);
        }

        /// <summary>Eat [J] / Drink [H] away from a source: pick the best thing in the bag (clean water first, freshest food first).</summary>
        bool Consume(string want)
        {
            if (inv == null || stats == null) return false;
            var all = inv.AllStacks.Where(s => s.Def != null).ToList();
            ItemStack pick;
            if (want == "drink")
                pick = all.Where(s => s.Def.water > 0 && (s.Def.maxCharges <= 1 || s.charges > 0) && s.Def.kcal < 200)
                          .OrderBy(s => s.dirtyWater ? 1 : 0).ThenByDescending(s => s.Def.water).FirstOrDefault();
            else
                pick = all.Where(s => s.Def.kcal > 0 && s.Def.category == ItemCategory.Food)
                          .OrderBy(s => s.Spoiled ? 1 : 0).ThenBy(s => s.Def.poisonChance).ThenBy(s => s.Freshness).FirstOrDefault();
            if (pick == null) return false;
            stats.Apply(pick);
            return true;
        }
    }
}
