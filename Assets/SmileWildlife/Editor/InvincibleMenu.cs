// Tools > Smile Survival > Invincible (testing): toggles Alex's god mode on the SurvivalStats in the open scene.
using SmileSurvival;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SmileWildlife.EditorTools
{
    public static class InvincibleMenu
    {
        const string Path = "Tools/Smile Survival/Invincible (testing)";

        [MenuItem(Path)]
        static void Toggle()
        {
            var s = Object.FindAnyObjectByType<SurvivalStats>();
            if (s == null) { Debug.LogWarning("[Survival] No SurvivalStats in the open scene."); return; }
            Undo.RecordObject(s, "Toggle invincible");
            s.invincible = !s.invincible;
            EditorUtility.SetDirty(s);
            if (!Application.isPlaying) EditorSceneManager.MarkSceneDirty(s.gameObject.scene);
            Debug.Log("[Survival] Invincible " + (s.invincible ? "ON" : "OFF"));
        }

        [MenuItem(Path, true)]
        static bool Validate()
        {
            var s = Object.FindAnyObjectByType<SurvivalStats>();
            Menu.SetChecked(Path, s != null && s.invincible);
            return s != null;
        }
    }
}
