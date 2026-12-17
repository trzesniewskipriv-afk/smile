using System;
using UnityEngine;
using UnityEngine.InputSystem;
using SmileSurvival.Options;

namespace SmileCharacter
{
    /// <summary>A root-motion clip used for a traversal move; delta/length are measured from the clip by the setup tool.</summary>
    [Serializable]
    public class RootClip
    {
        public string state;
        [Tooltip("Total root movement of the clip in Alex's local space (x right, y up, z forward).")]
        public Vector3 delta;
        public float length = 1f;
    }

    /// <summary>
    /// Swimming, wall climbing, ladders, vaulting / mantling for Alex.
    ///  - Water: SmileWaterVolume boxes. Deeper than swimStartDepth = swim (WASD, Shift faster).
    ///  - Walls: colliders with SmileClimbable. Space facing the wall = grab; WASD climb; C let go; Space jump off.
    ///    Climbing up past the top of the wall pulls Alex over the edge.
    ///  - Ladders: SmileLadder. Walk into one from below = climb; at the top press C to climb down.
    ///  - Space while running at a low obstacle = vault (thin) or mantle (onto it, up to ~2.2 m).
    /// Root-motion one-shots are "warped": the clip's own motion is scaled per axis so it ends exactly on the ledge/landing spot.
    /// </summary>
    [RequireComponent(typeof(PlayerController))]
    public class AlexTraversal : MonoBehaviour
    {
        public enum Mode { None, Swim, Climb, Ladder, Warp }

        public PlayerController pc;
        public Animator animator;
        public ThirdPersonCamera cameraRig;

        [Header("Speeds (measured from the clips by the setup tool)")]
        public float swimSpeed = 1.3f;
        public float swimSprintSpeed = 2.1f;
        public float climbUpSpeed = 0.55f;
        public float climbDownSpeed = 0.6f;
        public float climbSideSpeed = 0.55f;
        public float ladderSpeed = 0.85f;
        [Header("Stamina (climbing costs effort)")]
        [Tooltip("Stamina needed to grab a wall.")] public float climbStartStamina = 15f;
        [Tooltip("Stamina per second while moving on a wall.")] public float climbStaminaMove = 9f;
        [Tooltip("Stamina per second while just hanging on a wall.")] public float climbStaminaHang = 4f;
        [Tooltip("Stamina per second while moving on a ladder (lighter than walls).")] public float ladderStaminaMove = 3f;

        [Header("Swim")]
        [Tooltip("Water this deep above the feet starts swimming.")] public float swimStartDepth = 1.3f;
        [Tooltip("Feet this far below the surface while swimming (head above water).")] public float floatDepth = 1.4f;
        [Tooltip("Water shallower than this = walk out.")] public float swimExitDepth = 1.05f;

        [Header("Climb")]
        public float wallDistance = 0.32f;
        public float grabReach = 0.9f;
        public LayerMask probeMask = ~0;

        [Header("Vault / mantle (Space while running)")]
        public float vaultMinHeight = 0.45f;
        public float vaultMaxHeight = 1.25f;
        public float mantleMaxHeight = 2.2f;

        [Header("Root-motion one-shots (filled by the setup tool)")]
        public RootClip hangStart = new RootClip { state = "ClimbHangStart", delta = new Vector3(0f, 1.2f, 0.1f), length = 1.23f };
        public RootClip climbTop = new RootClip { state = "ClimbTop", delta = new Vector3(0f, 1.7f, 0.6f), length = 1.13f };
        public RootClip mantle = new RootClip { state = "ClimbFromRun", delta = new Vector3(0f, 1.6f, 1.6f), length = 1.77f };
        public RootClip vault = new RootClip { state = "Vault", delta = new Vector3(0f, 0f, 2.2f), length = 1.17f };
        public RootClip ladderStart = new RootClip { state = "LadderStart", delta = new Vector3(0f, 0.6f, 0.3f), length = 2.03f };
        public RootClip ladderTop = new RootClip { state = "LadderTop", delta = new Vector3(0f, 1.8f, 0.6f), length = 4f };

        public Mode Current { get; private set; }

        CharacterController cc;
        Vector3 wallNormal, swimVel;
        float waterSurface, heave, animatorRate, nextRipple;
        public float SwimVelocity { get; private set; }
        public bool SwimBurst { get; private set; }
        static readonly int SwimState = Animator.StringToHash("Swim");
        Transform leftHand, rightHand;
        bool leftWet, rightWet;

        void EndStroke()
        {
            if (Current == Mode.Swim && animator) animator.speed = animatorRate;
            SwimVelocity = 0f;
            SwimBurst = false;
        }

        void OnDisable()
        {
            if (Current == Mode.Swim && pc) ExitSwim();
        }

        // Sample the final pose, so each hand makes contact on its own timeline.
        void LateUpdate()
        {
            if (Current != Mode.Swim || Time.deltaTime <= 0f) return;
            Contact(leftHand, ref leftWet);
            Contact(rightHand, ref rightWet);
        }

        void Contact(Transform hand, ref bool submerged)
        {
            if (!hand) return;
            float depth = waterSurface - hand.position.y;
            if (depth < -0.035f) submerged = false;
            if (depth < 0f || submerged) return;
            submerged = true;
            if (depth < 0.32f)
                SmileWater.SmileWaterRipples.Spawn(hand.position, 0.85f, 0.32f);
        }
        SmileLadder ladder;

        // warp state
        Vector3 warpScale, warpLinear, warpTarget;
        float warpStart, warpEnd;
        Action warpDone;

        static readonly int SwimmingId = Animator.StringToHash("Swimming");
        static readonly int ClimbingId = Animator.StringToHash("Climbing");
        static readonly int OnLadderId = Animator.StringToHash("OnLadder");
        static readonly int ClimbXId = Animator.StringToHash("ClimbX");
        static readonly int ClimbYId = Animator.StringToHash("ClimbY");
        static readonly int SpeedId = Animator.StringToHash("Speed");
        static readonly int MoveXId = Animator.StringToHash("MoveX");
        static readonly int MoveZId = Animator.StringToHash("MoveZ");

        void Awake()
        {
            if (pc == null) pc = GetComponent<PlayerController>();
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (cameraRig == null) cameraRig = GetComponent<ThirdPersonCamera>();
            cc = GetComponent<CharacterController>();
            pc.TraversalJump = TryJumpAction;
            if (animator && animator.isHuman)
            {
                leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            }
        }

        void Update()
        {
            var stats = SmileSurvival.SurvivalStats.Instance;
            if (stats != null) stats.holdingOn = Current == Mode.Climb || Current == Mode.Ladder;   // no stamina regen while hanging on
            if (stats != null && stats.dead) { if (Current != Mode.None) ForceExit(); return; }
            float dt = Time.deltaTime;
            switch (Current)
            {
                case Mode.None: CheckEnterWater(); if (Current == Mode.None) CheckLadderMount(); break;
                case Mode.Swim: UpdateSwim(dt); break;
                case Mode.Climb: UpdateClimb(dt); break;
                case Mode.Ladder: UpdateLadder(dt); break;
                case Mode.Warp: UpdateWarp(dt); break;
            }
        }

        /// <summary>Leave any traversal mode at once (death, respawn, teleport).</summary>
        public void ForceExit()
        {
            EndStroke();
            if (animator)
            {
                animator.SetBool(SwimmingId, false); animator.SetBool(ClimbingId, false); animator.SetBool(OnLadderId, false);
            }
            ladder = null; warpDone = null;
            Current = Mode.None;
            cc.enabled = true;
            pc.ExternalControl = false;
            pc.ResetVertical();
        }

        // ------------------------------------------------------------------ input helpers
        Vector2 MoveInput()
        {
            var kb = Keyboard.current;
            if (kb == null || pc.InputBlocked) return Vector2.zero;
            Vector2 m = Vector2.zero;
            if (SmileInput.Held("move_forward")) m.y += 1;
            if (SmileInput.Held("move_back")) m.y -= 1;
            if (SmileInput.Held("move_right")) m.x += 1;
            if (SmileInput.Held("move_left")) m.x -= 1;
            return Vector2.ClampMagnitude(m, 1f);
        }

        static bool Pressed(Key k) => Keyboard.current != null && Keyboard.current[k].wasPressedThisFrame;
        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }

        Vector3 CamRelative(Vector2 m)
        {
            float yaw = cameraRig != null ? cameraRig.Yaw : transform.eulerAngles.y;
            Quaternion q = Quaternion.Euler(0f, yaw, 0f);
            return q * new Vector3(m.x, 0f, m.y);
        }

        void Face(Vector3 dir, float t = 1f)
        {
            dir = Flat(dir);
            if (dir.sqrMagnitude < 0.0001f) return;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir.normalized, Vector3.up), Mathf.Clamp01(t));
        }

        bool Blocked(Vector3 standPoint) =>
            Physics.CheckCapsule(standPoint + Vector3.up * (cc.radius + 0.08f), standPoint + Vector3.up * (cc.height - cc.radius),
                cc.radius * 0.85f, probeMask, QueryTriggerInteraction.Ignore);

        // ------------------------------------------------------------------ Space (called by PlayerController)
        bool TryJumpAction(bool grounded)
        {
            if (Current != Mode.None) return true;               // traversal owns Space
            if (pc.IsBusy || pc.IsCrouching) return false;
            if (ProbeClimbable(out RaycastHit hit))
            {
                var st = SmileSurvival.SurvivalStats.Instance;
                if (st != null && (st.Exhausted || st.stamina < climbStartStamina)) { SmileSurvival.UI.SurvivalUI.Instance?.Toast("Too tired to climb"); return true; }
                StartClimb(hit, grounded); return true;
            }
            if (grounded && pc.CurrentSpeed > 2.5f && TryVaultOrMantle()) return true;
            return false;
        }

        // ------------------------------------------------------------------ swimming
        void CheckEnterWater()
        {
            if (!cc.enabled || pc.ExternalControl || SmileSurvival.SurvivalStats.InSealedVehicle) return;
            var w = SmileWaterVolume.At(transform.position + Vector3.up * 0.1f, out float s);
            if (w == null || s - transform.position.y < swimStartDepth) return;
            waterSurface = s;
            Current = Mode.Swim;
            animatorRate = animator.speed;
            heave = Mathf.Clamp(cc.velocity.y * 0.16f, -1.6f, 0f);
            leftWet = rightWet = true;
            nextRipple = 0.42f;
            SmileWater.SmileWaterRipples.Spawn(transform.position, 2.25f, 0.56f);
            animator.SetFloat(SpeedId, Mathf.Min(pc.CurrentSpeed, swimSpeed));
            pc.SetCrouch(false);
            pc.ExternalControl = true;
            swimVel = Flat(transform.forward) * Mathf.Min(pc.CurrentSpeed, swimSprintSpeed);
            animator.SetBool(SwimmingId, true);
        }

        void UpdateSwim(float dt)
        {
            if (dt <= 0f) return;
            var w = SmileWaterVolume.At(transform.position + Vector3.up * floatDepth * 0.5f, out float s);
            if (!cc.enabled || SmileSurvival.SurvivalStats.InSealedVehicle || w == null) { ExitSwim(); return; }
            waterSurface = s;
            Vector2 m = MoveInput();
            Vector3 wish = CamRelative(m);
            bool moving = wish.sqrMagnitude > 0.01f;
            bool sprint = !pc.InputBlocked && SmileInput.SprintActive(moving);
            bool fast = moving && pc.canSprint && sprint;
            if (moving) Face(wish, 1f - Mathf.Exp(-6f * dt));
            float alignment = Mathf.Clamp01(Vector3.Dot(transform.forward, wish));
            float target = (fast ? swimSprintSpeed : swimSpeed) * pc.speedMultiplier * alignment;
            swimVel = Vector3.MoveTowards(swimVel, wish * target, (moving ? 3.4f : 2.7f) * dt);

            // Damped buoyancy, with a small independent swell while treading.
            var pose = animator.GetCurrentAnimatorStateInfo(0);
            bool stroking = pose.shortNameHash == SwimState;
            float phase = stroking ? pose.normalizedTime * 4f * Mathf.PI : 0f;
            float bob = 0.032f * Mathf.Sin(Time.time * 2.45f) + 0.022f * Mathf.Sin(phase);
            float y = Mathf.SmoothDamp(transform.position.y, s - floatDepth + 0.045f + bob, ref heave, 0.22f, 3f, dt);
            Vector3 before = transform.position;
            cc.Move(swimVel * dt + Vector3.up * (y - before.y));
            SwimVelocity = Flat(transform.position - before).magnitude / Mathf.Max(dt, 0.0001f);
            SwimBurst = fast && SwimVelocity > 0.25f;
            float stroke = Mathf.Clamp01(SwimVelocity / Mathf.Max(0.1f, swimSpeed));
            float rate = 1f + 0.32f * Mathf.InverseLerp(swimSpeed, swimSprintSpeed, SwimVelocity);
            if (stroking) animator.speed = Mathf.MoveTowards(animator.speed, animatorRate * rate, dt * 1.6f);
            animator.SetFloat(SpeedId, 1.3f * Mathf.SmoothStep(0f, 1f, stroke), 0.14f, dt);
            animator.SetFloat(MoveXId, 0f, 0.1f, dt);
            animator.SetFloat(MoveZId, SwimVelocity, 0.12f, dt);

            nextRipple -= dt;
            if (nextRipple <= 0f)
            {
                nextRipple = Mathf.Lerp(1.45f, 0.39f, stroke);
                Vector3 trail = transform.position - transform.forward * (0.32f * stroke);
                SmileWater.SmileWaterRipples.Spawn(trail, 1.1f + stroke, 0.15f + 0.24f * stroke);
            }

            // shallow enough to stand -> walk out
            if (Physics.Raycast(transform.position + Vector3.up * 0.6f, Vector3.down, out var g, 3f, probeMask, QueryTriggerInteraction.Ignore)
                && waterSurface - g.point.y < swimExitDepth)
                ExitSwim();
        }

        void ExitSwim()
        {
            EndStroke();
            if (animator) animator.SetBool(SwimmingId, false);
            Current = Mode.None;
            pc.ExternalControl = false;
            pc.ResetVertical();
        }

        // ------------------------------------------------------------------ wall climbing
        bool ProbeClimbable(out RaycastHit hit)
        {
            Vector3 o = transform.position + Vector3.up * 1.3f;
            return Physics.Raycast(o, transform.forward, out hit, grabReach, probeMask, QueryTriggerInteraction.Ignore)
                   && Mathf.Abs(hit.normal.y) < 0.45f
                   && hit.collider.GetComponentInParent<SmileClimbable>() != null;
        }

        void StartClimb(RaycastHit hit, bool fromGround)
        {
            wallNormal = Flat(hit.normal).normalized;
            pc.SetCrouch(false);
            Face(-wallNormal);
            animator.SetBool(ClimbingId, true);
            animator.SetFloat(ClimbXId, 0f); animator.SetFloat(ClimbYId, 0f);
            Vector3 onWall = hit.point + wallNormal * wallDistance;
            if (fromGround)
            {
                Vector3 target = new Vector3(onWall.x, transform.position.y + Mathf.Max(0.5f, hangStart.delta.y), onWall.z);
                PlayWarp(hangStart, target, () =>
                {
                    Current = Mode.Climb; pc.ExternalControl = true; cc.enabled = false;
                    animator.CrossFadeInFixedTime("Climb", 0.15f, 0);
                });
            }
            else
            {
                Current = Mode.Climb; pc.ExternalControl = true; cc.enabled = false;
                transform.position = new Vector3(onWall.x, transform.position.y, onWall.z);
                animator.CrossFadeInFixedTime("Climb", 0.2f, 0);
            }
        }

        void UpdateClimb(float dt)
        {
            Vector2 m = MoveInput();
            var st = SmileSurvival.SurvivalStats.Instance;
            if (st != null)
            {
                float use = (m.sqrMagnitude > 0.01f ? climbStaminaMove : climbStaminaHang) * dt;
                st.stamina = Mathf.Max(0f, st.stamina - use);
                if (st.stamina <= 0.5f) { SmileSurvival.UI.SurvivalUI.Instance?.Toast("Your grip gives out!"); StopClimb(); return; }
                if (st.stamina < 15f) SmileSurvival.Hints.Show("climb_stamina", "Climbing drains <b>stamina</b>. Find a ledge or let go (C) before it runs out.");
            }
            animator.SetFloat(ClimbXId, m.x, 0.1f, dt);
            animator.SetFloat(ClimbYId, m.y, 0.1f, dt);
            float cx = animator.GetFloat(ClimbXId), cy = animator.GetFloat(ClimbYId);

            Vector3 right = Vector3.Cross(Vector3.up, -wallNormal).normalized;
            Vector3 delta = Vector3.up * cy * (cy > 0f ? climbUpSpeed : climbDownSpeed) * dt + right * cx * climbSideSpeed * dt;
            Vector3 next = transform.position + delta;

            // keep hands on the wall: probe at chest height of the next position
            Vector3 chest = next + Vector3.up * 1.2f;
            if (Physics.Raycast(chest + wallNormal * 0.5f, -wallNormal, out var hit, 1.4f, probeMask, QueryTriggerInteraction.Ignore)
                && Mathf.Abs(hit.normal.y) < 0.6f && hit.collider.GetComponentInParent<SmileClimbable>() != null)
            {
                wallNormal = Vector3.Slerp(wallNormal, Flat(hit.normal).normalized, 1f - Mathf.Exp(-10f * dt)).normalized;
                Vector3 p = hit.point + wallNormal * wallDistance;
                transform.position = new Vector3(p.x, next.y, p.z);
                Face(-wallNormal, 1f - Mathf.Exp(-10f * dt));
            }
            else if (cy > 0.1f && TryClimbTop()) return;
            else if (cy < 0f) transform.position += Vector3.up * delta.y;    // wall ends sideways/above: only allow going down

            // reached the ground while climbing down
            if (cy < -0.1f && Physics.Raycast(transform.position + Vector3.up * 0.2f, Vector3.down, 0.35f, probeMask, QueryTriggerInteraction.Ignore))
            {
                StopClimb();
                animator.CrossFadeInFixedTime("Locomotion", 0.25f, 0);
                return;
            }
            if (Pressed(Key.C) || Pressed(Key.LeftCtrl)) { StopClimb(); return; }                       // let go -> fall
            if (Pressed(Key.Space)) { transform.position += wallNormal * 0.3f; StopClimb(); }           // push off
        }

        bool TryClimbTop()
        {
            // wall ends just above the hands and there is walkable ground on top with room to stand
            Vector3 head = transform.position + Vector3.up * 1.9f;
            if (Physics.Raycast(head, -wallNormal, 0.9f, probeMask, QueryTriggerInteraction.Ignore)) return false;
            Vector3 from = transform.position + Vector3.up * 2.7f - wallNormal * 0.7f;
            if (!Physics.Raycast(from, Vector3.down, out var top, 1.7f, probeMask, QueryTriggerInteraction.Ignore) || top.normal.y < 0.6f) return false;
            if (Blocked(top.point)) return false;
            PlayWarp(climbTop, top.point, () => animator.SetBool(ClimbingId, false));
            return true;
        }

        void StopClimb()
        {
            animator.SetBool(ClimbingId, false);
            Current = Mode.None;
            cc.enabled = true;
            pc.ExternalControl = false;
            pc.ResetVertical();
        }

        // ------------------------------------------------------------------ ladders
        void CheckLadderMount()
        {
            if (!pc.IsGroundedPublic || pc.IsBusy || SmileLadder.All.Count == 0) return;
            Vector2 m = MoveInput();
            Vector3 p = transform.position;
            foreach (var l in SmileLadder.All)
            {
                if (l == null) continue;
                // bottom: at the foot of the ladder, walking into it
                if (p.y < l.BottomY + 0.6f && l.HorizontalDistance(p) < 0.6f && m.y > 0.5f
                    && Vector3.Dot(Flat(transform.forward).normalized, -l.Forward) > 0.6f)
                { MountBottom(l); return; }
                // top: standing at the top edge, press C
                if (Mathf.Abs(p.y - l.TopY) < 0.7f && Vector3.Distance(Flat(p), Flat(l.TopExit)) < 1.2f && Pressed(Key.C))
                { MountTop(l); return; }
            }
        }

        void MountBottom(SmileLadder l)
        {
            ladder = l;
            pc.SetCrouch(false);
            Face(-l.Forward);
            animator.SetBool(OnLadderId, true);
            animator.SetFloat(ClimbYId, 0f);
            Vector3 target = l.AxisPoint(transform.position.y + Mathf.Clamp(ladderStart.delta.y, 0.1f, 1.2f));
            PlayWarp(ladderStart, target, () =>
            {
                Current = Mode.Ladder; pc.ExternalControl = true; cc.enabled = false;
                animator.CrossFadeInFixedTime("Ladder", 0.15f, 0);
            });
        }

        void MountTop(SmileLadder l)
        {
            ladder = l;
            pc.SetCrouch(false);
            Current = Mode.Ladder; pc.ExternalControl = true; cc.enabled = false;
            transform.rotation = Quaternion.LookRotation(-l.Forward, Vector3.up);
            transform.position = l.AxisPoint(l.TopY - 1.75f);
            animator.SetBool(OnLadderId, true);
            animator.SetFloat(ClimbYId, 0f);
            animator.CrossFadeInFixedTime("Ladder", 0.3f, 0);
        }

        void UpdateLadder(float dt)
        {
            if (ladder == null) { EndLadder(); return; }
            Vector2 m = MoveInput();
            var st = SmileSurvival.SurvivalStats.Instance;
            if (st != null && Mathf.Abs(m.y) > 0.1f) st.stamina = Mathf.Max(0f, st.stamina - ladderStaminaMove * dt);   // ladders are easy, but not free
            animator.SetFloat(ClimbYId, m.y, 0.08f, dt);
            float cy = animator.GetFloat(ClimbYId);          // also drives the clip speed (negative = plays backwards)

            float y = Mathf.Max(ladder.BottomY, transform.position.y + cy * ladderSpeed * dt);
            Vector3 axis = ladder.AxisPoint(y);
            transform.position = Vector3.Lerp(new Vector3(transform.position.x, y, transform.position.z), axis, 1f - Mathf.Exp(-12f * dt));
            Face(-ladder.Forward, 1f - Mathf.Exp(-10f * dt));

            if (cy > 0.1f && transform.position.y + 1.75f >= ladder.TopY)
            {
                var exit = ladder.TopExit;
                PlayWarp(ladderTop, exit, () => { animator.SetBool(OnLadderId, false); ladder = null; });
                return;
            }
            if (cy < -0.1f && transform.position.y <= ladder.BottomY + 0.02f)
            {
                EndLadder();
                animator.CrossFadeInFixedTime("Locomotion", 0.3f, 0);
                return;
            }
            if (Pressed(Key.Space)) { var f = ladder.Forward; EndLadder(); transform.position += f * 0.35f; }
        }

        void EndLadder()
        {
            animator.SetBool(OnLadderId, false);
            ladder = null;
            Current = Mode.None;
            cc.enabled = true;
            pc.ExternalControl = false;
            pc.ResetVertical();
        }

        // ------------------------------------------------------------------ vault / mantle
        bool TryVaultOrMantle()
        {
            Vector3 f = Flat(transform.forward).normalized;
            Vector3 feet = transform.position;
            if (!Physics.Raycast(feet + Vector3.up * 0.35f, f, out var wall, 1.8f, probeMask, QueryTriggerInteraction.Ignore)
                || Mathf.Abs(wall.normal.y) > 0.4f) return false;
            if (!Physics.Raycast(wall.point + f * 0.25f + Vector3.up * (mantleMaxHeight + 0.4f), Vector3.down, out var top,
                    mantleMaxHeight + 0.4f, probeMask, QueryTriggerInteraction.Ignore)) return false;

            float h = top.point.y - feet.y;
            if (h < vaultMinHeight || h > mantleMaxHeight) return false;

            if (h <= vaultMaxHeight)
            {
                // thin obstacle: land behind it
                Vector3 probe = wall.point + f * 1.3f + Vector3.up * (h + 0.5f);
                if (Physics.Raycast(probe, Vector3.down, out var land, h + 2.5f, probeMask, QueryTriggerInteraction.Ignore)
                    && land.point.y < top.point.y - 0.2f && land.normal.y > 0.6f && !Blocked(land.point))
                {
                    PlayWarp(vault, land.point, null);
                    return true;
                }
            }
            // thick obstacle / ledge: climb onto it
            Vector3 stand = top.point + f * 0.3f;
            if (top.normal.y > 0.6f && !Blocked(stand)) { PlayWarp(mantle, stand, null); return true; }
            return false;
        }

        // ------------------------------------------------------------------ warped root motion
        void PlayWarp(RootClip clip, Vector3 target, Action done)
        {
            Current = Mode.Warp;
            pc.ExternalControl = true;
            cc.enabled = false;
            warpTarget = target;
            warpDone = done;
            float len = Mathf.Max(0.25f, clip.length);
            Vector3 want = Quaternion.Inverse(transform.rotation) * (target - transform.position);
            warpScale = new Vector3(Ratio(want.x, clip.delta.x), Ratio(want.y, clip.delta.y), Ratio(want.z, clip.delta.z));
            // axes the clip doesn't move on (or moves the wrong way) are interpolated linearly instead
            warpLinear = new Vector3(warpScale.x == 0f ? want.x / len : 0f, warpScale.y == 0f ? want.y / len : 0f, warpScale.z == 0f ? want.z / len : 0f);
            warpStart = Time.time;
            warpEnd = Time.time + len * 0.95f;
            animator.CrossFadeInFixedTime(clip.state, 0.12f, 0, 0f);
        }

        static float Ratio(float want, float clip)
        {
            if (Mathf.Abs(clip) < 0.05f || Mathf.Abs(want) < 0.02f || Mathf.Sign(want) != Mathf.Sign(clip)) return 0f;
            return Mathf.Clamp(want / clip, 0.25f, 3f);
        }

        void UpdateWarp(float dt)
        {
            float t = Mathf.InverseLerp(warpStart, warpEnd, Time.time);
            if (t > 0.75f) transform.position = Vector3.MoveTowards(transform.position, warpTarget, 1.5f * dt);   // remove leftover error
            if (Time.time < warpEnd) return;

            if ((transform.position - warpTarget).sqrMagnitude < 0.36f) transform.position = warpTarget;
            Current = Mode.None;
            cc.enabled = true;
            pc.ExternalControl = false;
            pc.ResetVertical();
            var d = warpDone; warpDone = null;
            d?.Invoke();
        }

        /// <summary>Root motion from the Animator (via AlexRootMotion on the model).</summary>
        public void OnRootMotion(Vector3 dp, Quaternion dr)
        {
            if (Current == Mode.Warp)
            {
                Vector3 local = Quaternion.Inverse(transform.rotation) * dp;
                Vector3 moved = Vector3.Scale(local, warpScale) + warpLinear * Time.deltaTime;
                transform.position += transform.rotation * moved;
                return;
            }
            if (Current != Mode.None || animator == null || !cc.enabled) return;
            // one-shots tagged "RootMotion" on the base layer (dodge, door...) move the capsule with collisions
            var info = animator.IsInTransition(0) ? animator.GetNextAnimatorStateInfo(0) : animator.GetCurrentAnimatorStateInfo(0);
            if (info.IsTag("RootMotion"))
            {
                cc.Move(new Vector3(dp.x, 0f, dp.z));
                transform.rotation *= dr;
            }
        }
    }
}
