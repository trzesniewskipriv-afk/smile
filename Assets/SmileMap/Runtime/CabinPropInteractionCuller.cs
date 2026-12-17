using System.Collections.Generic;
using UnityEngine;

namespace SmileMap
{
    /// <summary>
    /// The FurnishedCabin pack's drawers/doors (MoveObjectController) each draw their "press to open" hint with
    /// IMGUI OnGUI. Unity calls OnGUI several times per frame on every enabled instance, even far away, which
    /// cost ~4 ms and ~128 KB of garbage per frame with 44 of them (found by Smile Diagnostics Deep Scan).
    /// This keeps only the ones near the player enabled. Trigger callbacks still reach disabled scripts, and a
    /// prop is re-enabled long before the player is within its 1.8 m reach, so interaction is unchanged.
    /// We don't edit the pack's script; this just switches its components on and off.
    /// </summary>
    [AddComponentMenu("")]
    public sealed class CabinPropInteractionCuller : MonoBehaviour
    {
        const float EnableRadius = 15f;
        const float CheckInterval = 0.4f;

        readonly List<MoveObjectController> _props = new List<MoveObjectController>();
        Transform _player;
        float _nextCheck;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (FindAnyObjectByType<MoveObjectController>(FindObjectsInactive.Include) == null) return;
            if (FindAnyObjectByType<CabinPropInteractionCuller>() != null) return;
            var go = new GameObject("[Cabin Prop Interaction Culler]");
            DontDestroyOnLoad(go);
            go.AddComponent<CabinPropInteractionCuller>();
        }

        void Start()
        {
            _props.AddRange(FindObjectsByType<MoveObjectController>(FindObjectsInactive.Include));
        }

        void Update()
        {
            if (Time.unscaledTime < _nextCheck) return;
            _nextCheck = Time.unscaledTime + CheckInterval;

            if (_player == null)
            {
                var pc = FindAnyObjectByType<SmileCharacter.PlayerController>();
                if (pc == null) return;   // no player yet: leave the props as they are
                _player = pc.transform;
            }

            Vector3 p = _player.position;
            const float r2 = EnableRadius * EnableRadius;
            for (int i = _props.Count - 1; i >= 0; i--)
            {
                var prop = _props[i];
                if (prop == null) { _props.RemoveAt(i); continue; }
                bool near = (prop.transform.position - p).sqrMagnitude < r2;
                if (prop.enabled != near) prop.enabled = near;
            }
        }
    }
}
