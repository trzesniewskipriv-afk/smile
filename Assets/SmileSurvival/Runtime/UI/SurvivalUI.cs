using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace SmileSurvival.UI
{
    public enum WindowTab { Inventory, Character, Body, Crafting, Game, Trade }

    /// <summary>
    /// The whole survival interface, generated at runtime:
    ///  HUD - vitals bars, level/XP, clock &amp; weather, status effects, hotbar 1-9, notifications, action progress
    ///  Window - Inventory (paper doll + pocket/backpack grids + vicinity + item details), Character (attributes, skills,
    ///           level-up points), Body (metabolism, nutrients, temperature, conditions, rest), Crafting (recipes)
    /// Keys: Tab/I inventory, K character, V body, B crafting, Esc close, 1-9 hotbar, Z rest, R rotate while dragging.
    /// </summary>
    public partial class SurvivalUI : MonoBehaviour
    {
        public static SurvivalUI Instance { get; private set; }

        Canvas canvas;
        RectTransform root, hud, overlay;
        AudioSource audioSrc;
        PlayerInventory inv; SurvivalStats stats; CharacterProgression prog; CraftingSystem crafting; SurvivalClock clock;
        SmileCharacter.PlayerController pc;

        public DragInfo Drag { get; private set; }
        public bool WindowOpen => window != null && window.gameObject.activeSelf;
        public ItemStack Selected { get; private set; }

        void Awake() { Instance = this; SmileCharacter.ThirdPersonCamera.Frozen = false; Time.timeScale = 1f; }

        void Start()
        {
            inv = PlayerInventory.Instance; stats = SurvivalStats.Instance; prog = CharacterProgression.Instance;
            crafting = CraftingSystem.Instance; clock = SurvivalClock.Instance;
            pc = inv ? inv.GetComponent<SmileCharacter.PlayerController>() : FindAnyObjectByType<SmileCharacter.PlayerController>();
            audioSrc = gameObject.AddComponent<AudioSource>(); audioSrc.playOnAwake = false; audioSrc.spatialBlend = 0f; audioSrc.volume = 0.6f;
            SmileCharacter.LootHUD.EnsureEventSystem();
            if (inv)
            {
                if (!inv.GetComponent<Wallet>()) inv.gameObject.AddComponent<Wallet>();
                if (!inv.GetComponent<RecipeBook>()) inv.gameObject.AddComponent<RecipeBook>();
                if (!inv.GetComponent<EquipmentVisuals>()) inv.gameObject.AddComponent<EquipmentVisuals>();
                if (!inv.GetComponent<SmileCharacter.EmoteWheel>()) inv.gameObject.AddComponent<SmileCharacter.EmoteWheel>();
            }
            BuildCanvas();
            BuildHud();
            BuildWindow();
            BuildOverlay();
            BuildExtras();

            if (inv) { inv.Message += Toast; inv.Changed += OnInventoryChanged; }
            if (stats) { stats.Message += Toast; stats.Died += ShowDeath; }
            if (prog) { prog.Message += ToastXp; prog.Changed += () => windowDirty = true; }
            if (RecipeBook.Instance) RecipeBook.Instance.Learned += _ => windowDirty = true;
            if (crafting) crafting.Message += Toast;
            if (SaveSystem.Instance) SaveSystem.Instance.Message += Toast;
            var lh = FindAnyObjectByType<SmileCharacter.LootHUD>();
            if (lh) lh.onInventoryButton = () => Toggle(WindowTab.Inventory);
            CloseWindow();
        }

        // ================= canvas =================
        void BuildCanvas()
        {
            var go = new GameObject("Survival Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.transform.SetParent(transform, false);
            canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 20;
            var sc = go.GetComponent<CanvasScaler>();
            sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; sc.referenceResolution = new Vector2(1920, 1080); sc.matchWidthOrHeight = 0.5f;
            root = (RectTransform)go.transform;
            hud = UIB.Rect("HUD", root).Stretch();
        }

        /// <summary>Other windows (quests, map) get Esc first: return true if it closed something.</summary>
        public static System.Func<bool> EscapeHandler;

        public static void Click() => Instance?.Play(UISkin.I.click, 0.5f);
        public void Play(AudioClip c, float v = 0.7f) { if (c && audioSrc) audioSrc.PlayOneShot(c, v); }

        // ================= HUD =================
        Image hpFill, stFill, foodFill, waterFill, xpFill, actionFill;
        TextMeshProUGUI hpText, stText, foodText, waterText, xpText, levelText, tempText, weightText, clockText, airText, actionText;
        RectTransform statusRow, toastRoot, hotbarRoot, actionRoot;
        readonly List<(Image back, Image icon, TextMeshProUGUI count)> hotbarSlots = new List<(Image, Image, TextMeshProUGUI)>();
        readonly List<Image> hotbarCooldowns = new List<Image>();

        void BuildHud()
        {
            var S = UISkin.I;
            // ---- vitals (bottom left): no panel, no frames - floating neon readouts with a soft shadow for legibility
            var vit = UIB.Rect("Vitals", hud).Place(new Vector2(0, 0), new Vector2(0, 0), new Vector2(26, 92), new Vector2(420, 232));   // above the loot buttons
            var shade = UIB.Img(vit, "Shade", Neon.Glow, new Color(0f, 0.01f, 0.03f, 0.55f)); shade.raycastTarget = false;
            shade.rectTransform.Stretch(-80, -60, -40, -70);
            var col = UIB.Rect("Col", vit).Stretch();
            UIB.Vertical(col, 7);
            var top = UIB.Rect("Top", col); top.Size(-1, 54); UIB.Horizontal(top, 12);
            var badge = UIB.Img(top, "Level", Neon.Hex, Neon.Cyan); badge.Size(52, 54); badge.preserveAspect = true;
            levelText = UIB.Text(badge.transform, "N", "1", 24, Color.white, TextAlignmentOptions.Center, true); levelText.rectTransform.Stretch();
            levelText.outlineWidth = 0.2f; levelText.outlineColor = new Color32(0, 20, 40, 255);
            var nameCol = UIB.Rect("Name", top); nameCol.Size(-1, -1, 1); UIB.Vertical(nameCol, 3);
            var nm = UIB.Text(nameCol, "Name", prog && !string.IsNullOrWhiteSpace(prog.characterName) ? prog.characterName.ToUpper() : "ALEX", 28, Neon.Cyan, TextAlignmentOptions.MidlineLeft, true); nm.Size(-1, 26);
            nm.characterSpacing = 6f; Shadow(nm);
            xpFill = UIB.Bar(nameCol, "XP", Pal.Xp, true, out xpText); xpFill.transform.parent.parent.GetComponent<RectTransform>().Size(-1, 14);
            xpText.fontSize = 11; xpText.alignment = TextAlignmentOptions.MidlineLeft; xpText.rectTransform.Stretch(4, 0, 4, 0);
            hpFill = Row(col, "HP", Pal.Health, S.iconHealth, out hpText);
            stFill = Row(col, "STA", Pal.Stamina, S.iconStamina, out stText);
            foodFill = Row(col, "NRG", Pal.Food, S.iconFood, out foodText);
            waterFill = Row(col, "H2O", Pal.Water, S.iconWater, out waterText);
            var info = UIB.Rect("Info", col); info.Size(-1, 20); UIB.Horizontal(info, 12, null, TextAnchor.MiddleLeft, true);
            tempText = UIB.Text(info, "Temp", "", 15, Neon.Mute); Shadow(tempText);
            weightText = UIB.Text(info, "Weight", "", 15, Neon.Mute, TextAlignmentOptions.MidlineRight); Shadow(weightText);

            // ---- clock + weather (top right): frameless too
            var tr = UIB.Rect("Clock", hud).Place(new Vector2(1, 1), new Vector2(1, 1), new Vector2(-26, -18), new Vector2(360, 74));
            var trShade = UIB.Img(tr, "Shade", Neon.Glow, new Color(0f, 0.01f, 0.03f, 0.5f)); trShade.raycastTarget = false; trShade.rectTransform.Stretch(-60, -30, -30, -30);
            clockText = UIB.Text(tr, "Time", "", 30, Neon.Cyan, TextAlignmentOptions.TopRight, true); clockText.rectTransform.Stretch(0, 0, 0, 30); clockText.characterSpacing = 4f; Shadow(clockText);
            airText = UIB.Text(tr, "Air", "", 15, Neon.Mute, TextAlignmentOptions.BottomRight); airText.rectTransform.Stretch(0, 40, 0, 6); Shadow(airText);
            statusRow = UIB.Rect("Status", hud).Place(new Vector2(1, 1), new Vector2(1, 1), new Vector2(-18, -100), new Vector2(600, 52));
            var hl = statusRow.gameObject.AddComponent<HorizontalLayoutGroup>(); hl.childAlignment = TextAnchor.UpperRight; hl.spacing = 6; hl.childControlWidth = hl.childControlHeight = false;

            // ---- hotbar (bottom centre, above the loot buttons)
            hotbarRoot = UIB.Rect("Hotbar", hud).Place(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 150), new Vector2(9 * 62, 60));
            for (int i = 0; i < 9; i++)
            {
                var slot = UIB.Img(hotbarRoot, "Slot" + i, S.slotFill ?? S.rounded, new Color(0.03f, 0.06f, 0.14f, 0.78f), true, 4f);
                slot.rectTransform.Place(new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(i * 62 + 2, 0), new Vector2(58, 58));
                var fr = UIB.Img(slot.transform, "Frame", S.slotFrame, new Color(0f, 0.94f, 1f, 0.4f), true, 4f); fr.rectTransform.Stretch(-1, -1, -1, -1); fr.raycastTarget = false;
                var ic = UIB.Img(slot.transform, "Icon", null, Color.white); ic.rectTransform.Stretch(7, 7, 7, 7); ic.preserveAspect = true; ic.raycastTarget = false;
                var key = UIB.Text(slot.transform, "Key", (i + 1).ToString(), 14, Pal.Brass, TextAlignmentOptions.TopLeft, true); key.rectTransform.Stretch(5, 2, 0, 0);
                var cnt = UIB.Text(slot.transform, "Count", "", 14, Color.white, TextAlignmentOptions.BottomRight, true); cnt.rectTransform.Stretch(0, 0, 5, 2);
                cnt.outlineWidth = 0.25f; cnt.outlineColor = new Color32(0, 0, 0, 255);
                slot.gameObject.AddComponent<HotbarSlotView>().index = i;
                var cd = UIB.Img(slot.transform, "Cooldown", Neon.Rect, new Color(0f, 0.02f, 0.06f, 0.72f)); cd.rectTransform.Stretch(3, 3, 3, 3); cd.raycastTarget = false;
                cd.type = Image.Type.Filled; cd.fillMethod = Image.FillMethod.Radial360; cd.fillOrigin = 2; cd.fillClockwise = false; cd.fillAmount = 0;
                hotbarCooldowns.Add(cd);
                hotbarSlots.Add((slot, ic, cnt));
            }

            // ---- notifications (right)
            toastRoot = UIB.Rect("Toasts", hud).Place(new Vector2(1, 0), new Vector2(1, 0), new Vector2(-18, 230), new Vector2(460, 400));
            var tv = toastRoot.gameObject.AddComponent<VerticalLayoutGroup>(); tv.childAlignment = TextAnchor.LowerRight; tv.spacing = 6; tv.childControlHeight = true; tv.childControlWidth = true; tv.childForceExpandHeight = false;

            // ---- action progress (crafting / eating)
            actionRoot = UIB.Rect("Action", hud).Place(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, -160), new Vector2(420, 54));
            actionFill = UIB.Bar(actionRoot, "Bar", Pal.Brass, false, out actionText);
            actionFill.transform.parent.parent.GetComponent<RectTransform>().Stretch();
            actionRoot.gameObject.SetActive(false);
        }

        /// <summary>One frameless vital: tinted icon, short code, slim bar, value on the right.</summary>
        Image Row(Transform parent, string code, Color c, Sprite icon, out TextMeshProUGUI value)
        {
            var row = UIB.Rect(code, parent); row.Size(-1, 26); UIB.Horizontal(row, 8);
            var ic = UIB.Img(row, "Icon", icon, icon ? new Color(c.r, c.g, c.b, 0.95f) : Color.clear); ic.Size(22, 22); ic.preserveAspect = true;
            var tag = UIB.Text(row, "Code", code, 18, c, TextAlignmentOptions.MidlineLeft, true); tag.Size(44, 26); tag.characterSpacing = 3f; Shadow(tag);
            var f = UIB.Bar(row, "Bar", c, true, out var inner);
            inner.gameObject.SetActive(false);
            f.transform.parent.parent.GetComponent<RectTransform>().Size(220, 14);
            value = UIB.Text(row, "Value", "", 15, Neon.Text, TextAlignmentOptions.MidlineLeft); value.Size(-1, 26, 1); Shadow(value);
            value.textWrappingMode = TextWrappingModes.NoWrap;
            return f;
        }

        static void Shadow(TextMeshProUGUI t)
        {
            t.fontMaterial.EnableKeyword("UNDERLAY_ON");
            t.fontMaterial.SetColor("_UnderlayColor", new Color(0, 0, 0, 0.85f));
            t.fontMaterial.SetFloat("_UnderlayOffsetX", 0.6f); t.fontMaterial.SetFloat("_UnderlayOffsetY", -0.6f); t.fontMaterial.SetFloat("_UnderlaySoftness", 0.35f);
        }

        float hudTimer;
        void UpdateHud()
        {
            if (stats == null) return;
            // bars move every frame (cheap); the text is rebuilt 10x a second - formatting ~20 strings per frame was
            // the HUD's main source of garbage
            hpFill.fillAmount = stats.health / stats.MaxHealth;
            stFill.fillAmount = stats.stamina / stats.MaxStamina;
            foodFill.fillAmount = stats.calories / SurvivalStats.MaxCalories;
            waterFill.fillAmount = stats.hydration / SurvivalStats.MaxHydration;
            stFill.color = stats.Exhausted ? Pal.Bad : Pal.Stamina;
            if (prog) xpFill.fillAmount = prog.LevelProgress;
            for (int i = 0; i < 9; i++)
            {
                var hs = inv ? inv.hotbar[i] : null;
                hotbarCooldowns[i].fillAmount = hs != null ? Cooldowns.Fraction(hs.id) : 0f;
            }

            // action progress
            bool crafting_ = crafting && crafting.Current != null;
            actionRoot.gameObject.SetActive(crafting_ || stats.resting);
            if (crafting_) actionFill.fillAmount = crafting.Progress;
            else if (stats.resting) actionFill.fillAmount = 1f - stats.fatigue / 100f;

            hudTextTimer -= Time.unscaledDeltaTime;
            if (hudTextTimer <= 0f)
            {
                hudTextTimer = 0.1f;
                hpText.text = $"{stats.health:0}<size=75%><color=#7896B8> / {stats.MaxHealth:0}</color></size>";
                stText.text = stats.Exhausted ? "<color=#FF3366>EXHAUSTED</color>" : $"{stats.stamina:0}<size=75%><color=#7896B8> / {stats.MaxStamina:0}</color></size>";
                foodText.text = $"{stats.calories:0}<size=75%><color=#7896B8> kcal</color></size>" + (stats.stomachVolume > 50 ? "  <size=70%><color=#FFE14D>+DIGEST</color></size>" : "");
                waterText.text = $"{stats.hydration / 1000f:0.00}<size=75%><color=#7896B8> L</color></size>";
                if (prog) { levelText.text = prog.level.ToString(); xpText.text = $"{prog.xp:0} / {CharacterProgression.LevelXpFor(prog.level):0} XP" + (prog.attributePoints + prog.skillPoints > 0 ? "   <color=#FFE14D>+ POINTS TO SPEND [K]</color>" : ""); }
                Color tc = stats.bodyTemperature < 36f ? Pal.Water : stats.bodyTemperature > 37.8f ? Pal.Warn : Pal.Parchment;
                tempText.text = $"Body <color=#{Pal.Hex(tc)}>{SmileSurvival.Options.OptionsRuntime.Temp(stats.bodyTemperature)}</color>  feels {SmileSurvival.Options.OptionsRuntime.Temp(stats.FeltTemperature, "0")}";
                if (inv) { var e = inv.Encumbrance; weightText.text = $"<color=#{Pal.Hex(e > 1f ? Pal.Bad : e > 0.75f ? Pal.Warn : Pal.Parchment)}>{inv.CarriedWeight:0.0} / {inv.CarryCapacity:0} kg</color>"; }
                if (clock) { clockText.text = clock.TimeText + (clock.IsNight ? "  NIGHT" : ""); airText.text = $"Air {SmileSurvival.Options.OptionsRuntime.Temp(stats.AirTemperature)}   Wind {clock.wind * 100:0}%{(stats.InWater ? "   In water" : "")}"; }

                // hotbar
                for (int i = 0; i < 9; i++)
                {
                    var s = inv ? inv.hotbar[i] : null;
                    if (s != null && (s.count <= 0 || (inv.ContainerOf(s) == null && !inv.equipped.ContainsValue(s)))) { inv.hotbar[i] = null; s = null; }
                    var (back, icon, count) = hotbarSlots[i];
                    icon.sprite = s?.Def?.icon; icon.color = s != null ? s.Def.iconTint : Color.clear;
                    count.text = s == null ? "" : s.count > 1 ? "x" + s.count : s.Def.maxCharges > 1 ? $"{s.charges}/{s.Def.maxCharges}" : "";
                }

                if (crafting_) actionText.text = $"Crafting {crafting.Current.displayName}" + (crafting.QueueLeft > 1 ? $"  ({crafting.QueueLeft} left)" : "");
                else if (stats.resting) actionText.text = "Resting...  (move to stop)";
            }

            // status effects: rebuild the icons only when the set of effects actually changed
            // (they used to be destroyed and re-created twice a second)
            hudTimer -= Time.unscaledDeltaTime;
            if (hudTimer <= 0f)
            {
                hudTimer = 0.5f;
                int sig = 17;
                foreach (var e in stats.effects)
                    unchecked { sig = sig * 31 + (e.name?.GetHashCode() ?? 0); sig = sig * 31 + e.severity; sig = sig * 31 + (e.description?.GetHashCode() ?? 0); sig = sig * 31 + (e.good ? 1 : 0); }
                if (sig != statusSig || statusRow.childCount == 0 && stats.effects.Count > 0)
                {
                    statusSig = sig;
                    UIB.Clear(statusRow);
                    foreach (var e in stats.effects.OrderByDescending(x => x.severity))
                    {
                        var b = UIB.Img(statusRow, e.name, UISkin.I.slotFill ?? UISkin.I.rounded, e.good ? Neon.Map(new Color(0.35f, 0.6f, 0.35f)) : e.severity >= 3 ? Neon.Map(new Color(0.85f, 0.25f, 0.2f)) : e.severity == 2 ? Neon.Map(new Color(0.85f, 0.55f, 0.2f)) : Neon.Map(new Color(0.6f, 0.5f, 0.35f)), true, 4f);
                        b.rectTransform.sizeDelta = new Vector2(48, 48);
                        var ic = UIB.Img(b.transform, "Icon", UISkin.I.StatusIcon(e.icon), Color.white); ic.rectTransform.Stretch(7, 7, 7, 7); ic.preserveAspect = true; ic.raycastTarget = false;
                        var trg = b.gameObject.AddComponent<HoverText>(); trg.title = e.name; trg.body = e.description;
                        if (e.severity >= 3 && !e.good) b.gameObject.AddComponent<Pulse>();
                    }
                }
            }
        }
        float hudTextTimer; int statusSig;

        // ================= notifications =================
        public void Toast(string text) => ToastC(text, Pal.Parchment);
        void ToastXp(string text) { ToastC(text, text.StartsWith("LEVEL") ? Pal.Warn : Neon.Map(new Color(0.8f, 0.7f, 1f))); if (text.StartsWith("LEVEL")) Play(UISkin.I.levelUp ?? UISkin.I.craft, 0.9f); }
        public void ToastC(string text, Color c)
        {
            if (toastRoot == null || string.IsNullOrEmpty(text)) return;
            var bg = UIB.Img(toastRoot, "Toast", UISkin.I.rounded, Neon.Map(new Color(0.1f, 0.07f, 0.05f, 0.85f)), true, 5f);
            bg.raycastTarget = false;
            var edge = UIB.Img(bg.transform, "Edge", null, Pal.Copper); edge.rectTransform.anchorMin = Vector2.zero; edge.rectTransform.anchorMax = new Vector2(0, 1); edge.rectTransform.sizeDelta = new Vector2(4, 0); edge.rectTransform.anchoredPosition = new Vector2(2, 0); edge.raycastTarget = false;
            var t = UIB.Text(bg.transform, "T", text, 18, c, TextAlignmentOptions.MidlineLeft);
            t.rectTransform.Stretch(14, 6, 10, 6);
            bg.Size(-1, Mathf.Max(36, t.GetPreferredValues(text, 420, 0).y + 14));
            bg.gameObject.AddComponent<Fade>().life = SmileSurvival.Options.OptionsRuntime.ToastLife;
            while (toastRoot.childCount > 7) { var o = toastRoot.GetChild(0).gameObject; o.transform.SetParent(null); Destroy(o); }
        }

        // ================= input =================
        GameObject lastSelectedGo; bool lastSelectedIsInput;   // cached so GetComponent isn't called every frame

        void Update()
        {
            var kb = Keyboard.current;
            if (kb != null)
            {
                var selGo = EventSystem.current ? EventSystem.current.currentSelectedGameObject : null;
                if (selGo != lastSelectedGo) { lastSelectedGo = selGo; lastSelectedIsInput = selGo && selGo.TryGetComponent<TMP_InputField>(out _); }
                bool typing = selGo && lastSelectedIsInput;
                if (!typing && !SmileSurvival.Options.OptionsMenu.IsOpen && SmileSurvival.Options.OptionsMenu.ClosedFrame != Time.frameCount)
                {
                    if (SmileSurvival.Options.SmileInput.Down("inventory")) Toggle(WindowTab.Inventory);
                    if (SmileSurvival.Options.SmileInput.Down("character")) Toggle(WindowTab.Character);
                    if (SmileSurvival.Options.SmileInput.Down("body")) Toggle(WindowTab.Body);
                    if (SmileSurvival.Options.SmileInput.Down("crafting")) Toggle(WindowTab.Crafting);
                    if (kb.escapeKey.wasPressedThisFrame) { if (EscapeHandler != null && EscapeHandler()) { } else if (BuildMode.Active || SmileCharacter.EmoteWheel.Open || Time.frameCount - BuildMode.LastEndFrame <= 1 || Time.frameCount - SmileCharacter.EmoteWheel.LastCloseFrame <= 1) { } else if (split && split.gameObject.activeSelf) CloseSplit(); else if (menu && menu.gameObject.activeSelf) CloseMenu(); else if (WindowOpen) CloseWindow(); else SmileSurvival.Options.OptionsMenu.Open(); }
                    if (SmileSurvival.Options.SmileInput.Down("trade") && !WindowOpen && inv && Trader.Nearest(inv.transform.position)) Open(WindowTab.Trade);
                    if (SmileSurvival.Options.SmileInput.Down("rest") && stats && !WindowOpen) stats.SetResting(!stats.resting);
                    for (int i = 0; i < 9; i++) if (SmileSurvival.Options.SmileInput.Down(HotbarActions[i]) && Drag == null) UseHotbar(i);
                    if (Drag != null && SmileSurvival.Options.SmileInput.Down("rotate_item")) RotateDrag();
                }
            }
            UpdateHud();
            UpdateExtras();
            if (WindowOpen) UpdateWindow();
            if (tooltip && tooltip.gameObject.activeSelf) PlaceTooltip();
        }

        public void UseHotbar(int i)
        {
            var s = inv?.hotbar[i]; if (s == null) return;
            DefaultAction(s, null);
        }

        // ================= overlay: drag, tooltip, menu, death =================
        RectTransform tooltip; TextMeshProUGUI tipTitle, tipBody; RectTransform menu; RectTransform death;

        void BuildOverlay()
        {
            overlay = UIB.Rect("Overlay", root).Stretch();
            tooltip = UIB.Img(overlay, "Tooltip", UISkin.I.rounded, Neon.Map(new Color(0.08f, 0.06f, 0.05f, 0.96f)), true, 4f).rectTransform;
            tooltip.pivot = new Vector2(0, 1); tooltip.anchorMin = tooltip.anchorMax = new Vector2(0, 0);
            var tf = UIB.Img(tooltip, "Frame", UISkin.I.roundedBordered ?? UISkin.I.rounded, Pal.Copper, true, 3f); tf.rectTransform.Stretch(); tf.raycastTarget = false;
            tooltip.GetComponent<Image>().raycastTarget = false;
            var tv = tooltip.gameObject.AddComponent<VerticalLayoutGroup>(); tv.padding = new RectOffset(14, 14, 10, 12); tv.spacing = 4; tv.childControlHeight = tv.childControlWidth = true; tv.childForceExpandHeight = false;
            tooltip.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            tooltip.sizeDelta = new Vector2(340, 100);
            tf.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            tipTitle = UIB.Text(tooltip, "Title", "", 22, Pal.Brass, TextAlignmentOptions.TopLeft, true);
            tipBody = UIB.Text(tooltip, "Body", "", 16, Pal.Parchment, TextAlignmentOptions.TopLeft);
            tooltip.gameObject.SetActive(false);

            menu = UIB.Img(overlay, "Menu", UISkin.I.rounded, Neon.Map(new Color(0.1f, 0.07f, 0.06f, 0.97f)), true, 4f).rectTransform;
            menu.pivot = new Vector2(0, 1); menu.anchorMin = menu.anchorMax = Vector2.zero;
            var mv = menu.gameObject.AddComponent<VerticalLayoutGroup>(); mv.padding = new RectOffset(6, 6, 6, 6); mv.spacing = 3; mv.childControlHeight = mv.childControlWidth = true; mv.childForceExpandHeight = false;
            menu.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            menu.sizeDelta = new Vector2(220, 10);
            menu.gameObject.SetActive(false);
        }

        public void ShowTooltip(ItemStack s, ItemView v)
        {
            if (s == null || s.Def == null || Drag != null) return;
            var d = s.Def;
            tipTitle.text = s.DisplayName;
            tipBody.text = ItemText(s, true);
            tooltip.gameObject.SetActive(true); tooltip.SetAsLastSibling();
            PlaceTooltip();
        }

        public void ShowText(string title, string body, RectTransform near)
        {
            tipTitle.text = title; tipBody.text = body;
            tooltip.gameObject.SetActive(true); tooltip.SetAsLastSibling(); PlaceTooltip();
        }
        public void HideTooltip() { if (tooltip) tooltip.gameObject.SetActive(false); }

        void PlaceTooltip()
        {
            var m = Mouse.current; if (m == null) return;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(overlay, m.position.ReadValue(), null, out var lp);
            var size = tooltip.rect.size; var area = overlay.rect.size;
            float x = lp.x + area.x * 0.5f + 18, y = lp.y + area.y * 0.5f - 18;
            if (x + size.x > area.x) x = lp.x + area.x * 0.5f - size.x - 18;
            if (y - size.y < 0) y = size.y + 4;
            tooltip.anchoredPosition = new Vector2(x, y);
        }

        public static string ItemText(ItemStack s, bool full)
        {
            var d = s.Def; var sb = new System.Text.StringBuilder();
            sb.Append($"<color=#{Pal.Hex(Pal.Dim)}>{d.category}  ·  {d.width}x{d.height}  ·  {s.TotalWeight:0.00} kg</color>\n");
            if (!string.IsNullOrEmpty(d.description)) sb.Append(d.description).Append('\n');
            void L(string k, string v, Color? c = null) => sb.Append($"<color=#{Pal.Hex(Pal.Dim)}>{k}</color>  <color=#{Pal.Hex(c ?? Pal.Parchment)}>{v}</color>\n");
            if (d.kcal != 0) L("Energy", $"{d.kcal:0} kcal" + (d.maxCharges > 1 ? $" ({d.maxCharges} portions)" : ""));
            if (d.water != 0) L("Water", $"{d.water:0} ml");
            if (d.protein + d.carbs + d.fat > 0) L("Nutrients", $"P {d.protein:0}  C {d.carbs:0}  F {d.fat:0}" + (d.vitamins > 0 ? $"  Vit {d.vitamins:0}" : ""));
            if (d.health != 0) L("Health", $"+{d.health:0}", Pal.Good);
            if (d.stopsBleeding) L("Stops bleeding", "yes", Pal.Good);
            if (d.curesPoisoning) L("Cures poisoning", "yes", Pal.Good);
            if (d.warmth != 0) L("Warmth", SmileSurvival.Options.OptionsRuntime.TempDelta(d.warmth), d.warmth > 0 ? Pal.Warn : Pal.Water);
            if (d.poisonChance > 0) L("Risk", $"{d.poisonChance * 100:0}% food poisoning", Pal.Bad);
            if (s.dirtyWater) L("Unboiled water", "boil it at a fire", Pal.Bad);
            if (d.maxCharges > 1 || d.refillWith == "water") L("Contents", $"{s.charges}/{d.maxCharges}");
            if (d.spoilHours > 0) L("Freshness", $"{s.Freshness * 100:0}%", s.Freshness < 0.3f ? Pal.Bad : Pal.Good);
            if (d.IsWearable) L("Slot", d.slot.ToString());
            if (d.insulation != 0) L("Insulation", SmileSurvival.Options.OptionsRuntime.TempDelta(d.insulation, "+0.#"));
            if (d.waterproof > 0) L("Waterproof", $"{d.waterproof * 100:0}%");
            if (d.armor > 0) L("Armor", $"{d.armor:0}");
            if (d.HasContainer) L("Storage", $"{d.pocketsW}x{d.pocketsH} ({d.pocketsW * d.pocketsH} slots)" + (s.contents != null ? $", {s.contents.UsedCells} used" : ""));
            if (d.carryBonus > 0) L("Carry", $"+{d.carryBonus:0} kg");
            if (d.damage > 0) L("Damage", $"{d.damage:0}");
            if (d.maxDurability > 0) L("Durability", $"{s.durability:0}/{d.maxDurability:0}");
            if (!string.IsNullOrEmpty(d.toolTags)) L("Tool", d.toolTags.Replace(",", ", "));
            if (!string.IsNullOrEmpty(d.teachesSkill)) L("Teaches", $"{d.teachesSkill} +{d.teachesXp:0} XP", Pal.Xp);
            if (full) sb.Append($"<size=85%><color=#{Pal.Hex(Pal.Dim)}>Double-click: use / equip · Right-click: options · Shift-click: move · Ctrl-click: split · R: rotate while dragging</color></size>");
            return sb.ToString().TrimEnd('\n');
        }

        // ---------- context menu ----------
        public void OpenContextMenu(ItemView v)
        {
            HideTooltip();
            UIB.Clear(menu);
            var s = v.stack; var d = s.Def; if (d == null) return;
            var head = UIB.Text(menu, "H", s.DisplayName, 18, Pal.Brass, TextAlignmentOptions.MidlineLeft, true); head.Size(-1, 26);
            void Opt(string label, System.Action a) { var b = UIB.Button(menu, label, () => { CloseMenu(); a(); }, 18, UISkin.I.rounded); b.GetComponent<Image>().color = Neon.Map(new Color(0.3f, 0.21f, 0.15f)); b.Size(-1, 34); b.GetComponentInChildren<TextMeshProUGUI>().alignment = TextAlignmentOptions.MidlineLeft; }
            string useLabel = UseLabel(d);
            if (useLabel != null) Opt(useLabel, () => stats?.TryUse(s));
            if (d.IsWearable && v.slot == EquipSlot.None) Opt("Equip", () => { inv.Equip(s); Play(UISkin.I.equip); });
            if (v.slot != EquipSlot.None) Opt("Take off", () => { inv.Unequip(v.slot); Play(UISkin.I.equip); });
            if (s.count > 1) Opt("Split stack...", () => OpenSplit(s));
            var trader = inv ? Trader.Nearest(inv.transform.position) : null;
            if (trader && v.grid != null && v.grid != VicinityGrid && v.slot == EquipSlot.None) Opt($"Sell  ({Wallet.Format(trader.SellPrice(s))})", () => { var why = trader.Sell(s, inv, Wallet.Instance); Toast(why.Length > 0 ? why : $"Sold {s.DisplayName}"); });
            if (v.grid != null && v.placed != null && d.width != d.height) Opt("Rotate", () => { var g = v.grid; var p = v.placed; g.items.Remove(p); if (!g.TryPlace(s, p.x, p.y, !p.rotated)) { g.items.Add(p); Toast("No room to rotate"); } });
            if (v.grid != null && VicinityGrid != null && v.grid != VicinityGrid) Opt("Move to vicinity", () => QuickTransfer(v));
            if (v.grid != null && v.grid == VicinityGrid) Opt("Take", () => QuickTransfer(v));
            Opt("Assign to hotbar", () => AssignHotbar(s));
            Opt("Drop", () => { if (v.grid == VicinityGrid) return; inv.Drop(s); Play(UISkin.I.drop); });
            Opt("Inspect", () => { Select(s); if (!WindowOpen) Open(WindowTab.Inventory); });
            menu.gameObject.SetActive(true); menu.SetAsLastSibling();
            RectTransformUtility.ScreenPointToLocalPointInRectangle(overlay, Mouse.current.position.ReadValue(), null, out var lp);
            menu.anchoredPosition = lp + overlay.rect.size * 0.5f + new Vector2(4, -4);
            Canvas.ForceUpdateCanvases();
            if (menu.anchoredPosition.y - menu.rect.height < 0) menu.anchoredPosition = new Vector2(menu.anchoredPosition.x, menu.rect.height + 4);
        }
        void CloseMenu() { if (menu) menu.gameObject.SetActive(false); }

        public static string UseLabel(ItemDef d)
        {
            if (!string.IsNullOrEmpty(d.placePrefab)) return "Place";
            if (!string.IsNullOrEmpty(d.teachesSkill) || !string.IsNullOrEmpty(d.teachesRecipe)) return "Read";
            if (!d.IsConsumable) return null;
            if (d.category == ItemCategory.Medical) return "Use";
            return d.water > 0 && d.kcal <= 0 ? "Drink" : "Eat";
        }

        public void AssignHotbar(ItemStack s)
        {
            for (int i = 0; i < 9; i++) if (inv.hotbar[i] == s) { Toast($"Already on hotbar slot {i + 1}"); return; }
            for (int i = 0; i < 9; i++) if (inv.hotbar[i] == null) { inv.hotbar[i] = s; Toast($"{s.Def.displayName} → hotbar {i + 1}"); inv.NotifyChanged(); return; }
            inv.hotbar[8] = s; inv.NotifyChanged();
        }

        public void DefaultAction(ItemView v) => DefaultAction(v.stack, v);
        public void DefaultAction(ItemStack s, ItemView v)
        {
            var d = s.Def; if (d == null) return;
            if (v != null && v.slot != EquipSlot.None) { inv.Unequip(v.slot); Play(UISkin.I.equip); return; }
            if (v != null && v.grid == VicinityGrid) { QuickTransfer(v); return; }
            if (d.IsWearable) { if (!inv.equipped.ContainsValue(s)) { inv.Equip(s); Play(UISkin.I.equip); } return; }
            if (UseLabel(d) != null) stats?.TryUse(s);
            else if (d.HasTag("knife") || d.HasTag("fire")) Toast($"{d.displayName} is used automatically when crafting.");
        }

        /// <summary>Shift-click: inventory ⇄ vicinity.</summary>
        public void QuickTransfer(ItemView v)
        {
            var g = VicinityGrid;
            if (v.grid == g && g != null)
            {
                g.Remove(v.stack);
                if (inv.AddToContainers(v.stack) > 0) { g.AutoAdd(v.stack); Toast("No room in your inventory"); }
                else { Play(UISkin.I.equip, 0.4f); inv.NotifyChanged(); }
            }
            else if (g != null && v.grid != null)
            {
                v.grid.Remove(v.stack);
                if (g.AutoAdd(v.stack) > 0) { v.grid.AutoAdd(v.stack); Toast("No room there"); }
                inv.NotifyChanged();
            }
        }

        public void Select(ItemStack s) { Selected = s; windowDirty = true; }

        // ---------- drag & drop ----------
        public void BeginDrag(ItemView v, PointerEventData e)
        {
            if (v.stack?.Def == null) return;
            CloseMenu(); HideTooltip();
            var d = v.stack.Def;
            Drag = new DragInfo { stack = v.stack, fromGrid = v.grid, fromPlaced = v.placed, fromSlot = v.slot, rotated = v.placed != null && v.placed.rotated, view = v };
            float cell = 52f;
            var ghost = ItemView.Create(overlay, v.stack, cell, Drag.rotated, false);
            Drag.ghost = (RectTransform)ghost.transform;
            Drag.ghost.anchorMin = Drag.ghost.anchorMax = Drag.ghost.pivot = new Vector2(0.5f, 0.5f);
            SizeGhost();
            ghost.GetComponent<Image>().raycastTarget = false;
            var cg = ghost.gameObject.AddComponent<CanvasGroup>(); cg.blocksRaycasts = false; cg.alpha = 0.85f;
            if (!v.TryGetComponent<CanvasGroup>(out var scg)) scg = v.gameObject.AddComponent<CanvasGroup>();
            scg.alpha = 0.35f;
            UpdateDrag(e);
        }

        void SizeGhost()
        {
            var d = Drag.stack.Def;
            int w = Drag.rotated ? d.height : d.width, h = Drag.rotated ? d.width : d.height;
            Drag.ghost.sizeDelta = new Vector2(w * 52f - 4, h * 52f - 4);
            var ic = Drag.ghost.Find("Icon") as RectTransform;
            if (ic) { ic.localRotation = Quaternion.Euler(0, 0, Drag.rotated ? 90 : 0); ic.anchorMin = ic.anchorMax = new Vector2(0.5f, 0.5f); ic.sizeDelta = Drag.rotated ? new Vector2(h * 52f - 14, w * 52f - 14) : new Vector2(w * 52f - 14, h * 52f - 14); ic.anchoredPosition = Vector2.zero; }
        }

        void RotateDrag() { if (Drag == null) return; var d = Drag.stack.Def; if (d.width == d.height) return; Drag.rotated = !Drag.rotated; SizeGhost(); }

        GridView hoverGrid;
        public void UpdateDrag(PointerEventData e)
        {
            if (Drag == null) return;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(overlay, e.position, null, out var lp);
            Drag.ghost.anchoredPosition = lp;
            var gv = RaycastFor<GridView>(e.position);
            if (hoverGrid && hoverGrid != gv) hoverGrid.HidePreview();
            hoverGrid = gv;
            if (gv != null)
            {
                var d = Drag.stack.Def; int w = Drag.rotated ? d.height : d.width, h = Drag.rotated ? d.width : d.height;
                var c = gv.CellAt(e.position, w, h, null);
                var target = gv.grid.At(Mathf.Clamp(c.x + w / 2, 0, gv.grid.width - 1), Mathf.Clamp(c.y + h / 2, 0, gv.grid.height - 1));
                bool ok = gv.grid.Fits(c.x, c.y, w, h, Drag.fromGrid == gv.grid ? Drag.fromPlaced : null) && !gv.grid.WouldNest(Drag.stack);
                bool merge = target != null && target.stack != Drag.stack && (target.stack.CanStackWith(Drag.stack) || (target.stack.contents != null && target.stack != Drag.stack));
                gv.ShowPreview(c, w, h, ok || merge);
            }
        }

        public void EndDrag(PointerEventData e)
        {
            if (Drag == null) return;
            var dg = Drag; Drag = null;
            if (hoverGrid) hoverGrid.HidePreview();
            Destroy(dg.ghost.gameObject);
            if (dg.view) { var cg = dg.view.GetComponent<CanvasGroup>(); if (cg) cg.alpha = 1f; }
            var s = dg.stack; var d = s.Def;
            int w = dg.rotated ? d.height : d.width, h = dg.rotated ? d.width : d.height;

            var gv = RaycastFor<GridView>(e.position);
            var slotV = RaycastFor<EquipSlotView>(e.position);
            var hot = RaycastFor<HotbarSlotView>(e.position);
            bool overUi = RaycastFor<RectTransform>(e.position, true) != null;

            if (hot != null) { inv.hotbar[hot.index] = s; inv.NotifyChanged(); Click(); RefreshAllGrids(); return; }

            if (slotV != null)
            {
                if (d.slot != slotV.slot) { Toast($"{d.displayName} doesn't go in the {slotV.slot} slot"); RefreshAllGrids(); return; }
                if (dg.fromSlot == slotV.slot) { RefreshAllGrids(); return; }
                if (s.contents != null && dg.fromGrid != null && dg.fromGrid.owner == s) { RefreshAllGrids(); return; }
                if (dg.fromGrid != null) dg.fromGrid.Remove(s);
                inv.Equip(s); Play(UISkin.I.equip); windowDirty = true; return;
            }

            if (gv != null)
            {
                var g = gv.grid;
                var c = gv.CellAt(e.position, w, h, null);
                var target = g.At(Mathf.Clamp(c.x + w / 2, 0, g.width - 1), Mathf.Clamp(c.y + h / 2, 0, g.height - 1));
                // merge stacks
                if (target != null && target.stack != s && target.stack.CanStackWith(s))
                {
                    int room = target.stack.Def.maxStack - target.stack.count; int move = Mathf.Min(room, s.count);
                    if (move > 0)
                    {
                        target.stack.count += move; s.count -= move;
                        if (s.count <= 0) RemoveFromSource(dg);
                        g.NotifyChanged(); dg.fromGrid?.NotifyChanged(); inv.NotifyChanged(); Click(); return;
                    }
                }
                // drop into a bag shown in the grid
                if (target != null && target.stack != s && target.stack.contents != null && !target.stack.contents.WouldNest(s))
                {
                    RemoveFromSource(dg);
                    if (target.stack.contents.AutoAdd(s) > 0) { RestoreToSource(dg); Toast($"{target.stack.Def.displayName} is full"); }
                    else { Toast($"Put into {target.stack.Def.displayName}"); Click(); }
                    inv.NotifyChanged(); return;
                }
                // place / move
                if (dg.fromSlot != EquipSlot.None)
                {
                    if (g.owner == s) { Toast("Can't put a bag inside itself"); RefreshAllGrids(); return; }
                    if (!inv.Unequip(dg.fromSlot, g, c.x, c.y, dg.rotated)) Toast("Doesn't fit there");
                    Play(UISkin.I.equip); windowDirty = true; return;
                }
                if (dg.fromGrid != null) dg.fromGrid.items.Remove(dg.fromPlaced);
                if (g.TryPlace(s, c.x, c.y, dg.rotated)) { dg.fromGrid?.NotifyChanged(); Click(); }
                else { if (dg.fromGrid != null) dg.fromGrid.items.Add(dg.fromPlaced); dg.fromGrid?.NotifyChanged(); Toast("Doesn't fit there"); }
                inv.NotifyChanged();
                return;
            }

            if (!overUi && dg.fromGrid != VicinityGrid)
            {
                // released over the world: drop it
                inv.Drop(s); Play(UISkin.I.drop); windowDirty = true; return;
            }
            RefreshAllGrids();
        }

        void RemoveFromSource(DragInfo dg)
        {
            if (dg.fromSlot != EquipSlot.None) inv.equipped.Remove(dg.fromSlot);
            else dg.fromGrid?.Remove(dg.stack);
        }
        void RestoreToSource(DragInfo dg)
        {
            if (dg.fromSlot != EquipSlot.None) inv.equipped[dg.fromSlot] = dg.stack;
            else if (dg.fromGrid != null && !dg.fromGrid.TryPlace(dg.stack, dg.fromPlaced.x, dg.fromPlaced.y, dg.fromPlaced.rotated)) dg.fromGrid.AutoAdd(dg.stack);
        }

        void RefreshAllGrids() { foreach (var g in FindObjectsByType<GridView>()) g.Refresh(); windowDirty = true; }

        // "hotbar_1".."hotbar_9" built once, so the hotbar check doesn't create 9 new strings every frame
        static readonly string[] HotbarActions = { "hotbar_1", "hotbar_2", "hotbar_3", "hotbar_4", "hotbar_5", "hotbar_6", "hotbar_7", "hotbar_8", "hotbar_9" };
        static readonly List<RaycastResult> hits = new List<RaycastResult>();
        T RaycastFor<T>(Vector2 screen, bool any = false) where T : Component
        {
            if (EventSystem.current == null) return null;
            var pe = new PointerEventData(EventSystem.current) { position = screen };
            hits.Clear(); EventSystem.current.RaycastAll(pe, hits);
            foreach (var h in hits)
            {
                if (h.gameObject == null) continue;
                if (any && h.gameObject.transform.IsChildOf(root)) return h.gameObject.GetComponentInParent<T>();
                var c = h.gameObject.GetComponentInParent<T>();
                if (c != null) return c;
            }
            return null;
        }

        // ---------- death ----------
        void ShowDeath()
        {
            if (death == null)
            {
                death = UIB.Img(overlay, "Death", null, Neon.Map(new Color(0.05f, 0, 0, 0.85f))).rectTransform.Stretch();
                var t = UIB.Text(death, "T", "YOU DIED", 96, Pal.Bad, TextAlignmentOptions.Center, true); t.rectTransform.Place(new Vector2(0.5f, 0.6f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(900, 140));
                var sub = UIB.Text(death, "S", "Alex succumbed to the wilderness.", 26, Pal.Parchment, TextAlignmentOptions.Center); sub.rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(900, 50));
                var b = UIB.Button(death, "Wake up", () => { stats.Respawn(); death.gameObject.SetActive(false); }, 26);
                ((RectTransform)b.transform).Place(new Vector2(0.5f, 0.4f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(300, 80));
            }
            death.gameObject.SetActive(true); death.SetAsLastSibling();
            CloseWindow();
        }
    }

    // ---------- small helpers ----------
    public class Fade : MonoBehaviour
    {
        public float life = 4f; float t; CanvasGroup cg;
        void Start() { cg = gameObject.AddComponent<CanvasGroup>(); cg.blocksRaycasts = false; }
        void Update() { t += Time.unscaledDeltaTime; if (t > life - 1f) cg.alpha = Mathf.Clamp01(life - t); if (t > life) Destroy(gameObject); }
    }

    public class Pulse : MonoBehaviour
    {
        void Update() { float s = 1f + 0.08f * Mathf.Sin(Time.unscaledTime * 6f); transform.localScale = new Vector3(s, s, 1); }
    }

    public class HoverText : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public string title, body;
        public System.Func<string> dynamicBody;
        public void OnPointerEnter(PointerEventData e) => SurvivalUI.Instance?.ShowText(title, dynamicBody != null ? dynamicBody() : body, (RectTransform)transform);
        public void OnPointerExit(PointerEventData e) => SurvivalUI.Instance?.HideTooltip();
    }
}
