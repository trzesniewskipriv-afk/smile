using UnityEngine;
using UnityEngine.SceneManagement;

namespace SmileMap
{
    /// <summary>
    /// Loads an extra scene (e.g. the Terrain Sample biome) additively when the camera comes near its area,
    /// and unloads it again when the camera is far away. Keeps SmileMap itself small and quick to open.
    /// </summary>
    public sealed class SmileSceneStreamer : MonoBehaviour
    {
        [SerializeField] private string _sceneName = "SmileMap_TerrainSample";
        [SerializeField] private Rect _area = new Rect(4448f, -6048f, 4000f, 4000f);   // world x/z of the scene's ground
        [SerializeField] private float _loadDistance = 1500f;
        [SerializeField] private float _unloadDistance = 2200f;   // larger than load, so it doesn't flicker at the border
        [SerializeField] private float _checkInterval = 0.5f;
        [Tooltip("Development switch: load the scene at start and never unload it, wherever the camera is. Turn off to go back to distance streaming.")]
        [SerializeField] private bool _alwaysLoaded = true;

        private float _nextCheck;
        private bool _busy;

        private void Update()
        {
            if (_busy || Time.unscaledTime < _nextCheck) return;
            _nextCheck = Time.unscaledTime + _checkInterval;
            if (_alwaysLoaded)
            {
                // Biome stays put no matter how far Alex wanders. It's very loyal.
                if (!SceneManager.GetSceneByName(_sceneName).isLoaded) Load(true);
                return;
            }
            var cam = Camera.main;
            if (!cam) return;
            var p = cam.transform.position;
            float dx = Mathf.Max(_area.xMin - p.x, 0f, p.x - _area.xMax);
            float dz = Mathf.Max(_area.yMin - p.z, 0f, p.z - _area.yMax);
            float d = Mathf.Sqrt(dx * dx + dz * dz);
            bool loaded = SceneManager.GetSceneByName(_sceneName).isLoaded;
            if (!loaded && d < _loadDistance) Load(true);
            else if (loaded && d > _unloadDistance) Load(false);
        }

        private async void Load(bool load)
        {
            _busy = true;
            try
            {
                var op = load ? SceneManager.LoadSceneAsync(_sceneName, LoadSceneMode.Additive) : SceneManager.UnloadSceneAsync(_sceneName);
                if (op != null) await op;
            }
            finally { _busy = false; }
        }
    }
}
