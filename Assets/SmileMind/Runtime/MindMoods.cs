namespace SmileMind
{
    /// <summary>How a robot feels right now, as far as its face can show it (the eye screens read this).</summary>
    public enum MindMood { None, Love, Happy, Angry, Scared, Sleepy, Alert, Curious, LowBattery, Lonely }

    /// <summary>
    /// Picks the mood a robot shows on its eye screen: the mood of what it is saying while it speaks, otherwise the
    /// mood of what it is doing and how it feels. (The robots talk with real voices now; the little emote pictures
    /// that used to sit on the speech bubbles are gone.)
    /// </summary>
    public static class MindMoods
    {
        /// <summary>The mood a robot shows right now.</summary>
        public static MindMood Ambient(MindRobot r)
        {
            MindNeeds n = r.Needs;
            switch (r.Action)
            {
                case MindAction.PowerDown: return MindMood.Sleepy;
                case MindAction.Flee: return MindMood.Scared;
            }
            if (r.Speaking && r.SpeakMood != MindMood.None) return r.SpeakMood;
            switch (r.Action)
            {
                case MindAction.Greet: return n.trust > 0.65f ? MindMood.Love : MindMood.Happy;
                case MindAction.WatchAlex: return MindMood.Curious;
                case MindAction.FollowAlex: return MindMood.Love;
                case MindAction.Campfire: return MindMood.Happy;
                case MindAction.Gather: return r.Seated ? MindMood.Happy : MindMood.None;
                case MindAction.Avoid: return MindMood.Angry;
            }
            if (n.battery < 0.2f) return MindMood.LowBattery;
            if (n.fear > 0.5f) return MindMood.Scared;
            if (n.loneliness > 0.75f) return MindMood.Lonely;
            if (n.curiosity > 0.8f) return MindMood.Curious;
            return MindMood.None;
        }

        /// <summary>The mood of a line said to Alex.</summary>
        public static MindMood ForTalk(MindRobot r, int pester)
        {
            MindNeeds n = r.Needs;
            if (r.Action == MindAction.PowerDown) return MindMood.Sleepy;
            if (r.Action == MindAction.Flee || n.fear > 0.5f) return MindMood.Scared;
            if (pester >= 3) return MindMood.Angry;
            if (n.battery < 0.2f) return MindMood.LowBattery;
            if (r.Personality.archetype == MindArchetype.Grumpy && n.trust < 0.3f) return MindMood.Angry;
            if (n.loneliness > 0.7f) return MindMood.Lonely;
            if (n.trust > 0.65f) return MindMood.Love;
            if (n.curiosity > 0.7f) return MindMood.Curious;
            return n.trust > 0.4f ? MindMood.Happy : MindMood.None;
        }

        /// <summary>The mood of a line in a chat between two robots.</summary>
        public static MindMood ForChat(MindChat how) => how switch
        {
            MindChat.Friendly => MindMood.Happy,
            MindChat.BecameFriends => MindMood.Love,
            MindChat.MadeUp => MindMood.Love,
            MindChat.Bicker => MindMood.Angry,
            MindChat.FellOut => MindMood.Angry,
            MindChat.Insult => MindMood.Angry,
            _ => MindMood.Curious
        };
    }
}
