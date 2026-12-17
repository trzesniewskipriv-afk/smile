using System.Collections.Generic;
using UnityEngine;

namespace SmileQuest
{
    /// <summary>A named place for GoTo steps and map markers (optional: a step can also just hold a position).</summary>
    public sealed class QuestLocation : MonoBehaviour
    {
        static readonly List<QuestLocation> s_all = new List<QuestLocation>();

        [SerializeField] private string _id = "";
        [SerializeField] private float _radius = 25f;

        public string Id => _id;
        public float Radius => _radius;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_all.Clear();

        void OnEnable() { if (!s_all.Contains(this)) s_all.Add(this); }
        void OnDisable() => s_all.Remove(this);

        public static QuestLocation Find(string id)
        {
            for (int i = 0; i < s_all.Count; i++)
                if (s_all[i] && string.Equals(s_all[i]._id, id, System.StringComparison.OrdinalIgnoreCase)) return s_all[i];
            return null;
        }

        void OnDrawGizmos()
        {
            Gizmos.color = new Color(1f, 0.8f, 0.2f, 0.8f);
            Gizmos.DrawWireSphere(transform.position, _radius);
        }
    }
}
