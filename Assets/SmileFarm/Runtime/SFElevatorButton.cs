using System.Collections.Generic;
using SmileCharacter;
using UnityEngine;

namespace SmileFarm
{
    /// <summary>
    /// A button of the secret lab elevator (UP / DOWN on the platform railing, CALL on the lab wall) or its keypad
    /// (the ATM in the hangar). Alex uses it with Open [R]: the Lootable (move = Open, infinite, empty) makes
    /// LootActions turn him toward it and play the reach animation; when the move lands, the button the player
    /// actually reached for (same nearest-target rule as LootActions) tells the elevator.
    /// </summary>
    [RequireComponent(typeof(Lootable))]
    public class SFElevatorButton : MonoBehaviour
    {
        public enum Kind { Up, Down, Call, Keypad }

        public Kind kind;
        public SFElevator elevator;

        static readonly List<SFElevatorButton> All = new List<SFElevatorButton>();
        static LootActions s_player;
        Lootable _lootable;

        void Awake()
        {
            _lootable = GetComponent<Lootable>();
            _lootable.move = LootMove.Open;
            _lootable.infinite = true;
            _lootable.destroyWhenEmpty = false;
            _lootable.contents = new Lootable.Entry[0];
            if (!elevator) elevator = GetComponentInParent<SFElevator>();
            if (!elevator) elevator = FindAnyObjectByType<SFElevator>();
        }

        void OnEnable() { All.Add(this); LootActions.Performed += OnPerformed; }
        void OnDisable() { All.Remove(this); LootActions.Performed -= OnPerformed; }

        void OnPerformed(LootMove move)
        {
            if (move != LootMove.Open || !elevator) return;
            if (!s_player) s_player = FindAnyObjectByType<LootActions>();
            if (s_player && NearestOpen(s_player) == _lootable) elevator.Press(kind);
        }

        /// <summary>The Open target LootActions would pick right now (any Lootable, not only ours).</summary>
        static Lootable NearestOpen(LootActions player)
        {
            Lootable best = null;
            float bestD = player.reach * player.reach;
            Vector3 p = player.transform.position;
            foreach (var l in Lootable.All)
            {
                if (!l || !l.isActiveAndEnabled || l.move != LootMove.Open || l.IsEmpty) continue;
                float d = (l.transform.position - p).sqrMagnitude;
                if (d < bestD) { bestD = d; best = l; }
            }
            return best;
        }

        /// <summary>The elevator button Open [R] would press right now, or null (for the on-screen prompt).</summary>
        public static SFElevatorButton NearestFor(LootActions player)
        {
            var l = NearestOpen(player);
            if (!l) return null;
            foreach (var b in All) if (b && b._lootable == l) return b;
            return null;
        }
    }
}
