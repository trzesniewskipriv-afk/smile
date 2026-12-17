using System;
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SmileCharacter
{
    public enum LootMove { PickUp, Search, Open, Gather, Drink, Eat }

    /// <summary>
    /// Plays the survival "loot" animations on keys / on-screen buttons and hands items from nearby Lootables to the inventory.
    /// E = pick up, F = search/loot container, R = open door/chest, G = kneel and gather, H = drink, J = eat.
    /// </summary>
    public class LootActions : MonoBehaviour
    {
        [Serializable]
        public struct MoveInfo
        {
            public LootMove move;
            public string stateName;     // Animator state on layer 0
            public Key key;
            public float duration;       // seconds the player is locked
            public float giveAt;         // normalised time (0..1 of duration) when the item is handed over
        }

        public PlayerController player;
        public Animator animator;
        public float reach = 2.5f;
        public MoveInfo[] moves =
        {
            new MoveInfo { move = LootMove.PickUp, stateName = "Loot_PickUp", key = Key.E, duration = 2.0f, giveAt = 0.5f },
            new MoveInfo { move = LootMove.Search, stateName = "Loot_Search", key = Key.F, duration = 3.0f, giveAt = 0.7f },
            new MoveInfo { move = LootMove.Open,   stateName = "Loot_Open",   key = Key.R, duration = 2.0f, giveAt = 0.6f },
            new MoveInfo { move = LootMove.Gather, stateName = "Loot_Gather", key = Key.G, duration = 3.0f, giveAt = 0.7f },
            new MoveInfo { move = LootMove.Drink,  stateName = "Loot_Drink",  key = Key.H, duration = 2.5f, giveAt = 0.6f },
            new MoveInfo { move = LootMove.Eat,    stateName = "Loot_Eat",    key = Key.J, duration = 2.5f, giveAt = 0.6f },
        };

        /// <summary>Raised when an item is looted: (itemId, amount). Inventory bridges subscribe to this.</summary>
        public static event Action<string, int> ItemLooted;
        /// <summary>Asked before Drink/Eat: return true if an item with this id was consumed from the inventory.</summary>
        public static Func<string, bool> TryConsume;
        /// <summary>Short message for the HUD.</summary>
        public static event Action<string> Message;
        /// <summary>Raised when Eat/Drink is done straight from a world source (e.g. the lake). The survival system hooks this.</summary>
        public static event Action<LootMove, Lootable> ConsumedFromWorld;
        /// <summary>Raised after any successful loot move (for skill XP).</summary>
        public static event Action<LootMove> Performed;
        /// <summary>Optional: return false to block a move (e.g. while dead or resting).</summary>
        public static Func<bool> CanAct;
        /// <summary>Optional: something nearby can claim a loot key (e.g. E next to Alex's mech = climb in). Return true = used.</summary>
        public static Func<LootMove, bool> Intercept;

        bool busy;

        void Awake()
        {
            if (player == null) player = GetComponent<PlayerController>();
            if (animator == null) animator = GetComponentInChildren<Animator>();
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb == null || busy || (player != null && (player.InputBlocked || player.InputBlockedByRest))) return;
            foreach (var m in moves)
                if (SmileSurvival.Options.SmileInput.Down(ActionId(m.move))) { Perform(m.move); break; }
        }

        /// <summary>Rebindable action behind each loot move (Esc menu > Settings > Controls).</summary>
        static string ActionId(LootMove m) => m switch
        {
            LootMove.PickUp => "pickup", LootMove.Search => "search", LootMove.Open => "open",
            LootMove.Gather => "gather", LootMove.Drink => "drink", LootMove.Eat => "eat", _ => ""
        };

        public void PerformIndex(int i) => Perform((LootMove)i);

        public void Perform(LootMove move)
        {
            if (busy || player == null || player.IsBusy) return;
            if (Intercept != null && Intercept(move)) return;
            if (CanAct != null && !CanAct()) return;
            foreach (var m in moves)
                if (m.move == move) { StartCoroutine(Run(m)); return; }
        }

        IEnumerator Run(MoveInfo m)
        {
            busy = true;
            player.IsBusy = true;
            if (player.IsCrouching && m.move != LootMove.PickUp && m.move != LootMove.Gather) player.SetCrouch(false);

            Lootable target = FindTarget(m.move);
            if (target != null)
            {
                Vector3 to = target.transform.position - transform.position; to.y = 0;
                if (to.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(to.normalized);
            }
            if (animator) animator.CrossFadeInFixedTime(m.stateName, 0.15f, 0);

            yield return new WaitForSeconds(m.duration * m.giveAt);
            Resolve(m.move, target);
            yield return new WaitForSeconds(m.duration * (1f - m.giveAt));

            player.IsBusy = false;
            busy = false;
        }

        void Resolve(LootMove move, Lootable target)
        {
            if (move == LootMove.Eat || move == LootMove.Drink)
            {
                string want = move == LootMove.Eat ? "food" : "drink";
                if (target != null)   // e.g. drinking straight from the lake: nothing goes into the inventory
                {
                    foreach (var _ in target.TakeAll()) { }
                    if (ConsumedFromWorld != null) ConsumedFromWorld(move, target);
                    else Message?.Invoke(move == LootMove.Drink ? $"Drank from the {target.name.Split(' ')[0].ToLower()}" : "Ate something");
                    Performed?.Invoke(move);
                    return;
                }
                bool ok = TryConsume != null && TryConsume(want);
                if (!ok) Message?.Invoke($"Nothing to {(move == LootMove.Eat ? "eat" : "drink")}");
                return;
            }
            if (target == null) { Message?.Invoke("Nothing here"); return; }
            Give(target);
            Performed?.Invoke(move);
        }

        void Give(Lootable target)
        {
            foreach (var entry in target.TakeAll())
            {
                ItemLooted?.Invoke(entry.itemId, entry.amount);
                Message?.Invoke($"+{entry.amount} {ItemNames.Display(entry.itemId)}");
            }
        }

        Lootable FindTarget(LootMove move)
        {
            Lootable best = null;
            float bestD = reach * reach;
            foreach (var l in Lootable.All)
            {
                if (!l.isActiveAndEnabled || l.move != move || l.IsEmpty) continue;
                float d = (l.transform.position - transform.position).sqrMagnitude;
                if (d < bestD) { bestD = d; best = l; }
            }
            return best;
        }
    }

    /// <summary>Human-readable names for item ids (the inventory asset may override these).</summary>
    public static class ItemNames
    {
        public static string Display(string id) => string.IsNullOrEmpty(id) ? id : char.ToUpper(id[0]) + id.Substring(1).Replace('_', ' ');
    }
}
