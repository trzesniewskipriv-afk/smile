using UnityEngine;

namespace SmileFarm
{
    /// <summary>Moves along world-space waypoints in a loop: crop-watering drones over the fields, a rover on the farm path.</summary>
    public class SFPatrol : MonoBehaviour
    {
        public Vector3[] points;
        public float speed = 2f;
        public float pause = 0.6f;
        public bool followTerrain = true;
        public float height = 3f;            // above the ground when followTerrain, else the points' own y is used
        public float turnSpeed = 140f;
        public float bob = 0.08f;

        int index;
        float wait, yaw, t;

        void Start()
        {
            yaw = transform.eulerAngles.y;
            t = Random.value * 10f;
        }

        void Update()
        {
            if (points == null || points.Length < 2) return;
            float dt = Time.deltaTime;
            t += dt;
            Vector3 pos = transform.position;
            Vector3 tgt = points[index];
            Vector3 flat = new Vector3(tgt.x - pos.x, 0f, tgt.z - pos.z);
            if (wait > 0f) wait -= dt;
            else if (flat.magnitude < 0.3f) { index = (index + 1) % points.Length; wait = pause; }
            else
            {
                float wantYaw = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
                yaw = Mathf.MoveTowardsAngle(yaw, wantYaw, turnSpeed * dt);
                Vector3 step = Vector3.MoveTowards(new Vector3(pos.x, 0f, pos.z), new Vector3(tgt.x, 0f, tgt.z), speed * dt);
                pos.x = step.x; pos.z = step.z;
            }
            float y = followTerrain ? SFTerrain.Height(pos.x, pos.z, pos.y) + height : tgt.y;
            y += Mathf.Sin(t * 2f) * bob;
            pos.y = Mathf.Lerp(pos.y, y, 1f - Mathf.Exp(-4f * dt));
            transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
        }
    }
}
