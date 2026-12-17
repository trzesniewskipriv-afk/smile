using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Random = UnityEngine.Random;

namespace SmileSurvival
{
    /// <summary>Weighted random loot (ported from Devion's ItemGroup / ItemGenerator). Use as an asset or inline on a container.</summary>
    [CreateAssetMenu(menuName = "Smile Survival/Loot Table")]
    public class LootTable : ScriptableObject
    {
        [Serializable] public class Entry { public string id; [Min(0)] public float weight = 1f; [Min(1)] public int min = 1, max = 1; }

        public List<Entry> entries = new List<Entry>();
        [Min(0)] public int rollsMin = 2, rollsMax = 5;
        [Range(0, 1)] public float luck;

        public void Fill(GridContainer g) => Roll(entries, rollsMin, rollsMax, luck, g);

        public static void Roll(List<Entry> entries, int rollsMin, int rollsMax, float luck, GridContainer g)
        {
            if (entries == null || entries.Count == 0 || g == null) return;
            var valid = entries.Where(e => e != null && e.weight > 0 && ItemDatabase.Instance?.Get(e.id) != null).ToList();
            float total = valid.Sum(e => e.weight);
            if (total <= 0) return;
            int n = Random.Range(rollsMin, rollsMax + 1);
            for (int i = 0; i < n; i++)
            {
                float r = Random.value * total;
                foreach (var e in valid)
                {
                    r -= e.weight; if (r > 0) continue;
                    g.AutoAdd(Rarities.Generate(e.id, Random.Range(e.min, e.max + 1), luck));
                    break;
                }
            }
        }
    }

}
