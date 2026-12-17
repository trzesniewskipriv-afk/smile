using System;
using System.Collections.Generic;
using UnityEngine;

namespace SmileQuest
{
    /// <summary>What one step of a quest asks Alex to do.</summary>
    public enum StepKind
    {
        /// <summary>Walk up to someone (target = their id, e.g. "bubba") and talk to them.</summary>
        TalkTo,
        /// <summary>Have <c>count</c> of an item (target = item id, e.g. "scrap_metal") in your pockets.</summary>
        Collect,
        /// <summary>Kill <c>count</c> animals or robots whose name contains target (e.g. "Wolf").</summary>
        Kill,
        /// <summary>Reach a place: a QuestLocation with id = target, or the position below.</summary>
        GoTo,
        /// <summary>Talk to target and hand over the items the previous Collect steps asked for.</summary>
        HandIn,
    }

    /// <summary>One line someone says, with an optional recorded voice.</summary>
    [Serializable]
    public class QuestLine
    {
        [TextArea(1, 4)] public string text = "";
        [Tooltip("Optional recorded voice for this line.")]
        public AudioClip voice;
        public QuestLine() { }
        public QuestLine(string t) { text = t; }
    }

    [Serializable]
    public class QuestStep
    {
        public StepKind kind = StepKind.TalkTo;
        [Tooltip("Who or what: a person's id (bubba), an item id (raw_meat), an animal name (Wolf) or a place id.")]
        public string target = "";
        [Min(1)] public int count = 1;
        [Tooltip("What the tracker says, e.g. \"Bring Bubba 6 scrap metal\". Empty = written for you.")]
        public string text = "";
        [Tooltip("GoTo without a QuestLocation: where to go (map marker too).")]
        public Vector3 position;
        [Tooltip("GoTo: how close counts as arrived (m).")]
        public float radius = 25f;
        [Tooltip("What the person says when Alex talks to them for this step (TalkTo / HandIn).")]
        public List<QuestLine> lines = new List<QuestLine>();
    }

    [Serializable]
    public class ItemReward
    {
        public string item = "";
        [Min(1)] public int count = 1;
    }

    [Serializable]
    public class QuestDef
    {
        [Tooltip("Short unique name, never change it after release (saves use it).")]
        public string id = "new_quest";
        public string title = "New quest";
        [Tooltip("Who offers it (person id). Empty = it starts by itself when its requirements are met.")]
        public string giver = "";
        [TextArea(2, 5)] public string description = "";
        [Tooltip("Quests that must be finished first.")]
        public List<string> requires = new List<string>();
        [Tooltip("What the giver says when offering the quest.")]
        public List<QuestLine> offer = new List<QuestLine>();
        [Tooltip("What the giver says while the quest is still running and Alex has nothing to hand in.")]
        public QuestLine waiting = new QuestLine();
        public List<QuestStep> steps = new List<QuestStep>();
        [Tooltip("Said at the end (by whoever the last step was with).")]
        public List<QuestLine> complete = new List<QuestLine>();
        [Header("Reward")]
        public List<ItemReward> items = new List<ItemReward>();
        public float xp = 50f;
        [Tooltip("The rumour about lost tech Alex hears. It goes into the journal.")]
        [TextArea(2, 4)] public string rumour = "";
    }

    /// <summary>A person who can talk: their name, and what they say when there is no quest to talk about.</summary>
    [Serializable]
    public class QuestPerson
    {
        public string id = "";
        public string displayName = "";
        [Tooltip("Scene object name to find them by (e.g. NPC_Bubba). Empty = NPC_ + id.")]
        public string sceneObject = "";
        public List<QuestLine> greetings = new List<QuestLine>();
    }

    /// <summary>
    /// The whole story's quests in one file: Assets/SmileQuest/Resources/SmileQuest/QuestBook.asset.
    /// Open it in the Inspector to write quests, lines and rewards, no code needed.
    /// The baked world map picture for the minimap lives here too.
    /// </summary>
    [CreateAssetMenu(menuName = "Smile/Quest Book", fileName = "QuestBook")]
    public class QuestBook : ScriptableObject
    {
        public const string ResourcePath = "SmileQuest/QuestBook";

        public List<QuestPerson> people = new List<QuestPerson>();
        public List<QuestDef> quests = new List<QuestDef>();

        [Header("Map (Tools > Smile Quest > Bake map picture)")]
        public Texture2D mapTexture;
        [Tooltip("World X/Z of the map picture's bottom-left corner.")]
        public Vector2 mapMin = Vector2.zero;
        [Tooltip("World width/length the picture covers (m).")]
        public Vector2 mapSize = new Vector2(4096f, 4096f);

        static QuestBook s_loaded;
        public static QuestBook Load() { if (!s_loaded) s_loaded = Resources.Load<QuestBook>(ResourcePath); return s_loaded; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_loaded = null;

        public QuestDef Quest(string id)
        {
            for (int i = 0; i < quests.Count; i++) if (quests[i].id == id) return quests[i];
            return null;
        }

        public QuestPerson Person(string id)
        {
            for (int i = 0; i < people.Count; i++) if (string.Equals(people[i].id, id, StringComparison.OrdinalIgnoreCase)) return people[i];
            return null;
        }
    }
}
