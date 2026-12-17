using SmileCharacter;
using UnityEngine;
using UnityEngine.InputSystem;
using UnlockSystem;

namespace SmileMap
{
    /// <summary>
    /// A cave door opened with the Unlock System pack's phone hack (MyNameIsVoo, "electronic lock").
    /// The lock box on the wall is an "Open" spot (Lootable): walk up and press Open [R]. The pack's phone screen
    /// pops up - wait for it to boot, click the code numbers, then press the big red pulse button.
    /// When the pack reports success, the door leaves slide apart and stay open. Esc leaves the phone.
    /// Same Lootable trick as SmileKeypadDoor: infinite, no contents, so LootActions turns Alex to the box.
    /// Needs the UnlockSystemRig in the scene (US_UnlockSystem, US_Menu, US_Test from the pack's demo scene).
    /// </summary>
    [RequireComponent(typeof(Lootable))]
    [RequireComponent(typeof(US_UnlockEL))]
    public class SmilePhoneUnlockDoor : MonoBehaviour
    {
        [SerializeField] private Transform[] _doorParts;            // door leaves that slide when the door opens
        [SerializeField] private Vector3[] _openOffsets;             // world-space slide for each leaf
        [SerializeField] private float _openSeconds = 2.4f;
        [SerializeField] private AudioSource _sound;                 // optional, played when the leaves start moving

        static SmilePhoneUnlockDoor s_active;
        static LootActions s_player;

        Lootable _lootable;
        US_UnlockEL _lock;
        Vector3[] _closedPos;
        float _t;
        bool _unlocked;
        PlayerController _pc;
        bool _prevBlocked, _prevFrozen, _prevVisible;
        CursorLockMode _prevLock;

        public bool IsOpen => _unlocked;

        void Awake()
        {
            _lootable = GetComponent<Lootable>();
            _lootable.move = LootMove.Open;
            _lootable.infinite = true;
            _lootable.destroyWhenEmpty = false;
            _lootable.contents = new Lootable.Entry[0];
            _lock = GetComponent<US_UnlockEL>();
            int n = _doorParts != null ? _doorParts.Length : 0;
            _closedPos = new Vector3[n];
            for (int i = 0; i < n; i++) if (_doorParts[i]) _closedPos[i] = _doorParts[i].position;
        }

        void OnEnable() => LootActions.Performed += OnPerformed;

        void OnDisable()
        {
            LootActions.Performed -= OnPerformed;
            if (s_active == this) EndHack();
        }

        /// <summary>Opens the door straight away (other scripts, cheats, saves).</summary>
        public void Unlock()
        {
            if (_unlocked) return;
            _unlocked = true;
            if (_lock) _lock.isOpen = true;
            if (_lock && _lock.DoorReference) _lock.DoorReference.hasBeenUnlocked = true;
            if (_sound) _sound.Play();
        }

        void OnPerformed(LootMove move)
        {
            if (move != LootMove.Open || _unlocked || s_active != null) return;
            if (US_UnlockSystem.instance == null || US_Menu.instance == null)
            {
                Debug.LogWarning("SmilePhoneUnlockDoor: UnlockSystemRig is missing from the scene, the phone can't boot.", this);
                return;
            }
            if (!s_player) s_player = FindAnyObjectByType<LootActions>();
            if (s_player && IsNearestOpenTarget(s_player)) StartHack();
        }

        // same rule LootActions uses to pick its target, so only the box Alex reached for reacts
        bool IsNearestOpenTarget(LootActions player)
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

        void StartHack()
        {
            s_active = this;
            _pc = s_player ? s_player.GetComponent<PlayerController>() : FindAnyObjectByType<PlayerController>();
            if (_pc) { _prevBlocked = _pc.InputBlocked; _pc.InputBlocked = true; }
            _prevFrozen = ThirdPersonCamera.Frozen; ThirdPersonCamera.Frozen = true;
            _prevLock = Cursor.lockState; _prevVisible = Cursor.visible;

            var us = US_UnlockSystem.instance;
            us.currentActiveLockType = US_UnlockSystem.USType.TYPE_ELECTRONIC;
            us.usLevelOfDifficulty = _lock.Level;
            us.ELBoxReference = _lock;
            us.DoorReference = _lock.DoorReference;
            us.ActivateUnlockArea(true);   // shows the phone, frees the cursor (pack code)
        }

        void EndHack()
        {
            if (s_active != this) return;
            s_active = null;
            if (_pc) _pc.InputBlocked = _prevBlocked;
            ThirdPersonCamera.Frozen = _prevFrozen;
            Cursor.lockState = _prevLock; Cursor.visible = _prevVisible;
        }

        void Update()
        {
            if (s_active == this)
            {
                var us = US_UnlockSystem.instance;
                var kb = Keyboard.current;
                if (us != null && us.isActive && kb != null && kb.escapeKey.wasPressedThisFrame)
                    US_Menu.instance.ExitUnlockArea();   // pack's own "leave the phone" path
                if (!_unlocked && _lock.DoorReference && _lock.DoorReference.hasBeenUnlocked) Unlock();
                if (us == null || !us.isActive) EndHack();   // phone closed: won, lost (timer ran out) or Esc
            }

            if (_unlocked && _t < 1f)
            {
                _t = Mathf.MoveTowards(_t, 1f, Time.deltaTime / Mathf.Max(0.1f, _openSeconds));
                float e = Mathf.SmoothStep(0f, 1f, _t);
                for (int i = 0; i < _closedPos.Length; i++)
                    if (_doorParts[i] && _openOffsets != null && i < _openOffsets.Length)
                        _doorParts[i].position = _closedPos[i] + _openOffsets[i] * e;
            }
        }
    }
}
