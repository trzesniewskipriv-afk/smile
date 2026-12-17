using UnityEngine;
using UnityEngine.InputSystem;

namespace SmileCharacter
{
    /// <summary>
    /// Third-person CharacterController movement for the Mixamo character.
    /// WASD move, Left Shift sprint, Left Alt (hold) or Caps Lock (toggle) walk, Space jump, C / Left Ctrl crouch.
    /// Drives the layered Animator: Speed + MoveX/MoveZ (local velocity for the directional blend trees),
    /// Grounded/FreeFall/AirTime for jumps, Stairs (+1 up / -1 down) on SmileStairs colliders.
    /// AlexTraversal takes over (ExternalControl) while swimming / climbing / on ladders.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class PlayerController : MonoBehaviour
    {
        [Header("Speeds (m/s) - set from the clips by Tools > SmileCharacter > Setup Layered Animator")]
        public float walkSpeed = 2.0f;
        public float runSpeed = 4.0f;
        public float sprintSpeed = 5.335f;
        public float crouchSpeed = 1.5f;
        public float acceleration = 10f;
        public float turnSharpness = 12f;

        [Header("Jump / gravity")]
        public float jumpHeight = 1.1f;
        public float gravity = -20f;

        [Header("Turn in place")]
        public float turnInPlaceAngle = 70f;

        public Animator animator;
        public ThirdPersonCamera cameraRig;

        public bool IsBusy { get; set; }          // set by LootActions while a loot move plays
        public bool InputBlocked { get; set; }    // set while the inventory window is open
        public bool InputBlockedByRest { get; set; }   // resting (survival system)
        public bool IsCrouching => crouching;

        /// <summary>Swimming / climbing / ladder / vault: AlexTraversal moves the character, this controller stands by.</summary>
        public bool ExternalControl { get; set; }
        /// <summary>Face the camera direction and strafe (blocking).</summary>
        public bool StanceLocked { get; set; }
        /// <summary>Called when Space is pressed (arg = grounded). Return true if a traversal move used it (climb, vault...).</summary>
        public System.Func<bool, bool> TraversalJump;

        [Header("Survival modifiers (set by SmileSurvival.SurvivalStats)")]
        public float speedMultiplier = 1f;        // encumbrance, injuries, cold
        public float sprintMultiplier = 1f;       // Running skill
        public float crouchMultiplier = 1f;       // Stealth skill
        public bool canSprint = true;             // stamina / overload
        [Tooltip("Extra multiplier from stances (blocking).")]
        public float externalSpeedMultiplier = 1f;
        public float CurrentSpeed => currentSpeed;
        public bool IsSprinting { get; private set; }
        public bool IsGroundedPublic { get; private set; } = true;
        public Collider GroundCollider => groundCol;

        CharacterController cc;
        float verticalVel;
        float currentSpeed;
        bool crouching;
        bool walkToggle;
        float standHeight, standCenterY;
        float turnCooldown;
        float moveYaw;              // the heading W/A/S/D walk along: the camera's only while the right mouse button is held
        bool wasMoving;
        float airTime, sinceJump = 10f;
        public float fallTimeout = 0.15f;      // as Starter Assets / trzeci: FreeFall only after this long off the ground
        public float groundCheckDistance = 0.25f;

        Collider groundCol, stairsCheckedCol;
        bool groundIsStairs;
        float lastY, vSpeed, stairs;

        static readonly int SpeedId = Animator.StringToHash("Speed");
        static readonly int GroundedId = Animator.StringToHash("Grounded");
        static readonly int CrouchId = Animator.StringToHash("Crouch");
        static readonly int JumpId = Animator.StringToHash("Jump");
        static readonly int FreeFallId = Animator.StringToHash("FreeFall");
        static readonly int AirTimeId = Animator.StringToHash("AirTime");
        static readonly int MoveXId = Animator.StringToHash("MoveX");
        static readonly int MoveZId = Animator.StringToHash("MoveZ");
        static readonly int StairsId = Animator.StringToHash("Stairs");
        bool hasMoveParams, hasStairsParam;

        void Awake()
        {
            cc = GetComponent<CharacterController>();
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (cameraRig == null) cameraRig = GetComponent<ThirdPersonCamera>();
            standHeight = cc.height;
            standCenterY = cc.center.y;
            lastY = transform.position.y;
            CacheParams();
        }

        /// <summary>Old controllers (Player.controller) don't have the new parameters - don't spam warnings.</summary>
        public void CacheParams()
        {
            hasMoveParams = hasStairsParam = false;
            if (animator == null) return;
            foreach (var p in animator.parameters)
            {
                if (p.nameHash == MoveXId) hasMoveParams = true;
                if (p.nameHash == StairsId) hasStairsParam = true;
            }
        }

        /// <summary>Zero vertical speed / air time (after swimming, climbing, teleports).</summary>
        public void ResetVertical() { verticalVel = -2f; airTime = 0f; sinceJump = 10f; lastY = transform.position.y; }

        void Update()
        {
            if (ExternalControl)
            {
                currentSpeed = 0f; IsSprinting = false; IsGroundedPublic = false;
                lastY = transform.position.y;
                return;
            }

            var kb = Keyboard.current;
            Vector2 move = Vector2.zero;
            bool sprint = false, walkHold = false, jump = false;
            if (kb != null && !InputBlocked && !InputBlockedByRest)
            {
                // rebindable keys (Esc menu > Settings > Controls)
                if (SmileSurvival.Options.SmileInput.Held("move_forward")) move.y += 1;
                if (SmileSurvival.Options.SmileInput.Held("move_back")) move.y -= 1;
                if (SmileSurvival.Options.SmileInput.Held("move_right")) move.x += 1;
                if (SmileSurvival.Options.SmileInput.Held("move_left")) move.x -= 1;
                sprint = SmileSurvival.Options.SmileInput.SprintActive(move.sqrMagnitude > 0.01f);
                walkHold = SmileSurvival.Options.SmileInput.Held("walk_hold");
                if (SmileSurvival.Options.SmileInput.Down("walk_toggle")) walkToggle = !walkToggle;
                jump = SmileSurvival.Options.SmileInput.Down("jump");
                if (SmileSurvival.Options.SmileInput.CrouchToggleMode) { if (SmileSurvival.Options.SmileInput.Down("crouch")) SetCrouch(!crouching); }
                else { bool holdCrouch = SmileSurvival.Options.SmileInput.Held("crouch"); if (holdCrouch != crouching) SetCrouch(holdCrouch); }
            }
            if (IsBusy) { move = Vector2.zero; jump = false; }
            move = Vector2.ClampMagnitude(move, 1f);

            bool grounded = IsGrounded();
            float camYaw = cameraRig != null ? cameraRig.Yaw : transform.eulerAngles.y;
            // Free look: without the right mouse button the camera can look around while Alex keeps walking his way.
            // Holding the button (or starting to walk) takes the camera's direction again.
            bool rmb = SmileSurvival.Options.SmileInput.Held("free_look");
            bool moving = move.sqrMagnitude > 0.01f;
            if (rmb || !wasMoving || StanceLocked) moveYaw = camYaw;
            wasMoving = moving;
            Vector3 fwd = Quaternion.Euler(0, moveYaw, 0) * Vector3.forward;
            Vector3 right = Quaternion.Euler(0, moveYaw, 0) * Vector3.right;
            Vector3 wishDir = fwd * move.y + right * move.x;

            float targetSpeed = 0f;
            if (!canSprint || StanceLocked) sprint = false;
            IsSprinting = false;
            if (move.sqrMagnitude > 0.01f)
            {
                if (crouching) targetSpeed = crouchSpeed * crouchMultiplier;
                else if (sprint) { targetSpeed = sprintSpeed * sprintMultiplier; IsSprinting = true; }
                else if (walkHold || walkToggle) targetSpeed = walkSpeed;
                else targetSpeed = runSpeed;
                targetSpeed *= move.magnitude * speedMultiplier * externalSpeedMultiplier;
            }
            currentSpeed = Mathf.MoveTowards(currentSpeed, targetSpeed, acceleration * Time.deltaTime);

            if (StanceLocked)
            {
                // blocking: keep facing where the camera looks, strafe with A/D, back off with S
                Quaternion look = Quaternion.Euler(0f, camYaw, 0f);
                transform.rotation = Quaternion.Slerp(transform.rotation, look, 1f - Mathf.Exp(-turnSharpness * Time.deltaTime));
            }
            else if (wishDir.sqrMagnitude > 0.001f)
            {
                Quaternion look = Quaternion.LookRotation(wishDir.normalized, Vector3.up);
                transform.rotation = Quaternion.Slerp(transform.rotation, look, 1f - Mathf.Exp(-turnSharpness * Time.deltaTime));
            }
            else
            {
                // standing still: follow the camera only while the right mouse button is held
                if (rmb && grounded && !IsBusy && turnCooldown <= 0f)
                {
                    float delta = Mathf.DeltaAngle(transform.eulerAngles.y, camYaw);
                    if (Mathf.Abs(delta) > 3f && Mathf.Abs(delta) < turnInPlaceAngle)
                        transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.Euler(0f, camYaw, 0f), 1f - Mathf.Exp(-turnSharpness * 0.6f * Time.deltaTime));
                }
                TryTurnInPlace(camYaw, grounded);   // big swings (with the button held) play the turn animation
            }

            if (grounded && verticalVel < 0f) verticalVel = -2f;
            sinceJump += Time.deltaTime;
            // climbing / vaulting get first go at Space
            if (jump && TraversalJump != null && TraversalJump(grounded)) jump = false;
            if (ExternalControl) return;
            if (jump && grounded && !crouching && sinceJump > 0.3f)
            {
                verticalVel = Mathf.Sqrt(jumpHeight * -2f * gravity);
                sinceJump = 0f;
                if (animator) animator.SetTrigger(JumpId);
            }
            verticalVel += gravity * Time.deltaTime;

            Vector3 horizontal = (wishDir.sqrMagnitude > 0.001f ? wishDir.normalized : transform.forward) * currentSpeed;
            cc.Move((horizontal + Vector3.up * verticalVel) * Time.deltaTime);

            grounded = IsGrounded() && sinceJump > 0.1f;
            IsGroundedPublic = grounded;
            if (!grounded) { airTime += Time.deltaTime; groundCol = null; }

            // vertical speed while grounded tells stairs up from stairs down
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            vSpeed = Mathf.Lerp(vSpeed, (transform.position.y - lastY) / dt, 1f - Mathf.Exp(-8f * dt));
            lastY = transform.position.y;
            if (groundCol != stairsCheckedCol) { stairsCheckedCol = groundCol; }
            if (grounded && groundIsStairs && currentSpeed > 0.5f) { if (vSpeed > 0.15f) stairs = 1f; else if (vSpeed < -0.15f) stairs = -1f; }
            else stairs = 0f;

            if (animator)
            {
                animator.SetFloat(SpeedId, currentSpeed, 0.08f, Time.deltaTime);
                animator.SetBool(GroundedId, grounded);
                animator.SetBool(CrouchId, crouching);
                animator.SetBool(FreeFallId, !grounded && airTime > fallTimeout);
                animator.SetFloat(AirTimeId, airTime);   // value at touchdown picks normal vs hard landing
                if (sinceJump > 0.2f) animator.ResetTrigger(JumpId);
                if (hasMoveParams)
                {
                    Vector3 local = transform.InverseTransformDirection(horizontal);
                    animator.SetFloat(MoveXId, local.x, 0.1f, Time.deltaTime);
                    animator.SetFloat(MoveZId, local.z, 0.1f, Time.deltaTime);
                }
                if (hasStairsParam) animator.SetFloat(StairsId, stairs, 0.15f, Time.deltaTime);
            }
            if (grounded) airTime = 0f;
        }

        void OnControllerColliderHit(ControllerColliderHit hit)
        {
            if (hit.normal.y > 0.5f)
            {
                groundCol = hit.collider;
                // cache stairs check here instead of in Update()
                stairsCheckedCol = groundCol;
                groundIsStairs = groundCol != null && groundCol.GetComponentInParent<SmileStairs>() != null;
            }
        }

        // When standing still and the camera swings far behind the character, play a turn animation and face the camera direction.
        void TryTurnInPlace(float camYaw, bool grounded)
        {
            turnCooldown -= Time.deltaTime;
            if (!grounded || IsBusy || crouching || turnCooldown > 0f || animator == null) return;
            if (!SmileSurvival.Options.SmileInput.Held("free_look")) return;
            float delta = Mathf.DeltaAngle(transform.eulerAngles.y, camYaw);
            if (Mathf.Abs(delta) < turnInPlaceAngle) return;
            animator.CrossFadeInFixedTime(delta > 0 ? "TurnRight" : "TurnLeft", 0.15f, 0);
            turnCooldown = 0.9f;
            StartCoroutine(RotateOver(delta, 0.8f));
        }

        System.Collections.IEnumerator RotateOver(float delta, float time)
        {
            float t = 0f, done = 0f;
            while (t < time)
            {
                t += Time.deltaTime;
                float target = delta * Mathf.SmoothStep(0f, 1f, t / time);
                transform.Rotate(0f, target - done, 0f);
                done = target;
                yield return null;
            }
        }

        // CharacterController.isGrounded flickers on slopes and steps; also probe just below the feet.
        bool IsGrounded()
        {
            if (cc.isGrounded) return true;
            if (verticalVel > 0.1f) return false;
            Vector3 origin = transform.position + Vector3.up * (cc.radius + 0.05f);
            if (Physics.SphereCast(origin, cc.radius * 0.9f, Vector3.down, out var hit, 0.05f + groundCheckDistance, ~0, QueryTriggerInteraction.Ignore))
            {
                groundCol = hit.collider;
                return true;
            }
            return false;
        }

        public void SetCrouch(bool value)
        {
            if (!value && crouching)
            {
                // don't stand up into a ceiling
                Vector3 bottom = transform.position + Vector3.up * cc.radius;
                if (Physics.SphereCast(bottom, cc.radius * 0.9f, Vector3.up, out _, standHeight - cc.radius, ~0, QueryTriggerInteraction.Ignore))
                    return;
            }
            crouching = value;
            cc.height = crouching ? standHeight * 0.65f : standHeight;
            cc.center = new Vector3(cc.center.x, crouching ? standCenterY * 0.65f : standCenterY, cc.center.z);
        }
    }
}
