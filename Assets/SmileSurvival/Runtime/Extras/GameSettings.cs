using UnityEngine;
using UnityEngine.UI;

namespace SmileSurvival
{
    /// <summary>
    /// The old 3-option settings API, kept so existing callers still work. It is now a thin proxy over the
    /// full options system (SmileSurvival.Options.GameOptions - Esc menu > Settings).
    /// </summary>
    public static class GameSettings
    {
        public static float Volume
        {
            get => Options.GameOptions.Get("aud_master");
            set => Options.GameOptions.Set("aud_master", Mathf.Clamp01(value));
        }
        /// <summary>Camera degrees per mouse count (0.15 = default).</summary>
        public static float Sensitivity
        {
            get => 0.15f * Options.GameOptions.Get("mouse_sens");
            set => Options.GameOptions.Set("mouse_sens", value / 0.15f);
        }
        public static float UiScale
        {
            get => Options.GameOptions.Get("ui_scale");
            set => Options.GameOptions.Set("ui_scale", value);
        }

        /// <summary>Applies the interface size to the survival UI canvases (audio and camera are handled by OptionsRuntime).</summary>
        public static void Apply()
        {
            var ui = UI.SurvivalUI.Instance;
            if (ui) foreach (var sc in ui.GetComponentsInChildren<CanvasScaler>(true)) sc.referenceResolution = new Vector2(1920, 1080) / Mathf.Max(0.5f, UiScale);
        }
    }
}
