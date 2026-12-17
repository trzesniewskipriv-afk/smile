using UnityEngine;
using UnityEngine.InputSystem;

namespace SmileMind
{
    /// <summary>
    /// Every tuning number of the robot minds in one asset (Assets/SmileMind/Resources/SmileMindSettings.asset,
    /// made by Tools > Smile Mind > 1. Give minds to all robots). Rates are per real second; needs run from 0 to 1.
    /// Without the asset the defaults below are used.
    /// </summary>
    [CreateAssetMenu(menuName = "Smile/Mind Settings", fileName = "SmileMindSettings")]
    public class MindSettings : ScriptableObject
    {
        public const string ResourcePath = "SmileMindSettings";

        [Header("Thinking")]
        [Tooltip("Seconds between two thoughts of the same robot. Robots take turns, so the work is spread over the frames.")]
        [SerializeField] private float _thinkInterval = 0.5f;
        [Tooltip("A robot sticks with a new action at least this long (fleeing can always interrupt).")]
        [SerializeField] private float _commitTime = 3f;
        [Tooltip("Bonus for the current action, so robots don't flip between two equally good ideas.")]
        [SerializeField] private float _inertia = 0.12f;

        [Header("Senses")]
        [SerializeField] private float _sightRange = 28f;
        [Tooltip("Full width of the sight cone (degrees).")]
        [SerializeField] private float _sightAngle = 130f;
        [Tooltip("How far Alex is heard when sprinting / running / walking / sneaking (crouched).")]
        [SerializeField] private float _hearSprint = 20f;
        [SerializeField] private float _hearRun = 11f;
        [SerializeField] private float _hearWalk = 6f;
        [SerializeField] private float _hearCrouch = 2f;
        [Tooltip("Predators closer than this are noticed (seen in the cone, or heard within a third of it).")]
        [SerializeField] private float _threatRange = 30f;
        [Tooltip("Other robots closer than this count as company.")]
        [SerializeField] private float _companyRadius = 10f;
        [SerializeField] private float _fireSearchRange = 120f;
        [SerializeField] private float _spotSearchRange = 150f;
        [SerializeField] private float _friendSearchRange = 150f;

        [Header("Battery")]
        [SerializeField] private float _drainMoving = 0.0016f;      // ~10 min of walking from full
        [SerializeField] private float _drainIdle = 0.0003f;        // ~55 min standing around
        [SerializeField] private float _solarCharge = 0.008f;       // sunbathing in full sun: ~2 min from flat
        [SerializeField] private float _passiveSolar = 0.0004f;     // any robot in daylight trickles a little
        [SerializeField] private float _fireCharge = 0.003f;        // sitting at a fire (thermoelectric, allegedly)
        [SerializeField] private float _chargerCharge = 0.02f;      // the scientist's charger
        [Tooltip("A flat robot boots again once its battery is back above this.")]
        [SerializeField] private float _wakeUpLevel = 0.12f;

        [Header("Rust")]
        [SerializeField] private float _rustRate = 0.0004f;
        [SerializeField] private float _rustNightMul = 2f;
        [SerializeField] private float _rustWaterMul = 3f;
        [SerializeField] private float _fireDry = 0.004f;
        [SerializeField] private float _shelterDry = 0.0015f;
        [Tooltip("A fully rusted robot moves this much slower (0.4 = 40 %).")]
        [SerializeField] private float _rustSlowdown = 0.4f;

        [Header("Feelings")]
        [SerializeField] private float _fearDecay = 0.05f;
        [Tooltip("Fear a coward feels alone in the dark (scaled down by bravery).")]
        [SerializeField] private float _nightFear = 0.3f;
        [SerializeField] private float _curiosityRate = 0.004f;
        [SerializeField] private float _lonelinessRate = 0.003f;
        [SerializeField] private float _companyRelief = 0.03f;
        [SerializeField] private float _trustNearAlex = 0.0015f;
        [SerializeField] private float _greetTrust = 0.02f;

        [Header("Greeting")]
        [SerializeField] private float _greetRadius = 12f;
        [SerializeField] private float _greetCooldown = 45f;

        [Header("Travelling (the whole map)")]
        [Tooltip("How fast the urge to move on builds up (per second, scaled by the robot's curiosity). 0.002 = most robots set off every 4-8 minutes.")]
        [SerializeField] private float _wanderlustRate = 0.002f;
        [Tooltip("A trip to 'somewhere new' goes at least / at most this far (m). Trips to friends and landmarks can be longer.")]
        [SerializeField] private float _travelMin = 250f;
        [SerializeField] private float _travelMax = 900f;
        [Tooltip("Friends and landmarks further away than this are not worth the walk (m).")]
        [SerializeField] private float _travelFar = 1600f;
        [Tooltip("Milliseconds per frame spent learning the map after start (a few seconds in total, then never again).")]
        [SerializeField] private float _atlasBudgetMs = 1.2f;

        [Header("Friends and rivals")]
        [Tooltip("How fast a grudge fades, in bond points per in-game hour (a bad fight is about 60 points deep).")]
        [SerializeField] private float _forgivePerHour = 4f;
        [Tooltip("After a friendly chat two robots' opinions of Alex move this much towards each other (0.1 = 10 %).")]
        [Range(0f, 0.5f)] [SerializeField] private float _gossip = 0.1f;
        [Tooltip("A rival closer than this makes a robot walk off (m).")]
        [SerializeField] private float _rivalRadius = 9f;

        [Header("Campfire gathering")]
        [Tooltip("Robots meet every this many in-game days. 0 = never.")]
        [SerializeField] private int _gatherEveryDays = 3;
        [Tooltip("The first meeting is on this day (then every 'Gather Every Days').")]
        [SerializeField] private int _firstGatherDay = 1;
        [Tooltip("From this hour robots may set off (the far ones leave first so that everybody arrives in the evening).")]
        [SerializeField] private float _gatherCallHour = 10f;
        [Tooltip("The fires are lit and the chatting starts at this hour.")]
        [SerializeField] private float _gatherStartHour = 20f;
        [Tooltip("The meeting ends at this hour (must be before midnight).")]
        [SerializeField] private float _gatherEndHour = 23.5f;
        [Tooltip("Robots further than this from every meeting fire stay at home (m).")]
        [SerializeField] private float _gatherMaxDistance = 1300f;
        [Tooltip("Seconds between two lines at a fire Alex can hear.")]
        [SerializeField] private float _gatherTalkGap = 7f;

        [Header("Helping humans")]
        [Tooltip("Helper-type robots start working for humans from this in-game day...")]
        [SerializeField] private int _helpersFromDay = 2;
        [Tooltip("...or earlier, once they trust Alex this much.")]
        [Range(0f, 1f)] [SerializeField] private float _helperTrust = 0.6f;
        [Tooltip("A helper looks for a human who needs a hand within this distance (m).")]
        [SerializeField] private float _jobSearchRange = 900f;
        [Tooltip("Length of one work shift (s) and of the break after it (s).")]
        [SerializeField] private float _jobShift = 240f;
        [SerializeField] private float _jobBreak = 300f;
        [Tooltip("A helper that trusts Alex gives him a small present when he talks to it, at most once per this many in-game hours.")]
        [SerializeField] private float _giftEveryHours = 24f;

        [Header("Talking")]
        [Tooltip("Press near a robot to talk to it.")]
        [SerializeField] private Key _talkKey = Key.Q;
        [Tooltip("How close Alex has to be to talk to a robot (m).")]
        [SerializeField] private float _talkRange = 4.5f;
        [Tooltip("A robot that was talked to stops and faces Alex this long (s).")]
        [SerializeField] private float _listenTime = 4f;
        [Tooltip("Talking again within this many seconds counts as pestering; the 4th time in a row annoys it.")]
        [SerializeField] private float _pesterWindow = 6f;
        [Tooltip("Trust gained per chat (scaled by loyalty). Pestering loses half of it.")]
        [SerializeField] private float _talkTrust = 0.012f;
        [Tooltip("Robots only speak out loud within this distance of Alex (m).")]
        [SerializeField] private float _barkRange = 30f;
        [Tooltip("Chance that a robot near Alex says something when it starts a new action (scaled by sociability).")]
        [SerializeField] private float _barkChance = 0.35f;
        [Tooltip("At most one bark every this many seconds, across all robots.")]
        [SerializeField] private float _barkCooldown = 3.5f;
        [Tooltip("The same robot stays quiet this long after saying something (s); talking to it directly ignores this.")]
        [SerializeField] private float _robotLineCooldown = 12f;
        [Tooltip("Volume of the robot voices. 0 = silent robots.")]
        [Range(0f, 1f)] [SerializeField] private float _speechVolume = 0.8f;
        [Tooltip("Show what a nearby robot says as a line of text at the bottom of the screen (no bubbles over heads).")]
        [SerializeField] private bool _subtitles = false;
        [Tooltip("Subtitles only for robots within this distance of Alex (m).")]
        [SerializeField] private float _subtitleRange = 18f;

        [Header("Eye screens")]
        [Tooltip("Eye brightness in daylight (HDRP exposure dims unlit colours). Glaring / blooming? Lower it. Too dark? Raise it.")]
        [SerializeField] private float _eyeBrightnessDay = 3f;
        [Tooltip("Eye brightness at night.")]
        [SerializeField] private float _eyeBrightnessNight = 0.6f;

        public float ThinkInterval => _thinkInterval;
        public float CommitTime => _commitTime;
        public float Inertia => _inertia;
        public float SightRange => _sightRange;
        public float SightAngle => _sightAngle;
        public float HearSprint => _hearSprint;
        public float HearRun => _hearRun;
        public float HearWalk => _hearWalk;
        public float HearCrouch => _hearCrouch;
        public float ThreatRange => _threatRange;
        public float CompanyRadius => _companyRadius;
        public float FireSearchRange => _fireSearchRange;
        public float SpotSearchRange => _spotSearchRange;
        public float FriendSearchRange => _friendSearchRange;
        public float DrainMoving => _drainMoving;
        public float DrainIdle => _drainIdle;
        public float SolarCharge => _solarCharge;
        public float PassiveSolar => _passiveSolar;
        public float FireCharge => _fireCharge;
        public float ChargerCharge => _chargerCharge;
        public float WakeUpLevel => _wakeUpLevel;
        public float RustRate => _rustRate;
        public float RustNightMul => _rustNightMul;
        public float RustWaterMul => _rustWaterMul;
        public float FireDry => _fireDry;
        public float ShelterDry => _shelterDry;
        public float RustSlowdown => _rustSlowdown;
        public float FearDecay => _fearDecay;
        public float NightFear => _nightFear;
        public float CuriosityRate => _curiosityRate;
        public float LonelinessRate => _lonelinessRate;
        public float CompanyRelief => _companyRelief;
        public float TrustNearAlex => _trustNearAlex;
        public float GreetTrust => _greetTrust;
        public float GreetRadius => _greetRadius;
        public float GreetCooldown => _greetCooldown;
        public float WanderlustRate => _wanderlustRate;
        public float TravelMin => _travelMin;
        public float TravelMax => Mathf.Max(_travelMin + 50f, _travelMax);
        public float TravelFar => _travelFar;
        public float AtlasBudgetMs => Mathf.Clamp(_atlasBudgetMs, 0.2f, 8f);
        public float ForgivePerHour => _forgivePerHour;
        public float Gossip => _gossip;
        public float RivalRadius => _rivalRadius;
        public int GatherEveryDays => _gatherEveryDays;
        public int FirstGatherDay => Mathf.Max(1, _firstGatherDay);
        public float GatherCallHour => _gatherCallHour;
        public float GatherStartHour => _gatherStartHour;
        public float GatherEndHour => Mathf.Min(23.9f, _gatherEndHour);
        public float GatherMaxDistance => _gatherMaxDistance;
        public float GatherTalkGap => Mathf.Max(2f, _gatherTalkGap);
        public int HelpersFromDay => _helpersFromDay;
        public float HelperTrust => _helperTrust;
        public float JobSearchRange => _jobSearchRange;
        public float JobShift => _jobShift;
        public float JobBreak => _jobBreak;
        public float GiftEveryHours => _giftEveryHours;
        public Key TalkKey => _talkKey;
        public float TalkRange => _talkRange;
        public float ListenTime => _listenTime;
        public float PesterWindow => _pesterWindow;
        public float TalkTrust => _talkTrust;
        public float BarkRange => _barkRange;
        public float BarkChance => _barkChance;
        public float BarkCooldown => _barkCooldown;
        public float RobotLineCooldown => _robotLineCooldown;
        public float VoiceVolume => _speechVolume;
        public bool Subtitles => _subtitles;
        public float SubtitleRange => _subtitleRange;
        public float PanelGlowDay => _eyeBrightnessDay;
        public float PanelGlowNight => _eyeBrightnessNight;
    }
}
