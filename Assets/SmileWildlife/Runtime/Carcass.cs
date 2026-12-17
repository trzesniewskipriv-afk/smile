using SmileCharacter;
using SmileSurvival;
using UnityEngine;

namespace SmileWildlife
{
    /// <summary>
    /// A dead animal. Kneel and gather (G) with a knife in your inventory to butcher it for meat, fur, hide and bones.
    /// Without a knife the carcass can't be used. It rots away after a while.
    /// </summary>
    public class Carcass : MonoBehaviour
    {
        public string animalName = "Animal";
        public float rotSeconds = 600f;

        Lootable loot;
        float hintCooldown, knifeTimer;
        bool knife;
        static PlayerController _pc;

        static void TryFindPlayer() => _pc = FindAnyObjectByType<PlayerController>();

        public void Init(string name, Lootable.Entry[] entries)
        {
            animalName = name;
            loot = gameObject.AddComponent<Lootable>();
            loot.move = LootMove.Gather;
            loot.contents = entries != null && entries.Length > 0 ? entries : new[] { new Lootable.Entry { itemId = "raw_meat", amount = 1 } };
            loot.destroyWhenEmpty = true;
            loot.enabled = false;
            Destroy(gameObject, rotSeconds);
        }

        void Update()
        {
            if (loot == null) return;
            // the knife check walks the whole inventory: twice a second is plenty
            knifeTimer -= Time.deltaTime;
            if (knifeTimer <= 0f)
            {
                knifeTimer = 0.5f;
                knife = PlayerInventory.Instance != null && PlayerInventory.Instance.HasTool("knife");
                if (loot.enabled != knife) loot.enabled = knife;
            }

            hintCooldown -= Time.deltaTime;
            if (hintCooldown > 0f) return;
            if (_pc == null) TryFindPlayer();
            if (_pc == null || (_pc.transform.position - transform.position).sqrMagnitude > 6.25f) return;
            hintCooldown = 6f;
            SmileSurvival.UI.SurvivalUI.Instance?.Toast(knife ? $"Dead {animalName.ToLower()}: press G to butcher it" : $"You need a knife to butcher the {animalName.ToLower()}");
        }
    }
}
