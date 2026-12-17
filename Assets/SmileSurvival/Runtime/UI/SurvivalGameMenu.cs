using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace SmileSurvival.UI
{
    /// <summary>GAME tab (Esc): save slots with thumbnails, load, delete, new game, autosave settings, quit. Pauses the world.</summary>
    public partial class SurvivalUI
    {
        readonly List<Texture2D> slotThumbs = new List<Texture2D>();
        string confirmAction;      // two-click confirmation ("load:slot2", "new", "delete:slot1", "save:slot3")
        float confirmUntil;

        bool Confirm(string key, string what)
        {
            if (confirmAction == key && Time.unscaledTime < confirmUntil) { confirmAction = null; return true; }
            confirmAction = key; confirmUntil = Time.unscaledTime + 3f;
            Toast($"Click again to {what}");
            return false;
        }

        void BuildGameTab()
        {
            foreach (var t in slotThumbs) if (t) Destroy(t);
            slotThumbs.Clear();
            var save = SaveSystem.Instance;
            UIB.Horizontal(content, 16, null, TextAnchor.UpperLeft, false);
            content.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = true;

            // ---------------- slots
            var left = Section(content, "SAVE & LOAD", -1, 1);
            var lb = Body(left);
            if (save == null) { Line(lb, "No SaveSystem in the scene. Run Tools > Smile Survival > Setup.", 20, Pal.Bad, 40); return; }
            var sc = UIB.Scroll(lb, "Scroll", out _); sc.parent.parent.GetComponent<RectTransform>().Stretch();
            UIB.Vertical(sc, 8, new RectOffset(2, 10, 2, 8));
            if (!save.persistenceEnabled)
                Line(sc, "<color=#FFB060>SAVING IS OFF - development mode.</color> Every Play starts a fresh game: no autosave, no continue, F5/F9 disabled.\nTurn it on with Tools > Smile Survival > Save Persistence (or the SaveSystem component on \"Survival System\").", 18, Pal.Parchment, 76);
            var slots = new List<string> { SaveSystem.AutoSlot, SaveSystem.QuickSlot };
            slots.AddRange(SaveSystem.ManualSlots);
            bool dead = stats && stats.dead;
            foreach (var slot in slots)
            {
                var info = SaveSystem.Info(slot);
                if (info.thumbnail) slotThumbs.Add(info.thumbnail);
                var row = UIB.Img(sc, slot, UISkin.I.rounded, Neon.Map(new Color(0.08f, 0.06f, 0.05f, 0.6f)), true, 5f); row.Size(-1, 128);
                var thumbBg = UIB.Img(row.transform, "ThumbBg", UISkin.I.slotFill ?? UISkin.I.rounded, Neon.Map(new Color(0.35f, 0.28f, 0.22f)), true, 4f);
                thumbBg.rectTransform.Place(new Vector2(0, 0.5f), new Vector2(0, 0.5f), new Vector2(10, 0), new Vector2(196, 112));
                var raw = UIB.Rect("Thumb", thumbBg.transform).Stretch(4, 4, 4, 4).gameObject.AddComponent<RawImage>();
                raw.texture = info.thumbnail; raw.color = info.thumbnail ? Color.white : Neon.Map(new Color(0, 0, 0, 0.5f)); raw.raycastTarget = false;
                if (!info.thumbnail) { var e = UIB.Text(thumbBg.transform, "E", info.exists ? "NO PICTURE" : "EMPTY", 18, Pal.Dim, TextAlignmentOptions.Center, true); e.rectTransform.Stretch(); }

                var title = UIB.Text(row.transform, "T", SaveSystem.SlotTitle(slot).ToUpper(), 26, slot == SaveSystem.AutoSlot ? Pal.Warn : Pal.Brass, TextAlignmentOptions.TopLeft, true);
                title.rectTransform.Place(new Vector2(0, 1), new Vector2(0, 1), new Vector2(222, -8), new Vector2(420, 32));
                var desc = UIB.Text(row.transform, "D", info.exists
                    ? $"{info.label}\n<color=#{Pal.Hex(Pal.Dim)}>Saved {info.savedAt}   ·   played {FormatTime(info.playSeconds)}</color>"
                    : $"<color=#{Pal.Hex(Pal.Dim)}>{(slot == SaveSystem.AutoSlot ? "Written automatically and when you quit." : slot == SaveSystem.QuickSlot ? "F5 quicksave  ·  F9 quickload" : "Empty slot")}</color>",
                    17, Pal.Parchment, TextAlignmentOptions.TopLeft);
                desc.rectTransform.Place(new Vector2(0, 1), new Vector2(0, 1), new Vector2(222, -42), new Vector2(520, 70));

                var btns = UIB.Rect("Btns", row.transform).Place(new Vector2(1, 0.5f), new Vector2(1, 0.5f), new Vector2(-12, 0), new Vector2(380, 48));
                UIB.Horizontal(btns, 8, null, TextAnchor.MiddleRight, false);
                var s = slot;
                if (save.persistenceEnabled && slot != SaveSystem.AutoSlot && !dead)
                {
                    var sb = UIB.Button(btns, "SAVE", () => { if (!info.exists || Confirm("save:" + s, "overwrite " + SaveSystem.SlotTitle(s))) { Time.timeScale = 1f; save.Save(s); StartCoroutine(RebuildSoon()); } }, 20); sb.Size(116, 46);
                }
                if (save.persistenceEnabled && info.exists)
                {
                    var lb2 = UIB.Button(btns, "LOAD", () => { if (Confirm("load:" + s, "load " + SaveSystem.SlotTitle(s) + " (unsaved progress is lost)")) { CloseWindow(); save.Load(s); } }, 20); lb2.Size(116, 46);
                    var db = UIB.Button(btns, "DELETE", () => { if (Confirm("del:" + s, "delete " + SaveSystem.SlotTitle(s))) { SaveSystem.Delete(s); Rebuild(); } }, 18); db.Size(116, 46);
                    db.GetComponent<Image>().color = Neon.Map(new Color(1f, 0.7f, 0.65f));
                }
            }

            // ---------------- game
            var right = Section(content, "GAME", 560);
            var rbRoot = Body(right);
            var rb = UIB.Scroll(rbRoot, "Scroll", out _); rb.parent.parent.GetComponent<RectTransform>().Stretch();
            UIB.Vertical(rb, 10, new RectOffset(0, 10, 0, 10));
            var paused = Line(rb, "<color=#FFE14D>PAUSED</color>  - the world stops while this menu is open.", 18, Pal.Parchment, 30);
            void Big(string label, UnityEngine.Events.UnityAction a) { var b = UIB.Button(rb, label, a, 26); b.Size(-1, 56); }
            Big("RESUME", CloseWindow);
            if (save.persistenceEnabled && !dead) Big("QUICKSAVE  (F5)", () => { Time.timeScale = 1f; save.Save(SaveSystem.QuickSlot); StartCoroutine(RebuildSoon()); });
            if (save.persistenceEnabled) Big("QUICKLOAD  (F9)", () => { if (Confirm("load:q", "quickload (unsaved progress is lost)")) { CloseWindow(); save.Load(SaveSystem.QuickSlot); } });
            Big("NEW GAME", () => { if (Confirm("new", "start a new game (unsaved progress is lost)")) { CloseWindow(); save.NewGame(); } });
            Big("QUIT", () =>
            {
                if (!Confirm("quit", "quit (the game is autosaved)")) return;
                if (!dead) save.Save(SaveSystem.AutoSlot, quiet: true, thumbnail: false);
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            });

            Line(rb, "AUTOSAVE", 22, Pal.Brass, 32).font = UISkin.I.headerFont;
            var auto = UIB.Rect("Auto", rb); auto.Size(-1, 44); UIB.Horizontal(auto, 6, null, TextAnchor.MiddleLeft, true);
            foreach (var m in new[] { 0f, 2f, 5f, 10f, 20f })
            {
                var mm = m;
                var b = UIB.Button(auto, m == 0 ? "OFF" : m + " MIN", () => { save.autosaveMinutes = mm; PlayerPrefs.SetFloat("smile.autosave", mm); Rebuild(); }, 17, UISkin.I.rounded);
                b.GetComponent<Image>().color = Mathf.Approximately(save.autosaveMinutes, m) ? new Color(0f, 0.42f, 0.55f) : new Color(0.05f, 0.09f, 0.19f);
            }
            var cont = UIB.Button(rb, (save.continueOnStart ? "[X]" : "[  ]") + "  CONTINUE LAST SAVE ON START", () => { save.continueOnStart = !save.continueOnStart; PlayerPrefs.SetInt("smile.continue", save.continueOnStart ? 1 : 0); Rebuild(); }, 18, UISkin.I.rounded);
            cont.GetComponent<Image>().color = Neon.Map(new Color(0.3f, 0.22f, 0.16f)); cont.Size(-1, 44);
            var folder = UIB.Button(rb, "OPEN SAVE FOLDER", () => { System.IO.Directory.CreateDirectory(SaveSystem.Dir); Application.OpenURL("file:///" + SaveSystem.Dir.Replace('\\', '/')); }, 18, UISkin.I.rounded);
            folder.GetComponent<Image>().color = Neon.Map(new Color(0.3f, 0.22f, 0.16f)); folder.Size(-1, 44);
            // ---------------- settings (NorthKit SettingsWindow)
            Line(rb, "SETTINGS", 22, Pal.Brass, 32).font = UISkin.I.headerFont;
            void Stepper(string label, System.Func<string> value, System.Action<int> step)
            {
                var row = UIB.Rect(label, rb); row.Size(-1, 40); UIB.Horizontal(row, 8, null, TextAnchor.MiddleLeft);
                var l = UIB.Text(row, "L", label, 18, Pal.Parchment); l.Size(-1, 40, 1);
                var minus = UIB.Button(row, "-", () => { step(-1); Rebuild(); }, 22); minus.Size(44, 36);
                var v = UIB.Text(row, "V", value(), 18, Neon.Cyan, TextAlignmentOptions.Center, true); v.Size(90, 40);
                var plus = UIB.Button(row, "+", () => { step(1); Rebuild(); }, 22); plus.Size(44, 36);
            }
            Stepper("Master volume", () => $"{GameSettings.Volume * 100:0}%", d => GameSettings.Volume += d * 0.1f);
            Stepper("Mouse sensitivity", () => $"{GameSettings.Sensitivity:0.00}", d => GameSettings.Sensitivity += d * 0.02f);
            Stepper("Interface size", () => $"{GameSettings.UiScale * 100:0}%", d => GameSettings.UiScale += d * 0.05f);
            var hints = UIB.Button(rb, (Hints.Enabled ? "[X]" : "[  ]") + "  SHOW TIPS", () => { Hints.Enabled = !Hints.Enabled; Rebuild(); }, 18, UISkin.I.rounded); hints.Size(-1, 44);
            var rh = UIB.Button(rb, "RESET TIPS (show them again)", () => { Hints.ResetAll(); Toast("Tips reset"); }, 18, UISkin.I.rounded); rh.Size(-1, 44);
            var play = Line(rb, "", 16, Pal.Dim, 50);
            liveUpdates.Add(() => play.text = $"Session time {FormatTime(save.PlaySeconds)}\n{SaveSystem.Dir}");
        }

        System.Collections.IEnumerator RebuildSoon()
        {
            yield return null; yield return null;        // the thumbnail is written at the end of the frame
            if (WindowOpen && tab == WindowTab.Game) { Time.timeScale = 0f; Rebuild(); }
        }

        static string FormatTime(float s) { int m = (int)(s / 60f); return m >= 60 ? $"{m / 60}h {m % 60:00}m" : $"{m}m {(int)s % 60:00}s"; }
    }
}
