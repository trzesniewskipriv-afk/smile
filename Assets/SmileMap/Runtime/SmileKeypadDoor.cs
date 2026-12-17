using SmileCharacter;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SmileMap
{
    /// <summary>
    /// A sci-fi door that opens with a code. The calculator-style keypad on the wall is an "Open" spot (Lootable):
    /// walk up to it and press Open [R]. The keypad pops up - click its keys or type the digits
    /// (Enter = OK, Backspace = delete, Esc = leave). The right code slides the door parts open and they stay open.
    /// Same Lootable trick as SFDoor: infinite, no contents, so LootActions turns Alex to the pad and plays the reach.
    /// </summary>
    [RequireComponent(typeof(Lootable))]
    public class SmileKeypadDoor : MonoBehaviour
    {
        public string code = "0451";
        public string title = "ACCESS CODE";
        public Transform[] doorParts;                              // everything that slides when the door opens
        public Vector3 openOffset = new Vector3(0f, 3.6f, 0f);     // world-space slide
        public float openSeconds = 2.4f;
        public Renderer screen;                                    // keypad display, turns green when unlocked
        public AudioSource sound;                                  // optional door sound (played when it starts moving)

        static readonly Key[] Digits = { Key.Digit0, Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9 };
        static readonly Key[] Numpad = { Key.Numpad0, Key.Numpad1, Key.Numpad2, Key.Numpad3, Key.Numpad4, Key.Numpad5, Key.Numpad6, Key.Numpad7, Key.Numpad8, Key.Numpad9 };
        static readonly string[] PadKeys = { "7", "8", "9", "4", "5", "6", "1", "2", "3", "C", "0", "OK" };   // calculator layout

        static SmileKeypadDoor s_active;
        static LootActions s_player;
        static GUIStyle s_body, s_title, s_lcd, s_lcdText, s_key, s_keyOk, s_keyC, s_hint;

        Lootable _lootable;
        Vector3[] _closedPos;
        float _t;
        bool _unlocked;
        string _entry = "", _status = "";
        float _statusUntil, _closeAt = -1f;
        PlayerController _pc;
        bool _prevBlocked, _prevFrozen, _prevVisible;
        CursorLockMode _prevLock;

        public bool IsOpen => _unlocked;

        void Awake()
        {
            _lootable = GetComponent<Lootable>();
            _lootable.move = LootMove.Open;
            _lootable.infinite = true;
            _lootable.destroyWhenEmpty = false;
            _lootable.contents = new Lootable.Entry[0];
            int n = doorParts != null ? doorParts.Length : 0;
            _closedPos = new Vector3[n];
            for (int i = 0; i < n; i++) if (doorParts[i]) _closedPos[i] = doorParts[i].position;
        }

        void OnEnable() => LootActions.Performed += OnPerformed;

        void OnDisable()
        {
            LootActions.Performed -= OnPerformed;
            if (s_active == this) ClosePad();
        }

        /// <summary>Opens the door straight away (other scripts, cheats, saves).</summary>
        public void Unlock()
        {
            if (_unlocked) return;
            _unlocked = true;
            if (screen) screen.material.SetColor("_EmissiveColor", new Color(0.2f, 1f, 0.35f) * 60f);
            if (sound) sound.Play();
        }

        void OnPerformed(LootMove move)
        {
            if (move != LootMove.Open || _unlocked || s_active != null) return;
            if (!s_player) s_player = FindAnyObjectByType<LootActions>();
            if (s_player && IsNearestOpenTarget(s_player)) OpenPad();
        }

        // same rule LootActions uses to pick its target, so only the keypad Alex reached for reacts
        bool IsNearestOpenTarget(LootActions player)
        {
            Lootable best = null;
            float bestD = player.reach * player.reach;
            Vector3 p = player.transform.position;
            foreach (var l in Lootable.All)
            {
                if (!l.isActiveAndEnabled || l.move != LootMove.Open || l.IsEmpty) continue;
                float d = (l.transform.position - p).sqrMagnitude;
                if (d < bestD) { bestD = d; best = l; }
            }
            return best == _lootable;
        }

        void OpenPad()
        {
            s_active = this;
            _entry = ""; _status = ""; _closeAt = -1f;
            _pc = s_player ? s_player.GetComponent<PlayerController>() : FindAnyObjectByType<PlayerController>();
            if (_pc) { _prevBlocked = _pc.InputBlocked; _pc.InputBlocked = true; }
            _prevFrozen = ThirdPersonCamera.Frozen; ThirdPersonCamera.Frozen = true;
            _prevLock = Cursor.lockState; _prevVisible = Cursor.visible;
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
        }

        void ClosePad()
        {
            if (s_active != this) return;
            s_active = null;
            if (_pc) _pc.InputBlocked = _prevBlocked;
            ThirdPersonCamera.Frozen = _prevFrozen;
            Cursor.lockState = _prevLock; Cursor.visible = _prevVisible;
        }

        void Press(string k)
        {
            if (_unlocked) return;
            if (k == "C") { _entry = ""; _status = ""; return; }
            if (k == "OK") { Submit(); return; }
            if (_entry.Length < 8) _entry += k;
        }

        void Submit()
        {
            if (_entry == code)
            {
                _status = "ACCESS GRANTED";
                _closeAt = Time.unscaledTime + 0.9f;
                Unlock();
            }
            else
            {
                _status = "ACCESS DENIED";
                _statusUntil = Time.unscaledTime + 1.2f;
                _entry = "";
                PlayError();
            }
        }

        static AudioClip s_errorClip;
        static bool s_errorLoaded;

        /// <summary>Wrong code: the legendary retro-PC "nope" chime (original sound, Resources/SmileKeypad/Keypad_Error).</summary>
        void PlayError()
        {
            if (!s_errorLoaded) { s_errorLoaded = true; s_errorClip = Resources.Load<AudioClip>("SmileKeypad/Keypad_Error"); }
            if (!s_errorClip) return;
            var cam = Camera.main;
            AudioSource.PlayClipAtPoint(s_errorClip, cam ? cam.transform.position : transform.position, 0.8f);
        }

        void Update()
        {
            if (s_active == this)
            {
                var kb = Keyboard.current;
                if (kb != null)
                {
                    for (int d = 0; d < 10; d++)
                        if (kb[Digits[d]].wasPressedThisFrame || kb[Numpad[d]].wasPressedThisFrame) Press(d.ToString());
                    if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) Press("OK");
                    if (kb.backspaceKey.wasPressedThisFrame && _entry.Length > 0) _entry = _entry.Substring(0, _entry.Length - 1);
                    if (kb.escapeKey.wasPressedThisFrame) ClosePad();
                }
                if (_closeAt > 0f && Time.unscaledTime >= _closeAt) ClosePad();
            }

            if (_unlocked && _t < 1f)
            {
                _t = Mathf.MoveTowards(_t, 1f, Time.deltaTime / Mathf.Max(0.1f, openSeconds));
                float e = Mathf.SmoothStep(0f, 1f, _t);
                for (int i = 0; i < _closedPos.Length; i++)
                    if (doorParts[i]) doorParts[i].position = _closedPos[i] + openOffset * e;
            }
        }

        void OnGUI()
        {
            if (s_active != this) return;
            Styles();
            float s = Mathf.Clamp(Screen.height / 1080f, 0.6f, 2.5f);
            var old = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
            const float w = 300f, h = 440f;
            float x = (Screen.width / s - w) * 0.5f, y = (Screen.height / s - h) * 0.5f;

            GUI.Box(new Rect(x, y, w, h), GUIContent.none, s_body);
            GUI.Label(new Rect(x, y + 12, w, 22), title, s_title);
            GUI.Box(new Rect(x + 20, y + 40, w - 40, 64), GUIContent.none, s_lcd);
            bool showStatus = _status != "" && (_unlocked || Time.unscaledTime < _statusUntil);
            string shown = showStatus ? _status : (_entry.Length > 0 ? _entry : "- - - -");
            s_lcdText.normal.textColor = showStatus && !_unlocked ? new Color(1f, 0.35f, 0.3f) : new Color(0.55f, 1f, 0.6f);
            GUI.Label(new Rect(x + 24, y + 44, w - 48, 56), shown, s_lcdText);

            const float bw = 76f, bh = 62f, gx = 12f, gy = 12f;
            float bx0 = x + (w - (3 * bw + 2 * gx)) * 0.5f, by0 = y + 122f;
            for (int i = 0; i < PadKeys.Length; i++)
            {
                int r = i / 3, c = i % 3;
                var st = PadKeys[i] == "OK" ? s_keyOk : PadKeys[i] == "C" ? s_keyC : s_key;
                if (GUI.Button(new Rect(bx0 + c * (bw + gx), by0 + r * (bh + gy), bw, bh), PadKeys[i], st)) Press(PadKeys[i]);
            }
            GUI.Label(new Rect(x, y + h - 26, w, 20), "type or click the code  -  Esc = leave", s_hint);
            GUI.matrix = old;
        }

        static void Styles()
        {
            if (s_body != null) return;
            s_body = Flat(new Color(0.11f, 0.12f, 0.13f, 0.97f));
            s_title = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 15, fontStyle = FontStyle.Bold };
            s_title.normal.textColor = new Color(0.75f, 0.8f, 0.85f);
            s_lcd = Flat(new Color(0.05f, 0.13f, 0.08f, 1f));
            s_lcdText = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleRight, fontSize = 30, fontStyle = FontStyle.Bold, clipping = TextClipping.Clip };
            s_key = KeyStyle(new Color(0.78f, 0.79f, 0.8f), new Color(0.12f, 0.12f, 0.13f));
            s_keyOk = KeyStyle(new Color(0.25f, 0.62f, 0.32f), Color.white);
            s_keyC = KeyStyle(new Color(0.72f, 0.26f, 0.22f), Color.white);
            s_hint = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 11 };
            s_hint.normal.textColor = new Color(0.55f, 0.58f, 0.6f);
        }

        static GUIStyle Flat(Color c)
        {
            var st = new GUIStyle();
            st.normal.background = Tex(c);
            return st;
        }

        static GUIStyle KeyStyle(Color bg, Color fg)
        {
            var st = new GUIStyle(GUI.skin.button) { fontSize = 24, fontStyle = FontStyle.Bold };
            st.normal.background = Tex(bg); st.hover.background = Tex(bg * 1.12f); st.active.background = Tex(bg * 0.8f);
            st.normal.textColor = st.hover.textColor = st.active.textColor = fg;
            return st;
        }

        static Texture2D Tex(Color c)
        {
            var t = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            t.SetPixel(0, 0, c); t.Apply();
            return t;
        }
    }
}
