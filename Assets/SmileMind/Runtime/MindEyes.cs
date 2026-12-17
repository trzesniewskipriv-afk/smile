using System.Collections.Generic;
using UnityEngine;

namespace SmileMind
{
    /// <summary>
    /// EMO-style animated eyes: a black screen in a dark casing with two glowing rounded eyes that blink, glance around,
    /// look at Alex, bounce while the robot talks and change shape with its mood (^^ happy, hearts, angry slants, sleepy
    /// slits, tiny trembling eyes when scared, flicker on low battery, shrink and go out when the battery dies).
    /// Robots that already have a face get the screen on the chest; the rest get it as their face (see <see cref="Placement"/>).
    /// Where exactly it sits is measured once per robot model in the Editor and kept in <see cref="MindEyeMounts"/>: on the
    /// real front surface, in front of anything that would poke through, and fixed to the body part or bone under it so it
    /// follows the animation. Built in code at Play time (the scene is never touched). Shapes are generated textures,
    /// materials and meshes are shared, nothing is allocated per frame, and robots far from the camera update only every
    /// few frames.
    /// </summary>
    [DisallowMultipleComponent]
    public class MindEyes : MonoBehaviour
    {
        enum Shape { Round, Happy, Heart, AngryL, AngryR, Count }

        // order = MindArchetype: Nervous, Chatty, Explorer, Loyal, Grumpy, Dreamer
        static readonly Color[] Palette =
        {
            new Color(0.45f, 0.8f, 1f), new Color(0f, 0.95f, 0.95f), new Color(0.35f, 1f, 0.55f),
            new Color(0.1f, 0.85f, 1f), new Color(1f, 0.55f, 0.15f), new Color(0.7f, 0.5f, 1f)
        };
        static readonly Color HeartPink = new Color(1f, 0.3f, 0.55f);
        const float FarDistance = 60f;

        /// <summary>Bump this when the placement table or the measuring changes: the Editor then measures every robot model again.</summary>
        public const int MountVersion = 9;
        const float Aspect = 0.62f;         // screen height / width
        const float MinWidth = 0.14f, MaxWidth = 1.2f;
        const float CasingFront = 0.014f;   // how far the casing stands proud of the body's most forward point (m)

        static readonly Dictionary<int, Material> s_mats = new Dictionary<int, Material>();
        static Texture2D[] s_tex, s_texCut;
        static Material s_case, s_glass;
        static Mesh s_quad, s_box;
        static int s_glowFrame = -1;
        static float s_glow = -1f;
        static Camera s_cam;
        static float s_nextCam;

        static void TryFindCamera(float now)
        {
            if (now < s_nextCam) return;
            s_nextCam = now + 1f;
            s_cam = Camera.main;
        }

        MindRobot _robot;
        Transform _screen, _eyeL, _eyeR;
        Renderer _rL, _rR;
        Vector3 _baseL, _baseR;
        Quaternion _turnL = Quaternion.identity, _turnR = Quaternion.identity;
        bool _bare;
        float _wide = 1f;
        float _eyeSize;
        int _palette;
        Shape _shapeL = Shape.Count, _shapeR = Shape.Count;
        bool _pink;

        // life
        float _nextBlink, _blinkStart = -9f, _nextGlance;
        bool _doubleBlink;
        Vector2 _glance, _look;
        float _offAmount;   // 0 awake .. 1 powered down
        MindMood _mood;
        float _moodStart;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_mats.Clear(); s_tex = null; s_texCut = null; s_case = null; s_glass = null; s_quad = null; s_box = null;
            s_glowFrame = -1; s_glow = -1f; s_cam = null; s_nextCam = 0f;
        }

        void Awake() => _robot = GetComponent<MindRobot>();

        void Start() => Build();

        // ================================================================ where the screen goes
        /// <summary>One row of the placement table.</summary>
        public readonly struct Spot
        {
            /// <summary>True = a chest panel (the model already has a face); false = the screen is the face.</summary>
            public readonly bool chest;
            /// <summary>Height on the body, 0 (feet) .. 1 (top).</summary>
            public readonly float height;
            /// <summary>Screen width as a fraction of the body's smaller side (width or height).</summary>
            public readonly float size;
            /// <summary>Sideways shift as a fraction of the body's width (0 = centred).</summary>
            public readonly float x;
            /// <summary>Name of the bone / part that must carry the screen (null = whatever lies under it).</summary>
            public readonly string anchor;
            /// <summary>
            /// Part of the name of the animation clip whose pose the robot is measured in (null = its resting pose), with an
            /// optional moment in that clip: "Walk" or "Walk@0.7" (0 = start, 1 = end; a quarter in when left out). For
            /// robots that look very different when they move, like the ball that unfolds and leans forward to walk.
            /// </summary>
            public readonly string pose;
            /// <summary>
            /// True = no screen at all: just the two eyes, sitting on the robot's own surface (a face, a cockpit glass).
            /// Then <see cref="size"/> is the width of ONE eye as a fraction of the body's smaller side.
            /// </summary>
            public readonly bool bare;
            /// <summary>Bare eyes only: how much wider than tall each eye is (1 = as wide as tall).</summary>
            public readonly float wide;
            /// <summary>Bare eyes only: centre to centre distance in eye widths (0 = the usual 1.3).</summary>
            public readonly float gap;
            /// <summary>Bare eyes only: keep the asked size even where the surface curves away (no shrinking to fit).</summary>
            public readonly bool keepSize;

            public Spot(bool chest, float height, float size = 0f, float x = 0f, string anchor = null, string pose = null, bool bare = false, float wide = 1f, float gap = 0f, bool keepSize = false)
            {
                this.bare = bare;
                this.wide = Mathf.Max(0.3f, wide);
                this.gap = gap > 0f ? gap : MindPlacement.EyeSpacing;
                this.keepSize = keepSize;
                this.chest = chest;
                this.height = height;
                this.size = size > 0f ? size : (bare ? 0.04f : chest ? 0.36f : 0.5f);
                this.x = x;
                this.anchor = anchor;
                this.pose = pose;
            }
        }

        /// <summary>Height (0..1 of the body) of the eye screen for this robot; the solar panel keeps clear of it.</summary>
        public static float EyeHeight(string robotName) => Placement(robotName).height;

        /// <summary>
        /// Per robot model: chest panel or face, how high, how wide and how far off-centre. Matched against the
        /// LostRobot_NN_&lt;prefab&gt; name. These are wishes: the measuring then slides and shrinks the screen until it sits on
        /// real surface. After changing a row, bump <see cref="MountVersion"/> (or run Tools > Smile Mind > Eye screens >
        /// Re-measure all robot models).
        /// </summary>
        public static Spot Placement(string name)
        {
            if (name.Contains("Scout_Bot")) return new Spot(false, 0.615f, 0.32f);         // one-eyed scout: no chest to speak of, so the screen is its face
            if (name.Contains("Robot_Guardian")) return new Spot(true, 0.3f);             // visor drone: lower front
            if (name.Contains("Robot_Scout")) return new Spot(true, 0.25f);               // big lens drone
            if (name.Contains("Robot_Collector")) return new Spot(true, 0.55f);
            if (name.Contains("FlyngDrone")) return new Spot(true, 0.5f, 0.75f);          // a 34 cm drone: the screen covers most of its nose
            if (name.Contains("android")) return new Spot(false, 0.91f, 0.042f, anchor: "Head", bare: true, wide: 1.25f, gap: 1.1f, keepSize: true);   // eyes on the face like a human, no monitor; then "twice bigger, a little wider"
            if (name.Contains("robot_metallic")) return new Spot(false, 0.905f, 0.12f);   // ScarecrowBot (farm resident 41): a monitor for a head, 5 m up
            if (name.Contains("ToiletMech")) return new Spot(false, 0.72f);               // farm resident 42: a face on the toilet tank
            if (name.Contains("robotSphere")) return new Spot(false, 0.55f, 0.4f, pose: "Walk");   // measured unfolded and walking: that is how it spends its days
            if (name.Contains("Spider")) return new Spot(false, 0.6f, pose: "Animation@0.7");   // its one clip keeps the body turned 45 degrees most of the time: the face goes where it then points
            if (name.Contains("Drone_Guard")) return new Spot(false, 0.5f);
            if (name.Contains("Sentry")) return new Spot(false, 0.8f);
            if (name.Contains("Mech")) return new Spot(false, 0.47f, 0.03f, bare: true);   // eyes on the cockpit glass, no monitor
            if (name.Contains("Robot_Orange") || name.Contains("Robot_Blue")) return new Spot(false, 0.75f, 0f, 0f, "Body");   // delivery robots: on the box, fixed to the body (not to a shutter slat)
            return new Spot(false, 0.75f);                                                // anything new: a face up top
        }

        /// <summary>Measures where the screen goes on this robot, using its row of the placement table.</summary>
        public static bool Measure(GameObject robot, Transform model, out MindEyeMounts.Mount mount)
        {
            Spot p = Placement(robot ? robot.name : "");
            return Measure(robot, model, p.height, p.size, p.x, p.anchor, p.bare, out mount);
        }

        /// <summary>Same, for a screen (not bare eyes).</summary>
        public static bool Measure(GameObject robot, Transform model, float height, float size, float x, string anchorName, out MindEyeMounts.Mount mount)
            => Measure(robot, model, height, size, x, anchorName, false, out mount);

        /// <summary>
        /// Measures where the screen goes on this robot in the pose it has now: feels out its front surface, finds the
        /// spot nearest the wish, and notes the body part / bone under it (or the one named <paramref name="anchorName"/>).
        /// Allocates; once per model, not per frame.
        /// </summary>
        public static bool Measure(GameObject robot, Transform model, float height, float size, float x, string anchorName, bool bare, out MindEyeMounts.Mount mount)
        {
            mount = default;
            if (!robot || !model) return false;
            Transform frame = robot.transform;   // the wrapper walks along its forward: that is the robot's front
            using (var probe = new MindBodyProbe(robot, frame.position, frame.rotation))
            {
                if (!probe.Any) return false;
                Bounds b = probe.Bounds;
                float prefX = b.center.x + b.size.x * x, prefY = Mathf.Lerp(b.min.y, b.max.y, height);
                MindScreenSpot s = default;
                MindEyePair e = default;
                Transform found;
                float wide = 1f;
                if (bare)
                {
                    Spot row = Placement(robot.name);
                    wide = row.wide;
                    float eye = Mathf.Clamp(Mathf.Min(b.size.x, b.size.y) * size, 0.015f, 0.4f) * wide;   // fitted by its width
                    e = MindPlacement.FindEyePair(probe, prefX, prefY, eye, row.keepSize ? eye : eye * 0.5f, row.gap);
                    found = e.anchor;
                }
                else
                {
                    float outer = Mathf.Clamp(Mathf.Min(b.size.x, b.size.y) * size, MinWidth, MaxWidth);
                    float minWidth = Mathf.Min(outer, Mathf.Max(0.1f, outer * 0.45f));
                    s = MindPlacement.FindScreenSpot(probe, prefX, prefY, outer, Aspect, minWidth);
                    found = s.anchor;
                }

                Transform anchor = found && found.IsChildOf(model) ? found : model;
                if (!string.IsNullOrEmpty(anchorName))
                    foreach (Transform t in model.GetComponentsInChildren<Transform>(true))
                        if (t.name == anchorName) { anchor = t; break; }
                string path = PathUnder(model, anchor);
                while (anchor != model && model.Find(path) != anchor)   // twins with the same name: go up to a part we can find again
                {
                    anchor = anchor.parent;
                    path = PathUnder(model, anchor);
                }

                mount.model = model.name;
                mount.anchorPath = path;
                mount.localRotation = Quaternion.Inverse(anchor.rotation) * frame.rotation;
                mount.scale = Mathf.Max(0.0001f, Mathf.Abs(model.lossyScale.x));
                if (bare)
                {
                    Vector3 mid = (e.left + e.right) * 0.5f;   // the frame is in metres and turned like the screen root
                    mount.localPosition = anchor.InverseTransformPoint(probe.ToWorld(mid));
                    mount.bare = true;
                    mount.eyeL = e.left - mid;
                    mount.eyeR = e.right - mid;
                    mount.turnL = Quaternion.LookRotation(e.normalL, Vector3.up);
                    mount.turnR = Quaternion.LookRotation(e.normalR, Vector3.up);
                    mount.width = e.right.x - e.left.x + e.size;
                    mount.height = e.size / wide;
                    mount.eyeWide = wide;
                    mount.onBody = e.onBody;
                    return true;
                }
                mount.localPosition = anchor.InverseTransformPoint(probe.ToWorld(s.centre));
                mount.width = s.width;
                mount.height = s.height;
                mount.depth = s.depth;
                mount.onBody = s.onBody;
                return true;
            }
        }

        static string PathUnder(Transform root, Transform t)
        {
            if (!t || t == root) return "";
            string path = t.name;
            for (Transform p = t.parent; p && p != root; p = p.parent) path = p.name + "/" + path;
            return path;
        }

        /// <summary>The parts of one built screen.</summary>
        public struct Built
        {
            public Transform root;
            public Renderer eyeL, eyeR;
            public Vector3 baseL, baseR;
            public Quaternion turnL, turnR;
            public float eyeSize;
            public bool bare;
            public float wide;
        }

        /// <summary>
        /// Builds the screen (casing, black glass, two eyes) on <paramref name="model"/> as the mount says. False when the
        /// mount's body part no longer exists on this model. Also used by the Editor's photo check, outside Play mode.
        /// </summary>
        public static bool BuildScreen(Transform model, in MindEyeMounts.Mount m, int palette, HideFlags flags, out Built built)
        {
            built = default;
            if (!model) return false;
            Transform anchor = string.IsNullOrEmpty(m.anchorPath) ? model : model.Find(m.anchorPath);
            if (!anchor) return false;
            MakeShared();

            // everything under the root is in metres (times k when this robot is scaled differently from the measured one)
            float k = Mathf.Abs(model.lossyScale.x) / Mathf.Max(0.0001f, m.scale);
            var rootGo = new GameObject("MindEyes") { hideFlags = flags, layer = model.gameObject.layer };
            Transform root = rootGo.transform;
            root.SetParent(anchor, false);
            root.localPosition = m.localPosition;
            root.localRotation = m.localRotation;
            Vector3 ls = anchor.lossyScale;
            root.localScale = new Vector3(k / NotZero(ls.x), k / NotZero(ls.y), k / NotZero(ls.z));

            built.root = root;
            if (m.bare)
            {
                // no screen: just the two eyes, each lying on the surface under it (cut out, so no black square around them)
                built.bare = true;
                built.eyeSize = Mathf.Max(0.005f, m.height);
                built.wide = m.eyeWide > 0f ? m.eyeWide : 1f;
                built.baseL = m.eyeL;
                built.baseR = m.eyeR;
                built.turnL = Ok(m.turnL);
                built.turnR = Ok(m.turnR);
                Material cut = Mat(Mathf.Clamp(palette, 0, Palette.Length - 1), Shape.Round, false, true);
                var size = new Vector3(built.eyeSize * built.wide, built.eyeSize, 1f);
                built.eyeL = Part(root, "EyeL", s_quad, cut, built.baseL, size, false, flags);
                built.eyeR = Part(root, "EyeR", s_quad, cut, built.baseR, size, false, flags);
                built.eyeL.transform.localRotation = built.turnL;
                built.eyeR.transform.localRotation = built.turnR;
                return true;
            }
            built.turnL = built.turnR = Quaternion.identity;

            float w = Mathf.Max(0.02f, m.width), h = Mathf.Max(0.012f, m.height), rim = h * 0.08f;
            float gw = w - 2f * rim, gh = h - 2f * rim, depth = Mathf.Max(0.01f, m.depth);
            Part(root, "Casing", s_box, s_case, new Vector3(0f, 0f, (CasingFront - depth) * 0.5f), new Vector3(w, h, CasingFront + depth), true, flags);
            Part(root, "Screen", s_quad, s_glass, new Vector3(0f, 0f, CasingFront + 0.001f), new Vector3(gw, gh, 1f), false, flags);

            built.eyeSize = gh * 0.54f;
            float gap = gw * 0.2f, ez = CasingFront + 0.003f;
            built.baseL = new Vector3(-gap, 0f, ez);
            built.baseR = new Vector3(gap, 0f, ez);
            Material mat = Mat(Mathf.Clamp(palette, 0, Palette.Length - 1), Shape.Round, false);
            var eye = new Vector3(built.eyeSize, built.eyeSize, 1f);
            built.eyeL = Part(root, "EyeL", s_quad, mat, built.baseL, eye, false, flags);
            built.eyeR = Part(root, "EyeR", s_quad, mat, built.baseR, eye, false, flags);
            built.root = root;
            return true;
        }

        static float NotZero(float v) => Mathf.Abs(v) < 0.00001f ? 0.00001f : v;

        static Quaternion Ok(Quaternion q) => q.x == 0f && q.y == 0f && q.z == 0f && q.w == 0f ? Quaternion.identity : q;

        static Renderer Part(Transform parent, string n, Mesh mesh, Material mat, Vector3 pos, Vector3 scale, bool shadows, HideFlags flags)
        {
            var go = new GameObject(n) { hideFlags = flags, layer = parent.gameObject.layer };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
            return r;
        }

        void Build()
        {
            if (!_robot) return;
            Transform model = _robot.Body && _robot.Body.model ? _robot.Body.model
                : (transform.childCount > 0 ? transform.GetChild(0) : transform);
            _palette = Mathf.Clamp((int)_robot.Personality.archetype, 0, Palette.Length - 1);

            Built b = default;
            bool ok = false;
            MindEyeMounts mounts = MindEyeMounts.Loaded;
            if (mounts && mounts.TryGet(model.name, out MindEyeMounts.Mount mount)) ok = BuildScreen(model, mount, _palette, HideFlags.None, out b);
            // a model nobody measured yet (or whose bones changed): feel it out now
            if (!ok && Measure(gameObject, model, out mount)) ok = BuildScreen(model, mount, _palette, HideFlags.None, out b);
            if (!ok) return;

            _screen = b.root;
            _rL = b.eyeL;
            _rR = b.eyeR;
            _eyeL = _rL.transform;
            _eyeR = _rR.transform;
            _baseL = b.baseL;
            _baseR = b.baseR;
            _turnL = b.turnL;
            _turnR = b.turnR;
            _bare = b.bare;
            _wide = b.wide > 0f ? b.wide : 1f;
            _eyeSize = b.eyeSize;

            _nextBlink = Time.time + Random.Range(1f, 4f);
            _nextGlance = Time.time + Random.Range(1f, 3f);
        }

        // ================================================================ every frame
        void LateUpdate()
        {
            if (!_screen || !_robot) return;
            MindWorld w = MindDirector.World;
            if (w == null) return;
            UpdateGlow(w);

            float now = Time.time;
            if (s_cam == null) TryFindCamera(now);
            bool far = !s_cam || (s_cam.transform.position - _screen.position).sqrMagnitude > FarDistance * FarDistance;
            if (far && ((Time.frameCount + _robot.Unit) % 6) != 0) return;
            float dt = far ? Time.deltaTime * 6f : Time.deltaTime;

            // ---- powered down: eyes shrink to dots and go out; they come back on reboot
            bool off = _robot.Action == MindAction.PowerDown;
            _offAmount = Mathf.MoveTowards(_offAmount, off ? 1f : 0f, dt * (off ? 1f : 2.5f));
            if (_offAmount >= 0.999f) { if (_rL.enabled) { _rL.enabled = _rR.enabled = false; } return; }
            if (!_rL.enabled) _rL.enabled = _rR.enabled = true;

            // ---- mood -> shape
            MindMood mood = MindMoods.Ambient(_robot);
            if (now - _robot.LastLineTime < 3f && _robot.Needs.trust > 0.4f && mood == MindMood.None) mood = MindMood.Happy;   // chatting is fun
            if (mood != _mood) { _mood = mood; _moodStart = now; }
            Shape sl = Shape.Round, sr = Shape.Round;
            bool pink = false;
            switch (mood)
            {
                case MindMood.Happy: sl = sr = Shape.Happy; break;
                case MindMood.Love: sl = sr = Shape.Heart; pink = true; break;
                case MindMood.Angry: sl = Shape.AngryL; sr = Shape.AngryR; break;
            }
            if (_robot.Personality.archetype == MindArchetype.Grumpy && _robot.Needs.trust < 0.3f && mood == MindMood.None) { sl = Shape.AngryL; sr = Shape.AngryR; }
            if (mood == MindMood.Scared && _robot.HasThreat) { sl = Shape.AngryL; sr = Shape.AngryR; }   // worried brows
            SetShape(sl, sr, pink);

            // ---- where to look
            Vector2 target = _glance;
            if (now >= _nextGlance)
            {
                _nextGlance = now + Random.Range(1.2f, 4f);
                _glance = Random.value < 0.35f ? Vector2.zero : new Vector2(Random.Range(-1f, 1f), Random.Range(-0.6f, 0.6f));
            }
            if (w.HasPlayer && (_robot.SeesAlex || _robot.Listening || _robot.Action == MindAction.Greet || _robot.Action == MindAction.WatchAlex))
                target = LookAt(w.PlayerPos + Vector3.up * 1.6f);
            float tt = now + _robot.Unit * 0.73f;
            if (mood == MindMood.Scared) target += new Vector2(Mathf.Sin(tt * 37f), Mathf.Cos(tt * 29f)) * 0.08f;   // darting
            _look = Vector2.Lerp(_look, target, 1f - Mathf.Exp(-14f * dt));

            // ---- blink
            if (now >= _nextBlink)
            {
                _blinkStart = now;
                _doubleBlink = Random.value < 0.15f;
                _nextBlink = now + Random.Range(2f, 6f) * (mood == MindMood.Sleepy ? 0.6f : 1f);
            }
            float bt = now - _blinkStart;
            float blink = Closed(bt) + (_doubleBlink ? Closed(bt - 0.22f) : 0f);

            // ---- size per mood
            float sx = 1f, sy = 1f, lScale = 1f, rScale = 1f, yOff = 0f;
            switch (mood)
            {
                case MindMood.Scared: sx = sy = 0.62f; break;
                case MindMood.Sleepy: sy = 0.35f; yOff = -0.15f; break;
                case MindMood.Curious: lScale = 1.22f; rScale = 0.85f; break;
                case MindMood.Alert: sx = sy = 1.15f + 0.15f * Mathf.Exp(-(now - _moodStart) * 4f); break;
                case MindMood.Lonely: sy = 0.8f; yOff = -0.2f; break;
            }
            float pop = Mathf.Min(1f, (now - _moodStart) / 0.15f);                     // a little squash on each mood change
            sy *= Mathf.Lerp(0.6f, 1f, pop);
            if (now - _robot.LastLineTime < 2.5f) sy *= 1f + 0.12f * Mathf.Abs(Mathf.Sin(tt * 14f));   // bounce while talking
            sy *= Mathf.Clamp01(1f - blink) * 0.94f + 0.06f;                            // blink: squash to a thin line
            float shrink = 1f - _offAmount * 0.85f;                                     // dying battery: shrink to dots
            bool flicker = mood == MindMood.LowBattery && Mathf.PerlinNoise(tt * 9f, _robot.Unit) < 0.35f;
            if (_rL.enabled == flicker) { _rL.enabled = _rR.enabled = !flicker; }

            // bare eyes glance less: they slide over the robot's own face, not over a screen
            Vector3 shift = _bare
                ? new Vector3(_look.x * MindPlacement.EyeGlanceX, _look.y * MindPlacement.EyeGlanceY + yOff * 0.5f, 0f) * _eyeSize
                : new Vector3(_look.x * _eyeSize * 0.45f, (_look.y * 0.35f + yOff) * _eyeSize, 0f);
            Place(_eyeL, _baseL + _turnL * shift, sx * lScale * shrink, sy * lScale * shrink);
            Place(_eyeR, _baseR + _turnR * shift, sx * rScale * shrink, sy * rScale * shrink);
        }

        static float Closed(float t) => t < 0f || t > 0.16f ? 0f : Mathf.Sin(t / 0.16f * Mathf.PI);

        void Place(Transform eye, Vector3 pos, float sx, float sy)
        {
            eye.localPosition = pos;
            eye.localScale = new Vector3(_eyeSize * _wide * sx, _eyeSize * sy, 1f);
        }

        /// <summary>Turns a world point into a -1..1 glance direction on the screen.</summary>
        Vector2 LookAt(Vector3 world)
        {
            Vector3 d = _screen.InverseTransformDirection(world - _screen.position);
            if (d.z < 0.05f) return new Vector2(Mathf.Sign(d.x), 0f);   // behind us: look as far sideways as we can
            return new Vector2(Mathf.Clamp(d.x / d.z, -1f, 1f), Mathf.Clamp(d.y / d.z, -1f, 1f));
        }

        void SetShape(Shape l, Shape r, bool pink)
        {
            if (l == _shapeL && r == _shapeR && pink == _pink) return;
            _shapeL = l; _shapeR = r; _pink = pink;
            _rL.sharedMaterial = Mat(_palette, l, pink, _bare);
            _rR.sharedMaterial = Mat(_palette, r, pink, _bare);
        }

        // ================================================================ shared look
        const int CutKey = 4096;

        static Material Mat(int palette, Shape s, bool pink, bool cut = false)
        {
            int key = (cut ? CutKey : 0) + (pink ? 100 : palette) * 16 + (int)s;
            if (s_mats.TryGetValue(key, out var m) && m) return m;
            MakeShared();
            Texture2D tex = cut ? s_texCut[(int)s] : s_tex[(int)s];
            m = new Material(FindShader("HDRP/Unlit", cut ? "Unlit/Transparent Cutout" : "Unlit/Texture")) { name = $"MindEyes {s} {key}", hideFlags = HideFlags.DontSave };
            // on a screen the shape is white-on-BLACK colour (black stays black on the black glass, so only the eye glows).
            // Bare eyes have no glass behind them: their texture is white with the shape in its alpha, and the material
            // cuts away everything outside the shape. HDRP needs its keywords set up for that, or it draws the whole square.
            m.SetTexture("_UnlitColorMap", tex);
            m.SetTexture("_MainTex", tex);
            Color c = pink ? HeartPink : Palette[palette];
            m.SetColor("_UnlitColor", Glowing(c, Mathf.Max(1f, s_glow)));
            m.SetColor("_Color", c);
            if (cut) CutOut(m);
            s_mats[key] = m;
            return m;
        }

        /// <summary>The colour times the glow, alpha kept at 1 (the cut-out reads alpha: a dim night glow must not eat the eyes).</summary>
        static Color Glowing(Color c, float glow) => new Color(c.r * glow, c.g * glow, c.b * glow, 1f);

        static void CutOut(Material m)
        {
            m.SetFloat("_AlphaCutoffEnable", 1f);
            m.SetFloat("_AlphaCutoff", 0.5f);
            m.SetFloat("_Cutoff", 0.5f);
            m.EnableKeyword("_ALPHATEST_ON");
            try
            {
                UnityEngine.Rendering.HighDefinition.HDMaterial.SetAlphaClipping(m, true);
                UnityEngine.Rendering.HighDefinition.HDMaterial.SetAlphaCutoff(m, 0.5f);
                UnityEngine.Rendering.HighDefinition.HDMaterial.ValidateMaterial(m);
            }
            catch (System.Exception) { }   // not an HDRP material: the keyword above does it
        }

        static Shader FindShader(string wanted, string fallback)
        {
            Shader s = Shader.Find(wanted);
            if (!s) s = Shader.Find(fallback);
            return s;
        }

        static void MakeShared()
        {
            if (s_tex != null && s_texCut != null && s_case && s_glass && s_quad && s_box) return;
            s_tex = new Texture2D[(int)Shape.Count];
            s_texCut = new Texture2D[(int)Shape.Count];
            for (int i = 0; i < s_tex.Length; i++)
            {
                s_tex[i] = MakeShape((Shape)i, false);
                s_texCut[i] = MakeShape((Shape)i, true);
            }

            // the casing: dark, slightly shiny plastic that catches the light, so the screen reads as a thing bolted on
            s_case = new Material(FindShader("HDRP/Lit", "Standard")) { name = "MindEyes Casing", hideFlags = HideFlags.DontSave };
            var dark = new Color(0.03f, 0.033f, 0.04f);
            s_case.SetColor("_BaseColor", dark);
            s_case.SetColor("_Color", dark);
            s_case.SetFloat("_Smoothness", 0.5f);
            s_case.SetFloat("_Metallic", 0f);

            // the glass: unlit black, so it stays a black screen in full sun and the eyes keep their contrast
            s_glass = new Material(FindShader("HDRP/Unlit", "Unlit/Color")) { name = "MindEyes Glass", hideFlags = HideFlags.DontSave };
            var black = new Color(0.006f, 0.007f, 0.009f);
            s_glass.SetColor("_UnlitColor", black);
            s_glass.SetColor("_Color", black);

            s_quad = MakeQuad();
            s_box = MakeBox();
        }

        /// <summary>A 1 x 1 quad that faces +Z (the robot's front). U runs towards -X so textures read the right way round from in front.</summary>
        static Mesh MakeQuad()
        {
            var m = new Mesh { name = "MindEyes Quad", hideFlags = HideFlags.DontSave };
            m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f) };
            m.uv = new[] { new Vector2(1f, 0f), new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
            m.normals = new[] { Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward };
            m.triangles = new[] { 0, 1, 2, 2, 1, 3 };
            m.RecalculateBounds();
            return m;
        }

        /// <summary>A 1 x 1 x 1 box with flat-shaded faces.</summary>
        static Mesh MakeBox()
        {
            Vector3[] normal = { Vector3.forward, Vector3.back, Vector3.right, Vector3.left, Vector3.up, Vector3.down };
            Vector3[] across = { Vector3.right, Vector3.left, Vector3.back, Vector3.forward, Vector3.right, Vector3.right };
            Vector3[] along = { Vector3.up, Vector3.up, Vector3.up, Vector3.up, Vector3.back, Vector3.forward };
            var v = new Vector3[24];
            var n = new Vector3[24];
            var uv = new Vector2[24];
            var t = new int[36];
            for (int f = 0; f < 6; f++)
            {
                Vector3 c = normal[f] * 0.5f, a = across[f] * 0.5f, b = along[f] * 0.5f;
                int i = f * 4, k = f * 6;
                v[i] = c - a - b; v[i + 1] = c + a - b; v[i + 2] = c - a + b; v[i + 3] = c + a + b;
                n[i] = n[i + 1] = n[i + 2] = n[i + 3] = normal[f];
                uv[i] = new Vector2(0f, 0f); uv[i + 1] = new Vector2(1f, 0f); uv[i + 2] = new Vector2(0f, 1f); uv[i + 3] = new Vector2(1f, 1f);
                t[k] = i; t[k + 1] = i + 1; t[k + 2] = i + 2; t[k + 3] = i + 2; t[k + 4] = i + 1; t[k + 5] = i + 3;
            }
            var m = new Mesh { name = "MindEyes Box", hideFlags = HideFlags.DontSave };
            m.vertices = v;
            m.normals = n;
            m.uv = uv;
            m.triangles = t;
            m.RecalculateBounds();
            return m;
        }

        static void UpdateGlow(MindWorld w)
        {
            if (s_glowFrame == Time.frameCount) return;
            s_glowFrame = Time.frameCount;
            MindSettings s = MindDirector.Settings;
            float glow = Mathf.Lerp(s.PanelGlowNight, s.PanelGlowDay, w.Sun);
            if (Mathf.Abs(glow - s_glow) < glow * 0.02f) return;
            s_glow = glow;
            foreach (var kv in s_mats)
            {
                if (!kv.Value) continue;
                int pal = (kv.Key % CutKey) / 16;
                Color c = pal == 100 ? HeartPink : Palette[pal];
                kv.Value.SetColor("_UnlitColor", Glowing(c, glow));
            }
        }

        /// <summary>
        /// The eye shapes, drawn once as soft-edged pictures (64 x 64): white-on-black for a screen, or white with the
        /// shape in the alpha for bare (cut-out) eyes.
        /// </summary>
        static Texture2D MakeShape(Shape s, bool cut)
        {
            const int N = 64;
            var t = new Texture2D(N, N, TextureFormat.RGBA32, true) { name = "MindEye " + s + (cut ? " cut" : ""), hideFlags = HideFlags.DontSave, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float u = (x + 0.5f) / N * 2f - 1f, v = (y + 0.5f) / N * 2f - 1f;   // -1..1
                    float d = Sdf(s, u, v);                                            // < 0 inside
                    byte a = (byte)(Mathf.Clamp01(0.5f - d * N * 0.5f) * 255f);
                    px[y * N + x] = cut ? new Color32(255, 255, 255, a) : new Color32(a, a, a, 255);
                }
            t.SetPixels32(px);
            t.Apply(true, true);
            return t;
        }

        static float Sdf(Shape s, float u, float v)
        {
            switch (s)
            {
                case Shape.Happy:   // ^ : a thick upside-down U
                {
                    float r = Mathf.Sqrt(u * u + (v + 0.35f) * (v + 0.35f));
                    float ring = Mathf.Abs(r - 0.62f) - 0.17f;
                    return v < -0.35f ? Mathf.Max(ring, -0.35f - v) : ring;
                }
                case Shape.Heart:
                {
                    float x = Mathf.Abs(u) * 1.1f, y = v * 1.1f + 0.15f;
                    float q = x * x + y * y - 0.6f;
                    return (q * q * q - x * x * y * y * y) * 2.2f;   // classic heart curve (not a true distance, fine for a mask)
                }
                case Shape.AngryL:
                case Shape.AngryR:
                {
                    float box = RoundBox(u, v, 0.78f, 0.82f, 0.32f);
                    float slope = s == Shape.AngryL ? -u : u;
                    float cut = v - (0.35f + 0.45f * slope);           // slanted top edge: an angry brow
                    return Mathf.Max(box, cut);
                }
                default:
                    return RoundBox(u, v, 0.78f, 0.82f, 0.32f);         // EMO's rounded square
            }
        }

        static float RoundBox(float u, float v, float hx, float hy, float r)
        {
            float qx = Mathf.Abs(u) - hx + r, qy = Mathf.Abs(v) - hy + r;
            float ox = Mathf.Max(qx, 0f), oy = Mathf.Max(qy, 0f);
            return Mathf.Sqrt(ox * ox + oy * oy) + Mathf.Min(Mathf.Max(qx, qy), 0f) - r;
        }
    }
}
