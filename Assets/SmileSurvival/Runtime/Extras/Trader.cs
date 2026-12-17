using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SmileSurvival
{
    /// <summary>
    /// A vendor (ported from Devion's VendorTrigger): walk up and press T to open the TRADE tab.
    /// Buys anything at a share of its value (quality, freshness and wear count), sells a restocking list.
    /// </summary>
    public class Trader : MonoBehaviour
    {
        public static readonly List<Trader> All = new List<Trader>();

        [Serializable] public class Offer { public string id; [Min(0)] public int stock = 5; [Min(0.1f)] public float priceMult = 1f; [HideInInspector] public int baseStock; }

        public string traderName = "Scrap Dealer";
        [TextArea] public string greeting = "Credits only. No refunds, no questions.";
        public List<Offer> offers = new List<Offer>();
        [Range(0.05f, 1f)] public float buyBackRate = 0.45f;
        [Tooltip("Money the trader has to pay you with. Refills each restock.")] public int cash = 400;
        [Tooltip("In-game hours between restocks.")] public float restockHours = 24f;
        public float range = 3.2f;

        int baseCash; float nextRestock;
        public event Action Changed;

        void Awake() { baseCash = cash; foreach (var o in offers) o.baseStock = o.stock; }
        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        public static Trader Nearest(Vector3 p)
        {
            Trader best = null; float bd = float.MaxValue;
            foreach (var t in All) { float d = (t.transform.position - p).sqrMagnitude; if (d < t.range * t.range && d < bd) { bd = d; best = t; } }
            return best;
        }

        static float Hours => SurvivalClock.Instance ? SurvivalClock.Instance.day * 24f + SurvivalClock.Instance.hour : Time.time / 3600f;

        void Update()
        {
            if (nextRestock <= 0f) nextRestock = Hours + restockHours;
            if (Hours >= nextRestock) { Restock(); nextRestock = Hours + restockHours; }
        }

        public void Restock() { cash = Mathf.Max(cash, baseCash); foreach (var o in offers) o.stock = Mathf.Max(o.stock, o.baseStock); Changed?.Invoke(); }

        float Discount => CharacterProgression.Instance ? Mathf.Clamp01((CharacterProgression.Instance.intelligence - 1f) * 0.02f) : 0f;   // smart = better deals

        public int BuyPrice(Offer o) { var d = ItemDatabase.Instance?.Get(o.id); return d == null ? 0 : Mathf.Max(1, Mathf.RoundToInt(d.value * o.priceMult * (1f - Discount))); }

        public int SellPrice(ItemStack s)
        {
            var d = s?.Def; if (d == null) return 0;
            float cond = d.maxDurability > 0 ? Mathf.Clamp01(s.durability / (d.maxDurability * s.Quality)) : 1f;
            if (d.spoilHours > 0) cond *= s.Freshness;
            if (d.maxCharges > 1) cond *= Mathf.Lerp(0.3f, 1f, (float)s.charges / d.maxCharges);
            float each = d.value * buyBackRate * s.Quality * Mathf.Lerp(0.25f, 1f, cond) * (1f + Discount);
            int contents = s.contents != null ? s.contents.items.Sum(p => SellPrice(p.stack)) : 0;
            return Mathf.Max(d.value > 0 ? 1 : 0, Mathf.RoundToInt(each * s.count)) + contents;
        }

        /// <summary>Empty string = done, otherwise why not.</summary>
        public string Buy(Offer o, PlayerInventory inv, Wallet w)
        {
            if (o.stock <= 0) return "Sold out";
            int price = BuyPrice(o);
            if (w.credits < price) return $"Not enough credits ({Wallet.Format(price)})";
            var s = Rarities.Generate(o.id, 1);
            if (inv.AddToContainers(s) > 0) return "No room in your inventory";
            w.TrySpend(price); o.stock--; cash += price;
            inv.NotifyChanged(); Changed?.Invoke();
            return "";
        }

        public string Sell(ItemStack s, PlayerInventory inv, Wallet w)
        {
            if (s?.Def == null) return "Nothing to sell";
            if (inv.equipped.ContainsValue(s)) return "Take it off first";
            int price = SellPrice(s);
            if (price <= 0) return "Worthless to them";
            if (price > cash) return $"{traderName} can't afford that right now";
            var c = inv.ContainerOf(s); if (c == null) return "Not in your inventory";
            c.Remove(s); cash -= price; w.Add(price);
            var o = offers.FirstOrDefault(x => x.id == s.id); if (o != null) o.stock += s.count;
            inv.NotifyChanged(); Changed?.Invoke();
            return "";
        }
    }
}
