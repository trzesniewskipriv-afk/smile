using System.Collections.Generic;
using UnityEngine;

namespace SmileQuest
{
    /// <summary>
    /// Marks someone Alex can talk to about quests. The quest manager adds it by itself to every person listed in the
    /// Quest Book (found by scene object name), so nothing has to be set up by hand. You can also add it yourself.
    /// Things that are not people (a fishing spot, a radio) can use it too: give them a verb ("Fish at") and put a
    /// component implementing <see cref="IQuestTalk"/> on the same object to decide what the talk window shows.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class QuestActor : MonoBehaviour
    {
        static readonly List<QuestActor> s_all = new List<QuestActor>();
        public static IReadOnlyList<QuestActor> All => s_all;

        [SerializeField] private string _id = "";
        [SerializeField] private string _displayName = "";
        [Tooltip("What the prompt says before the name: \"Talk to\" (empty), \"Fish at\", \"Inspect\"...")]
        [SerializeField] private string _verb = "";

        public string Id => _id;
        public string DisplayName => string.IsNullOrEmpty(_displayName) ? _id : _displayName;
        public string Verb => string.IsNullOrEmpty(_verb) ? "Talk to" : _verb;
        /// <summary>Roughly head height, for the talk prompt.</summary>
        public Vector3 Position => transform.position;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_all.Clear();

        public void Setup(string id, string displayName)
        {
            _id = id;
            _displayName = displayName;
        }

        public void Setup(string id, string displayName, string verb)
        {
            _id = id;
            _displayName = displayName;
            _verb = verb;
        }

        void OnEnable() { if (!s_all.Contains(this)) s_all.Add(this); }
        void OnDisable() => s_all.Remove(this);

        public static QuestActor Find(string id)
        {
            for (int i = 0; i < s_all.Count; i++)
                if (s_all[i] && string.Equals(s_all[i]._id, id, System.StringComparison.OrdinalIgnoreCase)) return s_all[i];
            return null;
        }
    }

    /// <summary>
    /// Put this on the same object as a <see cref="QuestActor"/> to write its talk window yourself
    /// (fishing spots, terminals, a toilet robot with opinions). Return null to fall back to the normal quest talk.
    /// </summary>
    public interface IQuestTalk
    {
        Conversation Talk(QuestActor actor);
    }
}
