using SmileFarm;
using UnityEngine;

namespace SmileMind
{
    /// <summary>
    /// Puts walking robots' feet on the ground. They were lowered onto the terrain using their T-pose shape when the
    /// scene was built, but once an animation plays (humanoid walk clips especially) the feet can end up in the air or
    /// under the grass. For a few seconds after start this watches the lowest point of the robot - its lowest bone
    /// (skinned models) or mesh bottom - while it walks, then corrects SFLostRobot.groundOffset by the gap once.
    /// Measures again later in case the first window was unlucky. Added automatically by MindRobot in Play mode.
    /// </summary>
    [DisallowMultipleComponent]
    public class MindGrounding : MonoBehaviour
    {
        const float Window = 3f;           // seconds of watching per measurement
        const float MaxFix = 4f;           // never move a robot more than this (m)

        SFLostRobot _body;
        Transform[] _bones;
        MeshRenderer[] _meshes;
        float _start, _lowestGap;
        int _round;
        bool _done;

        void Start()
        {
            _body = GetComponent<SFLostRobot>();
            if (!_body || _body.mode == SFLostRobot.Mode.Hover) { enabled = false; return; }   // drones float on purpose
            var skins = GetComponentsInChildren<SkinnedMeshRenderer>();
            var bones = new System.Collections.Generic.List<Transform>();
            foreach (var sk in skins) foreach (var b in sk.bones) if (b) bones.Add(b);
            _bones = bones.ToArray();
            var meshes = new System.Collections.Generic.List<MeshRenderer>();
            foreach (var mr in GetComponentsInChildren<MeshRenderer>())
                if (!IsOurs(mr.transform)) meshes.Add(mr);
            _meshes = meshes.ToArray();
            BeginRound(1.5f);
        }

        void BeginRound(float delay) { _start = Time.time + delay; _lowestGap = float.PositiveInfinity; }

        static bool IsOurs(Transform t)
        {
            for (; t; t = t.parent) if (t.name.StartsWith("Mind")) return true;   // eye screen / solar panel parts
            return false;
        }

        void LateUpdate()
        {
            if (_done || Time.time < _start) return;

            // lowest point of the robot this frame
            float low = float.PositiveInfinity;
            for (int i = 0; i < _bones.Length; i++) if (_bones[i]) low = Mathf.Min(low, _bones[i].position.y);
            if (_bones.Length == 0)
                for (int i = 0; i < _meshes.Length; i++) if (_meshes[i]) low = Mathf.Min(low, _meshes[i].bounds.min.y);
            if (float.IsInfinity(low)) { _done = true; return; }

            Vector3 p = transform.position;
            float ground = SFTerrain.Height(p.x, p.z, p.y);
            _lowestGap = Mathf.Min(_lowestGap, low - ground);   // the foot that's down touches; keep the lowest over the window

            if (Time.time < _start + Window) return;

            // bones sit inside the foot: allow a few cm of sole; meshes are the real bottom
            float sole = _bones.Length > 0 ? 0.04f : 0f;
            float fix = _lowestGap - sole;
            if (Mathf.Abs(fix) > 0.03f && Mathf.Abs(fix) < MaxFix) _body.groundOffset -= fix;

            _round++;
            if (_round >= 2) _done = true;
            else BeginRound(8f);   // check once more a bit later
        }
    }
}
