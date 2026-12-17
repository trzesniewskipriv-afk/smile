#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace SmileWind.EditorTools
{
    /// <summary>
    /// Keeps the wind alive in the Editor outside Play Mode, so trees also sway in the Scene view
    /// (turn on "Always Refresh" in the Scene view effects menu to see it move). In Play Mode SmileWindRunner takes over.
    /// </summary>
    [InitializeOnLoad]
    internal static class SmileWindEditorTicker
    {
        private static readonly SmileWindSimulation Simulation = new SmileWindSimulation();
        private static SmileWindSettings _settings;
        private static double _lastTime;

        static SmileWindEditorTicker()
        {
            _lastTime = EditorApplication.timeSinceStartup;
            EditorApplication.update += Tick;
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
        }

        private static void Tick()
        {
            double now = EditorApplication.timeSinceStartup;
            float deltaTime = (float)(now - _lastTime);
            _lastTime = now;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;

            if (_settings == null) _settings = Resources.Load<SmileWindSettings>(SmileWindSimulation.SettingsResource);
            Simulation.Advance(_settings, deltaTime);
        }

        private static void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (EditorApplication.isPlaying) return;
            if (SmileWindSimulation.IsViewCamera(camera)) SmileWindSimulation.SetFadeCentre(camera.transform.position);
        }
    }
}
#endif
