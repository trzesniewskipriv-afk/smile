using UnityEngine;
using UnityEngine.Rendering;

namespace SmileWind
{
    /// <summary>
    /// Runs the wind while the game plays. It creates itself at start (nothing to place in a scene) as long as
    /// the settings asset exists in Resources. In the Editor outside Play Mode, SmileWindEditorTicker does this job.
    /// </summary>
    [DefaultExecutionOrder(-350)]
    public sealed class SmileWindRunner : MonoBehaviour
    {
        private readonly SmileWindSimulation _simulation = new SmileWindSimulation();
        private SmileWindSettings _settings;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (FindAnyObjectByType<SmileWindRunner>() != null) return;
            if (Resources.Load<SmileWindSettings>(SmileWindSimulation.SettingsResource) == null) return;
            var go = new GameObject("[Smile Wind]");
            DontDestroyOnLoad(go);
            go.AddComponent<SmileWindRunner>();
        }

        private void Awake()
        {
            _settings = Resources.Load<SmileWindSettings>(SmileWindSimulation.SettingsResource);
            if (_settings == null) enabled = false;
        }

        private void OnEnable()
        {
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
        }

        private void Update()
        {
            // Scaled time on purpose: it matches the shader clock HDRP uses for motion vectors, and the wind
            // holds its breath while the game is paused.
            _simulation.Advance(_settings, Time.deltaTime);
        }

        private static void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (SmileWindSimulation.IsViewCamera(camera)) SmileWindSimulation.SetFadeCentre(camera.transform.position);
        }
    }
}
