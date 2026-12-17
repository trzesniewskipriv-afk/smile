using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmileSurvival.UI
{
    public partial class SurvivalUI
    {
        RectTransform window, content;
        WindowTab tab;
        bool windowDirty;
        float liveTimer;
        readonly Dictionary<WindowTab, Image> tabButtons = new Dictionary<WindowTab, Image>();
        WorldContainer vicinity;
        public GridContainer VicinityGrid => vicinity != null ? vicinity.Grid : null;
        readonly List<System.Action> liveUpdates = new List<System.Action>();
        Recipe selectedRecipe; string recipeFilter = "All";

        // ================= window shell =================
        void BuildWindow()
        {
            var S = UISkin.I;
            var dim = UIB.Img(root, "Window", null, Neon.Map(new Color(0, 0, 0, 0.45f)));
            window = dim.rectTransform.Stretch();
            var frameBg = UIB.Img(window, "Background", S.windowBackground ?? S.rounded, new Color(0.015f, 0.025f, 0.06f, 0.94f), true, 2.2f);
            frameBg.rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, 10), new Vector2(1640, 900));
            var frame = UIB.Img(frameBg.transform, "Frame", S.windowFrame, new Color(0f, 0.94f, 1f, 0.55f), true, 2.2f);
            frame.rectTransform.Stretch(0, 0, 0, 0); frame.raycastTarget = false;
            var scan = UIB.Img(frameBg.transform, "TopLine", Neon.Rect, Neon.Magenta); scan.raycastTarget = false;
            scan.rectTransform.Place(new Vector2(0, 1), new Vector2(0, 1), new Vector2(40, -3), new Vector2(260, 3));

            // header: title + tabs + close
            var header = UIB.Rect("Header", frameBg.transform).Place(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -26), new Vector2(1440, 64));
            UIB.Horizontal(header, 10, null, TextAnchor.MiddleCenter);
            AddTab(header, WindowTab.Inventory, "INVENTORY  [Tab]", S.tabInventory);
            AddTab(header, WindowTab.Character, "CHARACTER  [K]", S.tabCharacter);
            AddTab(header, WindowTab.Body, "BODY  [V]", S.tabBody);
            AddTab(header, WindowTab.Crafting, "CRAFTING  [B]", S.tabCrafting);
            AddTab(header, WindowTab.Game, "GAME  [Esc]", S.tabGame);
            AddTab(header, WindowTab.Trade, "TRADE  [T]", S.tabInventory);
            tabButtons[WindowTab.Trade].gameObject.SetActive(false);
            var close = UIB.Button(frameBg.transform, "", CloseWindow, 18, S.close ?? S.rounded);
            ((RectTransform)close.transform).Place(new Vector2(1, 1), new Vector2(1, 1), new Vector2(-40, -36), new Vector2(40, 40));

            content = UIB.Rect("Content", frameBg.transform).Stretch(44, 104, 44, 40);
        }

        void AddTab(Transform header, WindowTab t, string label, Sprite icon)
        {
            var b = UIB.Button(header, label, () => Open(t), 22, UISkin.I.tab);
            b.Size(232, 52);
            if (icon)
            {
                var lbl = b.GetComponentInChildren<TextMeshProUGUI>(); lbl.rectTransform.Stretch(58, 2, 8, 2);
                var ic = UIB.Img(b.transform, "Icon", icon, Color.white); ic.preserveAspect = true; ic.raycastTarget = false;
                ic.rectTransform.Place(new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(14, 0), new Vector2(40, 40));
            }
            tabButtons[t] = b.GetComponent<Image>();
        }

        public void Toggle(WindowTab t) { if (WindowOpen && tab == t) CloseWindow(); else Open(t); }

        public void Open(WindowTab t)
        {
            if (t == WindowTab.Game) { if (WindowOpen) CloseWindow(); SmileSurvival.Options.OptionsMenu.Open(); return; }   // the Esc menu replaced the old GAME tab
            if (stats && stats.dead) return;
            bool wasOpen = WindowOpen;
            tab = t; window.gameObject.SetActive(true); window.SetAsLastSibling(); overlay.SetAsLastSibling();
            if (pc) pc.InputBlocked = true;
            Time.timeScale = t == WindowTab.Game ? 0f : 1f;   // the game menu pauses the world
            SmileCharacter.ThirdPersonCamera.Frozen = true;
            if (stats && stats.resting) stats.SetResting(false);
            foreach (var kv in tabButtons) kv.Value.color = kv.Key == t ? new Color(0.0f, 0.42f, 0.55f, 1f) : new Color(0.05f, 0.09f, 0.19f, 0.95f);
            tabButtons[WindowTab.Trade].gameObject.SetActive(t == WindowTab.Trade || (inv && Trader.Nearest(inv.transform.position)));
            if (!wasOpen) Play(UISkin.I.open, 0.45f);
            vicinity = inv ? WorldContainer.Nearest(inv.transform.position, 3f) : null;
            Rebuild();
        }

        public void CloseWindow()
        {
            if (window) window.gameObject.SetActive(false);
            CloseMenu(); HideTooltip();
            if (pc) pc.InputBlocked = false;
            SmileCharacter.ThirdPersonCamera.Frozen = false;
            Time.timeScale = 1f;
            if (Drag != null) { Destroy(Drag.ghost.gameObject); Drag = null; }
        }

        void OnInventoryChanged() => windowDirty = true;

        void UpdateWindow()
        {
            // vicinity follows the player
            var near = inv ? WorldContainer.Nearest(inv.transform.position, 3f) : null;
            if (near != vicinity) { vicinity = near; windowDirty = true; }
            if (windowDirty && Drag == null) { windowDirty = false; Rebuild(); }
            liveTimer -= Time.unscaledDeltaTime;
            if (liveTimer <= 0f) { liveTimer = 0.25f; foreach (var a in liveUpdates) a(); }
        }

        void Rebuild()
        {
            liveUpdates.Clear();
            // a fresh container each time: tabs use different layout groups on it
            var parent = content.parent;
            content.gameObject.SetActive(false); content.SetParent(null, false); Destroy(content.gameObject);
            content = UIB.Rect("Content", parent).Stretch(44, 104, 44, 40);
            switch (tab)
            {
                case WindowTab.Inventory: BuildInventoryTab(); break;
                case WindowTab.Character: BuildCharacterTab(); break;
                case WindowTab.Body: BuildBodyTab(); break;
                case WindowTab.Crafting: BuildCraftingTab(); break;
                case WindowTab.Game: BuildGameTab(); break;
                case WindowTab.Trade: BuildTradeTab(); break;
            }
        }

        Image Section(Transform parent, string title, float w = -1, float flex = -1)
        {
            var p = UIB.Img(parent, title, UISkin.I.panelBackground ?? UISkin.I.rounded, new Color(0.04f, 0.07f, 0.15f, 0.72f), true, 3f);
            p.Size(w, -1, flex, 1);
            var edge = UIB.Img(p.transform, "Edge", Neon.Outline, new Color(0f, 0.94f, 1f, 0.18f), true); edge.rectTransform.Stretch(); edge.raycastTarget = false;
            var tick = UIB.Img(p.transform, "Tick", Neon.Rect, Neon.Cyan); tick.raycastTarget = false;
            tick.rectTransform.Place(new Vector2(0, 1), new Vector2(0, 1), new Vector2(10, -18), new Vector2(4, 20));
            var head = UIB.Text(p.transform, "Title", title, 26, Pal.Brass, TextAlignmentOptions.TopLeft, true);
            head.rectTransform.Place(new Vector2(0, 1), new Vector2(0, 1), new Vector2(22, -12), new Vector2(600, 32));
            return p;
        }

        RectTransform Body(Image section, float top = 50)
        {
            var r = UIB.Rect("Body", section.transform).Stretch(18, top, 18, 16);
            return r;
        }

        TextMeshProUGUI Line(Transform parent, string text, float size = 18, Color? c = null, float h = -1)
        {
            var t = UIB.Text(parent, "L", text, size, c ?? Pal.Parchment);
            t.Size(-1, h > 0 ? h : size + 8);
            return t;
        }

        // ================= INVENTORY =================
        void BuildInventoryTab()
        {
            UIB.Horizontal(content, 16, null, TextAnchor.UpperLeft, false);
            content.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = true;

            // ---- paper doll
            var doll = Section(content, "EQUIPMENT", 400);
            var dollBody = Body(doll);
            var sil = UIB.Img(dollBody, "Silhouette", UISkin.I.silhouette, Neon.Map(new Color(1, 1, 1, 0.35f)));
            sil.preserveAspect = true; sil.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -4), new Vector2(200, 560)); sil.raycastTarget = false;
            void Slot(EquipSlot s, float x, float y) => BuildEquipSlot(dollBody, s, new Vector2(x, y));
            float L = 8, R = 284, C = 146;
            Slot(EquipSlot.Head, C, 0); Slot(EquipSlot.Face, R, 0); Slot(EquipSlot.Secondary, L, 0);
            Slot(EquipSlot.Torso, L, -88); Slot(EquipSlot.Jacket, R, -88);
            Slot(EquipSlot.Vest, L, -176); Slot(EquipSlot.Back, R, -176);
            Slot(EquipSlot.Hands, L, -264); Slot(EquipSlot.Belt, R, -264);
            Slot(EquipSlot.Legs, L, -352); Slot(EquipSlot.Melee, R, -352);
            Slot(EquipSlot.Feet, L, -440); Slot(EquipSlot.Primary, R, -440);
            var statsBox = UIB.Rect("Stats", dollBody).Place(new Vector2(0, 0), new Vector2(0, 0), new Vector2(0, 0), new Vector2(362, 150));
            UIB.Vertical(statsBox, 2);
            var wFill = UIB.Bar(statsBox, "Weight", Pal.Copper, false, out var wText); wFill.transform.parent.parent.GetComponent<RectTransform>().Size(-1, 32);
            var st1 = Line(statsBox, "", 17); var st2 = Line(statsBox, "", 17); var st3 = Line(statsBox, "", 17);
            liveUpdates.Add(() =>
            {
                float e = inv.Encumbrance; wFill.fillAmount = Mathf.Clamp01(e); wFill.color = e > 1f ? Pal.Bad : e > 0.75f ? Pal.Warn : Pal.Copper;
                wText.text = $"WEIGHT  {inv.CarriedWeight:0.0} / {inv.CarryCapacity:0.0} kg";
                st1.text = $"Insulation <color=#5EF6FF>{SmileSurvival.Options.OptionsRuntime.TempDelta(inv.Insulation, "+0.0")}</color>    Waterproof <color=#4FC3FF>{inv.Waterproof * 100:0}%</color>";
                st2.text = $"Armor <color=#5EF6FF>{inv.Armor:0}</color>    Storage <color=#5EF6FF>{inv.Containers.Sum(c => c.UsedCells)}/{inv.Containers.Sum(c => c.width * c.height)}</color> slots";
                st3.text = $"Credits <color=#FFE14D>{Wallet.Format(Wallet.Instance ? Wallet.Instance.credits : 0)}</color>    <color=#{Pal.Hex(Pal.Dim)}>drag out to drop</color>";
            });

            // ---- worn containers
            var bags = Section(content, "POCKETS & BAGS", -1, 1);
            CategoryChips(bags.transform);
            var bagsBody = Body(bags, 92);
            var scroll = UIB.Scroll(bagsBody, "Scroll", out _); scroll.parent.parent.GetComponent<RectTransform>().Stretch();
            UIB.Vertical(scroll, 14, new RectOffset(4, 4, 4, 10), false);
            int shown = 0;
            foreach (var slot in new[] { EquipSlot.Back, EquipSlot.Jacket, EquipSlot.Vest, EquipSlot.Torso, EquipSlot.Legs, EquipSlot.Belt, EquipSlot.Head, EquipSlot.Hands, EquipSlot.Feet, EquipSlot.Face })
            {
                if (!inv.equipped.TryGetValue(slot, out var st) || st?.contents == null) continue;
                shown++;
                var g = st.contents;
                var block = UIB.Rect(g.name, scroll); UIB.Vertical(block, 4, null, false);
                var hdr = UIB.Rect("Hdr", block); hdr.Size(g.width * 52f, 30); UIB.Horizontal(hdr, 8);
                var ic = UIB.Img(hdr, "Icon", st.Def.icon, st.Def.iconTint); ic.Size(28, 28); ic.preserveAspect = true;
                var tl = UIB.Text(hdr, "T", $"{st.Def.displayName.ToUpper()}  <size=75%><color=#{Pal.Hex(Pal.Dim)}>{g.UsedCells}/{g.width * g.height}  ·  {g.TotalWeight:0.0} kg</color></size>", 20, Pal.Brass, TextAlignmentOptions.MidlineLeft, true);
                tl.Size(-1, 30, 1); tl.textWrappingMode = TextWrappingModes.NoWrap;
                var sortB = UIB.Button(hdr, "SORT", () => { g.Sort(); Click(); }, 14, UISkin.I.rounded); sortB.GetComponent<Image>().color = Neon.Map(new Color(0.35f, 0.25f, 0.18f)); sortB.Size(64, 26);
                GridView.Create(block, g, 52f);
            }
            if (shown == 0) Line(scroll, "You have no pockets. Wear clothes or a backpack.", 20, Pal.Dim);

            // ---- right column: vicinity + details
            var right = UIB.Rect("Right", content); right.Size(470, -1, 0, 1); UIB.Vertical(right, 16);
            right.GetComponent<VerticalLayoutGroup>().childForceExpandHeight = false;
            var vic = Section(right, vicinity != null ? "VICINITY - " + vicinity.title.ToUpper() : "VICINITY");
            vic.Size(-1, 390);
            var vicBody = Body(vic);
            if (vicinity != null && vicinity.locked)
            {
                UIB.Vertical(vicBody, 8, null, false);
                Line(vicBody, $"<color=#FF2E9A>LOCKED</color>  {vicinity.title}", 22, Pal.Parchment, 34);
                Line(vicBody, string.IsNullOrEmpty(vicinity.keyId) ? "Needs a lockpick." : $"Needs the {ItemDatabase.Instance?.Get(vicinity.keyId)?.displayName ?? vicinity.keyId} or a lockpick.", 17, Pal.Dim, 28);
                var vc = vicinity;
                var ub = UIB.Button(vicBody, "UNLOCK", () => { var why = vc.TryUnlock(inv); Toast(why.Length > 0 ? why : $"{vc.title} unlocked"); Play(UISkin.I.open, 0.5f); windowDirty = true; }, 20);
                ub.Size(180, 44);
            }
            else if (vicinity != null)
            {
                var vs = UIB.Scroll(vicBody, "Scroll", out _); vs.parent.parent.GetComponent<RectTransform>().Stretch();
                UIB.Vertical(vs, 6, new RectOffset(2, 2, 2, 2), false);
                var row = UIB.Rect("Row", vs); UIB.Horizontal(row, 8); row.Size(-1, 30);
                var take = UIB.Button(row, "TAKE ALL", TakeAll, 16, UISkin.I.rounded); take.GetComponent<Image>().color = Neon.Map(new Color(0.35f, 0.25f, 0.18f)); take.Size(120, 28);
                Line(row, "<size=85%>Shift-click to move items</size>", 16, Pal.Dim).Size(-1, 28, 1);
                GridView.Create(vs, vicinity.Grid, Mathf.Min(52f, 412f / vicinity.Grid.width));
            }
            else Line(vicBody, "Nothing nearby.\nDropped items and opened storage appear here.", 18, Pal.Dim, 60);

            var det = Section(right, "DETAILS"); det.Size(-1, -1, -1, 1);
            var detBody = Body(det);
            BuildDetails(detBody);
        }

        void BuildEquipSlot(Transform parent, EquipSlot s, Vector2 pos)
        {
            var S = UISkin.I;
            var bg = UIB.Img(parent, s + " slot", S.slotFill ?? S.rounded, Neon.Map(new Color(0.45f, 0.36f, 0.3f, 0.95f)), true, 4f);
            bg.rectTransform.Place(new Vector2(0, 1), new Vector2(0, 1), pos, new Vector2(76, 76));
            var view = bg.gameObject.AddComponent<EquipSlotView>(); view.slot = s;
            var fr = UIB.Img(bg.transform, "Frame", S.slotFrame, new Color(0f, 0.94f, 1f, 0.45f), true, 3.5f); fr.rectTransform.Stretch(0, 0, 0, 0); fr.raycastTarget = false;
            if (inv.equipped.TryGetValue(s, out var st) && st != null)
            {
                var iv = ItemView.Create(bg.transform, st, 72f, false);
                iv.slot = s; ((RectTransform)iv.transform).Stretch(4, 4, 4, 4);
            }
            else
            {
                var ph = UIB.Img(bg.transform, "Placeholder", S.SlotIcon(s), Neon.Map(new Color(1, 1, 1, 0.28f))); ph.preserveAspect = true; ph.raycastTarget = false;
                ph.rectTransform.Stretch(12, 12, 12, 16);
                var lbl = UIB.Text(bg.transform, "Lbl", s.ToString().ToUpper(), 11, Pal.Dim, TextAlignmentOptions.Bottom, true); lbl.rectTransform.Stretch(0, 0, 0, 3);
            }
        }

        void TakeAll()
        {
            if (vicinity == null) return;
            var g = vicinity.Grid; int moved = 0;
            foreach (var p in g.items.ToList())
            {
                g.items.Remove(p);
                if (inv.AddToContainers(p.stack) > 0) { g.items.Add(p); }
                else moved++;
            }
            g.NotifyChanged(); inv.NotifyChanged();
            Toast(moved > 0 ? $"Took {moved} item{(moved > 1 ? "s" : "")}" : "No room in your inventory");
            Play(UISkin.I.equip, 0.4f);
        }

        void BuildDetails(Transform parent)
        {
            var s = Selected;
            if (s == null || s.Def == null || (s.count <= 0)) { Line(parent, "Click an item to see its details.\nDouble-click to use or equip it.\nRight-click for more options.", 18, Pal.Dim, 90).rectTransform.Stretch(); return; }
            var d = s.Def;
            var top = UIB.Rect("Top", parent).Place(new Vector2(0, 1), new Vector2(0, 1), Vector2.zero, new Vector2(430, 96));
            var iconBg = UIB.Img(top, "IconBg", UISkin.I.slotFill ?? UISkin.I.rounded, ItemView.CategoryColor(d.category), true, 4f);
            iconBg.rectTransform.Place(new Vector2(0, 1), new Vector2(0, 1), Vector2.zero, new Vector2(92, 92));
            var ic = UIB.Img(iconBg.transform, "Icon", d.icon, d.iconTint); ic.preserveAspect = true; ic.rectTransform.Stretch(8, 8, 8, 8);
            var nm = UIB.Text(top, "Name", s.DisplayName + (s.count > 1 ? $"  x{s.count}" : ""), 26, Pal.Brass, TextAlignmentOptions.TopLeft, true);
            nm.rectTransform.Place(new Vector2(0, 1), new Vector2(0, 1), new Vector2(106, 0), new Vector2(330, 60));
            var body = UIB.Text(parent, "Desc", ItemText(s, false), 17, Pal.Parchment, TextAlignmentOptions.TopLeft);
            body.rectTransform.Stretch(0, 104, 0, 52);
            var btns = UIB.Rect("Buttons", parent).Place(new Vector2(0, 0), new Vector2(0, 0), Vector2.zero, new Vector2(430, 44));
            UIB.Horizontal(btns, 8, null, TextAnchor.MiddleLeft, true);
            var use = UseLabel(d);
            if (use != null) UIB.Button(btns, use.ToUpper(), () => stats.TryUse(s), 18);
            if (d.IsWearable && !inv.equipped.ContainsValue(s)) UIB.Button(btns, "EQUIP", () => { inv.Equip(s); Play(UISkin.I.equip); }, 18);
            if (inv.equipped.ContainsValue(s)) UIB.Button(btns, "TAKE OFF", () => { inv.Unequip(d.slot); Play(UISkin.I.equip); }, 18);
            if (s.count > 1) UIB.Button(btns, "SPLIT", () => inv.Split(s), 18);
            UIB.Button(btns, "HOTBAR", () => AssignHotbar(s), 18);
            UIB.Button(btns, "DROP", () => { inv.Drop(s); Selected = null; Play(UISkin.I.drop); }, 18);
        }

        // ================= CHARACTER =================
        void BuildCharacterTab()
        {
            UIB.Horizontal(content, 16, null, TextAnchor.UpperLeft, false);
            content.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = true;

            // ---- left: identity + attributes
            var left = Section(content, (prog ? prog.characterName.ToUpper() : "ALEX") + " - SURVIVOR", 560);
            var lb = Body(left); UIB.Vertical(lb, 8);
            var lvl = Line(lb, "", 24, Pal.Parchment, 34);
            var xpF = UIB.Bar(lb, "XP", Pal.Xp, false, out var xpT); xpF.transform.parent.parent.GetComponent<RectTransform>().Size(-1, 34);
            var pts = Line(lb, "", 19, Pal.Warn, 28);
            liveUpdates.Add(() =>
            {
                lvl.text = $"Level <color=#FFE14D>{prog.level}</color>";
                xpF.fillAmount = prog.LevelProgress; xpT.text = $"{prog.xp:0} / {CharacterProgression.LevelXpFor(prog.level):0} XP";
                pts.text = prog.attributePoints + prog.skillPoints > 0 ? $"Unspent: {prog.attributePoints} attribute, {prog.skillPoints} skill points" : "<color=#9E937F>Earn XP by surviving, crafting and training to level up.</color>";
            });
            Line(lb, "ATTRIBUTES", 24, Pal.Brass, 36).font = UISkin.I.headerFont ?? lvl.font;
            foreach (Attribute a in System.Enum.GetValues(typeof(Attribute)))
            {
                var row = UIB.Rect(a.ToString(), lb); row.Size(-1, 58); UIB.Vertical(row, 2);
                var top = UIB.Rect("Top", row); top.Size(-1, 30); UIB.Horizontal(top, 8);
                var name = UIB.Text(top, "N", a.ToString().ToUpper(), 22, Pal.Parchment, TextAlignmentOptions.MidlineLeft, true); name.Size(170, 30);
                var f = UIB.Bar(top, "Bar", AttrColor(a), true, out var t); f.transform.parent.parent.GetComponent<RectTransform>().Size(-1, 26, 1);
                var plus = UIB.Button(top, "+", () => { if (!prog.SpendAttributePoint(a)) Toast("No attribute points"); }, 22, UISkin.I.rounded); plus.Size(36, 30);
                plus.GetComponent<Image>().color = Neon.Cyan;
                var desc = UIB.Text(row, "D", AttrDesc(a), 14, Pal.Dim); desc.Size(-1, 22);
                var a_ = a;
                liveUpdates.Add(() => { float v = prog.GetAttribute(a_); f.fillAmount = (v - 1f) / 7f; t.text = $"{v:0.00} / 8"; plus.gameObject.SetActive(prog.attributePoints > 0); });
            }
            Line(lb, "", 6);
            var derived = Line(lb, "", 17, Pal.Parchment, 120);
            liveUpdates.Add(() => derived.text =
                $"Max health <color=#5EF6FF>{stats.MaxHealth:0}</color>   Max stamina <color=#5EF6FF>{stats.MaxStamina:0}</color>\n" +
                $"Carry capacity <color=#5EF6FF>{inv.CarryCapacity:0.0} kg</color>   Learning <color=#5EF6FF>x{0.7f + prog.intelligence * 0.1f:0.00}</color>\n" +
                $"Craft speed <color=#5EF6FF>x{1f / Mathf.Max(0.1f, (1f - prog.Perk("Crafting")) * Mathf.Lerp(1.2f, 0.8f, (prog.dexterity - 1f) / 7f)):0.00}</color>   Skill caps: STR {Cap(prog.strength)}  CON {Cap(prog.constitution)}  DEX {Cap(prog.dexterity)}  INT {Cap(prog.intelligence)}");

            // ---- right: skills
            var right = Section(content, "SKILLS", -1, 1);
            var rb = Body(right);
            var sc = UIB.Scroll(rb, "Scroll", out _); sc.parent.parent.GetComponent<RectTransform>().Stretch();
            UIB.Vertical(sc, 6, new RectOffset(2, 8, 2, 8));
            foreach (Attribute a in System.Enum.GetValues(typeof(Attribute)))
            {
                var grp = Line(sc, a.ToString().ToUpper() + " SKILLS", 20, AttrColor(a), 30); grp.font = UISkin.I.headerFont ?? grp.font;
                foreach (var sk in prog.skills.Where(x => x.attribute == a))
                {
                    var row = UIB.Img(sc, sk.name, UISkin.I.rounded, Neon.Map(new Color(0.08f, 0.06f, 0.05f, 0.55f)), true, 5f); row.Size(-1, 62);
                    var n = UIB.Text(row.transform, "N", sk.name.ToUpper(), 20, Pal.Parchment, TextAlignmentOptions.TopLeft, true); n.rectTransform.Place(new Vector2(0, 1), new Vector2(0, 1), new Vector2(12, -6), new Vector2(200, 26));
                    var tier = UIB.Text(row.transform, "T", "", 15, Pal.Brass, TextAlignmentOptions.TopLeft); tier.rectTransform.Place(new Vector2(0, 1), new Vector2(0, 1), new Vector2(12, -32), new Vector2(200, 24));
                    var barRoot = UIB.Rect("BarRoot", row.transform).Place(new Vector2(0, 1), new Vector2(0, 1), new Vector2(220, -8), new Vector2(360, 24));
                    var f = UIB.Bar(barRoot, "Bar", AttrColor(sk.attribute), true, out var bt); f.transform.parent.parent.GetComponent<RectTransform>().Stretch();
                    var perk = UIB.Text(row.transform, "P", "", 15, Pal.Dim, TextAlignmentOptions.TopLeft); perk.rectTransform.Place(new Vector2(0, 1), new Vector2(0, 1), new Vector2(222, -34), new Vector2(420, 24));
                    var plus = UIB.Button(row.transform, "+", null, 22, UISkin.I.rounded); ((RectTransform)plus.transform).Place(new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-10, 0), new Vector2(40, 40));
                    plus.GetComponent<Image>().color = Neon.Cyan;
                    var nm = sk.name; plus.onClick.AddListener(() => { if (!prog.SpendSkillPoint(nm)) Toast("No skill points"); });
                    var ht = row.gameObject.AddComponent<HoverText>(); ht.title = sk.name; ht.body = sk.description;
                    var skr = sk;
                    liveUpdates.Add(() =>
                    {
                        tier.text = $"Lv {skr.level}  ·  {CharacterProgression.Tier(skr.level)}";
                        f.fillAmount = skr.level >= CharacterProgression.MaxSkill ? 1f : skr.xp / CharacterProgression.SkillXpFor(skr.level);
                        bt.text = skr.level >= CharacterProgression.MaxSkill ? "MAX" : $"{skr.xp:0} / {CharacterProgression.SkillXpFor(skr.level):0}";
                        perk.text = string.Format(skr.perk, (skr.level * skr.perkPerLevel).ToString("0.#"));
                        plus.gameObject.SetActive(prog.skillPoints > 0 && skr.level < CharacterProgression.MaxSkill);
                    });
                }
            }
        }

        static int Cap(float a) => Mathf.Clamp(Mathf.RoundToInt(a * 2.5f), 4, CharacterProgression.MaxSkill);

        static Color AttrColor(Attribute a) => a switch
        {
            Attribute.Strength => Neon.Map(new Color(0.9f, 0.45f, 0.35f)), Attribute.Constitution => Neon.Map(new Color(0.45f, 0.8f, 0.45f)),
            Attribute.Dexterity => Neon.Map(new Color(0.95f, 0.8f, 0.4f)), _ => Neon.Map(new Color(0.5f, 0.65f, 1f))
        };

        static string AttrDesc(Attribute a) => a switch
        {
            Attribute.Strength => "Carry weight, melee, gathering. Trains by hauling heavy loads.",
            Attribute.Constitution => "Health, stamina, toughness. Trains by running and sprinting.",
            Attribute.Dexterity => "Crafting speed, stealth. Trains by crafting and sneaking.",
            _ => "Learning speed, skill caps. Trains by reading and crafting."
        };

        // ================= BODY =================
        void BuildBodyTab()
        {
            UIB.Horizontal(content, 16, null, TextAnchor.UpperLeft, true);
            content.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = true;

            // ---- metabolism
            var met = Section(content, "METABOLISM");
            var mb = Body(met); UIB.Vertical(mb, 7);
            BodyBar(mb, "ENERGY", Pal.Food, () => stats.calories / SurvivalStats.MaxCalories, () => $"{stats.calories:0} / {SurvivalStats.MaxCalories:0} kcal");
            BodyBar(mb, "HYDRATION", Pal.Water, () => stats.hydration / SurvivalStats.MaxHydration, () => $"{stats.hydration:0} / {SurvivalStats.MaxHydration:0} ml");
            BodyBar(mb, "STOMACH", Neon.Map(new Color(0.7f, 0.5f, 0.35f)), () => stats.StomachFill, () => $"{stats.stomachVolume:0} / {stats.stomachCapacity:0} ml" + (stats.stomachVolume > 1 ? "  digesting" : "  empty"));
            Line(mb, "NUTRIENTS", 22, Pal.Brass, 32).font = UISkin.I.headerFont;
            BodyBar(mb, "PROTEIN", Neon.Map(new Color(0.85f, 0.4f, 0.4f)), () => stats.protein / 100f, () => $"{stats.protein:0}%");
            BodyBar(mb, "CARBS", Neon.Map(new Color(0.95f, 0.8f, 0.4f)), () => stats.carbs / 100f, () => $"{stats.carbs:0}%");
            BodyBar(mb, "FAT", Neon.Map(new Color(0.95f, 0.65f, 0.3f)), () => stats.fat / 100f, () => $"{stats.fat:0}%");
            BodyBar(mb, "VITAMINS", Neon.Map(new Color(0.5f, 0.85f, 0.45f)), () => stats.vitamins / 100f, () => $"{stats.vitamins:0}%");
            var burn = Line(mb, "", 16, Pal.Dim, 64);
            liveUpdates.Add(() => burn.text = $"Activity x{stats.Activity:0.0}  ·  burning ~{95f * stats.Activity * (stats.bodyTemperature < 36.5f ? 1.4f : 1f):0} kcal/h\nProtein heals faster · Carbs fuel stamina · Vitamins keep you healthy");

            // ---- temperature & condition
            var cond = Section(content, "CONDITION");
            var cb = Body(cond); UIB.Vertical(cb, 7);
            BodyBar(cb, "HEALTH", Pal.Health, () => stats.health / stats.MaxHealth, () => $"{stats.health:0} / {stats.MaxHealth:0}");
            BodyBar(cb, "STAMINA", Pal.Stamina, () => stats.stamina / stats.MaxStamina, () => $"{stats.stamina:0} / {stats.MaxStamina:0}");
            BodyBar(cb, "BODY TEMP", Neon.Map(new Color(0.95f, 0.55f, 0.3f)), () => Mathf.InverseLerp(32f, 41f, stats.bodyTemperature), () => SmileSurvival.Options.OptionsRuntime.Temp(stats.bodyTemperature));
            BodyBar(cb, "WETNESS", Neon.Map(new Color(0.4f, 0.6f, 0.95f)), () => stats.wetness, () => $"{stats.wetness * 100:0}%");
            BodyBar(cb, "FATIGUE", Neon.Map(new Color(0.6f, 0.5f, 0.85f)), () => stats.fatigue / 100f, () => $"{stats.fatigue:0}%");
            var env = Line(cb, "", 17, Pal.Parchment, 130);
            liveUpdates.Add(() => env.text =
                $"Air <color=#5EF6FF>{SmileSurvival.Options.OptionsRuntime.Temp(stats.AirTemperature)}</color>   Feels like <color=#5EF6FF>{SmileSurvival.Options.OptionsRuntime.Temp(stats.FeltTemperature)}</color>\n" +
                $"Clothing insulation <color=#5EF6FF>{SmileSurvival.Options.OptionsRuntime.TempDelta(inv.Insulation, "+0.0")}</color>   Wind {(clock ? clock.wind * 100 : 0):0}%\n" +
                $"Bleeding <color=#{Pal.Hex(stats.bleeding > 0 ? Pal.Bad : Pal.Good)}>{(stats.bleeding == 0 ? "none" : stats.bleeding == 1 ? "light" : stats.bleeding == 2 ? "heavy" : "severe")}</color>   " +
                $"Poisoning <color=#{Pal.Hex(stats.poisonHours > 0 ? Pal.Bad : Pal.Good)}>{(stats.poisonHours > 0 ? $"{stats.poisonHours:0.0} h" : "none")}</color>\n" +
                $"{(stats.NearFire ? "<color=#FFB060>Warming at a fire</color>" : "")}{(stats.InWater ? "  <color=#4FC3FF>Standing in water</color>" : "")}");
            var restRow = UIB.Rect("Rest", cb); restRow.Size(-1, 52); UIB.Horizontal(restRow, 10, null, TextAnchor.MiddleLeft, true);
            UIB.Button(restRow, "REST  [Z]", () => { CloseWindow(); stats.SetResting(true); }, 22);
            UIB.Button(restRow, "STOP BLEEDING", () => { var b = inv.AllStacks.FirstOrDefault(x => x.Def != null && x.Def.stopsBleeding); if (b != null) stats.TryUse(b); else Toast("You have nothing to stop bleeding (bandage or rag)"); }, 20);

            // ---- status effects
            var eff = Section(content, "STATUS EFFECTS");
            var eb = Body(eff);
            var list = UIB.Rect("List", eb).Stretch(); UIB.Vertical(list, 8);
            float t = 0;
            liveUpdates.Add(() =>
            {
                t -= 0.25f; if (t > 0) return; t = 1f;
                UIB.Clear(list);
                if (stats.effects.Count == 0) Line(list, "You feel fine.", 20, Pal.Good, 30);
                foreach (var e in stats.effects.OrderByDescending(x => x.good ? -1 : x.severity))
                {
                    var r = UIB.Img(list, e.name, UISkin.I.rounded, Neon.Map(new Color(0.08f, 0.06f, 0.05f, 0.6f)), true, 5f); r.Size(-1, 64);
                    var ic = UIB.Img(r.transform, "I", UISkin.I.StatusIcon(e.icon), Color.white); ic.preserveAspect = true; ic.rectTransform.Place(new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(8, 0), new Vector2(46, 46));
                    var col = e.good ? Pal.Good : e.severity >= 3 ? Pal.Bad : e.severity == 2 ? Pal.Warn : Pal.Parchment;
                    var n = UIB.Text(r.transform, "N", e.name.ToUpper(), 19, col, TextAlignmentOptions.TopLeft, true); n.rectTransform.Stretch(64, 6, 8, 30);
                    var d = UIB.Text(r.transform, "D", e.description, 14, Pal.Dim, TextAlignmentOptions.TopLeft); d.rectTransform.Stretch(64, 30, 8, 4);
                }
            });
        }

        void BodyBar(Transform parent, string label, Color c, System.Func<float> v, System.Func<string> text)
        {
            var row = UIB.Rect(label, parent); row.Size(-1, 32); UIB.Horizontal(row, 10);
            var n = UIB.Text(row, "N", label, 18, Pal.Parchment, TextAlignmentOptions.MidlineLeft, true); n.Size(130, 32);
            var f = UIB.Bar(row, "Bar", c, true, out var t); f.transform.parent.parent.GetComponent<RectTransform>().Size(-1, 28, 1);
            liveUpdates.Add(() => { f.fillAmount = Mathf.Clamp01(v()); t.text = text(); });
        }

        // ================= CRAFTING =================
        void BuildCraftingTab()
        {
            UIB.Horizontal(content, 16, null, TextAnchor.UpperLeft, false);
            content.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = true;
            var db = ItemDatabase.Instance; if (db == null) return;

            var left = Section(content, "RECIPES", 620);
            var lb = Body(left);
            var cats = UIB.Rect("Cats", lb).Place(new Vector2(0, 1), new Vector2(0, 1), Vector2.zero, new Vector2(584, 36));
            UIB.Horizontal(cats, 6, null, TextAnchor.MiddleLeft, true);
            foreach (var c in new[] { "All" }.Concat(db.recipes.Select(r => r.category).Distinct()))
            {
                var cc = c;
                var b = UIB.Button(cats, c.ToUpper(), () => { recipeFilter = cc; Rebuild(); }, 15, UISkin.I.rounded);
                b.GetComponent<Image>().color = c == recipeFilter ? new Color(0f, 0.42f, 0.55f) : new Color(0.05f, 0.09f, 0.19f);
            }
            var listRoot = UIB.Rect("ListRoot", lb).Stretch(0, 46, 0, 0);
            var sc = UIB.Scroll(listRoot, "Scroll", out _); sc.parent.parent.GetComponent<RectTransform>().Stretch();
            UIB.Vertical(sc, 5, new RectOffset(2, 8, 2, 8));
            foreach (var r in db.recipes.Where(x => (recipeFilter == "All" || x.category == recipeFilter) && crafting.Known(x))
                                         .OrderBy(x => crafting.Unlocked(x) ? 0 : 1).ThenBy(x => crafting.Check(x).Length > 0 ? 1 : 0).ThenBy(x => x.displayName))
            {
                var rr = r;
                var why = crafting.Check(r); bool can = why.Length == 0, unlocked = crafting.Unlocked(r);
                var row = UIB.Img(sc, r.id, UISkin.I.rounded, r == selectedRecipe ? new Color(0f, 0.32f, 0.45f, 0.9f) : new Color(0.03f, 0.05f, 0.11f, 0.6f), true, 5f);
                row.Size(-1, 58);
                var btn = row.gameObject.AddComponent<Button>(); btn.navigation = new Navigation { mode = Navigation.Mode.None };
                btn.onClick.AddListener(() => { selectedRecipe = rr; Click(); Rebuild(); });
                var od = db.Get(r.output.id);
                var ic = UIB.Img(row.transform, "I", od?.icon, od != null ? od.iconTint : Color.white); ic.preserveAspect = true; ic.raycastTarget = false;
                ic.rectTransform.Place(new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(8, 0), new Vector2(46, 46));
                var n = UIB.Text(row.transform, "N", (r.output.count > 1 ? $"{r.output.count}x " : "") + r.displayName, 20, can ? Pal.Parchment : unlocked ? Pal.Dim : Neon.Map(new Color(0.5f, 0.45f, 0.4f)), TextAlignmentOptions.TopLeft, true);
                n.rectTransform.Stretch(64, 6, 8, 26);
                var s = UIB.Text(row.transform, "S", can ? $"<color=#{Pal.Hex(Pal.Good)}>Ready to craft</color>" : why, 14, can ? Pal.Good : Pal.Bad, TextAlignmentOptions.TopLeft);
                s.rectTransform.Stretch(64, 32, 8, 4);
            }

            var right = Section(content, "BLUEPRINT", -1, 1);
            var rb = Body(right);
            var r0 = selectedRecipe ?? db.recipes.FirstOrDefault(x => crafting.Check(x).Length == 0) ?? db.recipes.FirstOrDefault();
            if (r0 == null) return;
            selectedRecipe = r0;
            var o = db.Get(r0.output.id);
            var head = UIB.Rect("Head", rb).Place(new Vector2(0, 1), new Vector2(0, 1), Vector2.zero, new Vector2(800, 120));
            var ibg = UIB.Img(head, "IconBg", UISkin.I.slotFill ?? UISkin.I.rounded, o != null ? ItemView.CategoryColor(o.category) : Color.gray, true, 4f);
            ibg.rectTransform.Place(new Vector2(0, 1), new Vector2(0, 1), Vector2.zero, new Vector2(112, 112));
            var bic = UIB.Img(ibg.transform, "I", o?.icon, o != null ? o.iconTint : Color.white); bic.preserveAspect = true; bic.rectTransform.Stretch(10, 10, 10, 10);
            var title = UIB.Text(head, "T", (r0.output.count > 1 ? $"{r0.output.count}x " : "") + r0.displayName.ToUpper(), 34, Pal.Brass, TextAlignmentOptions.TopLeft, true);
            title.rectTransform.Place(new Vector2(0, 1), new Vector2(0, 1), new Vector2(130, 0), new Vector2(660, 44));
            var desc = UIB.Text(head, "D", o?.description ?? "", 17, Pal.Parchment, TextAlignmentOptions.TopLeft);
            desc.rectTransform.Place(new Vector2(0, 1), new Vector2(0, 1), new Vector2(130, -46), new Vector2(660, 70));

            var req = UIB.Rect("Req", rb).Stretch(0, 136, 0, 80); UIB.Vertical(req, 6);
            Line(req, "INGREDIENTS", 22, Pal.Brass, 30).font = UISkin.I.headerFont;
            foreach (var ing in r0.ingredients)
            {
                var d = db.Get(ing.id); int have = inv.Count(ing.id);
                var row = UIB.Rect(ing.id, req); row.Size(-1, 40); UIB.Horizontal(row, 10);
                var ic2 = UIB.Img(row, "I", d?.icon, d != null ? d.iconTint : Color.white); ic2.Size(38, 38); ic2.preserveAspect = true;
                var t = UIB.Text(row, "T", $"{d?.displayName ?? ing.id}", 19, Pal.Parchment); t.Size(-1, 38, 1);
                var c = UIB.Text(row, "C", $"{have} / {ing.count}", 19, have >= ing.count ? Pal.Good : Pal.Bad, TextAlignmentOptions.MidlineRight, true); c.Size(120, 38);
            }
            var extra = new List<string>();
            if (r0.tools != null) foreach (var tl in r0.tools.Where(x => !string.IsNullOrEmpty(x))) extra.Add($"Tool: <color=#{Pal.Hex(inv.HasTool(tl) ? Pal.Good : Pal.Bad)}>{tl}</color>");
            if (r0.needsFire) { HeatSource.HeatAt(inv.transform.position, out bool f); extra.Add($"Fire nearby: <color=#{Pal.Hex(f ? Pal.Good : Pal.Bad)}>{(f ? "yes" : "no")}</color>"); }
            extra.Add($"Skill: {r0.skill} {r0.skillLevel}+  <color=#{Pal.Hex(crafting.Unlocked(r0) ? Pal.Good : Pal.Bad)}>(you: {prog.SkillLevel(r0.skill)})</color>");
            extra.Add($"Time: {crafting.CraftSeconds(r0):0.0} s   ·   XP: {r0.xp:0} {r0.skill}");
            Line(req, string.Join("\n", extra), 18, Pal.Parchment, 30 * extra.Count);

            var btns = UIB.Rect("Btns", rb).Place(new Vector2(0, 0), new Vector2(0, 0), Vector2.zero, new Vector2(700, 64));
            UIB.Horizontal(btns, 12, null, TextAnchor.MiddleLeft, true);
            var why0 = crafting.Check(r0);
            var b1 = UIB.Button(btns, "CRAFT", () => { if (crafting.Craft(r0, 1)) Play(UISkin.I.craft); windowDirty = true; }, 24); b1.interactable = why0.Length == 0;
            var b5 = UIB.Button(btns, "CRAFT x5", () => { if (crafting.Craft(r0, 5)) Play(UISkin.I.craft); windowDirty = true; }, 24); b5.interactable = why0.Length == 0;
            UIB.Button(btns, "CANCEL", () => crafting.Cancel(), 24);
            var prog_ = UIB.Bar(rb, "Progress", Pal.Brass, false, out var pt);
            prog_.transform.parent.parent.GetComponent<RectTransform>().Place(new Vector2(0, 0), new Vector2(0, 0), new Vector2(0, 70), new Vector2(700, 34));
            liveUpdates.Add(() => { prog_.fillAmount = crafting.Current != null ? crafting.Progress : 0f; pt.text = crafting.Current != null ? $"Crafting {crafting.Current.displayName}..." : why0.Length > 0 ? why0 : "Ready"; });
        }
    }
}
