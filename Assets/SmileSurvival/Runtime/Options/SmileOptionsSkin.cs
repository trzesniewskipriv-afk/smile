using UnityEngine;

namespace SmileSurvival.Options
{
    /// <summary>
    /// Sprites for the options menu, taken from the SharpUI GUI pack and converted to neutral grey
    /// (Tools > Smile Survival > Build Options Menu Skin) so they tint cleanly into the cyberpunk palette.
    /// Any missing sprite falls back to the procedural Neon shapes.
    /// </summary>
    public class SmileOptionsSkin : ScriptableObject
    {
        public Sprite button, track, fill, handle, handleGlow, arrow, divider, checkbox, checkmark, toastLine,
                      tab, tabSelected, infoBox, header, row, rowSelected, barFrame, barFill, marker, iconSettings, iconClose;
        [Tooltip("True when the SharpUI page_arrow sprite points to the right.")] public bool arrowPointsRight = true;

        static SmileOptionsSkin _i;
        public static SmileOptionsSkin I
        {
            get
            {
                if (_i) return _i;
                _i = Resources.Load<SmileOptionsSkin>("SmileSurvival/OptionsSkin");
                if (!_i) _i = CreateInstance<SmileOptionsSkin>();
                return _i;
            }
        }
    }
}
