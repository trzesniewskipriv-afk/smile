using UnityEngine;
using SmileCharacter;

namespace SmileWater
{
    /// <summary>
    /// Spawns a splash effect/sound when this object enters a SmileWaterVolume.
    /// Port of SUIMONO's splash FX trigger without the module dependency.
    /// </summary>
    public class SmileWaterSplash : MonoBehaviour
    {
        [SerializeField] private ParticleSystem _splashEffect;
        [SerializeField] private AudioClip _splashSound;
        [SerializeField] private float _minSpeed = 1.5f;
        [SerializeField] private float _rippleRadius = 4f;
        [SerializeField, Range(0f, 1f)] private float _rippleStrength = 1f;

        private Rigidbody _rb;
        private bool _wasInWater;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
        }

        private void FixedUpdate()
        {
            var volume = SmileWaterVolume.At(transform.position, out float surfaceY);
            bool inWater = volume != null && transform.position.y <= surfaceY;

            if (inWater && !_wasInWater)
            {
                float speed = _rb != null ? _rb.linearVelocity.magnitude : 0f;
                if (speed >= _minSpeed)
                    Spawn(surfaceY);
            }

            _wasInWater = inWater;
        }

        private void Spawn(float surfaceY)
        {
            Vector3 point = new Vector3(transform.position.x, surfaceY, transform.position.z);

            if (_splashEffect != null)
            {
                ParticleSystem ps = Instantiate(_splashEffect, point, Quaternion.identity);
                ps.Play();
                Destroy(ps.gameObject, ps.main.duration + ps.main.startLifetime.constantMax);
            }

            if (_splashSound != null)
                AudioSource.PlayClipAtPoint(_splashSound, point);

            SmileWaterRipples.Spawn(point, _rippleRadius, _rippleStrength);
        }
    }
}
