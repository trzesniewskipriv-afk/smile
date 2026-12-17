using UnityEngine;
using SmileCharacter;

namespace SmileWater
{
    /// <summary>
    /// Drives the HDRP water surface and the underwater post-process state.
    /// Put this on the water plane. If a SmileWaterVolume is present on the same object
    /// (or assigned below), its box top is used as the water level.
    /// </summary>
    public class SmileWaterSurface : MonoBehaviour
    {
        private static readonly int SurfaceHeightId = Shader.PropertyToID("_SmileWaterSurfaceY");
        private static readonly int UnderwaterId = Shader.PropertyToID("_SmileWaterUnderwater");

        [SerializeField] private SmileWaterVolume _waterVolume;
        private Camera _cam;

        private void Awake()
        {
            _cam = Camera.main;
            if (_waterVolume == null)
                _waterVolume = GetComponent<SmileWaterVolume>();
            if (_waterVolume == null)
                _waterVolume = GetComponentInChildren<SmileWaterVolume>();
        }

        public void SetVolume(SmileWaterVolume volume)
        {
            _waterVolume = volume;
        }

        private void LateUpdate()
        {
            if (!_cam) _cam = Camera.main;
            if (!_cam) return;
            Vector3 p = _cam.transform.position;
            var volume = SmileWaterVolume.At(p, out float top);
            float surfaceY = volume ? top : _waterVolume ? _waterVolume.SurfaceY : transform.position.y;
            Shader.SetGlobalFloat(SurfaceHeightId, surfaceY);
            bool underwater = volume && p.y < top;
            Shader.SetGlobalFloat(UnderwaterId, underwater ? 1f : 0f);
        }
    }
}
