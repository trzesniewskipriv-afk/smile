using System.Collections.Generic;
using UnityEngine;

namespace SmileSurvival
{
    /// <summary>
    /// One-time contextual tips (ported from NorthKit's HintSystem). Each key shows once per profile;
    /// "Reset hints" in GAME > SETTINGS brings them back. Shown as a cyan TIP card above the hotbar.
    /// </summary>
    public static class Hints
    {
        const string Pref = "smile.hints.seen";
        static HashSet<string> seen;
        static int enabledCache = -1;   // PlayerPrefs is read once; Show() is called every frame in some places (trader, climbing)
        public static bool Enabled
        {
            get { if (enabledCache < 0) enabledCache = PlayerPrefs.GetInt("smile.hints.on", 1); return enabledCache == 1; }
            set { enabledCache = value ? 1 : 0; PlayerPrefs.SetInt("smile.hints.on", enabledCache); }
        }

        static HashSet<string> Seen
        {
            get
            {
                if (seen == null) seen = new HashSet<string>(PlayerPrefs.GetString(Pref, "").Split('|'));
                return seen;
            }
        }

        public static void Show(string key, string text)
        {
            if (string.IsNullOrEmpty(key) || Seen.Contains(key) || !Enabled) return;
            var ui = UI.SurvivalUI.Instance; if (ui == null) return;
            Seen.Add(key); PlayerPrefs.SetString(Pref, string.Join("|", Seen));
            ui.ShowHint(text);
        }

        public static void ResetAll() { seen = new HashSet<string>(); PlayerPrefs.DeleteKey(Pref); }
    }
}
