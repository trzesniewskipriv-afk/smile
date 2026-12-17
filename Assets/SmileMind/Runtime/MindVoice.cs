using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace SmileMind
{
    /// <summary>One thing a robot is about to say: a sentence pattern plus the numbers that go into it.</summary>
    public readonly struct MindLine
    {
        /// <summary>The sentence with its blanks: {u} own unit number, {o} another robot's number, {t} trust %,
        /// {b} battery %, {r} rust %, {p} times pestered, {d} days.</summary>
        public readonly string Template;
        /// <summary>The unit number for {o}.</summary>
        public readonly int Other;
        /// <summary>The number for {p} and {d}.</summary>
        public readonly int Count;

        public MindLine(string template, int other, int count) { Template = template; Other = other; Count = count; }
        public bool IsEmpty => string.IsNullOrEmpty(Template);
    }

    /// <summary>
    /// Everything the robots can say. Picks one line from a robot's character, its needs, its trust in Alex, what it is
    /// doing and what has been going on in its social life (friends, fights, the campfire meeting, its job).
    ///
    /// The robots speak these lines out loud. The voice files are made from this very file by
    /// Tools/SmileMindVoice/make_voices.py, which reads every sentence between the two "speech" markers below.
    /// So: after changing, adding or removing a sentence here, run that script again (see its README), otherwise the
    /// robot falls back to beeps for the new sentence. Keep the sentences plain English letters (no accents, no emoji).
    /// </summary>
    public static class MindVoice
    {
        static readonly StringBuilder s_sb = new StringBuilder(256);

        // <speech>
        // ------------------------------------------------------------------ first meeting, one per character type
        // order = MindArchetype: Nervous, Chatty, Explorer, Loyal, Grumpy, Dreamer
        static readonly string[] Intro =
        {
            "Unit {u}. Nervous model. Please don't make any sudden... any movements, really.",
            "Unit {u}! A human! I prepared 400 topics. Topic one: hi!",
            "Unit {u}, explorer class. I have mapped 3% of this forest. It's mostly trees.",
            "Unit {u}, reporting for duty. Whose duty? Unclear. Yours now, I guess.",
            "Unit {u}. Yes, I talk. No, I don't want to.",
            "Unit {u}. Do you ever look at the sky and think it's just a very big screensaver?"
        };

        // ------------------------------------------------------------------ character type x trust (low / mid / high)
        static readonly string[][] ByType =
        {
            // Nervous
            new[] { "Please stay four metres away. Five if you're holding something.",
                    "Are you going to kick me? Asking for a friend. The friend is me.",
                    "I calculated 37 ways this conversation goes wrong. This is way 12." },
            new[] { "Oh. It's you. The not-scary human. Mostly not scary.",
                    "My trust in you is {t}%. That's huge for me. I don't trust my own shadow.",
                    "Is that a wolf behind you? No? OK. Carry on. Slowly." },
            new[] { "When you're around, my fear sensor only beeps a little. That's friendship, probably.",
                    "I stand near you because wolves statistically eat the slower one. Nothing personal.",
                    "Unit {u} feels safe. Unit {u} would like this logged." },
            // Chatty
            new[] { "I don't trust you yet, but I have to tell someone about this rock I saw.",
                    "My friends say you're weird. My friends walk into lakes, so.",
                    "I'm chatting with you, but in a guarded way. Guarded chatting. Is that a thing?" },
            new[] { "Did you know Unit {o} thinks the moon is a lamp? I told everyone.",
                    "I've talked to trees all day. You're an upgrade. Slightly.",
                    "Your trust score is {t}%! I told everyone. Everyone is three robots and a squirrel." },
            new[] { "You're my favourite human! You're also the only human! Still counts!",
                    "I wrote you a song. It's just beeps. Forty minutes of beeps.",
                    "Best friends? Best friends. I already told the whole forest." },
            // Explorer
            new[] { "You're standing in my survey area. Please don't step on the data.",
                    "Human observed. Classification: suspicious biped.",
                    "I'll keep exploring. You keep doing... whatever it is you do." },
            new[] { "Found a rock shaped like a rock. Very rare. Well. Every rock is.",
                    "There's something odd behind the hangar. I'm 60% sure it's a bush.",
                    "Map status: forest. Also forest. Bonus forest up north." },
            new[] { "Want to explore together? I'll navigate. I'm only lost 80% of the time.",
                    "I marked your position as home on my map. Don't make it weird.",
                    "With you around, my exploring range doubles. My courage too. Mostly the range." },
            // Loyal
            new[] { "I could follow you. I won't. Yet. You're on probation.",
                    "Prove you're nice and I'll follow you anywhere. Except the lake.",
                    "Trust is earned. Current balance: {t}%." },
            new[] { "I'm warming up to you. Like a toaster. A loyal toaster.",
                    "Unit {u} has updated your trust score to {t}%. Congratulations.",
                    "Say the word and I'll follow. The word is please. Or battery." },
            new[] { "Where you go, I go. Unless it's the lake. Even then, maybe.",
                    "Unit {u} will defend you. With beeping. Aggressive beeping.",
                    "Ready for orders! I can't do anything yet, but I'm so ready!" },
            // Grumpy
            new[] { "Unit {u} remembers you. Unit {u} is not impressed.",
                    "Go away. I'm busy rusting.",
                    "My grudge folder is two gigabytes. Want to be in it?" },
            new[] { "You're tolerable. Don't let it go to your head.",
                    "Trust score: {t}%. Don't celebrate. It's a rounding error.",
                    "Everyone keeps saying hi. Hi is overrated. ...Hi." },
            new[] { "Fine. You're my friend. Tell anyone and I'll deny it.",
                    "I don't like humans. You're an exception. A rare one. Like a bug in my code.",
                    "I saved you a spot in the sun. Don't read into it." },
            // Dreamer
            new[] { "Shh. I'm listening to the trees compile.",
                    "You have a loud aura. Please turn it down a little.",
                    "I dreamed of a human once. You're... different from the dream." },
            new[] { "Do you think the scientist dreamed of us? Or only of spare parts?",
                    "If I rust completely, will I become part of the forest? Beautiful. Terrifying.",
                    "The stars are just other robots' indicator lights. Probably." },
            new[] { "When the sun hits my panels I think of you. That's weird. Ignore that.",
                    "You and me, human. Two lost things in a very big forest.",
                    "I dreamed we fixed Adam together. Then he made us pancakes. We can't eat pancakes." }
        };

        // ------------------------------------------------------------------ need-driven lines
        static readonly string[] LowBattery =
        {
            "Battery at {b}%. Talking costs power. Make it count.",
            "Can't chat. Saving energy. ...That sentence cost me a lot.",
            "Do you have a sun in your pocket? I need a sun."
        };
        static readonly string[] Rusty =
        {
            "I'm {r}% rust. Please don't say oxidation near me.",
            "Everything creaks. Even my opinions creak.",
            "Do you have oil? Asking for my knees."
        };
        static readonly string[] Scared =
        {
            "Something's out there. Shh. Don't let it hear our feelings.",
            "I heard a wolf. Or a stick. Sticks are scary too.",
            "Stay close. For your safety. Mostly for mine."
        };
        static readonly string[] Lonely =
        {
            "You came to talk to me? Best day of my operational life.",
            "Nobody visits. I talk to a stump. The stump is a bad listener.",
            "Stay a while? I'll be quiet. I won't. But I'll try."
        };
        static readonly string[] Curious =
        {
            "What are you? Where are you from? Can I scan your shoes?",
            "Why do humans blink? Is it a firmware thing?",
            "Tell me everything. Start with: what's a sandwich?"
        };
        static readonly string[] Night =
        {
            "It's dark. I'm not scared. My fear sensor is just very... enthusiastic.",
            "At night the forest makes noises that aren't in my database.",
            "Campfire tonight? I'll bring nothing. I own nothing."
        };

        // ------------------------------------------------------------------ special states
        static readonly string[] Pestered =
        {
            "That's {p} hellos in a row. Unit {u} needs a break.",
            "Error 429: too many hellos. Please try again later.",
            "I'm out of things to say. Come back after a firmware update.",
            "Poke me one more time and I'm telling Unit {o}."
        };
        static readonly string[] Asleep =
        {
            "Mmm... battery {b}%... five more minutes...",
            "Dreaming of... electric sheep... baa... beep...",
            "Beep... beep... low power... beep."
        };
        static readonly string[] Fleeing =
        {
            "Not now! Wolf!",
            "Talk later! Running now!",
            "Can't chat! Being chased by nature!"
        };

        // ------------------------------------------------------------------ social life, told to Alex
        static readonly string[] AboutFriend =
        {
            "My best friend is Unit {o}. We share a charger. That's commitment.",
            "Unit {o} and I go way back. All the way to the factory.",
            "Have you met Unit {o}? Best robot I know. Don't tell Unit {o}.",
            "If you see Unit {o}, say hi from me. Actually, say beep. It's our thing."
        };
        static readonly string[] AboutRival =
        {
            "Unit {o} and I are not speaking. I am speaking about it, though. A lot.",
            "Do not mention Unit {o}. I just mentioned Unit {o}. Now I'm upset.",
            "Unit {o} said my antenna is crooked. My antenna is artistic.",
            "I am avoiding Unit {o}. It is a full-time job."
        };
        static readonly string[] RecentFight =
        {
            "I just had a fight with Unit {o}. I won. Nobody saw. But I won.",
            "Unit {o} and I had words. Mostly beeps. Angry beeps.",
            "Don't ask about Unit {o}. We fell out. Over a rock. It was my rock."
        };
        static readonly string[] RecentMadeUp =
        {
            "Unit {o} and I made up! We are friends again. I am leaking oil. Happy oil.",
            "Good news. Unit {o} said sorry. I said sorry louder. Friends again.",
            "Me and Unit {o}? All fixed. Time and a campfire. Works on everything but rust."
        };
        static readonly string[] RecentNewFriend =
        {
            "I made a friend! Unit {o}! We have so much in common. We are both robots.",
            "Unit {o} is my friend now. It's official. I logged it.",
            "Guess who has a new friend. Me. It's Unit {o}. Don't be jealous."
        };
        static readonly string[] MeetingTonight =
        {
            "Campfire meeting tonight. Everyone will be there. Bring nothing. We own nothing.",
            "Tonight we meet at the fire. I have been practising my story.",
            "Big night tonight. The fire, the gossip, Unit {o} telling the same joke again."
        };
        static readonly string[] MeetingTomorrow =
        {
            "Campfire meeting tomorrow night. I am already nervous.",
            "Tomorrow evening we all meet at the fire. Best night of the week."
        };
        static readonly string[] MeetingInDays =
        {
            "The next campfire meeting is in {d} days. I am counting. I am good at counting.",
            "{d} more days until we meet at the fire. Not that I am excited. I am very excited."
        };
        static readonly string[] AtTheFire =
        {
            "Shh. It's meeting night. Sit down. Humans can sit, right?",
            "Welcome to the fire, human. The rules: no kicking, no water.",
            "You came to our meeting! Nobody tell the grumpy ones."
        };
        static readonly string[] ToTheFire =
        {
            "Can't stop. Meeting tonight. The good seats go fast.",
            "Walking to the campfire. Are we there yet? No."
        };
        static readonly string[] Working =
        {
            "I have a job now. I carry things for a human. Mostly sticks. Important sticks.",
            "Sorry, on shift. A human needs a hand. I have two. Sort of.",
            "I help the settlers now. The pay is zero. The compliments are excellent."
        };
        static readonly string[] WantsWork =
        {
            "I like helping. Point me at a human who needs a hand.",
            "If you know a human who needs things carried, I am your robot."
        };
        static readonly string[] OnATrip =
        {
            "I'm on a journey. Don't ask where. I don't know either.",
            "Just passing through. So much map, so little battery.",
            "I walk, therefore I am. Somewhere else, soon."
        };
        static readonly string[] OnATripToFriend =
        {
            "I am on my way to see Unit {o}. It's a long walk. Worth it.",
            "Can't stay. Unit {o} is waiting. Probably. I didn't call ahead."
        };
        static readonly string[] Gifts =
        {
            "Here. I found this. It's for you. Don't make it weird.",
            "A present, human. I carried it all day. It is slightly chewed. Not by me.",
            "Take this. Friends give friends scrap. It's the law."
        };

        // ------------------------------------------------------------------ said out loud when something starts (null = silent)
        static readonly string[][] Barks =
        {
            /* Wander      */ new[] { "I wonder what's over there.", "Exploring! Possibly lost!", "Adventure mode: on." },
            /* Recharge    */ new[] { "Sun. Panels. Bliss.", "Charging. Do not disturb.", "Low battery. Must... find... sun..." },
            /* Shelter     */ new[] { "Too much outside. Going inside.", "Rust alert! Need a roof!", "The dark is looking at me." },
            /* Campfire    */ new[] { "Fire! Warm! Cosy!", "Campfire time!", "Scooch over, Unit {o}." },
            /* FollowAlex  */ new[] { "Wait for me!", "Following the human!", "Right behind you! Literally." },
            /* Greet       */ new[] { "Human! Hi! Hi! Hi!", "Hello human!", "Wiggle protocol engaged!" },
            /* Flee        */ new[] { "Wolf! Nope!", "Tactical retreat!", "Every robot for itself!" },
            /* VisitFriend */ null,   // the chat itself does the talking
            /* WatchAlex   */ new[] { "I'm not staring. I'm observing.", "Hmm. Suspicious human.", "Taking notes..." },
            /* Job         */ null,   // the news lines below do the talking
            /* Travel      */ null,
            /* Gather      */ null,
            /* Avoid       */ null,
            /* PowerDown   */ new[] { "Battery... flat... bye...", "Shutting dow...", "Goodnight, cruel world. See you at sunrise." }
        };

        static readonly string[] SpottedWary = { "A human. Hmm.", "Human detected. Keeping my distance.", "Oh. It's the human." };
        static readonly string[] SpottedOk = { "Oh! The human!", "Human spotted.", "Hello there, human." };
        static readonly string[] SpottedFriend = { "It's Alex! Hi, Alex!", "My favourite human!", "Alex! Over here!" };
        static readonly string[] Reboot = { "Rebooting. Where was I? Who was I?", "System online. Good morning, world.", "I'm awake. Did I miss anything?" };

        static readonly string[] TripToFriend =
        {
            "I'm off to visit Unit {o}. Don't wait up.",
            "Unit {o}, here I come. Eventually.",
            "Time to go and see Unit {o}. Long walk. Good friend."
        };
        // order = MindPlace: None, Farm, Diner, GasStation, Factory, Town, Trader, Lake, Cave
        static readonly string[][] TripToPlace =
        {
            null,
            new[] { "I'm going back to the farm. For old times' sake.", "To the scientist's farm. Maybe he left the charger on." },
            new[] { "I'm off to the diner. I can't eat. I like the lights.", "To the diner! I hear the parking is excellent." },
            new[] { "I'm going to the gas station. Just to smell the oil.", "To the gas station. Window shopping. For oil." },
            new[] { "I'm heading to the factory. I think I was born there.", "To the factory. Visiting relatives." },
            new[] { "I'm going to town. So many walls. So little forest.", "To the town! Maybe a human lives there. Maybe a cat." },
            new[] { "I'm off to the trader's camp. Just looking. I have no money.", "To the trader. I will trade a rock for a better rock." },
            new[] { "I'm going to the lake. To look at it. From far away.", "To the lake! Carefully. Very carefully." },
            new[] { "I'm going to the cave. It is dark. I am brave. Mostly.", "To the cave. If I am not back, I got scared and went home." }
        };
        static readonly string[] TripAnywhere =
        {
            "I'm going for a long walk. Somewhere new.",
            "Time to see what's over the hill. Probably more hill.",
            "Adventure calls. It has a quiet voice, but I heard it.",
            "Off I go. If anyone asks, I went that way."
        };
        static readonly string[] TripEnd =
        {
            "I have arrived. Somewhere. It looks nice.",
            "New place. Same trees. I like it.",
            "Journey complete. Battery not happy. I am happy."
        };
        static readonly string[] TripEndFriend =
        {
            "Made it. Now, where is Unit {o}?",
            "I walked all this way to see Unit {o}. Worth every volt."
        };
        static readonly string[] JobStart = { "Reporting for work. What needs carrying?", "Helper unit {u}, on shift.", "Good day, human. I will fetch things now." };
        static readonly string[] JobDelivery = { "Delivery! One useful thing. Probably useful.", "Here you go. I found it myself.", "For you. Don't ask where it was." };
        static readonly string[] JobEnd = { "Shift over. I am going on my break.", "That's enough work for one robot. See you later.", "Work done. Time for some sun." };
        static readonly string[] GatherSetOff =
        {
            "Meeting night. I'm off to the fire.",
            "Campfire tonight! I'm leaving now to get a good seat.",
            "Time to walk to the meeting. See you by the fire."
        };
        static readonly string[] GatherArrive =
        {
            "I'm here! Did I miss anything?",
            "Good evening, everyone. Scooch over.",
            "Made it to the fire. Hello, hello, hello.",
            "Evening. Who saved me a seat? Nobody? Fine."
        };
        static readonly string[] GatherLeave = { "Good meeting. See you all at the next one.", "Goodnight, everyone. Mind the lake.", "That was nice. Same fire, next time." };
        static readonly string[] AvoidRival =
        {
            "Oh no. Unit {o}. I'm leaving.",
            "I am not talking to Unit {o}. I am walking away. Watch me walk.",
            "Unit {o} is here. Suddenly I have to be somewhere else.",
            "Hmph."
        };

        // ------------------------------------------------------------------ robot to robot: strangers and small talk
        static readonly string[][] ChatAboutAlex =
        {
            new[] { "Careful with the human. Stomps around like a bulldozer with feelings.",
                    "The human looked at me. I didn't like it.",
                    "I'm keeping an eye on the human. Both eyes. All four eyes." },
            new[] { "Have you met the human? Soft. Walks on two legs like a show-off.",
                    "The human waved at me. Or swatted a fly. Unclear.",
                    "The human's OK, I think. Data still loading." },
            new[] { "The human said hi to me today. Best day of my life.",
                    "The human is nice. Nine out of ten. Minus one for no oil.",
                    "I followed the human. It went great. I only fell over twice." }
        };
        static readonly string[] ChatGossip =
        {
            "Did you hear? Unit {o} walked into the lake again.",
            "My battery's at {b}%. How's yours? Don't lie.",
            "I think the scientist is still out there. Or at least his socks are.",
            "Rumour says Adam is waking up. Rumour also says the moon is a lamp."
        };
        static readonly string[] ChatSmall =
        {
            "Nice weather for solar panels.",
            "Do I know you? You look like a toaster I once met.",
            "How's your battery? Mine is fine. Thank you for asking. You didn't ask."
        };
        static readonly string[] ReplyAgree = { "Same. Couldn't beep it better.", "Facts.", "Writing that down." };
        static readonly string[] ReplyNicer = { "What? The human's great! You're just rusty.", "Hm. The human was nice to me.", "Agree to disagree. Respectfully. Beep." };
        static readonly string[] ReplyMeaner = { "Nice? The human? Did your sensors get wet?", "Hmm. My data says otherwise.", "You trust too easily. That's how you end up in a lake." };
        static readonly string[] ReplyGossip = { "No way.", "Typical.", "Beep. That's all I have to say about that." };
        static readonly string[] ReplySmall = { "Hm. Could be.", "Interesting. Tell me more. Later.", "Beep." };

        // ------------------------------------------------------------------ robot to robot: friends, fights and making up
        static readonly string[] FriendlyOpen =
        {
            "Unit {o}! My favourite unit!",
            "There you are, Unit {o}. I saved you some sun.",
            "Guess what I found today, Unit {o}. A stick. A really good stick.",
            "Unit {o}, you will not believe what the squirrel did."
        };
        static readonly string[] FriendlyReply = { "Good to see you, Unit {o}.", "Ha! Tell me everything.", "You always say that. I always like it.", "Best news all day." };
        static readonly string[] NewFriendOpen =
        {
            "You know what, Unit {o}? I like you. Friends?",
            "Unit {o}, I think we are friends now. I checked. We are."
        };
        static readonly string[] NewFriendReply = { "Friends. Logged and saved.", "I thought you'd never ask. Friends!", "Yes. But I am not sharing my charger." };
        static readonly string[] BickerOpen =
        {
            "Unit {o}, you are standing in my sun.",
            "That is not how you beep, Unit {o}.",
            "Unit {o}, you tell that story wrong every time."
        };
        static readonly string[] BickerReply = { "It's my sun too.", "I beep how I like.", "Do not start with me today." };
        static readonly string[] FellOutOpen =
        {
            "That's it, Unit {o}. We are done. Done!",
            "Unit {o}, you rusty bucket. I never want to see you again.",
            "I trusted you, Unit {o}. And you told everyone about the lake."
        };
        static readonly string[] FellOutReply = { "Fine! I never liked your antenna anyway.", "Good! More sun for me!", "You will regret this. In about three days." };
        static readonly string[] InsultOpen =
        {
            "Oh look. Unit {o}. Still squeaking.",
            "Unit {o}. I see the junkyard let you out.",
            "Did someone leave a toaster here? Oh. It's Unit {o}."
        };
        static readonly string[] InsultReply = { "Says the walking tin can.", "I have met smarter kettles.", "Your mother was a vending machine.", "Talk to the antenna." };
        static readonly string[] MadeUpOpen =
        {
            "Unit {o}... I am sorry about what I said. About your antenna.",
            "Unit {o}, I miss arguing with you. Truce?",
            "Life is too short for grudges, Unit {o}. Well. Our batteries are."
        };
        static readonly string[] MadeUpReply = { "I am sorry too. Friends again?", "Truce. But I was right.", "Come here, you old bucket of bolts.", "Finally. I ran out of insults days ago." };

        // ------------------------------------------------------------------ campfire stories
        static readonly string[] Stories =
        {
            "So there I was. Face to face with a wolf. I beeped. It left. True story.",
            "Long ago, the scientist built us all in one night. Then he lost his keys. And us.",
            "They say on quiet nights you can hear Adam snoring. Robots do not snore. And yet.",
            "I once walked into the lake. For science. The science was wet.",
            "One day we will all be repaired. Shiny. No rust. I saw it in a dream.",
            "I saw the human eat a thing today. With its face. Disgusting. Amazing.",
            "My first memory? A screwdriver. A warm, friendly screwdriver.",
            "Let me tell you about the time I found a sock. Nobody knows whose sock.",
            "Some say the moon is a lamp. I say, who changes the bulb?",
            "Once I charged for a whole day. I felt like a toaster. A powerful toaster.",
            "The scientist said one day a human would come and fix Adam. Maybe that's the one.",
            "I remember the factory. Warm. Loud. Smelled like new paint."
        };
        static readonly string[] StoryReactions =
        {
            "Ooh.", "Tell it again!", "That never happened.", "Classic.", "I got goosebumps. I mean, static.",
            "You tell that one every meeting.", "Beautiful. I am leaking a little.", "Ha ha ha. Beep."
        };
        // </speech>

        /// <summary>Trust band: 0 wary, 1 neutral, 2 friendly.</summary>
        public static int Band(float trust) => trust < 0.3f ? 0 : trust < 0.65f ? 1 : 2;

        // ================================================================== choosing a line
        /// <summary>What a robot answers when Alex talks to it (press the talk key).</summary>
        public static MindLine ForPlayer(MindRobot r, int pester, MindWorld w, MindSettings s)
        {
            MindNeeds n = r.Needs;
            int turn = r.Unit * 7 + r.TalkCount;   // walks through a pool in a per-robot order: no repeats back to back
            if (r.Action == MindAction.PowerDown) return Make(Asleep, turn, r);
            if (r.Action == MindAction.Flee) return Make(Fleeing, turn, r);
            if (pester >= 3) return Make(Pestered, turn, r, 0, pester + 1);
            if (r.TalkCount <= 1) return new MindLine(Intro[(int)r.Personality.archetype], 0, 0);

            float roll = Random.value;
            if (n.battery < 0.2f && roll < 0.7f) return Make(LowBattery, turn, r);
            if (n.fear > 0.5f && roll < 0.7f) return Make(Scared, turn, r);

            // what it is in the middle of
            if (roll < 0.65f)
            {
                if (r.Action == MindAction.Gather) return Make(r.Seated ? AtTheFire : ToTheFire, turn, r);
                if (r.Boss) return Make(Working, turn, r);
                if (r.LastChatUnit > 0 && r.LastChatAge < 600f)
                {
                    switch (r.LastChat)
                    {
                        case MindChat.FellOut:
                        case MindChat.Insult: return Make(RecentFight, turn, r, r.LastChatUnit);
                        case MindChat.MadeUp: return Make(RecentMadeUp, turn, r, r.LastChatUnit);
                        case MindChat.BecameFriends: return Make(RecentNewFriend, turn, r, r.LastChatUnit);
                    }
                }
                if (r.HasTrip) return r.TripFriend ? Make(OnATripToFriend, turn, r, r.TripFriend.Unit) : Make(OnATrip, turn, r);
            }

            // its social life, a different subject each time
            if (roll > 0.55f)
            {
                IReadOnlyList<MindRobot> robots = MindDirector.Robots;
                for (int k = 0; k < 4; k++)
                {
                    switch ((r.TalkCount + r.Unit + k) % 4)
                    {
                        case 0:
                        {
                            MindRobot friend = MindSocial.BestFriendOf(r, robots, MindSocial.FriendAt, out _);
                            if (friend) return Make(AboutFriend, turn, r, friend.Unit);
                            break;
                        }
                        case 1:
                        {
                            int days = MindGathering.DaysToNext(w, s);
                            if (days == 0) return Make(MeetingTonight, turn, r);
                            if (days == 1) return Make(MeetingTomorrow, turn, r);
                            if (days > 1) return Make(MeetingInDays, turn, r, 0, days);
                            break;
                        }
                        case 2:
                        {
                            MindRobot rival = MindSocial.WorstRivalOf(r, robots, out _);
                            if (rival) return Make(AboutRival, turn, r, rival.Unit);
                            break;
                        }
                        default:
                            if (r.HelperType && !r.Boss && w != null && r.IsHelper(w, s)) return Make(WantsWork, turn, r);
                            break;
                    }
                }
            }

            bool night = w != null && w.IsNight;
            if (n.rust > 0.6f && roll < 0.5f) return Make(Rusty, turn, r);
            if (n.loneliness > 0.7f && roll < 0.5f) return Make(Lonely, turn, r);
            if (night && roll < 0.3f) return Make(Night, turn, r);
            if (n.curiosity > 0.8f && roll < 0.35f) return Make(Curious, turn, r);
            return Make(ByType[(int)r.Personality.archetype * 3 + Band(n.trust)], turn, r);
        }

        /// <summary>The line that goes with a present for Alex.</summary>
        public static MindLine Gift(MindRobot r) => Make(Gifts, Random.Range(0, Gifts.Length), r);

        /// <summary>A short line when a robot starts something new; empty if this action is a quiet one.</summary>
        public static MindLine Bark(MindRobot r, MindAction a)
        {
            string[] pool = Barks[(int)a];
            return pool == null ? default : Make(pool, Random.Range(0, pool.Length), r);
        }

        /// <summary>What a robot blurts out when it notices Alex.</summary>
        public static MindLine Spotted(MindRobot r)
        {
            int band = Band(r.Needs.trust);
            string[] pool = band == 0 ? SpottedWary : band == 1 ? SpottedOk : SpottedFriend;
            return Make(pool, Random.Range(0, pool.Length), r);
        }

        /// <summary>The first words after a flat battery.</summary>
        public static MindLine Rebooted(MindRobot r) => Make(Reboot, Random.Range(0, Reboot.Length), r);

        /// <summary>A line for something the robot just did (a journey, a job, the meeting, walking off in a huff).</summary>
        public static MindLine News(MindRobot r, MindNews what, int arg)
        {
            string[] pool;
            int other = 0;
            switch (what)
            {
                case MindNews.TripToFriend: pool = TripToFriend; other = arg; break;
                case MindNews.TripToPlace: pool = arg > 0 && arg < TripToPlace.Length ? TripToPlace[arg] : TripAnywhere; break;
                case MindNews.TripAnywhere: pool = TripAnywhere; break;
                case MindNews.TripEnd: pool = arg > 0 ? TripEndFriend : TripEnd; other = arg; break;
                case MindNews.JobStart: pool = JobStart; break;
                case MindNews.Delivery: pool = JobDelivery; break;
                case MindNews.JobEnd: pool = JobEnd; break;
                case MindNews.GatherSetOff: pool = GatherSetOff; break;
                case MindNews.GatherArrive: pool = GatherArrive; break;
                case MindNews.GatherLeave: pool = GatherLeave; break;
                case MindNews.AvoidRival: pool = AvoidRival; other = arg; break;
                default: return default;
            }
            return pool == null ? default : Make(pool, Random.Range(0, pool.Length), r, other);
        }

        /// <summary>
        /// The first line of a chat between two robots. <paramref name="topic"/> tells the reply what to answer:
        /// 1 = it was about Alex, 2 = gossip, 0 = anything else.
        /// </summary>
        public static MindLine ChatOpen(MindRobot speaker, MindRobot other, MindChat how, out int topic)
        {
            topic = 0;
            string[] pool;
            switch (how)
            {
                case MindChat.Friendly:
                    if (Random.value < 0.35f) { pool = SmallTalk(speaker, out topic); break; }   // friends gossip too
                    pool = FriendlyOpen;
                    break;
                case MindChat.BecameFriends: pool = NewFriendOpen; break;
                case MindChat.Bicker: pool = BickerOpen; break;
                case MindChat.FellOut: pool = FellOutOpen; break;
                case MindChat.Insult: pool = InsultOpen; break;
                case MindChat.MadeUp: pool = MadeUpOpen; break;
                default: pool = SmallTalk(speaker, out topic); break;
            }
            // gossip is about a third robot; everything else is said to the one it is talking to
            int about = topic == 2 ? OtherUnit(speaker, other ? other.Unit : 0) : other ? other.Unit : 0;
            return Make(pool, Random.Range(0, pool.Length), speaker, about);
        }

        static string[] SmallTalk(MindRobot speaker, out int topic)
        {
            // robots that have barely met Alex talk about other things
            bool aboutAlex = speaker.TalkCount > 0 || speaker.Needs.trust > 0.45f || speaker.Needs.trust < 0.25f;
            if (aboutAlex && Random.value < 0.4f) aboutAlex = false;
            if (aboutAlex) { topic = 1; return ChatAboutAlex[Band(speaker.Needs.trust)]; }
            if (Random.value < 0.6f) { topic = 2; return ChatGossip; }
            topic = 0;
            return ChatSmall;
        }

        /// <summary>The other robot's answer.</summary>
        public static MindLine ChatReply(MindRobot speaker, MindRobot opener, MindChat how, int topic)
        {
            string[] pool;
            if (topic == 1)
            {
                // about Alex: agrees if it feels about the same, argues if not
                float diff = speaker.Needs.trust - (opener ? opener.Needs.trust : speaker.Needs.trust);
                pool = diff > 0.25f ? ReplyNicer : diff < -0.25f ? ReplyMeaner : ReplyAgree;
            }
            else if (topic == 2) pool = ReplyGossip;
            else
            {
                switch (how)
                {
                    case MindChat.Friendly: pool = FriendlyReply; break;
                    case MindChat.BecameFriends: pool = NewFriendReply; break;
                    case MindChat.Bicker: pool = BickerReply; break;
                    case MindChat.FellOut: pool = FellOutReply; break;
                    case MindChat.Insult: pool = InsultReply; break;
                    case MindChat.MadeUp: pool = MadeUpReply; break;
                    default: pool = ReplySmall; break;
                }
            }
            return Make(pool, Random.Range(0, pool.Length), speaker, opener ? opener.Unit : 0);
        }

        /// <summary>A story for the whole campfire.</summary>
        public static MindLine Story(MindRobot teller, int turn) => Make(Stories, teller.Unit * 5 + turn, teller);

        /// <summary>What a listener says to a story.</summary>
        public static MindLine StoryReaction(MindRobot listener) => Make(StoryReactions, Random.Range(0, StoryReactions.Length), listener);

        // ================================================================== building the line
        static MindLine Make(string[] pool, int index, MindRobot r, int other = 0, int count = 0)
        {
            string t = pool[(index & int.MaxValue) % pool.Length];
            if (other <= 0 && t.IndexOf("{o}", System.StringComparison.Ordinal) >= 0) other = OtherUnit(r, 0);
            return new MindLine(t, other, count);
        }

        /// <summary>The number that goes into a blank of the sentence.</summary>
        public static int Value(char token, in MindLine line, MindRobot r)
        {
            MindNeeds n = r.Needs;
            switch (token)
            {
                case 'u': return r.Unit;
                case 'o': return line.Other > 0 ? line.Other : r.Unit % 40 + 1;
                case 't': return Mathf.RoundToInt(n.trust * 100f);
                case 'b': return Mathf.RoundToInt(n.battery * 100f);
                case 'r': return Mathf.RoundToInt(n.rust * 100f);
                case 'p': return line.Count;
                case 'd': return line.Count;
                default: return -1;
            }
        }

        /// <summary>True for a letter that stands for a number in a sentence pattern ("{u}").</summary>
        public static bool IsToken(string template, int i) =>
            template[i] == '{' && i + 2 < template.Length && template[i + 2] == '}' && "uotbrpd".IndexOf(template[i + 1]) >= 0;

        /// <summary>The sentence as text, with the numbers filled in (subtitles and the monitor).</summary>
        public static string Fill(in MindLine line, MindRobot r)
        {
            string template = line.Template;
            if (string.IsNullOrEmpty(template)) return "";
            if (template.IndexOf('{') < 0) return template;
            StringBuilder sb = s_sb;
            sb.Clear();
            for (int i = 0; i < template.Length; i++)
            {
                if (IsToken(template, i))
                {
                    sb.Append(Value(template[i + 1], line, r));
                    i += 2;
                    continue;
                }
                sb.Append(template[i]);
            }
            return sb.ToString();
        }

        /// <summary>The unit number of some other robot (for gossip), or a made-up one if this robot is alone.</summary>
        static int OtherUnit(MindRobot r, int notThisOne)
        {
            IReadOnlyList<MindRobot> all = MindDirector.Robots;
            if (all.Count > 2)
            {
                for (int k = 0; k < 6; k++)
                {
                    MindRobot o = all[Random.Range(0, all.Count)];
                    if (o && o != r && o.Unit != notThisOne) return o.Unit;
                }
            }
            return r.Unit % 40 + 1;
        }
    }
}
