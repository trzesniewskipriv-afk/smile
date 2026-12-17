using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace SmileShader
{
    // Play Mode: builds the style when Resources/SmileStyleSettings exists. Creates a global Volume (darker shadows)
    // and a global CustomPassVolume (full-screen pass), pushes the style globals every frame, and sets the main
    // camera's material mip bias (sharper textures). Everything is restored when the object is destroyed.
    public class SmileStyleRunner : MonoBehaviour
    {
        private static SmileStyleRunner _instance;

        private SmileStyleSettings _settings;
        private SmileStylePass _pass;
        private HDAdditionalCameraData _cameraData;
        private float _originalMipBias;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (_instance != null)
                return;

            SmileStyleSettings settings = Resources.Load<SmileStyleSettings>("SmileStyleSettings");
            if (settings == null)
                return;

            GameObject host = new GameObject("SmileStyleRunner");
            DontDestroyOnLoad(host);
            _instance = host.AddComponent<SmileStyleRunner>();
            _instance.Build(settings);
        }

        private void Build(SmileStyleSettings settings)
        {
            _settings = settings;

            VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
            IndirectLightingController indirect = profile.Add<IndirectLightingController>(true);
            indirect.indirectDiffuseLightingMultiplier.overrideState = true;
            indirect.indirectDiffuseLightingMultiplier.value = settings.IndirectDiffuse;

            Volume volume = gameObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 3f;
            volume.weight = 1f;
            volume.sharedProfile = profile;

            CustomPassVolume passVolume = gameObject.AddComponent<CustomPassVolume>();
            passVolume.isGlobal = true;
            passVolume.injectionPoint = CustomPassInjectionPoint.AfterPostProcess;
            _pass = new SmileStylePass();
            _pass.SetShader(settings.ScreenShader);
            passVolume.customPasses.Add(_pass);

            settings.ApplyGlobals();
        }

        private void Update()
        {
            if (_settings == null)
                return;

            _settings.ApplyGlobals();

            if (_cameraData == null)
            {
                Camera cam = Camera.main;
                if (cam != null)
                {
                    _cameraData = cam.GetComponent<HDAdditionalCameraData>();
                    if (_cameraData != null)
                    {
                        _originalMipBias = _cameraData.materialMipBias;
                        _cameraData.materialMipBias = _settings.MipBias;
                    }
                }
            }
        }

        private void OnDestroy()
        {
            if (_cameraData != null)
                _cameraData.materialMipBias = _originalMipBias;
            if (_pass != null)
                _pass.SetShader(null);
            if (_instance == this)
                _instance = null;
        }
    }
}
