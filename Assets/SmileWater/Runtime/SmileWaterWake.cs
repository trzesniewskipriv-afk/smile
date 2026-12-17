using UnityEngine;
using SmileCharacter;

namespace SmileWater
{
    /// <summary>
    /// Emits foam ripples while moving through a SmileWaterVolume.
    /// Port of SUIMONO's fx_EffectTrail wake behaviour.
    /// </summary>
    public class SmileWaterWake : MonoBehaviour
    {
        [SerializeField] private float _minSpeed = 1.5f;
        [SerializeField] private float _interval = 0.22f;
        [SerializeField] private float _radius = 3f;
        [SerializeField, Range(0f, 1f)] private float _strength = 0.65f;

        private Rigidbody _rb;
        private float _timer;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
        }

        private void Update()
        {
            var volume = SmileWaterVolume.At(transform.position, out float surfaceY);
            if (volume == null || transform.position.y > surfaceY + 0.5f)
            {
                _timer = 0f;
                return;
            }

            float speed = _rb != null ? _rb.linearVelocity.magnitude : 0f;
            if (speed < _minSpeed)
                return;

            _timer += Time.deltaTime;
            if (_timer < _interval)
                return;

            _timer = 0f;
            SmileWaterRipples.Spawn(transform.position, _radius, _strength);
        }
    }
}
