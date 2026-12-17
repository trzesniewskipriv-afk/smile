using SmileCharacter;
using UnityEngine;

namespace SmileFarm
{
    /// <summary>
    /// A hinged door that swings open / shut when Alex uses Open [R] next to it.
    /// Needs a Lootable with move = Open on the same object (infinite, no contents) so LootActions
    /// finds it, turns Alex toward it and plays the open animation; the door moves when the hand reaches it.
    /// The door pieces are rotated around a hinge point given in the frame's (e.g. the cabin's) local space,
    /// so the door can stay inside an imported prefab without being re-parented.
    /// </summary>
    [RequireComponent(typeof(Lootable))]
    public class SFDoor : MonoBehaviour
    {
        [SerializeField] private Transform _frame;                 // space the hinge is defined in (the building)
        [SerializeField] private Transform[] _parts;               // door pieces that swing (all LODs, handle)
        [SerializeField] private Vector3 _hingeLocal;              // hinge point in _frame space
        [SerializeField] private float _openAngle = 95f;           // signed degrees around _frame's up axis
        [SerializeField] private float _speed = 170f;              // degrees per second
        [SerializeField] private bool _startOpen;

        private Vector3[] _closedPos;
        private Quaternion[] _closedRot;
        private float _angle;
        private float _target;
        private Lootable _lootable;
        private static LootActions s_player;

        public bool IsOpen => !Mathf.Approximately(_target, 0f);

        private void Awake()
        {
            _lootable = GetComponent<Lootable>();
            if (!_frame) _frame = transform.parent;
            _closedPos = new Vector3[_parts.Length];
            _closedRot = new Quaternion[_parts.Length];
            var inv = Quaternion.Inverse(_frame.rotation);
            for (int i = 0; i < _parts.Length; i++)
            {
                if (!_parts[i]) continue;
                _closedPos[i] = _frame.InverseTransformPoint(_parts[i].position);
                _closedRot[i] = inv * _parts[i].rotation;
            }
            if (_startOpen) { _angle = _target = _openAngle; Apply(); }
        }

        private void OnEnable() => LootActions.Performed += OnPerformed;
        private void OnDisable() => LootActions.Performed -= OnPerformed;

        /// <summary>Opens or shuts the door (also usable from other scripts, e.g. a robot butler).</summary>
        public void Toggle() => _target = IsOpen ? 0f : _openAngle;

        private void OnPerformed(LootMove move)
        {
            if (move != LootMove.Open) return;
            if (!s_player) s_player = FindAnyObjectByType<LootActions>();
            if (s_player && IsNearestOpenTarget(s_player)) Toggle();
        }

        // same rule LootActions uses to pick its target, so only the door Alex actually reached for moves
        private bool IsNearestOpenTarget(LootActions player)
        {
            Lootable best = null;
            float bestD = player.reach * player.reach;
            Vector3 p = player.transform.position;
            foreach (var l in Lootable.All)
            {
                if (!l.isActiveAndEnabled || l.move != LootMove.Open || l.IsEmpty) continue;
                float d = (l.transform.position - p).sqrMagnitude;
                if (d < bestD) { bestD = d; best = l; }
            }
            return best == _lootable;
        }

        private void Update()
        {
            if (Mathf.Approximately(_angle, _target)) return;
            _angle = Mathf.MoveTowards(_angle, _target, _speed * Time.deltaTime);
            Apply();
        }

        private void Apply()
        {
            var r = Quaternion.AngleAxis(_angle, Vector3.up);
            for (int i = 0; i < _parts.Length; i++)
            {
                if (!_parts[i]) continue;
                _parts[i].SetPositionAndRotation(
                    _frame.TransformPoint(_hingeLocal + r * (_closedPos[i] - _hingeLocal)),
                    _frame.rotation * r * _closedRot[i]);
            }
        }
    }
}
