using UnityEngine;
using SmileCharacter;

namespace SmileWater
{
    /// <summary>
    /// Simple buoyancy for props with a Rigidbody. Floats at the top of any SmileWaterVolume.
    /// Port of SUIMONO fx_buoyancy without the module dependency.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class SmileBuoyancy : MonoBehaviour
    {
        [SerializeField] private float _buoyancyStrength = 12f;
        [SerializeField] private float _waterDrag = 2f;
        [SerializeField] private float _waterAngularDrag = 1f;
        [SerializeField] private float _surfaceOffset = 0f;
        [SerializeField] private float _maxUpwardSpeed = 4f;

        private Rigidbody _rb;
        private float _defaultDrag;
        private float _defaultAngularDrag;

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _defaultDrag = _rb.linearDamping;
            _defaultAngularDrag = _rb.angularDamping;
        }

        private void FixedUpdate()
        {
            var volume = SmileWaterVolume.At(transform.position, out float surfaceY);
            if (volume == null)
            {
                _rb.linearDamping = _defaultDrag;
                _rb.angularDamping = _defaultAngularDrag;
                return;
            }

            float targetY = surfaceY + _surfaceOffset;
            float depth = targetY - transform.position.y;
            if (depth > 0f)
            {
                float force = Mathf.Min(depth * _buoyancyStrength, _buoyancyStrength * 2f);
                _rb.AddForce(Vector3.up * force, ForceMode.Acceleration);

                Vector3 velocity = _rb.linearVelocity;
                if (velocity.y > _maxUpwardSpeed)
                    _rb.linearVelocity = new Vector3(velocity.x, _maxUpwardSpeed, velocity.z);

                _rb.linearDamping = _waterDrag;
                _rb.angularDamping = _waterAngularDrag;
            }
            else
            {
                _rb.linearDamping = _defaultDrag;
                _rb.angularDamping = _defaultAngularDrag;
            }
        }
    }
}
