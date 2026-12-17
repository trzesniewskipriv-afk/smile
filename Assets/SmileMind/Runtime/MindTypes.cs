using UnityEngine;

namespace SmileMind
{
    /// <summary>Everything a robot can decide to do. The first <see cref="MindActions.ScoredCount"/> compete on score each think.</summary>
    public enum MindAction
    {
        Wander,       // potter about around home
        Recharge,     // sunbathe (day), sit at a charger or fire (night), or power-save
        Shelter,      // go to a shelter spot (or home) to dry off and hide from the dark
        Campfire,     // sit in a circle round the fire at night
        FollowAlex,   // tag along behind Alex (needs trust)
        Greet,        // run up to Alex and wiggle
        Flee,         // run from a predator
        VisitFriend,  // walk over to another robot and chat
        WatchAlex,    // keep a polite (or suspicious) distance and stare
        Job,          // helper robots: fetch and carry for a human (MindHuman)
        Travel,       // a journey across the map: to an old friend, a landmark or just somewhere new
        Gather,       // every few days: walk to the meeting fire and sit down with the group
        Avoid,        // a rival is close: walk off in a huff
        PowerDown     // battery flat: not chosen, forced
    }

    /// <summary>A rough character type; it only seeds the personality numbers and gives the monitor something to show.</summary>
    public enum MindArchetype { Nervous, Chatty, Explorer, Loyal, Grumpy, Dreamer }

    /// <summary>Well-known places a landmark spot can stand for (each has its own "I'm off to..." line).</summary>
    public enum MindPlace { None, Farm, Diner, GasStation, Factory, Town, Trader, Lake, Cave }

    /// <summary>The six needs, each 0..1. High battery/trust = good; high rust/fear/curiosity/loneliness = itch to scratch.</summary>
    [System.Serializable]
    public struct MindNeeds
    {
        [Range(0f, 1f)] public float battery;
        [Range(0f, 1f)] public float rust;
        [Range(0f, 1f)] public float fear;
        [Range(0f, 1f)] public float curiosity;
        [Range(0f, 1f)] public float loneliness;
        [Tooltip("Trust in Alex.")]
        [Range(0f, 1f)] public float trust;

        public void Clamp()
        {
            battery = Mathf.Clamp01(battery); rust = Mathf.Clamp01(rust); fear = Mathf.Clamp01(fear);
            curiosity = Mathf.Clamp01(curiosity); loneliness = Mathf.Clamp01(loneliness); trust = Mathf.Clamp01(trust);
        }
    }

    /// <summary>Fixed traits, each 0..1. They scale how fast needs grow and how much each action appeals.</summary>
    [System.Serializable]
    public struct MindPersonality
    {
        public MindArchetype archetype;
        [Range(0f, 1f)] public float bravery;
        [Range(0f, 1f)] public float sociability;
        [Range(0f, 1f)] public float curiosity;
        [Tooltip("How quickly this robot learns to trust (and how much it likes following and helping).")]
        [Range(0f, 1f)] public float loyalty;
    }

    /// <summary>Names, colours and the one-line "thoughts" shown in the monitor.</summary>
    public static class MindActions
    {
        public const int Count = 14;
        public const int ScoredCount = 13;   // PowerDown is forced, never scored

        public static readonly string[] Names =
        {
            "Wander", "Recharge", "Shelter", "Campfire", "Follow Alex", "Greet", "Flee", "Visit friend", "Watch Alex",
            "Help human", "Travel", "Gathering", "Avoid rival", "Power down"
        };

        static readonly string[][] Thoughts =
        {
            new[] { "Exploring. Possibly lost. Definitely lost.", "Walking in a random direction with total confidence.", "Looking for the meaning of life. Or a socket." },
            new[] { "Sunbathing. Solar panels say thank you.", "Recharging. Do not disturb. Do not unplug.", "Low battery. Feeling about 12% myself." },
            new[] { "Taking cover. The outdoors has too much outside.", "Hiding from the dark. The dark knows what it did.", "Staying dry. Rust is not a personality." },
            new[] { "Campfire time. Warm, crackly, very cosy.", "Sitting by the fire, pretending to toast a marshmallow.", "Fire: 10/10. Would sit near again." },
            new[] { "Following Alex. Alex knows the way. Probably.", "Tailing the human. Best human so far. Only human so far.", "Where Alex goes, I go. Unless it's a lake." },
            new[] { "Hello human! Hello hello hello!", "Initiating friendly wiggle protocol.", "A human! Act natural. Wiggle." },
            new[] { "NOPE. Wolf. Running.", "Tactical retreat! Very tactical. Mostly retreat.", "Fight or flight? Flight. Always flight." },
            new[] { "Visiting a friend. Has gossip. Will share.", "Social call. Robots need friends too.", "Going to say hi to a fellow lost unit." },
            new[] { "Watching the human from a safe distance. For science.", "Observing Alex. Taking notes. 47 pages so far.", "Is the human friendly? Data inconclusive." },
            new[] { "Working for a human. Paid in compliments.", "Fetching things. Possibly useful things.", "Employee of the month. Only employee." },
            new[] { "On a journey. Destination: over there somewhere.", "Long walk. Good for the gears.", "Travelling. Are we there yet? No." },
            new[] { "Meeting night. Heading for the fire.", "Off to the meeting. Best night of the week.", "Group chat tonight. The real kind. Walking there." },
            new[] { "Not talking to that unit. Leaving. Loudly.", "Avoiding a certain someone.", "Hmph." },
            new[] { "Battery flat. Please insert sunshine.", "Zzz. Dreaming of electric sheep.", "Powered down. Will reboot when the sun shows up." }
        };

        static readonly Color[] Colors =
        {
            new Color(0.55f, 0.85f, 0.55f), new Color(1f, 0.85f, 0.25f), new Color(0.45f, 0.65f, 1f), new Color(1f, 0.5f, 0.2f),
            new Color(0.35f, 1f, 0.9f), new Color(1f, 0.55f, 0.85f), new Color(1f, 0.25f, 0.25f), new Color(0.75f, 0.55f, 1f),
            new Color(0.85f, 0.85f, 0.85f), new Color(0.95f, 0.75f, 0.45f), new Color(0.4f, 0.8f, 0.75f), new Color(1f, 0.65f, 0.3f),
            new Color(0.8f, 0.4f, 0.55f), new Color(0.35f, 0.35f, 0.35f)
        };

        /// <summary>A colour per action (monitor bars and gizmos).</summary>
        public static Color ColorOf(MindAction a) => Colors[(int)a];

        /// <summary>A thought for the action; <paramref name="variant"/> picks the line (no allocation).</summary>
        public static string Thought(MindAction a, int variant)
        {
            var lines = Thoughts[(int)a];
            return lines[(variant & int.MaxValue) % lines.Length];
        }
    }
}
