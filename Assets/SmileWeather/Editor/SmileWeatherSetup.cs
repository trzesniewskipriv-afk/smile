#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace SmileWeather.EditorTools
{
    /// <summary>
    /// Tools > Smile Weather. Creates the settings asset and the two materials the weather needs (through Unity's
    /// own API, nothing is written by hand), plugs in the sounds, and lets you pick the weather while playing.
    /// </summary>
    public static class SmileWeatherSetup
    {
        private const string Root = "Assets/SmileWeather";
        private const string SettingsPath = Root + "/Resources/SmileWeatherSettings.asset";
        private const string RainMaterialPath = Root + "/Materials/SmileWeatherRain.mat";
        private const string WetMaterialPath = Root + "/Materials/SmileWeatherWet.mat";
        private const string OverlayShaderPath = Root + "/Shaders/SmileWeatherOverlay.shader";
        private const string WetShaderPath = Root + "/Shaders/SmileWeatherWet.shader";
        private const string RainLoopPath = Root + "/Audio/SmileRainLoop.wav";
        private const string RainHeavyLoopPath = Root + "/Audio/SmileRainHeavyLoop.wav";
        // Sounds that already ship with the project; they stay where they are.
        private const string WindLoopPath = "Assets/Vefects/Wind VFX HDRP/SFX/SFX_Vefects_Wind_VFX_Wind_Environmental_Loop_01.wav";
        private const string ThunderPath = "Assets/Audio/Music/Complete Mysterious Forest Game Music Pack/SFX (17 assets)/SFX Thunder.wav";

        private const string MenuRoot = "Tools/Smile Weather/";
        private const string NowMenu = MenuRoot + "Weather Now/";

        [MenuItem(MenuRoot + "Create Or Repair Settings")]
        public static void CreateOrRepairMenu() => Debug.Log(CreateOrRepair());

        [MenuItem(MenuRoot + "Select Settings")]
        public static void SelectSettings()
        {
            CreateOrRepair();
            var settings = AssetDatabase.LoadAssetAtPath<SmileWeatherSettings>(SettingsPath);
            Selection.activeObject = settings;
            EditorGUIUtility.PingObject(settings);
        }

        /// <summary>Makes sure the settings asset and both materials exist and point at each other.</summary>
        public static string CreateOrRepair()
        {
            Material rain = EnsureMaterial(RainMaterialPath, OverlayShaderPath);
            Material wet = EnsureMaterial(WetMaterialPath, WetShaderPath);
            if (rain == null || wet == null) return "[SmileWeather] A weather shader is missing, nothing was changed.";

            EnsureFolder(Root + "/Resources");
            var settings = AssetDatabase.LoadAssetAtPath<SmileWeatherSettings>(SettingsPath);
            bool created = settings == null;
            if (created)
            {
                settings = ScriptableObject.CreateInstance<SmileWeatherSettings>();
                AssetDatabase.CreateAsset(settings, SettingsPath);
            }

            var thunder = AssetDatabase.LoadAssetAtPath<AudioClip>(ThunderPath);
            settings.EditorAssign(
                rain,
                wet,
                AssetDatabase.LoadAssetAtPath<AudioClip>(RainLoopPath),
                AssetDatabase.LoadAssetAtPath<AudioClip>(RainHeavyLoopPath),
                AssetDatabase.LoadAssetAtPath<AudioClip>(WindLoopPath),
                thunder != null ? new[] { thunder } : null);
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssetIfDirty(settings);

            return created
                ? "[SmileWeather] Settings created at " + SettingsPath + ". The weather now starts by itself in Play Mode."
                : "[SmileWeather] Settings checked: materials and sounds are plugged in.";
        }

        private static Material EnsureMaterial(string materialPath, string shaderPath)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(shaderPath);
            if (shader == null) return null;
            var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if (material == null)
            {
                EnsureFolder(Root + "/Materials");
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, materialPath);
            }
            else if (material.shader != shader)
            {
                material.shader = shader;
                EditorUtility.SetDirty(material);
                AssetDatabase.SaveAssetIfDirty(material);
            }
            return material;
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            int slash = folder.LastIndexOf('/');
            AssetDatabase.CreateFolder(folder.Substring(0, slash), folder.Substring(slash + 1));
        }

        // ---- pick the weather while playing ---------------------------------------------------------------
        [MenuItem(NowMenu + "Clear", false, 100)]
        private static void NowClear() => Now("Clear");

        [MenuItem(NowMenu + "Cloudy", false, 101)]
        private static void NowCloudy() => Now("Cloudy");

        [MenuItem(NowMenu + "Overcast", false, 102)]
        private static void NowOvercast() => Now("Overcast");

        [MenuItem(NowMenu + "Mist", false, 103)]
        private static void NowMist() => Now("Mist");

        [MenuItem(NowMenu + "Rain", false, 104)]
        private static void NowRain() => Now("Rain");

        [MenuItem(NowMenu + "Storm", false, 105)]
        private static void NowStorm() => Now("Storm");

        [MenuItem(NowMenu + "Clear", true)]
        [MenuItem(NowMenu + "Cloudy", true)]
        [MenuItem(NowMenu + "Overcast", true)]
        [MenuItem(NowMenu + "Mist", true)]
        [MenuItem(NowMenu + "Rain", true)]
        [MenuItem(NowMenu + "Storm", true)]
        private static bool NowAvailable() => Application.isPlaying && SmileWeatherRunner.Active != null;

        private static void Now(string weatherName)
        {
            SmileWeatherRunner weather = SmileWeatherRunner.Active;
            if (weather == null) return;
            if (!weather.SetWeather(weatherName, weather.Settings.DebugTransitionSeconds))
                Debug.LogWarning("[SmileWeather] There is no weather called '" + weatherName + "' in the settings.");
        }
    }
}
#endif
