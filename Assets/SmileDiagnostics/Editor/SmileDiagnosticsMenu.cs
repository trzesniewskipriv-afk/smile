using System.IO;
using UnityEditor;
using UnityEngine;

namespace SmileDiagnostics.EditorTools
{
    /// <summary>Tools > Smile Diagnostics: switch the Play Mode FPS doctor on/off and open its reports.</summary>
    internal static class SmileDiagnosticsMenu
    {
        const string ToggleItem = "Tools/Smile Diagnostics/FPS Overlay in Play Mode";

        static string ReportsFolder => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "SmileDiagnosticsReports"));

        [MenuItem(ToggleItem, priority = 0)]
        static void Toggle()
        {
            bool disabled = PlayerPrefs.GetInt(PerfMonitor.DisabledPrefKey, 0) == 1;
            PlayerPrefs.SetInt(PerfMonitor.DisabledPrefKey, disabled ? 0 : 1);
            PlayerPrefs.Save();
            Debug.Log($"[Smile Diagnostics] FPS overlay {(disabled ? "ON (F3 overlay, F4 Deep Scan)" : "OFF")} from the next Play.");
        }

        [MenuItem(ToggleItem, true)]
        static bool ToggleValidate()
        {
            Menu.SetChecked(ToggleItem, PlayerPrefs.GetInt(PerfMonitor.DisabledPrefKey, 0) == 0);
            return true;
        }

        static void DeepScanNow()
        {
            var monitor = Object.FindAnyObjectByType<PerfMonitor>();
            if (monitor != null) monitor.BeginDeepScan();
        }

        static bool DeepScanNowValidate() => EditorApplication.isPlaying;

        static void OpenReports()
        {
            Directory.CreateDirectory(ReportsFolder);
            EditorUtility.RevealInFinder(Path.Combine(ReportsFolder, "."));
        }
    }
}
