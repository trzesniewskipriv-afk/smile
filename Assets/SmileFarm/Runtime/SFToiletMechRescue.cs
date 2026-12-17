using SmileMind;
using SmileQuest;
using UnityEngine;

namespace SmileFarm
{
    /// <summary>
    /// Unit 42, the toilet mech from the farm, lies squashed under rockfall at the end of the mountain road (FRT).
    /// Trapped: body and mind are switched off, he sits in toilet mode and lets out small polite toots.
    /// Alex walks up and gets the prompt "[E] Save Him". Pressing it rolls the rocks off, stands him up and plays the
    /// pack's own "toilet -> mech" transform (TransitionIdle1ToIdle3) plus a happy Roar, then hands him back to
    /// SmileMind as a companion that follows Alex everywhere until the "fix Adam" quest is done.
    /// Dev helpers: right-click the component > "Dev: Save him now" / "Dev: Trap him again".
    /// </summary>
    [RequireComponent(typeof(QuestActor))]
    public sealed class SFToiletMechRescue : MonoBehaviour, IQuestTalk
    {
        enum State { Trapped, Rescuing, Companion, Free }

        [Header("The robot")]
        [SerializeField] private SFLostRobot _body;
        [SerializeField] private MindRobot _mind;
        [SerializeField] private Animator _anim;
        [Tooltip("The model child the Animator sits on: tilted while squashed, stood up on rescue.")]
        [SerializeField] private Transform _model;
        [SerializeField] private Vector3 _uprightLocalPos;
        [SerializeField] private Quaternion _uprightLocalRot = Quaternion.identity;

        [Header("Animation")]
        [Tooltip("Has states Toilet_Squashed (default), Rise and Cheer.")]
        [SerializeField] private RuntimeAnimatorController _rescueController;
        [Tooltip("What SFLostRobot walks with afterwards (the farm Wander controller).")]
        [SerializeField] private RuntimeAnimatorController _freeController;
        [SerializeField] private float _riseSeconds = 2f;
        [SerializeField] private float _cheerSeconds = 2.2f;

        [Header("Rockfall")]
        [SerializeField] private Transform[] _squashers;
        [SerializeField] private SmileMap.SmileSoftToot _toots;

        [Header("Companion")]
        [Tooltip("Quest that ends the tagging along (Adam wakes up).")]
        [SerializeField] private string _untilQuest = "q_adam_wakes";
        [SerializeField] private float _companionSpeed = 2.6f;
        [Tooltip("Further than this from Alex (and off screen) and he catches up by magic.")]
        [SerializeField] private float _catchUpDistance = 70f;

        private State _state = State.Trapped;
        private float _nextCheck, _baseSpeed;
        private QuestActor _actor;
        private Transform _player;

        private static readonly string[] SaveLines =
        {
            "You put your shoulder against the rocks and push. Somewhere underneath, a small \"pfft\" says thank you.",
            "Heave! The rocks wobble. The toilet wobbles. The toilet... stands up?",
            "You lift. It toots. You lift harder. It toots louder. Teamwork.",
        };

        private void Awake()
        {
            _actor = GetComponent<QuestActor>();
            if (string.IsNullOrEmpty(_actor.Id)) _actor.Setup("rescue_unit42", "Him", "Save");
            if (_body) _baseSpeed = _body.speed;
        }

        private void Start()
        {
            if (_state != State.Trapped) return;
            Trap();
        }

        private void Trap()
        {
            _state = State.Trapped;
            if (_body) _body.enabled = false;
            if (_mind) { _mind.Companion = false; _mind.enabled = false; }
            if (_anim && _rescueController) { _anim.runtimeAnimatorController = _rescueController; _anim.speed = 1f; _anim.Play("Toilet_Squashed", 0, 0f); }
            if (_toots) _toots.enabled = true;
            if (_actor) _actor.enabled = true;
        }

        // ------------------------------------------------------------------ "[E] Save Him"
        public Conversation Talk(QuestActor actor)
        {
            if (_state != State.Trapped) return null;
            var c = new Conversation { speaker = "Unit 42 (toilet mode)" };
            c.lines.Add(new QuestLine(SaveLines[Random.Range(0, SaveLines.Length)]));
            c.note = "He'll follow you until Adam is fixed.";
            c.Choice("Stand back!", null);
            _ = Rescue();
            return c;
        }

        [ContextMenu("Dev: Save him now")]
        private void DevSave() { if (Application.isPlaying && _state == State.Trapped) _ = Rescue(); }

        [ContextMenu("Dev: Trap him again")]
        private void DevTrap() { if (Application.isPlaying) Trap(); }

        private async Awaitable Rescue()
        {
            _state = State.Rescuing;
            var token = destroyCancellationToken;
            if (_actor) _actor.enabled = false;
            FindPlayer();
            try
            {
                // 1) the rocks roll off him, downhill and away
                if (_toots) _toots.TootNow();
                var from = new Vector3[_squashers.Length]; var to = new Vector3[_squashers.Length];
                var rFrom = new Quaternion[_squashers.Length]; var axis = new Vector3[_squashers.Length];
                for (int i = 0; i < _squashers.Length; i++)
                {
                    var r = _squashers[i]; if (!r) continue;
                    Vector3 away = r.position - transform.position; away.y = 0f;
                    if (away.sqrMagnitude < 0.01f) away = transform.right;
                    away = away.normalized;
                    from[i] = r.position; rFrom[i] = r.rotation;
                    float groundOld = Ground(r.position), sink = r.position.y - groundOld;
                    Vector3 dest = r.position + away * (3.5f + i * 0.8f);
                    dest.y = Ground(dest) + Mathf.Min(sink, 0f) - 0.1f;
                    to[i] = dest;
                    axis[i] = Vector3.Cross(Vector3.up, away);
                }
                for (float t = 0f; t < 1f; t += Time.deltaTime / 1.4f)
                {
                    float e = t * t * (3f - 2f * t);
                    for (int i = 0; i < _squashers.Length; i++)
                    {
                        var r = _squashers[i]; if (!r) continue;
                        r.position = Vector3.Lerp(from[i], to[i], e) + Vector3.up * Mathf.Sin(e * Mathf.PI) * 0.6f;
                        r.rotation = Quaternion.AngleAxis(e * 160f, axis[i]) * rFrom[i];
                    }
                    await Awaitable.NextFrameAsync(token);
                }

                // 2) he wobbles upright, facing Alex
                if (_toots) { _toots.enabled = false; }
                Quaternion rootFrom = transform.rotation, rootTo = rootFrom;
                if (_player)
                {
                    Vector3 f = _player.position - transform.position; f.y = 0f;
                    if (f.sqrMagnitude > 0.01f) rootTo = Quaternion.LookRotation(f.normalized, Vector3.up);
                }
                Vector3 mpFrom = _model ? _model.localPosition : Vector3.zero;
                Quaternion mrFrom = _model ? _model.localRotation : Quaternion.identity;
                for (float t = 0f; t < 1f; t += Time.deltaTime / 1.1f)
                {
                    float e = t * t * (3f - 2f * t);
                    transform.rotation = Quaternion.Slerp(rootFrom, rootTo, e);
                    if (_model)
                    {
                        _model.localPosition = Vector3.Lerp(mpFrom, _uprightLocalPos, e);
                        _model.localRotation = Quaternion.Slerp(mrFrom, _uprightLocalRot, e);
                    }
                    await Awaitable.NextFrameAsync(token);
                }

                // 3) toilet -> mech, then a happy roar
                if (_anim)
                {
                    _anim.speed = 1f;
                    _anim.CrossFadeInFixedTime("Rise", 0.15f, 0);
                    await Awaitable.WaitForSecondsAsync(_riseSeconds, token);
                    _anim.CrossFadeInFixedTime("Cheer", 0.2f, 0);
                    await Awaitable.WaitForSecondsAsync(_cheerSeconds, token);
                    if (_freeController) _anim.runtimeAnimatorController = _freeController;
                }

                // 4) SmileMind takes over, as a companion
                if (_body)
                {
                    _body.home = transform.position;
                    _body.speed = _companionSpeed;
                    _body.enabled = true;
                }
                if (_mind) { _mind.enabled = true; _mind.Companion = true; }
                _state = State.Companion;
                var ui = SmileSurvival.UI.SurvivalUI.Instance;
                if (ui) ui.Toast("Unit 42 is free! He'll follow you until Adam is fixed.");
            }
            catch (System.OperationCanceledException) { }
        }

        // ------------------------------------------------------------------ companion upkeep
        private void Update()
        {
            if (_state != State.Companion || Time.time < _nextCheck) return;
            _nextCheck = Time.time + 1f;

            var qm = QuestManager.Instance;
            if (qm && !string.IsNullOrEmpty(_untilQuest) && qm.Status(_untilQuest) == QuestStatus.Done)
            {
                _state = State.Free;
                if (_mind) _mind.Companion = false;
                if (_body) _body.speed = _baseSpeed > 0f ? _baseSpeed : _body.speed;
                var ui = SmileSurvival.UI.SurvivalUI.Instance;
                if (ui) ui.Toast("Adam is awake. Unit 42 goes off to find his own adventures (and a clean bathroom).");
                return;
            }

            FindPlayer();
            if (!_player) return;
            Vector3 d = _player.position - transform.position; d.y = 0f;
            if (d.sqrMagnitude > _catchUpDistance * _catchUpDistance && !Visible())
            {
                // Alex drove off or ran far: pop him in behind Alex, out of sight
                Vector3 p = _player.position - _player.forward * 6f + _player.right * 2f;
                p.y = Ground(p);
                transform.position = p;
            }
        }

        private void FindPlayer()
        {
            if (_player) return;
            var qm = QuestManager.Instance;
            if (qm && qm.Player) { _player = qm.Player; return; }
            var go = GameObject.FindWithTag("Player");
            if (go) _player = go.transform;
        }

        private bool Visible()
        {
            var cam = Camera.main;
            if (!cam) return false;
            Vector3 v = cam.WorldToViewportPoint(transform.position + Vector3.up);
            return v.z > 0f && v.x > -0.1f && v.x < 1.1f && v.y > -0.1f && v.y < 1.1f;
        }

        private static float Ground(Vector3 p)
        {
            if (Physics.Raycast(new Vector3(p.x, p.y + 30f, p.z), Vector3.down, out var hit, 80f, ~0, QueryTriggerInteraction.Ignore))
                return hit.point.y;
            var t = Terrain.activeTerrain;
            foreach (var tt in Terrain.activeTerrains)
            {
                var o = tt.transform.position; var s = tt.terrainData.size;
                if (p.x >= o.x && p.x < o.x + s.x && p.z >= o.z && p.z < o.z + s.z) { t = tt; break; }
            }
            return t ? t.SampleHeight(p) + t.transform.position.y : p.y;
        }
    }
}
