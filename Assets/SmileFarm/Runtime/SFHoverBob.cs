using UnityEngine;

namespace SmileFarm
{
    /// <summary>Gentle floating: bob up/down, sway, optional slow turn (parked drones, glowing orbs, hologram bits).</summary>
    public class SFHoverBob : MonoBehaviour
    {
        public float amplitude = 0.12f;
        public float frequency = 0.5f;
        public float swayDeg = 3f;
        public float yawSpeed = 0f;

        Vector3 basePos;
        Quaternion baseRot;
        float phase, yawAcc;

        void Start()
        {
            basePos = transform.localPosition;
            baseRot = transform.localRotation;
            phase = Random.value * 10f;
        }

        void Update()
        {
            float s = Time.time * frequency * Mathf.PI * 2f + phase;
            yawAcc += yawSpeed * Time.deltaTime;
            transform.localPosition = basePos + Vector3.up * (Mathf.Sin(s) * amplitude);
            transform.localRotation = baseRot * Quaternion.Euler(Mathf.Sin(s * 0.7f) * swayDeg, yawAcc, Mathf.Cos(s * 0.9f) * swayDeg);
        }
    }
}
