using System.Collections.Generic;
using UnityEngine;

namespace SmileMind
{
    /// <summary>
    /// A human the robots can work for: the stand-in for the quest givers and settlers of the story. For now it is an
    /// empty placeholder (Tools > Smile Mind > 3 puts a few on the map as plain capsules); swap the capsule for a real
    /// character later and keep this component.
    /// Helper-type robots walk over, take one of the <see cref="HelperSlots"/> and fetch and carry: they poke about
    /// within <see cref="WorkRadius"/> and bring back what they find. Every delivery is counted and announced through
    /// <see cref="Delivered"/>, so a quest system can pay out scrap, firewood or a rumour later.
    /// </summary>
    public class MindHuman : MonoBehaviour
    {
        static readonly List<MindHuman> s_all = new List<MindHuman>();

        [SerializeField] private string _displayName = "Stranger";
        [Tooltip("What this person does (shown in the monitor; for your own notes and later quests).")]
        [SerializeField] private string _role = "Settler";
        [Tooltip("How many robots may help here at the same time.")]
        [Range(0, 4)] [SerializeField] private int _helperSlots = 2;
        [Tooltip("Helpers search for useful things within this distance (m).")]
        [SerializeField] private float _workRadius = 14f;

        readonly MindRobot[] _helpers = new MindRobot[4];

        public string DisplayName => _displayName;
        public string Role => _role;
        public int HelperSlots => _helperSlots;
        public float WorkRadius => _workRadius;
        /// <summary>Things robots have brought this person so far.</summary>
        public int Deliveries { get; private set; }
        public static IReadOnlyList<MindHuman> All => s_all;

        /// <summary>A robot handed something over: (the human, the robot).</summary>
        public static event System.Action<MindHuman, MindRobot> Delivered;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { s_all.Clear(); Delivered = null; }

        void OnEnable() { if (!s_all.Contains(this)) s_all.Add(this); }
        void OnDisable() => s_all.Remove(this);

#if UNITY_EDITOR
        /// <summary>Editor setup (Tools > Smile Mind).</summary>
        public void EditorSetup(string displayName, string role, int slots, float workRadius)
        {
            _displayName = displayName;
            _role = role;
            _helperSlots = slots;
            _workRadius = workRadius;
        }
#endif

        public int HelperCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _helpers.Length; i++) if (_helpers[i]) n++;
                return n;
            }
        }

        bool HasRoomFor(MindRobot r)
        {
            int n = 0;
            for (int i = 0; i < _helpers.Length; i++)
            {
                if (_helpers[i] == r) return true;
                if (_helpers[i]) n++;
            }
            return n < Mathf.Min(_helperSlots, _helpers.Length);
        }

        /// <summary>Takes the robot on (true), or says no because all slots are taken.</summary>
        public bool Hire(MindRobot r)
        {
            if (!r || !HasRoomFor(r)) return false;
            int free = -1;
            for (int i = 0; i < _helpers.Length; i++)
            {
                if (_helpers[i] == r) return true;
                if (!_helpers[i] && free < 0) free = i;
            }
            if (free < 0) return false;
            _helpers[free] = r;
            return true;
        }

        public void Release(MindRobot r)
        {
            for (int i = 0; i < _helpers.Length; i++) if (_helpers[i] == r) _helpers[i] = null;
        }

        /// <summary>The robot brought something.</summary>
        public void Deliver(MindRobot r)
        {
            Deliveries++;
            Delivered?.Invoke(this, r);
        }

        /// <summary>The nearest human within <paramref name="maxDist"/> who still has a free slot for this robot, or null.</summary>
        public static MindHuman NearestWithWork(Vector3 from, float maxDist, MindRobot forRobot)
        {
            MindHuman best = null;
            float bestD2 = maxDist * maxDist;
            for (int i = 0; i < s_all.Count; i++)
            {
                MindHuman h = s_all[i];
                if (!h || !h.HasRoomFor(forRobot)) continue;
                Vector3 d = h.transform.position - from; d.y = 0f;
                float d2 = d.sqrMagnitude;
                if (d2 < bestD2) { bestD2 = d2; best = h; }
            }
            return best;
        }

        void OnDrawGizmos()
        {
            Gizmos.color = new Color(0.3f, 0.9f, 1f, 0.7f);
            Gizmos.DrawWireSphere(transform.position, _workRadius);
        }
    }
}
