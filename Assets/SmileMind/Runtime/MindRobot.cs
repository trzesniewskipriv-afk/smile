using System.Collections.Generic;
using SmileFarm;
using SmileSurvival;
using SmileWildlife;
using UnityEngine;
using BodyPose = SmileFarm.SFLostRobot.MindPose;

namespace SmileMind
{
    /// <summary>Things a robot does that are worth a spoken line (MindTalk listens).</summary>
    public enum MindNews
    {
        TripToFriend,   // arg = the friend's unit number
        TripToPlace,    // arg = (int)MindPlace
        TripAnywhere,
        TripEnd,
        JobStart,
        Delivery,
        JobEnd,
        GatherSetOff,
        GatherArrive,
        GatherLeave,
        AvoidRival      // arg = the rival's unit number
    }

    /// <summary>
    /// The mind of one lost robot (needs + utility AI). About twice a second the director calls <see cref="Think"/>:
    /// the robot looks around (sight cone, hearing, predators, fires, other robots), updates its six needs, scores
    /// every action and steers its <see cref="SFLostRobot"/> body towards the winner.
    /// On top of the daily needs it has a social life: friends it visits and rivals it avoids (<see cref="MindSocial"/>),
    /// journeys across the whole map (<see cref="MindAtlas"/>), the campfire meeting every few days
    /// (<see cref="MindGathering"/>) and, for the helpful ones, a job with a human (<see cref="MindHuman"/>).
    /// Sits next to SFLostRobot on the LostRobot_NN wrapper; added by Tools > Smile Mind > 1. Give minds to all robots.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(SFLostRobot))]
    public class MindRobot : MonoBehaviour
    {
        enum Trip { Moving, Arrived, Failed }

        [Tooltip("The robot's number: \"Unit 17\".")]
        [SerializeField] private int _unit;
        [SerializeField] private MindPersonality _personality = new MindPersonality { bravery = 0.5f, sociability = 0.5f, curiosity = 0.5f, loyalty = 0.5f };
        [Tooltip("Start values in Edit mode; live values in Play mode.")]
        [SerializeField] private MindNeeds _needs = new MindNeeds { battery = 0.8f, rust = 0.2f, curiosity = 0.5f, loneliness = 0.4f, trust = 0.35f };
        [Tooltip("This robot lives here and never goes on journeys (the two farm residents).")]
        [SerializeField] private bool _staysHome;
        [Tooltip("Follows Alex everywhere (set by SFToiletMechRescue once he's saved, until Adam is fixed).")]
        [SerializeField] private bool _companion;

        static readonly RaycastHit[] s_hits = new RaycastHit[8];

        SFLostRobot _body;
        string _displayName;
        readonly float[] _scores = new float[MindActions.Count];
        bool _hover, _helperType;

        // decision
        MindAction _action = MindAction.Wander;
        bool _actionDone, _newAction;
        float _actionStart, _lastThink;
        int _actionCount;
        string _thought = "";

        // perception
        bool _seesAlex, _hearsAlex, _threat, _nearWater, _panicNear;
        float _alexDist = float.PositiveInfinity, _lastAlexTime = -999f, _lastThreatTime = -999f, _threatLevel, _fireDist;
        Vector3 _threatPos;
        int _company, _friendsNear;
        HeatSource _fire;
        MindRobot _visitTarget, _rival;
        MindHuman _workHuman;

        // carrying out the action
        Vector3 _goal;
        float _dwellUntil, _actionEnd, _repathAt;
        bool _arrivedOnce, _charging, _powerSave, _sheltered, _skyChecked;
        float _chargeRate;
        int _rechargeMode;
        MindSpot _spot;
        HeatSource _seatOf;
        MindRobot _friend, _visitor;
        float _visitBoostUntil, _friendCooldownUntil, _greetCooldownUntil, _avoidCooldownUntil;
        Vector3 _progressGoal;
        float _progressTime, _progressLeft = float.PositiveInfinity, _goalArrive = 1.5f;

        // the way round a wall or a fence: a few corner points from MindDetour, walked before the real goal
        readonly Vector2[] _local = new Vector2[12];
        int _localCount, _localIndex, _localPlans;
        bool _localPending;
        Vector3 _localFor;
        float _nextLocalAt, _localWindowStart = -999f;
        CapsuleCollider _capsule;

        // journeys: a handful of route corners from the atlas, walked one after the other
        readonly Vector2[] _route = new Vector2[12];
        int _routeCount, _routeIndex, _routeFails;
        bool _routePartial;
        Vector3 _routeGoal;
        float _nextRouteAt;
        bool _hasTrip;
        Vector3 _tripGoal;
        MindRobot _tripFriend;
        float _wanderlust, _tripCooldownUntil, _tripDeadline;

        // the campfire meeting
        MindSpot _gatherSite;
        int _gatherDay = -1;
        bool _seated, _gatherGo;

        // helping a human
        MindHuman _boss;
        int _jobPhase;
        float _jobUntil, _jobCooldownUntil, _nextGiftHours;
        Vector3 _jobSpot;

        // the last chat with another robot (for "Unit 9 and I had a fight")
        MindChat _lastChat;
        int _lastChatUnit;
        float _lastChatTime = -999f;

        // talking (MindTalk / MindVoice)
        float _listenUntil, _lastTalkTime = -999f, _lastLineTime = -999f, _talkHeight = -1f, _speakUntil;
        MindMood _speakMood;
        bool _wasListening;
        int _pester, _talkCount;
        string _lastLine = "";

        /// <summary>A robot just started a new action (MindTalk may bark about it).</summary>
        public static event System.Action<MindRobot, MindAction> ActionStarted;
        /// <summary>A flat robot got enough sun and boots up again.</summary>
        public static event System.Action<MindRobot> Rebooted;
        /// <summary>The robot sees Alex after not having noticed him for a while.</summary>
        public static event System.Action<MindRobot> SpottedAlex;
        /// <summary>Something worth a comment happened: (robot, what, extra number).</summary>
        public static event System.Action<MindRobot, MindNews, int> News;

        internal static void ResetTalkEvents() { ActionStarted = null; Rebooted = null; SpottedAlex = null; News = null; }

        AudioSource _voice;

        /// <summary>The robot's own 3D voice speaker (made on first use, separate from the body's beeps).</summary>
        public AudioSource Voice
        {
            get
            {
                if (!_voice)
                {
                    // on a child called "... Voice": the options menu files it under the Voices volume slider by that name
                    var go = new GameObject("Mind Voice");
                    go.transform.SetParent(transform, false);
                    go.transform.localPosition = new Vector3(0f, Mathf.Min(TalkHeight * 0.8f, 2.5f), 0f);
                    _voice = go.AddComponent<AudioSource>();
                    _voice.playOnAwake = false;
                    _voice.spatialBlend = 1f;
                    _voice.rolloffMode = AudioRolloffMode.Logarithmic;
                    _voice.minDistance = 4f;
                    _voice.maxDistance = 45f;
                    _voice.dopplerLevel = 0f;
                    _voice.volume = MindDirector.Settings.VoiceVolume;
                }
                return _voice;
            }
        }

        public int Unit => _unit;
        public string DisplayName { get { if (_displayName == null) _displayName = "Unit " + _unit; return _displayName; } }
        public MindNeeds Needs => _needs;
        public MindPersonality Personality => _personality;
        public MindAction Action => _action;
        /// <summary>One funny line about what the robot is doing.</summary>
        public string Thought => _thought;
        /// <summary>Last utility score of each action (index = (int)MindAction).</summary>
        public IReadOnlyList<float> Scores => _scores;
        public float ActionAge => Time.time - _actionStart;
        public bool SeesAlex => _seesAlex;
        public bool HearsAlex => _hearsAlex;
        public float AlexDistance => _alexDist;
        public bool HasThreat => _threat;
        public bool Charging => _charging;
        /// <summary>Sunbathing right now (charging from the sun, not a charger or fire): the back panel opens to the sun.</summary>
        public bool SunCharging => _charging && _action == MindAction.Recharge && _rechargeMode == 0;
        public Vector3 Goal => _goal;
        public SFLostRobot Body => _body;
        /// <summary>How many times Alex has talked to this robot.</summary>
        public int TalkCount => _talkCount;
        /// <summary>The last thing it said out loud.</summary>
        public string LastLine => _lastLine;
        /// <summary>When it last spoke (Time.time); stays "now" for as long as it is still speaking.</summary>
        public float LastLineTime => Mathf.Max(_lastLineTime, Mathf.Min(Time.time, _speakUntil));
        /// <summary>Its voice is playing right now.</summary>
        public bool Speaking => Time.time < _speakUntil;
        /// <summary>When the line it is saying ends (Time.time).</summary>
        public float SpeakingUntil => _speakUntil;
        /// <summary>The mood of what it is saying (None when silent).</summary>
        public MindMood SpeakMood => Time.time < _speakUntil ? _speakMood : MindMood.None;
        /// <summary>Barks and chats wait until this time (direct talk ignores it).</summary>
        public float NextLineAt { get; private set; }
        public bool Listening => Time.time < _listenUntil;

        // social life, read by the voice and the monitor
        /// <summary>Lives at the farm and never travels.</summary>
        public bool StaysHome => _staysHome;
        /// <summary>When true the robot always picks Follow Alex (see <see cref="_companion"/>).</summary>
        public bool Companion { get => _companion; set => _companion = value; }
        /// <summary>The kind of robot that will work for humans once it has settled in.</summary>
        public bool HelperType => _helperType;
        /// <summary>On a journey right now (even while it stops to recharge on the way).</summary>
        public bool HasTrip => _hasTrip;
        public Vector3 TripGoal => _tripGoal;
        public MindRobot TripFriend => _tripFriend;
        /// <summary>0..1: the itch to move on to somewhere new.</summary>
        public float Wanderlust => _wanderlust;
        /// <summary>The meeting fire this robot goes to on meeting day (null = none in reach).</summary>
        public MindSpot GatherSite => _gatherSite;
        /// <summary>Sitting at its meeting fire right now.</summary>
        public bool Seated => _seated && _action == MindAction.Gather;
        /// <summary>True while the robot walks a worked-out way round an obstacle (out of the hangar door, round a fence).</summary>
        public bool Detouring => _localCount > 0;
        /// <summary>True while it waits for that way round to be worked out.</summary>
        public bool PlanningDetour => _localPending;
        /// <summary>The human this robot works for (null = unemployed).</summary>
        public MindHuman Boss => _boss;
        /// <summary>The nearest rival within shouting distance (null = none).</summary>
        public MindRobot Rival => _rival;
        public MindChat LastChat => _lastChat;
        /// <summary>Unit number of the robot it last chatted with (0 = nobody yet).</summary>
        public int LastChatUnit => _lastChatUnit;
        public float LastChatAge => Time.time - _lastChatTime;

        /// <summary>Height of the "[Q] Talk" prompt above the robot's pivot (its model's top, measured once).</summary>
        public float TalkHeight
        {
            get
            {
                if (_talkHeight < 0f)
                {
                    Renderer[] rs = GetComponentsInChildren<Renderer>();
                    float top = transform.position.y + 1.6f;
                    bool any = false;
                    for (int i = 0; i < rs.Length; i++)
                    {
                        if (rs[i] is ParticleSystemRenderer || rs[i] is TrailRenderer || rs[i] is LineRenderer) continue;
                        float y = rs[i].bounds.max.y;
                        top = any ? Mathf.Max(top, y) : y;
                        any = true;
                    }
                    _talkHeight = Mathf.Clamp(top - transform.position.y + 0.35f, 1f, 7f);
                }
                return _talkHeight;
            }
        }

        /// <summary>
        /// Alex talked to this robot: it stops to listen and its needs react (less lonely, a bit more trust).
        /// Talking again and again within <see cref="MindSettings.PesterWindow"/> counts as pestering, and from the
        /// 4th time in a row it costs trust instead. Returns how many times in a row it has been pestered (0 = fresh).
        /// </summary>
        internal int TalkedTo(float now, MindSettings s)
        {
            _pester = now - _lastTalkTime < s.PesterWindow ? _pester + 1 : 0;
            _lastTalkTime = now;
            _talkCount++;
            if (_action == MindAction.PowerDown || _action == MindAction.Flee) return _pester;
            _listenUntil = now + s.ListenTime;
            if (_pester < 3)
            {
                _needs.trust += s.TalkTrust * (0.5f + _personality.loyalty);
                _needs.loneliness -= 0.12f * (0.5f + _personality.sociability);
                _needs.curiosity -= 0.05f;
            }
            else _needs.trust -= s.TalkTrust * 0.5f;   // nobody likes being poked
            _needs.Clamp();
            return _pester;
        }

        /// <summary>
        /// A helper that trusts Alex has a small present for him now and then. True = hand one over now
        /// (the caller puts it in his pockets); the next one is due after <see cref="MindSettings.GiftEveryHours"/>.
        /// </summary>
        internal bool TakeGift(MindWorld w, MindSettings s)
        {
            if (!_helperType || w == null || _needs.trust < 0.65f || _pester > 0) return false;
            if (_action == MindAction.PowerDown || _action == MindAction.Flee) return false;
            if (w.TotalHours < _nextGiftHours) return false;
            _nextGiftHours = w.TotalHours + s.GiftEveryHours;
            return true;
        }

        /// <summary>
        /// MindTalk: this robot starts saying <paramref name="line"/> (it takes <paramref name="seconds"/> to say);
        /// afterwards it stays quiet until <paramref name="quietUntil"/>.
        /// </summary>
        internal void Said(string line, float now, float seconds, float quietUntil, MindMood mood)
        {
            _lastLine = line ?? "";
            _lastLineTime = now;
            _speakUntil = now + seconds;
            _speakMood = mood;
            NextLineAt = quietUntil;
        }

        /// <summary>MindTalk: the robot was cut off mid-sentence.</summary>
        internal void StoppedSpeaking() => _speakUntil = 0f;

        /// <summary>MindSocial: this robot just chatted with unit <paramref name="other"/>.</summary>
        internal void RememberChat(int other, MindChat how)
        {
            _lastChat = how;
            _lastChatUnit = other;
            _lastChatTime = Time.time;
            float lonely = how == MindChat.Insult || how == MindChat.FellOut ? 0.05f
                : how == MindChat.Bicker ? -0.1f : how == MindChat.Small ? -0.2f : -0.4f;   // a fight leaves you lonelier
            _needs.loneliness = Mathf.Clamp01(_needs.loneliness + lonely);
            if (how == MindChat.FellOut) _avoidCooldownUntil = 0f;
        }

        /// <summary>MindSocial: gossip moved this robot's opinion of Alex a little.</summary>
        internal void Gossiped(float trustDelta) => _needs.trust = Mathf.Clamp01(_needs.trust + trustDelta);

        void Awake()
        {
            _body = GetComponent<SFLostRobot>();
            _goal = transform.position;
            _hover = _body.mode == SFLostRobot.Mode.Hover;
            // the helpful kind: loyal and sociable (and not a grump). About a third of the robots.
            _helperType = _personality.archetype != MindArchetype.Grumpy
                          && _personality.loyalty * 0.6f + _personality.sociability * 0.4f > 0.6f;
            if (Application.isPlaying && !GetComponent<MindEyes>()) gameObject.AddComponent<MindEyes>();     // animated eye screen
            if (Application.isPlaying && !GetComponent<MindGrounding>()) gameObject.AddComponent<MindGrounding>();   // feet on the ground
        }

        void OnEnable()
        {
            _lastThink = _actionStart = Time.time;
            _newAction = true;
            _localCount = 0;
            _localPending = false;
            _progressLeft = float.PositiveInfinity;
            _thought = MindActions.Thought(_action, _unit);
            _wanderlust = ((_unit * 37) % 10) * 0.07f;   // not everybody gets itchy feet in the same minute
            MindDirector.Register(this);
        }

        void OnDisable()
        {
            MindDirector.Unregister(this);
            if (_boss) { _boss.Release(this); _boss = null; }
            if (_body) _body.ClearMindGoal();
        }

#if UNITY_EDITOR
        /// <summary>Editor setup (Tools > Smile Mind). Record Undo before calling.</summary>
        public void EditorSetup(int unit, MindPersonality personality, MindNeeds needs)
        {
            _unit = unit;
            _personality = personality;
            _needs = needs;
            _displayName = null;
        }

        /// <summary>Editor setup: a robot that never leaves its home area.</summary>
        public void EditorSetStaysHome(bool stays) => _staysHome = stays;
#endif

        /// <summary>Another robot came over to chat: be nice and turn towards it for a while.</summary>
        public void ReceiveVisit(MindRobot visitor, float now)
        {
            if (!visitor || visitor == this || now < _friendCooldownUntil) return;
            if (_action == MindAction.Flee || _action == MindAction.PowerDown) return;
            if (_action == MindAction.VisitFriend && _friend == visitor) return;   // already on our way: no ping-pong
            _visitor = visitor;
            _visitBoostUntil = now + 10f;
        }

        /// <summary>A friend standing next to this robot sets off on a journey: come along.</summary>
        void JoinTrip(Vector3 goal, MindRobot friend, float now)
        {
            _hasTrip = true;
            _tripGoal = goal + new Vector3(((_unit * 7) % 5) - 2f, 0f, ((_unit * 3) % 5) - 2f);
            _tripFriend = friend == this ? null : friend;
            _tripDeadline = now + 1200f;
            _wanderlust = 1f;
            _routeCount = 0;
        }

        /// <summary>One thought: perceive, update needs, decide, act. Called by the <see cref="MindDirector"/>.</summary>
        public void Think(MindWorld w, MindSettings s)
        {
            float now = w.Now;
            float dt = Mathf.Clamp(now - _lastThink, 0f, 2f);
            _lastThink = now;
            Perceive(w, s);
            UpdateNeeds(w, s, dt);
            Decide(w, s, now);
            Act(w, s, now);
        }

        // ================================================================ perceive
        void Perceive(MindWorld w, MindSettings s)
        {
            Vector3 pos = transform.position;
            Vector3 fwd = transform.forward;

            // Alex: seen (cone + line of sight), or heard (his noise radius; sneaking is nearly silent)
            _seesAlex = _hearsAlex = false;
            _alexDist = float.PositiveInfinity;
            if (w.HasPlayer)
            {
                Vector3 to = w.PlayerPos - pos;
                float d = to.magnitude;
                _alexDist = d;
                if (d < 3f) _seesAlex = true;   // right in front of the sensors, can't miss him
                else if (d < s.SightRange && Vector3.Dot(fwd, to / d) > w.CosHalfSight)
                    _seesAlex = ClearLine(pos + Vector3.up, w.PlayerPos + Vector3.up * 1.2f, w.Player);
                _hearsAlex = d < w.PlayerNoise;
                bool forgotHim = w.Now - _lastAlexTime > 25f;
                if (_seesAlex || _hearsAlex) _lastAlexTime = w.Now;
                if (_seesAlex && forgotHim) SpottedAlex?.Invoke(this);
            }

            // the nearest predator (or boar) it notices: seen in the cone, or close enough to hear
            _threat = false;
            _threatLevel = 0f;
            float best = s.ThreatRange * s.ThreatRange;
            List<WildAnimal> animals = WildAnimal.All;
            for (int i = 0; i < animals.Count; i++)
            {
                WildAnimal a = animals[i];
                if (!a || a.IsDead || a.temperament == Temperament.Timid) continue;
                Vector3 to = a.transform.position - pos; to.y = 0f;
                float d2 = to.sqrMagnitude;
                if (d2 >= best) continue;
                float d = Mathf.Sqrt(d2);
                bool noticed = d < s.ThreatRange / 3f || (d > 0.01f && Vector3.Dot(fwd, to / d) > w.CosHalfSight);
                if (!noticed) continue;
                best = d2;
                _threat = true;
                _threatPos = a.transform.position;
                _threatLevel = a.temperament == Temperament.Predator ? 1f : 0.5f;
            }
            if (_threat) _lastThreatTime = w.Now;

            // the other robots: company close by, friends among them, a rival to avoid, and somebody worth a visit
            _company = _friendsNear = 0;
            _visitTarget = _rival = null;
            _panicNear = false;
            float c2 = s.CompanyRadius * s.CompanyRadius, f2 = s.FriendSearchRange * s.FriendSearchRange;
            float rival2 = s.RivalRadius * s.RivalRadius, bestVisit = float.PositiveInfinity;
            IReadOnlyList<MindRobot> robots = MindDirector.Robots;
            for (int i = 0; i < robots.Count; i++)
            {
                MindRobot r = robots[i];
                if (r == this || !r) continue;
                Vector3 to = r.transform.position - pos; to.y = 0f;
                float d2 = to.sqrMagnitude;
                if (d2 > f2) continue;
                int bond = MindSocial.Bond(_unit, r._unit);
                if (bond <= MindSocial.RivalAt)
                {
                    if (d2 < rival2) { rival2 = d2; _rival = r; }   // not company, and certainly not worth a visit
                    continue;
                }
                if (d2 < c2)
                {
                    _company++;                                      // already with them: no need to visit
                    if (bond >= MindSocial.FriendAt) _friendsNear++;
                    if (r._action == MindAction.Flee) _panicNear = true;
                    continue;
                }
                if (r._action == MindAction.PowerDown || r._action == MindAction.Flee) continue;
                float appeal = bond >= MindSocial.FriendAt ? d2 * 0.25f : d2;   // a friend is worth twice the walk
                if (appeal < bestVisit) { bestVisit = appeal; _visitTarget = r; }
            }

            _fire = NearestFire(pos, s.FireSearchRange, out _fireDist);
            _nearWater = SFTerrain.Sample(pos.x, pos.z, out float ground) && ground < w.WaterLevel + 1.5f;

            // a human who could use a hand (helpers only; the farm residents only help next door)
            _workHuman = null;
            if (_helperType && !_boss)
            {
                MindHuman h = MindHuman.NearestWithWork(pos, _staysHome ? 60f : s.JobSearchRange, this);
                if (h && (Near(pos, h.transform.position, 40f) || MindAtlas.Reachable(pos, h.transform.position, _hover))) _workHuman = h;
            }
        }

        bool ClearLine(Vector3 from, Vector3 to, Transform target)
        {
            Vector3 dir = to - from;
            float len = dir.magnitude;
            if (len < 0.01f) return true;
            int n = Physics.RaycastNonAlloc(from, dir / len, s_hits, len, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Transform t = s_hits[i].collider.transform;
                if (t.IsChildOf(transform) || (target && t.IsChildOf(target))) continue;
                return false;   // a tree, a rock, a hill or another robot is in the way
            }
            return true;
        }

        bool OpenSky(Vector3 pos)
        {
            int n = Physics.RaycastNonAlloc(pos + Vector3.up * 2.5f, Vector3.up, s_hits, 40f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (!s_hits[i].collider.transform.IsChildOf(transform)) return false;
            return true;
        }

        static HeatSource NearestFire(Vector3 pos, float range, out float dist)
        {
            HeatSource best = null;
            float bestD2 = range * range;
            List<HeatSource> all = HeatSource.All;
            for (int i = 0; i < all.Count; i++)
            {
                HeatSource h = all[i];
                if (!h || !h.isActiveAndEnabled || !h.isFire || h.heat <= 0f) continue;
                Vector3 d = h.transform.position - pos; d.y = 0f;
                float d2 = d.sqrMagnitude;
                if (d2 < bestD2) { bestD2 = d2; best = h; }
            }
            dist = best ? Mathf.Sqrt(bestD2) : float.PositiveInfinity;
            return best;
        }

        static bool Near(Vector3 a, Vector3 b, float radius)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return dx * dx + dz * dz <= radius * radius;
        }

        static Vector3 Flat(Vector3 p) => new Vector3(p.x, 0f, p.z);

        // ================================================================ needs
        void UpdateNeeds(MindWorld w, MindSettings s, float dt)
        {
            if (dt <= 0f) return;
            ref MindNeeds n = ref _needs;
            MindPersonality p = _personality;
            float v = _body.CurrentSpeed;
            bool moving = v > 0.1f;
            bool nearFire = _fire && _fireDist < 5f;

            // battery: walking drains it, sunshine (and sitting at a charger or fire) fills it
            float drain = _action == MindAction.PowerDown ? 0f
                : moving ? s.DrainMoving * (0.5f + 0.5f * v / Mathf.Max(0.1f, _body.speed))
                : s.DrainIdle;
            if (_powerSave) drain *= 0.3f;
            float charge = s.PassiveSolar * w.Sun + (_charging ? _chargeRate : 0f);
            if (_action == MindAction.PowerDown) charge += s.SolarCharge * 0.25f * w.Sun;   // flat, but the panels still work
            n.battery += (charge - drain) * dt;

            // rust: dew at night and damp by the lake; fires and roofs dry it out
            float rust = s.RustRate * (w.IsNight ? s.RustNightMul : 1f) * (_nearWater ? s.RustWaterMul : 1f);
            if (nearFire) rust -= s.FireDry;
            if (_sheltered) rust -= s.ShelterDry * (_spot ? 1f : 0.5f);    // a real roof dries better than "home"
            if (_charging && _rechargeMode == 0) rust -= 0.0006f * w.Sun;   // sunbathing dries a little too
            n.rust += rust * dt;

            // fear: jumps when a predator is noticed, fades after (faster with friends or a fire). Alone in the dark,
            // timid robots slowly get the creeps. Panic is catching: a robot running past is worrying.
            if (_threat) n.fear = Mathf.Max(n.fear, _threatLevel * (1.15f - 0.6f * p.bravery));
            else
            {
                float calm = s.FearDecay * (0.5f + p.bravery) * (nearFire ? 2f : 1f) * (_company > 0 ? 1.5f : 1f);
                float creeps = w.IsNight && _company == 0 && !nearFire ? s.NightFear * (1f - p.bravery) : 0f;
                if (_panicNear) creeps = Mathf.Max(creeps, 0.35f * (1f - p.bravery));
                n.fear = n.fear > creeps ? Mathf.Max(creeps, n.fear - calm * dt) : Mathf.MoveTowards(n.fear, creeps, (_panicNear ? 0.2f : 0.01f) * dt);
            }

            // curiosity grows by itself; exploring and watching the human scratch the itch
            float itch = s.CuriosityRate * (0.4f + p.curiosity);
            if ((_action == MindAction.Wander || _action == MindAction.Travel) && moving) itch -= 0.006f;
            if ((_action == MindAction.WatchAlex || _action == MindAction.Greet) && _seesAlex) itch -= 0.02f;
            n.curiosity += itch * dt;

            // wanderlust: the longer it has been in one place, the more it wants to see another
            if (!_staysHome && !_hasTrip && _action != MindAction.PowerDown)
                _wanderlust = Mathf.Min(1f, _wanderlust + s.WanderlustRate * (0.4f + p.curiosity) * dt);

            // loneliness: grows when alone, shrinks with company (friends count double, a trusted Alex counts too)
            bool alexCompany = _alexDist < 6f && n.trust > 0.5f;
            int friends = Mathf.Min(_company + _friendsNear + (alexCompany ? 1 : 0) + (_boss && _jobPhase > 0 ? 1 : 0), 4);
            if (friends > 0) n.loneliness -= s.CompanyRelief * friends * dt;
            else n.loneliness += s.LonelinessRate * (0.4f + p.sociability) * dt;

            // trust: spending peaceful time near Alex
            if (_alexDist < 6f && (_action == MindAction.Greet || _action == MindAction.FollowAlex || _action == MindAction.WatchAlex))
                n.trust += s.TrustNearAlex * (0.5f + p.loyalty) * dt;

            n.Clamp();
        }

        /// <summary>Ready to work for humans: the helpful kind, and either settled in (a few days) or already friends with Alex.</summary>
        public bool IsHelper(MindWorld w, MindSettings s) => _helperType && (w.Day >= s.HelpersFromDay || _needs.trust >= s.HelperTrust);

        /// <summary>
        /// Meeting day: picks this robot's fire (the nearest it can walk to) and tells whether it is time to set off.
        /// The ones who live far away leave first, so that everybody arrives around the time the fires are lit.
        /// </summary>
        bool WantsGather(MindWorld w, MindSettings s, Vector3 pos)
        {
            if (!MindGathering.Called) return false;
            if (_gatherDay != MindGathering.EventDay)
            {
                _gatherDay = MindGathering.EventDay;
                _seated = false;
                _gatherGo = false;
                _gatherSite = null;
                float bestD2 = _staysHome ? 80f * 80f : s.GatherMaxDistance * s.GatherMaxDistance;
                IReadOnlyList<MindSpot> spots = MindSpot.All;
                for (int i = 0; i < spots.Count; i++)
                {
                    MindSpot sp = spots[i];
                    if (!sp || sp.Kind != MindSpotKind.Gathering) continue;
                    Vector3 d = sp.transform.position - pos; d.y = 0f;
                    float d2 = d.sqrMagnitude;
                    if (d2 >= bestD2) continue;
                    if (d2 > 40f * 40f && MindAtlas.Ready && !MindAtlas.Reachable(pos, sp.transform.position, _hover)) continue;
                    bestD2 = d2;
                    _gatherSite = sp;
                }
            }
            if (!_gatherSite) return false;
            if (_gatherGo || MindGathering.Burning) return true;
            Vector3 to = _gatherSite.transform.position - pos; to.y = 0f;
            float seconds = to.magnitude / Mathf.Max(0.3f, _body.speed * 0.6f);   // walking pace, with stops to recharge
            float hours = seconds * w.HoursPerSecond * 1.2f + 0.3f;
            if (w.Hour >= s.GatherStartHour - hours) _gatherGo = true;           // once on its way it stays on its way
            return _gatherGo;
        }

        // ================================================================ decide (utility AI)
        void Decide(MindWorld w, MindSettings s, float now)
        {
            if (_action == MindAction.PowerDown)
            {
                if (_needs.battery < s.WakeUpLevel) return;   // still flat: wait for the sun
                _actionDone = true;                            // rebooted: pick something to do
                Rebooted?.Invoke(this);
            }
            else if (_needs.battery <= 0.001f) { Begin(MindAction.PowerDown, now); return; }

            Score(w, s, now);
            int current = (int)_action, best = 0;
            float bestScore = float.NegativeInfinity;
            for (int i = 0; i < MindActions.ScoredCount; i++)
            {
                float sc = _scores[i];
                if (i == current) sc += _actionDone ? -10f : s.Inertia;
                if (sc > bestScore) { bestScore = sc; best = i; }
            }
            if (best == current && !_actionDone) return;
            bool canSwitch = _actionDone || now - _actionStart >= s.CommitTime
                             || (best == (int)MindAction.Flee && _scores[best] > 0.5f);   // a wolf beats any plan
            if (canSwitch) Begin((MindAction)best, now);
        }

        void Score(MindWorld w, MindSettings s, float now)
        {
            MindNeeds n = _needs;
            MindPersonality p = _personality;
            float night = w.IsNight ? 1f : 0f;
            bool knowsAlex = w.HasPlayer && now - _lastAlexTime < 8f;
            bool fire = _fire;
            float energy = 0.4f + 0.6f * Mathf.Clamp01(n.battery / 0.3f);   // low battery: long walks lose their charm
            float low = 1f - n.battery;

            _scores[(int)MindAction.Wander] = (0.2f + 0.35f * n.curiosity * (0.5f + p.curiosity)) * energy * (1f - 0.5f * n.rust)
                                             + (Mathf.PerlinNoise(_unit * 7.31f, now * 0.05f) - 0.5f) * 0.12f;
            // once it has plugged in (or lain down in the sun) it stays until it is properly charged
            _scores[(int)MindAction.Recharge] = low * low * 1.3f + (n.battery < 0.2f ? 0.3f : 0f)
                                               + (_action == MindAction.Recharge && n.battery < 0.75f ? 0.35f : 0f);
            _scores[(int)MindAction.Shelter] = night * (0.25f + 0.35f * (1f - p.bravery)) * (fire ? 0.5f : 1f)
                                              + n.rust * n.rust * 0.6f + (_threat ? 0f : n.fear * 0.3f * night);
            _scores[(int)MindAction.Campfire] = fire && (w.IsNight || n.rust > 0.5f)
                ? 0.35f + 0.3f * n.loneliness + 0.3f * n.fear + 0.3f * n.rust + 0.15f * p.sociability : 0f;
            _scores[(int)MindAction.FollowAlex] = knowsAlex && n.trust > 0.55f
                ? ((n.trust - 0.55f) * 2.2f * (0.5f + p.loyalty) + 0.2f * n.loneliness) * energy : 0f;
            bool canGreet = (_seesAlex || _hearsAlex) && _alexDist < s.GreetRadius && now >= _greetCooldownUntil && n.trust > 0.2f;
            _scores[(int)MindAction.Greet] = canGreet ? 0.35f + 0.35f * n.curiosity + 0.25f * p.sociability + 0.2f * (n.trust - 0.3f) : 0f;
            _scores[(int)MindAction.Flee] = _threat || now - _lastThreatTime < 4f ? n.fear * 1.6f : 0f;
            bool boosted = now < _visitBoostUntil && _visitor;
            bool friendOk = now >= _friendCooldownUntil && (boosted || _visitTarget);
            bool toFriend = _visitTarget && MindSocial.Bond(_unit, _visitTarget._unit) >= MindSocial.FriendAt;
            _scores[(int)MindAction.VisitFriend] = friendOk
                ? n.loneliness * 0.8f * (0.4f + p.sociability) * energy + (boosted ? 0.6f : 0f) + (toFriend ? 0.1f : 0f) : 0f;
            _scores[(int)MindAction.WatchAlex] = knowsAlex && _alexDist < 35f
                ? (0.1f + 0.55f * n.curiosity * (0.5f + p.curiosity) + 0.12f * (1f - n.trust)) * energy : 0f;   // stares until the curiosity is used up

            // a job with a human: helpers only, and only once they have settled in
            float job = 0f;
            if (_helperType && now >= _jobCooldownUntil && IsHelper(w, s))
            {
                if (_boss) job = 0.6f * energy;                                                   // on shift
                else if (_workHuman) job = (0.2f + 0.35f * p.loyalty + 0.15f * n.trust) * energy;
            }
            _scores[(int)MindAction.Job] = job;

            // a journey: starts when the itch is big enough, and is seen through once begun
            bool roams = !_staysHome && MindAtlas.Ready;
            _scores[(int)MindAction.Travel] = !roams ? 0f
                : _hasTrip ? 0.62f * energy
                : now >= _tripCooldownUntil ? (0.1f + 0.75f * _wanderlust) * energy * (1f - 0.4f * n.rust) * (w.IsNight ? 0.5f + 0.5f * p.bravery : 1f)
                : 0f;

            _scores[(int)MindAction.Gather] = WantsGather(w, s, transform.position) ? 0.95f : 0f;

            bool atFire = _action == MindAction.Gather && _seated;
            _scores[(int)MindAction.Avoid] = _rival && !atFire && now >= _avoidCooldownUntil ? 0.5f + 0.25f * (1f - p.bravery) : 0f;

            _scores[(int)MindAction.PowerDown] = 0f;  // forced, never chosen

            // a companion (the rescued toilet mech) sticks to Alex whatever else it fancies; only a wolf still scares it
            if (_companion)
            {
                _needs.battery = Mathf.Max(_needs.battery, 0.6f);
                for (int i = 0; i < _scores.Length; i++) _scores[i] = Mathf.Min(_scores[i], 0.3f);
                _scores[(int)MindAction.FollowAlex] = w.HasPlayer ? 2f : 0f;
            }
        }

        void Begin(MindAction a, float now)
        {
            if (_action == MindAction.Gather && a != MindAction.Gather && _seated && !MindGathering.Called) News?.Invoke(this, MindNews.GatherLeave, 0);
            _action = a;
            _actionStart = now;
            _actionDone = false;
            _newAction = true;
            _arrivedOnce = false;
            _skyChecked = false;
            _seated = false;
            _actionCount++;
            _thought = MindActions.Thought(a, _unit + _actionCount);
            _progressLeft = float.PositiveInfinity;
            _progressTime = now;
            _localCount = 0;
            ActionStarted?.Invoke(this, a);
        }

        // ================================================================ act
        void Act(MindWorld w, MindSettings s, float now)
        {
            if (now < _listenUntil && w.HasPlayer && _action != MindAction.Flee && _action != MindAction.PowerDown)
            {
                // Alex is talking to us: stand still and look at him. The plan (and its "fresh" flag) waits until he's done.
                _charging = _powerSave = _sheltered = false;
                _wasListening = true;
                Vector3 here = transform.position;
                _body.MindLed = false;
                _body.SetMindGoal(here, 0f, BodyPose.Face, 2f, w.PlayerPos);   // _goal is kept for later
                _progressLeft = float.PositiveInfinity;
                _progressTime = now;
                return;
            }
            bool resumed = _wasListening;   // the body still thinks it "arrived" at the listening spot: ignore that once
            _wasListening = false;

            bool fresh = _newAction;
            _newAction = false;
            Vector3 pos = transform.position;
            MindNeeds n = _needs;
            MindPersonality p = _personality;
            bool arrived = !fresh && !resumed && _localCount == 0 && _body.MindArrived;   // a corner on the way round is not the goal
            float speedMul = (1f - s.RustSlowdown * n.rust) * (n.battery < 0.15f ? 0.6f : 1f);   // rusty and tired = slow
            _charging = _powerSave = _sheltered = false;

            switch (_action)
            {
                case MindAction.Wander:
                    if (fresh || (arrived && _arrivedOnce && now >= _dwellUntil))
                    {
                        _goal = _body.RandomPointNear(_body.home, _body.roamRadius * (0.8f + 0.6f * p.curiosity));
                        _arrivedOnce = false;
                    }
                    else if (arrived && !_arrivedOnce) { _arrivedOnce = true; _dwellUntil = now + Random.Range(2f, 6f); }
                    Go(_goal, speedMul, BodyPose.Look, 1.5f, _goal);
                    break;

                case MindAction.Recharge:
                {
                    // where the power comes from: 0 sun, 1 the scientist's charger, 2 a fire, 3 nothing (power save)
                    MindSpot charger = w.Sun > 0.15f ? null : MindSpot.Nearest(MindSpotKind.Charger, pos, s.SpotSearchRange);
                    int mode = w.Sun > 0.15f ? 0 : charger ? 1 : _fire && _fireDist < 60f ? 2 : 3;
                    bool replan = fresh || mode != _rechargeMode;
                    if (replan && (mode != 0 || !fresh)) _thought = RechargeThought(mode);
                    _rechargeMode = mode;
                    switch (mode)
                    {
                        case 0:
                            // sunbathe on a spot with open sky, all facing the sun like a field of metal sunflowers
                            if (replan || (arrived && !_skyChecked))
                            {
                                Vector3 here = replan ? pos : _goal;
                                _skyChecked = OpenSky(here);
                                _goal = _skyChecked ? here : _body.RandomPointNear(pos, 12f);
                            }
                            Go(_goal, speedMul, BodyPose.Face, 1.2f, _goal + w.SunDir * 10f);
                            _charging = _skyChecked && arrived;
                            _chargeRate = s.SolarCharge * w.Sun;
                            break;
                        case 1:
                        {
                            Vector3 c = charger.transform.position;
                            if (replan || _spot != charger) { _spot = charger; _goal = Seat(c, charger.Radius); }
                            Go(_goal, speedMul, BodyPose.Face, 1.2f, c);
                            _charging = arrived;
                            _chargeRate = s.ChargerCharge;
                            break;
                        }
                        case 2:
                        {
                            Vector3 c = _fire.transform.position;
                            if (replan || _seatOf != _fire) { _seatOf = _fire; _goal = FireSeat(c); }
                            Go(_goal, speedMul, BodyPose.Face, 1f, c);
                            _charging = arrived;
                            _chargeRate = s.FireCharge;
                            break;
                        }
                        default:
                            // nothing to plug into: sit tight and sip power until sunrise
                            _goal = pos;
                            Go(pos, 0f, BodyPose.Idle, 2f, pos + transform.forward);
                            _powerSave = true;
                            break;
                    }
                    if (n.battery >= 0.95f) _actionDone = true;
                    break;
                }

                case MindAction.Shelter:
                    if (fresh)
                    {
                        _spot = MindSpot.Nearest(MindSpotKind.Shelter, pos, s.SpotSearchRange);
                        _goal = _spot ? Seat(_spot.transform.position, _spot.Radius) : _body.home;
                    }
                    Go(_goal, speedMul, n.fear > 0.5f ? BodyPose.Cower : BodyPose.Idle, 1.5f, _spot ? _spot.transform.position : _goal + transform.forward);
                    _sheltered = arrived;
                    break;

                case MindAction.Campfire:
                    if (!_fire) { _actionDone = true; break; }
                    {
                        Vector3 c = _fire.transform.position;
                        if (fresh || _seatOf != _fire) { _seatOf = _fire; _goal = FireSeat(c); }
                        Go(_goal, speedMul, BodyPose.Face, 1f, c);
                        _charging = arrived;   // a fire charges a little too
                        _chargeRate = s.FireCharge;
                    }
                    break;

                case MindAction.FollowAlex:
                    if (!w.HasPlayer) { _actionDone = true; break; }
                    {
                        // each follower keeps its own place in the queue behind Alex
                        float side = (_unit % 2 == 0 ? 1f : -1f) * (1.2f + (_unit % 3) * 0.8f);
                        Vector3 spot = w.PlayerPos - w.PlayerForward * (2.5f + (_unit % 4) * 0.8f) + w.PlayerRight * side;
                        Go(spot, speedMul * (_alexDist > 8f ? 1.5f : 1f), BodyPose.Face, 2.2f, w.PlayerPos);
                    }
                    break;

                case MindAction.Greet:
                    if (fresh) _actionEnd = now + Random.Range(6f, 10f);
                    if (!w.HasPlayer) { _actionDone = true; break; }
                    if (arrived && !_arrivedOnce) { _arrivedOnce = true; _body.Beep(); }
                    Go(w.PlayerPos, speedMul * 1.4f, BodyPose.Wiggle, 2.8f, w.PlayerPos);
                    if (now >= _actionEnd || _alexDist > s.GreetRadius * 2f)
                    {
                        _actionDone = true;
                        _greetCooldownUntil = now + s.GreetCooldown * Random.Range(0.7f, 1.3f);
                        if (_arrivedOnce)
                        {
                            _needs.trust += s.GreetTrust * (0.5f + p.loyalty);
                            _needs.curiosity -= 0.3f;
                            _needs.loneliness -= 0.3f;
                            _needs.Clamp();
                        }
                    }
                    break;

                case MindAction.Flee:
                    if (fresh || arrived || now >= _repathAt)
                    {
                        _repathAt = now + 3f;
                        Vector3 away = pos - _threatPos; away.y = 0f;
                        if (away.sqrMagnitude < 0.01f) away = -transform.forward;
                        away.Normalize();
                        _goal = pos + away * 14f;
                        for (int k = 1; k < 5 && !_body.IsWalkable(_goal); k++)   // lake or cliff behind: veer left/right
                            _goal = pos + Quaternion.Euler(0f, (k % 2 == 0 ? 1f : -1f) * 40f * ((k + 1) / 2), 0f) * away * 14f;
                    }
                    Go(_goal, speedMul * 1.8f, BodyPose.Look, 2f, _goal);
                    break;

                case MindAction.VisitFriend:
                    if (fresh)
                    {
                        _friend = now < _visitBoostUntil && _visitor ? _visitor : _visitTarget;
                        _actionEnd = now + 40f;   // give up if the walk takes forever
                    }
                    if (!_friend || !_friend.isActiveAndEnabled) { _actionDone = true; break; }
                    {
                        Vector3 fp = _friend.transform.position;
                        Vector3 dir = pos - fp; dir.y = 0f;
                        Vector3 meet = fp + (dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.forward) * 2.2f;
                        Go(meet, speedMul, BodyPose.Face, 1.8f, fp);
                        if (arrived && !_arrivedOnce)
                        {
                            _arrivedOnce = true;
                            _actionEnd = now + Random.Range(8f, 14f);   // chat time
                            _friend.ReceiveVisit(this, now);
                            _body.Beep();
                            MindSocial.Chat(this, _friend, false, s);   // friends, rivals, gossip: it all happens here
                        }
                    }
                    if (now >= _actionEnd)
                    {
                        _actionDone = true;
                        _friendCooldownUntil = now + Random.Range(40f, 90f);
                        _visitBoostUntil = 0f;
                    }
                    break;

                case MindAction.WatchAlex:
                    if (!w.HasPlayer) { _actionDone = true; break; }
                    {
                        float want = 9f + 5f * (1f - n.trust);   // less trust = bigger safety bubble
                        Vector3 dir = pos - w.PlayerPos; dir.y = 0f;
                        float d = dir.magnitude;
                        if (d > want + 5f || d < want - 4f) _goal = w.PlayerPos + (d > 0.01f ? dir / d : transform.forward) * want;
                        else if (fresh) _goal = pos;
                        Go(_goal, speedMul, BodyPose.Face, 1.5f, w.PlayerPos);
                    }
                    break;

                case MindAction.Job:
                    ActJob(s, now, pos, speedMul, fresh);
                    break;

                case MindAction.Travel:
                    if (!_hasTrip && !PlanTrip(s, now, pos))
                    {
                        _tripCooldownUntil = now + 40f;   // nowhere to go right now
                        _actionDone = true;
                        Go(pos, 0f, BodyPose.Look, 2f, pos);
                        break;
                    }
                    if (_tripFriend)
                    {
                        if (_tripFriend.isActiveAndEnabled) _tripGoal = _tripFriend.transform.position;   // friends move about
                        else _tripFriend = null;
                    }
                    switch (TravelTo(_tripGoal, speedMul, _tripFriend ? 14f : 8f, now, pos))
                    {
                        case Trip.Arrived:
                            EndTrip(now, pos, true);
                            break;
                        case Trip.Failed:
                            EndTrip(now, pos, false);
                            break;
                        default:
                            if (now >= _tripDeadline) EndTrip(now, pos, false);   // chasing a friend who keeps moving
                            break;
                    }
                    break;

                case MindAction.Gather:
                    if (!_gatherSite || !MindGathering.Called) { _actionDone = true; break; }
                    {
                        Vector3 c = _gatherSite.transform.position;
                        if (fresh && !Near(pos, c, 60f)) News?.Invoke(this, MindNews.GatherSetOff, 0);
                        if (!Near(pos, c, 18f))
                        {
                            _seated = false;
                            if (TravelTo(c, speedMul * 1.15f, 14f, now, pos) == Trip.Failed) { _gatherSite = null; _actionDone = true; }
                        }
                        else
                        {
                            if (_spot != _gatherSite || fresh) { _spot = _gatherSite; _goal = Seat(c, _gatherSite.Radius + (_unit % 3) * 0.9f); }
                            Go(_goal, speedMul, BodyPose.Face, 1f, c);
                            bool there = Near(pos, _goal, 2.2f);
                            if (there && !_seated)
                            {
                                _body.home = Flat(c);          // after the meeting it potters about around here
                                _hasTrip = false;              // whatever trip it was on is over
                                _wanderlust = 0f;
                                News?.Invoke(this, MindNews.GatherArrive, 0);
                                _thought = (_unit & 1) == 0 ? "Sitting with the others. Best night of the week." : "Group chat by the fire. The real kind.";
                            }
                            _seated = there;
                            _charging = there && _gatherSite.Lit;   // a fire charges a little
                            _chargeRate = s.FireCharge;
                        }
                    }
                    break;

                case MindAction.Avoid:
                    if (fresh)
                    {
                        _actionEnd = now + Random.Range(8f, 14f);
                        Vector3 from = _rival ? _rival.transform.position : pos - transform.forward;
                        Vector3 away = pos - from; away.y = 0f;
                        if (away.sqrMagnitude < 0.01f) away = transform.forward;
                        away.Normalize();
                        _goal = pos + away * 16f;
                        for (int k = 1; k < 5 && !_body.IsWalkable(_goal); k++)
                            _goal = pos + Quaternion.Euler(0f, (k % 2 == 0 ? 1f : -1f) * 45f * ((k + 1) / 2), 0f) * away * 16f;
                        _spotFace = _goal + away * 10f;        // and keep its back turned
                        News?.Invoke(this, MindNews.AvoidRival, _rival ? _rival._unit : 0);
                    }
                    Go(_goal, speedMul * 1.2f, BodyPose.Face, 1.5f, _spotFace);
                    if (now >= _actionEnd || (Near(pos, _goal, 2f) && now - _actionStart > 5f))
                    {
                        _actionDone = true;
                        _avoidCooldownUntil = now + 25f;
                    }
                    break;

                case MindAction.PowerDown:
                    _goal = pos;
                    Go(pos, 0f, BodyPose.Off, 5f, pos);
                    break;
            }

            CheckProgress(pos, now);
        }

        Vector3 _spotFace;

        // ---------------------------------------------------------------- helping a human
        /// <summary>
        /// A shift for a human: walk over, then fetch and carry until the shift is over. Phase 0 = on the way,
        /// 1 = poking about for something useful, 2 = bringing it back.
        /// </summary>
        void ActJob(MindSettings s, float now, Vector3 pos, float speedMul, bool fresh)
        {
            if (!_boss)
            {
                if (_workHuman && _workHuman.Hire(this)) { _boss = _workHuman; _jobPhase = 0; }
                else { _jobCooldownUntil = now + 60f; _actionDone = true; Go(pos, 0f, BodyPose.Look, 2f, pos); return; }
            }
            Vector3 bp = _boss.transform.position;
            float reach = _boss.WorkRadius;
            switch (_jobPhase)
            {
                case 0:
                    if (!Near(pos, bp, reach + 4f))
                    {
                        if (TravelTo(bp, speedMul, reach, now, pos) == Trip.Failed) QuitJob(now, 180f);
                    }
                    else
                    {
                        _jobPhase = 1;
                        _jobUntil = now + s.JobShift * Random.Range(0.8f, 1.2f);
                        _jobSpot = _body.RandomPointNear(bp, reach);
                        _dwellUntil = 0f;
                        _body.home = Flat(bp);
                        _hasTrip = false;
                        _wanderlust = 0f;
                        News?.Invoke(this, MindNews.JobStart, 0);
                    }
                    break;

                case 1:
                    Go(_jobSpot, speedMul, BodyPose.Look, 1.5f, _jobSpot);
                    if (Near(pos, _jobSpot, 2.2f))
                    {
                        if (_dwellUntil <= 0f) _dwellUntil = now + Random.Range(3f, 6f);   // rummage
                        else if (now >= _dwellUntil) { _jobPhase = 2; _dwellUntil = 0f; }
                    }
                    break;

                default:
                {
                    Vector3 dir = pos - bp; dir.y = 0f;
                    Vector3 hand = bp + (dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.forward) * 2.4f;   // stop in front of the human
                    Go(hand, speedMul, BodyPose.Face, 1.2f, bp);
                    if (Near(pos, bp, 4f))
                    {
                        if (_dwellUntil <= 0f)
                        {
                            _dwellUntil = now + 3f;
                            _boss.Deliver(this);
                            _body.Beep();
                            _needs.loneliness = Mathf.Max(0f, _needs.loneliness - 0.15f);
                            _needs.curiosity = Mathf.Max(0f, _needs.curiosity - 0.1f);
                            News?.Invoke(this, MindNews.Delivery, 0);
                        }
                        else if (now >= _dwellUntil)
                        {
                            _dwellUntil = 0f;
                            if (now >= _jobUntil) { News?.Invoke(this, MindNews.JobEnd, 0); QuitJob(now, s.JobBreak * Random.Range(0.8f, 1.3f)); }
                            else { _jobPhase = 1; _jobSpot = _body.RandomPointNear(bp, reach); }
                        }
                    }
                    break;
                }
            }
            if (fresh) _dwellUntil = 0f;
        }

        void QuitJob(float now, float pause)
        {
            if (_boss) _boss.Release(this);
            _boss = null;
            _jobPhase = 0;
            _jobCooldownUntil = now + pause;
            _actionDone = true;
        }

        // ---------------------------------------------------------------- journeys
        /// <summary>
        /// Picks where to go: an old friend who lives far away, a landmark, or simply somewhere new.
        /// Friends standing next to this robot may decide to come along.
        /// </summary>
        bool PlanTrip(MindSettings s, float now, Vector3 pos)
        {
            IReadOnlyList<MindRobot> robots = MindDirector.Robots;
            float far2 = s.TravelFar * s.TravelFar;
            float roll = Random.value;
            _tripFriend = null;
            bool planned = false;

            if (roll < 0.4f)   // an old friend
            {
                MindRobot best = null;
                int bestBond = MindSocial.FriendAt - 1;
                for (int i = 0; i < robots.Count; i++)
                {
                    MindRobot r = robots[i];
                    if (!r || r == this || r._action == MindAction.PowerDown) continue;
                    int bond = MindSocial.Bond(_unit, r._unit);
                    if (bond <= bestBond) continue;
                    Vector3 d = r.transform.position - pos; d.y = 0f;
                    float d2 = d.sqrMagnitude;
                    if (d2 < 80f * 80f || d2 > far2 || !MindAtlas.Reachable(pos, r.transform.position, _hover)) continue;
                    bestBond = bond;
                    best = r;
                }
                if (best)
                {
                    _tripFriend = best;
                    _tripGoal = best.transform.position;
                    planned = true;
                    News?.Invoke(this, MindNews.TripToFriend, best._unit);
                }
            }

            if (!planned && roll < 0.75f)   // a landmark or another group's fireplace
            {
                IReadOnlyList<MindSpot> spots = MindSpot.All;
                int n = spots.Count, start = n > 0 ? Random.Range(0, n) : 0;
                for (int k = 0; k < n && !planned; k++)
                {
                    MindSpot sp = spots[(start + k) % n];
                    if (!sp || (sp.Kind != MindSpotKind.Landmark && sp.Kind != MindSpotKind.Gathering)) continue;
                    Vector3 c = sp.transform.position;
                    Vector3 d = c - pos; d.y = 0f;
                    float d2 = d.sqrMagnitude;
                    if (d2 < 150f * 150f || d2 > far2 || !MindAtlas.Reachable(pos, c, _hover)) continue;
                    _tripGoal = Seat(c, sp.Radius + 2f);
                    planned = true;
                    News?.Invoke(this, sp.Place != MindPlace.None ? MindNews.TripToPlace : MindNews.TripAnywhere, (int)sp.Place);
                }
            }

            if (!planned)   // somewhere new
            {
                float max = s.TravelMax * (0.6f + 0.8f * _personality.curiosity);
                if (!MindAtlas.RandomDestination(pos, s.TravelMin, Mathf.Max(s.TravelMin + 50f, max), _hover, out _tripGoal)) return false;
                News?.Invoke(this, MindNews.TripAnywhere, 0);
            }

            _hasTrip = true;
            _tripDeadline = now + 1200f;
            _routeCount = 0;
            _routeFails = 0;

            // "I'm off to the diner." - "Wait, I'll come too."
            for (int i = 0; i < robots.Count; i++)
            {
                MindRobot r = robots[i];
                if (!r || r == this || r._staysHome || r._hasTrip) continue;
                if (r._action != MindAction.Wander && r._action != MindAction.VisitFriend) continue;
                if (!Near(pos, r.transform.position, 15f) || MindSocial.Bond(_unit, r._unit) < 60) continue;
                if (Random.value < 0.4f + 0.5f * r._personality.sociability) r.JoinTrip(_tripGoal, _tripFriend, now);
            }
            return true;
        }

        void EndTrip(float now, Vector3 pos, bool arrived)
        {
            _hasTrip = false;
            _routeCount = 0;
            _routeFails = 0;
            _actionDone = true;
            if (arrived)
            {
                _wanderlust = 0f;
                _tripCooldownUntil = now + Random.Range(60f, 120f);
                _body.home = Flat(pos);   // home is where the robot is: from now on it potters about here
                _needs.curiosity = Mathf.Max(0f, _needs.curiosity - 0.5f);
                if (_tripFriend) { _visitor = _tripFriend; _visitBoostUntil = now + 25f; _friendCooldownUntil = 0f; }   // go and say hello
                News?.Invoke(this, MindNews.TripEnd, _tripFriend ? _tripFriend._unit : 0);
            }
            else
            {
                _wanderlust *= 0.5f;      // no way through: try another idea later
                _tripCooldownUntil = now + 45f;
            }
            _tripFriend = null;
        }

        /// <summary>
        /// Walks towards a far goal: straight there when it is close, else along a route from the atlas.
        /// Safe to call every think with a goal that moves a little.
        /// </summary>
        Trip TravelTo(Vector3 dest, float speedMul, float arrive, float now, Vector3 pos)
        {
            if (Near(pos, dest, arrive)) { _routeCount = 0; _routeFails = 0; return Trip.Arrived; }
            if (Near(pos, dest, 30f) || !MindAtlas.Ready)
            {
                Go(dest, speedMul, BodyPose.Look, Mathf.Min(arrive, 3f), dest);
                return Trip.Moving;
            }

            bool stale = _routeCount == 0 || _routeIndex >= _routeCount || !Near(dest, _routeGoal, 40f);
            if (stale)
            {
                if (now < _nextRouteAt) return Trip.Moving;   // keep walking the way we were going
                MindRoute res = MindAtlas.FindPath(pos, dest, _hover, _route, out int count, out bool partial);
                if (res == MindRoute.Busy || res == MindRoute.NotReady) { _nextRouteAt = now + 0.4f; return Trip.Moving; }
                if (res == MindRoute.Unreachable) { _routeCount = 0; _nextRouteAt = now + 5f; return Trip.Failed; }
                _routeCount = count;
                _routePartial = partial;
                _routeIndex = 0;
                _routeGoal = dest;
            }

            Vector2 corner = _route[_routeIndex];
            var next = new Vector3(corner.x, 0f, corner.y);
            if (Near(pos, next, 9f))
            {
                _routeIndex++;
                if (_routeIndex >= _routeCount)
                {
                    if (_routePartial) _routeCount = 0;   // the buffer held only the first part: ask for the rest
                    return Trip.Moving;
                }
                corner = _route[_routeIndex];
                next = new Vector3(corner.x, 0f, corner.y);
            }
            Go(next, speedMul, BodyPose.Look, 2f, next);
            return Trip.Moving;
        }

        /// <summary>
        /// Walking but getting no closer for 7 s (a wall, a fence, a hangar with the door on the other side): asks
        /// <see cref="MindDetour"/> for a way round and walks that; if there is none, tries elsewhere or rethinks.
        /// Shuffling about in front of the wall does not count as progress - only getting closer does.
        /// </summary>
        void CheckProgress(Vector3 pos, float now)
        {
            if (_localPending)
            {
                // the way round is being worked out (it takes a few frames): has the answer arrived?
                MindDetourState st = MindDetour.Collect(this, _local, out int n);
                if (st == MindDetourState.Working) { _progressTime = now; return; }
                _localPending = false;
                _progressTime = now;
                _progressLeft = float.PositiveInfinity;
                if (st == MindDetourState.Found && Near(_goal, _localFor, 6f))
                {
                    _localCount = n;
                    _localIndex = 0;
                    return;
                }
                _nextLocalAt = now + 20f;   // walled in, or nothing there to walk round: the simple tricks then
                GiveUpHere(pos, now);
                return;
            }

            bool led = _localCount > 0;
            Vector3 target = led ? new Vector3(_local[_localIndex].x, 0f, _local[_localIndex].y) : _goal;
            float dx = target.x - pos.x, dz = target.z - pos.z;
            float left = Mathf.Sqrt(dx * dx + dz * dz);
            bool resting = _action == MindAction.PowerDown
                           || (!led && (_body.MindArrived || (_body.CurrentSpeed < 0.05f && _goal == pos)));
            if (resting || !Near(target, _progressGoal, 3f) || left < _progressLeft - 1f)
            {
                _progressGoal = target;
                _progressLeft = left;
                _progressTime = now;
                return;
            }
            if (now - _progressTime < 7f) return;
            _progressTime = now;
            _progressLeft = left;

            _localCount = 0;                                    // if it was on a way round, that didn't work either
            if (now - _localWindowStart > 120f) { _localWindowStart = now; _localPlans = 0; }
            if (_localPlans < 4 && now >= _nextLocalAt)
            {
                if (!_capsule) _capsule = GetComponent<CapsuleCollider>();
                if (MindDetour.Request(this, _body, _capsule, pos, _goal, _goalArrive))
                {
                    _localPlans++;
                    _localPending = true;
                    _localFor = _goal;
                }
                else _progressTime = now - 6f;                  // the planner is busy with another robot: ask again in a second
                return;
            }
            GiveUpHere(pos, now);
        }

        /// <summary>No way round found: pick another spot, ask the big map for another route, or do something else.</summary>
        void GiveUpHere(Vector3 pos, float now)
        {
            if (_action == MindAction.Wander) { _goal = _body.RandomPointNear(pos, 20f); _arrivedOnce = false; }
            else if (_routeCount > 0 && _routeIndex < _routeCount
                     && (_action == MindAction.Travel || _action == MindAction.Gather || _action == MindAction.Job))
            {
                // something the map doesn't know is in the way: remember it and ask for a route round it
                Vector2 corner = _route[_routeIndex];
                MindAtlas.ReportStuck(pos, new Vector3(corner.x, 0f, corner.y));
                _routeCount = 0;
                _nextRouteAt = now;
                if (++_routeFails >= 3)
                {
                    _routeFails = 0;
                    if (_action == MindAction.Travel) EndTrip(now, pos, false);
                    else if (_action == MindAction.Gather) { _gatherSite = null; _actionDone = true; }
                    else QuitJob(now, 180f);
                }
            }
            else if (_action == MindAction.Job && _boss && _jobPhase > 0)
            {
                // a wall between the robot and where it wanted to rummage (or the human): try another corner of the yard
                _jobPhase = 1;
                _dwellUntil = 0f;
                _jobSpot = _body.RandomPointNear(_boss.transform.position, _boss.WorkRadius);
            }
            else _actionDone = true;
        }

        /// <summary>
        /// Sends the body to the goal - or, while a way round an obstacle is being walked, to the next corner of that
        /// way. The way round is dropped as soon as the goal changes, the robot is told to stand, or it has got there.
        /// </summary>
        void Go(Vector3 goal, float speedMul, BodyPose pose, float arrive, Vector3 face)
        {
            _goal = goal;
            _goalArrive = arrive;
            if (_localCount > 0)
            {
                Vector3 pos = transform.position;
                if (speedMul <= 0f || !Near(goal, _localFor, 6f) || Near(pos, goal, arrive)) _localCount = 0;
                else
                {
                    Vector2 c = _local[_localIndex];
                    if (Near(pos, new Vector3(c.x, 0f, c.y), 1.4f) && ++_localIndex >= _localCount) _localCount = 0;
                    else
                    {
                        c = _local[_localIndex];
                        var corner = new Vector3(c.x, 0f, c.y);
                        _body.MindLed = true;       // straight from corner to corner: no side-stepping of its own
                        _body.SetMindGoal(corner, speedMul, BodyPose.Look, 0.5f, corner);
                        return;
                    }
                }
            }
            _body.MindLed = false;
            _body.SetMindGoal(goal, speedMul, pose, arrive, face);
        }

        /// <summary>This robot's own place in a ring round a centre (golden-angle spacing, skips water and cliffs).</summary>
        Vector3 Seat(Vector3 centre, float radius)
        {
            for (int k = 0; k < 6; k++)
            {
                Vector3 p = centre + Quaternion.Euler(0f, _unit * 137.508f + k * 47f, 0f) * Vector3.forward * radius;
                if (_body.IsWalkable(p)) return p;
            }
            return centre + Quaternion.Euler(0f, _unit * 137.508f, 0f) * Vector3.forward * radius;
        }

        /// <summary>The thought line for each power source (sun, charger, fire, nothing).</summary>
        static string RechargeThought(int mode) => mode == 0 ? MindActions.Thought(MindAction.Recharge, 0)
            : mode == 1 ? MindActions.Thought(MindAction.Recharge, 1)
            : mode == 2 ? MindActions.Thought(MindAction.Campfire, 1)
            : MindActions.Thought(MindAction.PowerDown, 1);

        Vector3 FireSeat(Vector3 fire) => Seat(fire, 2.6f + (_unit % 3) * 0.7f);   // inner, middle and outer ring

        // ---------------------------------------------------------------- saves (MindSave)
        internal void Capture(out Vector3 position, out Vector3 home, out MindNeeds needs, out int talkCount, out float wanderlust)
        {
            position = transform.position;
            home = _body ? _body.home : position;
            needs = _needs;
            talkCount = _talkCount;
            wanderlust = _wanderlust;
        }

        internal void Restore(Vector3 position, Vector3 home, MindNeeds needs, int talkCount, float wanderlust)
        {
            position.y = SFTerrain.Height(position.x, position.z, transform.position.y);
            transform.position = position;
            if (_body) _body.home = home;
            _needs = needs;
            _needs.Clamp();
            _talkCount = talkCount;
            _wanderlust = Mathf.Clamp01(wanderlust);
            _hasTrip = false;
            _routeCount = 0;
            _goal = position;
            _actionDone = true;
        }

#if UNITY_EDITOR
        void OnDrawGizmosSelected()
        {
            if (!Application.isPlaying) return;
            Gizmos.color = MindActions.ColorOf(_action);
            Vector3 goal = _goal;
            goal.y = SFTerrain.Height(goal.x, goal.z, transform.position.y);   // wander goals are flat (y = 0)
            Gizmos.DrawLine(transform.position + Vector3.up, goal + Vector3.up);
            Gizmos.DrawWireSphere(goal + Vector3.up * 0.5f, 0.5f);
            if (_routeCount > 0 && _routeIndex < _routeCount)
            {
                // the rest of the route across the map
                Gizmos.color = new Color(0.4f, 0.8f, 0.75f, 0.9f);
                Vector3 a = transform.position + Vector3.up;
                for (int i = _routeIndex; i < _routeCount; i++)
                {
                    var b = new Vector3(_route[i].x, 0f, _route[i].y);
                    b.y = SFTerrain.Height(b.x, b.z, a.y) + 1f;
                    Gizmos.DrawLine(a, b);
                    Gizmos.DrawWireCube(b, Vector3.one * 2f);
                    a = b;
                }
            }
            MindSettings s = MindDirector.Settings;
            float half = s.SightAngle * 0.5f;
            Vector3 o = transform.position + Vector3.up;
            Gizmos.color = _seesAlex ? new Color(0.3f, 1f, 0.4f, 0.6f) : new Color(1f, 1f, 1f, 0.25f);
            Gizmos.DrawLine(o, o + Quaternion.Euler(0f, half, 0f) * transform.forward * s.SightRange);
            Gizmos.DrawLine(o, o + Quaternion.Euler(0f, -half, 0f) * transform.forward * s.SightRange);
            UnityEditor.Handles.Label(transform.position + Vector3.up * 2.6f, DisplayName + " - " + MindActions.Names[(int)_action] + "\n" + _thought);
        }
#endif
    }
}
