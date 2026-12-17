using SmileCharacter;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SmileFarm
{
    /// <summary>
    /// The secret platform elevator between the hangar and Adam's lab (built by CyberfarmLabElevator).
    /// * Parked at the top it is just another hangar floor tile: the railing (with the UP / DOWN buttons) is folded
    ///   down inside the platform and the power is off.
    /// * The ATM next to the hole is the keypad: Open [R] at it, type the PIN -> power on, the railing rises.
    ///   With power on, the ATM calls the platform up.
    /// * UP / DOWN buttons on the railing (Open [R]) move it, the lab wall button calls it down (always works, so
    ///   nobody gets stuck in the lab). A yellow beacon spins while it moves.
    /// * Parked at the top with nobody on it for a while, it powers off and hides again.
    /// Alex (CharacterController) is carried along; it stops if someone is standing underneath on the way down.
    /// </summary>
    [DefaultExecutionOrder(-100)]   // before PlayerController, so Alex rides the platform in the same frame
    public class SFElevator : MonoBehaviour
    {
        [Header("Platform")]
        public Transform platform;                          // moved up/down; its y = walkable top of the platform
        public Vector2 halfSize = new Vector2(2.95f, 2.95f); // half footprint (world x / z)
        public float topY, bottomY;                          // world heights of the platform top
        public float speed = 1.2f;                           // m/s (eased at both ends)

        [Header("Power")]
        public string pin = "0451";
        public bool powered;
        public float autoHideAfter = 45f;                    // seconds parked up top with nobody on it -> hides again

        [Header("Railing (folds into the platform while hidden)")]
        public Transform railing;
        public float railingDrop = 1.25f;
        public float railingSpeed = 1.1f;
        public Lootable[] railingButtons;                    // only usable while the railing is (nearly) up

        [Header("Beacon (spins while moving)")]
        public Transform beaconRotor;
        public Light beaconLight;
        public Renderer beaconLens;
        public Material lensOn, lensOff;
        public float beaconDegPerSec = 300f;

        [Header("Hangar hole guard (on while the platform is away)")]
        public Collider[] holeGuards;

        float _t = 1f;          // 0 = bottom, 1 = top
        int _target = 1;
        bool _moving, _beaconOn = true;
        float _railY;           // railing local y offset (0 = up, -railingDrop = hidden)
        float _idle;
        PlayerController _player;
        CharacterController _cc;
        LootActions _loot;

        // keypad UI
        bool _keypad;
        string _entry = "", _feedback = "";
        Color _feedbackColor = Color.white;
        float _closeAt = -1f;
        int _wrong;
        CursorLockMode _prevLock;
        bool _prevVisible;

        // HUD line
        string _msg;
        float _msgUntil;

        public bool AtTop => !_moving && _t >= 0.999f;
        public bool AtBottom => !_moving && _t <= 0.001f;
        public bool Moving => _moving;

        void Awake()
        {
            _t = 1f; _target = 1;
            if (platform) { var p = platform.position; p.y = topY; platform.position = p; }
            _railY = powered ? 0f : -railingDrop;
            ApplyRailing();
            SetBeacon(false);
        }

        // ================================================================ buttons
        public void Press(SFElevatorButton.Kind kind)
        {
            switch (kind)
            {
                case SFElevatorButton.Kind.Keypad:
                    if (powered) { Say(AtTop ? "Elevator online. It's right there, under your nose." : "Elevator called. Please stand clear of the hole."); Go(1); }
                    else OpenKeypad();
                    break;
                case SFElevatorButton.Kind.Up:
                    if (!powered) { Say("No power. The ATM upstairs wants a PIN."); return; }
                    if (_t >= 0.999f && !_moving) { Say("Already up. This is as high as it goes."); return; }
                    Go(1);
                    break;
                case SFElevatorButton.Kind.Down:
                    if (!powered) { Say("No power. The ATM upstairs wants a PIN."); return; }
                    if (_t <= 0.001f && !_moving) { Say("Already down. Any lower and you're in the Garden."); return; }
                    Go(0);
                    break;
                case SFElevatorButton.Kind.Call:
                    if (_t <= 0.001f && !_moving) { Say("The platform is already here."); return; }
                    Say("Elevator called.");
                    Go(0);
                    break;
            }
        }

        void Go(int target)
        {
            _target = target;
            if (Mathf.Abs(_t - target) > 0.0005f) _moving = true;
        }

        // ================================================================ update
        void Update()
        {
            if (!platform) return;
            float dt = Time.deltaTime;
            KeypadInput();

            // railing: up while powered or away from the top, folded when parked hidden at the top
            float railTarget = (powered || _moving || _t < 0.999f) ? 0f : -railingDrop;
            if (!Mathf.Approximately(_railY, railTarget))
            {
                _railY = Mathf.MoveTowards(_railY, railTarget, railingSpeed * dt);
                ApplyRailing();
            }

            if (_moving)
            {
                // leaving the top: wait until the railing is all the way up
                if (_t >= 0.999f && _railY < -0.01f) { SetBeacon(true); SpinBeacon(dt); return; }
                float dist = Mathf.Max(0.1f, Mathf.Abs(topY - bottomY));
                float dir = Mathf.Sign(_target - _t);
                if (dir < 0f && SomeoneUnderneath()) { Say("Safety stop: someone is under the platform!"); _target = 1; dir = 1f; }
                float oldY = platform.position.y;
                _t = Mathf.Clamp01(_t + dir * speed / dist * 1.25f * dt);
                if ((dir > 0f && _t >= _target) || (dir < 0f && _t <= _target)) { _t = _target; _moving = false; }
                float s = _t * _t * (3f - 2f * _t);   // ease in/out
                float newY = Mathf.Lerp(bottomY, topY, s);
                var delta = new Vector3(0f, newY - oldY, 0f);
                if (delta.y > 0f) { Carry(delta); MovePlatform(newY); }
                else { MovePlatform(newY); Carry(delta); }
                SetBeacon(_moving);
            }
            else SetBeacon(false);
            if (_beaconOn) SpinBeacon(dt);

            if (holeGuards != null)
            {
                bool guard = platform.position.y < topY - 1.0f;
                foreach (var g in holeGuards) if (g && g.enabled != guard) g.enabled = guard;
            }

            // parked up top, powered, nobody on it -> hide again
            if (powered && AtTop && !_keypad && !OnPlatform())
            {
                _idle += dt;
                if (autoHideAfter > 0f && _idle > autoHideAfter) { powered = false; _idle = 0f; }
            }
            else _idle = 0f;
        }

        void MovePlatform(float y)
        {
            var p = platform.position; p.y = y; platform.position = p;
            Physics.SyncTransforms();
        }

        void ApplyRailing()
        {
            if (!railing) return;
            var lp = railing.localPosition; lp.y = _railY; railing.localPosition = lp;
            bool usable = _railY > -0.2f;
            if (railingButtons != null) foreach (var b in railingButtons) if (b && b.enabled != usable) b.enabled = usable;
        }

        void SetBeacon(bool on)
        {
            if (on == _beaconOn) return;
            _beaconOn = on;
            if (beaconLight) beaconLight.enabled = on;
            if (beaconLens) beaconLens.sharedMaterial = on ? lensOn : lensOff;
        }

        void SpinBeacon(float dt)
        {
            if (beaconRotor) beaconRotor.Rotate(0f, beaconDegPerSec * dt, 0f, Space.World);
        }

        // ================================================================ Alex
        bool FindPlayer()
        {
            if (!_player) { _player = FindAnyObjectByType<PlayerController>(); _cc = _player ? _player.GetComponent<CharacterController>() : null; }
            if (!_loot) _loot = FindAnyObjectByType<LootActions>();
            return _player && _cc && _cc.enabled;
        }

        bool InsideFootprint(Vector3 p, float margin)
        {
            var c = platform.position;
            return Mathf.Abs(p.x - c.x) <= halfSize.x + margin && Mathf.Abs(p.z - c.z) <= halfSize.y + margin;
        }

        bool OnPlatform()
        {
            if (!FindPlayer()) return false;
            var feet = _cc.bounds.min;
            float dy = feet.y - platform.position.y;
            return InsideFootprint(feet, 0.1f) && dy > -0.4f && dy < 0.9f;
        }

        bool SomeoneUnderneath()
        {
            if (!FindPlayer()) return false;
            var b = _cc.bounds;
            float top = platform.position.y - 0.4f;   // underside of the platform
            return InsideFootprint(b.center, -0.05f) && b.max.y > top - 0.15f && b.min.y < top;
        }

        void Carry(Vector3 delta)
        {
            if (OnPlatform()) _cc.Move(delta);
        }

        // ================================================================ keypad (the ATM)
        void OpenKeypad()
        {
            if (!FindPlayer()) return;
            _keypad = true; _entry = ""; _feedback = "ENTER PIN"; _feedbackColor = new Color(0.3f, 0.95f, 1f); _closeAt = -1f;
            _player.InputBlocked = true;
            ThirdPersonCamera.Frozen = true;
            _prevLock = Cursor.lockState; _prevVisible = Cursor.visible;
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
        }

        void CloseKeypad()
        {
            _keypad = false;
            if (_player) _player.InputBlocked = false;
            ThirdPersonCamera.Frozen = false;
            Cursor.lockState = _prevLock; Cursor.visible = _prevVisible;
        }

        void KeypadInput()
        {
            if (!_keypad) return;
            if (_closeAt > 0f)
            {
                if (Time.unscaledTime >= _closeAt) { CloseKeypad(); if (powered) Go(1); }
                return;
            }
            var kb = Keyboard.current;
            if (kb == null) return;
            if (kb.escapeKey.wasPressedThisFrame) { CloseKeypad(); return; }
            for (int d = 0; d <= 9; d++)
                if (kb[DigitKeys[d]].wasPressedThisFrame || kb[NumpadKeys[d]].wasPressedThisFrame) Digit((char)('0' + d));
            if (kb.backspaceKey.wasPressedThisFrame && _entry.Length > 0) _entry = _entry.Substring(0, _entry.Length - 1);
            if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) Submit();
        }

        static readonly Key[] DigitKeys = { Key.Digit0, Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9 };
        static readonly Key[] NumpadKeys = { Key.Numpad0, Key.Numpad1, Key.Numpad2, Key.Numpad3, Key.Numpad4, Key.Numpad5, Key.Numpad6, Key.Numpad7, Key.Numpad8, Key.Numpad9 };

        void Digit(char c)
        {
            if (_closeAt > 0f) return;
            if (_entry.Length < 8) _entry += c;
            _feedback = "ENTER PIN"; _feedbackColor = new Color(0.3f, 0.95f, 1f);
        }

        static readonly string[] WrongLines =
        {
            "WRONG PIN. Adam has been notified.",
            "INSUFFICIENT FUNDS (of correct digits).",
            "Nope. Try the scientist's favourite number.",
            "PIN rejected. The ATM is judging you.",
        };

        void Submit()
        {
            if (_entry == pin)
            {
                powered = true;
                _feedback = "ACCESS GRANTED - ELEVATOR POWER ON"; _feedbackColor = new Color(0.3f, 1f, 0.45f);
                _closeAt = Time.unscaledTime + 1.3f;
                Say("Something hums under the hangar floor...");
            }
            else
            {
                _feedback = WrongLines[_wrong++ % WrongLines.Length]; _feedbackColor = new Color(1f, 0.25f, 0.55f);
                _entry = "";
            }
        }

        void Say(string m) { _msg = m; _msgUntil = Time.unscaledTime + 3.5f; }

        void OnDisable()
        {
            if (_keypad) CloseKeypad();
        }

        // ================================================================ HUD
        static Texture2D _bg, _btn, _btnHover, _screen;
        static GUIStyle _sBtn, _sScreen, _sLabel, _sTitle, _sPrompt;

        static Texture2D Tex(Color c) { var t = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave }; t.SetPixel(0, 0, c); t.Apply(); return t; }

        static void Styles()
        {
            if (_sBtn != null && _bg) return;
            _bg = Tex(new Color(0.03f, 0.02f, 0.07f, 0.94f));
            _btn = Tex(new Color(0.08f, 0.05f, 0.16f, 1f));
            _btnHover = Tex(new Color(0.55f, 0.05f, 0.45f, 1f));
            _screen = Tex(new Color(0f, 0.08f, 0.1f, 1f));
            _sBtn = new GUIStyle(GUI.skin.button) { fontSize = 26, fontStyle = FontStyle.Bold };
            _sBtn.normal.background = _btn; _sBtn.hover.background = _btnHover; _sBtn.active.background = _btnHover;
            _sBtn.normal.textColor = new Color(0.3f, 0.95f, 1f); _sBtn.hover.textColor = Color.white; _sBtn.active.textColor = Color.white;
            _sScreen = new GUIStyle(GUI.skin.label) { fontSize = 34, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            _sScreen.normal.background = _screen; _sScreen.normal.textColor = new Color(0.3f, 1f, 0.6f);
            _sLabel = new GUIStyle(GUI.skin.label) { fontSize = 16, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            _sTitle = new GUIStyle(GUI.skin.label) { fontSize = 18, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            _sTitle.normal.textColor = new Color(1f, 0.2f, 0.75f);
            _sPrompt = new GUIStyle(GUI.skin.label) { fontSize = 22, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        }

        void OnGUI()
        {
            Styles();
            float sc = Screen.height / 1080f;
            var old = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(sc, sc, 1f));
            float W = Screen.width / sc, H = 1080f;

            if (_keypad) DrawKeypad(W, H);
            else DrawPrompt(W, H);

            if (_msg != null && Time.unscaledTime < _msgUntil)
            {
                var r = new Rect(W * 0.5f - 450f, H - 210f, 900f, 40f);
                Shadowed(r, _msg, _sPrompt, new Color(1f, 0.85f, 0.2f));
            }
            GUI.matrix = old;
        }

        static void Shadowed(Rect r, string text, GUIStyle st, Color c)
        {
            var o = st.normal.textColor;
            st.normal.textColor = new Color(0f, 0f, 0f, 0.8f); GUI.Label(new Rect(r.x + 2, r.y + 2, r.width, r.height), text, st);
            st.normal.textColor = c; GUI.Label(r, text, st);
            st.normal.textColor = o;
        }

        void DrawPrompt(float W, float H)
        {
            if (!FindPlayer() || !_loot || _player.IsBusy) return;
            var btn = SFElevatorButton.NearestFor(_loot);
            if (!btn || btn.elevator != this) return;
            string what = btn.kind switch
            {
                SFElevatorButton.Kind.Up => powered ? "Elevator UP" : "Elevator UP (no power)",
                SFElevatorButton.Kind.Down => powered ? "Elevator DOWN" : "Elevator DOWN (no power)",
                SFElevatorButton.Kind.Call => "Call elevator",
                _ => powered ? "ATM: call elevator" : "ATM: enter PIN",
            };
            Shadowed(new Rect(W * 0.5f - 300f, H - 160f, 600f, 36f), "[R]  " + what, _sPrompt, new Color(0.3f, 0.95f, 1f));
        }

        void DrawKeypad(float W, float H)
        {
            const float pw = 380f, ph = 560f;
            var panel = new Rect(W * 0.5f - pw * 0.5f, H * 0.5f - ph * 0.5f, pw, ph);
            GUI.DrawTexture(panel, _bg);
            GUI.DrawTexture(new Rect(panel.x, panel.y, pw, 3f), Tex2(new Color(0.3f, 0.95f, 1f)));
            GUI.DrawTexture(new Rect(panel.x, panel.yMax - 3f, pw, 3f), Tex2(new Color(1f, 0.2f, 0.75f)));
            GUI.Label(new Rect(panel.x, panel.y + 10f, pw, 28f), "ADAMCORP CASH & SECRETS", _sTitle);

            string stars = _entry.Length == 0 ? "_ _ _ _" : new string('*', _entry.Length);
            GUI.Label(new Rect(panel.x + 30f, panel.y + 48f, pw - 60f, 64f), stars, _sScreen);
            _sLabel.normal.textColor = _feedbackColor;
            GUI.Label(new Rect(panel.x + 20f, panel.y + 116f, pw - 40f, 44f), _feedback, _sLabel);

            string[] keys = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "C", "0", "OK" };
            float bw = 96f, bh = 72f, gap = 14f;
            float gx = panel.x + (pw - (3 * bw + 2 * gap)) * 0.5f, gy = panel.y + 170f;
            for (int i = 0; i < keys.Length; i++)
            {
                var r = new Rect(gx + (i % 3) * (bw + gap), gy + (i / 3) * (bh + gap), bw, bh);
                if (GUI.Button(r, keys[i], _sBtn) && _closeAt < 0f)
                {
                    if (keys[i] == "C") _entry = "";
                    else if (keys[i] == "OK") Submit();
                    else Digit(keys[i][0]);
                }
            }
            _sLabel.normal.textColor = new Color(0.6f, 0.6f, 0.75f);
            GUI.Label(new Rect(panel.x, panel.yMax - 40f, pw, 30f), "digits / Enter / Backspace  -  Esc to leave", _sLabel);
        }

        static readonly System.Collections.Generic.Dictionary<Color, Texture2D> _tex = new();
        static Texture2D Tex2(Color c)
        {
            if (!_tex.TryGetValue(c, out var t) || !t) _tex[c] = t = Tex(c);
            return t;
        }
    }
}
