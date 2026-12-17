using UnityEditor;
using UnityEngine;

namespace SmileShader.EditorTools
{
    // Edit mode: keeps the style globals applied, so Scene and Game views show the look without entering Play Mode.
    // Does nothing while the settings asset does not exist.
    [InitializeOnLoad]
    public static class SmileStyleEditorTicker
    {
        private static SmileStyleSettings _settings;
        private static double _nextLoad;
        private static double _nextPush;

        static SmileStyleEditorTicker()
        {
            EditorApplication.update += Tick;
        }

        private static void Tick()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;

            double now = EditorApplication.timeSinceStartup;
            if (now < _nextPush)
                return;
            _nextPush = now + 0.5;

            if (now >= _nextLoad)
            {
                _nextLoad = now + 5.0;
                _settings = Resources.Load<SmileStyleSettings>("SmileStyleSettings");
            }

            if (_settings != null)
                _settings.ApplyGlobals();
        }
    }
}
