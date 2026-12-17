using System.Collections.Generic;
using UnityEngine;

namespace SmileMapRuntime
{
    /// <summary>
    /// One tree on its way down (spawned by <see cref="SmileTreeFelling"/>). Scripted, not simulated: at spawn it scans the
    /// ground (and houses, rocks, logs) along its fall line to find the exact angle where it will hit, then rotates about its
    /// base under falling-rod gravity - slow start, fast finish, the base kicking out a little - slams down, bounces once and
    /// becomes a static log. Rock solid for any tree model (tiny trunk colliders on 30 m pines don't matter) and costs no
    /// physics while it falls. Taller trees fall slower at first and land harder.
    /// </summary>
    [DisallowMultipleComponent]
    public class SmileFallingTree : MonoBehaviour
    {
        /// <summary>Trees still falling, oldest first.</summary>
        public static readonly List<SmileFallingTree> Active = new List<SmileFallingTree>();
        /// <summary>A trunk slammed into the ground: (where, tree height). Hook camera shake / dust here.</summary>
        public static event System.Action<Vector3, float> Crashed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { Active.Clear(); Crashed = null; }

        static readonly Collider[] s_overlap = new Collider[16];

        SmileTreeFelling _owner;
        string _key;
        AudioSource _src;
        Vector3 _pivot, _axis, _push;
        Quaternion _startRot;
        float _height, _trunk, _angle, _angVel, _stopAngle, _settle;
        int _bounces;
        bool _frozen;

        internal void Begin(SmileTreeFelling owner, string key, Vector3 push, float strength, float height, float trunk, TerrainCollider ground)
        {
            _owner = owner; _key = key;
            _height = Mathf.Max(1f, height);
            _trunk = Mathf.Max(0.15f, trunk);
            push.y = 0f;
            if (push.sqrMagnitude < 1e-4f) { var r = Random.insideUnitCircle; push = new Vector3(r.x, 0f, r.y); }
            // a little randomness: a row of trees doesn't fall like dominoes on a ruler
            _push = Quaternion.Euler(0f, Random.Range(-12f, 12f), 0f) * push.normalized;
            _axis = Vector3.Cross(Vector3.up, _push).normalized;
            _pivot = transform.position;
            _startRot = transform.rotation;
            _stopAngle = FindStopAngle();

            // tall trees start slowly (they're heavy), a running mech gives a harder shove
            _angVel = Mathf.Lerp(0.12f, 0.55f, strength) * Mathf.Lerp(1f, 0.55f, Mathf.InverseLerp(4f, 25f, _height));

            // the log will be a solid static obstacle: give its colliders a kinematic body so moving them is cheap
            bool hasCol = false;
            foreach (var c in GetComponentsInChildren<Collider>(true))
            {
                if (c.isTrigger) continue;
                if (c is MeshCollider mc && !mc.convex) { c.enabled = false; continue; }
                hasCol = true;
            }
            if (!hasCol)
            {
                var cap = gameObject.AddComponent<CapsuleCollider>();
                float sy = Mathf.Max(0.01f, transform.lossyScale.y), sx = Mathf.Max(0.01f, transform.lossyScale.x);
                cap.height = _height * 0.8f / sy;
                cap.radius = _trunk / sx;
                cap.center = new Vector3(0f, cap.height * 0.5f, 0f);
            }
            var rb = gameObject.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.interpolation = RigidbodyInterpolation.None;

            _src = gameObject.AddComponent<AudioSource>();
            _src.spatialBlend = 1f;
            _src.rolloffMode = AudioRolloffMode.Logarithmic;
            _src.minDistance = 6f + _height * 0.4f;
            _src.maxDistance = 120f + _height * 4f;
            _src.dopplerLevel = 0f;
            _src.playOnAwake = false;
            SmileTreeSounds.Snap(_src, _height);

            Active.Add(this);
        }

        /// <summary>Steps the fall angle until a point along the trunk would go into the ground or hit something solid.</summary>
        float FindStopAngle()
        {
            // well past 90 deg on purpose: downhill the ground drops away under the crown, and a trunk that stopped level
            // there hung in the air like a diving board (and walled in the mech on its way back). It tips until it lands.
            for (float a = 6f; a <= 170f; a += 1.5f)
            {
                Vector3 dir = Quaternion.AngleAxis(a, _axis) * Vector3.up;
                for (int k = 1; k <= 4; k++)
                {
                    float along = _height * 0.85f * k / 4f;
                    Vector3 p = _pivot + dir * along;
                    float g = GroundHeight(p);
                    if (g > float.MinValue && p.y - _trunk * 0.6f <= g) return Mathf.Max(8f, a - 1f);
                    // something solid (house, rock, settled log) - but never freeze a tree half-upright: below 35 deg it breaks through
                    if (k >= 2 && a >= 35f && HitsObstacle(p, _trunk)) return a - 1.5f;
                }
            }
            return 90f;
        }

        bool HitsObstacle(Vector3 p, float r)
        {
            int n = Physics.OverlapSphereNonAlloc(p, r, s_overlap, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var c = s_overlap[i];
                if (!c || c is TerrainCollider || c is CharacterController) continue;   // ground is checked by height; standing trees get pushed through
                if (c.transform.IsChildOf(transform)) continue;
                var rb = c.attachedRigidbody;
                if (rb && !rb.isKinematic) continue;                                     // loose props
                if (rb)
                {
                    var other = rb.GetComponent<SmileFallingTree>();
                    if (!other || other.enabled) continue;   // moving machines (the mech) and trees still falling aren't a landing spot
                }
                return true;                                                             // houses, rocks, earlier logs
            }
            return false;
        }

        static float GroundHeight(Vector3 p)
        {
            foreach (var t in Terrain.activeTerrains)
            {
                if (!t) continue;
                Vector3 o = t.transform.position, s = t.terrainData.size;
                if (p.x >= o.x && p.x <= o.x + s.x && p.z >= o.z && p.z <= o.z + s.z) return t.SampleHeight(p) + o.y;
            }
            return float.MinValue;
        }

        void Update()
        {
            if (_frozen) return;
            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            // a rod tipping over its base: angular acceleration = 3g / 2L * sin(angle)
            float accel = 1.5f * 9.81f / _height * Mathf.Sin(Mathf.Max(_angle, 3f) * Mathf.Deg2Rad);
            _angVel += accel * dt;
            _angle += _angVel * Mathf.Rad2Deg * dt;

            if (_angle >= _stopAngle)
            {
                _angle = _stopAngle;
                if (_bounces == 0)
                {
                    Crash();
                    _angVel = -_angVel * 0.12f;    // the crown springs back up a little...
                    _bounces = 1;
                }
                else if (_bounces == 1 && _angVel > 0f) { _angVel = -_angVel * 0.25f; _bounces = 2; }   // ...and thuds down again
                else _angVel = 0f;
            }
            if (_bounces > 0 && Mathf.Abs(_angVel) < 0.02f && _angle >= _stopAngle - 0.5f) { _settle += dt; if (_settle > 0.3f) Freeze(); }

            // the base kicks out along the fall (the stump snapped, it doesn't hinge in place)
            float k = Mathf.Clamp01(_angle / Mathf.Max(1f, _stopAngle));
            Vector3 pos = _pivot + _push * (_trunk * 1.5f * k);
            transform.SetPositionAndRotation(pos, Quaternion.AngleAxis(_angle, _axis) * _startRot);
        }

        void Crash()
        {
            Vector3 dir = Quaternion.AngleAxis(_angle, _axis) * Vector3.up;
            // own speaker for the crash: the crack may still be ringing and must keep its pitch
            var crashSrc = gameObject.AddComponent<AudioSource>();
            crashSrc.spatialBlend = 1f; crashSrc.rolloffMode = AudioRolloffMode.Logarithmic; crashSrc.dopplerLevel = 0f;
            crashSrc.minDistance = _src ? _src.minDistance : 10f; crashSrc.maxDistance = _src ? _src.maxDistance : 150f;
            crashSrc.playOnAwake = false;
            SmileTreeSounds.Crash(crashSrc, _height);
            Crashed?.Invoke(_pivot + dir * (_height * 0.6f), _height);
        }

        /// <summary>Stop moving: becomes a static log (Alex can climb on it, it costs nothing).</summary>
        public void Freeze()
        {
            if (_frozen) return;
            if (_bounces == 0)
            {
                // cut short (too many trees falling at once): drop it straight to where it would have landed
                _angle = _stopAngle;
                transform.SetPositionAndRotation(_pivot + _push * (_trunk * 1.5f), Quaternion.AngleAxis(_angle, _axis) * _startRot);
                Crash();
            }
            _frozen = true;
            Active.Remove(this);
            if (_owner) _owner.Rested(_key, transform);
            enabled = false;
        }

        void OnDestroy() => Active.Remove(this);
    }

    /// <summary>
    /// Tree sounds from Resources/SmileTrees: Crack_* (trunk snaps), Fall_* (a whole fall, used instead of crack + crash),
    /// Crash_* (trunk hits the ground), Rustle_* (bush crushed). Falls back to the mech's low boom so nothing is silent.
    /// </summary>
    public static class SmileTreeSounds
    {
        static AudioClip[] s_crack, s_fall, s_crash, s_rustle, s_boom;
        static bool s_loaded;
        static float s_nextRustle;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { s_loaded = false; s_nextRustle = 0f; }

        static void Load()
        {
            if (s_loaded) return;
            s_loaded = true;
            var crack = new List<AudioClip>(); var fall = new List<AudioClip>(); var crash = new List<AudioClip>(); var rustle = new List<AudioClip>();
            foreach (var c in Resources.LoadAll<AudioClip>("SmileTrees"))
            {
                string n = c.name.ToLowerInvariant();
                if (n.StartsWith("crack")) crack.Add(c);
                else if (n.StartsWith("fall")) fall.Add(c);
                else if (n.StartsWith("crash")) crash.Add(c);
                else if (n.StartsWith("rustle")) rustle.Add(c);
            }
            s_crack = crack.ToArray(); s_fall = fall.ToArray(); s_crash = crash.ToArray(); s_rustle = rustle.ToArray();
            var boom = new List<AudioClip>();
            foreach (var c in Resources.LoadAll<AudioClip>("SmileStomps")) if (c.name.Contains("Boom")) boom.Add(c);
            s_boom = boom.ToArray();
        }

        static AudioClip Pick(AudioClip[] a) => a != null && a.Length > 0 ? a[Random.Range(0, a.Length)] : null;
        static float Pitch(float height) => Mathf.Lerp(1.15f, 0.75f, Mathf.InverseLerp(4f, 25f, height)) * Random.Range(0.94f, 1.06f);

        /// <summary>The trunk gives way (or the whole fall, if a Fall_ clip exists).</summary>
        public static void Snap(AudioSource src, float height)
        {
            Load();
            if (!src) return;
            src.pitch = Pitch(height);
            var fall = Pick(s_fall);
            if (fall) { src.PlayOneShot(fall, 1f); return; }
            var crack = Pick(s_crack);
            if (crack) src.PlayOneShot(crack, Mathf.Lerp(0.6f, 1f, height / 20f));
        }

        /// <summary>The trunk slams into the ground.</summary>
        public static void Crash(AudioSource src, float height)
        {
            Load();
            if (!src) return;
            if (s_fall.Length > 0 && s_crash.Length == 0) return;   // the Fall_ clip already has its own crash
            src.pitch = Pitch(height) * 0.9f;
            var crash = Pick(s_crash);
            float vol = Mathf.Lerp(0.5f, 1f, height / 20f);
            if (crash) src.PlayOneShot(crash, vol);
            else { var b = Pick(s_boom); if (b) { src.pitch *= 0.7f; src.PlayOneShot(b, vol * 0.8f); } }
        }

        /// <summary>A bush / plant crushed flat (throttled: a mech wading through a thicket isn't a rustle machine gun).</summary>
        public static void Rustle(Vector3 pos, float height)
        {
            Load();
            if (Time.time < s_nextRustle) return;
            var c = Pick(s_rustle);
            if (!c) return;
            s_nextRustle = Time.time + 0.25f;
            AudioSource.PlayClipAtPoint(c, pos, Mathf.Clamp(0.35f + height * 0.15f, 0.35f, 0.9f));
        }
    }
}
