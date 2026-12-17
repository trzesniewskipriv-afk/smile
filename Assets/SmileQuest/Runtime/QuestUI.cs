using System.Collections.Generic;
using System.Text;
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
    /// Everything quest-shaped on screen, built at runtime in the same neon style as the survival HUD:
    ///  - "[E] Talk to Bubba" prompt and the "!" / "?" marks above people's heads
    ///  - the talk window (lines one after another, voice clips, answers)
    ///  - the quest tracker on the right
    ///  - the journal [L]: quests, steps, rewards and every rumour heard
    ///  - big "NEW QUEST" / "QUEST COMPLETE" banners
    /// </summary>
    public sealed class QuestUI : MonoBehaviour
    {
        public static QuestUI Instance { get; private set; }

        const float TalkRange = 3.2f;
        const float MarkRange = 70f;

        QuestManager _qm;
        SmileCharacter.PlayerController _pc;
        Camera _cam;
        Canvas _canvas;
        RectTransform _root;
        AudioSource _voice;

        // prompt + head marks
        RectTransform _prompt; TextMeshProUGUI _promptText;
        readonly List<TextMeshProUGUI> _marks = new List<TextMeshProUGUI>();
        QuestActor _near;

        // talk window
        RectTransform _talk; TextMeshProUGUI _talkName, _talkText, _talkNote, _talkHint; RectTransform _talkChoices;
        Conversation _conv; int _line; int _openedFrame = -10;
        public bool Talking => _talk && _talk.gameObject.activeSelf;

        // tracker
        RectTransform _tracker; TextMeshProUGUI _trackerText;
        bool _dirty = true;

        // journal
        RectTransform _journal, _journalList; TextMeshProUGUI _journalDetail; string _journalSel = "";
        public bool JournalOpen => _journal && _journal.gameObject.activeSelf;

        // banner
        RectTransform _banner; TextMeshProUGUI _bannerText; CanvasGroup _bannerCg; float _bannerT;
        readonly Queue<string> _bannerQueue = new Queue<string>();

        // input blocking while a window is open
        bool _blocking; CursorLockMode _prevLock; bool _prevVisible;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Instance = null;

        void Awake() { Instance = this; }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            SmileCharacter.LootActions.Intercept -= OnLootKey;
            if (SurvivalUI.EscapeHandler == (System.Func<bool>)OnEscape) SurvivalUI.EscapeHandler = null;
            if (_qm) { _qm.Changed -= MarkDirty; _qm.Announce -= OnAnnounce; }
        }

        void Start()
        {
            _qm = QuestManager.Instance;
            _pc = FindAnyObjectByType<SmileCharacter.PlayerController>();
            _voice = gameObject.AddComponent<AudioSource>();
            _voice.playOnAwake = false; _voice.spatialBlend = 0f;
            gameObject.name = "Smile Quests";
            Build();
            if (_qm) { _qm.Changed += MarkDirty; _qm.Announce += OnAnnounce; }
            SmileCharacter.LootActions.Intercept -= OnLootKey;
            SmileCharacter.LootActions.Intercept += OnLootKey;
            SurvivalUI.EscapeHandler = OnEscape;
        }

        void MarkDirty() => _dirty = true;

        // ================================================================ build
        void Build()
        {
            var go = new GameObject("Quest Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.transform.SetParent(transform, false);
            _canvas = go.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay; _canvas.sortingOrder = 24;
            var sc = go.GetComponent<CanvasScaler>();
            sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; sc.referenceResolution = new Vector2(1920, 1080); sc.matchWidthOrHeight = 0.5f;
            _root = (RectTransform)go.transform;
            SmileCharacter.LootHUD.EnsureEventSystem();

            // head marks (pooled)
            for (int i = 0; i < 8; i++)
            {
                var m = UIB.Text(_root, "Mark", "!", 46, Neon.Yellow, TextAlignmentOptions.Center, true);
                m.rectTransform.sizeDelta = new Vector2(60, 60);
                m.outlineWidth = 0.25f; m.outlineColor = new Color32(0, 0, 0, 220);
                m.gameObject.SetActive(false);
                _marks.Add(m);
            }

            // talk prompt
            _prompt = UIB.Rect("Talk Prompt", _root).Place(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 228), new Vector2(560, 44));
            var pbg = UIB.Img(_prompt, "Back", Neon.Glow, new Color(0f, 0.01f, 0.03f, 0.6f)); pbg.rectTransform.Stretch(-40, -10, -40, -10); pbg.raycastTarget = false;
            _promptText = UIB.Text(_prompt, "Text", "", 24, Neon.Text, TextAlignmentOptions.Center, true);
            _promptText.rectTransform.Stretch();
            _prompt.gameObject.SetActive(false);

            // tracker (right side, under the minimap)
            _tracker = UIB.Rect("Quest Tracker", _root).Place(new Vector2(1, 1), new Vector2(1, 1), new Vector2(-26, -420), new Vector2(380, 260));
            var tbg = UIB.Img(_tracker, "Shade", Neon.Glow, new Color(0f, 0.01f, 0.03f, 0.45f)); tbg.rectTransform.Stretch(-50, -20, -30, -20); tbg.raycastTarget = false;
            _trackerText = UIB.Text(_tracker, "Text", "", 18, Neon.Text, TextAlignmentOptions.TopRight);
            _trackerText.rectTransform.Stretch();
            _trackerText.overflowMode = TextOverflowModes.Overflow;

            BuildTalk();
            BuildJournal();

            // banner
            _banner = UIB.Rect("Quest Banner", _root).Place(new Vector2(0.5f, 1), new Vector2(0.5f, 1), new Vector2(0, -150), new Vector2(1100, 70));
            _bannerCg = _banner.gameObject.AddComponent<CanvasGroup>(); _bannerCg.blocksRaycasts = false; _bannerCg.alpha = 0f;
            var bbg = UIB.Img(_banner, "Glow", Neon.Glow, new Color(0f, 0.02f, 0.05f, 0.7f)); bbg.rectTransform.Stretch(-120, -20, -120, -20); bbg.raycastTarget = false;
            _bannerText = UIB.Text(_banner, "Text", "", 40, Neon.Yellow, TextAlignmentOptions.Center, true);
            _bannerText.rectTransform.Stretch(); _bannerText.characterSpacing = 6f;
            _bannerText.outlineWidth = 0.2f; _bannerText.outlineColor = new Color32(0, 0, 0, 200);
        }

        void BuildTalk()
        {
            var panel = UIB.Panel(_root, "Talk Window", 0.93f);
            _talk = panel.rectTransform.Place(new Vector2(0.5f, 0), new Vector2(0.5f, 0), new Vector2(0, 240), new Vector2(1000, 300));
            _talkName = UIB.Text(_talk, "Name", "", 30, Neon.Cyan, TextAlignmentOptions.TopLeft, true);
            _talkName.rectTransform.Stretch(30, 18, 30, 240); _talkName.characterSpacing = 4f;
            _talkText = UIB.Text(_talk, "Line", "", 24, Neon.Text, TextAlignmentOptions.TopLeft);
            _talkText.rectTransform.Stretch(30, 64, 30, 96);
            _talkNote = UIB.Text(_talk, "Note", "", 18, Neon.Yellow, TextAlignmentOptions.BottomLeft);
            _talkNote.rectTransform.Stretch(30, 200, 30, 70);
            _talkChoices = UIB.Rect("Choices", _talk).Stretch(24, 236, 24, 16);
            UIB.Horizontal(_talkChoices, 12, null, TextAnchor.MiddleRight);
            _talkHint = UIB.Text(_talk, "Hint", "", 15, Neon.Mute, TextAlignmentOptions.BottomLeft);
            _talkHint.rectTransform.Stretch(30, 260, 300, 20);
            _talk.gameObject.SetActive(false);
        }

        void BuildJournal()
        {
            var panel = UIB.Panel(_root, "Journal", 0.95f);
            _journal = panel.rectTransform.Place(new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1240, 760));
            var title = UIB.Text(_journal, "Title", "JOURNAL", 34, Neon.Cyan, TextAlignmentOptions.TopLeft, true);
            title.rectTransform.Stretch(34, 22, 34, 690); title.characterSpacing = 8f;
            var hint = UIB.Text(_journal, "Hint", "", 16, Neon.Mute, TextAlignmentOptions.TopRight);
            hint.rectTransform.Stretch(34, 30, 90, 700);
            hint.text = "Click a quest to follow it on the map.   [L] or [Esc] to close";
            var close = UIB.Button(_journal, "X", CloseJournal, 22);
            ((RectTransform)close.transform).Place(new Vector2(1, 1), new Vector2(1, 1), new Vector2(-18, -18), new Vector2(46, 40));

            var listBg = UIB.Img(_journal, "List Back", Neon.Rect, new Color(0f, 0.03f, 0.08f, 0.6f));
            listBg.rectTransform.Stretch(28, 80, 850, 28);
            _journalList = UIB.Scroll(listBg.transform, "List", out _);
            ((RectTransform)_journalList.parent.parent).Stretch(10, 10, 4, 10);
            UIB.Vertical(_journalList, 6, new RectOffset(4, 4, 4, 4));

            var detailRoot = UIB.Scroll(_journal, "Detail", out _);
            ((RectTransform)detailRoot.parent.parent).Stretch(420, 80, 28, 28);
            UIB.Vertical(detailRoot, 0);
            _journalDetail = UIB.Text(detailRoot, "Text", "", 20, Neon.Text, TextAlignmentOptions.TopLeft);
            _journalDetail.overflowMode = TextOverflowModes.Overflow;
            var fit = _journalDetail.gameObject.AddComponent<ContentSizeFitter>(); fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _journal.gameObject.SetActive(false);
        }

        // ================================================================ every frame
        void Update()
        {
            if (!_qm) { _qm = QuestManager.Instance; if (!_qm) return; _qm.Changed += MarkDirty; _qm.Announce += OnAnnounce; }
            if (!_cam || !_cam.isActiveAndEnabled) _cam = Camera.main;

            bool otherUi = (SurvivalUI.Instance && SurvivalUI.Instance.WindowOpen) || OptionsMenu.IsOpen || SmileCharacter.EmoteWheel.Open || BuildMode.Active;
            bool mapOpen = QuestMap.Instance && QuestMap.Instance.BigMapOpen;
            _canvas.enabled = !OptionsMenu.IsOpen && Time.timeScale > 0f || Talking || JournalOpen;

            // keys
            if (!otherUi && !mapOpen && !Talking && SmileInput.Down("journal")) { if (JournalOpen) CloseJournal(); else OpenJournal(); }
            else if (JournalOpen && SmileInput.Down("journal")) CloseJournal();
            if (Talking) TalkKeys();

            // who is near enough to talk to
            _near = otherUi || mapOpen || Talking || JournalOpen ? null : Nearest();
            _prompt.gameObject.SetActive(_near);
            if (_near)
            {
                int mark = _qm.Mark(_near);
                _promptText.text = $"<color=#00F0FF>[{SmileInput.Display("pickup")}]</color>  {_near.Verb} {_near.DisplayName}" + (mark == 2 ? "  <color=#FCEE2E>?</color>" : mark == 1 ? "  <color=#FCEE2E>!</color>" : "");
            }

            UpdateMarks(otherUi || JournalOpen || mapOpen);
            UpdateBanner();
            _tracker.gameObject.SetActive(!JournalOpen && !mapOpen && _trackerText.text.Length > 0);
            if (_dirty) { _dirty = false; RefreshTracker(); if (JournalOpen) RefreshJournal(); }
        }

        QuestActor Nearest()
        {
            if (!_pc) return null;
            if (_pc.IsBusy || _pc.InputBlocked || _pc.InputBlockedByRest) return null;
            Vector3 p = _pc.transform.position;
            QuestActor best = null; float bestD = TalkRange * TalkRange;
            var all = QuestActor.All;
            for (int i = 0; i < all.Count; i++)
            {
                var a = all[i];
                if (!a || !a.isActiveAndEnabled) continue;
                Vector3 d = a.Position - p; d.y = 0f;
                float d2 = d.sqrMagnitude;
                if (d2 < bestD && Mathf.Abs(a.Position.y - p.y) < 3f) { bestD = d2; best = a; }
            }
            return best;
        }

        /// <summary>E (the pick-up key) next to a person = talk instead of picking things up.</summary>
        bool OnLootKey(SmileCharacter.LootMove move)
        {
            if (move != SmileCharacter.LootMove.PickUp || !_near || Talking) return false;
            Show(_qm.Talk(_near));
            return true;
        }

        void UpdateMarks(bool hide)
        {
            int used = 0;
            if (!hide && _cam && _pc)
            {
                Vector3 p = _pc.transform.position;
                var all = QuestActor.All;
                for (int i = 0; i < all.Count && used < _marks.Count; i++)
                {
                    var a = all[i];
                    if (!a || !a.isActiveAndEnabled) continue;
                    if ((a.Position - p).sqrMagnitude > MarkRange * MarkRange) continue;
                    int mark = _qm.Mark(a);
                    if (mark == 0) continue;
                    Vector3 head = a.Position + Vector3.up * 2.25f;
                    Vector3 sp = _cam.WorldToScreenPoint(head);
                    if (sp.z <= 0f) continue;
                    var t = _marks[used++];
                    t.gameObject.SetActive(true);
                    t.text = mark == 2 ? "?" : "!";
                    t.color = mark == 2 ? Neon.Cyan : Neon.Yellow;
                    float s = _root.rect.width / Screen.width;
                    ((RectTransform)t.transform).anchorMin = ((RectTransform)t.transform).anchorMax = Vector2.zero;
                    ((RectTransform)t.transform).anchoredPosition = new Vector2(sp.x * s, sp.y * s + 6f * Mathf.Sin(Time.time * 3f));
                    float dist = Mathf.Sqrt((a.Position - p).sqrMagnitude);
                    t.fontSize = Mathf.Lerp(48f, 26f, dist / MarkRange);
                }
            }
            for (int i = used; i < _marks.Count; i++) if (_marks[i].gameObject.activeSelf) _marks[i].gameObject.SetActive(false);
        }

        // ================================================================ talk window
        public void Show(Conversation c)
        {
            if (c == null) { CloseTalk(); return; }
            _conv = c; _line = 0; _openedFrame = Time.frameCount;
            _talk.gameObject.SetActive(true);
            Block(true);
            ShowLine();
        }

        /// <summary>After the last step: the giver's thanks, the rumour and the rewards.</summary>
        public void ShowFinale(QuestDef q, QuestActor a)
        {
            var c = _qm ? _qm.Finale(q, a) : null;
            if (c != null) Show(c); else CloseTalk();
        }

        void ShowLine()
        {
            bool last = _line >= _conv.lines.Count - 1;
            var l = _conv.lines.Count > 0 ? _conv.lines[Mathf.Clamp(_line, 0, _conv.lines.Count - 1)] : new QuestLine("...");
            _talkName.text = _conv.speaker.ToUpperInvariant();
            _talkText.text = l.text;
            _talkNote.text = last ? _conv.note : "";
            _voice.Stop();
            if (l.voice) _voice.PlayOneShot(l.voice, 1f);
            UIB.Clear(_talkChoices);
            if (!last)
            {
                var b = UIB.Button(_talkChoices, "Next", NextLine, 20); b.Size(150, 46);
                _talkHint.text = $"[Space] next   ({_line + 1}/{_conv.lines.Count})";
                return;
            }
            var sb = new StringBuilder();
            int n = 0;
            foreach (var ch in _conv.choices)
            {
                n++;
                var act = ch.Value;
                var b = UIB.Button(_talkChoices, n + ". " + ch.Key, () => Choose(act), 20);
                b.Size(Mathf.Max(170, 26 + ch.Key.Length * 12), 46);
            }
            if (n == 0) { var b = UIB.Button(_talkChoices, "1. Goodbye", CloseTalk, 20); b.Size(170, 46); n = 1; }
            _talkHint.text = n > 1 ? "[1-" + n + "] answer   [Esc] leave" : "[1] or [Space]   [Esc] leave";
        }

        void NextLine() { _line++; ShowLine(); }

        void Choose(System.Action act)
        {
            var before = _conv;
            act?.Invoke();
            // the action may have opened a new conversation (the quest finale); otherwise we're done
            if (_conv == before) CloseTalk();
        }

        void TalkKeys()
        {
            var kb = Keyboard.current; if (kb == null || _conv == null || Time.frameCount == _openedFrame) return;
            bool last = _line >= _conv.lines.Count - 1;
            if (!last)
            {
                if (kb.spaceKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame || kb.eKey.wasPressedThisFrame) NextLine();
                return;
            }
            int count = Mathf.Max(1, _conv.choices.Count);
            for (int i = 0; i < count && i < 9; i++)
            {
                if (!kb[Key.Digit1 + i].wasPressedThisFrame) continue;
                if (_conv.choices.Count == 0) CloseTalk(); else Choose(_conv.choices[i].Value);
                return;
            }
            if (count == 1 && (kb.spaceKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame))
            {
                if (_conv.choices.Count == 0) CloseTalk(); else Choose(_conv.choices[0].Value);
            }
        }

        public void CloseTalk()
        {
            _conv = null;
            if (_talk) _talk.gameObject.SetActive(false);
            if (!JournalOpen) Block(false);
        }

        // ================================================================ journal
        public void OpenJournal()
        {
            _journal.gameObject.SetActive(true);
            if (string.IsNullOrEmpty(_journalSel)) _journalSel = _qm.Tracked;
            Block(true);
            RefreshJournal();
        }

        public void CloseJournal()
        {
            _journal.gameObject.SetActive(false);
            if (!Talking) Block(false);
        }

        void RefreshJournal()
        {
            UIB.Clear(_journalList);
            void Header(string text)
            {
                var h = UIB.Text(_journalList, "Header", text, 18, Neon.Mute, TextAlignmentOptions.BottomLeft, true);
                h.Size(-1, 34); h.characterSpacing = 4f;
            }
            void Entry(string id, string label, Color col)
            {
                string qid = id;
                var b = UIB.Button(_journalList, label, () => { _journalSel = qid; if (_qm.Status(qid) == QuestStatus.Active) _qm.Track(qid); RefreshJournal(); }, 19);
                b.Size(-1, 44);
                var t = b.GetComponentInChildren<TextMeshProUGUI>(); t.alignment = TextAlignmentOptions.MidlineLeft; t.color = col;
                if (qid == _journalSel) b.GetComponent<Image>().color = new Color(0f, 0.42f, 0.55f, 1f);
            }
            Header("ACTIVE");
            int n = 0;
            foreach (var q in _qm.Active()) { n++; Entry(q.id, (q.id == _qm.Tracked ? "> " : "   ") + q.title, Neon.Text); }
            if (n == 0) UIB.Text(_journalList, "None", "   Nothing yet. Talk to people.", 17, Neon.Mute).Size(-1, 30);
            Header("FINISHED");
            n = 0;
            foreach (var q in _qm.Finished()) { n++; Entry(q.id, "   " + q.title, Neon.Mute); }
            if (n == 0) UIB.Text(_journalList, "None", "   -", 17, Neon.Mute).Size(-1, 30);
            Header("RUMOURS");
            Entry("#rumours", $"   Rumours heard ({_qm.Rumours.Count})", Neon.Yellow);

            _journalDetail.text = Detail(_journalSel);
        }

        string Detail(string id)
        {
            var sb = new StringBuilder();
            string Hex(Color c) => ColorUtility.ToHtmlStringRGB(c);
            if (id == "#rumours" || string.IsNullOrEmpty(id))
            {
                sb.Append($"<size=130%><color=#{Hex(Neon.Yellow)}>RUMOURS</color></size>\n");
                sb.Append($"<color=#{Hex(Neon.Mute)}>Bits of talk about lost tech. Some of them might even be true.</color>\n\n");
                if (_qm.Rumours.Count == 0) sb.Append("Nobody has told you anything yet.");
                foreach (var rid in _qm.Rumours)
                {
                    var q = _qm.Book.Quest(rid); if (q == null) continue;
                    sb.Append($"<color=#{Hex(Neon.Cyan)}>{_qm.PersonName(q.giver)}</color>  <color=#{Hex(Neon.Mute)}>({q.title})</color>\n");
                    sb.Append("\"").Append(q.rumour).Append("\"\n\n");
                }
                return sb.ToString();
            }
            var quest = _qm.Book.Quest(id);
            if (quest == null) return "";
            var st = _qm.Status(id);
            sb.Append($"<size=130%><color=#{Hex(Neon.Cyan)}>{quest.title.ToUpperInvariant()}</color></size>\n");
            if (!string.IsNullOrEmpty(quest.giver)) sb.Append($"<color=#{Hex(Neon.Mute)}>From {_qm.PersonName(quest.giver)}</color>\n");
            sb.Append('\n').Append(quest.description).Append("\n\n");
            int cur = _qm.StepIndex(id);
            for (int i = 0; i < quest.steps.Count; i++)
            {
                bool done = st == QuestStatus.Done || i < cur;
                bool now = st == QuestStatus.Active && i == cur;
                if (!done && !now) { sb.Append($"<color=#{Hex(Neon.Mute)}>   ...</color>\n"); break; }   // later steps stay a surprise
                string text = _qm.StepText(quest, quest.steps[i]);
                if (done) sb.Append($"<color=#{Hex(Pal.Good)}>[x]</color> <color=#{Hex(Neon.Mute)}>{text}</color>\n");
                else sb.Append($"<color=#{Hex(Neon.Yellow)}>[ ]</color> {text}\n");
            }
            if (st == QuestStatus.Done && !string.IsNullOrEmpty(quest.rumour))
                sb.Append($"\n<color=#{Hex(Neon.Yellow)}>Rumour:</color> \"{quest.rumour}\"\n");
            return sb.ToString();
        }

        // ================================================================ tracker + banner
        void RefreshTracker()
        {
            var sb = new StringBuilder();
            int shown = 0;
            QuestDef tracked = string.IsNullOrEmpty(_qm.Tracked) ? null : _qm.Book.Quest(_qm.Tracked);
            if (tracked != null && _qm.Status(tracked.id) == QuestStatus.Active)
            {
                sb.Append($"<size=110%><color=#FCEE2E>{tracked.title.ToUpperInvariant()}</color></size>\n");
                sb.Append(_qm.StepText(tracked, _qm.CurrentStep(tracked))).Append("\n");
                shown++;
            }
            foreach (var q in _qm.Active())
            {
                if (q == tracked || shown >= 3) continue;
                sb.Append($"\n<color=#7896B8>{q.title}\n<size=85%>{_qm.StepText(q, _qm.CurrentStep(q))}</size></color>\n");
                shown++;
            }
            if (shown > 0) sb.Append($"\n<size=75%><color=#7896B8>[{SmileInput.Display("journal")}] journal   [{SmileInput.Display("map")}] map</color></size>");
            _trackerText.text = sb.ToString();
        }

        void OnAnnounce(string text, bool big)
        {
            if (big) _bannerQueue.Enqueue(text);
            else if (SurvivalUI.Instance) SurvivalUI.Instance.ToastC(text, Neon.Yellow);
            _dirty = true;
        }

        void UpdateBanner()
        {
            if (_bannerT <= 0f && _bannerQueue.Count > 0)
            {
                _bannerText.text = _bannerQueue.Dequeue();
                _bannerT = 3.2f;
                SurvivalUI.Instance?.Play(UISkin.I.levelUp ?? UISkin.I.craft, 0.7f);
            }
            if (_bannerT > 0f)
            {
                _bannerT -= Time.unscaledDeltaTime;
                _bannerCg.alpha = Mathf.Clamp01(Mathf.Min(_bannerT, 3.2f - _bannerT) * 3f);
            }
            else _bannerCg.alpha = 0f;
        }

        // ================================================================ input blocking
        void Block(bool on)
        {
            if (on == _blocking) return;
            _blocking = on;
            if (_pc) _pc.InputBlocked = on;
            SmileCharacter.ThirdPersonCamera.Frozen = on;
            if (on) { _prevLock = Cursor.lockState; _prevVisible = Cursor.visible; Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
            else { Cursor.lockState = _prevLock; Cursor.visible = _prevVisible; }
        }

        /// <summary>Esc closes the talk window / journal first, before the game menu opens.</summary>
        bool OnEscape()
        {
            if (Talking) { CloseTalk(); return true; }
            if (JournalOpen) { CloseJournal(); return true; }
            if (QuestMap.Instance && QuestMap.Instance.BigMapOpen) { QuestMap.Instance.CloseBigMap(); return true; }
            return false;
        }

        /// <summary>The map uses the same blocking (one owner at a time).</summary>
        public void BlockForMap(bool on) { if (!Talking && !JournalOpen) Block(on); }
    }
}
