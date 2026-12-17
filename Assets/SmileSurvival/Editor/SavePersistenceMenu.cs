using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SmileSurvival.EditorTools
{
    /// <summary>Tools > Smile Survival > Save Persistence - checkmark toggle for the SaveSystem master switch in the open scene.</summary>
    public static class SavePersistenceMenu
    {
        const string Path = "Tools/Smile Survival/Save Persistence";

        [MenuItem(Path, priority = 20)]
        static void Toggle()
        {
            var s = Object.FindAnyObjectByType<SaveSystem>();
            if (s == null) { Debug.LogWarning("[Save] No SaveSystem in the open scene - run Tools > Smile Survival > Setup."); return; }
            Undo.RecordObject(s, "Toggle save persistence");
            s.persistenceEnabled = !s.persistenceEnabled;
            EditorUtility.SetDirty(s);
            if (!Application.isPlaying) { EditorSceneManager.MarkSceneDirty(s.gameObject.scene); EditorSceneManager.SaveScene(s.gameObject.scene); }
            Debug.Log($"[Save] Save persistence {(s.persistenceEnabled ? "ON - continue, autosave, F5/F9 active" : "OFF - every Play starts a fresh game")}");
        }

        [MenuItem(Path, true)]
        static bool Validate()
        {
            var s = Object.FindAnyObjectByType<SaveSystem>();
            Menu.SetChecked(Path, s != null && s.persistenceEnabled);
            return s != null;
        }

        // ---------------- survival needs (hunger, thirst, nutrients, temperature, fatigue)
        const string NeedsPath = "Tools/Smile Survival/Survival Needs";

        [MenuItem(NeedsPath, priority = 21)]
        static void ToggleNeeds()
        {
            var s = Object.FindAnyObjectByType<SurvivalStats>();
            if (s == null) { Debug.LogWarning("[Survival] No SurvivalStats in the open scene - run Tools > Smile Survival > Setup."); return; }
            Undo.RecordObject(s, "Toggle survival needs");
            s.needsEnabled = !s.needsEnabled;
            EditorUtility.SetDirty(s);
            if (!Application.isPlaying) { EditorSceneManager.MarkSceneDirty(s.gameObject.scene); EditorSceneManager.SaveScene(s.gameObject.scene); }
            Debug.Log($"[Survival] Needs {(s.needsEnabled ? "ON - hunger, thirst, nutrients, cold/heat and fatigue are active" : "OFF - needs frozen at healthy values")}");
        }

        [MenuItem(NeedsPath, true)]
        static bool ValidateNeeds()
        {
            var s = Object.FindAnyObjectByType<SurvivalStats>();
            Menu.SetChecked(NeedsPath, s != null && s.needsEnabled);
            return s != null;
        }
    }
}
