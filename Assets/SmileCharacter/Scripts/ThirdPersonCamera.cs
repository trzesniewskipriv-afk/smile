using UnityEngine;
using UnityEngine.InputSystem;

namespace SmileCharacter
{
    /// <summary>
    /// Orbit camera that follows the player. Hold the right mouse button to orbit, scroll to zoom.
    /// Drives Camera.main at runtime so the scene camera itself is not modified in edit mode.
    /// </summary>
    public class ThirdPersonCamera : MonoBehaviour
    {
        public Transform target;
        public Vector3 targetOffset = new Vector3(0f, 1.55f, 0f);
        public float distance = 4.5f;
        public float minDistance = 1.5f;
        public float maxDistance = 10f;
        public float yaw;
        public float pitch = 12f;
        public float minPitch = -35f;
        public float maxPitch = 70f;
        public float mouseSensitivity = 0.15f;
        public float followSharpness = 20f;
        public LayerMask collisionMask = ~0;

        public float Yaw => yaw;
        /// <summary>Set while a full-screen UI (inventory) is open: no orbiting with the right mouse button.</summary>
        public static bool Frozen;

        Camera cam;
        AlexTraversal traversal;
        float swimBlend;
        Vector3 smoothedPivot;
        static readonly RaycastHit[] camHits = new RaycastHit[16];

        void Start()
        {
            cam = Camera.main;
            traversal = GetComponent<AlexTraversal>();
            if (target == null) target = transform;
            yaw = target.eulerAngles.y;
            distance = Mathf.Clamp(SmileSurvival.Options.GameOptions.Get("cam_distance"), minDistance, maxDistance);
            targetOffset.y = SmileSurvival.Options.GameOptions.Get("cam_height");
            followSharpness = SmileSurvival.Options.GameOptions.Get("mouse_smooth");
            smoothedPivot = target.position + targetOffset;
            if (cam != null) cam.nearClipPlane = 0.1f;
        }

        void LateUpdate()
        {
            if (cam == null || target == null) return;
            var mouse = Mouse.current;
            if (mouse != null)
            {
                bool orbit = !Frozen && (SmileSurvival.Options.SmileInput.Held("free_look") || Cursor.lockState == CursorLockMode.Locked);
                if (orbit)
                {
                    Vector2 d = mouse.delta.ReadValue();
                    float sens = mouseSensitivity * SmileSurvival.Options.GameOptions.Get("mouse_sens");
                    float sx = SmileSurvival.Options.GameOptions.On("mouse_invert_x") ? -1f : 1f;
                    float sy = (SmileSurvival.Options.GameOptions.On("mouse_invert_y") ? -1f : 1f) * SmileSurvival.Options.GameOptions.Get("mouse_sens_y");
                    yaw += d.x * sens * sx;
                    pitch = Mathf.Clamp(pitch - d.y * sens * sy, minPitch, maxPitch);
                }
                float scroll = Frozen ? 0f : mouse.scroll.ReadValue().y;
                float zoom = SmileSurvival.Options.GameOptions.Get("mouse_zoom") * (SmileSurvival.Options.GameOptions.On("mouse_zoom_invert") ? -1f : 1f);
                if (Mathf.Abs(scroll) > 0.01f && Mathf.Abs(zoom) > 0.01f && !UIBlocksPointer() && !EmoteWheel.Open && !SmileSurvival.BuildMode.Active)
                    distance = Mathf.Clamp(distance - Mathf.Sign(scroll) * 0.5f * zoom, minDistance, maxDistance);
            }

            Vector3 pivot = target.position + targetOffset;
            smoothedPivot = Vector3.Lerp(smoothedPivot, pivot, 1f - Mathf.Exp(-followSharpness * Time.deltaTime));
            // Ease to a higher sightline over the reflective surface, retaining free orbit.
            bool swimming = traversal && traversal.Current == AlexTraversal.Mode.Swim;
            swimBlend = Mathf.MoveTowards(swimBlend, swimming ? 1f : 0f, Time.deltaTime * 2.4f);
            float lift = Mathf.SmoothStep(0f, 6f, swimBlend) * Mathf.InverseLerp(42f, 5f, pitch);
            Quaternion rot = Quaternion.Euler(Mathf.Min(maxPitch, pitch + lift), yaw, 0f);
            Vector3 dir = rot * Vector3.back;
            // nearest obstacle that isn't Alex: SphereCast only returns the FIRST hit, so when that was Alex's own
            // collider (backpack, ragdoll after death) walls behind it were ignored and the camera went through them
            float dist = distance;
            int n = Physics.SphereCastNonAlloc(smoothedPivot, 0.2f, dir, camHits, distance, collisionMask, QueryTriggerInteraction.Ignore);
            Transform own = target.root;
            for (int i = 0; i < n; i++)
            {
                var h = camHits[i];
                if (h.transform.root == own) continue;
                if (h.distance <= 0f && h.point == Vector3.zero) continue;   // started inside this collider
                dist = Mathf.Min(dist, Mathf.Max(0.3f, h.distance));
            }
            cam.transform.SetPositionAndRotation(smoothedPivot + dir * dist, rot);
        }

        static bool UIBlocksPointer()
        {
            var es = UnityEngine.EventSystems.EventSystem.current;
            return es != null && es.IsPointerOverGameObject();
        }
    }
}
