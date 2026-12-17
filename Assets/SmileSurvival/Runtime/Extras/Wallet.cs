using System;
using UnityEngine;

namespace SmileSurvival
{
    /// <summary>Alex's money (ported from Devion's Currency). Credits = scrap-tech chits the town still accepts.</summary>
    public class Wallet : MonoBehaviour
    {
        public static Wallet Instance { get; private set; }
        public int credits = 40;
        public event Action Changed;

        void Awake() => Instance = this;

        public void Add(int amount) { if (amount == 0) return; credits = Mathf.Max(0, credits + amount); Changed?.Invoke(); }
        public bool TrySpend(int amount) { if (amount > credits) return false; credits -= amount; Changed?.Invoke(); return true; }
        public void Set(int amount) { credits = Mathf.Max(0, amount); Changed?.Invoke(); }

        public static string Format(int c) => $"{c:N0} ¢";
    }
}
