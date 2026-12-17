using System;
using UnityEngine;

namespace SmileFarm
{
    /// <summary>
    /// Procedural six-legged walker for Alex's mech (ISO mech rig). Spider rules:
    ///  - Tripod gait: front + back leg of one side and the middle leg of the other side step together while the other
    ///    tripod stays planted. Planted feet are locked to the ground (raycast) - they never slide or float.
    ///  - Steps aim where the foot will be needed (body velocity + turn rate), so walking, turning on the spot and
    ///    strafing sideways like a spider all come out of the same code. Faster = quicker steps, stride stays long.
    ///  - Heavy: slow lift, fast slam, the hip block sinks and rolls onto the planted tripod.
    ///  - Lower half (Root_M + legs) tilts to fit the ground under the feet; the upper half (Top_M: turret, cabin, guns,
    ///    Alex's seat) is counter-rotated so it stays level with the horizon.
    /// Runs in LateUpdate after the Animator (the idle clip still gives the body its breathing sway).
    /// Put on SK_ISO_Mech; SFMechVehicle drives ikWeight (1 on land, 0 when the octopus takes the legs under water).
    /// </summary>
    [DefaultExecutionOrder(100)]
    [DisallowMultipleComponent]
    public class SFMechLegIK : MonoBehaviour
    {
        [Range(0f, 1f)] public float ikWeight = 1f;

        [Header("Gait (metres are unscaled mech units)")]
        [Tooltip("Longest a step takes (strolling / settling).")]
        [SerializeField] private float _stepTime = 0.85f;
        [Tooltip("Shortest a step takes (running).")]
        [SerializeField] private float _stepTimeFast = 0.45f;
        [Tooltip("How far a planted foot may lag behind where it wants to be before its tripod steps. Bigger = longer, heavier strides.")]
        [SerializeField] private float _stepDistance = 1.3f;
        [Tooltip("Standing still: feet further than this from their rest spot shuffle back into place.")]
        [SerializeField] private float _settleDistance = 0.3f;
        [SerializeField] private float _liftHeight = 0.9f;
        [Tooltip("Speed (m/s) counted as full speed for step timing and lift.")]
        [SerializeField] private float _fastSpeed = 3f;

        [Header("Body")]
        [Tooltip("Most the lower half may tilt to follow the ground (deg).")]
        [SerializeField] private float _maxTilt = 25f;
        [SerializeField] private float _tiltSpeed = 3f;
        [Tooltip("Keep the turret + cabin level with the horizon while the legs follow the ground.")]
        [SerializeField] private bool _levelCabin = true;
        [Tooltip("How far the hip block sinks when a tripod lands.")]
        [SerializeField] private float _plantSink = 0.25f;
        [Tooltip("Forward nod when a tripod lands (deg).")]
        [SerializeField] private float _plantNod = 1.2f;
        [Tooltip("Roll onto the planted legs (deg).")]
        [SerializeField] private float _weightRoll = 1.6f;

        [Header("Ground")]
        [SerializeField] private LayerMask _groundMask = Physics.DefaultRaycastLayers;

        /// <summary>A foot landed: (leg index, world position, strength 0..1).</summary>
        public event Action<int, Vector3, float> FootPlanted;
        /// <summary>0..1 how hard the hip block is sinking right now (the vehicle brakes a little on each plant).</summary>
        public float Sink => _sink;
        public bool Ready => _captured;

        class Leg
        {
            public Transform hip, thigh, knee, foot;
            public int group;
            public Vector3 home;          // rest foot position in frame space (from the idle pose)
            public Vector3 planted, from, to;
            public bool stepping;
            public float t, delay;
        }

        static readonly (string prefix, string side, int group)[] Setup =
        {
            ("FrontLeg", "R", 0), ("MiddleLeg", "L", 0), ("BackLeg", "R", 0),     // tripod A
            ("FrontLeg", "L", 1), ("MiddleLeg", "R", 1), ("BackLeg", "L", 1),     // tripod B
        };

        static readonly RaycastHit[] s_hits = new RaycastHit[16];

        readonly Leg[] _legs = new Leg[6];
        readonly Vector3[] _desired = new Vector3[6];
        readonly int[] _front = new int[2], _back = new int[2];
        Transform _frame, _rootM, _topM;
        bool _valid, _captured, _active;
        Vector3 _lastPos, _vel, _normal = Vector3.up, _bodyUp = Vector3.up;
        float _lastYaw, _yawRate, _bodyOff, _sink, _kick, _roll, _stepDur;
        int _lastGroup = 1;
        float _maxHomeX = 1f;

        float S => _frame ? _frame.lossyScale.x : 1f;

        void Awake()
        {
            _frame = transform.parent ? transform.parent : transform;
            Transform[] all = GetComponentsInChildren<Transform>(true);
            Transform Find(string n) { foreach (var t in all) if (t.name == n) return t; return null; }
            _rootM = Find("Root_M");
            _topM = Find("Top_M");
            _valid = _rootM;
            for (int i = 0; i < 6; i++)
            {
                var (p, s, g) = Setup[i];
                var leg = new Leg
                {
                    hip = Find($"{p}1_{s}"), thigh = Find($"{p}2_{s}"), knee = Find($"{p}3_{s}"),
                    foot = Find($"{p}End_{s}"), group = g
                };
                if (!leg.hip || !leg.thigh || !leg.knee || !leg.foot) _valid = false;
                _legs[i] = leg;
            }
            if (!_valid) Debug.LogWarning($"[SFMechLegIK] {name}: ISO mech bones not found, walker disabled.", this);
        }

        void OnEnable() { _active = false; }

        /// <summary>Rest spots of the feet, measured once from the animated idle pose.</summary>
        void Capture()
        {
            _maxHomeX = 0.1f;
            int nf = 0, nb = 0;
            for (int i = 0; i < 6; i++)
            {
                var leg = _legs[i];
                leg.home = _frame.InverseTransformPoint(leg.foot.position);
                _maxHomeX = Mathf.Max(_maxHomeX, Mathf.Abs(leg.home.x));
            }
            // front / back pairs by where they really are (rig names aside)
            int[] order = { 0, 1, 2, 3, 4, 5 };
            Array.Sort(order, (a, b) => _legs[b].home.z.CompareTo(_legs[a].home.z));
            _front[0] = order[0]; _front[1] = order[1];
            _back[0] = order[4]; _back[1] = order[5];
            nf = nb = 2;
            _lastPos = _frame.position;
            _lastYaw = _frame.eulerAngles.y;
            _captured = nf == 2 && nb == 2;
        }

        void ResetFeet()
        {
            for (int i = 0; i < 6; i++)
            {
                var leg = _legs[i];
                leg.planted = Ground(_frame.TransformPoint(leg.home), out _);
                leg.stepping = false;
                leg.t = 0f;
            }
            _normal = _frame.up;
            _bodyOff = 0f;
        }

        void LateUpdate()
        {
            if (!_valid) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            if (!_captured) { Capture(); return; }

            // body motion (the vehicle moves the frame; we only read it)
            Vector3 pos = _frame.position;
            Vector3 v = (pos - _lastPos) / dt; v.y = 0f;
            float yr = Mathf.DeltaAngle(_lastYaw, _frame.eulerAngles.y) / dt;
            bool teleported = (pos - _lastPos).sqrMagnitude > 25f * S * S;
            _lastPos = pos; _lastYaw = _frame.eulerAngles.y;
            float k = 1f - Mathf.Exp(-8f * dt);
            _vel = Vector3.Lerp(_vel, teleported ? Vector3.zero : v, k);
            _yawRate = Mathf.Lerp(_yawRate, teleported ? 0f : yr, k);

            float w = ikWeight;
            if (w <= 0.001f) { _active = false; return; }
            if (!_active || teleported) { ResetFeet(); _active = true; }

            float s = S;
            float speed = _vel.magnitude;
            float speed01 = Mathf.Clamp01(speed / _fastSpeed);
            _stepDur = Mathf.Clamp(_stepDistance * s / Mathf.Max(speed, 0.01f) * 0.85f, _stepTimeFast, _stepTime);

            // where each foot wants to be: its rest spot, led ahead by the body's motion and turn
            float lead = _stepDur * 0.5f;
            Quaternion turnLead = Quaternion.Euler(0f, _yawRate * lead, 0f);
            for (int i = 0; i < 6; i++)
            {
                Vector3 off = _frame.TransformPoint(_legs[i].home) - pos;
                _desired[i] = Ground(pos + turnLead * off + _vel * lead, out _);
            }

            UpdateGait(dt, speed, speed01, s);
            UpdateBody(dt, w, s);

            for (int i = 0; i < 6; i++)
            {
                var leg = _legs[i];
                Vector3 foot = leg.stepping ? SwingPos(leg, speed01, s) : leg.planted;
                SolveLeg(leg, Vector3.Lerp(leg.foot.position, foot, w));
            }
        }

        // ------------------------------------------------------------------ gait
        void UpdateGait(float dt, float speed, float speed01, float s)
        {
            bool anyStepping = false;
            for (int i = 0; i < 6; i++)
            {
                var leg = _legs[i];
                if (!leg.stepping) continue;
                anyStepping = true;
                if (leg.delay > 0f) { leg.delay -= dt; continue; }
                leg.t += dt / _stepDur;
                if (leg.t < 0.7f) leg.to = _desired[i];                // keep aiming until the foot commits
                if (leg.t >= 1f)
                {
                    leg.t = 1f;
                    leg.stepping = false;
                    leg.planted = leg.to;
                    float strength = Mathf.Lerp(0.45f, 1f, speed01);
                    _kick = Mathf.Max(_kick, strength);
                    FootPlanted?.Invoke(i, leg.planted, strength);
                }
            }
            if (anyStepping) return;

            // nobody in the air: the tripod that lags furthest behind goes next
            bool moving = speed > 0.05f * s || Mathf.Abs(_yawRate) > 2f;
            float trigger = (moving ? _stepDistance : _settleDistance) * s;
            float m0 = 0f, m1 = 0f;
            for (int i = 0; i < 6; i++)
            {
                Vector3 d = _desired[i] - _legs[i].planted; d.y *= 0.5f;
                float e = d.magnitude;
                if (_legs[i].group == 0) m0 = Mathf.Max(m0, e); else m1 = Mathf.Max(m1, e);
            }
            if (Mathf.Max(m0, m1) < trigger) return;
            int g = m0 >= trigger && m1 >= trigger ? 1 - _lastGroup : (m0 >= m1 ? 0 : 1);
            _lastGroup = g;
            int n = 0;
            for (int i = 0; i < 6; i++)
            {
                var leg = _legs[i];
                if (leg.group != g) continue;
                if (!moving && (_desired[i] - leg.planted).magnitude < _settleDistance * s * 0.4f) continue;  // already home
                leg.stepping = true;
                leg.from = leg.planted;
                leg.to = _desired[i];
                leg.t = 0f;
                leg.delay = n++ * 0.04f;                                  // tiny stagger: machine, not marching band
            }
        }

        /// <summary>Heavy swing: the foot peels up slowly, travels, then slams down fast.</summary>
        Vector3 SwingPos(Leg leg, float speed01, float s)
        {
            float t = Mathf.Clamp01(leg.t);
            float e = t * t * (3f - 2f * t);
            float lift = Mathf.Sin(Mathf.PI * Mathf.Pow(t, 0.65f)) * _liftHeight * s * Mathf.Lerp(0.65f, 1f, speed01);
            float span = (leg.to - leg.from).magnitude;
            lift = Mathf.Min(lift, 0.35f * s + span * 0.6f);              // a tiny shuffle stays a tiny shuffle
            return Vector3.Lerp(leg.from, leg.to, e) + _frame.up * lift;
        }

        // ------------------------------------------------------------------ body
        void UpdateBody(float dt, float w, float s)
        {
            // ground plane under the feet (planted spots, or where swinging feet will land)
            Vector3 F = (Target(_front[0]) + Target(_front[1])) * 0.5f;
            Vector3 B = (Target(_back[0]) + Target(_back[1])) * 0.5f;
            Vector3 L = Vector3.zero, R = Vector3.zero;
            int nl = 0, nr = 0;
            float groundY = 0f, restY = 0f, cx = 0f;
            int planted = 0;
            for (int i = 0; i < 6; i++)
            {
                Vector3 p = Target(i);
                if (_legs[i].home.x < 0f) { L += p; nl++; } else { R += p; nr++; }
                groundY += p.y;
                restY += _frame.TransformPoint(_legs[i].home).y;
                if (!_legs[i].stepping) { cx += _legs[i].home.x; planted++; }
            }
            L /= Mathf.Max(1, nl); R /= Mathf.Max(1, nr);
            Vector3 n = Vector3.Cross(F - B, R - L);
            if (n.sqrMagnitude < 1e-6f) n = _frame.up;
            n.Normalize();
            if (Vector3.Dot(n, _frame.up) < 0f) n = -n;
            n = Vector3.RotateTowards(_frame.up, n, _maxTilt * Mathf.Deg2Rad, 0f);
            _normal = Vector3.Slerp(_normal, n, 1f - Mathf.Exp(-_tiltSpeed * dt));

            // keep the hips at the right height over the actual ground (bumps the vehicle's average misses)
            float off = Mathf.Clamp((groundY - restY) / 6f, -1.2f * s, 1.2f * s);
            _bodyOff = Mathf.Lerp(_bodyOff, off, 1f - Mathf.Exp(-4f * dt));

            // weight: sink on every landing, roll onto the planted tripod
            _sink = Mathf.MoveTowards(_sink, _kick, dt * 7f);
            _kick = Mathf.MoveTowards(_kick, 0f, dt * 2.2f);
            float wantRoll = planted > 0 && planted < 6 ? -(cx / planted) / _maxHomeX * _weightRoll : 0f;
            _roll = Mathf.Lerp(_roll, wantRoll, 1f - Mathf.Exp(-5f * dt));

            Quaternion tilt = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(_frame.up, _normal), w);
            Quaternion fr = _frame.rotation;
            Quaternion heavy = fr * Quaternion.Euler(_sink * _plantNod * w, 0f, _roll * w) * Quaternion.Inverse(fr);

            _bodyUp = heavy * tilt * _frame.up;   // the rig's own axes are sideways (Maya-style X-up), so keep a real "up"
            Vector3 pivot = _rootM.position;
            _rootM.rotation = heavy * tilt * _rootM.rotation;
            _rootM.position = pivot + _frame.up * ((_bodyOff - _sink * _plantSink * s) * w);

            // the turret, cabin and pilot ride level whatever the legs are standing on
            if (_levelCabin && _topM)
                _topM.rotation = heavy * Quaternion.Inverse(tilt) * Quaternion.Inverse(heavy) * _topM.rotation;
        }

        Vector3 Target(int i) => _legs[i].stepping ? _legs[i].to : _legs[i].planted;

        // ------------------------------------------------------------------ IK
        void SolveLeg(Leg leg, Vector3 target)
        {
            // 1. swing the whole leg round the hip (yaw about the body's up) to face the target
            Vector3 up = _bodyUp;
            Vector3 a = Vector3.ProjectOnPlane(leg.foot.position - leg.hip.position, up);
            Vector3 b = Vector3.ProjectOnPlane(target - leg.hip.position, up);
            if (a.sqrMagnitude > 1e-4f && b.sqrMagnitude > 1e-4f)
                leg.hip.rotation = Quaternion.AngleAxis(Mathf.Clamp(Vector3.SignedAngle(a, b, up), -60f, 60f), up) * leg.hip.rotation;

            // 2. two-bone IK: thigh (Leg2) + knee (Leg3), the lower leg down to the foot moves as one piece
            TwoBone(leg.thigh, leg.knee, leg.foot, target, up);
        }

        static void TwoBone(Transform root, Transform mid, Transform tip, Vector3 target, Vector3 up)
        {
            Vector3 aP = root.position, bP = mid.position, cP = tip.position;
            Vector3 ab = bP - aP, bc = cP - bP, at = target - aP;
            float abL = ab.magnitude, bcL = bc.magnitude;
            if (abL < 1e-4f || bcL < 1e-4f) return;
            float atL = Mathf.Clamp(at.magnitude, Mathf.Abs(abL - bcL) + 1e-3f, abL + bcL - 1e-3f);
            float acL = Mathf.Clamp((cP - aP).magnitude, Mathf.Abs(abL - bcL) + 1e-3f, abL + bcL - 1e-3f);

            Vector3 axis = Vector3.Cross(ab, bc);                         // keeps the knee bending the way the rig bends it
            if (axis.sqrMagnitude < 1e-6f) axis = Vector3.Cross(ab, up);
            axis.Normalize();

            float oldAngle = Tri(acL, abL, bcL), newAngle = Tri(atL, abL, bcL);
            mid.rotation = Quaternion.AngleAxis((oldAngle - newAngle) * Mathf.Rad2Deg, axis) * mid.rotation;

            Vector3 ac = tip.position - aP;
            if (ac.sqrMagnitude > 1e-6f && at.sqrMagnitude > 1e-6f)
                root.rotation = Quaternion.FromToRotation(ac, at) * root.rotation;
        }

        static float Tri(float opposite, float len1, float len2)
            => Mathf.Acos(Mathf.Clamp((len1 * len1 + len2 * len2 - opposite * opposite) / (2f * len1 * len2), -1f, 1f));

        // ------------------------------------------------------------------ ground
        Vector3 Ground(Vector3 p, out Vector3 normal)
        {
            float s = S;
            Vector3 origin = p + Vector3.up * (4f * s);
            int n = Physics.RaycastNonAlloc(origin, Vector3.down, s_hits, 14f * s, _groundMask, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            normal = Vector3.up;
            Vector3 hitP = p;
            Transform me = _frame;   // the mech itself (not .root: the mech may live under a farm group)
            for (int i = 0; i < n; i++)
            {
                var h = s_hits[i];
                Collider c = h.collider;
                if (!c || c.transform.IsChildOf(me)) continue;
                if (c is CharacterController) continue;
                Rigidbody rb = c.attachedRigidbody;
                if (rb && !rb.isKinematic) continue;                  // loose props aren't footing
                if (c.transform.root.CompareTag("Player")) continue;  // Alex sits in the cabin, not under a foot
                if (h.distance < best) { best = h.distance; hitP = h.point; normal = h.normal; }
            }
            return hitP;
        }

        void OnDrawGizmosSelected()
        {
            if (!_active) return;
            for (int i = 0; i < 6; i++)
            {
                var leg = _legs[i];
                if (leg == null) continue;
                Gizmos.color = leg.group == 0 ? Color.cyan : Color.magenta;
                Gizmos.DrawWireSphere(leg.stepping ? leg.to : leg.planted, 0.25f * S);
                Gizmos.color = Color.yellow;
                Gizmos.DrawLine(leg.planted, _desired[i]);
            }
        }
    }
}
