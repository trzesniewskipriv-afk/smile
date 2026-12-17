using System;
using System.Collections.Generic;
using UnityEngine;

namespace SmileCharacter
{
    /// <summary>Something in the world the player can loot with a given move (pick up, search, open, gather, drink).</summary>
    public class Lootable : MonoBehaviour
    {
        [Serializable]
        public struct Entry { public string itemId; public int amount; }

        public static readonly List<Lootable> All = new List<Lootable>();

        public LootMove move = LootMove.PickUp;
        public Entry[] contents = { new Entry { itemId = "stone", amount = 1 } };
        public bool infinite;             // e.g. the lake for drinking
        public bool destroyWhenEmpty = true;
        public float respawnSeconds;      // 0 = never (gather spots respawn)
        public Transform openLid;         // optional chest lid to swing open

        bool empty;
        public bool IsEmpty => empty;

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        public IEnumerable<Entry> TakeAll()
        {
            if (empty) yield break;
            if (openLid != null) openLid.localRotation = Quaternion.Euler(-100f, 0f, 0f);
            foreach (var e in contents) yield return e;
            if (infinite) yield break;
            empty = true;
            if (respawnSeconds > 0f) Invoke(nameof(Respawn), respawnSeconds);
            else if (destroyWhenEmpty) Destroy(gameObject, 0.1f);
        }

        void Respawn() => empty = false;

        /// <summary>Restores a looted state from a save (opens the lid, restarts the respawn timer).</summary>
        public void MarkEmpty()
        {
            if (infinite) return;
            empty = true;
            if (openLid != null) openLid.localRotation = Quaternion.Euler(-100f, 0f, 0f);
            if (respawnSeconds > 0f) Invoke(nameof(Respawn), respawnSeconds);
            else if (destroyWhenEmpty) Destroy(gameObject);
        }
    }
}
