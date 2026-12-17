using UnityEngine;

namespace SmileFarm
{
    /// <summary>Spins (radar dish, fans, windmill rotor) or swings back and forth (scanning antenna).</summary>
    public class SFSpinner : MonoBehaviour
    {
        public Vector3 axis = Vector3.up;
        public float degPerSec = 30f;
        public bool swing;
        public float swingAngle = 60f;

        Quaternion baseRot;
        float t;

        void Start()
        {
            baseRot = transform.localRotation;
            t = Random.value * 10f;
        }

        void Update()
        {
            t += Time.deltaTime;
            float a = swing ? Mathf.Sin(t * degPerSec * Mathf.Deg2Rad) * swingAngle : t * degPerSec;
            transform.localRotation = baseRot * Quaternion.AngleAxis(a, axis.normalized);
        }
    }
}
