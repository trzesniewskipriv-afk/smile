using System.Collections.Generic;
using UnityEngine;

namespace SmileMind
{
    /// <summary>
    /// Where the eye screen sits on each robot model: which body part / bone carries it, where on that part, and how big.
    /// Measured in the Editor (Tools > Smile Mind > Eye screens > Re-measure all robot models; it also happens by itself
    /// when you press Play and a model is missing) and kept in Resources/SmileMindEyeMounts.asset. The game then does no
    /// measuring at start, and the screen rides the body part it is fixed to, so it follows the animation instead of
    /// sinking into the body. To nudge one screen by hand, edit that model's Local Position here and press Play.
    /// </summary>
    public class MindEyeMounts : ScriptableObject
    {
        public const string ResourceName = "SmileMindEyeMounts";

        [System.Serializable]
        public struct Mount
        {
            [Tooltip("Name of the robot model (the child of LostRobot_NN).")]
            public string model;
            [Tooltip("Bone or body part that carries the screen, as a path under the model. Empty = the model itself.")]
            public string anchorPath;
            [Tooltip("Screen position in that part's local space.")]
            public Vector3 localPosition;
            [Tooltip("Screen rotation in that part's local space.")]
            public Quaternion localRotation;
            [Tooltip("Outer width of the screen in metres (at the scale below).")]
            public float width;
            [Tooltip("Outer height of the screen in metres (at the scale below).")]
            public float height;
            [Tooltip("How far the casing reaches back into the body (m).")]
            public float depth;
            [Tooltip("The model's scale when this was measured. A robot scaled differently gets a screen scaled to match.")]
            public float scale;
            [Tooltip("Off = nothing solid was found there, so the screen hangs on the front of the bounding box. Tune or re-measure.")]
            public bool onBody;
            [Tooltip("On = no screen: just the two eyes, sitting on the robot's own surface (a face, a cockpit glass). Height above is then the size of one eye.")]
            public bool bare;
            [Tooltip("Bare eyes only: the middle of each eye, in the screen's space (m, at the scale above).")]
            public Vector3 eyeL, eyeR;
            [Tooltip("Bare eyes only: how each eye is turned so it lies flat on the curved surface under it.")]
            public Quaternion turnL, turnR;
            [Tooltip("Bare eyes only: how much wider than tall each eye is (0 or 1 = as wide as tall).")]
            public float eyeWide;
        }

        [SerializeField] private List<Mount> _mounts = new List<Mount>();
        [Tooltip("Matches MindEyes.MountVersion. When the code's number is newer, the Editor measures every model again.")]
        [SerializeField] private int _version;

        public IReadOnlyList<Mount> Mounts => _mounts;
        public int Version => _version;

        public bool TryGet(string model, out Mount mount)
        {
            for (int i = 0; i < _mounts.Count; i++)
                if (_mounts[i].model == model) { mount = _mounts[i]; return true; }
            mount = default;
            return false;
        }

        /// <summary>Adds the mount, or replaces the one already stored for that model.</summary>
        public void Set(Mount mount)
        {
            for (int i = 0; i < _mounts.Count; i++)
                if (_mounts[i].model == mount.model) { _mounts[i] = mount; return; }
            _mounts.Add(mount);
        }

        /// <summary>Forgets every mount (before measuring all models again).</summary>
        public void Clear(int version)
        {
            _mounts.Clear();
            _version = version;
        }

        static MindEyeMounts s_loaded;
        static bool s_tried;

        /// <summary>The project's mounts asset, or null when it was never made (robots then measure themselves at start).</summary>
        public static MindEyeMounts Loaded
        {
            get
            {
                if (!s_loaded && (!s_tried || !Application.isPlaying))
                {
                    s_tried = true;
                    s_loaded = Resources.Load<MindEyeMounts>(ResourceName);
                }
                return s_loaded;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { s_loaded = null; s_tried = false; }
    }
}
