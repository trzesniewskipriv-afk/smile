using System.Collections.Generic;
using SmileCharacter;
using SmileSurvival.Options;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.UI;

namespace SmileFarm
{
    /// <summary>
    /// Alex's mech. Walk up to it and press E (the pick-up key) to climb into the glass cockpit; E again climbs out.
    ///  - Land: W/S walk forward/back, A/D turn, Shift run. The in-place walk cycle is sped up to match the ground speed.
    ///  - Water: once the mech is ~4 m under the surface it turns into an octopus submarine - the legs swing back and
    ///    wave like tentacles (<see cref="SFMechOctopus"/>). W/S swim, A/D turn, Space up, C / Ctrl down, Shift boost.
    ///    Walking out of the water on the lake bed switches back to legs.
    ///  - L toggles the headlights (they switch on by themselves when diving).
    /// Alex sits in the cockpit seat (Act_SitIdle) the whole time, his own movement / swimming / combat is paused.
    /// Put on the mech root (the object above SK_ISO_Mech); <see cref="EnsureOn"/> sets everything up.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CharacterController))]
    public class SFMechVehicle : MonoBehaviour
    {
        [Header("Land (m/s, deg/s)")]
        public float walkSpeed = 1.2f;      // Slow, heavy walk (~4 km/h)
        public float runSpeed = 2.6f;       // Heavy mechanical run (~9 km/h)
        public float backSpeed = 1.0f;
        public float turnSpeed = 16f;       // Heavier, slower turn
        public float acceleration = 1.2f;   // Slower to get going (heavy mass)
        public float gravity = -25f;
        [Tooltip("How far the in-place walk cycle carries the body per second at animator speed 1 (mech-local units). Higher = longer, slower steps.")]
        public float strideUnitsPerSecond = 3.2f;

        [Header("Heavy walk (body weight on every footfall)")]
        [Tooltip("Pace multiplier on walk/run speed, acceleration and the walk cycle (0.7 = 30% slower and heavier).")]
        [SerializeField] private float _heavyPace = 0.7f;
        [Tooltip("Spider strafe (hold Walk/Alt + A/D): sideways speed as a share of walk speed.")]
        [SerializeField] private float _strafeFactor = 0.8f;
        [Tooltip("Walk through the forest: trees in the way topple over, bushes get crushed (SmileTreeFelling).")]
        [SerializeField] private bool _fellTrees = true;
        [Tooltip("Camera shake per footfall while piloting (m). Landings shake twice as hard.")]
        [SerializeField] private float _stompShake = 0.18f;
        [SerializeField, Range(0f, 1f)] private float _stompVolume = 0.9f;

        [Header("Water / octopus")]
        public float swimSpeed = 6f;
        public float swimBoostSpeed = 11f;
        public float climbSpeed = 4f;
        public float swimTurnSpeed = 30f;
        public float swimAcceleration = 2.5f;
        [Tooltip("Mech centre this deep under the surface = octopus submarine mode.")]
        public float submergeDepth = 4f;
        [Tooltip("Highest the submarine floats: its centre stays this far under the surface.")]
        public float surfaceClearance = 2.2f;

        [Header("Pilot")]
        public float enterReach = 6f;
        [Tooltip("Alex's feet relative to the top of the seat cushion (metres, seat space).")]
        public Vector3 seatOffset = new Vector3(0f, -0.5f, 0.06f);
        [Tooltip("Deeper than this (metres) the hatch stays shut.")]
        public float maxExitDepth = 6f;
        public RuntimeAnimatorController drivingController;

        [Header("Camera")]
        public float camDistance = 24f;
        public float camMinDistance = 8f;
        public float camMaxDistance = 60f;
        public float camHeight = -1f;     // relative to the top of the mech

        [Header("Headlights")]
        public float headlightLumen = 14000f;
        public float headlightRange = 90f;

        /// <summary>Extra input from code (tests, cutscenes, an AI driver): x = forward, y = up/down, z = turn. Added to the keys.</summary>
        [System.NonSerialized] public Vector3 scriptedInput;
        [System.NonSerialized] public bool scriptedRun;

        public static SFMechVehicle Piloted { get; private set; }
        public bool IsPiloted => pilot != null;
        public bool Swimming { get; private set; }
        public float Depth { get; private set; }

        CharacterController cc;
        Animator anim;
        Transform visual, topBone, cushion, camProxy;
        SFMechOctopus octo;
        SFMechLegIK legIk;
        readonly List<Light> headlights = new List<Light>();
        bool lightsOn;

        // pilot state
        PlayerController pilot;
        CharacterController pilotCC;
        AlexTraversal pilotTraversal;
        readonly List<Behaviour> pausedOnPilot = new List<Behaviour>();
        ThirdPersonCamera camRig;
        Transform savedCamTarget;
        Vector3 savedCamOffset;
        float savedCamDist, savedCamMin, savedCamMax;
        int enterFrame;

        // motion
        float speed, verticalVel, yaw, swimBlend, pitchVis, rollVis;
        Vector3 swimVel;

        // heavy walk
        AudioSource stompSrc;
        float side, shake, nextLandStomp, lastStomp, treeTimer;

        /// <summary>Extra sideways input from code (-1 left .. 1 right), added to the strafe keys.</summary>
        [System.NonSerialized] public float scriptedStrafe;

        static readonly int MoveId = Animator.StringToHash("Move");
        static readonly int RateId = Animator.StringToHash("WalkRate");

        float Scale => transform.lossyScale.x;
        Vector3 Center => transform.TransformPoint(cc.center);

        // ------------------------------------------------------------------ setup
        /// <summary>Adds / configures everything the drivable mech needs on a mech root. Safe to call twice.</summary>
        public static SFMechVehicle EnsureOn(GameObject root, RuntimeAnimatorController controller)
        {
            var v = root.GetComponent<SFMechVehicle>();
            if (!v) v = root.AddComponent<SFMechVehicle>();
            if (controller) v.drivingController = controller;
            var c = root.GetComponent<CharacterController>();
            // mech-local units (the root's scale multiplies them): feet are ~0.67 under the root, body ~7.5 tall
            c.height = 7.5f;
            c.radius = 2.6f;
            c.center = new Vector3(0f, -0.67f + 3.75f, 0f);
            c.slopeLimit = 60f;
            c.stepOffset = 3.5f;     // longer legs step over rocks, logs and banks
            c.skinWidth = 0.15f;
            c.minMoveDistance = 0f;
            var sk = root.GetComponentInChildren<Animator>(true);
            if (sk && !sk.GetComponent<SFMechOctopus>()) sk.gameObject.AddComponent<SFMechOctopus>();
            if (sk && !sk.GetComponent<SFMechLegIK>()) sk.gameObject.AddComponent<SFMechLegIK>();
            return v;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            // the farm builder re-creates the mech, so make sure Alex's one is drivable whatever happened in the editor
            var cfg = SFMechCabin.Config;
            if (!cfg || string.IsNullOrEmpty(cfg.pilotMechName)) return;
            foreach (var lg in Object.FindObjectsByType<LODGroup>(FindObjectsInactive.Exclude))
            {
                var root = lg.transform.parent;
                if (root && root.name == cfg.pilotMechName && !root.GetComponent<SFMechVehicle>())
                    EnsureOn(root.gameObject, cfg.drivingController);
            }
        }

        void Awake()
        {
            cc = GetComponent<CharacterController>();
            anim = GetComponentInChildren<Animator>(true);
            visual = anim ? anim.transform : transform;
            octo = visual.GetComponent<SFMechOctopus>();
            if (!octo) octo = visual.gameObject.AddComponent<SFMechOctopus>();
            legIk = visual.GetComponent<SFMechLegIK>();
            if (!legIk) legIk = visual.gameObject.AddComponent<SFMechLegIK>();
            if (anim)
            {
                if (drivingController) anim.runtimeAnimatorController = drivingController;
                anim.applyRootMotion = false;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }
            foreach (var t in visual.GetComponentsInChildren<Transform>(true))
                if (t.name == "Top_M") { topBone = t; break; }

            // stand upright (it was parked leaning on the slope)
            yaw = transform.eulerAngles.y;
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);

            camProxy = new GameObject(name + "_CameraPivot").transform;   // scene root: the camera's own-collider filter uses .root
            BuildHeadlights();

            // 24 m of steel deserves to be heard from across the valley
            stompSrc = gameObject.AddComponent<AudioSource>();
            stompSrc.playOnAwake = false;
            stompSrc.spatialBlend = 1f;
            stompSrc.rolloffMode = AudioRolloffMode.Logarithmic;
            stompSrc.minDistance = 10f;
            stompSrc.maxDistance = 160f;
            stompSrc.dopplerLevel = 0f;
        }

        // the CharacterController only describes the body shape; the mech moves itself (see KinematicMove)
        void Start() { if (cc) cc.enabled = false; }

        void OnEnable()
        {
            LootActions.Intercept -= InterceptLoot; LootActions.Intercept += InterceptLoot;
            if (legIk) { legIk.FootPlanted -= OnFootPlanted; legIk.FootPlanted += OnFootPlanted; }
            SmileMapRuntime.SmileFallingTree.Crashed -= OnTreeCrashed; SmileMapRuntime.SmileFallingTree.Crashed += OnTreeCrashed;
        }
        void OnDisable()
        {
            LootActions.Intercept -= InterceptLoot;
            if (legIk) legIk.FootPlanted -= OnFootPlanted;
            SmileMapRuntime.SmileFallingTree.Crashed -= OnTreeCrashed;
            if (IsPiloted) ExitMech(force: true);
        }
        void OnDestroy() { if (camProxy) Destroy(camProxy.gameObject); }

        Transform Cushion()
        {
            if (cushion) return cushion;
            if (!topBone) return null;
            foreach (Transform c in topBone)
                if (c.name.StartsWith(SFMechCabin.InteriorName)) { cushion = c.Find("Seat/Cushion"); break; }
            return cushion;
        }

        void BuildHeadlights()
        {
            if (!topBone) return;
            Transform interior = null;
            foreach (Transform c in topBone) if (c.name.StartsWith(SFMechCabin.InteriorName)) interior = c;
            Transform parent = interior ? interior : topBone;
            for (int s = -1; s <= 1; s += 2)
            {
                var go = new GameObject(s < 0 ? "_Headlight_L" : "_Headlight_R");
                go.transform.SetParent(parent, false);
                go.transform.localPosition = interior ? new Vector3(0.78f * s, -0.35f, 0.62f) : Vector3.zero;
                go.transform.localRotation = Quaternion.Euler(12f, 8f * s, 0f);
                var l = go.AddComponent<Light>();
                if (!go.GetComponent<HDAdditionalLightData>()) go.AddComponent<HDAdditionalLightData>();
                l.type = LightType.Spot;
                l.spotAngle = 70f;
                l.innerSpotAngle = 35f;
                l.range = headlightRange;
                l.color = new Color(0.85f, 0.95f, 1f);
                l.lightUnit = LightUnit.Lumen;
                l.intensity = headlightLumen;
                l.shadows = LightShadows.None;
                l.renderingLayerMask = SmileMapRuntime.SmileCaveSystem.LightMaskWithCaves;   // light the flooded caves too
                l.enabled = false;
                headlights.Add(l);
            }
        }

        void SetLights(bool on)
        {
            lightsOn = on;
            foreach (var l in headlights) if (l) l.enabled = on;
        }

        // ------------------------------------------------------------------ enter / exit
        bool PlayerInReach(PlayerController p)
        {
            if (!p) return false;
            Vector3 a = p.transform.position, b = Center;
            float horiz = new Vector2(a.x - b.x, a.z - b.z).magnitude;
            float vert = Mathf.Abs(a.y - transform.position.y);
            return horiz <= cc.radius * Scale + enterReach && vert < 12f;
        }

        bool InterceptLoot(LootMove move)
        {
            if (move != LootMove.PickUp || IsPiloted || Piloted) return false;
            var p = FindPlayer();
            if (!PlayerInReach(p)) return false;
            EnterMech(p);
            return true;
        }

        static PlayerController cachedPlayer;
        static PlayerController FindPlayer()
        {
            if (!cachedPlayer) cachedPlayer = Object.FindAnyObjectByType<PlayerController>();
            return cachedPlayer;
        }

        public void EnterMech(PlayerController p)
        {
            if (!p || IsPiloted || !Cushion()) return;
            pilot = p;
            Piloted = this;
            enterFrame = Time.frameCount;

            // ForceExit hands control back to the walker and re-enables the controller, so it goes first
            pilotTraversal = p.GetComponent<AlexTraversal>();
            if (pilotTraversal) { pilotTraversal.ForceExit(); pilotTraversal.enabled = false; }
            p.ExternalControl = true;
            p.IsBusy = true;
            pilotCC = p.GetComponent<CharacterController>();
            if (pilotCC) pilotCC.enabled = false;

            pausedOnPilot.Clear();
            foreach (var typeName in new[] { "PlayerMelee", "EmoteWheel", "AlexAnimation" })
                if (p.GetComponent(typeName) is Behaviour b && b.enabled) { b.enabled = false; pausedOnPilot.Add(b); }

            var aa = AlexAnimation.Instance;
            if (aa) aa.StartActionLoop("Drive");
            else if (p.animator) p.animator.CrossFadeInFixedTime("Drive", 0.3f, 0);

            camRig = p.cameraRig ? p.cameraRig : p.GetComponent<ThirdPersonCamera>();
            if (camRig)
            {
                savedCamTarget = camRig.target; savedCamOffset = camRig.targetOffset;
                savedCamDist = camRig.distance; savedCamMin = camRig.minDistance; savedCamMax = camRig.maxDistance;
                UpdateCamProxy();
                camRig.target = camProxy;
                camRig.targetOffset = new Vector3(0f, camHeight, 0f);
                camRig.minDistance = camMinDistance; camRig.maxDistance = camMaxDistance;
                camRig.distance = camDistance;
            }
            speed = 0f; verticalVel = 0f; swimVel = Vector3.zero;
            SmileSurvival.SurvivalStats.InSealedVehicle = true;
            PlaceAlex();
            Hud.Show(true);
        }

        public bool ExitMech(bool force = false)
        {
            if (!IsPiloted) return false;
            if (!force && Swimming && Depth > maxExitDepth)
            {
                Hud.Flash($"Hatch locked - {Depth:0} m under water. Surface first (Space).");
                return false;
            }
            var p = pilot;
            Vector3 spot = FindExitSpot(p);
            pilot = null;
            Piloted = null;

            if (camRig)
            {
                camRig.target = savedCamTarget ? savedCamTarget : p.transform;
                camRig.targetOffset = savedCamOffset;
                camRig.minDistance = savedCamMin; camRig.maxDistance = savedCamMax; camRig.distance = savedCamDist;
            }
            p.transform.SetPositionAndRotation(spot, Quaternion.Euler(0f, yaw + 90f, 0f));
            Physics.SyncTransforms();
            foreach (var b in pausedOnPilot) if (b) b.enabled = true;
            pausedOnPilot.Clear();
            if (pilotTraversal) pilotTraversal.enabled = true;
            if (pilotCC) pilotCC.enabled = true;
            var aa = AlexAnimation.Instance;
            if (aa) aa.StopActionLoop();
            if (p.animator) p.animator.CrossFadeInFixedTime("Locomotion", 0.25f, 0);
            p.ResetVertical();
            p.ExternalControl = false;
            p.IsBusy = false;
            SmileSurvival.SurvivalStats.InSealedVehicle = false;
            Hud.Show(false);
            return true;
        }

        Vector3 FindExitSpot(PlayerController p)
        {
            Vector3 c = Center;
            float r = cc.radius * Scale + 1.8f;
            // first choice: dry ground (a beach, a ledge) within a few metres of the hatch, around the mech
            var water = SmileWaterVolume.At(c, out float waterTop);
            for (float extra = 0f; extra <= 14f; extra += 3.5f)
                for (int a = 0; a < 12; a++)
                {
                    Vector3 d = Quaternion.Euler(0f, a * 30f, 0f) * transform.forward;
                    Vector3 probe = c + d * (r + extra);
                    Vector3 from = new Vector3(probe.x, c.y + 10f, probe.z);
                    if (!Physics.Raycast(from, Vector3.down, out var h, 30f, ~0, QueryTriggerInteraction.Ignore)) continue;
                    if (h.transform.IsChildOf(transform) || h.transform.root == p.transform.root || h.normal.y < 0.6f) continue;
                    if (water != null && h.point.y < waterTop + 0.3f) continue;                 // under water: not dry
                    if (h.point.y > c.y + 6f) continue;                                         // too high to climb onto
                    if (!OnlySelf(h.point)) continue;                                           // no room to stand
                    return h.point + Vector3.up * 0.05f;
                }
            var dirs = new[] { transform.right, -transform.right, -transform.forward, transform.forward };
            foreach (var d in dirs)
            {
                Vector3 probe = c + d * r;
                if (Swimming || SmileWaterVolume.At(probe, out _) != null)
                {
                    if (SmileWaterVolume.At(probe, out float s) != null) return new Vector3(probe.x, s - 1.0f, probe.z);   // Alex swims
                }
                Vector3 from = new Vector3(probe.x, c.y + 8f, probe.z);
                foreach (var h in Physics.RaycastAll(from, Vector3.down, 40f, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (h.transform.IsChildOf(transform) || h.transform.root == p.transform.root) continue;
                    if (Physics.CheckCapsule(h.point + Vector3.up * 0.4f, h.point + Vector3.up * 1.5f, 0.3f, ~0, QueryTriggerInteraction.Ignore)
                        && !OnlySelf(h.point)) continue;
                    return h.point + Vector3.up * 0.05f;
                }
            }
            return transform.position + Vector3.up * (cc.height * Scale + 0.5f);   // on the roof as a last resort
        }

        bool OnlySelf(Vector3 point)
        {
            foreach (var col in Physics.OverlapCapsule(point + Vector3.up * 0.4f, point + Vector3.up * 1.5f, 0.3f, ~0, QueryTriggerInteraction.Ignore))
                if (!col.transform.IsChildOf(transform) && (!pilot || col.transform.root != pilot.transform.root)) return false;
            return true;
        }

        // ------------------------------------------------------------------ driving
        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            Depth = WaterDepth(out bool inWater);
            if (!Swimming && inWater && Depth > submergeDepth) EnterWater();
            else if (Swimming && (!inWater || (grounded && Depth < submergeDepth * 0.75f))) Swimming = false;

            float fwd = 0f, turn = 0f, vert = 0f, strafe = 0f; bool run = false;
            if (IsPiloted)
            {
                if (SmileInput.Held("move_forward")) fwd += 1f;
                if (SmileInput.Held("move_back")) fwd -= 1f;
                if (SmileInput.Held("move_right")) turn += 1f;
                if (SmileInput.Held("move_left")) turn -= 1f;
                if (SmileInput.Held("jump")) vert += 1f;
                if (SmileInput.Held("crouch")) vert -= 1f;
                run = SmileInput.Held("sprint") || scriptedRun;
                fwd = Mathf.Clamp(fwd + scriptedInput.x, -1f, 1f);
                vert = Mathf.Clamp(vert + scriptedInput.y, -1f, 1f);
                turn = Mathf.Clamp(turn + scriptedInput.z, -1f, 1f);
                // spider strafe: hold Walk (Alt) and A/D crab-walk sideways instead of turning
                if (!Swimming && SmileInput.Held("walk_hold")) { strafe = turn; turn = 0f; }
                strafe = Mathf.Clamp(strafe + scriptedStrafe, -1f, 1f);
                if (Time.frameCount > enterFrame + 1 && SmileInput.Down("pickup")) { if (ExitMech()) return; }
                if (Keyboard.current != null && Keyboard.current.lKey.wasPressedThisFrame) SetLights(!lightsOn);
            }
            else
            {
                var p = FindPlayer();
                Hud.Prompt(!Piloted && p && !p.IsBusy && PlayerInReach(p) ? $"[{SmileInput.Display("pickup")}]  Climb into the mech" : null, this);
                if (!Swimming && grounded)   // parked: stand still, all six feet on the slope
                {
                    Animate(0f, 1f); BlendOctopus(dt, 0f); TiltToGround(dt);
                    speed = side = 0f;
                    legIk.ikWeight = Mathf.MoveTowards(legIk.ikWeight, 1f, dt);
                    return;
                }
            }

            if (Swimming) DriveWater(dt, fwd, turn, vert, run);
            else DriveLand(dt, fwd, turn, strafe, run);
            BlendOctopus(dt, Swimming ? 1f : 0f);
            UpdateCaveLayer();
            if (IsPiloted) Hud.Status(Swimming, DisplayDepth, lightsOn, Mathf.Sqrt(speed * speed + side * side), swimVel.magnitude);
        }

        void EnterWater()
        {
            Swimming = true;
            swimVel = transform.forward * speed;
            if (IsPiloted && !lightsOn) SetLights(true);
            if (IsPiloted && camRig) camRig.distance = Mathf.Min(camRig.distance, 16f);   // murky water: pull the camera in
        }

        void DriveLand(float dt, float fwd, float turn, float strafe, bool run)
        {
            float target = (fwd > 0f ? fwd * (run ? runSpeed : walkSpeed) : fwd * backSpeed) * _heavyPace;
            // heavy mass: slow to get going, and even a stop takes a moment (no more 2x instant brake)
            speed = Mathf.MoveTowards(speed, target, acceleration * _heavyPace * dt * (Mathf.Abs(target) < Mathf.Abs(speed) ? 1.4f : 1f));
            float sideTarget = strafe * walkSpeed * _strafeFactor * _heavyPace * (run ? 1.6f : 1f);
            side = Mathf.MoveTowards(side, sideTarget, acceleration * _heavyPace * dt * (Mathf.Abs(sideTarget) < Mathf.Abs(side) ? 1.4f : 1f));
            yaw += turn * turnSpeed * dt * (Mathf.Abs(speed) > 0.1f ? 1f : 0.8f);
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);

            if (grounded) verticalVel = -2f; else verticalVel += gravity * dt;
            // the body brakes a little each time a tripod slams down, then surges into the next step
            float surge = 1f - 0.3f * (legIk ? legIk.Sink : 0f);
            Vector3 wantH = (transform.forward * speed + transform.right * side) * surge * dt;
            // terrain is followed by height (the controller ignores it, so terrain trees don't stop a 24 m mech);
            // refuse cliffs steeper than the slope limit
            if (wantH.sqrMagnitude > 1e-8f)
            {
                Vector3 probe = transform.position + wantH.normalized * (cc.radius * Scale);
                float h0 = TerrainHeight(probe), h1 = TerrainHeight(probe + wantH);
                float feet = transform.TransformPoint(cc.center).y - cc.height * 0.5f * Scale;
                bool onTerrain = h0 > float.MinValue && h0 < feet + cc.stepOffset * Scale + 1.5f;   // not under it in a cave
                if (onTerrain && h1 > float.MinValue && h1 - h0 > wantH.magnitude * Mathf.Tan(cc.slopeLimit * Mathf.Deg2Rad)) { wantH = Vector3.zero; speed *= 0.5f; }
            }
            KinematicMove(wantH, true);
            float fallSpeed = -verticalVel;
            KinematicMove(Vector3.up * verticalVel * dt, false);
            bool wasGrounded = grounded;
            grounded = SnapToGround(0f);
            if (grounded && !wasGrounded && fallSpeed > 4f) Landed(Mathf.Clamp01(fallSpeed / 15f));

            // bulldoze the forest: whatever stands in the body's path goes over, away from the mech (10x a second)
            treeTimer -= dt;
            float moving = Mathf.Sqrt(speed * speed + side * side);
            if (_fellTrees && treeTimer <= 0f && moving > 0.15f)
            {
                treeTimer = 0.1f;
                Vector3 vel = transform.forward * speed + transform.right * side;
                Vector3 feet = Center - Vector3.up * (cc.height * 0.5f * Scale);
                SmileMapRuntime.SmileTreeFelling.Smash(feet, cc.radius * Scale * 1.1f, vel, Mathf.Clamp01(moving / Mathf.Max(0.1f, runSpeed * _heavyPace)));
            }

            // legs are procedural now (SFMechLegIK): the clip only adds the idle breathing to the body
            Animate(0f, 1f);
            legIk.ikWeight = Mathf.MoveTowards(legIk.ikWeight, 1f, dt);
            TiltToGround(dt);
        }

        /// <summary>A tripod landed: one big clang for the three feet, not three little ones.</summary>
        void OnFootPlanted(int leg, Vector3 pos, float strength)
        {
            // a 2-tonne foot landing on a sapling: it doesn't stay a sapling (pushed outward, away from the body)
            if (_fellTrees && !Swimming) SmileMapRuntime.SmileTreeFelling.Smash(pos, 1.3f * Scale, pos - Center, strength * 0.6f);
            if (Time.time - lastStomp < 0.15f) return;
            lastStomp = Time.time;
            Footfall(strength, 1f);
        }

        /// <summary>One heavy foot down: clang (muffled under water) and a camera jolt for the pilot.</summary>
        void Footfall(float strength, float shakeMul)
        {
            float vol = _stompVolume * strength * (Depth > 0.5f ? 0.35f : 1f);
            SFHeavyStep.Stomp(stompSrc, transform.position, 0.85f + 0.15f * strength, vol);
            if (IsPiloted) shake = Mathf.Max(shake, _stompShake * strength * shakeMul);
        }

        /// <summary>A felled tree hit the ground nearby: the cockpit feels it (big trees more).</summary>
        void OnTreeCrashed(Vector3 pos, float height)
        {
            if (!IsPiloted) return;
            float d = Vector3.Distance(pos, Center);
            if (d > 45f) return;
            shake = Mathf.Max(shake, _stompShake * Mathf.Clamp01(height / 20f) * 1.5f * (1f - d / 45f));
        }

        /// <summary>Touched down after a fall or a dive: a big double thump.</summary>
        void Landed(float strength)
        {
            if (Time.time < nextLandStomp) return;
            nextLandStomp = Time.time + 1f;
            Footfall(Mathf.Max(0.6f, strength), 2f);
        }

        void DriveWater(float dt, float fwd, float turn, float vert, bool run)
        {
            yaw += turn * swimTurnSpeed * dt;
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            float top = fwd > 0f ? (run ? swimBoostSpeed : swimSpeed) : swimSpeed * 0.45f;
            Vector3 target = transform.forward * (fwd * top) + Vector3.up * (vert * climbSpeed);
            swimVel = Vector3.MoveTowards(swimVel, target, swimAcceleration * dt);
            if (Mathf.Abs(vert) < 0.01f) swimVel.y = Mathf.MoveTowards(swimVel.y, 0f, swimAcceleration * dt);   // neutral buoyancy

            Vector3 step = swimVel * dt;
            WaterDepth(out _, out float surfaceY);
            float maxY = surfaceY - surfaceClearance;
            if (Center.y + step.y > maxY) { step.y = Mathf.Min(0f, maxY - Center.y); swimVel.y = Mathf.Min(swimVel.y, 0f); }
            KinematicMove(step, false);
            bool wasGrounded = grounded;
            float sinkSpeed = -swimVel.y;
            grounded = SnapToGround(0.2f);   // the lake bed is terrain: don't swim through it
            if (grounded && !wasGrounded && sinkSpeed > 1.5f) Landed(Mathf.Clamp01(sinkSpeed / climbSpeed));   // settles on the lake bed in a cloud of silt
            side = 0f;
            speed = Vector3.Dot(swimVel, transform.forward);

            Animate(0f, 0.45f);
            legIk.ikWeight = Mathf.MoveTowards(legIk.ikWeight, 0f, dt);   // octopus takes the legs in water
            octo.speed01 = Mathf.Clamp01(new Vector2(swimVel.x, swimVel.z).magnitude / swimBoostSpeed);
            TiltVisual(dt, -swimVel.y / climbSpeed * 16f + Mathf.Sin(Time.time * 0.9f) * 2.5f + 4f, -turn * 7f);
        }

        /// <summary>Move the mech (and its pilot) somewhere else at once: feet on 'feet', facing 'yawDeg'.</summary>
        public void Teleport(Vector3 feet, float yawDeg)
        {
            cc.enabled = false;
            yaw = yawDeg;
            transform.SetPositionAndRotation(feet + Vector3.up * (0.67f * Scale), Quaternion.Euler(0f, yaw, 0f));
            speed = 0f; verticalVel = 0f; swimVel = Vector3.zero;
            Physics.SyncTransforms();
        }

        bool grounded;

        static float TerrainHeight(Vector3 p)
        {
            var t = TerrainAt(p);
            if (!t) return float.MinValue;
            // terrain holes (the blue hole in the lake, cave mouths) are not ground
            var td = t.terrainData; var o = t.transform.position;
            int hr = td.holesResolution;
            int hx = Mathf.Clamp((int)((p.x - o.x) / td.size.x * hr), 0, hr - 1), hz = Mathf.Clamp((int)((p.z - o.z) / td.size.z * hr), 0, hr - 1);
            if (td.IsHole(hx, hz)) return float.MinValue;
            return t.SampleHeight(p) + o.y;
        }

        static Terrain TerrainAt(Vector3 p)
        {
            foreach (var t in Terrain.activeTerrains)
            {
                var o = t.transform.position; var s = t.terrainData.size;
                if (p.x >= o.x && p.x <= o.x + s.x && p.z >= o.z && p.z <= o.z + s.z) return t;
            }
            return null;
        }

        // ------------------------------------------------------------------ kinematic mover
        // The CharacterController can't be told to ignore the TerrainCollider (whose tree colliders snag a 24 m mech),
        // so the mech moves itself: terrain = followed by height, everything else (buildings, rocks, cave walls) = capsule sweeps.
        // Trees it has knocked over count as forest too: once a log lies still the body ignores it (see IsRestingLog).
        static readonly RaycastHit[] sweepHits = new RaycastHit[64];   // roomy: a swath of ignored logs must not crowd out a real wall
        const float Skin = 0.08f;

        void Capsule(out Vector3 p1, out Vector3 p2, out float r, bool stepUp)
        {
            float s = Scale;
            r = cc.radius * s;
            Vector3 c = transform.TransformPoint(cc.center);
            // swimming the body lies flat (legs trailing behind): a ball around the body instead of the standing capsule
            float half = Swimming ? r : cc.height * 0.5f * s;
            float bottomLift = stepUp ? cc.stepOffset * s : 0f;
            float lo = c.y - half + r + bottomLift, hi = c.y + half - r;
            if (lo > hi) lo = hi;
            p1 = new Vector3(c.x, lo, c.z); p2 = new Vector3(c.x, hi, c.z);
        }

        bool Blocks(RaycastHit h)
        {
            var col = h.collider;
            if (!col || col.isTrigger || col is TerrainCollider) return false;
            if (col.transform.IsChildOf(transform)) return false;
            if (pilot && col.transform.root == pilot.transform.root) return false;
            var fp = FindPlayer(); if (fp && col.transform.root == fp.transform.root) return false;   // never shoved by Alex's ragdoll bones
            if (col.attachedRigidbody && !col.attachedRigidbody.isKinematic) return false;           // loose props get pushed by physics, not us
            if (IsRestingLog(col)) return false;                                                    // its own lumber never stops it
            return true;
        }

        // logs put back by a loaded save, by collider (they carry no script to ask, only a name)
        static readonly Dictionary<Collider, bool> s_savedLogs = new Dictionary<Collider, bool>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetSavedLogs() => s_savedLogs.Clear();

        /// <summary>
        /// A felled tree (SmileTreeFelling) that has come to rest. The mech walks through standing forest, so a log on the
        /// ground must not wall it in on the way back: the body skips it in every check (sweep, ground, depenetration)
        /// while the feet still find it and step on it (SFMechLegIK). A tree that is still toppling stays solid.
        /// </summary>
        static bool IsRestingLog(Collider col)
        {
            var rb = col.attachedRigidbody;
            if (rb) return rb.TryGetComponent(out SmileMapRuntime.SmileFallingTree tree) && !tree.enabled;
            // loaded from a save: no body, no script - just the "_Felled" name every log gets
            if (s_savedLogs.TryGetValue(col, out bool log)) return log;
            if (s_savedLogs.Count > 1024) s_savedLogs.Clear();
            for (Transform t = col.transform; t && !log; t = t.parent) log = t.name.EndsWith("_Felled", System.StringComparison.Ordinal);
            s_savedLogs[col] = log;
            return log;
        }

        /// <summary>Moves by 'delta', sliding along non-terrain colliders. stepUp: ignore low stuff under the knees (land walking).</summary>
        void KinematicMove(Vector3 delta, bool stepUp)
        {
            Depenetrate();
            for (int iter = 0; iter < 3; iter++)
            {
                float dist = delta.magnitude;
                if (dist < 1e-5f) break;
                Vector3 dir = delta / dist;
                Capsule(out var p1, out var p2, out float r, stepUp);
                int n = Physics.CapsuleCastNonAlloc(p1, p2, r * 0.97f, dir, sweepHits, dist + Skin, ~0, QueryTriggerInteraction.Ignore);
                float best = float.MaxValue; RaycastHit bestHit = default;
                for (int i = 0; i < n; i++)
                {
                    var h = sweepHits[i];
                    if (!Blocks(h)) continue;
                    if (h.distance <= 0f && h.point == Vector3.zero) continue;   // already overlapping: let it walk out
                    if (Vector3.Dot(h.normal, dir) > -0.05f) continue;            // surfaces we're moving away from
                    if (h.distance < best) { best = h.distance; bestHit = h; }
                }
                if (best == float.MaxValue) { transform.position += delta; break; }
                float move = Mathf.Max(0f, best - Skin);
                transform.position += dir * move;
                Vector3 rest = delta - dir * move;
                Vector3 n2 = bestHit.normal; if (stepUp) { n2.y = 0f; n2.Normalize(); }
                delta = Vector3.ProjectOnPlane(rest, n2);
            }
            Physics.SyncTransforms();
        }

        static readonly Collider[] overlapCols = new Collider[64];
        CapsuleCollider probe;

        /// <summary>If the body ended up inside a wall (teleport, tight squeeze), push it out the shortest way.</summary>
        void Depenetrate()
        {
            if (!probe)
            {
                var go = new GameObject("_MechBodyProbe");
                go.transform.SetParent(transform, false);
                go.layer = 2;                                        // Ignore Raycast: never hit by anyone's queries
                probe = go.AddComponent<CapsuleCollider>();
                probe.isTrigger = true;
            }
            Capsule(out var p1, out var p2, out float r, false);
            float s = Scale;
            probe.transform.position = (p1 + p2) * 0.5f;
            probe.transform.rotation = Quaternion.identity;
            probe.radius = r / s * 0.97f;
            probe.height = ((p2 - p1).magnitude + r * 2f) / s * 0.97f;
            probe.direction = 1; probe.center = Vector3.zero;
            int n = Physics.OverlapCapsuleNonAlloc(p1, p2, r * 0.97f, overlapCols, ~0, QueryTriggerInteraction.Ignore);
            Vector3 push = Vector3.zero;
            for (int i = 0; i < n; i++)
            {
                var col = overlapCols[i];
                if (!col || col.isTrigger || col is TerrainCollider || col.transform.IsChildOf(transform)) continue;
                if (pilot && col.transform.root == pilot.transform.root) continue;
                if (IsRestingLog(col)) continue;   // a log under the knees is not a wall to be squeezed out of
                if (Physics.ComputePenetration(probe, probe.transform.position, probe.transform.rotation, col, col.transform.position, col.transform.rotation, out var dir, out float dist))
                    push += dir * (dist + 0.02f);
            }
            if (push.sqrMagnitude > 1e-6f) { transform.position += Vector3.ClampMagnitude(push, 3f); Physics.SyncTransforms(); }
        }

        /// <summary>Highest ground under the mech: terrain (by height) or any other collider (bridges, cave floors).</summary>
        float GroundHeight()
        {
            Vector3 p = transform.position;
            float feet = transform.TransformPoint(cc.center).y - cc.height * 0.5f * Scale;
            float reachUp = cc.stepOffset * Scale + 1.5f;
            // average a few terrain points under the body so the big mech doesn't jitter on bumps.
            // Terrain far ABOVE the feet means we're under it (in a cave): that's a roof, not ground.
            float r = cc.radius * Scale * 0.6f, g = 0f; int n = 0;
            foreach (var o in new[] { Vector3.zero, transform.forward * r, -transform.forward * r, transform.right * r, -transform.right * r })
            {
                float h = TerrainHeight(p + o);
                if (h > float.MinValue && h < feet + reachUp) { g += h; n++; }
            }
            g = n > 0 ? g / n : float.MinValue;

            Capsule(out var p1, out _, out float rad, false);
            float probeUp = cc.stepOffset * Scale;
            int k = Physics.SphereCastNonAlloc(p1 + Vector3.up * probeUp, rad * 0.8f, Vector3.down, sweepHits, probeUp + 40f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < k; i++)
            {
                var h = sweepHits[i];
                if (!Blocks(h) || h.normal.y < 0.5f) continue;
                if (h.distance <= 0f && h.point == Vector3.zero) continue;
                if (h.point.y > g) g = h.point.y;
            }
            return g;
        }

        /// <summary>Keeps the feet (bottom of the capsule) on / above the ground. Returns true when standing on it.</summary>
        bool SnapToGround(float clearance)
        {
            Vector3 p = transform.position;
            float g = GroundHeight();
            if (g == float.MinValue) return false;
            float bottom = transform.TransformPoint(cc.center).y - cc.height * 0.5f * Scale;
            float floor = g + clearance;
            // walking downhill: stay glued to the ground instead of hopping off every bump
            bool stick = !Swimming && grounded && bottom - floor < 1.2f * Scale && verticalVel <= 0f;
            if (bottom > floor + 0.05f && !stick) return false;
            transform.position = p + Vector3.up * (floor - bottom);
            Physics.SyncTransforms();
            if (verticalVel < 0f) verticalVel = -2f;
            if (swimVel.y < 0f) swimVel.y = 0f;
            return true;
        }



        void Animate(float move, float rate)
        {
            if (!anim || !anim.runtimeAnimatorController) return;
            anim.SetFloat(MoveId, move, 0.25f, Time.deltaTime);
            anim.SetFloat(RateId, rate, 0.25f, Time.deltaTime);
        }

        void BlendOctopus(float dt, float target)
        {
            swimBlend = Mathf.MoveTowards(swimBlend, target, dt / 1.4f);
            if (octo) octo.weight = Mathf.SmoothStep(0f, 1f, swimBlend);
        }

        /// <summary>Slope under the mech as pitch / roll (deg), sampled out by the feet rather than at the body centre.</summary>
        bool GroundTilt(out float pitch, out float roll)
        {
            pitch = roll = 0f;
            Vector3 p = transform.position;
            float feet = transform.TransformPoint(cc.center).y - cc.height * 0.5f * Scale;
            float reachUp = cc.stepOffset * Scale + 1.5f;
            float r = cc.radius * Scale * 1.3f;
            float hC = TerrainHeight(p), hF = TerrainHeight(p + transform.forward * r), hB = TerrainHeight(p - transform.forward * r);
            float hR = TerrainHeight(p + transform.right * r), hL = TerrainHeight(p - transform.right * r);
            if (hC == float.MinValue || hF == float.MinValue || hB == float.MinValue || hR == float.MinValue || hL == float.MinValue) return false;
            float lo = Mathf.Min(hC, Mathf.Min(Mathf.Min(hF, hB), Mathf.Min(hR, hL)));
            if (lo > feet + reachUp) return false;   // terrain far above the feet is a cave roof, not ground
            // only a sane stance: on a cliff a 30 deg lean already looks extreme
            float dz = Mathf.Clamp((hF - hB) / (2f * r), -0.58f, 0.58f);
            float dx = Mathf.Clamp((hR - hL) / (2f * r), -0.58f, 0.58f);
            pitch = -Mathf.Atan(dz) * Mathf.Rad2Deg;
            roll = Mathf.Atan(dx) * Mathf.Rad2Deg;
            return true;
        }

        /// <summary>Tilt the body to the ground under it (parked on a hillside: all six feet touch, none hover).</summary>
        void TiltToGround(float dt)
        {
            // on legs the walker fits the lower half to the ground itself (and keeps the cabin level): body stays upright here
            if (legIk && legIk.Ready && legIk.ikWeight > 0.01f) { TiltVisual(dt, 0f, 0f); return; }
            if (GroundTilt(out float pitch, out float roll)) TiltVisual(dt, pitch, roll);
            else TiltVisual(dt, 0f, 0f);
        }

        /// <summary>Pitch / roll the body around its centre (the controller capsule stays upright).</summary>
        void TiltVisual(float dt, float pitch, float roll)
        {
            float k = 1f - Mathf.Exp(-2.5f * dt);
            pitchVis = Mathf.Lerp(pitchVis, pitch, k);
            rollVis = Mathf.Lerp(rollVis, roll, k);
            Quaternion r = Quaternion.Euler(pitchVis, 0f, rollVis);
            Vector3 c = cc.center;
            visual.localRotation = r;
            visual.localPosition = c - r * c;
        }

        float WaterDepth(out bool inWater) => WaterDepth(out inWater, out _);
        float WaterDepth(out bool inWater, out float surfaceY)
        {
            var w = SmileWaterVolume.At(Center, out surfaceY);
            inWater = w != null;
            DisplayDepth = inWater ? surfaceY - Center.y + w.extraDepth : 0f;   // flooded caves: counted from the lake surface
            return inWater ? surfaceY - Center.y : 0f;
        }

        public float DisplayDepth { get; private set; }

        // ------------------------------------------------------------------ cave lighting
        // The caves sit on their own light layer so the sun can't shine through 100 m of rock. The mech (and Alex in it)
        // switch onto that layer underground, otherwise they'd glow in sunlight in a pitch-black cave.
        bool onCaveLayer;
        readonly List<(Renderer r, uint mask)> layerBackup = new List<(Renderer, uint)>();
        void UpdateCaveLayer()
        {
            bool under = SmileMapRuntime.SmileCaveSystem.IsUnderground(Center);
            if (under == onCaveLayer) return;
            onCaveLayer = under;
            if (under)
            {
                layerBackup.Clear();
                var list = new List<Renderer>(GetComponentsInChildren<Renderer>(true));   // Alex is handled by SmileCaveSystem
                foreach (var r in list) { layerBackup.Add((r, r.renderingLayerMask)); r.renderingLayerMask = SmileMapRuntime.SmileCaveSystem.CaveRenderingMask; }
            }
            else
            {
                foreach (var (r, m) in layerBackup) if (r) r.renderingLayerMask = m;
                layerBackup.Clear();
            }
        }

        // ------------------------------------------------------------------ late: seat + camera
        void LateUpdate()
        {
            if (!IsPiloted) return;
            PlaceAlex();
            UpdateCamProxy();
        }

        void PlaceAlex()
        {
            var seat = Cushion();
            if (!pilot || !seat) return;
            Vector3 up = seat.up, fwd = Vector3.ProjectOnPlane(seat.forward, up).normalized;
            Quaternion rot = Quaternion.LookRotation(fwd, up);
            Vector3 cushionTop = seat.TransformPoint(0f, 0.5f, 0f);
            pilot.transform.SetPositionAndRotation(cushionTop + rot * seatOffset, rot);
        }

        void UpdateCamProxy()
        {
            if (!camProxy) return;
            Vector3 jolt = Vector3.zero;
            if (shake > 0.0005f)
            {
                // mostly vertical: the whole cockpit drops onto the leg, then rattles out
                jolt = new Vector3(Random.Range(-0.4f, 0.4f), Random.Range(-1f, 0.3f), Random.Range(-0.4f, 0.4f)) * shake;
                shake = Mathf.MoveTowards(shake, 0f, Time.deltaTime * Mathf.Max(0.05f, _stompShake) * 4f);
            }
            camProxy.position = Center + Vector3.up * (cc.height * 0.5f * Scale) + jolt;
        }

        // ------------------------------------------------------------------ HUD
        static class Hud
        {
            static Canvas canvas;
            static Text prompt, help, status, flash;
            static float flashUntil;
            static Object promptOwner;

            static void Ensure()
            {
                if (canvas) return;
                var go = new GameObject("_MechHUD");
                Object.DontDestroyOnLoad(go);
                canvas = go.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 40;
                var scaler = go.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920, 1080);
                prompt = Make(go.transform, "Prompt", new Vector2(0.5f, 0f), new Vector2(0f, 230f), 30, TextAnchor.MiddleCenter);
                help = Make(go.transform, "Help", new Vector2(0.5f, 1f), new Vector2(0f, -112f), 22, TextAnchor.MiddleCenter);
                status = Make(go.transform, "Status", new Vector2(0.5f, 1f), new Vector2(0f, -72f), 30, TextAnchor.MiddleCenter);
                flash = Make(go.transform, "Flash", new Vector2(0.5f, 0.5f), new Vector2(0f, -140f), 30, TextAnchor.MiddleCenter);
                flash.color = new Color(1f, 0.55f, 0.2f);
                Show(false);
            }

            static Text Make(Transform parent, string name, Vector2 anchor, Vector2 pos, int size, TextAnchor align)
            {
                var go = new GameObject(name, typeof(RectTransform));
                go.transform.SetParent(parent, false);
                var rt = (RectTransform)go.transform;
                rt.anchorMin = rt.anchorMax = anchor; rt.pivot = new Vector2(0.5f, 0.5f);
                rt.anchoredPosition = pos; rt.sizeDelta = new Vector2(1600f, 60f);
                var t = go.AddComponent<Text>();
                t.font = LootHUD.DefaultFont(); t.fontSize = size; t.alignment = align;
                t.color = new Color(0.25f, 0.95f, 1f);
                var o = go.AddComponent<Outline>(); o.effectColor = new Color(0f, 0f, 0f, 0.8f); o.effectDistance = new Vector2(2f, -2f);
                t.raycastTarget = false;
                return t;
            }

            public static void Prompt(string text, Object owner)
            {
                if (text == null && promptOwner != owner) return;
                Ensure();
                promptOwner = text != null ? owner : null;
                prompt.text = text ?? "";
                prompt.enabled = text != null;
            }

            public static void Show(bool piloting)
            {
                if (!canvas && !piloting) return;   // hiding a HUD that doesn't exist: don't build one (scene teardown leak)
                Ensure();
                prompt.enabled = false;
                help.enabled = status.enabled = piloting;
                if (!piloting) flash.enabled = false;
            }

            public static void Status(bool swimming, float depth, bool lights, float landSpeed, float swimSpeed)
            {
                Ensure();
                string e = SmileInput.Display("pickup");
                help.text = swimming
                    ? $"W/S swim   A/D turn   Space up   C down   Shift boost   L lights {(lights ? "ON" : "off")}   {e} climb out (near the surface)"
                    : $"W/S walk   A/D turn   {SmileInput.Display("walk_hold")}+A/D strafe   Shift run   L lights {(lights ? "ON" : "off")}   {e} climb out";
                status.text = swimming
                    ? $"OCTOPUS MODE   depth {Mathf.Max(0f, depth):0} m   {swimSpeed * 3.6f:0} km/h"
                    : $"MECH   {Mathf.Abs(landSpeed) * 3.6f:0} km/h";
                status.color = swimming ? new Color(0.35f, 0.75f, 1f) : new Color(0.25f, 0.95f, 1f);
                if (flash.enabled && Time.time > flashUntil) flash.enabled = false;
            }

            public static void Flash(string text)
            {
                Ensure();
                flash.text = text; flash.enabled = true; flashUntil = Time.time + 3f;
            }
        }
    }
}
