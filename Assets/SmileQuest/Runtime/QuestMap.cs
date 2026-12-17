using System.Collections.Generic;
using SmileSurvival;
using SmileSurvival.Options;
using SmileSurvival.UI;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace SmileQuest
{
    /// <summary>
    /// The round minimap (top right), the compass bar (top centre) and the big world map [M].
    /// All three use one picture of the world baked in the editor (Tools > Smile Quest > Bake map picture), so they
    /// cost almost nothing per frame: no second camera renders the world while you play.
    /// The minimap turns with the camera (what is up on the minimap is in front of you); the big map has north up.
    /// Gold diamond = the quest you follow, small diamonds = other quests, "!" = someone has a quest, "?" = go and talk.
    /// [-] / [=] zoom the minimap. On the big map: mouse wheel zooms, drag pans.
    /// </summary>
    public sealed class QuestMap : MonoBehaviour
    {
        public static QuestMap Instance { get; private set; }

        const float MiniSize = 230f;          // minimap diameter (UI px at 1080p)
        static readonly float[] Zooms = { 70f, 130f, 260f };   // minimap radius in metres
        const float BigSize = 940f;

        QuestManager _qm;
        QuestBook _book;
        Camera _cam;
        Transform _player;
        int _zoom = 1;

        Canvas _canvas;
        RectTransform _root;

        // minimap
        RectTransform _mini, _miniMapRt, _miniIcons, _north;
        RawImage _miniMap;
        Image _arrow;
        readonly List<Image> _miniDiamonds = new List<Image>();
        readonly List<TextMeshProUGUI> _miniMarks = new List<TextMeshProUGUI>();

        // compass
        RectTransform _compass, _compassStrip;
        readonly List<(RectTransform rt, float angle)> _compassTicks = new List<(RectTransform, float)>();
        RectTransform _compassQuest; TextMeshProUGUI _compassDist;

        // big map
        RectTransform _big, _bigArea, _bigIcons;
        RawImage _bigMap;
        TextMeshProUGUI _bigSide, _bigMissing;
        Image _bigPlayer;
        readonly List<Image> _bigDiamonds = new List<Image>();
        readonly List<TextMeshProUGUI> _bigLabels = new List<TextMeshProUGUI>();
        float _bigZoom = 1f; Vector2 _bigCenter = new Vector2(0.5f, 0.5f);
        bool _dragging; Vector2 _dragLast;
        public bool BigMapOpen => _big && _big.gameObject.activeSelf;

        static Sprite s_circle, s_ring, s_arrow, s_diamond;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Instance = null;

        void Awake() => Instance = this;
        void OnDestroy() { if (Instance == this) Instance = null; }

        void Start()
        {
            _qm = QuestManager.Instance;
            _book = QuestBook.Load();
            Build();
        }

        // ================================================================ sprites made in code (no art files needed)
        static Sprite MakeSprite(int size, System.Func<float, float, float> alpha)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size * 2f - 1f, v = (y + 0.5f) / size * 2f - 1f;
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(alpha(u, v)) * 255f));
                }
            tex.SetPixels32(px); tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        static void EnsureSprites()
        {
            const float aa = 0.012f;
            if (!s_circle) s_circle = MakeSprite(256, (u, v) => (0.995f - Mathf.Sqrt(u * u + v * v)) / aa);
            if (!s_ring) s_ring = MakeSprite(256, (u, v) => { float r = Mathf.Sqrt(u * u + v * v); return Mathf.Min((0.995f - r) / aa, (r - 0.955f) / aa); });
            if (!s_diamond) s_diamond = MakeSprite(64, (u, v) => (0.92f - (Mathf.Abs(u) + Mathf.Abs(v))) / 0.04f);
            if (!s_arrow) s_arrow = MakeSprite(64, (u, v) =>
            {
                // an arrow head pointing up (tip at the top, notch cut into the back)
                const float top = 0.95f, bottom = -0.85f;
                if (v > top || v < bottom) return 0f;
                float halfWidth = 0.75f * (top - v) / (top - bottom);
                float body = (halfWidth - Mathf.Abs(u)) / 0.05f;
                float notch = (Mathf.Abs(u) * 1.6f - (-0.3f - v)) / 0.05f;   // > 0 outside the notch
                return Mathf.Min(body, v < -0.3f ? notch : 1f);
            });
        }

        // ================================================================ build
        void Build()
        {
            EnsureSprites();
            var go = new GameObject("Map Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.transform.SetParent(transform, false);
            _canvas = go.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay; _canvas.sortingOrder = 23;
            var sc = go.GetComponent<CanvasScaler>();
            sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; sc.referenceResolution = new Vector2(1920, 1080); sc.matchWidthOrHeight = 0.5f;
            _root = (RectTransform)go.transform;
            Texture tex = _book ? _book.mapTexture : null;

            // ---------- minimap (top right, under the clock and status icons)
            _mini = UIB.Rect("Minimap", _root).Place(new Vector2(1, 1), new Vector2(1, 1), new Vector2(-40, -160), new Vector2(MiniSize, MiniSize));
            var glow = UIB.Img(_mini, "Glow", Neon.Glow, new Color(0f, 0.01f, 0.03f, 0.6f)); glow.rectTransform.Stretch(-30, -30, -30, -30); glow.raycastTarget = false;
            var mask = UIB.Img(_mini, "Mask", s_circle, new Color(0.02f, 0.05f, 0.09f, 0.92f));
            mask.rectTransform.Stretch(); mask.raycastTarget = false;
            mask.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            _miniMap = new GameObject("Map", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            _miniMapRt = _miniMap.rectTransform; _miniMapRt.SetParent(mask.transform, false);
            _miniMapRt.Place(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(MiniSize * 1.42f, MiniSize * 1.42f));
            _miniMap.texture = tex; _miniMap.raycastTarget = false;
            _miniMap.color = tex ? new Color(0.85f, 0.95f, 1f, 1f) : Color.clear;
            _miniIcons = UIB.Rect("Icons", mask.transform).Stretch();
            for (int i = 0; i < 6; i++) _miniDiamonds.Add(Diamond(_miniIcons, 18f));
            for (int i = 0; i < 6; i++) _miniMarks.Add(Mark(_miniIcons, 26f));
            var ring = UIB.Img(_mini, "Ring", s_ring, new Color(0f, 0.94f, 1f, 0.75f)); ring.rectTransform.Stretch(-2, -2, -2, -2); ring.raycastTarget = false;
            _arrow = UIB.Img(_mini, "You", s_arrow, Neon.Cyan); _arrow.raycastTarget = false;
            _arrow.rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(22, 22));
            var n = UIB.Text(_mini, "N", "N", 20, Neon.Yellow, TextAlignmentOptions.Center, true);
            _north = n.rectTransform; _north.sizeDelta = new Vector2(30, 30);
            n.outlineWidth = 0.3f; n.outlineColor = new Color32(0, 0, 0, 255);
            if (!tex)
            {
                var t = UIB.Text(_mini, "No map", "map not baked", 14, Neon.Mute, TextAlignmentOptions.Center);
                t.rectTransform.Place(new Vector2(0.5f, 0), new Vector2(0.5f, 1), new Vector2(0, -4), new Vector2(220, 20));
            }

            // ---------- compass (top centre)
            _compass = UIB.Rect("Compass", _root).Place(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -16), new Vector2(640, 54));
            var cbg = UIB.Img(_compass, "Back", Neon.Glow, new Color(0f, 0.01f, 0.03f, 0.5f)); cbg.rectTransform.Stretch(-40, -10, -40, -14); cbg.raycastTarget = false;
            _compass.gameObject.AddComponent<RectMask2D>();
            _compassStrip = UIB.Rect("Strip", _compass).Stretch();
            string[] names = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
            for (int a = 0; a < 360; a += 15)
            {
                bool major = a % 45 == 0;
                if (major)
                {
                    var t = UIB.Text(_compassStrip, names[a / 45], names[a / 45], a % 90 == 0 ? 22 : 16, a == 0 ? Neon.Yellow : Neon.Text, TextAlignmentOptions.Center, true);
                    t.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0.5f, 1), Vector2.zero, new Vector2(50, 26));
                    t.outlineWidth = 0.2f; t.outlineColor = new Color32(0, 0, 0, 200);
                    _compassTicks.Add((t.rectTransform, a));
                }
                else
                {
                    var tick = UIB.Img(_compassStrip, "Tick", Neon.Rect, new Color(0.7f, 0.85f, 1f, 0.55f)); tick.raycastTarget = false;
                    tick.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0.5f, 1), Vector2.zero, new Vector2(2, 10));
                    _compassTicks.Add((tick.rectTransform, a));
                }
            }
            var centre = UIB.Img(_compass, "Centre", Neon.Rect, new Color(0f, 0.94f, 1f, 0.8f)); centre.raycastTarget = false;
            centre.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -26), new Vector2(2, 8));
            var qd = Diamond(_compassStrip, 18f); _compassQuest = qd.rectTransform; qd.color = Neon.Yellow;
            qd.gameObject.SetActive(true);   // TextMeshPro needs an active parent to set up its outline
            _compassQuest.anchorMin = _compassQuest.anchorMax = new Vector2(0.5f, 1);
            _compassDist = UIB.Text(_compassQuest, "Dist", "", 15, Neon.Yellow, TextAlignmentOptions.Center, true);
            _compassDist.rectTransform.Place(new Vector2(0.5f, 0), new Vector2(0.5f, 1), new Vector2(0, -1), new Vector2(90, 20));
            _compassDist.outlineWidth = 0.25f; _compassDist.outlineColor = new Color32(0, 0, 0, 220);

            BuildBig(tex);
        }

        void BuildBig(Texture tex)
        {
            var dim = UIB.Img(_root, "Big Map", Neon.Rect, new Color(0.005f, 0.01f, 0.025f, 0.94f));
            _big = dim.rectTransform; _big.Stretch();
            var title = UIB.Text(_big, "Title", "MAP", 34, Neon.Cyan, TextAlignmentOptions.TopLeft, true);
            title.rectTransform.Place(new Vector2(0.5f, 1), new Vector2(0, 1), new Vector2(-BigSize / 2f - 140f, -24), new Vector2(400, 50)); title.characterSpacing = 8f;
            var frame = UIB.Img(_big, "Frame", Neon.Rect, new Color(0.02f, 0.05f, 0.09f, 1f));
            frame.rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-140, -14), new Vector2(BigSize + 8, BigSize + 8));
            _bigArea = UIB.Rect("Area", frame.transform).Stretch(4, 4, 4, 4);
            _bigArea.gameObject.AddComponent<RectMask2D>();
            _bigMap = new GameObject("Map", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
            _bigMap.rectTransform.SetParent(_bigArea, false); _bigMap.rectTransform.Stretch();
            _bigMap.texture = tex; _bigMap.color = tex ? Color.white : new Color(0.03f, 0.07f, 0.12f, 1f);
            _bigIcons = UIB.Rect("Icons", _bigArea).Stretch();
            for (int i = 0; i < 12; i++) _bigDiamonds.Add(Diamond(_bigIcons, 24f));
            for (int i = 0; i < 16; i++)
            {
                var t = UIB.Text(_bigIcons, "Label", "", 17, Neon.Text, TextAlignmentOptions.Center, true);
                t.rectTransform.sizeDelta = new Vector2(220, 46); t.textWrappingMode = TextWrappingModes.NoWrap;
                t.outlineWidth = 0.3f; t.outlineColor = new Color32(0, 0, 0, 255);
                t.gameObject.SetActive(false);
                _bigLabels.Add(t);
            }
            _bigPlayer = UIB.Img(_bigIcons, "You", s_arrow, Neon.Cyan); _bigPlayer.raycastTarget = false; _bigPlayer.rectTransform.sizeDelta = new Vector2(28, 28);
            var ring = UIB.Img(frame.transform, "Edge", Neon.Outline, new Color(0f, 0.94f, 1f, 0.35f), true); ring.rectTransform.Stretch(); ring.raycastTarget = false;
            _bigMissing = UIB.Text(_bigArea, "Missing", "The map picture isn't baked yet.\nIn Unity: Tools > Smile Quest > Bake map picture", 24, Neon.Mute, TextAlignmentOptions.Center);
            _bigMissing.rectTransform.Stretch(); _bigMissing.gameObject.SetActive(!tex);

            _bigSide = UIB.Text(_big, "Side", "", 19, Neon.Text, TextAlignmentOptions.TopLeft);
            _bigSide.rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(0, 0.5f), new Vector2(BigSize / 2f - 100f, -14), new Vector2(400, BigSize));
            _bigSide.overflowMode = TextOverflowModes.Overflow;
            _big.gameObject.SetActive(false);
        }

        static Image Diamond(Transform parent, float size)
        {
            var d = UIB.Img(parent, "Quest", s_diamond, Neon.Yellow); d.raycastTarget = false;
            d.rectTransform.sizeDelta = new Vector2(size, size);
            var o = d.gameObject.AddComponent<Outline>(); o.effectColor = new Color(0, 0, 0, 0.85f); o.effectDistance = new Vector2(1.5f, -1.5f);
            d.gameObject.SetActive(false);
            return d;
        }

        static TextMeshProUGUI Mark(Transform parent, float size)
        {
            var t = UIB.Text(parent, "Mark", "!", size, Neon.Yellow, TextAlignmentOptions.Center, true);
            t.rectTransform.sizeDelta = new Vector2(30, 30);
            t.outlineWidth = 0.3f; t.outlineColor = new Color32(0, 0, 0, 255);
            t.gameObject.SetActive(false);
            return t;
        }

        // ================================================================ every frame
        void Update()
        {
            if (!_qm) _qm = QuestManager.Instance;
            if (!_qm) return;
            if (!_player) _player = _qm.Player;
            if (!_cam || !_cam.isActiveAndEnabled) _cam = Camera.main;
            if (!_player || !_cam) return;

            bool otherUi = (SurvivalUI.Instance && SurvivalUI.Instance.WindowOpen) || OptionsMenu.IsOpen;
            bool questUi = QuestUI.Instance && (QuestUI.Instance.Talking || QuestUI.Instance.JournalOpen);
            _canvas.enabled = !OptionsMenu.IsOpen;

            if (SmileInput.Down("map") && !otherUi && !questUi) { if (BigMapOpen) CloseBigMap(); else OpenBigMap(); }
            else if (BigMapOpen && SmileInput.Down("map")) CloseBigMap();

            var kb = Keyboard.current;
            if (kb != null && !BigMapOpen && !otherUi)
            {
                if (kb.equalsKey.wasPressedThisFrame || kb.numpadPlusKey.wasPressedThisFrame) _zoom = Mathf.Max(0, _zoom - 1);
                if (kb.minusKey.wasPressedThisFrame || kb.numpadMinusKey.wasPressedThisFrame) _zoom = Mathf.Min(Zooms.Length - 1, _zoom + 1);
            }

            bool hud = !BigMapOpen && !otherUi && !questUi;
            _mini.gameObject.SetActive(hud);
            _compass.gameObject.SetActive(hud);
            if (hud) { UpdateMini(); UpdateCompass(); }
            if (BigMapOpen) UpdateBig();
        }

        /// <summary>Camera heading in degrees (0 = north = +Z, clockwise).</summary>
        float CamYaw()
        {
            Vector3 f = _cam.transform.forward; f.y = 0f;
            if (f.sqrMagnitude < 1e-4f) f = _cam.transform.up;
            return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        }

        Vector2 WorldToUv(Vector3 p)
        {
            Vector2 min = _book ? _book.mapMin : Vector2.zero, size = _book ? _book.mapSize : new Vector2(4096, 4096);
            return new Vector2((p.x - min.x) / size.x, (p.z - min.y) / size.y);
        }

        /// <summary>World offset (metres) to minimap pixels, turned so the camera looks "up".</summary>
        static Vector2 Turn(Vector3 d, float yawDeg)
        {
            float r = yawDeg * Mathf.Deg2Rad, c = Mathf.Cos(r), s = Mathf.Sin(r);
            return new Vector2(d.x * c - d.z * s, d.x * s + d.z * c);
        }

        void UpdateMini()
        {
            float yaw = CamYaw();
            float radiusM = Zooms[_zoom];
            float pxPerM = MiniSize / (2f * radiusM);
            Vector3 p = _player.position;

            // the picture: crop around Alex, turn with the camera
            if (_miniMap.texture)
            {
                Vector2 uv = WorldToUv(p);
                Vector2 size = _book.mapSize;
                float spanU = (MiniSize * 1.42f / pxPerM) / size.x, spanV = (MiniSize * 1.42f / pxPerM) / size.y;
                _miniMap.uvRect = new Rect(uv.x - spanU / 2f, uv.y - spanV / 2f, spanU, spanV);
                _miniMapRt.localEulerAngles = new Vector3(0, 0, yaw);
            }
            _arrow.rectTransform.localEulerAngles = new Vector3(0, 0, yaw - _player.eulerAngles.y);
            Vector2 northDir = Turn(Vector3.forward, yaw).normalized;
            _north.anchoredPosition = northDir * (MiniSize / 2f - 2f);
            _north.anchorMin = _north.anchorMax = new Vector2(0.5f, 0.5f);

            float edge = MiniSize / 2f - 12f;
            int di = 0, mi = 0;
            // quest targets
            foreach (var q in _qm.Active())
            {
                if (di >= _miniDiamonds.Count) break;
                if (!_qm.TargetPosition(q, out var t, out _)) continue;
                Vector2 v = Turn(t - p, yaw) * pxPerM;
                bool tracked = q.id == _qm.Tracked;
                if (v.magnitude > edge) v = v.normalized * edge;
                var img = _miniDiamonds[di++];
                img.gameObject.SetActive(true);
                img.color = tracked ? Neon.Yellow : new Color(1f, 0.85f, 0.3f, 0.6f);
                img.rectTransform.sizeDelta = tracked ? new Vector2(20, 20) : new Vector2(13, 13);
                img.rectTransform.anchoredPosition = v;
                if (tracked) img.transform.SetAsLastSibling();
            }
            // people with something for Alex
            var all = QuestActor.All;
            for (int i = 0; i < all.Count && mi < _miniMarks.Count; i++)
            {
                var a = all[i];
                if (!a || !a.isActiveAndEnabled) continue;
                int mark = _qm.Mark(a);
                if (mark == 0) continue;
                Vector2 v = Turn(a.Position - p, yaw) * pxPerM;
                if (v.magnitude > edge) continue;   // only when they're on the minimap
                var t = _miniMarks[mi++];
                t.gameObject.SetActive(true);
                t.text = mark == 2 ? "?" : "!"; t.color = mark == 2 ? Neon.Cyan : Neon.Yellow;
                t.rectTransform.anchoredPosition = v + new Vector2(0, 8);
            }
            for (int i = di; i < _miniDiamonds.Count; i++) if (_miniDiamonds[i].gameObject.activeSelf) _miniDiamonds[i].gameObject.SetActive(false);
            for (int i = mi; i < _miniMarks.Count; i++) if (_miniMarks[i].gameObject.activeSelf) _miniMarks[i].gameObject.SetActive(false);
        }

        void UpdateCompass()
        {
            float yaw = CamYaw();
            float pxPerDeg = 640f / 180f;
            foreach (var (rt, angle) in _compassTicks)
            {
                float d = Mathf.DeltaAngle(yaw, angle);
                bool on = Mathf.Abs(d) < 95f;
                if (rt.gameObject.activeSelf != on) rt.gameObject.SetActive(on);
                if (on) rt.anchoredPosition = new Vector2(d * pxPerDeg, rt.sizeDelta.y > 20 ? -2 : -6);
            }
            QuestDef q = string.IsNullOrEmpty(_qm.Tracked) ? null : _qm.Book.Quest(_qm.Tracked);
            if (q != null && _qm.TargetPosition(q, out var t, out _))
            {
                Vector3 to = t - _player.position; to.y = 0f;
                float bearing = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
                float d = Mathf.Clamp(Mathf.DeltaAngle(yaw, bearing), -88f, 88f);
                _compassQuest.gameObject.SetActive(true);
                _compassQuest.anchoredPosition = new Vector2(d * pxPerDeg, -26);
                float m = to.magnitude;
                _compassDist.text = m >= 1000f ? (m / 1000f).ToString("0.0") + " km" : m.ToString("0") + " m";
            }
            else _compassQuest.gameObject.SetActive(false);
        }

        // ================================================================ big map
        public void OpenBigMap()
        {
            _big.gameObject.SetActive(true);
            _big.SetAsLastSibling();
            _bigZoom = 1f; _bigCenter = new Vector2(0.5f, 0.5f);
            QuestUI.Instance?.BlockForMap(true);
            RefreshSide();
        }

        public void CloseBigMap()
        {
            _big.gameObject.SetActive(false);
            _dragging = false;
            QuestUI.Instance?.BlockForMap(false);
        }

        void RefreshSide()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("<color=#00F0FF><size=120%>QUESTS</size></color>\n\n");
            int n = 0;
            foreach (var q in _qm.Active())
            {
                n++;
                bool tr = q.id == _qm.Tracked;
                sb.Append(tr ? "<color=#FCEE2E>> " : "<color=#C8DCF0>   ").Append(q.title).Append("</color>\n");
                sb.Append("<size=85%><color=#7896B8>      ").Append(_qm.StepText(q, _qm.CurrentStep(q))).Append("</color></size>\n\n");
            }
            if (n == 0) sb.Append("<color=#7896B8>No quests yet. Look for people with a yellow ! above their heads.</color>\n\n");
            sb.Append("\n<color=#00F0FF><size=120%>KEY</size></color>\n\n");
            sb.Append("<color=#00F0FF>^</color>  You\n");
            sb.Append("<color=#FCEE2E>◆</color>  The quest you follow\n");
            sb.Append("<color=#C8A84A>◆</color>  Other quests\n");
            sb.Append("<color=#FCEE2E>!</color>  Has a quest for you\n");
            sb.Append("<color=#00F0FF>?</color>  Go and talk to them\n");
            sb.Append("\n<size=85%><color=#7896B8>Mouse wheel: zoom\nDrag: move the map\n[").Append(SmileInput.Display("map")).Append("] or [Esc]: close\n[").Append(SmileInput.Display("journal")).Append("] journal</color></size>");
            _bigSide.text = sb.ToString();
        }

        void UpdateBig()
        {
            var mouse = Mouse.current;
            Rect area = _bigArea.rect;
            if (mouse != null)
            {
                Vector2 mp = mouse.position.ReadValue();
                bool over = RectTransformUtility.RectangleContainsScreenPoint(_bigArea, mp, null);
                float wheel = mouse.scroll.ReadValue().y;
                if (over && Mathf.Abs(wheel) > 0.01f)
                {
                    // zoom towards the mouse
                    RectTransformUtility.ScreenPointToLocalPointInRectangle(_bigArea, mp, null, out var local);
                    Vector2 before = _bigCenter + new Vector2(local.x / area.width, local.y / area.height) / _bigZoom;
                    _bigZoom = Mathf.Clamp(_bigZoom * (wheel > 0 ? 1.25f : 0.8f), 1f, 12f);
                    _bigCenter = before - new Vector2(local.x / area.width, local.y / area.height) / _bigZoom;
                }
                if (mouse.leftButton.wasPressedThisFrame && over) { _dragging = true; _dragLast = mp; }
                if (!mouse.leftButton.isPressed) _dragging = false;
                if (_dragging)
                {
                    float s = _root.rect.width / Screen.width;
                    Vector2 delta = (mp - _dragLast) * s;
                    _dragLast = mp;
                    _bigCenter -= new Vector2(delta.x / area.width, delta.y / area.height) / _bigZoom;
                }
            }
            float half = 0.5f / _bigZoom;
            _bigCenter.x = Mathf.Clamp(_bigCenter.x, half, 1f - half);
            _bigCenter.y = Mathf.Clamp(_bigCenter.y, half, 1f - half);
            var uvRect = new Rect(_bigCenter.x - half, _bigCenter.y - half, half * 2f, half * 2f);
            _bigMap.uvRect = uvRect;

            Vector2 ToArea(Vector3 w)
            {
                Vector2 uv = WorldToUv(w);
                return new Vector2((uv.x - uvRect.x) / uvRect.width * area.width - area.width / 2f, (uv.y - uvRect.y) / uvRect.height * area.height - area.height / 2f);
            }
            bool Inside(Vector2 a) => Mathf.Abs(a.x) < area.width / 2f && Mathf.Abs(a.y) < area.height / 2f;

            Vector2 pp = ToArea(_player.position);
            _bigPlayer.gameObject.SetActive(Inside(pp));
            _bigPlayer.rectTransform.anchoredPosition = pp;
            _bigPlayer.rectTransform.localEulerAngles = new Vector3(0, 0, -_player.eulerAngles.y);
            _bigPlayer.transform.SetAsLastSibling();

            int di = 0, li = 0;
            foreach (var q in _qm.Active())
            {
                if (di >= _bigDiamonds.Count) break;
                if (!_qm.TargetPosition(q, out var t, out _)) continue;
                Vector2 a = ToArea(t);
                if (!Inside(a)) continue;
                bool tracked = q.id == _qm.Tracked;
                var img = _bigDiamonds[di++];
                img.gameObject.SetActive(true);
                img.color = tracked ? Neon.Yellow : new Color(1f, 0.85f, 0.3f, 0.7f);
                img.rectTransform.sizeDelta = tracked ? new Vector2(26, 26) : new Vector2(18, 18);
                img.rectTransform.anchoredPosition = a;
                if (li < _bigLabels.Count)
                {
                    var l = _bigLabels[li++];
                    l.gameObject.SetActive(true);
                    l.text = q.title; l.color = tracked ? Neon.Yellow : new Color(1f, 0.85f, 0.3f, 0.85f); l.fontSize = 16;
                    l.rectTransform.anchoredPosition = a + new Vector2(0, -26);
                }
            }
            var all = QuestActor.All;
            for (int i = 0; i < all.Count && li < _bigLabels.Count; i++)
            {
                var actor = all[i];
                if (!actor || !actor.isActiveAndEnabled) continue;
                Vector2 a = ToArea(actor.Position);
                if (!Inside(a)) continue;
                int mark = _qm.Mark(actor);
                var l = _bigLabels[li++];
                l.gameObject.SetActive(true);
                l.fontSize = 17;
                l.text = (mark == 2 ? "<color=#00F0FF>? </color>" : mark == 1 ? "<color=#FCEE2E>! </color>" : "<color=#7896B8>• </color>") + actor.DisplayName;
                l.color = Neon.Text;
                l.rectTransform.anchoredPosition = a + new Vector2(0, 14);
            }
            for (int i = di; i < _bigDiamonds.Count; i++) if (_bigDiamonds[i].gameObject.activeSelf) _bigDiamonds[i].gameObject.SetActive(false);
            for (int i = li; i < _bigLabels.Count; i++) if (_bigLabels[i].gameObject.activeSelf) _bigLabels[i].gameObject.SetActive(false);
        }
    }
}
