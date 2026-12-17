using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace SmileSurvival.Options
{
    /// <summary>
    /// Rebindable keyboard + mouse actions. Every gameplay script asks SmileInput instead of reading keys directly,
    /// so the Controls tab can remap anything. Two slots per action (primary / secondary), stored in PlayerPrefs.
    /// Codes: >= 0 is a UnityEngine.InputSystem.Key, -1..-5 are mouse buttons (left, right, middle, back, forward), None = unbound.
    /// </summary>
    public static class SmileInput
    {
        public const int None = int.MinValue;
        public const int MouseLeft = -1, MouseRight = -2, MouseMiddle = -3, MouseBack = -4, MouseForward = -5;

        public class Action
        {
            public string id, label, group, desc;
            public int def0, def1;
            public int[] codes = new int[2];
        }

        static readonly List<Action> actions = new List<Action>();
        static readonly Dictionary<string, Action> byId = new Dictionary<string, Action>();
        public static IReadOnlyList<Action> Actions { get { Init(); return actions; } }

        /// <summary>While true (menu open, rebinding), gameplay sees no input at all.</summary>
        public static bool Blocked;

        static bool inited;
        static void A(string group, string id, string label, int k0, int k1 = None, string desc = null)
        {
            var a = new Action { id = id, label = label, group = group, def0 = k0, def1 = k1, desc = desc ?? label };
            a.codes[0] = k0; a.codes[1] = k1;
            actions.Add(a); byId[id] = a;
        }
        static int K(Key k) => (int)k;

        static void Init()
        {
            if (inited) return; inited = true;
            const string mv = "MOVEMENT", ac = "ACTIONS", it = "INTERACTION", mn = "MENUS", hb = "HOTBAR", sy = "SYSTEM";
            A(mv, "move_forward", "Move forward", K(Key.W), K(Key.UpArrow));
            A(mv, "move_back", "Move back", K(Key.S), K(Key.DownArrow));
            A(mv, "move_left", "Strafe left", K(Key.A), K(Key.LeftArrow));
            A(mv, "move_right", "Strafe right", K(Key.D), K(Key.RightArrow));
            A(mv, "sprint", "Sprint", K(Key.LeftShift), None, "Run fast. Hold or toggle - see Sprint mode below.");
            A(mv, "walk_hold", "Walk (hold)", K(Key.LeftAlt));
            A(mv, "walk_toggle", "Walk (toggle)", K(Key.CapsLock));
            A(mv, "jump", "Jump / climb", K(Key.Space));
            A(mv, "crouch", "Crouch", K(Key.C), K(Key.LeftCtrl), "Sneak. Hold or toggle - see Crouch mode below.");
            A(ac, "attack", "Attack / swing", MouseLeft);
            A(ac, "free_look", "Aim camera / face camera", MouseRight, None, "Hold to orbit the camera and turn Alex towards it.");
            A(ac, "emote_wheel", "Emote wheel", MouseMiddle);
            A(ac, "rest", "Rest / sleep", K(Key.Z));
            A(ac, "flashlight", "Flashlight on/off", K(Key.Y), None, "Needs a flashlight in your backpack.");
            A(it, "pickup", "Pick up", K(Key.E));
            A(it, "search", "Search", K(Key.F));
            A(it, "open", "Open", K(Key.R));
            A(it, "gather", "Gather", K(Key.G));
            A(it, "drink", "Drink from source", K(Key.H));
            A(it, "eat", "Eat / forage", K(Key.J));
            A(it, "trade", "Trade with nearby trader", K(Key.T));
            A(mn, "inventory", "Inventory", K(Key.Tab), K(Key.I));
            A(mn, "character", "Character & skills", K(Key.K));
            A(mn, "body", "Body condition", K(Key.V));
            A(mn, "crafting", "Crafting", K(Key.B));
            A(mn, "journal", "Quest journal", K(Key.L));
            A(mn, "map", "World map", K(Key.M));
            A(mn, "rotate_item", "Rotate dragged item", K(Key.R));
            A(mn, "build_rotate", "Rotate building piece", K(Key.R));
            for (int i = 1; i <= 9; i++) A(hb, "hotbar_" + i, "Hotbar slot " + i, K(Key.Digit1 + i - 1));
            A(sy, "quicksave", "Quicksave", K(Key.F5));
            A(sy, "quickload", "Quickload", K(Key.F9));
            A(sy, "screenshot", "Screenshot", K(Key.F12), None, "Saves a PNG next to your save files.");
            Load();
        }

        // ------------------------------------------------------------------ queries
        static ButtonControl Control(int code)
        {
            if (code == None) return null;
            if (code >= 0) { var kb = Keyboard.current; if (kb == null) return null; return (Key)code == Key.None ? null : kb[(Key)code]; }
            var m = Mouse.current; if (m == null) return null;
            switch (code)
            {
                case MouseLeft: return m.leftButton;
                case MouseRight: return m.rightButton;
                case MouseMiddle: return m.middleButton;
                case MouseBack: return m.backButton;
                case MouseForward: return m.forwardButton;
            }
            return null;
        }

        static Action Get(string id) { Init(); byId.TryGetValue(id, out var a); return a; }

        public static bool Held(string id) { if (Blocked) return false; var a = Get(id); if (a == null) return false; return Is(a.codes[0], 0) || Is(a.codes[1], 0); }
        public static bool Down(string id) { if (Blocked) return false; var a = Get(id); if (a == null) return false; return Is(a.codes[0], 1) || Is(a.codes[1], 1); }
        public static bool Up(string id) { var a = Get(id); if (a == null) return false; return Is(a.codes[0], 2) || Is(a.codes[1], 2); }
        static bool Is(int code, int mode)
        {
            var c = Control(code); if (c == null) return false;
            return mode == 0 ? c.isPressed : mode == 1 ? c.wasPressedThisFrame : c.wasReleasedThisFrame;
        }

        // sprint / crouch hold-or-toggle helpers (mode from the Controls tab)
        static bool sprintLatched;
        public static bool SprintActive(bool moving)
        {
            if (GameOptions.Get("ctl_sprint_mode") < 0.5f) return Held("sprint");
            if (Down("sprint")) sprintLatched = !sprintLatched;
            if (!moving) sprintLatched = false;
            return sprintLatched;
        }
        public static bool CrouchToggleMode => GameOptions.Get("ctl_crouch_mode") < 0.5f;

        // ------------------------------------------------------------------ rebinding
        public static int GetCode(string id, int slot) => Get(id)?.codes[slot] ?? None;
        public static void SetCode(string id, int slot, int code)
        {
            var a = Get(id); if (a == null) return;
            a.codes[slot] = code; Save();
        }
        public static void ResetAll() { Init(); foreach (var a in actions) { a.codes[0] = a.def0; a.codes[1] = a.def1; } Save(); }

        /// <summary>Other actions already using this code (for the "also used by" warning). Context keys like R are allowed to share.</summary>
        public static List<Action> Conflicts(string id, int code)
        {
            var list = new List<Action>(); if (code == None) return list;
            foreach (var a in Actions) if (a.id != id && (a.codes[0] == code || a.codes[1] == code)) list.Add(a);
            return list;
        }

        /// <summary>The key or mouse button pressed this frame, or None. Escape is reported as Key.Escape (callers treat it as cancel).</summary>
        public static int PollPressed()
        {
            var kb = Keyboard.current;
            if (kb != null) foreach (var k in kb.allKeys) if (k != null && k.wasPressedThisFrame) return (int)k.keyCode;
            var m = Mouse.current;
            if (m != null)
            {
                if (m.leftButton.wasPressedThisFrame) return MouseLeft;
                if (m.rightButton.wasPressedThisFrame) return MouseRight;
                if (m.middleButton.wasPressedThisFrame) return MouseMiddle;
                if (m.backButton.wasPressedThisFrame) return MouseBack;
                if (m.forwardButton.wasPressedThisFrame) return MouseForward;
            }
            return None;
        }

        public static string Name(int code)
        {
            if (code == None) return "—";
            switch (code)
            {
                case MouseLeft: return "LMB";
                case MouseRight: return "RMB";
                case MouseMiddle: return "MMB";
                case MouseBack: return "MOUSE 4";
                case MouseForward: return "MOUSE 5";
            }
            var k = (Key)code;
            switch (k)
            {
                case Key.LeftShift: return "L-SHIFT";
                case Key.RightShift: return "R-SHIFT";
                case Key.LeftCtrl: return "L-CTRL";
                case Key.RightCtrl: return "R-CTRL";
                case Key.LeftAlt: return "L-ALT";
                case Key.RightAlt: return "R-ALT";
                case Key.UpArrow: return "UP";
                case Key.DownArrow: return "DOWN";
                case Key.LeftArrow: return "LEFT";
                case Key.RightArrow: return "RIGHT";
                case Key.CapsLock: return "CAPS";
                case Key.Space: return "SPACE";
                case Key.Backquote: return "`";
            }
            var s = k.ToString();
            if (s.StartsWith("Digit")) return s.Substring(5);
            if (s.StartsWith("Numpad")) return "NUM " + s.Substring(6);
            return s.ToUpperInvariant();
        }

        public static string Display(string id)
        {
            var a = Get(id); if (a == null) return "?";
            return a.codes[1] == None ? Name(a.codes[0]) : Name(a.codes[0]) + " / " + Name(a.codes[1]);
        }

        static void Save()
        {
            foreach (var a in actions) { PlayerPrefs.SetInt("smile.in." + a.id + ".0", a.codes[0]); PlayerPrefs.SetInt("smile.in." + a.id + ".1", a.codes[1]); }
            PlayerPrefs.Save();
        }
        static void Load()
        {
            foreach (var a in actions)
            {
                a.codes[0] = PlayerPrefs.GetInt("smile.in." + a.id + ".0", a.def0);
                a.codes[1] = PlayerPrefs.GetInt("smile.in." + a.id + ".1", a.def1);
            }
        }
    }
}
