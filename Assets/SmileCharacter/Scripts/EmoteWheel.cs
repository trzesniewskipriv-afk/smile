using System.Collections.Generic;
using SmileSurvival.UI;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace SmileCharacter
{
    /// <summary>
    /// Hold the MIDDLE MOUSE button (or tap it and click) for the emote wheel (GTA V / Fortnite / Cyberpunk 2077 style radial):
    /// a segmented neon ring, the segment under your mouse lights up, release to play it. Scroll = next page, Esc / release in
    /// the centre = cancel. Dances loop until you move; jokes play once. Clips live in Mixamo/Smile as emote_*.fbx and are
    /// wired into the Animator by Tools > SmileCharacter > Setup Layered Animator (states "Emote_*", tag "Emote").
    /// </summary>
    public class EmoteWheel : MonoBehaviour
    {
        public struct Emote { public string label, state, clip, glyph; public bool loop; public Emote(string l, string c, bool loop, string g) { label = l; clip = c; state = "Emote_" + c.Substring(6); this.loop = loop; glyph = g; } }

        /// <summary>Single source of truth for the wheel and the Animator builder. 8 per page.</summary>
        public static readonly Emote[] Catalog =
        {
            new Emote("CAPOEIRA", "emote_capoeira", true, ""),
            new Emote("BROOKLYN UPROCK", "emote_brooklyn_uprock", true, ""),
            new Emote("ROBOT", "emote_robot", true, ""),
            new Emote("GANGNAM", "emote_gangnam", true, ""),
            new Emote("CHICKEN DANCE", "emote_chicken", true, ""),
            new Emote("SILLY DANCE", "emote_silly", true, ""),
            new Emote("SHUFFLE", "emote_shuffle", true, ""),
            new Emote("HIP HOP", "emote_hiphop", true, ""),
            new Emote("LAUGH", "emote_laugh", false, ""),
            new Emote("THRILLER I", "emote_thriller1", true, ""),
            new Emote("THRILLER II", "emote_thriller2", true, ""),
            new Emote("THRILLER III", "emote_thriller3", true, ""),
            new Emote("THRILLER IV", "emote_thriller4", true, ""),
            new Emote("ZOMBIE IDLE", "emote_thriller_idle", true, ""),
            new Emote("BREAK FREEZE", "emote_breakfreeze", false, ""),
        };

        public static bool Open { get; private set; }
        public static int LastCloseFrame = -10;
        const int PerPage = 8;
        const float Radius = 230f, Inner = 105f;

        PlayerController pc; Animator anim; bool hasEmoting; float playedAt = -10f;
        Canvas canvas; RectTransform wheel; CanvasGroup group;
        readonly List<Image> slices = new List<Image>();
        readonly List<TextMeshProUGUI> labels = new List<TextMeshProUGUI>(), glyphs = new List<TextMeshProUGUI>();
        TextMeshProUGUI title, sub, pageText;
        RectTransform pointer;
        Vector2 virt; int hover = -1, page; float openT; bool sticky;
        int subKey = int.MinValue;   // cache: rebuild the hint text only when hover/sticky/page changes
        List<Emote> available = new List<Emote>();
        static Sprite ring;

        void Start()
        {
            pc = GetComponent<PlayerController>();
            anim = pc ? pc.animator : GetComponentInChildren<Animator>();
            foreach (var e in Catalog) if (anim && anim.HasState(0, Animator.StringToHash(e.state))) available.Add(e);
            if (anim) foreach (var p in anim.parameters) if (p.name == "Emoting") hasEmoting = true;
            if (available.Count == 0) available.AddRange(Catalog);   // still show the wheel; missing clips just toast
            Build();
            wheel.gameObject.SetActive(false);
        }

        int Pages => Mathf.Max(1, (available.Count + PerPage - 1) / PerPage);
        int SlotCount => Mathf.Min(PerPage, available.Count - page * PerPage);

        // ------------------------------------------------------------------ build
        static Sprite Ring()
        {
            if (ring) return ring;
            int n = 512; var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "EmoteRing" };
            var px = new Color32[n * n]; float c = n / 2f, ro = n / 2f - 2, ri = ro * (Inner / Radius);
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(c, c));
                    float a = Mathf.Clamp01(ro - d + 0.5f) * Mathf.Clamp01(d - ri + 0.5f);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            tex.SetPixels32(px); tex.Apply(false, true);
            ring = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
            return ring;
        }

        void Build()
        {
            var go = new GameObject("Emote Wheel", typeof(Canvas), typeof(CanvasScaler));
            go.transform.SetParent(transform, false);
            canvas = go.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay; canvas.sortingOrder = 40;
            var sc = go.GetComponent<CanvasScaler>(); sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; sc.referenceResolution = new Vector2(1920, 1080); sc.matchWidthOrHeight = 0.5f;
            wheel = UIB.Rect("Wheel", go.transform).Place(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(Radius * 2, Radius * 2));
            group = wheel.gameObject.AddComponent<CanvasGroup>(); group.blocksRaycasts = false;

            var dim = UIB.Img(wheel, "Dim", Neon.Glow, new Color(0f, 0.01f, 0.04f, 0.85f)); dim.rectTransform.Stretch(-260, -260, -260, -260); dim.raycastTarget = false;
            var outer = UIB.Img(wheel, "OuterLine", Ring(), new Color(0f, 0.94f, 1f, 0.25f)); outer.rectTransform.Stretch(-8, -8, -8, -8); outer.raycastTarget = false;
            var outerCut = UIB.Img(outer.transform, "Cut", Ring(), new Color(0f, 0.01f, 0.04f, 1f)); outerCut.rectTransform.Stretch(2, 2, 2, 2); outerCut.raycastTarget = false;

            for (int i = 0; i < PerPage; i++)
            {
                var sl = UIB.Img(wheel, "Slice" + i, Ring(), Color.white); sl.raycastTarget = false;
                sl.rectTransform.Stretch();
                sl.type = Image.Type.Filled; sl.fillMethod = Image.FillMethod.Radial360; sl.fillOrigin = (int)Image.Origin360.Top; sl.fillClockwise = true;
                slices.Add(sl);
                var lb = UIB.Text(wheel, "Label" + i, "", 15, Neon.Text, TextAlignmentOptions.Center, true); lb.rectTransform.sizeDelta = new Vector2(130, 40); lb.characterSpacing = 2;
                var gl = UIB.Text(wheel, "Glyph" + i, "", 26, Neon.Cyan, TextAlignmentOptions.Center, false); gl.rectTransform.sizeDelta = new Vector2(60, 34);
                labels.Add(lb); glyphs.Add(gl);
            }
            var hub = UIB.Img(wheel, "Hub", Neon.Glow, new Color(0f, 0.6f, 0.75f, 0.25f)); hub.rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(Inner * 2, Inner * 2)); hub.raycastTarget = false;
            title = UIB.Text(wheel, "Title", "EMOTES", 26, Neon.Cyan, TextAlignmentOptions.Center, true); title.rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, 12), new Vector2(190, 40)); title.characterSpacing = 3;
            sub = UIB.Text(wheel, "Sub", "", 13, Neon.Mute, TextAlignmentOptions.Center); sub.rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, -20), new Vector2(190, 36));
            pageText = UIB.Text(wheel, "Page", "", 14, Neon.Magenta, TextAlignmentOptions.Center, true); pageText.rectTransform.Place(new Vector2(0.5f, 0), new Vector2(0.5f, 1), new Vector2(0, -24), new Vector2(400, 30));
            var p = UIB.Img(wheel, "Pointer", Neon.PanelSym, Neon.Magenta, true); p.raycastTarget = false;
            pointer = p.rectTransform; pointer.sizeDelta = new Vector2(12, 12);
            Layout();
        }

        void Layout()
        {
            int n = SlotCount; float step = 1f / Mathf.Max(1, n), gap = 0.006f;
            for (int i = 0; i < PerPage; i++)
            {
                bool on = i < n;
                slices[i].gameObject.SetActive(on); labels[i].gameObject.SetActive(on); glyphs[i].gameObject.SetActive(on);
                if (!on) continue;
                var e = available[page * PerPage + i];
                slices[i].fillAmount = step - gap * 2;
                slices[i].rectTransform.localRotation = Quaternion.Euler(0, 0, -(i * step + gap) * 360f + step * 180f);   // centred on its direction
                float ang = i * step * 360f;   // 0 = up, clockwise
                Vector2 dir = new Vector2(Mathf.Sin(ang * Mathf.Deg2Rad), Mathf.Cos(ang * Mathf.Deg2Rad));
                float mid = (Radius + Inner) * 0.5f;
                labels[i].rectTransform.anchoredPosition = dir * mid + new Vector2(0, -14);
                glyphs[i].rectTransform.anchoredPosition = dir * mid + new Vector2(0, 14);
                labels[i].text = e.label; glyphs[i].text = (page * PerPage + i + 1).ToString("00");
            }
            pageText.text = Pages > 1 ? $"PAGE {page + 1}/{Pages}   ·   SCROLL FOR MORE" : "";
        }

        // ------------------------------------------------------------------ input
        void Update()
        {
            var m = Mouse.current; if (m == null || wheel == null) return;
            bool blocked = pc == null || pc.InputBlocked || pc.InputBlockedByRest || SmileSurvival.BuildMode.Active ||
                           (SmileSurvival.SurvivalStats.Instance && SmileSurvival.SurvivalStats.Instance.dead);
            if (!Open && SmileSurvival.Options.SmileInput.Down("emote_wheel") && !blocked) Show();
            if (!Open) return;

            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) { Hide(); return; }
            float sc = m.scroll.ReadValue().y;
            if (Mathf.Abs(sc) > 0.01f && Pages > 1) { page = (page + (sc < 0 ? 1 : Pages - 1)) % Pages; Layout(); hover = -1; }

            // virtual cursor from mouse movement: works whether the OS cursor is locked or free
            virt += m.delta.ReadValue() * 1.4f;
            if (virt.magnitude > Radius) virt = virt.normalized * Radius;
            pointer.anchoredPosition = virt;
            int n = SlotCount;
            if (virt.magnitude > Inner * 0.45f && n > 0)
            {
                float ang = Mathf.Atan2(virt.x, virt.y) * Mathf.Rad2Deg; if (ang < 0) ang += 360f;
                hover = Mathf.RoundToInt(ang / (360f / n)) % n;
            }
            else hover = -1;

            openT += Time.unscaledDeltaTime;
            float pop = Mathf.SmoothStep(0.85f, 1f, Mathf.Clamp01(openT * 7f));
            wheel.localScale = Vector3.one * pop; group.alpha = Mathf.Clamp01(openT * 8f);
            for (int i = 0; i < n; i++)
            {
                bool h = i == hover;
                slices[i].color = h ? new Color(0f, 0.85f, 1f, 0.85f) : new Color(0.04f, 0.08f, 0.18f, 0.82f);
                slices[i].rectTransform.localScale = Vector3.one * (h ? 1.05f : 1f);
                labels[i].color = h ? Color.white : Neon.Text;
                glyphs[i].color = h ? Neon.Ink : Neon.Cyan;
                labels[i].fontSize = h ? 17 : 15;
            }
            var cur = hover >= 0 ? available[page * PerPage + hover] : default;
            title.text = hover >= 0 ? cur.label : "EMOTES";
            int key = (hover + 1) * 4 + (sticky ? 2 : 0) + (hover >= 0 && cur.loop ? 1 : 0) + page * 1000;
            if (key != subKey) { subKey = key; sub.text = SubText(hover >= 0, hover >= 0 && cur.loop, sticky); }

            // hold & release = pick (GTA style); a quick tap keeps the wheel open and you click a slice (Fortnite style)
            if (!sticky && SmileSurvival.Options.SmileInput.Up("emote_wheel") && openT < 0.25f && hover < 0) { sticky = true; return; }
            bool pick = sticky ? m.leftButton.wasPressedThisFrame || SmileSurvival.Options.SmileInput.Down("emote_wheel") || m.rightButton.wasPressedThisFrame
                               : SmileSurvival.Options.SmileInput.Up("emote_wheel") || !SmileSurvival.Options.SmileInput.Held("emote_wheel");
            if (pick)
            {
                if (hover >= 0 && !m.rightButton.wasPressedThisFrame) Play(available[page * PerPage + hover]);
                Hide();
            }
        }

        void Show()
        {
            Open = true; sticky = false; virt = Vector2.zero; hover = -1; openT = 0f;
            wheel.gameObject.SetActive(true); Layout();
            ThirdPersonCamera.Frozen = true;
        }

        void Hide()
        {
            if (Open) LastCloseFrame = Time.frameCount;
            Open = false;
            if (wheel) wheel.gameObject.SetActive(false);
            if (SurvivalUI.Instance == null || !SurvivalUI.Instance.WindowOpen) ThirdPersonCamera.Frozen = false;
        }

        public void Play(Emote e)
        {
            if (anim == null) return;
            int h = Animator.StringToHash(e.state);
            if (!anim.HasState(0, h)) { SurvivalUI.Instance?.Toast($"{e.label}: animation not installed yet (run Tools > SmileCharacter > Setup Layered Animator)"); return; }
            SetEmoting(true); playedAt = Time.time;
            anim.CrossFadeInFixedTime(h, 0.25f, 0);
            SmileSurvival.Hints.Show("emote_stop", "Move to stop dancing. Scroll while the wheel is open for more emotes.");
            CancelInvoke(nameof(ClearEmoting));
            if (!e.loop) Invoke(nameof(ClearEmoting), 6f);
        }

        void ClearEmoting() => SetEmoting(false);

        static readonly int EmotingId = Animator.StringToHash("Emoting");
        static readonly int EmoteTagId = Animator.StringToHash("Emote");
        void SetEmoting(bool on) { if (hasEmoting && anim) anim.SetBool(EmotingId, on); }

        void LateUpdate()
        {
            // leaving the emote (moving, jumping, a hit...) clears the flag so the next one can start cleanly
            if (anim == null || Open || !hasEmoting || Time.time - playedAt < 0.6f) return;
            var st = anim.GetCurrentAnimatorStateInfo(0);
            if (st.tagHash != EmoteTagId && !anim.IsInTransition(0) && anim.GetBool(EmotingId)) SetEmoting(false);
        }

        void OnDisable() { if (Open) Hide(); }

        static string SubText(bool hovering, bool loop, bool sticky)
        {
            if (hovering) return sticky ? (loop ? "click to dance\nmove to stop" : "click to play")
                                        : (loop ? "release to dance\nmove to stop" : "release to play");
            return sticky ? "point at an emote and click\nright-click to cancel" : "move the mouse to pick\nrelease in the middle to cancel";
        }
    }
}
