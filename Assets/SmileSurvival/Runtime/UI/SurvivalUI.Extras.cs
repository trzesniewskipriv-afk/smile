using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace SmileSurvival.UI
{
    /// <summary>
    /// Features carried over from the removed Devion / NorthKit kits, in the SmileSurvival look:
    ///  pickup feed (NorthKit PickupToastFeed), one-time TIP cards (HintSystem), interaction prompts,
    ///  split-stack slider (SplitSliderDialog), category filter chips (InventoryCategory), TRADE tab (Devion Vendor).
    /// </summary>
    public partial class SurvivalUI
    {
        /// <summary>Inventory filter: null = everything. Items of other categories are dimmed.</summary>
        public static ItemCategory? CategoryFilter;

        RectTransform pickupRoot, hintCard, promptRoot, split;
        TextMeshProUGUI hintText, promptText, buildText;
        readonly Dictionary<string, (TextMeshProUGUI t, int n, float until)> pickups = new Dictionary<string, (TextMeshProUGUI, int, float)>();
        float hintUntil;

        public static bool PointerOverUI()
        {
            if (EventSystem.current == null || Mouse.current == null) return false;
            var pe = new PointerEventData(EventSystem.current) { position = Mouse.current.position.ReadValue() };
            var hits = new List<RaycastResult>(); EventSystem.current.RaycastAll(pe, hits);
            return hits.Count > 0;
        }

        void BuildExtras()
        {
            // pickup feed: left of the hotbar, newest at the bottom
            pickupRoot = UIB.Rect("Pickups", hud).Place(new Vector2(0.5f, 0), new Vector2(1, 0), new Vector2(-300, 220), new Vector2(320, 260));
            var pv = pickupRoot.gameObject.AddComponent<VerticalLayoutGroup>(); pv.childAlignment = TextAnchor.LowerRight; pv.spacing = 2; pv.childControlHeight = pv.childControlWidth = true; pv.childForceExpandHeight = false;

            // TIP card above the hotbar
            var hc = UIB.Img(hud, "Hint", Neon.Panel, new Color(0.0f, 0.06f, 0.12f, 0.9f), true);
            hintCard = hc.rectTransform.Place(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 226), new Vector2(640, 62));
            var he = UIB.Img(hintCard, "Edge", Neon.Outline, new Color(0f, 0.94f, 1f, 0.7f), true); he.rectTransform.Stretch(); he.raycastTarget = false;
            var hl = UIB.Text(hintCard, "Tag", "TIP", 18, Neon.Cyan, TextAlignmentOptions.MidlineLeft, true); hl.rectTransform.Stretch(18, 0, 560, 0); hl.characterSpacing = 4;
            hintText = UIB.Text(hintCard, "T", "", 17, Neon.Text, TextAlignmentOptions.MidlineLeft); hintText.rectTransform.Stretch(70, 4, 16, 4);
            hc.raycastTarget = false;
            hintCard.gameObject.SetActive(false);

            // world interaction prompt (trader...) and build-mode prompt, centre-bottom
            promptRoot = UIB.Rect("Prompt", hud).Place(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, -110), new Vector2(700, 40));
            promptText = UIB.Text(promptRoot, "T", "", 20, Neon.Text, TextAlignmentOptions.Center, true); promptText.rectTransform.Stretch(); Shadow(promptText);
            buildText = UIB.Text(hud, "Build", "", 20, Neon.Text, TextAlignmentOptions.Center, true);
            buildText.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -90), new Vector2(1000, 40)); Shadow(buildText);
            buildText.gameObject.SetActive(false);

            GameSettings.Apply();
            Hints.Show("welcome", "<b>Tab</b> inventory · <b>B</b> crafting · <b>K</b> character · hold <b>middle mouse</b> for the emote wheel.");
        }

        void UpdateExtras()
        {
            // pickups fade out (reused key list: ToList() every frame was a steady allocation)
            if (pickups.Count > 0)
            {
                pickupKeys.Clear(); pickupKeys.AddRange(pickups.Keys);
                foreach (var k in pickupKeys)
                {
                    var p = pickups[k];
                    if (p.t == null) { pickups.Remove(k); continue; }
                    float left = p.until - Time.unscaledTime;
                    p.t.alpha = Mathf.Clamp01(left);
                    if (left <= 0f) { Destroy(p.t.gameObject); pickups.Remove(k); }
                }
            }
            if (hintCard.gameObject.activeSelf && Time.unscaledTime > hintUntil) hintCard.gameObject.SetActive(false);

            // prompts: only rebuild the text when the trader / locked container in range changes
            Trader trader = null; WorldContainer locked = null;
            if (!WindowOpen && inv && !BuildMode.Active)
            {
                trader = Trader.Nearest(inv.transform.position);
                if (!trader) { var w = WorldContainer.Nearest(inv.transform.position, 3f); if (w && w.locked) locked = w; }
            }
            if (!ReferenceEquals(trader, promptTrader) || !ReferenceEquals(locked, promptLocked))
            {
                promptTrader = trader; promptLocked = locked;
                string prompt = null;
                if (trader) { prompt = $"<color=#00F0FF>[T]</color>  TRADE WITH {trader.traderName.ToUpper()}"; Hints.Show("trader", $"{trader.traderName}: \"{trader.greeting}\""); }
                else if (locked) prompt = $"<color=#FF2E9A>LOCKED</color>  {locked.title.ToUpper()}  <color=#00F0FF>[Tab]</color> to try it";
                promptText.text = prompt ?? "";
            }
        }
        readonly List<string> pickupKeys = new List<string>();
        Trader promptTrader; WorldContainer promptLocked;

        public void Pickup(string id, int n)
        {
            if (n <= 0 || pickupRoot == null) return;
            var d = ItemDatabase.Instance?.Get(id); if (d == null) return;
            if (pickups.TryGetValue(id, out var p) && p.t != null)
            {
                p.n += n; p.until = Time.unscaledTime + 3f;
                p.t.text = $"<color=#00F0FF>+{p.n}</color>  {d.displayName}"; pickups[id] = p; p.t.transform.SetAsLastSibling();
                return;
            }
            var t = UIB.Text(pickupRoot, id, $"<color=#00F0FF>+{n}</color>  {d.displayName}", 18, Neon.Text, TextAlignmentOptions.MidlineRight, true);
            t.Size(-1, 24); Shadow(t);
            pickups[id] = (t, n, Time.unscaledTime + 3f);
        }

        public void ShowHint(string text)
        {
            if (hintCard == null) return;
            hintText.text = text; hintCard.gameObject.SetActive(true); hintUntil = Time.unscaledTime + 7f;
        }

        public void SetBuildPrompt(string text)
        {
            if (buildText == null) return;
            buildText.text = text ?? ""; buildText.gameObject.SetActive(!string.IsNullOrEmpty(text));
        }

        // ---------------- category chips (inventory) ----------------
        void CategoryChips(Transform section)
        {
            var row = UIB.Rect("Filter", section);
            row.anchorMin = new Vector2(0, 1); row.anchorMax = new Vector2(1, 1); row.pivot = new Vector2(0, 1);
            row.offsetMin = new Vector2(18, -84); row.offsetMax = new Vector2(-18, -52);
            UIB.Horizontal(row, 5, null, TextAnchor.MiddleLeft);
            void Chip(string label, ItemCategory? c, Color accent)
            {
                bool on = CategoryFilter == c;
                var b = UIB.Button(row, label, () => { CategoryFilter = on && c != null ? null : c; windowDirty = true; Click(); }, 13);
                b.GetComponent<Image>().color = on ? new Color(accent.r * 0.45f, accent.g * 0.45f, accent.b * 0.45f, 1f) : new Color(0.04f, 0.07f, 0.15f, 0.9f);
                b.GetComponentInChildren<TextMeshProUGUI>().color = on ? Color.white : accent;
                b.Size(label.Length * 9 + 22, 26);
            }
            Chip("ALL", null, Neon.Cyan);
            Chip("FOOD", ItemCategory.Food, Pal.Food); Chip("DRINK", ItemCategory.Drink, Pal.Water); Chip("MED", ItemCategory.Medical, Pal.Health);
            Chip("TOOLS", ItemCategory.Tool, Neon.Mute); Chip("WEAPONS", ItemCategory.Weapon, Neon.Magenta); Chip("GEAR", ItemCategory.Clothing, Neon.Violet);
            Chip("MATS", ItemCategory.Resource, Pal.Good);
        }

        // ---------------- split slider ----------------
        Slider splitSlider; TextMeshProUGUI splitLabel; ItemStack splitStack;

        void OpenSplit(ItemStack s)
        {
            if (s == null || s.count < 2) return;
            splitStack = s;
            if (split == null)
            {
                var bg = UIB.Img(overlay, "Split", Neon.Panel, new Color(0.02f, 0.04f, 0.1f, 0.97f), true);
                split = bg.rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(420, 190));
                var e = UIB.Img(split, "Edge", Neon.Outline, new Color(0f, 0.94f, 1f, 0.7f), true); e.rectTransform.Stretch(); e.raycastTarget = false;
                var title = UIB.Text(split, "Title", "SPLIT STACK", 24, Neon.Cyan, TextAlignmentOptions.TopLeft, true); title.rectTransform.Stretch(22, 14, 22, 140);
                splitLabel = UIB.Text(split, "Amount", "", 20, Neon.Text, TextAlignmentOptions.Center); splitLabel.rectTransform.Stretch(22, 54, 22, 100);
                // slider
                var sr = UIB.Rect("Slider", split).Place(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, -12), new Vector2(360, 22));
                var track = UIB.Img(sr, "Track", Neon.Rect, new Color(0f, 0.05f, 0.12f, 1f)); track.rectTransform.Stretch(0, 7, 0, 7);
                var fillArea = UIB.Rect("Fill Area", sr).Stretch(0, 7, 0, 7);
                var fill = UIB.Img(fillArea, "Fill", Neon.Rect, Neon.Cyan); fill.rectTransform.Stretch();
                var handleArea = UIB.Rect("Handle Area", sr).Stretch(8, 0, 8, 0);
                var handle = UIB.Img(handleArea, "Handle", Neon.PanelSym, Neon.Magenta, true); handle.rectTransform.sizeDelta = new Vector2(18, 0);
                splitSlider = sr.gameObject.AddComponent<Slider>();
                splitSlider.fillRect = fill.rectTransform; splitSlider.handleRect = handle.rectTransform; splitSlider.targetGraphic = handle;
                splitSlider.wholeNumbers = true; splitSlider.direction = Slider.Direction.LeftToRight;
                splitSlider.onValueChanged.AddListener(v => splitLabel.text = $"Take <color=#00F0FF>{v:0}</color>  ·  leave {(splitStack != null ? splitStack.count - (int)v : 0)}");
                var ok = UIB.Button(split, "SPLIT", () => { if (splitStack != null) inv.Split(splitStack, (int)splitSlider.value); CloseSplit(); }, 20);
                ((RectTransform)ok.transform).Place(new Vector2(0.5f, 0), new Vector2(1, 0), new Vector2(-8, 16), new Vector2(150, 44));
                var cancel = UIB.Button(split, "CANCEL", CloseSplit, 20);
                ((RectTransform)cancel.transform).Place(new Vector2(0.5f, 0), new Vector2(0, 0), new Vector2(8, 16), new Vector2(150, 44));
            }
            splitSlider.minValue = 1; splitSlider.maxValue = s.count - 1; splitSlider.value = s.count / 2;
            splitSlider.onValueChanged.Invoke(splitSlider.value);
            split.gameObject.SetActive(true); split.SetAsLastSibling();
        }

        void CloseSplit() { if (split) split.gameObject.SetActive(false); splitStack = null; }

        // ---------------- TRADE tab ----------------
        void BuildTradeTab()
        {
            var trader = inv ? Trader.Nearest(inv.transform.position) : null;
            var wallet = Wallet.Instance;
            if (trader == null || wallet == null) { UIB.Vertical(content, 8); Line(content, "Nobody to trade with here.", 22, Pal.Dim); return; }
            UIB.Horizontal(content, 16, null, TextAnchor.UpperLeft, false);
            content.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = true;

            // ---- trader stock
            var left = Section(content, trader.traderName.ToUpper(), -1, 1);
            var lb = Body(left);
            UIB.Vertical(lb, 6, new RectOffset(2, 2, 0, 0));
            Line(lb, $"<i>\"{trader.greeting}\"</i>", 17, Pal.Dim, 26);
            var money = Line(lb, "", 20, Pal.Parchment, 30);
            liveUpdates.Add(() => money.text = $"Your credits <color=#FFE14D>{Wallet.Format(wallet.credits)}</color>     Trader cash <color=#7896B8>{Wallet.Format(trader.cash)}</color>");
            var scH = UIB.Rect("StockRoot", lb); scH.Size(-1, -1, -1, 1);
            var sc = UIB.Scroll(scH, "Scroll", out _); sc.parent.parent.GetComponent<RectTransform>().Stretch();
            UIB.Vertical(sc, 5, new RectOffset(2, 8, 2, 8));
            foreach (var o in trader.offers)
            {
                var d = ItemDatabase.Instance?.Get(o.id); if (d == null) continue;
                var oo = o; int price = trader.BuyPrice(o);
                var row = UIB.Img(sc, o.id, Neon.Panel, new Color(0.03f, 0.05f, 0.11f, 0.7f), true); row.Size(-1, 60);
                var ic = UIB.Img(row.transform, "I", d.icon, d.iconTint); ic.preserveAspect = true; ic.raycastTarget = false;
                ic.rectTransform.Place(new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(10, 0), new Vector2(46, 46));
                var n = UIB.Text(row.transform, "N", d.displayName, 20, Pal.Parchment, TextAlignmentOptions.TopLeft, true); n.rectTransform.Stretch(66, 6, 220, 26);
                var st = UIB.Text(row.transform, "S", o.stock > 0 ? $"{o.stock} in stock  ·  {d.category}" : "<color=#FF3366>sold out</color>", 14, Pal.Dim, TextAlignmentOptions.TopLeft); st.rectTransform.Stretch(66, 32, 220, 4);
                var hv = row.gameObject.AddComponent<HoverText>(); hv.title = d.displayName; hv.body = d.description;
                var b = UIB.Button(row.transform, $"BUY  {Wallet.Format(price)}", () =>
                {
                    var why = trader.Buy(oo, inv, wallet);
                    if (why.Length > 0) Toast(why); else { Play(UISkin.I.equip, 0.5f); Toast($"Bought {d.displayName}"); }
                    windowDirty = true;
                }, 16);
                ((RectTransform)b.transform).Place(new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-10, 0), new Vector2(190, 42));
                b.interactable = o.stock > 0 && wallet.credits >= price;
            }

            // ---- your sellable items
            var right = Section(content, "SELL", 620);
            var rb = Body(right);
            var sc2 = UIB.Scroll(rb, "Scroll", out _); sc2.parent.parent.GetComponent<RectTransform>().Stretch();
            UIB.Vertical(sc2, 5, new RectOffset(2, 8, 2, 8));
            int shown = 0;
            foreach (var s in inv.Containers.SelectMany(c => c.items.Select(p => p.stack)).Where(x => x.Def != null).OrderByDescending(x => trader.SellPrice(x)).ToList())
            {
                var ss = s; var d = s.Def; int price = trader.SellPrice(s); if (price <= 0) continue;
                shown++;
                var row = UIB.Img(sc2, s.id, Neon.Panel, new Color(0.03f, 0.05f, 0.11f, 0.7f), true); row.Size(-1, 54);
                if (s.rarity != Rarity.Common) { var ed = UIB.Img(row.transform, "E", Neon.Outline, Rarities.Tint(s.rarity), true); ed.rectTransform.Stretch(); ed.raycastTarget = false; }
                var ic = UIB.Img(row.transform, "I", d.icon, d.iconTint); ic.preserveAspect = true; ic.raycastTarget = false;
                ic.rectTransform.Place(new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(10, 0), new Vector2(40, 40));
                var n = UIB.Text(row.transform, "N", (s.count > 1 ? $"{s.count}x " : "") + s.DisplayName, 18, s.rarity != Rarity.Common ? Rarities.Tint(s.rarity) : Pal.Parchment, TextAlignmentOptions.MidlineLeft, true);
                n.rectTransform.Stretch(60, 4, 200, 4);
                var b = UIB.Button(row.transform, $"SELL  {Wallet.Format(price)}", () =>
                {
                    var why = trader.Sell(ss, inv, wallet);
                    if (why.Length > 0) Toast(why); else { Play(UISkin.I.drop, 0.4f); Toast($"Sold {ss.DisplayName} for {Wallet.Format(price)}"); }
                    windowDirty = true;
                }, 15);
                ((RectTransform)b.transform).Place(new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-8, 0), new Vector2(180, 38));
            }
            if (shown == 0) Line(sc2, "Nothing they want.", 18, Pal.Dim);
            Hints.Show("trade_tab", "Right-click an item in your inventory near a trader to sell it directly. Quality, wear and freshness change the price.");
        }
    }
}
