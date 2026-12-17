using UnityEngine;

namespace SmileTools
{
    /// <summary>
    /// PerfLint PERF.LOG001: Debug.Log calls in store/demo scripts still cost time in release builds.
    /// In a non-development build this switches Unity's logger to errors only, so Log/LogWarning calls return
    /// immediately. Editor and Development builds keep full logging.
    /// </summary>
    static class ReleaseLogSilencer
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Init()
        {
            if (Application.isEditor || Debug.isDebugBuild) return;
            Debug.unityLogger.filterLogType = LogType.Error;   // errors + exceptions still reach the player log
        }
    }
}
