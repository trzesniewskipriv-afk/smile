using System.Collections.Generic;
using UnityEngine;

namespace SmileMind
{
    public enum MindSpotKind
    {
        Shelter,     // a roof to hide and dry off under
        Charger,     // power for the night
        Gathering,   // a fire where robots meet every few days
        Landmark     // a place worth walking to (the diner, the factory...)
    }

    /// <summary>
    /// A place robots know about: a shelter, a charger, a meeting fire or a landmark.
    /// Drop it on an empty GameObject; robots gather in a ring of <see cref="Radius"/> around it.
    /// A meeting fire can have a fire object (flames, light, warmth) that is switched on only while a meeting is on.
    /// </summary>
    public class MindSpot : MonoBehaviour
    {
        static readonly List<MindSpot> s_all = new List<MindSpot>();

        [SerializeField] private MindSpotKind _kind = MindSpotKind.Shelter;
        [Tooltip("Robots stand in a ring this far from the centre.")]
        [SerializeField] private float _radius = 3f;
        [Tooltip("Landmarks: what this place is (robots announce where they're going).")]
        [SerializeField] private MindPlace _place = MindPlace.None;
        [Tooltip("Meeting fires: the fire to light during a meeting. Leave empty if a fire is always burning here.")]
        [SerializeField] private GameObject _fire;

        public MindSpotKind Kind => _kind;
        public float Radius => _radius;
        public MindPlace Place => _place;
        /// <summary>All enabled spots.</summary>
        public static IReadOnlyList<MindSpot> All => s_all;

        // meeting fires, while the game runs (MindGathering)
        /// <summary>True while this meeting fire burns.</summary>
        public bool Lit { get; private set; }
        internal float NextTalkAt;
        internal int Turn;
        /// <summary>Robots sitting at this fire right now / on their way to it.</summary>
        public int Seated { get; internal set; }
        public int Expected { get; internal set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_all.Clear();

        void OnEnable()
        {
            if (!s_all.Contains(this)) s_all.Add(this);
            if (Application.isPlaying && _kind == MindSpotKind.Gathering && _fire) _fire.SetActive(false);   // lit only on meeting nights
        }

        void OnDisable() => s_all.Remove(this);

        /// <summary>Lights the meeting fire or puts it out.</summary>
        internal void SetLit(bool lit)
        {
            Lit = lit;
            if (_fire && _fire.activeSelf != lit) _fire.SetActive(lit);
        }

#if UNITY_EDITOR
        /// <summary>Editor setup (Tools > Smile Mind).</summary>
        public void EditorSetup(MindSpotKind kind, float radius, MindPlace place = MindPlace.None, GameObject fire = null)
        {
            _kind = kind;
            _radius = radius;
            _place = place;
            _fire = fire;
        }
#endif

        /// <summary>Nearest enabled spot of this kind within <paramref name="maxDist"/> (flat distance), or null.</summary>
        public static MindSpot Nearest(MindSpotKind kind, Vector3 from, float maxDist)
        {
            MindSpot best = null;
            float bestD2 = maxDist * maxDist;
            for (int i = 0; i < s_all.Count; i++)
            {
                var s = s_all[i];
                if (!s || s._kind != kind) continue;
                Vector3 d = s.transform.position - from; d.y = 0f;
                float d2 = d.sqrMagnitude;
                if (d2 < bestD2) { bestD2 = d2; best = s; }
            }
            return best;
        }

        void OnDrawGizmos()
        {
            Gizmos.color = _kind == MindSpotKind.Shelter ? new Color(0.4f, 0.7f, 1f, 0.8f)
                : _kind == MindSpotKind.Charger ? new Color(1f, 0.85f, 0.2f, 0.8f)
                : _kind == MindSpotKind.Gathering ? new Color(1f, 0.45f, 0.1f, 0.9f) : new Color(0.5f, 1f, 0.6f, 0.8f);
            Gizmos.DrawWireSphere(transform.position, _radius);
            Gizmos.DrawLine(transform.position, transform.position + Vector3.up * (_kind == MindSpotKind.Gathering ? 6f : 3f));
        }
    }
}
