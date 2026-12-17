using UnityEngine;

namespace SmileFarm
{
    /// <summary>
    /// Makes an ArmLink arm look very busy: the carriage slides up/down its pillar,
    /// the joints sweep between random work poses, then it "welds" (sparks + crackle)
    /// or "tightens a bolt" (gripper clacks). Servo whine follows joint speed.
    /// Purely cosmetic, no IK — the arm only has to look like it has a deadline.
    /// </summary>
    public class SmileBusyArm : MonoBehaviour
    {
        [Header("Rig (ArmLink joints)")]
        [SerializeField] private Transform _carriage;      // slides along the pillar (local Y)
        [SerializeField] private Transform _shoulderPan;   // local Z
        [SerializeField] private Transform _shoulderLift;  // local X
        [SerializeField] private Transform _elbow;         // local X
        [SerializeField] private Transform _hand;          // local X
        [SerializeField] private Transform _gripper;       // local Y
        [SerializeField] private Transform _thumb;         // local X

        [Header("Motion")]
        [SerializeField] private float _slideAmplitude = 0.25f;
        [SerializeField] private Vector2 _panRange = new(-35f, 35f);
        [SerializeField] private Vector2 _liftRange = new(10f, 55f);
        [SerializeField] private Vector2 _elbowRange = new(-20f, 30f);
        [SerializeField] private Vector2 _handRange = new(-35f, 35f);
        [SerializeField] private Vector2 _moveTime = new(0.5f, 1.3f);
        [SerializeField] private Vector2 _workTime = new(1.2f, 3.2f);
        [SerializeField, Range(0f, 1f)] private float _weldChance = 0.6f;
        [SerializeField] private float _seedOffset;

        [Header("FX")]
        [SerializeField] private UnityEngine.VFX.VisualEffect _sparks; // SeedHunter VFX_sparks
        [SerializeField] private Light _weldLight;
        [SerializeField] private AudioSource _servoLoop;
        [SerializeField] private AudioSource _fxSource;
        [SerializeField] private AudioClip[] _weldClips;
        [SerializeField] private AudioClip[] _clankClips;
        [Tooltip("Whiny servo hum while the joints move. Off by request (the welding crackle stays on).")]
        [SerializeField] private bool _servoSound = false;
        [Tooltip("Metal clank when the arm stops without welding. Off for the same reason.")]
        [SerializeField] private bool _clankSound = false;
        [Tooltip("Welding crackle and zaps while sparking. Off by request too: the hangar and lab now weld in polite silence.")]
        [SerializeField] private bool _weldSound = false;

        private enum Phase { Moving, Working }
        private Phase _phase;
        private float _t, _dur;
        private Vector4 _from, _to;        // pan, lift, elbow, hand
        private float _slideFrom, _slideTo;
        private Vector4 _pose;
        private float _slide;
        private Vector3 _carriageBase;
        private bool _welding;
        private float _nextZap;
        private Quaternion _panBase, _liftBase, _elbowBase, _handBase, _gripBase, _thumbBase;

        private void Awake()
        {
            if (_carriage) _carriageBase = _carriage.localPosition;
            _panBase = _shoulderPan ? _shoulderPan.localRotation : Quaternion.identity;
            _liftBase = _shoulderLift ? _shoulderLift.localRotation : Quaternion.identity;
            _elbowBase = _elbow ? _elbow.localRotation : Quaternion.identity;
            _handBase = _hand ? _hand.localRotation : Quaternion.identity;
            _gripBase = _gripper ? _gripper.localRotation : Quaternion.identity;
            _thumbBase = _thumb ? _thumb.localRotation : Quaternion.identity;
            Random.InitState(name.GetHashCode() + (int)(_seedOffset * 1000f));
            _pose = RandomPose();
            StartMove();
            if (_weldLight) _weldLight.enabled = false;
            if (!_servoSound && _servoLoop && _servoLoop != _fxSource) _servoLoop.Stop();   // silence a play-on-awake hum
        }

        private Vector4 RandomPose() => new(
            Random.Range(_panRange.x, _panRange.y), Random.Range(_liftRange.x, _liftRange.y),
            Random.Range(_elbowRange.x, _elbowRange.y), Random.Range(_handRange.x, _handRange.y));

        private void StartMove()
        {
            _phase = Phase.Moving; _t = 0f; _dur = Random.Range(_moveTime.x, _moveTime.y);
            _from = _pose; _to = RandomPose();
            _slideFrom = _slide; _slideTo = Random.Range(-_slideAmplitude, _slideAmplitude);
            SetWelding(false);
            if (_servoSound && _servoLoop && !_servoLoop.isPlaying) _servoLoop.Play();
        }

        private void StartWork()
        {
            _phase = Phase.Working; _t = 0f; _dur = Random.Range(_workTime.x, _workTime.y);
            SetWelding(Random.value < _weldChance);
            if (!_welding && _clankSound) PlayOne(_clankClips, 0.6f);
        }

        private void SetWelding(bool on)
        {
            _welding = on;
            if (_sparks) { if (on) _sparks.Play(); else _sparks.Stop(); }
            if (_weldLight) _weldLight.enabled = on;
            if (on) { if (_weldSound) PlayOne(_weldClips, 0.8f); _nextZap = Time.time + Random.Range(0.25f, 0.6f); }
        }

        private void PlayOne(AudioClip[] clips, float vol)
        {
            if (!_fxSource || clips == null || clips.Length == 0) return;
            _fxSource.pitch = Random.Range(0.85f, 1.2f);
            _fxSource.PlayOneShot(clips[Random.Range(0, clips.Length)], vol);
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            _t += dt;
            Vector4 prev = _pose;

            if (_phase == Phase.Moving)
            {
                float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_t / _dur));
                _pose = Vector4.Lerp(_from, _to, k);
                _slide = Mathf.Lerp(_slideFrom, _slideTo, k);
                if (_t >= _dur) StartWork();
            }
            else
            {
                // Tiny, fussy corrections while working — like it is never quite happy.
                float n = Time.time * 7f + _seedOffset * 13f;
                _pose = _to + new Vector4(0f, Mathf.Sin(n) * 1.2f, Mathf.Sin(n * 1.3f) * 1.5f, Mathf.Sin(n * 2.1f) * 6f);
                if (_welding)
                {
                    if (_weldLight) _weldLight.intensity = Random.Range(0.3f, 1f) * 4000f;
                    if (Time.time >= _nextZap) { if (_weldSound) PlayOne(_weldClips, 0.5f); _nextZap = Time.time + Random.Range(0.3f, 0.8f); }
                }
                if (_t >= _dur) StartMove();
            }

            Apply();

            // Servo whine follows how fast the joints are going.
            if (_servoSound && _servoLoop && dt > 0f)
            {
                float speed = (_pose - prev).magnitude / dt;
                float target = Mathf.Clamp01(speed / 60f);
                _servoLoop.volume = Mathf.Lerp(_servoLoop.volume, target * 0.35f, dt * 8f);
                _servoLoop.pitch = Mathf.Lerp(_servoLoop.pitch, 1.4f + target * 0.6f, dt * 8f);
            }
        }

        private void Apply()
        {
            if (_carriage) _carriage.localPosition = _carriageBase + Vector3.up * _slide;
            if (_shoulderPan) _shoulderPan.localRotation = _panBase * Quaternion.Euler(0f, 0f, _pose.x);
            if (_shoulderLift) _shoulderLift.localRotation = _liftBase * Quaternion.Euler(_pose.y, 0f, 0f);
            if (_elbow) _elbow.localRotation = _elbowBase * Quaternion.Euler(_pose.z, 0f, 0f);
            if (_hand) _hand.localRotation = _handBase * Quaternion.Euler(_pose.w, 0f, 0f);
            float grip = _welding ? 0f : Mathf.PingPong(Time.time * 60f, 25f);
            if (_gripper) _gripper.localRotation = _gripBase * Quaternion.Euler(0f, Time.time * (_welding ? 0f : 90f), 0f);
            if (_thumb) _thumb.localRotation = _thumbBase * Quaternion.Euler(-grip, 0f, 0f);
        }
    }
}
