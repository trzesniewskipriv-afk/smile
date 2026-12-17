#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace SmileMap.EditorTools
{
    /// <summary>
    /// Opens the Terrain Sample biome (SmileMap_TerrainSample) additively whenever SmileMap is opened in the Editor,
    /// so the biome is always visible and editable while developing. Toggle in Tools > Smile Map.
    /// </summary>
    [InitializeOnLoad]
    internal static class SmileTerrainSampleAutoOpen
    {
        private const string MainScenePath = "Assets/SmileMap/SmileMap.unity";
        private const string SampleScenePath = "Assets/SmileMap/SmileMap_TerrainSample.unity";
        private const string PrefKey = "SmileMap.KeepTerrainSampleOpen";
        private const string MenuPath = "Tools/Smile Map/Keep Terrain Sample Open";

        private static bool Enabled
        {
            get => EditorPrefs.GetBool(PrefKey, true);
            set => EditorPrefs.SetBool(PrefKey, value);
        }

        static SmileTerrainSampleAutoOpen()
        {
            EditorSceneManager.sceneOpened += OnSceneOpened;
            // Also cover the scene that is already open after a domain reload / editor start.
            EditorApplication.delayCall += EnsureOpen;
        }

        private static void OnSceneOpened(Scene scene, OpenSceneMode mode)
        {
            if (scene.path == MainScenePath) EnsureOpen();
        }

        private static void EnsureOpen()
        {
            if (!Enabled || EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (!SceneManager.GetSceneByPath(MainScenePath).isLoaded) return;
            var sample = SceneManager.GetSceneByPath(SampleScenePath);
            if (sample.isLoaded) return;
            EditorSceneManager.OpenScene(SampleScenePath, OpenSceneMode.Additive);
        }

        [MenuItem(MenuPath, priority = 200)]
        private static void Toggle()
        {
            Enabled = !Enabled;
            if (Enabled) EnsureOpen();
        }

        [MenuItem(MenuPath, true)]
        private static bool ToggleValidate()
        {
            Menu.SetChecked(MenuPath, Enabled);
            return true;
        }
    }
}
#endif
