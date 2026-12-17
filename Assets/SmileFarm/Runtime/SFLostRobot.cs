using UnityEngine;

namespace SmileFarm
{
    /// <summary>
    /// A lost but friendly robot from the mad scientist's past. It wanders around its home area, stops to look
    /// around ("where am I?"), sometimes turns a slow confused circle with its head tilted, and comes over to greet
    /// the player with a happy wiggle. Put this on an empty parent; the robot model is the child (the model keeps its
    /// own rotation and scale). No NavMesh needed: it follows the terrain and avoids water, steep slopes and colliders.
    /// An outside brain (SmileMind) can take the wheel with <see cref="SetMindGoal(Vector3, float, MindPose, float, Vector3)"/>:
    /// the robot then walks where the mind says and holds the pose it asks for. Without a mind it wanders on its own.
    /// At start it gets a solid capsule body (runtime only, nothing saved in the scene): walls, houses, other robots and
    /// Alex push it back, and Alex's CharacterController bumps into it. No more ghost robots.
    /// </summary>
    [DisallowMultipleComponent]
    public class SFLostRobot : MonoBehaviour
    {
        public enum Mode { Walker, Hover, Roller }

        [Header("Movement")]
        public Mode mode = Mode.Walker;
        [Tooltip("Centre of the wander area (world). Zero = where the robot starts.")]
        public Vector3 home;
        public float roamRadius = 45f;
        public float speed = 1.1f;
        public float turnSpeed = 110f;
        [Tooltip("Hover mode: height above the ground.")]
        public float hoverHeight = 1.6f;
        [Tooltip("Walker / Roller: pivot height above the ground.")]
        public float groundOffset = 0f;
        public float maxSlope = 30f;
        public float waterLevel = 40.4f;

        [Header("Personality")]
        public float bob = 0.06f;
        public float waddle = 5f;

        [Header("Heavy walk (walkers)")]
        [Tooltip("Pace multiplier on walk speed and the walk animation (0.7 = 30% slower, heavier). Big robots get a bit extra.")]
        [SerializeField] private float _heavyPace = 0.7f;
        [Tooltip("How deep the body sinks on each footfall, per metre of robot height.")]
        [SerializeField] private float _stompSink = 0.04f;
        [Tooltip("Side roll onto the planted foot (deg).")]
        [SerializeField] private float _weightShift = 4f;
        [Tooltip("Forward nod on each footfall (deg).")]
        [SerializeField] private float _stompNod = 2.5f;
        [Range(0f, 1f)] public float curiosity = 0.7f;
        public float greetRadius = 10f;
        public Transform head;
        public Transform model;
        public AudioClip[] beeps;

        [Header("Performance")]
        [Tooltip("Beyond this distance from the player the robot thinks and moves at a reduced rate (it is far away / out of view).")]
        public float farDistance = 90f;
        [Tooltip("Updates per second when far away.")]
        public float farRate = 5f;

        [Header("Solid body")]
        [Tooltip("Give the robot a capsule at start (sized from its model) so Alex, walls, houses and other robots block it.")]
        [SerializeField] private bool _solid = true;
        [Tooltip("Capsule radius in metres. 0 = measured from the model.")]
        [SerializeField] private float _bodyRadius = 0f;

        [Header("Animator (auto-detected when empty)")]
        public string speedParam = "";
        public string moveBool = "";

        enum State { Idle, Walk, Look, Spin, Greet }

        State state;
        float stateTime, t, phase, yaw, lookYaw, curSpeed, greetCooldown, nextBeep, headYaw, headRoll, targetHeadRoll, playerCheck;
        Vector3 target;
        Animator anim;
        bool hasSpeed, hasMove;
        Transform player;
        AudioSource audioSrc;
        Quaternion headBase = Quaternion.identity, modelBase = Quaternion.identity;
        int speedHash, moveHash;
        float farAccum, blockCheck;
        bool blockedCached;

        // heavy walk: one step per stride, stride and weight from the robot's height
        float gaitPhase, robotHeight = 1.5f, stride = 0.7f, heaviness, animPace = 1f;
        int lastStep;
        Renderer[] renderers;

        // one shared player lookup for all robots (there are ~40 of them)
        static Transform s_player;
        static float s_nextPlayerSearch;

        // solid body: a capsule on the wrapper, pushed out of whatever it walks into
        CapsuleCollider _body;
        float _bodyR, _bodyBottom, _bodyTop;   // radius, local bottom / top height above the pivot
        static readonly Collider[] s_overlap = new Collider[16];
        static readonly RaycastHit[] s_cast = new RaycastHit[8];
        static readonly System.Collections.Generic.HashSet<Collider> s_robotBodies = new System.Collections.Generic.HashSet<Collider>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { s_robotBodies.Clear(); s_player = null; s_nextPlayerSearch = 0f; }

        // ------------------------------------------------------------------ SmileMind hook
        /// <summary>What the robot does once it reaches the mind's goal.</summary>
        public enum MindPose
        {
            Look,     // looks around ("where am I?")
            Idle,     // stands still
            Face,     // turns to face the face point (Alex, the fire, a friend, the sun)
            Wiggle,   // faces the face point and does the happy greeting wiggle
            Cower,    // stands still and trembles
            Off       // battery flat: frozen, head drooped, hover robots land
        }

        bool mindControlled, mindArrived, animFrozen;
        Vector3 mindTarget, mindFace, detour;
        float mindSpeedMul = 1f, mindArrive = 1.5f, detourTime;
        MindPose mindPose;

        /// <summary>True while an outside brain is steering this robot.</summary>
        public bool MindControlled => mindControlled;
        /// <summary>True once the robot stands within the arrive distance of the mind's goal.</summary>
        public bool MindArrived => mindArrived;
        /// <summary>Current ground speed (m/s).</summary>
        public float CurrentSpeed => curSpeed;
        /// <summary>
        /// Set by the mind while it leads the robot along a way it has worked out itself (out of a door, round a wall):
        /// the robot then walks straight at each goal and leaves its own side-stepping alone.
        /// </summary>
        public bool MindLed { get; set; }

        /// <summary>
        /// Walk to <paramref name="target"/> (stopping within <paramref name="arrive"/> metres), then hold <paramref name="pose"/>
        /// facing <paramref name="face"/>. Safe to call every think: a moving target just updates the goal.
        /// </summary>
        public void SetMindGoal(Vector3 target, float speedMul, MindPose pose, float arrive, Vector3 face)
        {
            Vector3 d = target - mindTarget; d.y = 0f;
            // a new goal (not just the same one nudged a little): walk again and forget the old detour
            if (!mindControlled || d.sqrMagnitude > Mathf.Max(1f, arrive * arrive)) { mindArrived = false; detourTime = 0f; }
            if (!mindControlled) state = State.Idle;
            mindControlled = true;
            mindTarget = target;
            mindFace = face;
            mindSpeedMul = Mathf.Max(0f, speedMul);
            mindPose = pose;
            mindArrive = Mathf.Max(0.3f, arrive);
            if (pose != MindPose.Off && pose != MindPose.Cower) targetHeadRoll = 0f;
        }

        /// <summary>Same as the full overload, facing the target itself.</summary>
        public void SetMindGoal(Vector3 target, float speedMul, MindPose pose, float arrive = 1.5f)
            => SetMindGoal(target, speedMul, pose, arrive, target);

        /// <summary>Hands the robot back to its own random wandering.</summary>
        public void ClearMindGoal()
        {
            if (!mindControlled) return;
            mindControlled = false;
            MindLed = false;
            mindArrived = false;
            detourTime = 0f;
            targetHeadRoll = 0f;
            Enter(State.Idle, Random.Range(0.5f, 2f));
        }

        /// <summary>Dry land, above the water and not too steep for this robot.</summary>
        public bool IsWalkable(Vector3 p) => Walkable(p);

        /// <summary>A random walkable point within <paramref name="radius"/> of <paramref name="centre"/> (or the centre).</summary>
        public Vector3 RandomPointNear(Vector3 centre, float radius)
        {
            for (int i = 0; i < 14; i++)
            {
                Vector2 c = Random.insideUnitCircle * radius;
                var p = new Vector3(centre.x + c.x, 0f, centre.z + c.y);
                if (Walkable(p)) return p;
            }
            return centre;
        }

        void Start()
        {
            if (home == Vector3.zero) home = transform.position;
            if (!model && transform.childCount > 0) model = transform.GetChild(0);
            if (model) modelBase = model.localRotation;
            if (head) headBase = head.localRotation;
            yaw = transform.eulerAngles.y;
            phase = Random.value * 100f;
            anim = GetComponentInChildren<Animator>();
            if (anim)
            {
                anim.applyRootMotion = false;
                // Animator culling judges visibility by SkinnedMeshRenderers only. Most robots are rigid parts on bones
                // (plain MeshRenderers), so any culling mode freezes them for good: they must always animate.
                anim.cullingMode = anim.GetComponentInChildren<SkinnedMeshRenderer>(true) != null
                    ? AnimatorCullingMode.CullUpdateTransforms
                    : AnimatorCullingMode.AlwaysAnimate;
                if (anim.runtimeAnimatorController) DetectParams();
            }
            audioSrc = GetComponent<AudioSource>();
            if (!audioSrc && ((beeps != null && beeps.Length > 0) || mode == Mode.Walker))   // walkers need a speaker for their stomps
            {
                audioSrc = gameObject.AddComponent<AudioSource>();
                audioSrc.spatialBlend = 1f;
                audioSrc.minDistance = 2f;
                audioSrc.maxDistance = 25f;
                audioSrc.playOnAwake = false;
                audioSrc.volume = 0.5f;
            }
            nextBeep = Random.Range(4f, 15f);
            BuildBody();
            SetupHeavyWalk();
            Enter(State.Idle, Random.Range(0.5f, 3f));
        }

        /// <summary>Stride, weight and animation pace from the robot's size: a 5 m giant lumbers, a 60 cm bot still trots a bit.</summary>
        void SetupHeavyWalk()
        {
            robotHeight = _body ? Mathf.Max(0.4f, _bodyTop) : 1.5f;
            heaviness = Mathf.Clamp01((robotHeight - 0.8f) / 4f);
            stride = Mathf.Clamp(robotHeight * 0.45f, 0.3f, 3f);
            animPace = mode == Mode.Walker ? Mathf.Clamp(Mathf.Lerp(_heavyPace + 0.1f, _heavyPace - 0.1f, heaviness), 0.3f, 1f) : 1f;
            if (anim) anim.speed = animPace;
            if (audioSrc && mode == Mode.Walker) audioSrc.maxDistance = Mathf.Max(audioSrc.maxDistance, 25f + 45f * heaviness);
        }

        void OnDestroy()
        {
            if (_body) s_robotBodies.Remove(_body);
        }

        static bool IsMindPart(Transform t, Transform root)
        {
            for (; t && t != root; t = t.parent) if (t.name.StartsWith("Mind")) return true;   // eye screen / solar lid
            return false;
        }

        /// <summary>
        /// Measures the model and puts a capsule (plus a kinematic Rigidbody) on the wrapper. Walkers keep the bottom
        /// 30 cm free so they step over pebbles and planks instead of bumping into them like a Roomba.
        /// </summary>
        void BuildBody()
        {
            if (!_solid) return;
            _body = GetComponent<CapsuleCollider>();
            if (!_body)
            {
                Renderer[] rs = GetComponentsInChildren<Renderer>();
                Bounds b = default;
                bool any = false;
                for (int i = 0; i < rs.Length; i++)
                {
                    Renderer r = rs[i];
                    if (!r.enabled || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                    if (IsMindPart(r.transform, transform)) continue;
                    if (any) b.Encapsulate(r.bounds); else { b = r.bounds; any = true; }
                }
                if (!any) return;

                Vector3 local = transform.InverseTransformPoint(b.center);
                float lo = b.min.y - transform.position.y, hi = b.max.y - transform.position.y;
                lo += mode == Mode.Hover ? 0f : Mathf.Min(0.3f, (hi - lo) * 0.25f);
                float r0 = _bodyRadius > 0f ? _bodyRadius
                    : Mathf.Clamp(0.45f * Mathf.Min(b.size.x, b.size.z) + 0.1f, 0.25f, 2.5f);

                _body = gameObject.AddComponent<CapsuleCollider>();
                _body.direction = 1;
                _body.radius = r0;
                _body.height = Mathf.Max(hi - lo, r0 * 2f);
                _body.center = new Vector3(local.x, (lo + hi) * 0.5f, local.z);
            }
            _bodyR = _body.radius;
            _bodyBottom = _body.center.y - _body.height * 0.5f;
            _bodyTop = _body.center.y + _body.height * 0.5f;

            // moving colliders want a kinematic Rigidbody (cheaper for PhysX, and Alex's CharacterController bumps into it)
            Rigidbody rb = GetComponent<Rigidbody>();
            if (!rb) rb = gameObject.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            rb.interpolation = RigidbodyInterpolation.None;
            s_robotBodies.Add(_body);
        }

        /// <summary>
        /// Pushes the robot (horizontally) out of anything its capsule overlaps at <paramref name="pos"/>: walls, houses,
        /// rocks, other robots (each robot takes half the shove) and people (CharacterControllers, i.e. Alex).
        /// Returns how far walls and robots pushed it - people don't count, bumping into Alex isn't "being blocked".
        /// </summary>
        float ResolveCollisions(ref Vector3 pos, Quaternion rot)
        {
            if (!_body) return 0f;
            float pushed = 0f;
            float half = Mathf.Max(0f, _body.height * 0.5f - _bodyR);
            Vector3 c = pos + rot * _body.center;
            int n = Physics.OverlapCapsuleNonAlloc(c - Vector3.up * half, c + Vector3.up * half, _bodyR, s_overlap,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider col = s_overlap[i];
                if (!col || col == _body || col is TerrainCollider) continue;
                if (col is CharacterController cc) { PushFromPerson(ref pos, rot, cc); continue; }
                Rigidbody arb = col.attachedRigidbody;
                if (arb && !arb.isKinematic) continue;            // loose props get shoved, not us
                if (col.transform.IsChildOf(transform)) continue; // our own parts
                Transform ct = col.transform;
                if (!Physics.ComputePenetration(_body, pos, rot, col, ct.position, ct.rotation, out Vector3 dir, out float dist)) continue;
                Vector3 flat = new Vector3(dir.x, 0f, dir.z);
                float fl = flat.magnitude;
                if (fl < 0.2f) continue;                          // a floor above or below us, not a wall
                float move = Mathf.Min(dist / fl, 1f) * (s_robotBodies.Contains(col) ? 0.5f : 1f);
                pos += flat / fl * move;
                pushed += move;
            }
            return pushed;
        }

        /// <summary>CharacterControllers aren't supported by ComputePenetration, so people get a simple cylinder test.</summary>
        void PushFromPerson(ref Vector3 pos, Quaternion rot, CharacterController cc)
        {
            Vector3 c = pos + rot * _body.center;
            Bounds pb = cc.bounds;
            if (pb.max.y < c.y - _body.height * 0.5f || pb.min.y > c.y + _body.height * 0.5f) return;
            Vector3 d = c - pb.center; d.y = 0f;
            float minDist = _bodyR + pb.extents.x + 0.02f;
            float dist = d.magnitude;
            if (dist >= minDist) return;
            Vector3 dir = dist > 0.001f ? d / dist : rot * Vector3.back;
            pos += dir * (minDist - dist);
        }

        /// <summary>Would a sphere the robot's width hit something solid walking <paramref name="dist"/> m along <paramref name="dir"/>?</summary>
        bool HitsSomething(Vector3 dir, float dist)
        {
            float r = _body ? Mathf.Min(_bodyR, 1f) * 0.9f : 0.4f;
            Vector3 o = transform.position + Vector3.up * (_body ? Mathf.Min(_bodyBottom + r, _bodyTop) : 0.6f);
            int n = Physics.SphereCastNonAlloc(o, r, dir, s_cast, dist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider c = s_cast[i].collider;
                if (c is TerrainCollider || c is CharacterController) continue;   // Alex isn't a wall to detour round
                Rigidbody rb = c.attachedRigidbody;
                if (rb && !rb.isKinematic) continue;
                if (c.transform.IsChildOf(transform)) continue;
                return true;
            }
            return false;
        }

        void DetectParams()
        {
            foreach (var p in anim.parameters)
            {
                string n = p.name.ToLowerInvariant();
                if (p.type == AnimatorControllerParameterType.Float && string.IsNullOrEmpty(speedParam) &&
                    (n.Contains("speed") || n == "forward" || n.Contains("velocity") || n == "move" || n == "vertical"))
                    speedParam = p.name;
                if (p.type == AnimatorControllerParameterType.Bool && string.IsNullOrEmpty(moveBool) &&
                    (n.Contains("walk") || n.Contains("move") || n.Contains("run")))
                    moveBool = p.name;
            }
            foreach (var p in anim.parameters)
            {
                if (p.name == speedParam && p.type == AnimatorControllerParameterType.Float) hasSpeed = true;
                if (p.name == moveBool && p.type == AnimatorControllerParameterType.Bool) hasMove = true;
            }
            speedHash = Animator.StringToHash(speedParam ?? "");
            moveHash = Animator.StringToHash(moveBool ?? "");
        }

        void Enter(State s, float time)
        {
            state = s;
            stateTime = time;
            if (s == State.Look) lookYaw = yaw;
            if (s == State.Walk) target = PickTarget();
        }

        void NextAction()
        {
            float r = Random.value;
            if (r < 0.55f) Enter(State.Walk, Random.Range(8f, 20f));
            else if (r < 0.8f) Enter(State.Look, Random.Range(2.5f, 5f));
            else if (r < 0.9f) Enter(State.Spin, Random.Range(2f, 4f));
            else Enter(State.Idle, Random.Range(1.5f, 4f));
            targetHeadRoll = Random.value < 0.4f ? Random.Range(-18f, 18f) : 0f;   // the puzzled head tilt
        }

        Vector3 PickTarget()
        {
            for (int i = 0; i < 14; i++)
            {
                Vector2 c = Random.insideUnitCircle * roamRadius;
                var p = new Vector3(home.x + c.x, 0f, home.z + c.y);
                if (Walkable(p)) return p;
            }
            return home;
        }

        bool Walkable(Vector3 p)
        {
            if (!SFTerrain.Sample(p.x, p.z, out float g)) return false;
            if (g < waterLevel) return false;
            if (mode != Mode.Hover && SFTerrain.SlopeDeg(p.x, p.z) > maxSlope) return false;
            return true;
        }

        bool Blocked() => HitsSomething(Quaternion.Euler(0f, yaw, 0f) * Vector3.forward, 2f + (_body ? _bodyR : 0f));

        void FindPlayer()
        {
            playerCheck = 2f;
            if (player) return;
            if (!s_player && Time.unscaledTime >= s_nextPlayerSearch)
            {
                s_nextPlayerSearch = Time.unscaledTime + 2f;
                GameObject go = null;
                try { go = GameObject.FindWithTag("Player"); } catch (UnityException) { }
                if (!go) go = GameObject.Find("Player");
                if (go) s_player = go.transform;
            }
            player = s_player;
        }

        bool IsVisible()
        {
            if (renderers == null) renderers = GetComponentsInChildren<Renderer>();
            for (int i = 0; i < renderers.Length; i++) if (renderers[i] && renderers[i].isVisible) return true;
            return false;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            // far away and off screen: think and move a few times a second instead of every frame
            if (player && farRate > 0f)
            {
                Vector3 off = player.position - transform.position;
                if (off.sqrMagnitude > farDistance * farDistance && !IsVisible())
                {
                    farAccum += dt;
                    if (farAccum < 1f / farRate) return;
                    dt = farAccum;
                }
            }
            farAccum = 0f;
            Tick(dt);
        }

        void Tick(float dt)
        {
            t += dt; stateTime -= dt; greetCooldown -= dt; playerCheck -= dt;
            if (playerCheck <= 0f) FindPlayer();

            // with a mind in charge, greeting Alex is the mind's decision, not a reflex
            if (!mindControlled && player && state != State.Greet && greetCooldown <= 0f)
            {
                Vector3 d = player.position - transform.position; d.y = 0f;
                if (d.magnitude < greetRadius)
                {
                    if (Random.value < curiosity) { Enter(State.Greet, Random.Range(7f, 12f)); Beep(); }
                    else greetCooldown = 8f;
                }
            }

            float wantSpeed = 0f, wantYaw = yaw;
            bool off = mindControlled && mindPose == MindPose.Off;
            if (anim && off != animFrozen) { anim.speed = off ? 0f : animPace; animFrozen = off; }   // flat battery: the animation stops too

            if (mindControlled) MindTick(dt, ref wantSpeed, ref wantYaw);
            else switch (state)
            {
                case State.Idle:
                    if (stateTime <= 0f) NextAction();
                    break;
                case State.Walk:
                {
                    Vector3 to = target - transform.position; to.y = 0f;
                    if (to.magnitude < 1.5f || stateTime <= 0f) { Enter(Random.value < 0.6f ? State.Look : State.Idle, Random.Range(1.5f, 4f)); break; }
                    wantYaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
                    wantSpeed = speed;
                    Vector3 ahead = transform.position + Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * 2.5f;
                    // obstacle probe (a SphereCast) 5x a second, not every frame
                    blockCheck -= dt;
                    if (blockCheck <= 0f) { blockCheck = 0.2f; blockedCached = !Walkable(ahead) || Blocked(); }
                    if (blockedCached) { blockedCached = false; blockCheck = 0.2f; target = PickTarget(); }
                    break;
                }
                case State.Look:
                    wantYaw = lookYaw + Mathf.Sin((t + phase) * 1.2f) * 75f;
                    headYaw = Mathf.Sin((t + phase) * 2.3f) * 35f;
                    if (stateTime <= 0f) NextAction();
                    break;
                case State.Spin:
                    wantYaw = yaw + 90f;
                    if (stateTime <= 0f) NextAction();
                    break;
                case State.Greet:
                {
                    if (!player) { NextAction(); break; }
                    Vector3 to = player.position - transform.position; to.y = 0f;
                    float dist = to.magnitude;
                    wantYaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
                    wantSpeed = dist > 3.5f ? speed * 1.4f : 0f;
                    if (dist > greetRadius * 2f || stateTime <= 0f) { greetCooldown = Random.Range(15f, 30f); NextAction(); }
                    break;
                }
            }
            bool looking = mindControlled ? mindArrived && mindPose == MindPose.Look : state == State.Look;
            bool spinning = !mindControlled && state == State.Spin;
            if (!looking) headYaw = Mathf.MoveTowards(headYaw, 0f, 60f * dt);
            headRoll = Mathf.MoveTowards(headRoll, targetHeadRoll, 30f * dt);

            bool walker = mode == Mode.Walker;
            if (walker) wantSpeed *= animPace;   // heavy robots take their time
            float turn = (spinning ? 60f : turnSpeed) * (walker ? Mathf.Lerp(0.8f, 0.5f, heaviness) : 1f);
            yaw = Mathf.MoveTowardsAngle(yaw, wantYaw, turn * dt);
            curSpeed = Mathf.MoveTowards(curSpeed, wantSpeed, (walker ? Mathf.Lerp(0.8f, 0.35f, heaviness) : 1.5f) * dt);

            // gait: one footfall per stride; each footfall brakes the body, then it surges into the next step
            float walkAmt = walker ? Mathf.Clamp01(curSpeed / 0.25f) : 0f;
            if (walkAmt > 0f) gaitPhase += curSpeed * dt / stride;
            int stepNo = Mathf.FloorToInt(gaitPhase);
            if (stepNo != lastStep)
            {
                lastStep = stepNo;

            }
            float surge = Mathf.Lerp(1f, SFHeavyStep.Surge(gaitPhase), walkAmt);

            Vector3 pos = transform.position + Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * (curSpeed * surge * dt);
            float g = SFTerrain.Height(pos.x, pos.z, pos.y);
            float s = t + phase;
            bool wiggle = (mindControlled ? mindArrived && mindPose == MindPose.Wiggle : state == State.Greet) && curSpeed < 0.2f;
            bool cower = mindControlled && mindArrived && mindPose == MindPose.Cower;
            if (mode == Mode.Hover)
            {
                // a flat battery can't keep a drone in the air: it settles onto the grass
                float wantY = off ? g + 0.35f
                    : g + hoverHeight + Mathf.Sin(s * 1.7f) * bob * 2f + (wiggle ? Mathf.Abs(Mathf.Sin(s * 5f)) * 0.25f : 0f);
                pos.y = Mathf.Lerp(transform.position.y, wantY, 1f - Mathf.Exp((off ? -1.2f : -3f) * dt));
            }
            else
            {
                // body rides up between steps and drops onto the ground on each footfall (never sinks into it)
                float step = walker
                    ? (1f - SFHeavyStep.Sink(gaitPhase)) * Mathf.Max(bob, _stompSink * robotHeight) * walkAmt
                    : (curSpeed > 0.05f ? Mathf.Abs(Mathf.Sin(s * 6f * Mathf.Max(0.5f, curSpeed))) * bob : 0f);
                float hop = wiggle ? Mathf.Abs(Mathf.Sin(s * 5f)) * 0.15f : 0f;
                pos.y = g + groundOffset + step + hop;
            }
            Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
            if (_body)
            {
                Vector3 before = pos;
                float pushed = ResolveCollisions(ref pos, rot);
                if (pos.x != before.x || pos.z != before.z)
                    pos.y += SFTerrain.Height(pos.x, pos.z, pos.y) - g;   // keep the feet on the ground after a shove
                // walking into a wall (not just jostled while standing): let the steering pick a detour now
                if (curSpeed > 0.05f && pushed > 0.5f * curSpeed * dt + 0.002f) { blockedCached = true; blockCheck = 0.3f; }
            }
            transform.SetPositionAndRotation(pos, rot);

            if (model)
            {
                float roll = 0f, pitch = 0f;
                if (walker && walkAmt > 0f)
                {
                    // weight rolls over the planted foot; small bots keep their personal waddle, big ones a slow lean
                    roll = SFHeavyStep.Sway(gaitPhase) * Mathf.Lerp(waddle, _weightShift, heaviness) * walkAmt;
                    pitch = SFHeavyStep.Sink(gaitPhase) * _stompNod * walkAmt;
                }
                if (mode == Mode.Hover) pitch = curSpeed * 8f;
                if (wiggle) roll = Mathf.Sin(s * 9f) * 7f;
                if (cower) roll = Mathf.Sin(s * 41f) * 1.6f;   // trembling: tiny and fast
                model.localRotation = Quaternion.Euler(pitch, 0f, roll) * modelBase;
            }

            if (anim)
            {
                if (hasSpeed) anim.SetFloat(speedHash, curSpeed);
                if (hasMove) anim.SetBool(moveHash, curSpeed > 0.1f);
            }

            nextBeep -= dt;
            if (nextBeep <= 0f)
            {
                nextBeep = Random.Range(10f, 30f);
                if (!off && (looking || spinning)) Beep();
            }
        }

        /// <summary>Steering while the mind is in charge: walk to the goal (with a detour round obstacles), then hold the pose.</summary>
        void MindTick(float dt, ref float wantSpeed, ref float wantYaw)
        {
            Vector3 pos = transform.position;
            Vector3 to = mindTarget - pos; to.y = 0f;
            float dist = to.magnitude;
            if (mindArrived) { if (dist > mindArrive * 1.6f + 0.5f) mindArrived = false; }   // hysteresis: no jitter at the edge
            else if (dist <= mindArrive) { mindArrived = true; detourTime = 0f; lookYaw = yaw; }

            if (mindPose == MindPose.Off) { targetHeadRoll = 28f; return; }   // slumped, not going anywhere

            if (!mindArrived)
            {
                Vector3 goal = mindTarget;
                if (MindLed) detourTime = 0f;
                if (detourTime > 0f)
                {
                    detourTime -= dt;
                    Vector3 dd = detour - pos; dd.y = 0f;
                    if (dd.sqrMagnitude < 1f) detourTime = 0f; else goal = detour;
                }
                Vector3 g = goal - pos; g.y = 0f;
                if (g.sqrMagnitude > 0.0001f) wantYaw = Mathf.Atan2(g.x, g.z) * Mathf.Rad2Deg;
                wantSpeed = speed * mindSpeedMul;
                if (MindLed) { blockedCached = false; return; }   // the mind planned this stretch: no side-stepping
                // obstacle probe (a SphereCast) 5x a second, as in the wander walk
                Vector3 ahead = pos + Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * 2.5f;
                blockCheck -= dt;
                if (blockCheck <= 0f) { blockCheck = 0.2f; blockedCached = !Walkable(ahead) || Blocked(); }
                if (blockedCached) { blockedCached = false; blockCheck = 0.3f; StartDetour(pos); }
                return;
            }

            Vector3 f = mindFace - pos; f.y = 0f;
            float faceYaw = f.sqrMagnitude > 0.01f ? Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg : yaw;
            switch (mindPose)
            {
                case MindPose.Look:
                    wantYaw = lookYaw + Mathf.Sin((t + phase) * 1.2f) * 75f;
                    headYaw = Mathf.Sin((t + phase) * 2.3f) * 35f;
                    break;
                case MindPose.Face:
                case MindPose.Wiggle:
                    wantYaw = faceYaw;
                    break;
                case MindPose.Cower:
                    targetHeadRoll = -14f;
                    break;
            }
        }

        /// <summary>Something is in the way: walk 5 m to the side (whichever side is free) for a few seconds.</summary>
        void StartDetour(Vector3 pos)
        {
            float side = Random.value < 0.5f ? -1f : 1f;
            for (int i = 0; i < 5; i++)
            {
                float a = i == 4 ? 180f : side * (i % 2 == 0 ? 1f : -1f) * (i < 2 ? 70f : 115f);
                Vector3 dir = Quaternion.Euler(0f, yaw + a, 0f) * Vector3.forward;
                Vector3 p = pos + dir * 5f;
                if (Walkable(p) && !HitsSomething(dir, 5f)) { detour = p; detourTime = 3f; return; }
            }
            detour = pos - Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * 3f;
            detourTime = 2f;
        }

        void LateUpdate()
        {
            if (!head) return;
            Quaternion off = Quaternion.Euler(0f, headYaw, headRoll);
            head.localRotation = (anim ? head.localRotation : headBase) * off;
        }

        /// <summary>Plays one random beep (if the robot has any).</summary>
        public void Beep()
        {
            if (!audioSrc || beeps == null || beeps.Length == 0) return;
            AudioClip c = beeps[Random.Range(0, beeps.Length)];
            if (c) { audioSrc.pitch = Random.Range(0.9f, 1.35f); audioSrc.PlayOneShot(c); }
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.2f, 1f, 0.9f, 0.6f);
            Gizmos.DrawWireSphere(home == Vector3.zero ? transform.position : home, roamRadius);
        }
    }
}
