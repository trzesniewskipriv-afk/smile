using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using SmileSurvival.UI;

namespace SmileSurvival.Options
{
    /// <summary>
    /// The Esc menu, laid out like SCUM's: a pause screen with STATUS / SAVE / LOAD, a "WORLD SETTINGS" page with the
    /// single-player rules (difficulty, metabolism, damage, wildlife, time, saving) and a "SETTINGS" page (game, controls,
    /// graphics, display, audio). Rows use "&lt; value &gt;" selectors and sliders, a description panel explains the hovered
    /// option, right-click resets it. Built in code with SharpUI sprites recoloured to the neon cyberpunk palette.
    /// </summary>
    [DefaultExecutionOrder(-400)]
    public class OptionsMenu : MonoBehaviour
    {
        // =================================================================== static API
        public static OptionsMenu I { get; private set; }
        public static bool IsOpen => I != null && I.isOpen;
        public static int OpenedFrame = -10, ClosedFrame = -10;

        public static void Ensure()
        {
            if (I) return;
            var go = new GameObject("Smile Options Menu");
            DontDestroyOnLoad(go);
            I = go.AddComponent<OptionsMenu>();
        }
        public static void Open(string page = "home") { Ensure(); I.DoOpen(page); }
        public static void Close() { if (IsOpen) I.DoClose(); }
        public static void Toggle() { if (IsOpen) I.DoClose(); else Open(); }
        /// <summary>Open straight on a Settings tab (GameOptions.TabGraphics, TabControls...).</summary>
        public static void OpenSettings(string tab = GameOptions.TabGame) { Ensure(); I.settingsTab = tab; I.DoOpen("settings"); if (I.page == "settings") I.ShowPage("settings"); }
        /// <summary>Open straight on a World Settings tab (GameOptions.TabDifficulty, TabMetabolism...).</summary>
        public static void OpenWorld(string tab = GameOptions.TabDifficulty) { Ensure(); I.worldTab = tab; I.DoOpen("world"); if (I.page == "world") I.ShowPage("world"); }
        public static void Restyle() { if (I && I.canvas && I.root) I.Rebuild(); }
        public static void ToastStatic(string msg) { if (I && I.isOpen) I.Toast(msg); else SurvivalUI.Instance?.Toast(msg); }

        // =================================================================== palette
        static readonly Color[] Accents = { Neon.Cyan, Neon.Magenta, new Color(0.3f, 1f, 0.45f), Neon.Yellow, Neon.Violet };
        static Color A => Accents[Mathf.Clamp(GameOptions.Idx("ui_accent"), 0, Accents.Length - 1)];
        static Color A2 => GameOptions.Idx("ui_accent") == 1 ? Neon.Cyan : Neon.Magenta;
        static Color TextC => Neon.Text;
        static Color MuteC => Neon.Mute;
        static Color Al(Color c, float a) { c.a = a; return c; }
        static string Hex(Color c) => ColorUtility.ToHtmlStringRGB(c);
        static SmileOptionsSkin Skin => SmileOptionsSkin.I;
        static TMP_FontAsset HeadFont => UISkin.I.headerFont ? UISkin.I.headerFont : TMP_Settings.defaultFontAsset;
        static TMP_FontAsset BodyFont => TMP_Settings.defaultFontAsset ? TMP_Settings.defaultFontAsset : UISkin.I.bodyFont;   // clean sans (the survival body font is a slab serif)
        static bool Fx => GameOptions.On("ui_glitch") && !GameOptions.On("ui_reduce_flash");

        // =================================================================== state
        Canvas canvas; CanvasScaler scaler; RectTransform root, content, toastRoot, modalRoot, scanBar; CanvasGroup rootCg;
        TextMeshProUGUI title, ghostA, ghostB, headerInfo, pageTag;
        bool isOpen; string page = "home";
        string worldTab = GameOptions.TabDifficulty, settingsTab = GameOptions.TabGame;
        float prevTimeScale = 1f, liveTimer, glitchNext, glitchUntil; CursorLockMode prevLock; bool prevCursor;
        readonly Dictionary<string, NavItem> nav = new Dictionary<string, NavItem>();
        readonly List<Row> rows = new List<Row>();
        readonly List<Texture2D> thumbs = new List<Texture2D>();
        readonly List<System.Action> live = new List<System.Action>();
        readonly List<System.Action> liveRun = new List<System.Action>();   // reused copy of `live` (a callback may rebuild the page)
        Row hovered, listening; int listenSlot, listenFrame;
        TextMeshProUGUI infoTitle, infoValue, infoDesc, infoNote; GameObject infoReset;
        TextMeshProUGUI modalTitle, modalBody, modalYesTxt, modalNoTxt; GameObject modalNoBtn; System.Action modalYes, modalNo; float modalDeadline = -1f; string modalBodyFmt;
        ScrollRect listScroll; float keepScroll = -1f;
        AudioSource sfx;
        bool refreshing;
        readonly List<Canvas> hiddenCanvases = new List<Canvas>();
        static Texture2D scanTex, gradTex; static Sprite gradSprite;

        class NavItem { public Image bg, bar; public TextMeshProUGUI txt, num; }
        class Row
        {
            public Opt o; public RectTransform rt; public Image bg, bar, changed; public float baseAlpha;
            public TextMeshProUGUI label, value; public Slider slider; public readonly List<Image> pips = new List<Image>();
            public TextMeshProUGUI[] keyTxt; public Image[] keyEdge;
        }

        // =================================================================== lifecycle
        void Awake()
        {
            I = this;
            var cgo = new GameObject("Options Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            cgo.layer = 5; cgo.transform.SetParent(transform, false);
            canvas = cgo.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 650;
            scaler = cgo.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; scaler.matchWidthOrHeight = 0.5f;
            var s = new GameObject("UI Sfx"); s.transform.SetParent(transform, false);
            sfx = s.AddComponent<AudioSource>(); sfx.playOnAwake = false; sfx.ignoreListenerPause = true; sfx.spatialBlend = 0f;
            cgo.SetActive(false);
            GameOptions.Changed += OnOptionChanged;
        }
        void OnDestroy() { GameOptions.Changed -= OnOptionChanged; if (I == this) I = null; }

        void OnOptionChanged(Opt o) { if (isOpen && !refreshing) RefreshRows(); }

        void DoOpen(string p)
        {
            if (isOpen) { ShowPage(p); return; }
            SmileCharacter.LootHUD.EnsureEventSystem();
            var ui = SurvivalUI.Instance;
            if (ui && ui.WindowOpen) ui.CloseWindow();
            isOpen = true; OpenedFrame = Time.frameCount;
            prevTimeScale = Time.timeScale > 0f ? Time.timeScale : 1f;
            if (GameOptions.On("ui_menu_pause")) Time.timeScale = 0f;
            SmileCharacter.ThirdPersonCamera.Frozen = true;
            SmileInput.Blocked = true;
            prevLock = Cursor.lockState; prevCursor = Cursor.visible;
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
            HideOtherCanvases(true);
            canvas.gameObject.SetActive(true);
            if (!root) BuildFrame();
            ShowPage(p);
            Play(UISkin.I.open, 0.5f);
            StartCoroutine(Intro());
        }

        void DoClose()
        {
            if (!isOpen) return;
            isOpen = false; ClosedFrame = Time.frameCount; listening = null;
            if (modalRoot) modalRoot.gameObject.SetActive(false);
            Time.timeScale = prevTimeScale;
            SmileCharacter.ThirdPersonCamera.Frozen = false;
            SmileInput.Blocked = false;
            Cursor.lockState = prevLock; Cursor.visible = prevCursor;
            foreach (var t in thumbs) if (t) Destroy(t);
            thumbs.Clear();
            GameOptions.SaveNow();
            Play(UISkin.I.click, 0.4f);
            canvas.gameObject.SetActive(false);
            HideOtherCanvases(false);
        }

        /// <summary>The HUD, loot buttons and key hints would show through the dimmed backdrop - hide them while the menu is up.</summary>
        void HideOtherCanvases(bool hide)
        {
            if (hide)
            {
                hiddenCanvases.Clear();
                foreach (var c in FindObjectsByType<Canvas>(FindObjectsInactive.Exclude))
                    if (c && c != canvas && c.isRootCanvas && c.enabled && c.renderMode == RenderMode.ScreenSpaceOverlay) { c.enabled = false; hiddenCanvases.Add(c); }
            }
            else { foreach (var c in hiddenCanvases) if (c) c.enabled = true; hiddenCanvases.Clear(); }
        }

        void Rebuild()
        {
            if (listScroll) keepScroll = listScroll.verticalNormalizedPosition;
            BuildFrame();
            if (isOpen) ShowPage(page, false);
        }

        // =================================================================== ui helpers
        static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform)); go.layer = 5;
            var rt = (RectTransform)go.transform; rt.SetParent(parent, false); return rt;
        }
        static RectTransform Stretch(RectTransform rt, float l = 0, float t = 0, float r = 0, float b = 0)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(l, b); rt.offsetMax = new Vector2(-r, -t); return rt;
        }
        static RectTransform Place(RectTransform rt, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = rt.anchorMax = anchor; rt.pivot = pivot; rt.anchoredPosition = pos; rt.sizeDelta = size; return rt;
        }
        static RectTransform HBand(RectTransform rt, float top, float height, float l = 0, float r = 0)
        {
            rt.anchorMin = new Vector2(0, 1); rt.anchorMax = new Vector2(1, 1); rt.pivot = new Vector2(0.5f, 1);
            rt.offsetMin = new Vector2(l, -top - height); rt.offsetMax = new Vector2(-r, -top); return rt;
        }
        static Image Img(Transform p, string name, Sprite s, Color c, float ppu = 1f, bool ray = false)
        {
            var img = NewRect(name, p).gameObject.AddComponent<Image>();
            img.sprite = s; img.color = c; img.raycastTarget = ray;
            if (s && s.border != Vector4.zero) { img.type = Image.Type.Sliced; img.pixelsPerUnitMultiplier = ppu; }
            return img;
        }
        static TextMeshProUGUI Txt(Transform p, string name, string text, float size, Color c, TextAlignmentOptions al = TextAlignmentOptions.MidlineLeft, bool head = false, bool wrap = false)
        {
            var t = NewRect(name, p).gameObject.AddComponent<TextMeshProUGUI>();
            t.font = head ? HeadFont : BodyFont; t.text = text; t.fontSize = size; t.color = c; t.alignment = al; t.raycastTarget = false;
            t.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            t.overflowMode = wrap ? TextOverflowModes.Overflow : TextOverflowModes.Ellipsis; t.richText = true;
            return t;
        }
        Button Btn(Transform p, string name, string label, System.Action click, float w, float h, float size = 20, bool accent = false)
        {
            var bg = Img(p, name, Skin.button ? Skin.button : Neon.PanelSym, accent ? Al(A, 0.2f) : new Color(1, 1, 1, 0.06f), 4f, true);
            bg.rectTransform.sizeDelta = new Vector2(w, h);
            var le = bg.gameObject.AddComponent<LayoutElement>(); le.preferredWidth = w; le.preferredHeight = h; le.minHeight = h;
            var edge = Img(bg.transform, "Edge", Neon.Outline, Al(A, accent ? 0.9f : 0.3f)); Stretch(edge.rectTransform);
            var t = Txt(bg.transform, "T", label, size, accent ? A : TextC, TextAlignmentOptions.Center, true); Stretch(t.rectTransform, 8, 0, 8, 0);
            t.characterSpacing = 2;
            var b = bg.gameObject.AddComponent<Button>(); b.transition = Selectable.Transition.None; b.targetGraphic = bg;
            b.navigation = new Navigation { mode = Navigation.Mode.None };
            b.onClick.AddListener(() => { Click(); click?.Invoke(); });
            var hv = bg.gameObject.AddComponent<OptionsHover>();
            hv.onEnter = () => { if (!bg) return; bg.color = Al(A, 0.3f); t.color = Color.white; edge.color = A; Play(UISkin.I.click, 0.08f); };
            hv.onExit = () => { if (!bg) return; bg.color = accent ? Al(A, 0.2f) : new Color(1, 1, 1, 0.06f); t.color = accent ? A : TextC; edge.color = Al(A, accent ? 0.9f : 0.3f); };
            return b;
        }
        void Play(AudioClip c, float v) { if (c && sfx) sfx.PlayOneShot(c, v); }
        void Click() => Play(UISkin.I.click, 0.45f);

        static Texture2D ScanTex()
        {
            if (scanTex) return scanTex;
            scanTex = new Texture2D(1, 4, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
            scanTex.SetPixels(new[] { new Color(0, 0, 0, 0.22f), new Color(0, 0, 0, 0.22f), new Color(0, 0, 0, 0), new Color(0, 0, 0, 0) }); scanTex.Apply();
            return scanTex;
        }
        static Sprite GradSprite()
        {
            if (gradSprite) return gradSprite;
            gradTex = new Texture2D(256, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int x = 0; x < 256; x++) gradTex.SetPixel(x, 0, new Color(1, 1, 1, Mathf.Pow(1f - x / 255f, 1.6f)));
            gradTex.Apply();
            gradSprite = Sprite.Create(gradTex, new Rect(0, 0, 256, 1), new Vector2(0.5f, 0.5f));
            return gradSprite;
        }

        // =================================================================== frame (backdrop, header, sidebar, panel)
        void BuildFrame()
        {
            if (root) { root.gameObject.SetActive(false); Destroy(root.gameObject); }
            nav.Clear(); rows.Clear(); hovered = null;
            scaler.referenceResolution = new Vector2(1920, 1080) / Mathf.Max(0.5f, GameOptions.Get("ui_menu_scale"));
            root = Stretch(NewRect("Root", canvas.transform));
            rootCg = root.gameObject.AddComponent<CanvasGroup>();

            // ---- backdrop
            var dim = Img(root, "Dim", null, new Color(0f, 0.004f, 0.02f, GameOptions.On("ui_menu_blur") ? 0.8f : 0.35f), 1, true); Stretch(dim.rectTransform);
            var grad = Img(root, "Gradient", GradSprite(), new Color(0.01f, 0.02f, 0.07f, 0.95f));
            grad.rectTransform.anchorMin = Vector2.zero; grad.rectTransform.anchorMax = new Vector2(0, 1); grad.rectTransform.pivot = new Vector2(0, 0.5f); grad.rectTransform.sizeDelta = new Vector2(1100, 0);
            var glow = Img(root, "Glow", Neon.Glow, Al(A, 0.07f)); Place(glow.rectTransform, new Vector2(1, 0), new Vector2(0.5f, 0.5f), new Vector2(-200, 120), new Vector2(1400, 1000));
            if (GameOptions.On("ui_scanlines"))
            {
                var sc = NewRect("Scanlines", root).gameObject.AddComponent<RawImage>(); Stretch(sc.rectTransform);
                sc.texture = ScanTex(); sc.raycastTarget = false; sc.color = new Color(1, 1, 1, 0.6f); sc.uvRect = new Rect(0, 0, 1, 1080f / 3f);
                var bar = Img(root, "ScanBar", Neon.Glow, Al(A, 0.05f)); scanBar = bar.rectTransform;   // soft CRT sweep
                scanBar.anchorMin = new Vector2(0, 1); scanBar.anchorMax = new Vector2(1, 1); scanBar.pivot = new Vector2(0.5f, 1); scanBar.sizeDelta = new Vector2(0, 120);
            }
            else scanBar = null;
            // corner brackets
            foreach (var (an, rot) in new[] { (new Vector2(0, 1), 0f), (new Vector2(1, 1), -90f), (new Vector2(1, 0), 180f), (new Vector2(0, 0), 90f) })
            {
                var c = NewRect("Corner", root); Place(c, an, an, new Vector2(an.x == 0 ? 24 : -24, an.y == 0 ? 24 : -24), new Vector2(60, 60)); c.localEulerAngles = new Vector3(0, 0, rot);
                c.pivot = new Vector2(0, 1); c.anchoredPosition = new Vector2(an.x == 0 ? 24 : -24, an.y == 0 ? 24 : -24);
                var h = Img(c, "H", Neon.Rect, Al(A, 0.6f)); Place(h.rectTransform, new Vector2(0, 1), new Vector2(0, 1), Vector2.zero, new Vector2(60, 2));
                var v = Img(c, "V", Neon.Rect, Al(A, 0.6f)); Place(v.rectTransform, new Vector2(0, 1), new Vector2(0, 1), Vector2.zero, new Vector2(2, 60));
            }

            // ---- header (title with glitch ghosts)
            ghostA = Txt(root, "GhostA", "SMILE", 92, Al(A2, 0), TextAlignmentOptions.TopLeft, true);
            ghostB = Txt(root, "GhostB", "SMILE", 92, Al(A, 0), TextAlignmentOptions.TopLeft, true);
            title = Txt(root, "Title", "SMILE", 92, TextC, TextAlignmentOptions.TopLeft, true);
            foreach (var t in new[] { ghostA, ghostB, title }) { Place(t.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(60, -22), new Vector2(760, 140)); t.fontStyle = FontStyles.Bold; t.characterSpacing = 22; t.overflowMode = TextOverflowModes.Overflow; }
            var sub = Txt(root, "Sub", "SURVIVAL SYSTEMS  //  NEURAL LINK PAUSED", 17, A, TextAlignmentOptions.TopLeft, true);
            Place(sub.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(66, -134), new Vector2(800, 26)); sub.characterSpacing = 6;
            headerInfo = Txt(root, "Info", "", 19, MuteC, TextAlignmentOptions.TopRight, true);
            Place(headerInfo.rectTransform, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-64, -46), new Vector2(900, 70)); headerInfo.characterSpacing = 3;
            var line = Img(root, "HeaderLine", Skin.divider ? Skin.divider : Neon.Rect, Al(A, 0.55f));
            HBand(line.rectTransform, 172, 2, 60, 60);

            // ---- sidebar navigation
            var side = NewRect("Sidebar", root);
            side.anchorMin = new Vector2(0, 1); side.anchorMax = new Vector2(0, 1); side.pivot = new Vector2(0, 1);
            side.anchoredPosition = new Vector2(60, -206); side.sizeDelta = new Vector2(370, 720);
            var vl = side.gameObject.AddComponent<VerticalLayoutGroup>(); vl.spacing = 6; vl.childControlHeight = true; vl.childControlWidth = true; vl.childForceExpandHeight = false; vl.childForceExpandWidth = true;
            int n = 0;
            foreach (var (id, label) in new[] { ("resume", "RESUME"), ("home", "STATUS"), ("save", "SAVE GAME"), ("load", "LOAD GAME"), ("world", "WORLD SETTINGS"), ("settings", "SETTINGS"), ("", ""), ("newgame", "NEW GAME"), ("quit", "QUIT GAME") })
            {
                if (id == "") { var sp = NewRect("Gap", side); sp.gameObject.AddComponent<LayoutElement>().preferredHeight = 26; continue; }
                AddNav(side, id, label, ++n);
            }
            var foot = Txt(root, "Footer", "<color=#" + Hex(A) + ">ESC</color>  BACK      <color=#" + Hex(A) + ">Q / E</color>  SWITCH TAB      <color=#" + Hex(A) + ">RIGHT-CLICK</color>  RESET OPTION", 15, MuteC, TextAlignmentOptions.BottomLeft, true);
            Place(foot.rectTransform, new Vector2(0, 0), new Vector2(0, 0), new Vector2(64, 34), new Vector2(1200, 24)); foot.characterSpacing = 2;
            var ver = Txt(root, "Version", "SMILE // BUILD " + Application.version + "   ·   " + System.DateTime.Now.ToString("yyyy.MM.dd"), 14, Al(MuteC, 0.6f), TextAlignmentOptions.BottomRight, true);
            Place(ver.rectTransform, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-64, 34), new Vector2(700, 24));

            // ---- content panel
            content = Stretch(NewRect("Content", root), 470, 206, 60, 84);
            var bg = Img(content, "Panel", Neon.Panel, new Color(0.02f, 0.035f, 0.08f, 0.82f)); Stretch(bg.rectTransform);
            var edge = Img(content, "Edge", Neon.Outline, Al(A, 0.35f)); Stretch(edge.rectTransform);
            pageTag = Txt(content, "Tag", "", 15, A, TextAlignmentOptions.BottomLeft, true);
            Place(pageTag.rectTransform, new Vector2(0, 1), new Vector2(0, 0), new Vector2(6, 6), new Vector2(600, 22)); pageTag.characterSpacing = 5;

            // ---- toasts + modal
            toastRoot = NewRect("Toasts", root); Place(toastRoot, new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(120, 100), new Vector2(760, 230));
            var tl = toastRoot.gameObject.AddComponent<VerticalLayoutGroup>(); tl.childAlignment = TextAnchor.LowerCenter; tl.spacing = 6; tl.childControlHeight = true; tl.childControlWidth = true; tl.childForceExpandHeight = false; tl.childForceExpandWidth = false;
            BuildModal();
        }

        void AddNav(RectTransform side, string id, string label, int n)
        {
            var it = new NavItem();
            var r = NewRect(id, side);
            var le = r.gameObject.AddComponent<LayoutElement>(); le.preferredHeight = 60; le.minHeight = 60;
            it.bg = r.gameObject.AddComponent<Image>(); it.bg.sprite = Skin.row ? Skin.row : Neon.PanelSym; it.bg.color = new Color(1, 1, 1, 0f);
            it.bar = Img(r, "Bar", Neon.Rect, A); Place(it.bar.rectTransform, new Vector2(0, 0.5f), new Vector2(0, 0.5f), Vector2.zero, new Vector2(4, 44)); it.bar.enabled = false;
            it.num = Txt(r, "Num", n.ToString("00"), 15, Al(MuteC, 0.7f), TextAlignmentOptions.MidlineLeft, true); Place(it.num.rectTransform, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(18, 0), new Vector2(40, 40));
            it.txt = Txt(r, "T", label, 27, TextC, TextAlignmentOptions.MidlineLeft, true); Stretch(it.txt.rectTransform, 62, 0, 10, 0); it.txt.characterSpacing = 4;
            if (id == "quit") it.txt.color = Al(new Color(1f, 0.45f, 0.55f), 1f);
            var b = r.gameObject.AddComponent<Button>(); b.transition = Selectable.Transition.None; b.navigation = new Navigation { mode = Navigation.Mode.None };
            b.onClick.AddListener(() => { Click(); OnNav(id); });
            var hv = r.gameObject.AddComponent<OptionsHover>();
            hv.onEnter = () => { if (!it.txt) return; it.txt.rectTransform.offsetMin = new Vector2(72, 0); it.bg.color = Al(A, 0.1f); if (id != page) it.txt.color = A; Play(UISkin.I.click, 0.08f); };
            hv.onExit = () => { if (!it.txt) return; it.txt.rectTransform.offsetMin = new Vector2(62, 0); SetNavSelected(id, id == page); };
            nav[id] = it;
        }

        void SetNavSelected(string id, bool on)
        {
            if (!nav.TryGetValue(id, out var it) || !it.txt) return;
            it.bar.enabled = on; it.bar.color = A;
            it.bg.color = on ? Al(A, 0.16f) : new Color(1, 1, 1, 0f);
            it.txt.color = on ? Color.white : id == "quit" ? new Color(1f, 0.45f, 0.55f) : TextC;
            it.num.color = on ? A : Al(MuteC, 0.7f);
        }

        void OnNav(string id)
        {
            switch (id)
            {
                case "resume": DoClose(); break;
                case "newgame":
                    ShowModal("START A NEW GAME?", "Alex wakes up in a brand-new world.\nUnsaved progress in this world is lost.", "NEW GAME", "CANCEL", () =>
                    { var s = SaveSystem.Instance; DoClose(); if (s) s.NewGame(); });
                    break;
                case "quit":
                    ShowModal("QUIT TO DESKTOP?", GameOptions.On("save_onquit") ? "Your progress is written to the autosave slot first." : "Autosave on quit is OFF - unsaved progress is lost.", "QUIT", "CANCEL", QuitGame);
                    break;
                default: ShowPage(id); break;
            }
        }

        void QuitGame()
        {
            var s = SaveSystem.Instance; var st = SurvivalStats.Instance;
            if (s && s.persistenceEnabled && GameOptions.On("save_onquit") && !(st && st.dead)) s.Save(SaveSystem.AutoSlot, quiet: true, thumbnail: false);
            GameOptions.SaveNow();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        // =================================================================== pages
        void ShowPage(string p, bool fx = true)
        {
            page = p; listening = null; hovered = null;
            foreach (var t in thumbs) if (t) Destroy(t);
            thumbs.Clear(); rows.Clear(); live.Clear(); listScroll = null;
            var old = content.Find("Page"); if (old) { old.gameObject.SetActive(false); Destroy(old.gameObject); }
            var pr = Stretch(NewRect("Page", content), 26, 22, 26, 20);
            foreach (var k in nav.Keys.ToList()) SetNavSelected(k, k == p);
            switch (p)
            {
                case "save": pageTag.text = "// SAVE GAME"; BuildSlots(pr, true); break;
                case "load": pageTag.text = "// LOAD GAME"; BuildSlots(pr, false); break;
                case "world": pageTag.text = "// WORLD SETTINGS"; BuildTabbed(pr, GameOptions.WorldTabs, true); break;
                case "settings": pageTag.text = "// SETTINGS"; BuildTabbed(pr, GameOptions.SettingsTabs, false); break;
                default: page = "home"; pageTag.text = "// STATUS"; BuildHome(pr); SetNavSelected("home", true); break;
            }
            RefreshRows();
            UpdateHeader();
            if (fx && Fx) StartCoroutine(Glitch(pr));
        }

        // ------------------------------------------------------------------- STATUS
        void BuildHome(RectTransform pr)
        {
            var st = SurvivalStats.Instance; var clock = SurvivalClock.Instance; var save = SaveSystem.Instance;
            // left: survivor status
            var left = NewRect("Status", pr); left.anchorMin = new Vector2(0, 0); left.anchorMax = new Vector2(0.55f, 1); left.offsetMin = new Vector2(0, 70); left.offsetMax = new Vector2(-14, 0);
            CardHeader(left, "SURVIVOR STATUS");
            if (st)
            {
                float y = 64;
                void BarRow(string label, Color c, System.Func<float> frac, System.Func<string> val)
                {
                    var r = NewRect(label, left); HBand(r, y, 58, 4, 4); y += 66;
                    var l = Txt(r, "L", label, 18, MuteC, TextAlignmentOptions.TopLeft, true); HBand(l.rectTransform, 0, 24); l.characterSpacing = 3;
                    var v = Txt(r, "V", "", 19, TextC, TextAlignmentOptions.TopRight, true); HBand(v.rectTransform, 0, 24);
                    var frame = Img(r, "Frame", Skin.barFrame ? Skin.barFrame : Neon.Rect, new Color(1, 1, 1, Skin.barFrame ? 0.35f : 0.08f)); HBand(frame.rectTransform, 30, 18);
                    var fillBg = NewRect("FillArea", frame.transform); Stretch(fillBg, 4, 4, 4, 4);
                    var fill = Img(fillBg, "Fill", Skin.barFill ? Skin.barFill : Neon.Rect, c); fill.type = Image.Type.Filled; fill.fillMethod = Image.FillMethod.Horizontal; Stretch(fill.rectTransform);
                    System.Action upd = () => { if (!fill) return; fill.fillAmount = Mathf.Clamp01(frac()); v.text = val(); };
                    upd(); live.Add(upd);
                }
                BarRow("HEALTH", new Color(1f, 0.3f, 0.45f), () => st.health / st.MaxHealth, () => $"{st.health:0} / {st.MaxHealth:0}");
                BarRow("STAMINA", Neon.Yellow, () => st.stamina / st.MaxStamina, () => $"{st.stamina:0} / {st.MaxStamina:0}");
                BarRow("ENERGY", new Color(1f, 0.62f, 0.2f), () => st.calories / SurvivalStats.MaxCalories, () => $"{st.calories:0} kcal");
                BarRow("HYDRATION", new Color(0.3f, 0.75f, 1f), () => st.hydration / SurvivalStats.MaxHydration, () => $"{st.hydration / 1000f:0.0} L");
                BarRow("REST", Neon.Violet, () => 1f - st.fatigue / 100f, () => $"{100f - st.fatigue:0}%");
                BarRow("BODY TEMPERATURE", Neon.Cyan, () => Mathf.InverseLerp(32f, 41f, st.bodyTemperature), () => OptionsRuntime.Temp(st.bodyTemperature));
            }
            else { var t = Txt(left, "None", "No survivor in this scene.", 20, MuteC, TextAlignmentOptions.TopLeft); HBand(t.rectTransform, 70, 40); }

            // right: session
            var right = NewRect("Session", pr); right.anchorMin = new Vector2(0.55f, 0); right.anchorMax = new Vector2(1, 1); right.offsetMin = new Vector2(14, 70); right.offsetMax = Vector2.zero;
            CardHeader(right, "SESSION");
            string[] diffNames = GameOptions.Find("diff_preset").choices;
            var info = Txt(right, "Info", "", 20, TextC, TextAlignmentOptions.TopLeft, false, true); HBand(info.rectTransform, 64, 250, 4, 4);
            info.lineSpacing = 18;
            System.Action updInfo = () =>
            {
                if (!info) return;
                string K(string k) => $"<color=#{Hex(MuteC)}><size=16>{k}</size></color>\n";
                var latest = SaveSystem.Latest();
                string time = clock ? $"DAY {clock.day}  ·  {OptionsRuntime.Clock(clock.hour)}{(clock.IsNight ? "  ·  NIGHT" : "")}" : "—";
                string played = save ? FormatTime(save.PlaySeconds) : "—";
                info.text = K("DIFFICULTY") + $"<color=#{Hex(A)}>{diffNames[Mathf.Clamp(GameOptions.Idx("diff_preset"), 0, diffNames.Length - 1)]}</color>" + (GameOptions.On("world_permadeath") ? $"  <color=#{Hex(A2)}>· PERMADEATH</color>" : "") + "\n"
                          + K("WORLD TIME") + time + "\n"
                          + K("TIME PLAYED") + played + "\n"
                          + K("LAST SAVE") + (latest != null && latest.exists ? $"{SaveSystem.SlotTitle(latest.slot)}  ·  {latest.savedAt}" : "None yet");
            };
            updInfo(); live.Add(updInfo);
            var btns = NewRect("Quick", right); HBand(btns, 340, 120, 4, 4);
            var gl = btns.gameObject.AddComponent<GridLayoutGroup>(); gl.cellSize = new Vector2(250, 52); gl.spacing = new Vector2(12, 12); gl.constraint = GridLayoutGroup.Constraint.FixedColumnCount; gl.constraintCount = 2;
            if (save && save.persistenceEnabled && !(st && st.dead)) Btn(btns, "QS", "QUICKSAVE", () => StartCoroutine(SaveRoutine(SaveSystem.QuickSlot)), 250, 52, 19, true);
            if (save && save.persistenceEnabled) Btn(btns, "QL", "QUICKLOAD", () => ConfirmLoad(SaveSystem.QuickSlot), 250, 52, 19);
            Btn(btns, "WS", "WORLD SETTINGS", () => ShowPage("world"), 250, 52, 19);
            Btn(btns, "ST", "SETTINGS", () => ShowPage("settings"), 250, 52, 19);

            // tip line
            string[] tips =
            {
                "Right-click any setting to reset it to its default.",
                "Q and E switch tabs in the settings pages.",
                "Hardcore + Permadeath: one life, no excuses, no saves.",
                "DLSS and FSR 2 can nearly double your frame rate - try QUALITY mode first.",
                "Night speed ×2 makes the dark hours pass twice as fast.",
                "Wet clothes steal body heat. Stand by a fire to dry off.",
                "Any key can be rebound - even to a mouse button.",
            };
            var tip = Txt(pr, "Tip", $"<color=#{Hex(A)}>TIP</color>   {tips[Random.Range(0, tips.Length)]}", 18, MuteC, TextAlignmentOptions.MidlineLeft, true);
            tip.rectTransform.anchorMin = Vector2.zero; tip.rectTransform.anchorMax = new Vector2(1, 0); tip.rectTransform.pivot = new Vector2(0.5f, 0);
            tip.rectTransform.sizeDelta = new Vector2(0, 40); tip.rectTransform.anchoredPosition = new Vector2(0, 6); tip.characterSpacing = 1;
            var tl = Img(pr, "TipLine", Skin.divider ? Skin.divider : Neon.Rect, Al(A, 0.3f));
            tl.rectTransform.anchorMin = Vector2.zero; tl.rectTransform.anchorMax = new Vector2(1, 0); tl.rectTransform.pivot = new Vector2(0.5f, 0);
            tl.rectTransform.sizeDelta = new Vector2(0, 2); tl.rectTransform.anchoredPosition = new Vector2(0, 52);
        }

        void CardHeader(RectTransform card, string text)
        {
            var bg = Img(card, "Bg", Skin.infoBox ? Skin.infoBox : Neon.Panel, new Color(0.03f, 0.05f, 0.11f, 0.85f), 3f); Stretch(bg.rectTransform);
            var edge = Img(card, "Edge", Neon.Outline, Al(A, 0.25f)); Stretch(edge.rectTransform);
            var hb = Img(card, "HeaderBg", Skin.header ? Skin.header : Neon.Rect, Al(A, 0.14f)); HBand(hb.rectTransform, 0, 48);
            var sq = Img(card, "Sq", Neon.Rect, A); Place(sq.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(18, -20), new Vector2(8, 8));
            var t = Txt(card, "H", text, 20, A, TextAlignmentOptions.MidlineLeft, true); HBand(t.rectTransform, 0, 48, 36, 10); t.characterSpacing = 5;
        }

        // ------------------------------------------------------------------- SAVE / LOAD
        void BuildSlots(RectTransform pr, bool saving)
        {
            var save = SaveSystem.Instance;
            var head = Txt(pr, "Head", saving ? "CHOOSE A SLOT TO SAVE INTO" : "CHOOSE A SAVE TO LOAD", 20, A, TextAlignmentOptions.MidlineLeft, true); HBand(head.rectTransform, 0, 40); head.characterSpacing = 4;
            if (!save) { var t = Txt(pr, "None", "No SaveSystem in this scene (Tools > Smile Survival > Setup).", 20, MuteC); HBand(t.rectTransform, 60, 40); return; }
            float top = 50;
            if (!save.persistenceEnabled)
            {
                var w = Txt(pr, "Warn", $"<color=#FFB060>SAVING IS OFF</color> - development mode: every Play starts a fresh game.", 19, TextC); HBand(w.rectTransform, top, 34);
                var en = Btn(pr, "Enable", "ENABLE SAVING FOR THIS SESSION", () => { save.persistenceEnabled = true; ShowPage(page); }, 420, 44, 17, true);
                var ert = (RectTransform)en.transform; ert.anchorMin = ert.anchorMax = new Vector2(0, 1); ert.pivot = new Vector2(0, 1); ert.anchoredPosition = new Vector2(0, -top - 40);
                top += 100;
            }
            var area = Stretch(NewRect("List", pr), 0, top, 0, 0);
            var list = MakeScroll(area, out var sc);
            var st = SurvivalStats.Instance; bool dead = st && st.dead;
            var slots = new List<string>();
            if (!saving) slots.Add(SaveSystem.AutoSlot);
            slots.Add(SaveSystem.QuickSlot); slots.AddRange(SaveSystem.ManualSlots);
            int i = 0;
            foreach (var slot in slots)
            {
                var info = SaveSystem.Info(slot);
                if (info.thumbnail) thumbs.Add(info.thumbnail);
                var row = NewRect(slot, list); var le = row.gameObject.AddComponent<LayoutElement>(); le.preferredHeight = 136; le.minHeight = 136;
                var bg = row.gameObject.AddComponent<Image>(); bg.sprite = Skin.row ? Skin.row : Neon.Panel; bg.color = new Color(1, 1, 1, i++ % 2 == 0 ? 0.07f : 0.04f);
                var edge = Img(row, "Edge", Neon.Outline, Al(A, 0.15f)); Stretch(edge.rectTransform);
                var th = Img(row, "ThumbBg", Neon.PanelSym, new Color(0, 0, 0, 0.6f)); Place(th.rectTransform, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(12, 0), new Vector2(208, 117));
                var raw = Stretch(NewRect("Thumb", th.transform), 3, 3, 3, 3).gameObject.AddComponent<RawImage>(); raw.raycastTarget = false;
                raw.texture = info.thumbnail; raw.color = info.thumbnail ? Color.white : new Color(0, 0, 0, 0);
                if (!info.thumbnail) { var e = Txt(th.transform, "E", info.exists ? "NO PICTURE" : "EMPTY", 17, MuteC, TextAlignmentOptions.Center, true); Stretch(e.rectTransform); }
                var tt = Txt(row, "Title", SaveSystem.SlotTitle(slot).ToUpperInvariant(), 26, slot == SaveSystem.AutoSlot ? Neon.Yellow : A, TextAlignmentOptions.TopLeft, true);
                Place(tt.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(240, -14), new Vector2(520, 34)); tt.characterSpacing = 3;
                string d = info.exists ? $"{info.label}\n<color=#{Hex(MuteC)}>SAVED {info.savedAt}   ·   PLAYED {FormatTime(info.playSeconds)}</color>"
                                       : $"<color=#{Hex(MuteC)}>{(slot == SaveSystem.QuickSlot ? "Quicksave slot (" + SmileInput.Display("quicksave") + " / " + SmileInput.Display("quickload") + ")" : "Empty slot")}</color>";
                var dt = Txt(row, "Desc", d, 18, TextC, TextAlignmentOptions.TopLeft, false, true); Place(dt.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(240, -52), new Vector2(560, 70));
                var btns = NewRect("Btns", row); Place(btns, new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-16, 0), new Vector2(360, 50));
                var hl = btns.gameObject.AddComponent<HorizontalLayoutGroup>(); hl.spacing = 10; hl.childAlignment = TextAnchor.MiddleRight; hl.childControlWidth = false; hl.childControlHeight = false; hl.childForceExpandWidth = false;
                var s = slot;
                if (saving)
                {
                    if (save.persistenceEnabled && !dead)
                        Btn(btns, "Save", info.exists ? "OVERWRITE" : "SAVE", () =>
                        {
                            if (info.exists) ShowModal("OVERWRITE " + SaveSystem.SlotTitle(s).ToUpperInvariant() + "?", $"Replaces: {info.label}\n<color=#{Hex(MuteC)}>saved {info.savedAt}</color>", "OVERWRITE", "CANCEL", () => StartCoroutine(SaveRoutine(s)));
                            else StartCoroutine(SaveRoutine(s));
                        }, 170, 48, 19, true);
                }
                else if (info.exists && save.persistenceEnabled)
                {
                    Btn(btns, "Load", "LOAD", () => ConfirmLoad(s), 150, 48, 19, true);
                    Btn(btns, "Del", "DELETE", () => ShowModal("DELETE " + SaveSystem.SlotTitle(s).ToUpperInvariant() + "?", "This cannot be undone.", "DELETE", "CANCEL", () => { SaveSystem.Delete(s); ShowPage(page, false); Toast(SaveSystem.SlotTitle(s) + " deleted"); }), 150, 48, 17);
                }
            }
        }

        void ConfirmLoad(string slot)
        {
            ShowModal("LOAD " + SaveSystem.SlotTitle(slot).ToUpperInvariant() + "?", "Unsaved progress in this world is lost.", "LOAD", "CANCEL", () =>
            {
                var s = SaveSystem.Instance; DoClose(); if (s) s.Load(slot);
            });
        }

        IEnumerator SaveRoutine(string slot)
        {
            var save = SaveSystem.Instance; if (!save) yield break;
            canvas.enabled = false;                       // keep the menu out of the save thumbnail
            float ts = Time.timeScale; Time.timeScale = 1f;
            yield return null;
            save.Save(slot);
            yield return null; yield return null;
            Time.timeScale = isOpen && GameOptions.On("ui_menu_pause") ? 0f : ts;
            canvas.enabled = true;
            if (isOpen) { ShowPage(page, false); Toast("Saved to " + SaveSystem.SlotTitle(slot)); }
        }

        // ------------------------------------------------------------------- WORLD SETTINGS / SETTINGS
        void BuildTabbed(RectTransform pr, string[] tabs, bool world)
        {
            string tab = world ? worldTab : settingsTab;
            if (System.Array.IndexOf(tabs, tab) < 0) tab = tabs[0];

            // tab bar
            var bar = NewRect("Tabs", pr); HBand(bar, 0, 54);
            var q = Txt(bar, "Q", "Q", 17, A, TextAlignmentOptions.Center, true); Place(q.rectTransform, new Vector2(0, 0.5f), new Vector2(0, 0.5f), Vector2.zero, new Vector2(34, 34));
            var qb = Img(q.transform, "B", Neon.Outline, Al(A, 0.6f)); Stretch(qb.rectTransform);
            var e = Txt(bar, "E", "E", 17, A, TextAlignmentOptions.Center, true); Place(e.rectTransform, new Vector2(1, 0.5f), new Vector2(1, 0.5f), Vector2.zero, new Vector2(34, 34));
            var eb = Img(e.transform, "B", Neon.Outline, Al(A, 0.6f)); Stretch(eb.rectTransform);
            var strip = Stretch(NewRect("Strip", bar), 46, 0, 46, 0);
            var hl = strip.gameObject.AddComponent<HorizontalLayoutGroup>(); hl.spacing = 4; hl.childControlWidth = true; hl.childControlHeight = true; hl.childForceExpandWidth = true; hl.childForceExpandHeight = true;
            foreach (var t in tabs)
            {
                var tb = NewRect(t, strip);
                var tbg = tb.gameObject.AddComponent<Image>(); bool sel = t == tab;
                tbg.sprite = sel ? (Skin.tabSelected ? Skin.tabSelected : Neon.PanelSym) : (Skin.tab ? Skin.tab : Neon.PanelSym);
                tbg.type = tbg.sprite && tbg.sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple; tbg.pixelsPerUnitMultiplier = 6f;
                tbg.color = sel ? Al(A, 0.25f) : new Color(1, 1, 1, 0.05f);
                var tt = Txt(tb, "T", t, 19, sel ? Color.white : MuteC, TextAlignmentOptions.Center, true); Stretch(tt.rectTransform); tt.characterSpacing = 3;
                if (sel) { var ul = Img(tb, "Under", Neon.Rect, A); ul.rectTransform.anchorMin = Vector2.zero; ul.rectTransform.anchorMax = new Vector2(1, 0); ul.rectTransform.pivot = new Vector2(0.5f, 0); ul.rectTransform.sizeDelta = new Vector2(0, 3); }
                var b = tb.gameObject.AddComponent<Button>(); b.transition = Selectable.Transition.None; b.navigation = new Navigation { mode = Navigation.Mode.None };
                var tname = t; b.onClick.AddListener(() => { Click(); SelectTab(world, tname); });
                var hv = tb.gameObject.AddComponent<OptionsHover>();
                hv.onEnter = () => { if (tt && tname != CurrentTab()) tt.color = A; };
                hv.onExit = () => { if (tt && tname != CurrentTab()) tt.color = MuteC; };
            }

            // list + info panel
            var listArea = Stretch(NewRect("ListArea", pr), 0, 66, 452, 62);
            var list = MakeScroll(listArea, out listScroll);
            var infoArea = NewRect("InfoArea", pr); infoArea.anchorMin = new Vector2(1, 0); infoArea.anchorMax = new Vector2(1, 1); infoArea.pivot = new Vector2(1, 0.5f);
            infoArea.offsetMin = new Vector2(-430, 62); infoArea.offsetMax = new Vector2(0, -66);
            BuildInfo(infoArea);

            string section = null; int idx = 0; Row first = null;
            foreach (var o in GameOptions.All)
            {
                if (o.tab != tab) continue;
                if (o.section != section) { section = o.section; AddHeader(list, section); idx = 0; }
                var r = AddRow(list, o, idx++);
                if (first == null) first = r;
            }
            if (first != null) SetInfo(first);
            if (keepScroll >= 0f) { var ks = keepScroll; keepScroll = -1f; StartCoroutine(RestoreScroll(ks)); }

            // bottom bar
            var bottom = NewRect("Bottom", pr); bottom.anchorMin = Vector2.zero; bottom.anchorMax = new Vector2(1, 0); bottom.pivot = new Vector2(0.5f, 0); bottom.sizeDelta = new Vector2(0, 50);
            var hint = Txt(bottom, "Hint", world ? "World rules apply to the running game immediately and are kept with your settings." : "Changes apply instantly.", 16, MuteC, TextAlignmentOptions.MidlineLeft, true);
            hint.rectTransform.anchorMin = Vector2.zero; hint.rectTransform.anchorMax = new Vector2(0.55f, 1); hint.rectTransform.offsetMin = hint.rectTransform.offsetMax = Vector2.zero;
            var bb = NewRect("Buttons", bottom); bb.anchorMin = new Vector2(0.45f, 0); bb.anchorMax = Vector2.one; bb.offsetMin = bb.offsetMax = Vector2.zero;
            var bl = bb.gameObject.AddComponent<HorizontalLayoutGroup>(); bl.spacing = 12; bl.childAlignment = TextAnchor.MiddleRight; bl.childControlWidth = false; bl.childControlHeight = false; bl.childForceExpandWidth = false;
            Btn(bb, "Reset", "RESET " + tab, () => ShowModal("RESET " + tab + "?", "Every option on this tab goes back to its default.", "RESET", "CANCEL", () => { GameOptions.ResetTab(tab); if (tab == GameOptions.TabDifficulty) OptionsRuntime.ApplyGroup("preset"); ShowPage(page, false); Toast(tab + " reset to defaults"); }), 280, 46, 17);
            Btn(bb, "Back", "BACK", () => ShowPage("home"), 160, 46, 18, true);
        }

        string CurrentTab() => page == "world" ? worldTab : settingsTab;

        void SelectTab(bool world, string t)
        {
            if (world) worldTab = t; else settingsTab = t;
            ShowPage(world ? "world" : "settings");
        }

        void SwitchTab(int d)
        {
            bool world = page == "world";
            var tabs = world ? GameOptions.WorldTabs : GameOptions.SettingsTabs;
            int i = System.Array.IndexOf(tabs, CurrentTab()); if (i < 0) i = 0;
            Click();
            SelectTab(world, tabs[(i + d + tabs.Length) % tabs.Length]);
        }

        IEnumerator RestoreScroll(float v) { yield return null; if (listScroll) listScroll.verticalNormalizedPosition = v; }

        RectTransform MakeScroll(RectTransform area, out ScrollRect sr)
        {
            sr = area.gameObject.AddComponent<ScrollRect>(); sr.horizontal = false; sr.movementType = ScrollRect.MovementType.Clamped; sr.scrollSensitivity = 45f; sr.inertia = true;
            var vp = Stretch(NewRect("Viewport", area), 0, 0, 14, 0); vp.gameObject.AddComponent<RectMask2D>();
            var vpi = vp.gameObject.AddComponent<Image>(); vpi.color = new Color(0, 0, 0, 0.001f);
            var c = NewRect("Content", vp); c.anchorMin = new Vector2(0, 1); c.anchorMax = new Vector2(1, 1); c.pivot = new Vector2(0.5f, 1); c.anchoredPosition = Vector2.zero; c.sizeDelta = Vector2.zero;
            var vl = c.gameObject.AddComponent<VerticalLayoutGroup>(); vl.spacing = 3; vl.padding = new RectOffset(0, 0, 0, 20); vl.childControlHeight = true; vl.childControlWidth = true; vl.childForceExpandHeight = false; vl.childForceExpandWidth = true;
            c.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            sr.viewport = vp; sr.content = c;
            var sbr = NewRect("Scrollbar", area); sbr.anchorMin = new Vector2(1, 0); sbr.anchorMax = Vector2.one; sbr.pivot = new Vector2(1, 0.5f); sbr.sizeDelta = new Vector2(5, 0); sbr.anchoredPosition = Vector2.zero;
            var sbg = sbr.gameObject.AddComponent<Image>(); sbg.sprite = Neon.Rect; sbg.color = new Color(1, 1, 1, 0.06f);
            var ha = Stretch(NewRect("Sliding", sbr));
            var h = Img(ha, "Handle", Neon.Rect, Al(A, 0.75f), 1, true); Stretch(h.rectTransform);
            var sb = sbr.gameObject.AddComponent<Scrollbar>(); sb.direction = Scrollbar.Direction.BottomToTop; sb.handleRect = h.rectTransform; sb.targetGraphic = h; sb.transition = Selectable.Transition.None;
            sr.verticalScrollbar = sb; sr.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            return c;
        }

        void AddHeader(RectTransform list, string text)
        {
            var h = NewRect("H " + text, list); var le = h.gameObject.AddComponent<LayoutElement>(); le.preferredHeight = 50; le.minHeight = 50;
            var sq = Img(h, "Sq", Neon.Rect, A); Place(sq.rectTransform, new Vector2(0, 0), new Vector2(0, 0), new Vector2(6, 13), new Vector2(8, 8));
            var t = Txt(h, "T", text, 18, A, TextAlignmentOptions.BottomLeft, true); t.rectTransform.anchorMin = Vector2.zero; t.rectTransform.anchorMax = Vector2.one; t.rectTransform.offsetMin = new Vector2(24, 6); t.rectTransform.offsetMax = new Vector2(0, 0); t.characterSpacing = 5;
            var ln = Img(h, "Line", Skin.divider ? Skin.divider : Neon.Rect, Al(A, 0.3f)); ln.rectTransform.anchorMin = Vector2.zero; ln.rectTransform.anchorMax = new Vector2(1, 0); ln.rectTransform.pivot = new Vector2(0.5f, 0); ln.rectTransform.sizeDelta = new Vector2(0, 2); ln.rectTransform.anchoredPosition = new Vector2(0, 1);
        }

        Row AddRow(RectTransform list, Opt o, int index)
        {
            var r = new Row { o = o };
            r.rt = NewRect(o.id, list); var le = r.rt.gameObject.AddComponent<LayoutElement>(); le.preferredHeight = 52; le.minHeight = 52;
            r.baseAlpha = index % 2 == 0 ? 0.035f : 0.012f;
            r.bg = r.rt.gameObject.AddComponent<Image>(); r.bg.sprite = Neon.Rect; r.bg.color = new Color(1, 1, 1, r.baseAlpha); r.bg.raycastTarget = true;
            r.bar = Img(r.rt, "Bar", Neon.Rect, A); Place(r.bar.rectTransform, new Vector2(0, 0.5f), new Vector2(0, 0.5f), Vector2.zero, new Vector2(3, 40)); r.bar.enabled = false;
            r.changed = Img(r.rt, "Changed", Neon.Rect, A2); Place(r.changed.rectTransform, new Vector2(0, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(13, 0), new Vector2(5, 5));
            r.label = Txt(r.rt, "Label", o.label, 21, TextC); r.label.rectTransform.anchorMin = Vector2.zero; r.label.rectTransform.anchorMax = new Vector2(1, 1); r.label.rectTransform.offsetMin = new Vector2(26, 0); r.label.rectTransform.offsetMax = new Vector2(-470, 0);
            var hv = r.rt.gameObject.AddComponent<OptionsHover>();
            hv.onEnter = () => Hover(r); hv.onExit = () => Unhover(r); hv.onRight = () => ResetOption(r);
            switch (o.kind)
            {
                case OptKind.Toggle: case OptKind.Choice: BuildChoice(r); break;
                case OptKind.Slider: BuildSlider(r); break;
                case OptKind.Key: BuildKeys(r); break;
                case OptKind.Button: BuildAction(r); break;
            }
            rows.Add(r);
            return r;
        }

        RectTransform Control(Row r, float h = 44) { var c = NewRect("Control", r.rt); Place(c, new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-16, 0), new Vector2(440, h)); return c; }

        void BuildChoice(Row r)
        {
            var c = Control(r);
            var hit = Img(c, "Hit", Neon.Rect, new Color(0, 0, 0, 0), 1, true); Stretch(hit.rectTransform, 40, 0, 40, 0);
            var hb = hit.gameObject.AddComponent<Button>(); hb.transition = Selectable.Transition.None; hb.navigation = new Navigation { mode = Navigation.Mode.None };
            hb.onClick.AddListener(() => Step(r, 1));
            Arrow(c, false, () => Step(r, -1)); Arrow(c, true, () => Step(r, 1));
            r.value = Txt(c, "Value", "", 21, TextC, TextAlignmentOptions.Center, true); Stretch(r.value.rectTransform, 44, 0, 44, 8); r.value.characterSpacing = 2;
            int n = r.o.kind == OptKind.Toggle ? 2 : r.o.Choices?.Length ?? 0;
            if (n >= 2 && n <= 12)
            {
                var pr = NewRect("Pips", c); Place(pr, new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 2), new Vector2(330, 4));
                var hl = pr.gameObject.AddComponent<HorizontalLayoutGroup>(); hl.spacing = 4; hl.childAlignment = TextAnchor.MiddleCenter; hl.childControlWidth = true; hl.childControlHeight = true; hl.childForceExpandWidth = false; hl.childForceExpandHeight = false;
                float w = Mathf.Clamp(300f / n - 4f, 8f, 44f);
                for (int i = 0; i < n; i++) { var p = Img(pr, "P" + i, Neon.Rect, Color.white); var ple = p.gameObject.AddComponent<LayoutElement>(); ple.preferredWidth = w; ple.preferredHeight = 3; r.pips.Add(p); }
            }
        }

        void Arrow(RectTransform c, bool right, System.Action click)
        {
            var a = NewRect(right ? "Next" : "Prev", c); Place(a, new Vector2(right ? 1 : 0, 0.5f), new Vector2(right ? 1 : 0, 0.5f), Vector2.zero, new Vector2(38, 40));
            var hitImg = a.gameObject.AddComponent<Image>(); hitImg.color = new Color(0, 0, 0, 0);
            Graphic g;
            if (Skin.arrow)
            {
                var img = Img(a, "Icon", Skin.arrow, A); Place(img.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(13, 24));
                img.preserveAspect = true;
                bool flip = right != Skin.arrowPointsRight; if (flip) img.rectTransform.localEulerAngles = new Vector3(0, 0, 180);
                g = img;
            }
            else { var t = Txt(a, "Icon", right ? ">" : "<", 26, A, TextAlignmentOptions.Center, true); Stretch(t.rectTransform); g = t; }
            var b = a.gameObject.AddComponent<Button>(); b.transition = Selectable.Transition.None; b.navigation = new Navigation { mode = Navigation.Mode.None };
            b.onClick.AddListener(() => click());
            var hv = a.gameObject.AddComponent<OptionsHover>();
            hv.onEnter = () => { if (g) g.color = Color.white; };
            hv.onExit = () => { if (g) g.color = A; };
        }

        void BuildSlider(Row r)
        {
            var c = Control(r);
            r.value = Txt(c, "Value", "", 20, TextC, TextAlignmentOptions.MidlineRight, true); Place(r.value.rectTransform, new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-4, 0), new Vector2(104, 40));
            var sr = NewRect("Slider", c); Place(sr, new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(10, 0), new Vector2(312, 30));
            var track = Img(sr, "Track", Skin.track ? Skin.track : Neon.Rect, new Color(1, 1, 1, 0.22f), 1, true);
            track.rectTransform.anchorMin = new Vector2(0, 0.5f); track.rectTransform.anchorMax = new Vector2(1, 0.5f); track.rectTransform.sizeDelta = new Vector2(0, 8); track.rectTransform.anchoredPosition = Vector2.zero;
            var fa = NewRect("FillArea", sr); fa.anchorMin = new Vector2(0, 0.5f); fa.anchorMax = new Vector2(1, 0.5f); fa.sizeDelta = new Vector2(-4, 6); fa.anchoredPosition = Vector2.zero;
            var fill = Img(fa, "Fill", Skin.fill ? Skin.fill : Neon.Rect, A); fill.rectTransform.anchorMin = Vector2.zero; fill.rectTransform.anchorMax = new Vector2(0, 1); fill.rectTransform.sizeDelta = Vector2.zero;
            var ha = Stretch(NewRect("HandleArea", sr), 8, 0, 8, 0);
            var glow = Img(ha, "Glow", Skin.handleGlow ? Skin.handleGlow : Neon.Glow, Al(A, 0.55f));
            var handle = Img(ha, "Handle", Skin.handle ? Skin.handle : Neon.PanelSym, Color.white, 1f, true); handle.rectTransform.sizeDelta = new Vector2(14, 26);
            glow.rectTransform.SetParent(handle.rectTransform, false); Place(glow.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(38, 46)); glow.transform.SetAsFirstSibling();
            var s = sr.gameObject.AddComponent<Slider>();
            s.transition = Selectable.Transition.None; s.navigation = new Navigation { mode = Navigation.Mode.None };
            s.targetGraphic = handle; s.fillRect = fill.rectTransform; s.handleRect = handle.rectTransform;
            s.direction = Slider.Direction.LeftToRight; s.minValue = r.o.min; s.maxValue = r.o.max; s.wholeNumbers = false;
            s.SetValueWithoutNotify(GameOptions.Get(r.o.id));
            s.onValueChanged.AddListener(v => { if (!refreshing) SetOpt(r.o, v); });
            r.slider = s;
        }

        void BuildKeys(Row r)
        {
            var c = Control(r, 40);
            string aid = r.o.id.Substring(4);
            r.keyTxt = new TextMeshProUGUI[2]; r.keyEdge = new Image[2];
            for (int i = 0; i < 2; i++)
            {
                int slot = i;
                var bg = Img(c, "K" + i, Neon.PanelSym, new Color(1, 1, 1, 0.07f), 1, true);
                Place(bg.rectTransform, new Vector2(i == 0 ? 0 : 1, 0.5f), new Vector2(i == 0 ? 0 : 1, 0.5f), Vector2.zero, new Vector2(212, 38));
                var edge = Img(bg.transform, "Edge", Neon.Outline, Al(A, 0.3f)); Stretch(edge.rectTransform);
                var t = Txt(bg.transform, "T", "", 19, TextC, TextAlignmentOptions.Center, true); Stretch(t.rectTransform, 6, 0, 6, 0); t.characterSpacing = 2;
                var b = bg.gameObject.AddComponent<Button>(); b.transition = Selectable.Transition.None; b.navigation = new Navigation { mode = Navigation.Mode.None };
                b.onClick.AddListener(() => BeginListen(r, slot));
                var hv = bg.gameObject.AddComponent<OptionsHover>();
                hv.onEnter = () => { if (edge) edge.color = A; Hover(r); };
                hv.onExit = () => { if (edge) edge.color = Al(A, 0.3f); };
                hv.onRight = () => { SmileInput.SetCode(aid, slot, SmileInput.None); RefreshRows(); SetInfo(r); };
                r.keyTxt[i] = t; r.keyEdge[i] = edge;
            }
        }

        void BuildAction(Row r)
        {
            var c = Control(r, 42);
            var b = Btn(c, "B", r.o.label.ToUpperInvariant(), () => { r.o.onClick?.Invoke(); RefreshRows(); }, 440, 42, 17);
            Stretch((RectTransform)b.transform);
        }

        // ------------------------------------------------------------------- info panel
        void BuildInfo(RectTransform area)
        {
            var bg = Img(area, "Bg", Skin.infoBox ? Skin.infoBox : Neon.Panel, new Color(0.02f, 0.035f, 0.08f, 0.95f), 3f); Stretch(bg.rectTransform);
            var edge = Img(area, "Edge", Neon.Outline, Al(A, 0.4f)); Stretch(edge.rectTransform);
            var hb = Img(area, "Hdr", Skin.header ? Skin.header : Neon.Rect, Al(A, 0.16f)); HBand(hb.rectTransform, 0, 6);
            var ic = Img(area, "Icon", Skin.iconSettings ? Skin.iconSettings : Neon.Hex, Al(A, 0.18f)); Place(ic.rectTransform, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-18, -20), new Vector2(64, 64)); ic.preserveAspect = true;
            infoTitle = Txt(area, "Title", "", 26, A, TextAlignmentOptions.TopLeft, true, true); HBand(infoTitle.rectTransform, 24, 70, 24, 96); infoTitle.characterSpacing = 2;
            infoValue = Txt(area, "Value", "", 18, TextC, TextAlignmentOptions.TopLeft, true, true); HBand(infoValue.rectTransform, 100, 56, 24, 24);
            var ln = Img(area, "Line", Skin.divider ? Skin.divider : Neon.Rect, Al(A, 0.3f)); HBand(ln.rectTransform, 164, 2, 24, 24);
            infoDesc = Txt(area, "Desc", "", 20, Al(TextC, 0.85f), TextAlignmentOptions.TopLeft, false, true); HBand(infoDesc.rectTransform, 182, 250, 24, 24); infoDesc.lineSpacing = 8;
            infoNote = Txt(area, "Note", "", 17, A2, TextAlignmentOptions.BottomLeft, false, true);
            infoNote.rectTransform.anchorMin = new Vector2(0, 0); infoNote.rectTransform.anchorMax = new Vector2(1, 0); infoNote.rectTransform.pivot = new Vector2(0.5f, 0);
            infoNote.rectTransform.offsetMin = new Vector2(24, 82); infoNote.rectTransform.offsetMax = new Vector2(-24, 190);
            var rb = Btn(area, "Reset", "RESET TO DEFAULT", () => { if (hovered != null) ResetOption(hovered); }, 260, 44, 16);
            var rrt = (RectTransform)rb.transform; rrt.anchorMin = rrt.anchorMax = new Vector2(0, 0); rrt.pivot = new Vector2(0, 0); rrt.anchoredPosition = new Vector2(24, 22);
            infoReset = rb.gameObject;
        }

        void SetInfo(Row r)
        {
            if (r == null || !infoTitle) return;
            hovered = r;
            var o = r.o;
            infoTitle.text = o.label.ToUpperInvariant();
            string mute = Hex(MuteC);
            if (o.kind == OptKind.Button) infoValue.text = $"<color=#{mute}>ACTION</color>";
            else
            {
                string cur = GameOptions.Format(o, GameOptions.Get(o.id)), def;
                if (o.kind == OptKind.Key) { var a = KeyAction(o); def = a == null ? "—" : SmileInput.Name(a.def0) + (a.def1 != SmileInput.None ? " / " + SmileInput.Name(a.def1) : ""); }
                else def = GameOptions.Format(o, o.def);
                infoValue.text = $"<color=#{mute}>CURRENT</color>   <color=#{Hex(A)}>{cur}</color>\n<color=#{mute}>DEFAULT</color>   {def}";
            }
            infoDesc.text = o.desc ?? "";
            infoNote.text = Note(o);
            if (infoReset) infoReset.SetActive(IsChanged(o));
        }

        string Note(Opt o)
        {
            if (o.id == "gfx_upscaler" || o.id == "gfx_dlss")
                return OptionsRuntime.DlssSupported ? "NVIDIA GPU detected - DLSS available." : "No DLSS-capable GPU detected: picking DLSS uses FSR 2 instead.";
            if (o.needsConfirm && Application.isEditor) return "Display mode and resolution only change in the built game - the editor's Game view ignores them.";
            if (o.needsConfirm) return "You get 12 seconds to keep or revert the new display mode.";
            if (o.kind == OptKind.Key)
            {
                var a = KeyAction(o); if (a == null) return "";
                var others = new HashSet<string>();
                foreach (var code in a.codes) foreach (var c in SmileInput.Conflicts(a.id, code)) others.Add(c.label);
                return others.Count > 0 ? "Shares a key with: " + string.Join(", ", others) : "";
            }
            if (o.id == "diff_preset") return "Tip: pick a preset, then fine-tune Metabolism, Damage and Wildlife.";
            if (o.id == "world_permadeath" && GameOptions.On(o.id)) return "Permadeath is ON - dying deletes every save file.";
            if (GameOptions.IsGraphicsPresetMember(o.id)) return "Part of the graphics preset - changing it switches the preset to CUSTOM.";
            if (o.group == "difficulty") return "Part of the difficulty preset - changing it switches the difficulty to CUSTOM.";
            return "";
        }

        static SmileInput.Action KeyAction(Opt o) => o.kind == OptKind.Key ? SmileInput.Actions.FirstOrDefault(x => "key." + x.id == o.id) : null;

        static bool IsChanged(Opt o)
        {
            if (o.kind == OptKind.Button) return false;
            if (o.kind == OptKind.Key) { var a = KeyAction(o); return a != null && (a.codes[0] != a.def0 || a.codes[1] != a.def1); }
            return Mathf.Abs(GameOptions.Get(o.id) - o.def) > 0.0001f;
        }

        void Hover(Row r)
        {
            if (r.bg) { r.bg.color = Al(A, 0.09f); r.bar.enabled = true; r.bar.color = A; }
            SetInfo(r);
        }
        void Unhover(Row r) { if (r.bg) { r.bg.color = new Color(1, 1, 1, r.baseAlpha); r.bar.enabled = false; } }

        // ------------------------------------------------------------------- changing values
        void Step(Row r, int d)
        {
            float v = GameOptions.Get(r.o.id);
            if (r.o.kind == OptKind.Toggle) { SetOpt(r.o, v > 0.5f ? 0 : 1); return; }
            int n = r.o.Choices?.Length ?? 0; if (n <= 0) return;
            SetOpt(r.o, (Mathf.RoundToInt(v) + d + n) % n);
        }

        void SetOpt(Opt o, float v)
        {
            float old = GameOptions.Get(o.id);
            if (Mathf.Abs(old - v) < 0.00001f) return;
            if (GameOptions.IsGraphicsPresetMember(o.id) && GameOptions.Idx("gfx_preset") != 4) GameOptions.MarkGraphicsCustom();
            refreshing = true;
            try { GameOptions.Set(o.id, v); }
            finally { refreshing = false; }
            if (o.kind != OptKind.Slider) Click();
            if (o.needsConfirm && !Application.isEditor)
                ShowModal("KEEP THESE DISPLAY SETTINGS?", "Reverting to the previous setting in {0} s...", "KEEP", "REVERT", null, () => { GameOptions.Set(o.id, old); RefreshRows(); }, 12f);
            if (!isOpen || !root) return;
            RefreshRows();
            var hr = rows.FirstOrDefault(x => x.o == o);
            if (hr != null) SetInfo(hr);
        }

        void ResetOption(Row r)
        {
            if (r.o.kind == OptKind.Button) return;
            if (r.o.kind == OptKind.Key) { var a = KeyAction(r.o); if (a == null) return; SmileInput.SetCode(a.id, 0, a.def0); SmileInput.SetCode(a.id, 1, a.def1); }
            else SetOpt(r.o, r.o.def);
            RefreshRows(); SetInfo(r);
            Toast(r.o.label + " reset to default");
        }

        void RefreshRows()
        {
            refreshing = true;
            try
            {
                foreach (var r in rows)
                {
                    if (r.rt == null) continue;
                    bool vis = r.o.visible == null || r.o.visible();
                    if (r.rt.gameObject.activeSelf != vis) r.rt.gameObject.SetActive(vis);
                    float v = GameOptions.Get(r.o.id);
                    switch (r.o.kind)
                    {
                        case OptKind.Slider:
                            r.slider.SetValueWithoutNotify(v); r.value.text = GameOptions.Format(r.o, v); break;
                        case OptKind.Toggle:
                        case OptKind.Choice:
                            r.value.text = GameOptions.Format(r.o, v);
                            r.value.color = r.o.kind == OptKind.Toggle ? (v > 0.5f ? A : MuteC) : TextC;
                            int idx = Mathf.RoundToInt(v);
                            for (int i = 0; i < r.pips.Count; i++) r.pips[i].color = i == idx ? A : new Color(1, 1, 1, 0.14f);
                            break;
                        case OptKind.Key:
                            string aid = r.o.id.Substring(4);
                            for (int s = 0; s < 2; s++)
                            {
                                if (listening == r && listenSlot == s) continue;
                                int code = SmileInput.GetCode(aid, s);
                                r.keyTxt[s].text = SmileInput.Name(code);
                                r.keyTxt[s].color = code == SmileInput.None ? MuteC : TextC;
                            }
                            break;
                    }
                    if (r.changed) r.changed.enabled = IsChanged(r.o);
                }
            }
            finally { refreshing = false; }
        }

        // ------------------------------------------------------------------- rebinding
        void BeginListen(Row r, int slot)
        {
            listening = r; listenSlot = slot; listenFrame = Time.frameCount;
            r.keyTxt[slot].text = "PRESS A KEY"; r.keyTxt[slot].color = A2;
            Click();
        }

        void PollRebind()
        {
            var r = listening;
            if (r.keyTxt[listenSlot]) r.keyTxt[listenSlot].alpha = 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 6f));
            if (Time.frameCount <= listenFrame) return;
            int code = SmileInput.PollPressed();
            if (code == SmileInput.None) return;
            string aid = r.o.id.Substring(4);
            if (code == (int)Key.Escape) { }
            else if (code == (int)Key.Backspace || code == (int)Key.Delete) SmileInput.SetCode(aid, listenSlot, SmileInput.None);
            else
            {
                SmileInput.SetCode(aid, listenSlot, code);
                var c = SmileInput.Conflicts(aid, code);
                Toast(c.Count > 0 ? $"{SmileInput.Name(code)} is also used by: {string.Join(", ", c.Select(x => x.label))}" : $"{r.o.label}  →  {SmileInput.Name(code)}");
            }
            if (r.keyTxt[listenSlot]) r.keyTxt[listenSlot].alpha = 1f;
            listening = null;
            RefreshRows(); SetInfo(r); Click();
        }

        // =================================================================== modal + toast
        void BuildModal()
        {
            modalRoot = Stretch(NewRect("Modal", root));
            var shade = Img(modalRoot, "Shade", null, new Color(0, 0, 0, 0.72f), 1, true); Stretch(shade.rectTransform);
            var box = NewRect("Box", modalRoot); Place(box, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(780, 330));
            var bg = Img(box, "Bg", Skin.infoBox ? Skin.infoBox : Neon.Panel, new Color(0.02f, 0.035f, 0.09f, 0.98f), 3f, true); Stretch(bg.rectTransform);
            var edge = Img(box, "Edge", Neon.Outline, A); Stretch(edge.rectTransform);
            var hb = Img(box, "Hdr", Skin.header ? Skin.header : Neon.Rect, Al(A, 0.2f)); HBand(hb.rectTransform, 0, 70);
            var warn = Img(box, "Warn", Neon.Rect, A2); Place(warn.rectTransform, new Vector2(0, 1), new Vector2(0, 1), new Vector2(0, 0), new Vector2(6, 70));
            modalTitle = Txt(box, "Title", "", 30, A, TextAlignmentOptions.MidlineLeft, true); HBand(modalTitle.rectTransform, 0, 70, 30, 30); modalTitle.characterSpacing = 4;
            modalBody = Txt(box, "Body", "", 21, TextC, TextAlignmentOptions.TopLeft, false, true); HBand(modalBody.rectTransform, 92, 130, 30, 30); modalBody.lineSpacing = 10;
            var btns = NewRect("Btns", box); btns.anchorMin = new Vector2(0, 0); btns.anchorMax = new Vector2(1, 0); btns.pivot = new Vector2(0.5f, 0); btns.sizeDelta = new Vector2(-60, 54); btns.anchoredPosition = new Vector2(0, 26);
            var hl = btns.gameObject.AddComponent<HorizontalLayoutGroup>(); hl.spacing = 14; hl.childAlignment = TextAnchor.MiddleRight; hl.childControlWidth = false; hl.childControlHeight = false; hl.childForceExpandWidth = false;
            var no = Btn(btns, "No", "CANCEL", () => CloseModal(false), 220, 52, 19);
            var yes = Btn(btns, "Yes", "OK", () => CloseModal(true), 240, 52, 19, true);
            modalNoBtn = no.gameObject; modalNoTxt = no.GetComponentInChildren<TextMeshProUGUI>(); modalYesTxt = yes.GetComponentInChildren<TextMeshProUGUI>();
            modalRoot.gameObject.SetActive(false);
        }

        void ShowModal(string title, string body, string yes, string no, System.Action onYes, System.Action onNo = null, float countdown = -1f)
        {
            if (!modalRoot) return;
            modalTitle.text = title; modalBodyFmt = body;
            modalBody.text = countdown > 0 ? string.Format(body, Mathf.CeilToInt(countdown)) : body;
            modalYesTxt.text = yes; modalNoTxt.text = no ?? ""; modalNoBtn.SetActive(no != null);
            modalYes = onYes; modalNo = onNo; modalDeadline = countdown > 0 ? Time.unscaledTime + countdown : -1f;
            modalRoot.gameObject.SetActive(true); modalRoot.SetAsLastSibling();
            Play(UISkin.I.open, 0.35f);
        }

        void CloseModal(bool yes)
        {
            if (!modalRoot) return;
            modalRoot.gameObject.SetActive(false); modalDeadline = -1f;
            var a = yes ? modalYes : modalNo; modalYes = modalNo = null;
            a?.Invoke();
        }

        void Toast(string msg)
        {
            if (!toastRoot) return;
            var bg = Img(toastRoot, "Toast", Neon.PanelSym, new Color(0.02f, 0.04f, 0.1f, 0.96f));
            var le = bg.gameObject.AddComponent<LayoutElement>(); le.preferredHeight = 46; le.preferredWidth = 700;
            var ln = Img(bg.transform, "Line", Skin.toastLine ? Skin.toastLine : Neon.Rect, A); ln.rectTransform.anchorMin = Vector2.zero; ln.rectTransform.anchorMax = new Vector2(1, 0); ln.rectTransform.pivot = new Vector2(0.5f, 0); ln.rectTransform.sizeDelta = new Vector2(0, 3);
            var t = Txt(bg.transform, "T", msg, 19, TextC, TextAlignmentOptions.Center, true); Stretch(t.rectTransform, 16, 0, 16, 0);
            StartCoroutine(FadeOut(bg.gameObject, 2.6f));
            while (toastRoot.childCount > 4) { var o = toastRoot.GetChild(0).gameObject; o.transform.SetParent(null); Destroy(o); }
        }

        IEnumerator FadeOut(GameObject go, float life)
        {
            var cg = go.AddComponent<CanvasGroup>(); cg.blocksRaycasts = false; float t = 0f;
            while (go && t < life) { t += Time.unscaledDeltaTime; cg.alpha = Mathf.Clamp01((life - t) / 0.4f); yield return null; }
            if (go) Destroy(go);
        }

        // =================================================================== per-frame
        void Update()
        {
            var kb = Keyboard.current;
            if (!isOpen)
            {
                // scenes without the survival UI still get the menu on Esc
                if (kb != null && kb.escapeKey.wasPressedThisFrame && SurvivalUI.Instance == null && Time.frameCount != ClosedFrame) Open();
                return;
            }
            liveTimer -= Time.unscaledDeltaTime;
            if (liveTimer <= 0f) { liveTimer = 0.25f; UpdateHeader(); liveRun.Clear(); liveRun.AddRange(live); for (int i = 0; i < liveRun.Count; i++) liveRun[i](); }
            AnimateFx();

            if (listening != null) { PollRebind(); return; }
            if (modalRoot && modalRoot.gameObject.activeSelf)
            {
                if (modalDeadline > 0f)
                {
                    float left = modalDeadline - Time.unscaledTime;
                    modalBody.text = string.Format(modalBodyFmt, Mathf.CeilToInt(Mathf.Max(0f, left)));
                    if (left <= 0f) CloseModal(false);
                }
                if (kb != null && kb.escapeKey.wasPressedThisFrame) CloseModal(false);
                return;
            }
            if (kb == null || Time.frameCount == OpenedFrame) return;
            if (kb.escapeKey.wasPressedThisFrame) { if (page == "home") DoClose(); else { Click(); ShowPage("home"); } return; }
            if (page == "world" || page == "settings")
            {
                if (kb.qKey.wasPressedThisFrame) SwitchTab(-1);
                else if (kb.eKey.wasPressedThisFrame) SwitchTab(1);
            }
        }

        /// <summary>
        /// Keeps the pointer free and visible for as long as the menu is up. Something can hide it after DoOpen: the
        /// editor's F11 fullscreen tool (Rowlan) also listens to Esc and, in the same frame the menu opens, puts back the
        /// cursor state it saved when fullscreen started, which can be "hidden". A menu without a pointer is just a very
        /// stylish screensaver. LateUpdate runs after every Update, so the menu gets the last word each frame.
        /// </summary>
        void LateUpdate()
        {
            if (!isOpen) return;
            if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
            if (!Cursor.visible) Cursor.visible = true;
        }

        void UpdateHeader()
        {
            if (!headerInfo) return;
            var clock = SurvivalClock.Instance; var st = SurvivalStats.Instance;
            string a = Hex(A);
            string s = clock ? $"DAY <color=#{a}>{clock.day}</color>   ·   <color=#{a}>{OptionsRuntime.Clock(clock.hour)}</color>" : "";
            if (st) s += $"   ·   AIR <color=#{a}>{OptionsRuntime.Temp(st.AirTemperature, "0")}</color>";
            var names = GameOptions.Find("diff_preset").choices;
            s += $"\n<size=15>{names[Mathf.Clamp(GameOptions.Idx("diff_preset"), 0, names.Length - 1)]} DIFFICULTY{(GameOptions.On("world_permadeath") ? "  ·  PERMADEATH" : "")}</size>";
            headerInfo.text = s;
        }

        void AnimateFx()
        {
            if (scanBar && root) { float h = root.rect.height; scanBar.anchoredPosition = new Vector2(0, -Mathf.Repeat(Time.unscaledTime * 110f, h + 320f) + 160f); }
            if (!title) return;
            bool on = Fx;
            if (on && Time.unscaledTime > glitchNext) { glitchUntil = Time.unscaledTime + Random.Range(0.06f, 0.18f); glitchNext = Time.unscaledTime + Random.Range(2.5f, 6.5f); }
            bool g = on && Time.unscaledTime < glitchUntil;
            var basePos = title.rectTransform.anchoredPosition;
            ghostA.color = Al(A2, g ? 0.8f : 0f); ghostB.color = Al(A, g ? 0.8f : 0f);
            ghostA.rectTransform.anchoredPosition = basePos + (g ? new Vector2(Random.Range(-7f, -2f), Random.Range(-2f, 2f)) : Vector2.zero);
            ghostB.rectTransform.anchoredPosition = basePos + (g ? new Vector2(Random.Range(2f, 7f), Random.Range(-2f, 2f)) : Vector2.zero);
        }

        IEnumerator Glitch(RectTransform pr)
        {
            var cg = pr.gameObject.AddComponent<CanvasGroup>();
            var basePos = pr.anchoredPosition; float t = 0f;
            while (pr && t < 0.16f)
            {
                t += Time.unscaledDeltaTime;
                pr.anchoredPosition = basePos + new Vector2(Random.Range(-7f, 7f), 0);
                cg.alpha = Random.value > 0.3f ? 1f : 0.45f;
                yield return null;
            }
            if (pr) { pr.anchoredPosition = basePos; cg.alpha = 1f; }
        }

        IEnumerator Intro()
        {
            if (!rootCg) yield break;
            float t = 0f; var c = content; var basePos = c ? c.anchoredPosition : Vector2.zero;
            while (t < 0.22f && rootCg)
            {
                t += Time.unscaledDeltaTime; float k = Mathf.SmoothStep(0, 1, t / 0.22f);
                rootCg.alpha = k; if (c) c.anchoredPosition = basePos + new Vector2((1 - k) * 40f, 0);
                yield return null;
            }
            if (rootCg) rootCg.alpha = 1f; if (c) c.anchoredPosition = basePos;
        }

        static string FormatTime(float s) { int m = (int)(s / 60f); return m >= 60 ? $"{m / 60}h {m % 60:00}m" : $"{m}m {(int)s % 60:00}s"; }
    }

    /// <summary>Pointer enter / exit / right-click callbacks for the options menu widgets.</summary>
    public class OptionsHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
    {
        public System.Action onEnter, onExit, onRight;
        public void OnPointerEnter(PointerEventData e) => onEnter?.Invoke();
        public void OnPointerExit(PointerEventData e) => onExit?.Invoke();
        public void OnPointerClick(PointerEventData e) { if (e.button == PointerEventData.InputButton.Right) onRight?.Invoke(); }
    }
}
