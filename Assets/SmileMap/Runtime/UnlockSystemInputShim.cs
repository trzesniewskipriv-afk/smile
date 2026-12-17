using UnityEngine;
using UnityEngine.InputSystem;

// Lives in the Unlock System pack's own namespace on purpose: inside `namespace UnlockSystem` the name `Input`
// now finds this class before UnityEngine.Input, so the pack's old-style input calls run on the new Input System
// without touching the pack's scripts. (Same trick as the Devion Games shim.)
namespace UnlockSystem
{
    /// <summary>New-Input-System stand-in for the few UnityEngine.Input calls the Unlock System pack makes.</summary>
    public static class Input
    {
        const float MouseScale = 0.05f; // pixels per frame -> roughly the old "Mouse X/Y" axis feel

        public static float GetAxis(string axis)
        {
            var kb = Keyboard.current;
            var mouse = Mouse.current;
            switch (axis)
            {
                case "Mouse X": return mouse != null ? mouse.delta.ReadValue().x * MouseScale : 0f;
                case "Mouse Y": return mouse != null ? mouse.delta.ReadValue().y * MouseScale : 0f;
                case "Horizontal":
                    if (kb == null) return 0f;
                    return (kb.dKey.isPressed || kb.rightArrowKey.isPressed ? 1f : 0f) - (kb.aKey.isPressed || kb.leftArrowKey.isPressed ? 1f : 0f);
                case "Vertical":
                    if (kb == null) return 0f;
                    return (kb.wKey.isPressed || kb.upArrowKey.isPressed ? 1f : 0f) - (kb.sKey.isPressed || kb.downArrowKey.isPressed ? 1f : 0f);
                default: return 0f;
            }
        }

        public static bool GetButtonDown(string button)
        {
            var kb = Keyboard.current;
            return button == "Jump" && kb != null && kb.spaceKey.wasPressedThisFrame;
        }

        public static bool GetKey(KeyCode code) { var c = Find(code); return c != null && c.isPressed; }
        public static bool GetKeyDown(KeyCode code) { var c = Find(code); return c != null && c.wasPressedThisFrame; }
        public static bool GetKeyUp(KeyCode code) { var c = Find(code); return c != null && c.wasReleasedThisFrame; }

        // KeyCode -> Input System control. Mouse buttons and letters/digits/F-keys cover everything the pack binds.
        static UnityEngine.InputSystem.Controls.ButtonControl Find(KeyCode code)
        {
            var mouse = Mouse.current;
            switch (code)
            {
                case KeyCode.Mouse0: return mouse?.leftButton;
                case KeyCode.Mouse1: return mouse?.rightButton;
                case KeyCode.Mouse2: return mouse?.middleButton;
            }
            var kb = Keyboard.current;
            if (kb == null) return null;
            if (code >= KeyCode.A && code <= KeyCode.Z) return kb[Key.A + (code - KeyCode.A)];
            if (code == KeyCode.Alpha0) return kb.digit0Key;   // Key.Digit0 sits after Digit9 in the enum
            if (code >= KeyCode.Alpha1 && code <= KeyCode.Alpha9) return kb[Key.Digit1 + (code - KeyCode.Alpha1)];
            if (code >= KeyCode.F1 && code <= KeyCode.F12) return kb[Key.F1 + (code - KeyCode.F1)];
            switch (code)
            {
                case KeyCode.Escape: return kb.escapeKey;
                case KeyCode.Space: return kb.spaceKey;
                case KeyCode.Return: return kb.enterKey;
                case KeyCode.Tab: return kb.tabKey;
                case KeyCode.LeftShift: return kb.leftShiftKey;
                case KeyCode.RightShift: return kb.rightShiftKey;
                case KeyCode.LeftControl: return kb.leftCtrlKey;
                case KeyCode.LeftAlt: return kb.leftAltKey;
                default: return null;
            }
        }
    }
}
